using System;
using System.Collections.Generic;
using System.Linq;

namespace JesseMode
{
    // Everything on the Mic page. Plain data: saved, shared and used as a preset.
    public class MicSet
    {
        public const int Bands = 10;
        public bool EqOn = true, AiOn, BgOn, ImpactOn, GateOn, GateAuto = true, CompOn;
        public double Ai = 60, Bg = 50, Impact = 50, GateDb = -60, CompThr = -24, CompRatio = 3, CompGain = 4;
        public double[] F = DefF(), G = new double[Bands], Q = DefQ();
        public static double[] DefF() { return new double[] { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 }; }
        public static double[] DefQ() { return Enumerable.Repeat(1.2, Bands).ToArray(); }
        public MicSet Copy() { var m = (MicSet)MemberwiseClone(); m.F = (double[])F.Clone(); m.G = (double[])G.Clone(); m.Q = (double[])Q.Clone(); return m; }
        static double Cl(double v, double a, double b, double d) { return double.IsNaN(v) ? d : Math.Max(a, Math.Min(b, v)); }
        static double[] Arr(double[] v, double[] d, double a, double b) { if (v == null || v.Length != Bands) return d; for (int i = 0; i < Bands; i++) v[i] = Cl(v[i], a, b, d[i]); return v; }
        public bool Same(MicSet o) { return Sig() == o.Sig(); }
        string Sig()
        {
            Func<double[], string> j = delegate(double[] a) { return string.Join(",", a.Select(x => Math.Round(x, 2).ToString())); };
            return string.Join("|", new object[] { EqOn, AiOn, BgOn, ImpactOn, GateOn, GateAuto, CompOn, Math.Round(Ai), Math.Round(Bg), Math.Round(Impact), Math.Round(GateDb), Math.Round(CompThr), Math.Round(CompRatio, 1), Math.Round(CompGain, 1), j(F), j(G), j(Q) });
        }
        public MicSet Fix()
        {
            F = Arr(F, DefF(), 20, 20000); G = Arr(G, new double[Bands], -12, 12); Q = Arr(Q, DefQ(), 0.3, 8);
            Ai = Cl(Ai, 0, 100, 60); Bg = Cl(Bg, 0, 100, 50); Impact = Cl(Impact, 0, 100, 50); GateDb = Cl(GateDb, -80, -10, -60); CompThr = Cl(CompThr, -60, 0, -24); CompRatio = Cl(CompRatio, 1, 20, 3); CompGain = Cl(CompGain, 0, 24, 4); return this;
        }
    }
    public class MicPreset { public string Id, Name, Img; public MicSet Set; }

    // Peaking filter (RBJ cookbook)
    class Peak
    {
        double b0 = 1, b1, b2, a1, a2, z1, z2;
        public void Set(double f, double gain, double q)
        {
            double A = Math.Pow(10, gain / 40), w = 2 * Math.PI * Math.Min(f, 23000) / 48000, al = Math.Sin(w) / (2 * q), c = Math.Cos(w), a0 = 1 + al / A;
            b0 = (1 + al * A) / a0; b1 = -2 * c / a0; b2 = (1 - al * A) / a0; a1 = b1; a2 = (1 - al / A) / a0;
        }
        public void Run(float[] b, int n) { for (int i = 0; i < n; i++) { double x = b[i], y = b0 * x + z1; z1 = b1 * x - a1 * y + z2; z2 = b2 * x - a2 * y; b[i] = (float)y; } if (double.IsNaN(z1) || double.IsInfinity(z1) || Math.Abs(z1) < 1e-15 && Math.Abs(z2) < 1e-15) z1 = z2 = 0; }
        public double Db(double f)
        {
            double w = 2 * Math.PI * f / 48000, c = Math.Cos(w), c2 = Math.Cos(2 * w), s = Math.Sin(w), s2 = Math.Sin(2 * w);
            double nr = b0 + b1 * c + b2 * c2, ni = b1 * s + b2 * s2, dr = 1 + a1 * c + a2 * c2, di = a1 * s + a2 * s2; return 10 * Math.Log10(Math.Max(1e-9, (nr * nr + ni * ni) / (dr * dr + di * di)));
        }
    }

