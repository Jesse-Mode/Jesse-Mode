using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace JesseMode
{
    // Mic-to-output buffer. Reads are slightly resampled so two devices with different clocks stay in sync.
    // The amount kept queued (the target) starts at 25 ms and grows by itself, up to 100 ms, each time playback ran dry:
    // a Bluetooth microphone hands its sound over in uneven bursts, and a deeper queue rides over them instead of cutting out.
    // When the sound does run out it fades away, and it fades back in, so there is never a click.
    class SyncRing
    {
        public static int Underruns, Resets; // diagnostics: times playback ran out of microphone data, and times too much had piled up
        readonly float[] d = new float[16384]; long w; double r; bool primed; double avg = MinTarget;
        public const double MinTarget = 1200, MaxTarget = 4800; // 25 ms .. 100 ms
        double target = MinTarget; long calm; float last; int fadeIn; public const int FadeLen = 128;
        public double Target { get { return target; } }
        readonly object lk = new object();
        public void Reset() { lock (lk) { w = 0; r = 0; primed = false; target = MinTarget; avg = target; calm = 0; last = 0; fadeIn = 0; Array.Clear(d, 0, d.Length); } }
        public void Write(float[] b, int n) { lock (lk) { for (int i = 0; i < n; i++) d[(int)((w + i) & 16383)] = b[i]; w += n; } }
        static void Dry(float[] b, int from, int n, ref float last) { for (int j = from; j < n; j++) { last *= 0.97f; if (last > -1e-6f && last < 1e-6f) last = 0; b[j] = last; } }
        public void Read(float[] b, int n)
        {
            lock (lk)
            {
                double fill = w - r;
                if (fill > target + 4800) { r = w - target; fill = target; avg = target; Interlocked.Increment(ref Resets); }
                if (!primed) { if (fill >= target) { primed = true; r = w - target; avg = target; fadeIn = FadeLen; } else { Dry(b, 0, n, ref last); return; } }
                avg += (fill - avg) * 0.02;
                double ratio = 1 + Math.Max(-0.004, Math.Min(0.004, (avg - target) / target * 0.01));
                for (int i = 0; i < n; i++)
                {
                    if (w - r < 2)
                    {
                        primed = false; Interlocked.Increment(ref Underruns); calm = 0;
                        target = Math.Min(MaxTarget, target * 1.5 + 240); // a deeper queue next time
                        Dry(b, i, n, ref last); return;
                    }
                    long a = (long)r; float f = (float)(r - a);
                    float v = d[(int)(a & 16383)] * (1 - f) + d[(int)((a + 1) & 16383)] * f;
                    if (fadeIn > 0) { v *= 1 - (float)fadeIn / FadeLen; fadeIn--; }
                    b[i] = last = v;
                    r += ratio;
                }
                // five calm seconds: give back 10 ms of the deeper queue
                calm += n; if (calm > 240000 && target > MinTarget) { target = Math.Max(MinTarget, target - 480); calm = 0; }
            }
        }
    }

    class PlayingSound { public string Id; public float[] Data; public bool MonOnly; public int Send; public int PosMain, PosMon; public float Vol, FadeMain = 1, FadeMon = 1; public bool Stopping; public DateTime Started; }

    class Engine : IDisposable
    {
        public string MicId = "", OutId = "", MonId = ""; // OutId "none" = disabled
        public volatile bool VoiceOn, Muted, HearMyself, HearSounds = true, SendSounds = true;
        public volatile bool AutoGain = true, OpenSpeakers; // OpenSpeakers: the mic can hear our own playback
        public float MicGain = 1, MonVol = 1, SoundVol = 0.8f; public double Gate = 15;
        public volatile bool NoiseOn; public float NoiseVol = 0.3f; float noiseGain;
        public volatile string MicStatus, OutStatus, MonStatus;
        public volatile float InLevel, OutLevel;
        public long CapturedFrames, RenderedFrames;

        Thread micT, outT, monT; volatile int micGen, outGen, monGen;
        readonly SyncRing ringOut = new SyncRing(), ringMon = new SyncRing();
        readonly List<PlayingSound> playing = new List<PlayingSound>();
        VoiceChain pending; volatile bool disposed;
        string micDef = "", outDef = "", monDef = "";

        public void SetVoice(double[] p) { voiceP = p; pending = p == null ? null : new VoiceChain(p); }
        // Eco: the voice changer is the biggest thing this program does while idle. When no app is listening to the changed voice (the effect on the mic is not in use), nothing recording, nothing monitoring, no test running, it is skipped, and it starts fresh the moment someone listens.
        public volatile bool Eco = true; double[] voiceP; int quietRun; public static long SilentSkipped; bool ecoSkipped; public static long SkippedBlocks;
        bool Listened() { return OutId != Voice || VoiceHeard || HearMyself || Tap != null || test != null || testRaw != null; }
        readonly AutoResetEvent micTick = new AutoResetEvent(false); // a packet of microphone sound was handled: wakes the voice output instead of asking every 5 ms

        public void StartAll() { if (Perf.On) Perf.Extra = delegate { return "frames captured " + CapturedFrames + ", played " + RenderedFrames + "; mic " + DevRate + " Hz" + (NarrowMic ? " (narrow)" : "") + ", dropouts " + Dropouts + ", queue " + (ringOut.Target / 48).ToString("0") + " ms, voice skipped " + SkippedBlocks + " blocks (nobody listening), " + SilentSkipped + " (silence)"; }; RestartMic(); RestartOut(); RestartMon(); }
        public void RestartMic() { micDef = Devices.ResolveId(MicId, 1); int g = ++micGen; Thread old = micT; micT = Spawn("mic", delegate { Join(old); Loop(delegate { return g == micGen && !disposed; }, delegate(Func<bool> k) { RunMic(k); }, delegate(string s) { MicStatus = s; }); }); }
        public void RestartOut()
        {
            outDef = OutId == "none" ? "none" : Devices.ResolveId(OutId, 0); int g = ++outGen; Thread old = outT;
            if (OutId == "none") { OutStatus = null; outT = null; }
            else if (OutId == Voice) outT = Spawn("out", delegate { Join(old); Loop(delegate { return g == outGen && !disposed; }, RunVoice, delegate(string s) { OutStatus = s; }); });
            else outT = Spawn("out", delegate { Join(old); Loop(delegate { return g == outGen && !disposed; }, delegate(Func<bool> k) { RunRender(k, OutId, true); }, delegate(string s) { OutStatus = s; }); });
        }
        public void RestartMon()
        {
            monDef = Devices.ResolveId(MonId, 0); int g = ++monGen; Thread old = monT;
            if (monDef == outDef) { MonStatus = null; monT = null; } // same device: already audible through the main output
            else monT = Spawn("mon", delegate { Join(old); Loop(delegate { return g == monGen && !disposed; }, delegate(Func<bool> k) { RunRender(k, MonId, false); }, delegate(string s) { MonStatus = s; }); });
        }
        public volatile Action<float[], int> Tap; // the finished microphone, for recording
        // True when this speaker already plays our own voice, so a recording of it must not add the microphone again
        public bool VoiceIsOn(string id) { return id == outDef || (HearMyself && id == monDef); }
        // Follow the Windows default device when the user picked "default"
        public void CheckDefaults()
        {
            if (string.IsNullOrEmpty(MicId) && Devices.ResolveId("", 1) != micDef) RestartMic();
            bool o = false;
            if (string.IsNullOrEmpty(OutId) && Devices.ResolveId("", 0) != outDef) { RestartOut(); o = true; }
            if (o || (string.IsNullOrEmpty(MonId) && Devices.ResolveId("", 0) != monDef)) RestartMon();
        }

        static void Join(Thread t) { if (t != null) t.Join(1500); }
        static Thread Spawn(string name, ThreadStart s)
        {
            var t = new Thread(s) { IsBackground = true, Name = "jm-" + name, Priority = ThreadPriority.Highest };
            t.SetApartmentState(ApartmentState.MTA); t.Start(); return t;
        }

        static void Loop(Func<bool> keep, Action<Func<bool>> run, Action<string> status)
        {
            int idx = 0; IntPtr h = AvSetMmThreadCharacteristics("Pro Audio", ref idx);
            while (keep())
            {
                try { run(keep); }
                catch (Exception e)
                {
                    if (keep()) status(e is AudioException ? e.Message : L.T("خطأ صوتي: ") + e.Message);
                    for (int i = 0; i < 10 && keep(); i++) Thread.Sleep(100);
                }
            }
            if (h != IntPtr.Zero) AvRevertMmThreadCharacteristics(h);
        }

        void RunMic(Func<bool> keep)
        {
            using (var s = new AudioStream(MicId, Devices.Capture, 1))
            {
                MicStatus = null; ringOut.Reset(); ringMon.Reset(); tapRead = -1; tapNamed = null;
                int dot = micDef.LastIndexOf('.'); micGuid = dot < 0 ? "" : micDef.Substring(dot + 1).ToLowerInvariant();
                NarrowMic = s.DeviceRate > 0 && s.DeviceRate < 44100; DevRate = s.DeviceRate; // a phone-quality (Bluetooth hands-free) microphone
                float[] raw = new float[0], mono = new float[0]; long lastWake = 0; float held = 0; bool wasGap = false;
                VoiceChain chain = pending; bool wasOn = VoiceOn, fadeIn = true; float gateEnv = 0, gateGain = 1; int idle = 0;
                while (keep())
                {
                    if (!s.Event.WaitOne(200)) { if (++idle > 15) throw new AudioException(unchecked((int)0x88890004)); continue; }
                    idle = 0; long t0 = 0; if (Perf.On) { t0 = Perf.Now(); if (lastWake != 0) Perf.MicGap.Add(Perf.Ms(t0 - lastWake)); lastWake = t0; }
                    uint pk; AudioException.Check(s.In.GetNextPacketSize(out pk));
                    while (pk > 0)
                    {
                        IntPtr ptr; uint frames, flags; long a, q;
                        AudioException.Check(s.In.GetBuffer(out ptr, out frames, out flags, out a, out q));
                        int n = (int)frames, ch = s.Channels;
                        if (raw.Length < n * ch) raw = new float[n * ch];
                        if (mono.Length < n) mono = new float[n];
                        // A packet the device marks as silent (a Bluetooth microphone that dropped out) is not cut to zero at once: the last sound fades out over a few milliseconds, then the next real sound fades in
                        if ((flags & 2) != 0) { for (int i = 0; i < n; i++) { held *= 0.97f; if (held > -1e-6f && held < 1e-6f) held = 0; mono[i] = held; } wasGap = true; Dropouts++; }
                        else
                        {
                            Marshal.Copy(ptr, raw, 0, n * ch);
                            if (ch == 1) Array.Copy(raw, mono, n);
                            else for (int i = 0; i < n; i++) mono[i] = (raw[2 * i] + raw[2 * i + 1]) * 0.5f;
                        }
                        AudioException.Check(s.In.ReleaseBuffer(frames));
                        if ((flags & 2) == 0) { if (wasGap) { int m = Math.Min(n, 96); for (int i = 0; i < m; i++) mono[i] *= (i + 1) / (float)m; wasGap = false; } held = mono[n - 1]; }
                        TapMic(mono, n); // with JesseMode's own mic on, the mic gives our own voice back: take the real one from the effect

                        ProcessMic(mono, n, ref chain, ref wasOn, ref fadeIn, ref gateEnv, ref gateGain);
                        var tap = Tap; if (tap != null) tap(mono, n);
                        ringOut.Write(mono, n); ringMon.Write(mono, n);
                        CapturedFrames += n; micTick.Set(); if (Perf.On) Perf.MicWork.Add(Perf.Ms(Perf.Now() - t0));
                        AudioException.Check(s.In.GetNextPacketSize(out pk));
                    }
                }
            }
            InLevel = 0;
        }

        // The Mic page: noise removal, equalizer, gate and compressor
        public readonly MicFx Fx = new MicFx(); public volatile float GateLevel; public volatile bool GateShut;
        // When the microphone itself last delivered a clipped (flattened) sample: too much input gain, no software can repair that
        public volatile int ClipAt = int.MinValue / 2;
        float[] testRaw; volatile int testRawPos;
        // Record the untouched microphone, then listen before and after with any settings
        public void StartRaw(double sec) { testRawPos = 0; testRaw = new float[(int)(sec * 48000)]; }
        public bool Recording { get { return testRaw != null; } }
        public double RawSeconds { get { return testRawPos / 48000.0; } }
        public bool RawFull { get { var t = testRaw; return t != null && testRawPos >= t.Length; } }
        public float[] StopRaw() { var t = testRaw; testRaw = null; if (t == null) return null; var o = new float[Math.Min(testRawPos, t.Length)]; Array.Copy(t, o, o.Length); return o; }
        public void PlayRaw(string id, float[] mono, MicSet set)
        {
            var m = (float[])mono.Clone(); if (set != null) m = Render(m, set, AutoGain);
            var s = new float[m.Length * 2]; for (int i = 0; i < m.Length; i++) s[2 * i] = s[2 * i + 1] = m[i];
            Play(id, s, 1, true);
        }
        public static float[] Render(float[] m, MicSet set, bool autoGain)
        {
            var e = new Engine { AutoGain = autoGain }; e.Fx.Set(set); VoiceChain c = null; bool on = false, fade = true; float ge = 0, gg = 1; var b = new float[480]; var o = new float[m.Length];
            for (int i = 0; i < m.Length; i += 480) { int n = Math.Min(480, m.Length - i); Array.Copy(m, i, b, 0, n); e.ProcessMic(b, n, ref c, ref on, ref fade, ref ge, ref gg); Array.Copy(b, 0, o, i, n); }
            return o;
        }

        float agc = 1, agcEnv = 0.28f, floorEnv = 0.01f, duck = 1; bool gateOpen; int gateHold;
        // The microphone's own sample rate is below 44.1 kHz: a headset in hands-free mode. Its sound is thin and breathy, so the level is raised less, breath between words is pushed down harder, and the noise remover runs by itself.
        public volatile bool NarrowMic; public int DevRate; public static int Dropouts;
        internal bool Expander = true; float speechRef, sEnv, expG = 1; int speechN; MicSet autoSrc, autoDst;
        // Breath, lip noise and the tail of a room sound sit far under the voice. Under a share of the voice level that is learned live, the sound is turned down (up to 12 dB), and it opens again within a millisecond when a word starts.
        MicSet AutoAi(MicSet m) { if (autoSrc != m) { autoSrc = m; autoDst = m.Copy(); autoDst.AiOn = true; autoDst.Ai = Math.Max(autoDst.Ai, 60); } return autoDst; }
        internal void ProcessMic(float[] b, int n, ref VoiceChain chain, ref bool wasOn, ref bool fadeIn, ref float gateEnv, ref float gateGain)
        {
            float gain = Muted ? 0 : MicGain, peak = 0; var tr = testRaw; var mic = Fx.Begin(); if (mic != null && NarrowMic && AutoGain && !mic.AiOn) mic = AutoAi(mic);
            // While our own sounds come out of loudspeakers, hold the microphone back so they are not sent again as an echo
            float duckTo = OpenSpeakers && SoundAudible() ? (testPlaying ? 0f : 0.15f) : 1f;
            for (int i = 0; i < n; i++)
            {
                duck += (duckTo - duck) * (duckTo < duck ? 0.004f : 0.0001f);
                float x = b[i]; if (x > .985f || x < -.985f) ClipAt = Environment.TickCount; x *= duck; if (float.IsNaN(x) || float.IsInfinity(x)) x = 0;
                b[i] = x * gain;
            }
            if (tr != null) { int pos = testRawPos; for (int i = 0; i < n && pos < tr.Length; i++) tr[pos++] = b[i]; testRawPos = pos; }
            if (mic != null) Fx.Clean(mic, b, n);
            bool gOn = mic == null ? Gate > 0.5 : mic.GateOn, gAuto = mic == null || mic.GateAuto;
            float thr = !gOn ? 0 : (float)Math.Pow(10, (mic == null ? -70 + Gate * 0.5 : (gAuto ? -62.5 : mic.GateDb)) / 20);
            for (int i = 0; i < n; i++)
            {
                float x = b[i], ab = Math.Abs(x); if (ab > peak) peak = ab;
                gateEnv = ab > gateEnv ? ab : gateEnv * 0.9998f;
                // Automatic: the gate sits just above the room noise it has learned (a higher bar shut out quiet speech). Closing needs a lower level than opening, so words are not chopped
                float lim = gAuto ? Math.Max(thr, floorEnv * (gateOpen ? 1.25f : 1.6f)) : (gateOpen ? thr * 0.7f : thr);
                // Stay open 300 ms after the voice drops, so soft word endings and short pauses are not cut out
                if (thr == 0 || gateEnv > lim) { gateOpen = true; gateHold = 14400; } else if (gateHold > 0) gateHold--; else gateOpen = false;
                float want = gateOpen ? 1 : 0;
                gateGain += (want - gateGain) * (want > gateGain ? 0.01f : 0.0002f);
                // The room level is learned from quiet moments; it creeps up only slowly, so talking without pauses does not raise it into the voice
                if (duck > 0.9f && gain > 0) floorEnv = gateEnv < floorEnv ? floorEnv + (gateEnv - floorEnv) * 0.001f : Math.Min(0.02f, floorEnv * 1.0000015f + 1e-9f);
                // Automatic level: learn from speech only (gate open), bring quiet microphones up (up to +26 dB)
                if (gateGain > 0.5f && ab > 0.0002f && gateEnv > floorEnv * 4) { agcEnv += (ab - agcEnv) * (ab > agcEnv ? 0.002f : 0.00002f); speechRef += (ab - speechRef) * (ab > speechRef ? 0.002f : 0.00001f); if (speechN < 1000000) speechN++; float cap = NarrowMic ? 8 : 20; /* never lift the room noise above about -30 dBFS */ float wantG = AutoGain ? Math.Max(1, Math.Min(cap, Math.Min(0.28f / Math.Max(agcEnv, 0.0005f), 0.06f / Math.Max(floorEnv, 0.0005f)))) : 1; agc += (wantG - agc) * (wantG < agc ? 0.0015f : 0.0001f); }
                sEnv += (ab - sEnv) * (ab > sEnv ? 0.05f : 0.001f);
                float eg = 1;
                if (Expander && AutoGain && speechN > 12000) { float lv = sEnv / Math.Max(speechRef, 0.0005f), th = NarrowMic ? 0.2f : 0.08f, mn = NarrowMic ? 0.25f : 0.4f; if (lv < th) eg = Math.Max(mn, lv / th); }
                expG += (eg - expG) * (eg > expG ? 0.02f : 0.002f);
                b[i] = x * gateGain * agc * expG;
            }
            if (mic != null) { Fx.Compress(mic, b, n); Fx.Limit(b, n); }
            GateLevel = Math.Max(peak, GateLevel * 0.9f); GateShut = thr > 0 && gateGain < 0.5f;
            InLevel = Math.Max(Math.Min(1, peak * agc), InLevel * 0.85f);

            VoiceChain next = pending; bool hear = !Eco || Listened(), on = VoiceOn && hear;
            if (on && !wasOn && ecoSkipped && voiceP != null) next = pending = new VoiceChain(voiceP); // cold start: nothing left over from before
            ecoSkipped = VoiceOn && !hear; if (ecoSkipped) SkippedBlocks++;
            bool change = next != chain || on != wasOn;
            // Real silence for 4 seconds (longer than any echo tail): what the changer would give is silence too, so it is not run. It runs again with the first sound.
            bool still = false; if (Eco) { float pk = 0; for (int i = 0; i < n; i++) { float a = Math.Abs(b[i]); if (a > pk) pk = a; } quietRun = pk < 3e-5f ? Math.Min(quietRun + n, 1000000) : 0; still = quietRun > 192000; if (still) SilentSkipped++; }
            if (wasOn && chain != null && !still) chain.Process(b, n);
            if (fadeIn) { for (int i = 0; i < n; i++) b[i] *= (float)i / n; fadeIn = false; }
            if (change) { for (int i = 0; i < n; i++) b[i] *= 1 - (float)(i + 1) / n; chain = next; wasOn = on; fadeIn = true; }
            var tb = test;
            if (tb != null && !TestDone) { for (int i = 0; i < n && testPos < tb.Length; i++) tb[testPos++] = b[i]; if (testPos >= tb.Length) TestDone = true; }
        }

        void RunRender(Func<bool> keep, string id, bool main)
        {
            using (var s = new AudioStream(id, Devices.Render, 2))
            {
                if (main) OutStatus = null; else MonStatus = null;
                var ring = main ? ringOut : ringMon;
                float[] mic = new float[s.BufferFrames], mix = new float[s.BufferFrames * 2]; int idle = 0; long lastWake = 0;
                // Keep only what is needed queued: about two 10 ms periods.
                int cap = (int)Math.Min(s.BufferFrames, 1056);
                while (keep())
                {
                    if (!s.Event.WaitOne(200)) { if (++idle > 15) throw new AudioException(unchecked((int)0x88890004)); continue; }
                    idle = 0; long t0 = 0; if (Perf.On && main) { t0 = Perf.Now(); if (lastWake != 0) Perf.OutGap.Add(Perf.Ms(t0 - lastWake)); lastWake = t0; }
                    int n = cap - (int)s.Padding();
                    if (n <= 0) continue;
                    ring.Read(mic, n);
                    Mix(mic, mix, n, main);
                    IntPtr p; AudioException.Check(s.Out.GetBuffer((uint)n, out p));
                    Marshal.Copy(mix, 0, p, n * 2);
                    AudioException.Check(s.Out.ReleaseBuffer((uint)n, 0));
                    if (main) { RenderedFrames += n; if (Perf.On) Perf.OutWork.Add(Perf.Ms(Perf.Now() - t0)); }
                }
            }
            if (main) OutLevel = 0;
        }

        // ---------- JesseMode's own mic ----------
        // The changed voice goes to the Jesse Mode Voice effect on the user's real mic (apo\JesseApo.cpp), through shared memory.
        // Every app that opens that mic then hears it. The effect runs on the mic's own clock, so this follows the mic too:
        // it hands over exactly as many samples as the mic gave.
        public const string Voice = "voice"; // the OutId for it
        public volatile bool VoiceHeard; // the effect is running on a mic right now
        public volatile bool VoiceLoop;  // the effect is on our mic but its copy of the real mic can't be used: feeding it would bring our voice back
        const int VoMagic = 0, VoRate = 4, VoActive = 8, VoWritten = 16, VoBeat = 24, VoApoBeat = 32, VoRing = 56, VoSize = 32768; // the layout of Shared in JesseApo.cpp
        const int VoApoRateAt = 40; // the sample rate the effect runs at on the mic
        const int TapRate = 131128, TapWritten = 131136, TapBeat = 131144, TapWant = 131152, TapAt = 131280;
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        volatile System.IO.MemoryMappedFiles.MemoryMappedViewAccessor voiceView; // while RunVoice runs
        string micGuid = "", tapNamed; long tapRead = -1; double tapPos = -1; float[] tapTmp = new float[1024]; readonly Biquad apoLp1 = new Biquad(), apoLp2 = new Biquad(); int apoLpRate;
        volatile float micGain = 1; // the mic's Windows volume as a factor, applied after the effect

        // The Windows volume of the mic JesseMode reads, as a factor (1 = 0 dB); keeps the volume object open between calls
        float MicVolume(ref IAudioEndpointVolume dev, ref string id)
        {
            try
            {
                string want = micDef;
                if (dev == null || id != want)
                {
                    dev = null; id = want; if (string.IsNullOrEmpty(want)) return 1;
                    Guid iid = typeof(IAudioEndpointVolume).GUID; object o;
                    if (Devices.Open(want, 1).Activate(ref iid, 23, IntPtr.Zero, out o) < 0) return 1;
                    dev = o as IAudioEndpointVolume;
                }
                float db; if (dev == null || dev.GetMasterVolumeLevel(out db) < 0) return 1;
                return Math.Max(0.01f, Math.Min(100f, (float)Math.Pow(10, db / 20)));
            }
            catch (Exception) { dev = null; return 1; }
        }

        // The effect sits where every app's sound passes, ours too, so the mic now gives our own changed voice.
        // The effect keeps a copy of what the mic really heard (the tap), for the mic we name: read that instead, sample for sample.
        internal void SetVoiceView(System.IO.MemoryMappedFiles.MemoryMappedViewAccessor v) { voiceView = v; } // for the tests
        internal bool TapMicTest(float[] mono, int n) { TapMic(mono, n); return !VoiceLoop; }
        void TapMic(float[] mono, int n)
        {
            var v = voiceView;
            if (v == null) { tapRead = -1; tapPos = -1; VoiceLoop = false; return; }
            try
            {
                if (tapNamed != micGuid && micGuid != "")
                {
                    var c = new char[64]; micGuid.CopyTo(0, c, 0, Math.Min(63, micGuid.Length));
                    v.WriteArray(TapWant, c, 0, 64); tapNamed = micGuid;
                }
                // no fresh copy: the effect is not on this mic, so what it gives is real
                if (GetTickCount64() - (ulong)v.ReadInt64(TapBeat) > 200) { tapRead = -1; tapPos = -1; VoiceLoop = false; return; }
                int tr = v.ReadInt32(TapRate);
                if (tr < 8000 || tr > 48000) { VoiceLoop = true; return; } // a rate we cannot line the copy up with
                long tw = v.ReadInt64(TapWritten);
                if (tr != 48000)
                {
                    // A mic that works at a lower rate (a Bluetooth headset in hands-free mode, 16 kHz): its copy is stretched to 48 kHz here (cubic), at the same moment as the real mic
                    double step = tr / 48000.0, need = n * step; tapRead = -1;
                    if (tapPos < 0 || tw - tapPos < need + 4 || tw - tapPos > need + tr * 0.2) tapPos = tw - need - tr * 0.01 - 4;
                    int i0 = (int)Math.Floor(tapPos) - 1, cnt = (int)Math.Ceiling(need) + 5;
                    if (tapTmp.Length < cnt) tapTmp = new float[cnt * 2];
                    int s0 = (int)(((i0 % VoSize) + VoSize) % VoSize), f1 = Math.Min(cnt, VoSize - s0);
                    v.ReadArray(TapAt + s0 * 4, tapTmp, 0, f1); if (f1 < cnt) v.ReadArray(TapAt, tapTmp, f1, cnt - f1);
                    for (int i = 0; i < n; i++)
                    {
                        double p = tapPos + i * step; int k = (int)Math.Floor(p), j = k - i0; double f = p - k;
                        float a = tapTmp[j - 1], b0 = tapTmp[j], c = tapTmp[j + 1], d = tapTmp[j + 2];
                        mono[i] = (float)(b0 + 0.5 * f * (c - a + f * (2 * a - 5 * b0 + 4 * c - d + f * (3 * (b0 - c) + d - a))));
                    }
                    tapPos += need; VoiceLoop = false;
                    float g2 = micGain; if (g2 != 1) for (int i = 0; i < n; i++) mono[i] *= g2;
                    return;
                }
                tapPos = -1;
                if (tapRead < 0 || tw - tapRead < n || tw - tapRead > n + 9600) tapRead = tw - n - 480; // 10 ms behind the effect
                int at = (int)(tapRead & (VoSize - 1)), first = Math.Min(n, VoSize - at);
                v.ReadArray(TapAt + at * 4, mono, 0, first);
                if (first < n) v.ReadArray(TapAt, mono, first, n - first);
                tapRead += n; VoiceLoop = false;
                // the copy is from before the mic's Windows volume: give it that volume, as the mic itself would
                float g = micGain; if (g != 1) for (int i = 0; i < n; i++) mono[i] *= g;
            }
            catch (ObjectDisposedException) { tapRead = -1; }
        }

        void RunVoice(Func<bool> keep)
        {
            System.IO.MemoryMappedFiles.MemoryMappedFile map = null; System.IO.MemoryMappedFiles.MemoryMappedViewAccessor v = null;
            try
            {
                // The effect makes the shared memory the first time an app opens the mic. Until then nobody would hear us anyway.
                while (keep() && v == null)
                {
                    try { map = System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting("Global\\JesseModeVoice"); v = map.CreateViewAccessor(); }
                    catch (System.IO.FileNotFoundException) { VoiceHeard = false; Thread.Sleep(1000); }
                }
                if (v == null) return;
                OutStatus = null; voiceView = v;
                IAudioEndpointVolume volDev = null; string volId = null; ulong volAt = 0;
                long w = v.ReadInt64(VoWritten), seen = Interlocked.Read(ref CapturedFrames); float[] mic = new float[4800], mix = new float[9600], mono = new float[4800];
                while (keep())
                {
                    micTick.WaitOne(50); // woken by the microphone's own packets; the timeout keeps the listener check alive when the mic is silent
                    long now = Interlocked.Read(ref CapturedFrames); int n = (int)Math.Min(now - seen, 4800); seen = now;
                    ulong t = GetTickCount64(); VoiceHeard = t - (ulong)v.ReadInt64(VoApoBeat) < 500;
                    if (n <= 0) continue;
                    // Without the real mic from the effect we would hear our own voice back: an endless echo. Then the mic is left as it is.
                    if (VoiceLoop) { v.Write(VoActive, 0); ringOut.Read(mic, n); continue; }
                    ringOut.Read(mic, n); Mix(mic, mix, n, true);
                    // Windows turns the mic up after the effect by its volume (a boost of 7.5 dB makes it 2.4 times louder):
                    // undo a boost, or Discord would get our voice that much louder and clipped
                    if (t - volAt > 500) { volAt = t; micGain = MicVolume(ref volDev, ref volId); }
                    float k = 0.5f / Math.Max(1f, micGain);
                    for (int i = 0; i < n; i++) mono[i] = (mix[2 * i] + mix[2 * i + 1]) * k;
                    // the effect reads our voice at the mic's own rate (16 kHz for a hands-free headset) by picking samples: cut what is above that rate first, or it folds back as a hiss
                    int ar = v.ReadInt32(VoApoRateAt); if (ar < 8000 || ar > 48000) ar = 48000;
                    if (ar < 47000) { if (ar != apoLpRate) { apoLpRate = ar; apoLp1.LowPass(ar * 0.45, 0.54); apoLp2.LowPass(ar * 0.45, 1.3); apoLp1.Reset(); apoLp2.Reset(); } apoLp1.Process(mono, n); apoLp2.Process(mono, n); } else apoLpRate = 0;
                    int at = (int)(w & (VoSize - 1)), first = Math.Min(n, VoSize - at);
                    v.WriteArray(VoRing + at * 4, mono, 0, first);
                    if (first < n) v.WriteArray(VoRing, mono, first, n - first);
                    w += n; v.Write(VoWritten, w); v.Write(VoBeat, (long)t); v.Write(VoRate, 48000); v.Write(VoActive, 1);
                    RenderedFrames += n;
                }
            }
            finally
            {
                voiceView = null; VoiceLoop = false; micGain = 1;
                if (v != null) { try { v.Write(VoActive, 0); } catch (Exception) { } v.Dispose(); } // the mic goes back to normal right away
                if (map != null) map.Dispose();
                OutLevel = 0; VoiceHeard = false;
            }
        }

        internal void Mix(float[] mic, float[] mix, int n, bool main)
        {
            float mg = main ? 1 : (HearMyself ? MonVol : 0);
            for (int i = 0; i < n; i++) { float v = mic[i] * mg; mix[2 * i] = v; mix[2 * i + 1] = v; }
            lock (playing)
            {
                for (int k = playing.Count - 1; k >= 0; k--)
                {
                    var ps = playing[k];
                    int pos = main ? ps.PosMain : ps.PosMon; float fade = main ? ps.FadeMain : ps.FadeMon;
                    bool audible = ps.MonOnly ? (!main || monDef == outDef) : (main ? (ps.Send == 0 ? SendSounds : ps.Send == 1) : HearSounds); // Send: 0 = as the reactions setting says, 1 = always to the mic, 2 = never
                    float v = ps.Vol * (ps.MonOnly ? 1 : SoundVol) * (main ? 1 : MonVol);
                    int cnt = Math.Min(n, ps.Data.Length / 2 - pos);
                    for (int i = 0; i < cnt; i++)
                    {
                        if (ps.Stopping) fade *= 0.997f;
                        if (audible) { mix[2 * i] += ps.Data[(pos + i) * 2] * v * fade; mix[2 * i + 1] += ps.Data[(pos + i) * 2 + 1] * v * fade; }
                    }
                    pos += Math.Max(0, cnt);
                    if (main) { ps.PosMain = pos; ps.FadeMain = fade; } else { ps.PosMon = pos; ps.FadeMon = fade; }
                    double age = (DateTime.UtcNow - ps.Started).TotalSeconds, len = ps.Data.Length / 96000.0;
                    if (age > len + 0.6) playing.RemoveAt(k);
                }
            }
            // White noise, only in the user's own ears: the main output feeds the virtual mic, so it gets none unless it is the same device
            if (!main || monDef == outDef)
            {
                float target = NoiseOn ? NoiseVol * 0.8f : 0; // 100% = just under the recording's level, so its peaks stay below the limiter (0.75) and it is never squashed
                if (target > 0 || noiseGain > 0.00001f)
                {
                    var cur = nzCur; if (cur == null || nzNext == null) NzMake(); // keep one new block ready ahead (the first is still being made for a fraction of a second: quiet until then)
                    for (int i = 0; i < n && cur != null; i++)
                    {
                        noiseGain += (target - noiseGain) * 0.0004f; // about 50 ms to fade in or out
                        float l = cur[2 * nzPos], r = cur[2 * nzPos + 1];
                        int into = nzPos - (NzN - NzX); var next = nzNext;
                        if (into >= 0 && next != null) // the last 0.5 s of a block blends equal-power into the start of the next, new one
                        {
                            double f = (double)into / NzX; float gi = (float)Math.Sin(f * Math.PI / 2), go = (float)Math.Cos(f * Math.PI / 2);
                            l = l * go + next[2 * into] * gi; r = r * go + next[2 * into + 1] * gi;
                        }
                        mix[2 * i] += l * noiseGain; mix[2 * i + 1] += r * noiseGain;
                        if (++nzPos >= NzN)
                        {
                            if (next != null) { nzCur = cur = next; nzNext = null; nzPos = NzX; NzMake(); } // carry on in the new block, and start making the one after
                            else nzPos = 0; // not ready in time (a very busy PC): each block is seamless on its own, so it just goes round once more
                        }
                    }
                }
            }
            float peak = 0;
            for (int i = 0; i < n * 2; i++)
            {
                float x = mix[i], ab = Math.Abs(x);
                if (float.IsNaN(x)) { x = 0; ab = 0; }
                if (ab > 0.75f) { float y = 0.75f + 0.24f * (float)Math.Tanh((ab - 0.75f) / 0.24f); x = x < 0 ? -y : y; ab = y; } // soft limiter
                mix[i] = x; if (ab > peak) peak = ab;
            }
            if (main) OutLevel = Math.Max(peak, OutLevel * 0.85f);
        }

        // The "white noise" is never a recording played on repeat (the ear learns any clip and hears it come back). It is new noise made
        // all the time with the colour of the user's recording: assets/noise.spec holds that recording's level (per ear) and its spectrum
        // (1025 bands, 0-24 kHz). Blocks of 10.9 s are made on a side thread from random numbers shaped by that spectrum, and each blends
        // into the next one, so no stretch of it ever comes back. The two ears get independent noise, as in the recording.
        const int NzN = 1 << 19, NzX = 24000;
        volatile float[] nzCur, nzNext; int nzPos; int nzMaking; static volatile bool nzBroken; static readonly Random nzSeed = new Random();
        void NzMake()
        {
            if (nzBroken || nzNext != null || System.Threading.Interlocked.Exchange(ref nzMaking, 1) == 1) return;
            int seed; lock (nzSeed) seed = nzSeed.Next();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { var blk = NoiseBlock(seed); if (nzCur == null) nzCur = blk; else nzNext = blk; }
                catch (Exception) { nzBroken = true; } // no spectrum (should not happen): stay quiet instead of trying again and again
                finally { nzMaking = 0; }
            });
        }
        static float[] nzAmp; static float nzRmsL = 0.189f, nzRmsR = 0.186f;
        // One block: interleaved stereo, NzN frames, seamless on its own. A random complex spectrum with the recording's shape, turned
        // back into sound: its real part is the left ear and its imaginary part the right, two independent noises from one transform.
        internal static float[] NoiseBlock(int seed)
        {
            if (nzAmp == null)
            {
                var amp = new float[1025];
                using (var rs = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("noise.spec"))
                using (var m = new System.IO.MemoryStream()) { rs.CopyTo(m); var d = m.ToArray(); nzRmsL = BitConverter.ToSingle(d, 0); nzRmsR = BitConverter.ToSingle(d, 4); for (int k = 0; k < amp.Length; k++) amp[k] = BitConverter.ToSingle(d, 8 + 4 * k); }
                nzAmp = amp;
            }
            var rnd = new Random(seed); var re = new double[NzN]; var im = new double[NzN];
            for (int k = 1; k < NzN; k++)
            {
                int kk = k <= NzN / 2 ? k : NzN - k; double bin = kk * 2048.0 / NzN; int b0 = Math.Min((int)bin, 1023); double fr = bin - b0;
                double a = nzAmp[b0] * (1 - fr) + nzAmp[b0 + 1] * fr;
                double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble(), g = Math.Sqrt(-2 * Math.Log(u1)); // two Gaussian numbers (Box-Muller)
                re[k] = a * g * Math.Cos(2 * Math.PI * u2); im[k] = a * g * Math.Sin(2 * Math.PI * u2);
            }
            Fft(re, im);
            double ql = 0, qr = 0; for (int i = 0; i < NzN; i++) { ql += re[i] * re[i]; qr += im[i] * im[i]; }
            double sl = nzRmsL / Math.Sqrt(ql / NzN + 1e-30), sr = nzRmsR / Math.Sqrt(qr / NzN + 1e-30);
            var o = new float[NzN * 2]; for (int i = 0; i < NzN; i++) { o[2 * i] = (float)(re[i] * sl); o[2 * i + 1] = (float)(im[i] * sr); }
            return o;
        }
        static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++) { int bit = n >> 1; for (; (j & bit) != 0; bit >>= 1) j ^= bit; j ^= bit; if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; } }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = 2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int p = i + k, q = p + len / 2; double xr = re[q] * cr - im[q] * ci, xi = re[q] * ci + im[q] * cr;
                        re[q] = re[p] - xr; im[q] = im[p] - xi; re[p] += xr; im[p] += xi; double t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t;
                    }
                }
            }
        }

        // Short private recording of the changed voice, played back to the user only
        float[] test; int testPos; public volatile bool TestDone;
        public bool Testing { get { return test != null; } }
        public double TestLeft { get { var t = test; return t == null ? 0 : (t.Length - testPos) / 48000.0; } }
        public void StartTest(double sec) { TestDone = false; testPos = 0; test = new float[(int)(sec * 48000)]; }
        public void CancelTest() { test = null; TestDone = false; }
        public float TakeTest(string id)
        {
            var t = test; TestDone = false; if (t == null) return 0; test = null;
            float pk = 0; var s = new float[t.Length * 2];
            for (int i = 0; i < t.Length; i++) { s[2 * i] = s[2 * i + 1] = t[i]; pk = Math.Max(pk, Math.Abs(t[i])); }
            if (pk > 0.004f) Play(id, s, Math.Min(4, 0.7f / pk), true);
            return pk;
        }
        volatile bool testPlaying;
        bool SoundAudible()
        {
            bool any = false, t = false;
            lock (playing) foreach (var p in playing)
                    if (!p.Stopping && (p.MonOnly || HearSounds) && (DateTime.UtcNow - p.Started).TotalSeconds < p.Data.Length / 96000.0 + 0.25) { any = true; if (p.MonOnly) t = true; }
            testPlaying = t; return any;
        }
        public double Progress(string id)
        {
            lock (playing) foreach (var p in playing) if (p.Id == id && !p.Stopping) return Math.Min(1, (DateTime.UtcNow - p.Started).TotalSeconds / (p.Data.Length / 96000.0));
            return 0;
        }

        public void Play(string id, float[] stereo, float vol) { Play(id, stereo, vol, false); }
        public void PlayTo(string id, float[] stereo, float vol, bool toMic) { Play(id, stereo, vol, false, toMic ? 1 : 2); } // its own choice, not the reactions setting
        public void Preview(string id, float[] stereo, float vol) { Play(id, stereo, vol, true); } // only in the headphones, nobody else hears it
        void Play(string id, float[] stereo, float vol, bool monOnly, int send = 0)
        {
            lock (playing)
            {
                foreach (var p in playing) if (p.Id == id) p.Stopping = true;
                if (playing.Count > 24) playing.RemoveAt(0);
                playing.Add(new PlayingSound { Id = id, Data = stereo, Vol = vol, MonOnly = monOnly, Send = send, Started = DateTime.UtcNow });
            }
        }
        public void StopSound(string id) { lock (playing) foreach (var p in playing) if (p.Id == id) p.Stopping = true; Prune(); }
        public void StopSounds() { lock (playing) foreach (var p in playing) p.Stopping = true; Prune(); }
        void Prune() { lock (playing) playing.RemoveAll(delegate(PlayingSound p) { return p.Stopping && p.FadeMain < 0.001f && p.FadeMon < 0.001f; }); }
        public HashSet<string> PlayingIds()
        {
            var h = new HashSet<string>();
            lock (playing) foreach (var p in playing)
                    if (!p.Stopping && (DateTime.UtcNow - p.Started).TotalSeconds < p.Data.Length / 96000.0) h.Add(p.Id);
            return h;
        }

        public void Dispose() { disposed = true; Join(micT); Join(outT); Join(monT); }

        [DllImport("avrt.dll", CharSet = CharSet.Unicode)] static extern IntPtr AvSetMmThreadCharacteristics(string task, ref int idx);
        [DllImport("avrt.dll")] static extern bool AvRevertMmThreadCharacteristics(IntPtr h);
    }
    // Decoded sounds kept for quick playing. Stays under about 96 MB: the oldest unused ones are dropped and read again from their file when wanted.
    class SoundCache
    {
        public const long MaxFloats = 24000000;
        readonly Dictionary<string, float[]> d = new Dictionary<string, float[]>(); readonly List<string> order = new List<string>(); long total;
        public bool TryGetValue(string id, out float[] v) { lock (d) { if (!d.TryGetValue(id, out v)) return false; order.Remove(id); order.Add(id); return true; } }
        public float[] this[string id]
        {
            set
            {
                lock (d)
                {
                    float[] old; if (d.TryGetValue(id, out old)) { total -= old.Length; order.Remove(id); }
                    d[id] = value; order.Add(id); total += value.Length;
                    while (total > MaxFloats && order.Count > 1) { string k = order[0]; order.RemoveAt(0); total -= d[k].Length; d.Remove(k); }
                }
            }
        }
        public bool Remove(string id) { lock (d) { float[] old; if (!d.TryGetValue(id, out old)) return false; total -= old.Length; d.Remove(id); order.Remove(id); return true; } }
        public long Floats { get { lock (d) return total; } }
    }
}
