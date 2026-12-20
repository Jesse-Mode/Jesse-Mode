using System;

namespace JesseMode
{
    // Pitch-synchronous voice changer (TD-PSOLA). It finds the speaker's own pitch pulses and re-spaces them,
    // so pitch and throat size change strongly while consonants stay sharp. Delay: 48 ms.
    class Psola
    {
        const int M = 16384, K = M - 1, D = 2304, HMax = 1000, TMax = 740;
        const int Dec = 4, Win = 300, LagMin = 24, LagMax = 185;
        readonly float[] x = new float[M], y = new float[M];
        readonly double[] dec = new double[Win + LagMax], nsdf = new double[LagMax + 2];
        long wr = D; int cnt; double next = 1, prevMark, mark; bool markVoiced; int jump;
        double T = 360, pIn, pOut, makeup = 1;
        public bool Voiced; public double Pitch = 1, Formant = 1, FixedHz; // FixedHz > 0: monotone robot
        public double Hz { get { return Voiced ? 48000 / T : 0; } }

        public void Process(float[] b, int n)
        {
            for (int i = 0; i < n; i++)
            {
                double v = b[i];
                x[wr & K] = b[i]; wr++;
                pIn += (v * v - pIn) * 0.0001;
                if (++cnt >= 240) { cnt = 0; Detect(); }
                long o = wr - 1 - D;
                while (next <= o + HMax) Grain();
                double r = y[o & K]; y[o & K] = 0;
                pOut += (r * r - pOut) * 0.0001;
                if (pIn > 1e-7 && pOut > 1e-9) makeup += (Math.Max(0.4, Math.Min(3, Math.Sqrt(pIn / pOut))) - makeup) * 0.0002;
                b[i] = (float)(r * makeup);
            }
        }

        // McLeod pitch method on a 12 kHz copy of the newest 40 ms
        void Detect()
        {
            int len = Win + LagMax; long s = wr - len * Dec; double e = 0;
            for (int i = 0; i < len; i++)
            {
                double a = 0; for (int k = 0; k < Dec; k++) a += x[(s + i * Dec + k) & K];
                dec[i] = a / Dec; e += dec[i] * dec[i];
            }
            if (e / len < 1e-8) { Unvoice(); return; }
            double best = 0;
            for (int lag = LagMin - 1; lag <= LagMax; lag++)
            {
                double r = 0, m = 1e-12;
                for (int i = 0; i < Win; i++) { double p = dec[i], q = dec[i + lag]; r += p * q; m += p * p + q * q; }
                nsdf[lag] = 2 * r / m;
                if (lag >= LagMin && nsdf[lag] > best) best = nsdf[lag];
            }
            if (best < (Voiced ? 0.42 : 0.55)) { Unvoice(); return; }
            for (int lag = LagMin; lag < LagMax; lag++)
            {
                double c = nsdf[lag];
                if (c < 0.88 * best || c < nsdf[lag - 1] || c < nsdf[lag + 1]) continue;
                double den = nsdf[lag - 1] - 2 * c + nsdf[lag + 1], off = Math.Abs(den) < 1e-9 ? 0 : 0.5 * (nsdf[lag - 1] - nsdf[lag + 1]) / den;
                double t = (lag + off) * Dec;
                // ignore a single octave jump
                if (Voiced && (t > T * 1.5 || t < T / 1.5) && ++jump < 4) return;
                jump = 0; T = Voiced ? T + (t - T) * 0.7 : t; T = Math.Min(TMax, T); Voiced = true; return;
            }
            Unvoice();
        }
        void Unvoice() { Voiced = false; jump = 0; T = 360; }

        void NextMark()
        {
            prevMark = mark; double p = mark + T;
            if (!Voiced) { mark = p; markVoiced = false; return; }
            if (!markVoiced)
            {
                // speech starts: sit on the strongest pulse
                long bi = (long)p; double bv = -1;
                for (long i = (long)(p - T / 2); i <= (long)(p + T / 2); i++) { double a = Math.Abs(x[i & K]) + 0.5 * (Math.Abs(x[(i - 1) & K]) + Math.Abs(x[(i + 1) & K])); if (a > bv) { bv = a; bi = i; } }
                mark = bi; markVoiced = true; return;
            }
            // otherwise line up with the previous pulse
            long baseI = (long)Math.Round(p), from = (long)Math.Round(mark); int range = (int)(T * 0.18), half = (int)(T * 0.5); double best = double.MinValue; int bd = 0;
            for (int d = -range; d <= range; d++)
            {
                double r = 0, m = 1e-9;
                for (int k = -half; k <= half; k += 3) { double a = x[(from + k) & K], c = x[(baseI + d + k) & K]; r += a * c; m += c * c; }
                r /= Math.Sqrt(m); if (r > best) { best = r; bd = d; }
            }
            mark = baseI + bd;
        }

        void Grain()
        {
            if (mark < next - 4000) { mark = next - T; markVoiced = false; }
            while (mark + T * 0.5 < next) NextMark();
            double m = Math.Abs(prevMark - next) < Math.Abs(mark - next) ? prevMark : mark;
            double period = FixedHz > 0 ? 48000 / FixedHz : (Voiced ? T / Pitch : T);
            period = Math.Max(48, Math.Min(HMax, period));
            double half = Math.Min(T / Formant, HMax - 2);
            if (FixedHz > 0) half = Math.Max(half, Math.Min(period, HMax - 2)); // no gaps between robot pulses
            double g = Math.Sqrt(Math.Min(1.0, period / half));
            if (half > period && Math.Abs(half - period) < 1) g = 1;
            long c = (long)Math.Round(next); double frac = c - next; int h = (int)half;
            for (int j = -h; j <= h; j++)
            {
                double u = (j + frac) / half; if (u <= -1 || u >= 1) continue;
                double p = m + (j + frac) * Formant; long a = (long)Math.Floor(p); double f = p - a;
                double x0 = x[(a - 1) & K], x1 = x[a & K], x2 = x[(a + 1) & K], x3 = x[(a + 2) & K];
                double s = x1 + 0.5 * f * (x2 - x0 + f * (2 * x0 - 5 * x1 + 4 * x2 - x3 + f * (3 * (x1 - x2) + x3 - x0)));
                y[(c + j) & K] += (float)(s * g * (0.5 + 0.5 * Math.Cos(Math.PI * u)));
            }
            next += period;
        }
    }
}