    // What the Mic page shows is measured here, on the real signal: the room noise, how much of it the cleaning removed,
    // and how far the voice stands above the noise (signal-to-noise ratio) before and after the cleaning.
    class MicMeter
    {
        double floor = -1, qIn, qOut, sIn, sOut; int quietN, speechN;
        public volatile float RoomDb = -120, CutDb, SnrIn, SnrOut; public volatile bool Ready;
        // pin: mean power of a block as it came from the microphone; pout: the same block after noise removal and the equalizer
        public void Push(double pin, double pout)
        {
            if (pin <= 1e-14) return; // muted or silent device: nothing to learn
            // the room level: follows the quietest blocks down at once, creeps up about 1 dB a second
            if (floor < 0 || pin < floor) floor = pin; else floor *= 1.0023;
            if (pin < floor * 2.5) { quietN++; double k = quietN < 20 ? 0.2 : 0.03; qIn += (pin - qIn) * k; qOut += (pout - qOut) * k; }
            else if (pin > floor * 10) { speechN++; double k = speechN < 20 ? 0.2 : 0.02; sIn += (pin - sIn) * k; sOut += (pout - sOut) * k; }
            RoomDb = (float)(10 * Math.Log10(Math.Max(1e-12, qIn)));
            CutDb = (float)Math.Max(0, Math.Min(60, 10 * Math.Log10(Math.Max(1e-12, qIn) / Math.Max(1e-12, qOut))));
            // the voice alone: what a speech block holds minus the noise that rides under it
            SnrIn = (float)Math.Max(0, Math.Min(80, 10 * Math.Log10(Math.Max(1e-12, sIn - qIn) / Math.Max(1e-12, qIn))));
            SnrOut = (float)Math.Max(0, Math.Min(80, 10 * Math.Log10(Math.Max(1e-12, sOut - qOut) / Math.Max(1e-12, qOut))));
            Ready = quietN >= 30 && speechN >= 30;
        }
        public void Reset() { floor = -1; qIn = qOut = sIn = sOut = 0; quietN = speechN = 0; Ready = false; }
    }

