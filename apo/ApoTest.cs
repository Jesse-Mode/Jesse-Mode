using System;
using System.Linq;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;

namespace JesseMode
{
    // Checks the JesseMode voice effect end to end: sends a 440 Hz tone the way JesseMode sends the changed voice,
    // and listens to the mic the way Discord does (with effects), to see whether the tone comes out of it.
    static class ApoTest
    {
        // the layout of Shared in JesseApo.cpp
        const int Magic = 0, RateAt = 4, Active = 8, Written = 16, Beat = 24, ApoBeat = 32, ApoRate = 40, ApoCh = 44, ApoCalls = 48, ApoFed = 52, RingAt = 56, Ring = 32768;
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        static int Main(string[] a)
        {
            string mic = a.Length > 0 ? a[0] : "";
            AudioStream.RawMic = Array.IndexOf(a, "raw") > 0; // normally like Discord: the mic with its effects
            var cap = new AudioStream(mic, Devices.Capture, 1); // opening the mic is what starts the effect
            Console.WriteLine("mic opened: " + cap.Channels + " ch, device rate " + cap.DeviceRate + ", raw " + cap.IsRaw);

            MemoryMappedFile mm = null; MemoryMappedViewAccessor v = null; Exception why = null;
            for (int t = 0; t < 30 && v == null; t++)
            {
                try { mm = MemoryMappedFile.OpenExisting("Global\\JesseModeVoice"); v = mm.CreateViewAccessor(); } catch (Exception e) { why = e; Thread.Sleep(100); }
            }
            if (v == null) Console.WriteLine("shared memory: not found (" + why.GetType().Name + ": " + why.Message + ") - the effect did not start");
            else Stats(v, "before");
            if (Array.IndexOf(a, "listen") > 0) // only listen, like Discord: JesseMode is the one sending
            {
                long w0 = v != null ? v.ReadInt64(Written) : 0;
                Listen(cap, 2.0, "listening      ");
                if (v != null) Match(cap, v);
                if (v != null) { Snap(v, RingAt, v.ReadInt64(Written), "JesseMode sends"); Snap(v, TapAt, v.ReadInt64(TapWritten), "real mic (tap)  "); Console.WriteLine("tap: rate " + v.ReadInt32(TapRate) + ", written " + v.ReadInt64(TapWritten) + ", last " + (GetTickCount64() - (ulong)v.ReadInt64(TapBeat)) + " ms ago, for '" + new string(Enumerable.Range(0, 64).Select(i => v.ReadChar(TapWant + i * 2)).TakeWhile(ch => ch != 0).ToArray()) + "'"); }
                Listen(cap, 2.0, "listening      "); cap.Dispose();
                if (v != null) { Stats(v, "after"); Console.WriteLine("JesseMode sent " + (v.ReadInt64(Written) - w0) + " samples in 4 s, active " + v.ReadInt32(Active)); }
                return 0;
            }
            bool sending = false; long w = v != null ? v.ReadInt64(Written) : 0; double phase = 0;
            var stop = new ManualResetEvent(false);
            var sender = new Thread(delegate()
            {
                // timers tick about every 15.6 ms, so write by the clock: as many samples as time has passed, like a real audio stream
                var clock = System.Diagnostics.Stopwatch.StartNew(); long due = 0;
                while (!stop.WaitOne(5))
                {
                    if (v == null || !sending) { clock.Restart(); due = 0; continue; }
                    long target = clock.ElapsedTicks * 48000 / System.Diagnostics.Stopwatch.Frequency + 960; // 20 ms ahead
                    int n = (int)(target - due); if (n <= 0) continue; due = target;
                    for (int i = 0; i < n; i++) { v.Write(RingAt + (int)((w + i) & (Ring - 1)) * 4, (float)(0.3 * Math.Sin(phase))); phase += 2 * Math.PI * 440 / 48000; }
                    w += n; v.Write(Written, w); v.Write(Beat, (long)GetTickCount64()); v.Write(Active, 1);
                }
            }) { IsBackground = true, Priority = ThreadPriority.Highest };
            sender.Start();

            Listen(cap, 1.5, "mic alone      ");
            sending = true; Listen(cap, 3.0, "tone being sent"); sending = false;
            if (v != null) v.Write(Active, 0);
            Listen(cap, 1.0, "tone stopped   ");
            stop.Set(); cap.Dispose();
            if (v != null) Stats(v, "after");
            return 0;
        }

        const int TapRate = 131128, TapWritten = 131136, TapBeat = 131144, TapWant = 131152, TapAt = 131280;
        // The level and 440 Hz share of the last 0.3 s in one of the shared rings
        static void Snap(MemoryMappedViewAccessor v, int at, long end, string label)
        {
            int n = 14400; var b = new float[n];
            for (int i = 0; i < n; i++) b[i] = v.ReadSingle(at + (int)((end - n + i) & (Ring - 1)) * 4);
            double all = 0, c = 2 * Math.Cos(2 * Math.PI * 440 / 48000), q1 = 0, q2 = 0;
            for (int i = 0; i < n; i++) { all += b[i] * b[i]; double q0 = c * q1 - q2 + b[i]; q2 = q1; q1 = q0; }
            double tone = (q1 * q1 + q2 * q2 - c * q1 * q2) / (n / 2.0);
            Console.WriteLine(label + ": level " + Math.Sqrt(all / n).ToString("0.0000") + ", 440 Hz share " + (all > 0 ? Math.Min(1, tone / all) * 100 : 0).ToString("0") + "%");
        }

