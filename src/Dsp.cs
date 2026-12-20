using System;

namespace JesseMode
{
    class Fft
    {
        readonly int n; readonly double[] cos, sin; readonly int[] rev;
        public Fft(int n)
        {
            this.n = n; cos = new double[n / 2]; sin = new double[n / 2]; rev = new int[n];
            for (int i = 0; i < n / 2; i++) { cos[i] = Math.Cos(2 * Math.PI * i / n); sin[i] = Math.Sin(2 * Math.PI * i / n); }
            int bits = 0; while ((1 << bits) < n) bits++;
            for (int i = 0; i < n; i++) { int r = 0; for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b); rev[i] = r; }
        }
        // Unnormalised. inverse=true flips the sign of the exponent.
        public void Run(double[] re, double[] im, bool inverse)
        {
            for (int i = 0; i < n; i++)
            {
                int j = rev[i];
                if (j > i) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int size = 2; size <= n; size <<= 1)
            {
                int half = size >> 1, step = n / size;
                for (int s = 0; s < n; s += size)
                    for (int k = 0, w = 0; k < half; k++, w += step)
                    {
                        double wr = cos[w], wi = inverse ? sin[w] : -sin[w];
                        int a = s + k, b = a + half;
                        double xr = re[b] * wr - im[b] * wi, xi = re[b] * wi + im[b] * wr;
                        re[b] = re[a] - xr; im[b] = im[a] - xi; re[a] += xr; im[a] += xi;
                    }
            }
        }
    }

    // Phase vocoder with independent pitch and formant control, plus robot and whisper modes.
    class Shifter
    {
        const int N = 2048, H = 256, Half = N / 2;
        const double TwoPi = 2 * Math.PI;
        readonly Fft fft = new Fft(N);
        readonly double[] win = new double[N], re = new double[N], im = new double[N];
        readonly double[] cr = new double[N], ci = new double[N];
        readonly double[] lastPhase = new double[Half + 1], sumPhase = new double[Half + 1];
        readonly double[] mag = new double[Half + 1], freq = new double[Half + 1], env = new double[Half + 1];
        readonly double[] sMag = new double[Half + 1], sFreq = new double[Half + 1];
        readonly float[] inFifo = new float[N]; readonly double[] acc = new double[N]; readonly float[] outFifo = new float[H];
        readonly Random rnd = new Random(7);
        int pos = N - H, frame; double pIn, pOut, makeup = 1;
        public double Pitch = 1, Formant = 1; public int Mode;

        public Shifter() { for (int i = 0; i < N; i++) win[i] = 0.5 - 0.5 * Math.Cos(TwoPi * i / N); }

        public void Reset()
        {
            Array.Clear(lastPhase, 0, lastPhase.Length); Array.Clear(sumPhase, 0, sumPhase.Length);
            Array.Clear(inFifo, 0, N); Array.Clear(acc, 0, N); Array.Clear(outFifo, 0, H); pos = N - H;
        }

        public void Process(float[] b, int n)
        {
            for (int i = 0; i < n; i++)
            {
                double xi = b[i]; inFifo[pos] = b[i]; pIn += (xi * xi - pIn) * 0.0001;
                double yo = outFifo[pos - (N - H)]; pOut += (yo * yo - pOut) * 0.0001; b[i] = (float)(yo * makeup);
                if (++pos >= N)
                {
                    pos = N - H;
                    Frame();
                    // Keep loudness close to the original whatever the pitch
                    if (pIn > 1e-6 && pOut > 1e-9) makeup += (Math.Max(0.4, Math.Min(3.5, Math.Sqrt(pIn / pOut))) - makeup) * 0.05;
                    for (int k = 0; k < H; k++) outFifo[k] = (float)acc[k];
                    Array.Copy(acc, H, acc, 0, N - H); Array.Clear(acc, N - H, H);
                    Array.Copy(inFifo, H, inFifo, 0, N - H);
                }
            }
        }

        static double Wrap(double p) { return p - TwoPi * Math.Round(p / TwoPi); }

        void Frame()
        {
            frame++;
            if (Mode == 1 && (frame & 1) == 1) return; // robot: one pulse every 512 samples (~94 Hz)

            for (int i = 0; i < N; i++) { re[i] = inFifo[i] * win[i]; im[i] = 0; }
            fft.Run(re, im, false);
            const double expect = TwoPi * H / N;
            for (int k = 0; k <= Half; k++)
            {
                double m = Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
                double ph = Math.Atan2(im[k], re[k]);
                double d = Wrap(ph - lastPhase[k] - k * expect);
                lastPhase[k] = ph;
                mag[k] = m; freq[k] = k + d / expect; // in bins
            }

            if ((frame & 1) == 0) { // envelope changes slowly: every second frame is enough
            // Spectral envelope (formants) by cepstral smoothing
            for (int k = 0; k <= Half; k++) { cr[k] = Math.Log(mag[k] + 1e-5); ci[k] = 0; }
            for (int k = Half + 1; k < N; k++) { cr[k] = cr[N - k]; ci[k] = 0; }
            fft.Run(cr, ci, false);
            const int L = 110;
            for (int i = 0; i < N; i++)
            {
                int q = i <= Half ? i : N - i;
                double w = q >= L ? 0 : (q < L / 2 ? 1 : 0.5 + 0.5 * Math.Cos(Math.PI * (q - L / 2) / (L / 2.0)));
                cr[i] *= w / N; ci[i] = 0;
            }
            fft.Run(cr, ci, true);
            for (int k = 0; k <= Half; k++) env[k] = cr[k];
            }

            Array.Clear(sMag, 0, Half + 1); Array.Clear(sFreq, 0, Half + 1);
            for (int k = 0; k <= Half; k++)
            {
                int t = (int)(k * Pitch + 0.5);
                if (t > Half) break;
                double exc = mag[k] * Math.Exp(-env[k]);
                // Strongest contributor owns the frequency of the target bin
                if (exc > sMag[t]) sFreq[t] = freq[k] * Pitch;
                sMag[t] += exc;
            }
            for (int k = 0; k <= Half; k++)
            {
                double src = k / Formant; int a = (int)src;
                double e;
                if (a >= Half) e = -20; else { double f = src - a; e = env[a] * (1 - f) + env[a + 1] * f; }
                sMag[k] *= Math.Exp(e);
            }

            for (int k = 0; k <= Half; k++)
            {
                double m = sMag[k], ph;
                if (Mode == 1) { re[k] = (k & 1) == 0 ? m : -m; im[k] = 0; continue; }
                if (Mode == 2) ph = rnd.NextDouble() * TwoPi;
                else { sumPhase[k] = Wrap(sumPhase[k] + sFreq[k] * expect); ph = sumPhase[k]; }
                re[k] = m * Math.Cos(ph); im[k] = m * Math.Sin(ph);
            }
            im[0] = 0; im[Half] = 0; re[0] = 0;
            for (int k = Half + 1; k < N; k++) { re[k] = re[N - k]; im[k] = -im[N - k]; }
            fft.Run(re, im, true);
            double g = Mode == 1 ? 1.6 / (1.5 * N) : (Mode == 2 ? 2.4 / (3.0 * N) : 1.0 / (3.0 * N));
            for (int i = 0; i < N; i++) acc[i] += re[i] * win[i] * g;
        }
    }

    class Biquad
    {
        double b0 = 1, b1, b2, a1, a2, z1, z2;
        public bool On;
        public void Reset() { z1 = z2 = 0; }
        void Set(double B0, double B1, double B2, double A0, double A1, double A2)
        { b0 = B0 / A0; b1 = B1 / A0; b2 = B2 / A0; a1 = A1 / A0; a2 = A2 / A0; On = true; }
        static double W(double f) { return 2 * Math.PI * Math.Min(f, 22000) / 48000; }
        public void LowPass(double f, double q) { double w = W(f), al = Math.Sin(w) / (2 * q), c = Math.Cos(w); Set((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + al, -2 * c, 1 - al); }
        public void HighPass(double f, double q) { double w = W(f), al = Math.Sin(w) / (2 * q), c = Math.Cos(w); Set((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + al, -2 * c, 1 - al); }
        public void Peak(double f, double q, double db) { double A = Math.Pow(10, db / 40), w = W(f), al = Math.Sin(w) / (2 * q), c = Math.Cos(w); Set(1 + al * A, -2 * c, 1 - al * A, 1 + al / A, -2 * c, 1 - al / A); }
        public void Shelf(double f, double db, bool high)
        {
            double A = Math.Pow(10, db / 40), w = W(f), c = Math.Cos(w), s = Math.Sin(w), al = s / 2 * Math.Sqrt(2), q = 2 * Math.Sqrt(A) * al;
            if (high) Set(A * ((A + 1) + (A - 1) * c + q), -2 * A * ((A - 1) + (A + 1) * c), A * ((A + 1) + (A - 1) * c - q), (A + 1) - (A - 1) * c + q, 2 * ((A - 1) - (A + 1) * c), (A + 1) - (A - 1) * c - q);
            else Set(A * ((A + 1) - (A - 1) * c + q), 2 * A * ((A - 1) - (A + 1) * c), A * ((A + 1) - (A - 1) * c - q), (A + 1) + (A - 1) * c + q, -2 * ((A - 1) + (A + 1) * c), (A + 1) + (A - 1) * c - q);
        }
        public void Process(float[] b, int n)
        {
            if (!On) return;
            for (int i = 0; i < n; i++)
            {
                double x = b[i], y = b0 * x + z1;
                z1 = b1 * x - a1 * y + z2; z2 = b2 * x - a2 * y;
                b[i] = (float)y;
            }
            if (Math.Abs(z1) < 1e-20) z1 = 0; if (Math.Abs(z2) < 1e-20) z2 = 0;
        }
    }

    class DelayLine
    {
        readonly float[] d; int w;
        public DelayLine(int size) { d = new float[size]; }
        public void Clear() { Array.Clear(d, 0, d.Length); }
        public void Write(float x) { d[w] = x; if (++w >= d.Length) w = 0; }
        // delay in samples behind the most recently written one
        public float Read(double delay)
        {
            double p = w - 1 - delay; while (p < 0) p += d.Length;
            int a = (int)p; float f = (float)(p - a); if (a >= d.Length) a -= d.Length;
            int b = a + 1; if (b >= d.Length) b = 0;
            return d[a] * (1 - f) + d[b] * f;
        }
    }

    class Reverb
    {
        static readonly int[] cs = { 1215, 1293, 1390, 1476, 1548, 1623, 1695, 1760 }, asz = { 605, 480, 371, 245 };
        readonly float[][] c = new float[8][], a = new float[4][]; readonly int[] ci = new int[8], ai = new int[4]; readonly float[] lp = new float[8];
        public Reverb() { for (int i = 0; i < 8; i++) c[i] = new float[cs[i]]; for (int i = 0; i < 4; i++) a[i] = new float[asz[i]]; }
        public void Clear() { foreach (var x in c) Array.Clear(x, 0, x.Length); foreach (var x in a) Array.Clear(x, 0, x.Length); Array.Clear(lp, 0, 8); }
        public void Process(float[] b, int n, double amount)
        {
            float fb = (float)(0.75 + 0.2 * amount), wet = (float)amount * 0.75f, dry = 1 - (float)amount * 0.45f;
            for (int i = 0; i < n; i++)
            {
                float x = b[i] * 0.035f + 1e-18f, y = 0;
                for (int k = 0; k < 8; k++)
                {
                    float o = c[k][ci[k]]; y += o;
                    lp[k] = o * 0.75f + lp[k] * 0.25f;
                    c[k][ci[k]] = x + lp[k] * fb;
                    if (++ci[k] >= c[k].Length) ci[k] = 0;
                }
                for (int k = 0; k < 4; k++)
                {
                    float o = a[k][ai[k]], v = y + o * 0.5f;
                    a[k][ai[k]] = v; y = o - v * 0.5f;
                    if (++ai[k] >= a[k].Length) ai[k] = 0;
                }
                b[i] = b[i] * dry + y * wet * 2.2f;
            }
        }
    }

    // The whole effect chain for one voice.
    class VoiceChain
    {
        const double SR = 48000;
        readonly double[] p;
        readonly Shifter sh = new Shifter(); readonly Psola ps = new Psola(); readonly bool useShift;
        readonly Biquad bass = new Biquad(), mid = new Biquad(), treb = new Biquad(), hp1 = new Biquad(), hp2 = new Biquad(), lp1 = new Biquad(), lp2 = new Biquad();
        readonly DelayLine vib = new DelayLine(4096), cho = new DelayLine(4096), echo = new DelayLine(48000);
        readonly Reverb rev = new Reverb(); readonly Random rnd = new Random(3);
        double phRing, phVib, phCh, phTr, hold; float held, env;

        public VoiceChain(double[] param)
        {
            p = (double[])param.Clone();
            sh.Pitch = Math.Pow(2, p[Prm.Pitch] / 12); sh.Formant = Math.Pow(2, p[Prm.Formant] / 12); sh.Mode = (int)Math.Round(p[Prm.Mode]);
            useShift = Math.Abs(p[Prm.Pitch]) > 0.01 || Math.Abs(p[Prm.Formant]) > 0.01 || sh.Mode != 0;
            ps.Pitch = sh.Pitch; ps.Formant = sh.Formant; if (sh.Mode == 1) ps.FixedHz = 105 * sh.Pitch;
            if (Math.Abs(p[Prm.Bass]) > 0.05) bass.Shelf(200, p[Prm.Bass], false);
            if (Math.Abs(p[Prm.Mid]) > 0.05) mid.Peak(1200, 0.7, p[Prm.Mid]);
            if (Math.Abs(p[Prm.Treble]) > 0.05) treb.Shelf(4000, p[Prm.Treble], true);
            if (p[Prm.LowCut] > 20) { hp1.HighPass(p[Prm.LowCut], 0.707); hp2.HighPass(p[Prm.LowCut], 0.707); }
            if (p[Prm.HighCut] < 19500) { lp1.LowPass(p[Prm.HighCut], 0.707); lp2.LowPass(p[Prm.HighCut], 0.707); }
        }

        public void Process(float[] b, int n)
        {
            if (useShift) { if (sh.Mode == 2) sh.Process(b, n); else ps.Process(b, n); }

            double ringMix = p[Prm.RingMix] / 100;
            if (ringMix > 0.005 && p[Prm.RingHz] > 0.5)
            {
                double inc = 2 * Math.PI * p[Prm.RingHz] / SR;
                for (int i = 0; i < n; i++) { b[i] = (float)(b[i] * (1 - ringMix + ringMix * Math.Sin(phRing) * 1.3)); phRing += inc; }
                phRing %= 2 * Math.PI;
            }
            double vd = p[Prm.VibDepth] / 100;
            if (vd > 0.005 && p[Prm.VibRate] > 0.05)
            {
                double inc = 2 * Math.PI * p[Prm.VibRate] / SR, depth = vd * 180;
                for (int i = 0; i < n; i++) { vib.Write(b[i]); b[i] = vib.Read(depth * (1 + Math.Sin(phVib)) + 1); phVib += inc; }
                phVib %= 2 * Math.PI;
            }
            double ch = p[Prm.Chorus] / 100;
            if (ch > 0.005)
            {
                double inc = 2 * Math.PI * 0.8 / SR;
                for (int i = 0; i < n; i++)
                {
                    cho.Write(b[i]);
                    float w = cho.Read(700 + 200 * Math.Sin(phCh)) + cho.Read(1050 + 230 * Math.Sin(phCh * 1 + 2.1)) + cho.Read(1400 + 260 * Math.Sin(phCh + 4.2));
                    b[i] = (float)(b[i] * (1 - 0.4 * ch) + w * 0.45 * ch); phCh += inc;
                }
                phCh %= 2 * Math.PI;
            }
            double dist = p[Prm.Dist] / 100;
            if (dist > 0.005)
            {
                double drive = 1 + dist * 30, post = 1 / (1 + dist * 2.2);
                for (int i = 0; i < n; i++) b[i] = (float)(Math.Tanh(b[i] * drive) * post);
            }
            double crush = p[Prm.Crush] / 100;
            if (crush > 0.005)
            {
                double step = 1 + crush * 22, lv = Math.Pow(2, 11 - crush * 7);
                for (int i = 0; i < n; i++) { hold += 1; if (hold >= step) { hold -= step; held = (float)(Math.Round(b[i] * lv) / lv); } b[i] = held; }
            }
            bass.Process(b, n); mid.Process(b, n); treb.Process(b, n);
            hp1.Process(b, n); hp2.Process(b, n); lp1.Process(b, n); lp2.Process(b, n);

            double noise = p[Prm.Noise] / 100;
            if (noise > 0.005)
                for (int i = 0; i < n; i++)
                {
                    float a = Math.Abs(b[i]); env = a > env ? a : env * 0.9996f; // static follows speech so silence stays quiet
                    b[i] += (float)((rnd.NextDouble() * 2 - 1) * noise * (0.004 + env * 0.35));
                }
            double td = p[Prm.TremDepth] / 100;
            if (td > 0.005 && p[Prm.TremRate] > 0.05)
            {
                double inc = 2 * Math.PI * p[Prm.TremRate] / SR;
                for (int i = 0; i < n; i++) { b[i] *= (float)(1 - td * (0.5 + 0.5 * Math.Sin(phTr))); phTr += inc; }
                phTr %= 2 * Math.PI;
            }
            double em = p[Prm.EchoMix] / 100;
            if (em > 0.005 && p[Prm.EchoMs] > 1)
            {
                double dl = Math.Min(47000, p[Prm.EchoMs] * 48); float fb = (float)(Math.Min(85, p[Prm.EchoFb]) / 100);
                for (int i = 0; i < n; i++) { float e = echo.Read(dl); echo.Write(b[i] + e * fb); b[i] += (float)(e * em); }
            }
            double rv = p[Prm.Reverb] / 100;
            if (rv > 0.005) rev.Process(b, n, rv);
            float vol = (float)(p[Prm.Volume] / 100);
            for (int i = 0; i < n; i++) b[i] *= vol;
        }
    }

    static class Prm
    {
        public const int Pitch = 0, Formant = 1, Mode = 2, Volume = 3, Bass = 4, Mid = 5, Treble = 6, LowCut = 7, HighCut = 8, Dist = 9, Crush = 10,
            RingHz = 11, RingMix = 12, Chorus = 13, VibRate = 14, VibDepth = 15, TremRate = 16, TremDepth = 17, EchoMs = 18, EchoFb = 19, EchoMix = 20, Reverb = 21, Noise = 22, Count = 23;

        public class Def { public string Group, Name, Unit; public double Min, Max, Default; public Def(string g, string n, string u, double a, double b, double d) { Group = g; Name = n; Unit = u; Min = a; Max = b; Default = d; } }
        public static readonly Def[] Defs = {
            new Def("الأساسي","حدّة الصوت","نغمة",-24,24,0), new Def("الأساسي","حجم الحنجرة","نغمة",-12,12,0), new Def("الأساسي","النمط","mode",0,2,0),
            new Def("الأساسي","مستوى الصوت","%",0,200,100),
            new Def("المعادل","الجهير (Bass)","dB",-12,12,0), new Def("المعادل","الوسط (Mid)","dB",-12,12,0), new Def("المعادل","الحاد (Treble)","dB",-12,12,0),
            new Def("المعادل","قطع المنخفض","Hz",0,1500,0), new Def("المعادل","قطع المرتفع","Hz",1000,20000,20000),
            new Def("تشويه","تشويه","%",0,100,0), new Def("تشويه","صوت رقمي","%",0,100,0),
            new Def("تشويه","تردد معدني","Hz",0,1000,0), new Def("تشويه","قوة المعدني","%",0,100,0),
            new Def("حركة","جوقة","%",0,100,0), new Def("حركة","سرعة الاهتزاز","Hz",0,15,0), new Def("حركة","قوة الاهتزاز","%",0,100,0),
            new Def("حركة","سرعة الرجفة","Hz",0,20,0), new Def("حركة","قوة الرجفة","%",0,100,0),
            new Def("مكان","زمن الصدى","ms",0,800,0), new Def("مكان","تكرار الصدى","%",0,85,0), new Def("مكان","قوة الصدى","%",0,100,0),
            new Def("مكان","اتساع المكان","%",0,100,0), new Def("مكان","تشويش راديو","%",0,100,0) };

        public static double[] Defaults() { var a = new double[Count]; for (int i = 0; i < Count; i++) a[i] = Defs[i].Default; return a; }
        // Overall effect strength: 0 = natural voice, 1 = as designed, above 1 pushes pitch and throat further
        public static double[] Scale(double[] p, double s)
        {
            var a = Defaults();
            for (int i = 0; i < Count; i++)
            {
                double k = i == Pitch || i == Formant ? s : Math.Min(1, s);
                if (i == Mode || i == RingHz || i == EchoMs || i == VibRate || i == TremRate) a[i] = s < 0.05 ? a[i] : p[i];
                else a[i] += (p[i] - a[i]) * k;
            }
            return Sanitize(a);
        }
        public static double[] Sanitize(double[] src)
        {
            var a = Defaults(); if (src == null) return a;
            for (int i = 0; i < Count && i < src.Length; i++)
                if (!double.IsNaN(src[i]) && !double.IsInfinity(src[i])) a[i] = Math.Max(Defs[i].Min, Math.Min(Defs[i].Max, src[i]));
            return a;
        }
    }
}