    // Live microphone processing. Set from the window thread, run from the audio thread.
    class MicFx
    {
        volatile MicSet want; MicSet cur; readonly Peak[] eq = new Peak[MicSet.Bands]; Denoiser dn; bool dnOn;
        readonly float[] frame = new float[480]; float[] q = new float[4096]; int fill, qr, qn; double env2; float lim = 1; public volatile float Reduction, Speech, Limiting;
        readonly Biquad hpA = new Biquad(), hpB = new Biquad();
        public readonly MicMeter Meter = new MicMeter();
        public MicFx() { hpA.HighPass(110, 0.707); hpB.HighPass(110, 0.707); for (int i = 0; i < eq.Length; i++) eq[i] = new Peak(); }
        public void Set(MicSet s) { if (s != null && s.AiOn) Denoiser.LoadModel(); want = s == null ? null : s.Copy(); }
        // The audio thread reads this one object for a whole block
        public MicSet Begin()
        {
            var w = want; if (w != cur) { cur = w; if (w != null) for (int i = 0; i < eq.Length; i++) eq[i].Set(w.F[i], w.G[i], w.Q[i]); }
            return cur;
        }
        static double Power(float[] b, int n) { double s = 0; for (int i = 0; i < n; i++) s += (double)b[i] * b[i]; return n == 0 ? 0 : s / n; }
        public void Clean(MicSet s, float[] b, int n)
        {
            double pin = Power(b, n);
            // "Background" also runs after the network: it takes out the steady fan or hum the network leaves under the voice
            bool bg = s.BgOn, im = s.ImpactOn && !s.AiOn, on = s.AiOn || bg || im;
            if (on != dnOn) { dnOn = on; fill = 0; qr = qn = 0; dn = null; Speech = 0; if (on) { if (s.AiOn) Denoiser.LoadModel(); dn = new Denoiser(); } }
            // With noise removal on, cut the deep rumble under the voice (fans, hum, desk knocks): 12 dB per octave below 110 Hz
            if (on) { hpA.Process(b, n); hpB.Process(b, n); }
            if (on)
            {
                if (s.AiOn) Denoiser.LoadModel();
                // the strength slider runs from a light touch (Min) to the deepest cut (Max)
                float ai = s.AiOn ? Math.Max(.01f, (float)s.Ai / 100) : 0;
                if (q.Length < qn + n + 960) { var nq = new float[(qn + n + 960) * 2]; for (int i = 0; i < qn; i++) nq[i] = q[(qr + i) % q.Length]; q = nq; qr = 0; }
                for (int i = 0; i < n; i++)
                {
                    frame[fill++] = b[i];
                    if (fill == 480) { fill = 0; Speech = dn.Frame(frame, 0, ai, bg ? (float)s.Bg / 100 : 0, im ? (float)s.Impact / 100 : 0); for (int k = 0; k < 480; k++) q[(qr + qn + k) % q.Length] = frame[k]; qn += 480; }
                }
                // blocks that are not 10 ms: wait once with silence, then there is always enough
                int miss = Math.Max(0, n - qn), take = n - miss; for (int i = 0; i < miss; i++) b[i] = 0;
                for (int i = 0; i < take; i++) { b[miss + i] = q[qr]; qr = (qr + 1) % q.Length; } qn -= take;
            }
            if (s.EqOn) for (int i = 0; i < eq.Length; i++) if (Math.Abs(s.G[i]) > 0.05) eq[i].Run(b, n);
            Meter.Push(pin, Power(b, n));
        }
        // Soft-knee compressor on the voice's loudness (RMS, not single peaks), so it rides the level smoothly instead of pumping
        public void Compress(MicSet s, float[] b, int n)
        {
            if (!s.CompOn) { Reduction = 0; return; }
            double thr = s.CompThr, slope = 1 / s.CompRatio - 1, mk = Math.Pow(10, s.CompGain / 20); const double knee = 6; double worst = 0;
            for (int i = 0; i < n; i++)
            {
                double x = b[i], p = x * x; env2 += (p - env2) * (p > env2 ? .0042 : .00021); // about 5 ms attack, 100 ms release
                double over = 10 * Math.Log10(env2 + 1e-12) + 3 - thr, gr; // +3 dB: RMS of speech sits about 3 dB under its peaks
                if (over <= -knee / 2) gr = 0; else if (over < knee / 2) { double t = over + knee / 2; gr = slope * t * t / (2 * knee); } else gr = slope * over;
                if (gr < worst) worst = gr; b[i] = (float)(x * Math.Pow(10, gr / 20) * mk);
            }
            if (env2 < 1e-14) env2 = 0; Reduction = (float)-worst;
        }
        // The last step: nothing leaves above -1 dBFS, so loud laughs and shouts are never clipped into crackle
        public void Limit(float[] b, int n)
        {
            const float ceil = 0.891f; float worst = 1;
            for (int i = 0; i < n; i++)
            {
                float a = Math.Abs(b[i]), want = a > ceil ? ceil / a : 1;
                if (want < lim) lim = want; else lim = Math.Min(want, lim + (1 - lim) * .0015f); // instant catch, about 15 ms to let go
                if (lim < worst) worst = lim; b[i] *= lim;
            }
            if (lim > .99999f) lim = 1; Limiting = (float)(-20 * Math.Log10(Math.Max(1e-4f, worst)));
        }
    }