        // Is what the mic gives the same sound JesseMode sends? Records 1 s, then finds the best-matching
        // stretch of JesseMode's ring (normalised correlation over lags up to 0.4 s) and the gain between them.
        static void Match(AudioStream s, MemoryMappedViewAccessor v)
        {
            var got = new System.Collections.Generic.List<float>(60000);
            DateTime end = DateTime.UtcNow.AddSeconds(1.0);
            while (DateTime.UtcNow < end)
            {
                s.Event.WaitOne(100); IntPtr p; uint frames, flags; long dp, qpc;
                while (s.In.GetBuffer(out p, out frames, out flags, out dp, out qpc) == 0 && frames > 0)
                {
                    var buf = new float[frames * s.Channels]; if ((flags & 2) == 0) Marshal.Copy(p, buf, 0, buf.Length);
                    s.In.ReleaseBuffer(frames);
                    for (int i = 0; i < frames; i++) got.Add(buf[i * s.Channels]);
                }
            }
            long w = v.ReadInt64(Written); int m = 24000, span = 19200 + m + 4800;
            var ring = new float[span];
            for (int i = 0; i < span; i++) ring[i] = v.ReadSingle(RingAt + (int)((w - span + i) & (Ring - 1)) * 4);
            if (got.Count < m + 4800) { Console.WriteLine("match: too little recorded (" + got.Count + ")"); return; }
            var a = got.GetRange(got.Count - m - 2400, m).ToArray(); // a stretch ending 50 ms before the recording stopped
            double aa = 0; foreach (var x in a) aa += x * x;
            double best = 0; int bestLag = 0; double bestGain = 0;
            for (int lag = 0; lag + m <= span; lag += 2)
            {
                double ab = 0, bb = 0;
                for (int i = 0; i < m; i++) { double b = ring[lag + i]; ab += a[i] * b; bb += b * b; }
                double r = (aa > 0 && bb > 0) ? ab / Math.Sqrt(aa * bb) : 0;
                if (Math.Abs(r) > Math.Abs(best)) { best = r; bestLag = lag; bestGain = bb > 0 ? ab / bb : 0; }
            }
            Console.WriteLine("match: best correlation " + best.ToString("0.00") + " (1.00 = same sound), mic is the ring x" + bestGain.ToString("0.00") +
                ", mic level " + Math.Sqrt(aa / m).ToString("0.0000") + ", " + ((span - bestLag - m) / 48.0).ToString("0") + " ms from the ring's end");
        }

        static void Stats(MemoryMappedViewAccessor v, string when)
        {
            long beat = v.ReadInt64(ApoBeat); ulong now = GetTickCount64();
            Console.WriteLine(when + ": magic " + (v.ReadInt32(Magic) == 0x4A535631 ? "ok" : "unset") + ", effect last ran " + (beat == 0 ? "never" : (now - (ulong)beat) + " ms ago") +
                ", its format " + v.ReadInt32(ApoRate) + " Hz " + v.ReadInt32(ApoCh) + " ch, blocks " + v.ReadInt32(ApoCalls) + ", fed " + v.ReadInt32(ApoFed));
        }

        // How much of what the mic gives is the 440 Hz tone (Goertzel), and how loud it is
        static void Listen(AudioStream s, double secs, string label)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(secs); double tone = 0, all = 0; long n = 0; double c = 2 * Math.Cos(2 * Math.PI * 440 / 48000), q1 = 0, q2 = 0; int block = 0;
            while (DateTime.UtcNow < end)
            {
                s.Event.WaitOne(100); IntPtr p; uint frames, flags; long dp, qpc;
                while (s.In.GetBuffer(out p, out frames, out flags, out dp, out qpc) == 0 && frames > 0)
                {
                    var buf = new float[frames * s.Channels]; if ((flags & 2) == 0) Marshal.Copy(p, buf, 0, buf.Length);
                    s.In.ReleaseBuffer(frames);
                    for (int i = 0; i < frames; i++)
                    {
                        double x = buf[i * s.Channels]; all += x * x; n++;
                        double q0 = c * q1 - q2 + x; q2 = q1; q1 = q0;
                        if (++block == 4800) { tone += (q1 * q1 + q2 * q2 - c * q1 * q2) / (block / 2.0); q1 = q2 = 0; block = 0; }
                    }
                }
            }
            double rms = n > 0 ? Math.Sqrt(all / n) : 0, share = all > 0 ? Math.Min(1, tone / all) : 0;
            Console.WriteLine(label + ": level " + rms.ToString("0.0000") + ", 440 Hz share " + (share * 100).ToString("0") + "%");
        }
    }
}