    // Ready-made microphone settings. The equalizer curves follow the usual broadcast practice:
    // take the rumble out under the voice, trim the boxy or nasal middle, and lift the presence (2-5 kHz) where words become clear.
    static class MicLib
    {
        static MicPreset P(string id, string name, string img, double[] g, Action<MicSet> more)
        {
            var s = new MicSet { G = g ?? new double[MicSet.Bands], AiOn = true, Ai = 60, BgOn = true, GateOn = true }; if (more != null) more(s); return new MicPreset { Id = id, Name = L.T(name), Img = img, Set = s };
        }
        //                                       31    62   125   250   500    1k    2k    4k    8k   16k
        public static List<MicPreset> All()
        {
            return new List<MicPreset> {
                P("m_flat", "مخصص", "natural", null, null), // the user's own: first in the list
                P("m_natural", "متوازن", "natural", new double[] { -6, -3, 0, 0, -1, 0, 1.5, 2, 1.5, .5 }, delegate(MicSet s) { s.CompOn = true; s.CompThr = -22; s.CompRatio = 2.5; s.CompGain = 3; }),
                P("m_cast_hi", "بث إذاعي - صوت حاد", "v_studio", new double[] { -8, -3, 1.5, 1, -1.5, 0, 1.5, 3, 2.5, 1.5 }, delegate(MicSet s) { s.CompOn = true; s.CompThr = -26; s.CompRatio = 4; s.CompGain = 6; }),
                P("m_cast_lo", "بث إذاعي - صوت غليظ", "v_narrator", new double[] { -5, 1.5, 3, .5, -2, -.5, 1.5, 3, 2, 1 }, delegate(MicSet s) { s.CompOn = true; s.CompThr = -26; s.CompRatio = 4; s.CompGain = 6; }),
                P("m_clear_hi", "وضوح - صوت حاد", "v_female", new double[] { -10, -6, -2, -1, -1, .5, 2.5, 4, 3, 1 }, delegate(MicSet s) { s.CompOn = true; }),
                P("m_clear_lo", "وضوح - صوت غليظ", "v_male", new double[] { -8, -4, -1, -2, -1.5, .5, 3, 4, 2.5, 1 }, delegate(MicSet s) { s.CompOn = true; }),
                P("m_deep", "صوت عميق", "v_deep", new double[] { -3, 3, 4.5, 2, 0, -1, -1, 0, 0, -1 }, delegate(MicSet s) { s.CompOn = true; s.CompThr = -24; s.CompRatio = 3; s.CompGain = 4; }),
                P("m_nasal", "أقل خنّة", "v_whisper", new double[] { -6, -2, 0, 0, -2.5, -4, -1, 1, 1, 0 }, delegate(MicSet s) { s.Q[4] = 1.6; s.Q[5] = 1.8; }),
                P("m_walkie", "جهاز لاسلكي", "v_radio", new double[] { -12, -12, -9, -3, 2, 4, 4, -4, -12, -12 }, delegate(MicSet s) { s.CompOn = true; s.CompThr = -30; s.CompRatio = 6; s.CompGain = 8; }),
                P("m_game", "لاعب في الفريق", "v_8bit", new double[] { -10, -8, -4, -2, 0, 1.5, 4, 4, 1, -2 }, delegate(MicSet s) { s.CompOn = true; s.Ai = 80; }),
                P("m_loud", "غرفة مزعجة", "v_rage", new double[] { -10, -8, -3, 0, 0, .5, 2, 2, 0, -3 }, delegate(MicSet s) { s.Ai = 100; }),
                P("m_keys", "لوحة مفاتيح صاخبة", "b_boom", new double[] { -4, -2, 0, 0, 0, 0, 1, 0, -2, -4 }, delegate(MicSet s) { s.Ai = 90; }),
                P("m_soft", "تخفيف حرف السين", "v_choir", new double[] { 0, 0, 0, 0, 0, 0, 0, -2, -5, -3 }, null),
                P("m_off", "بدون أي معالجة", "b_gameover", null, delegate(MicSet s) { s.AiOn = s.BgOn = s.GateOn = s.EqOn = false; }),
            };
        }
        public static MicSet Default() { return All().First(x => x.Id == "m_natural").Set.Copy(); }
    }
}
