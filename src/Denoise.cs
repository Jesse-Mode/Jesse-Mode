using System;
using System.IO;
using System.Numerics;
using System.Reflection;

namespace JesseMode
{
    // Complex FFT of 960 points (4*4*4*3*5). Not normalised.
    class Fft960
    {
        public const int N = 960;
        static readonly int[] F = { 4, 4, 4, 3, 5 };
        static readonly float[] C = new float[N], S = new float[N]; static readonly int[] Order = new int[N];
        static Fft960() { for (int i = 0; i < N; i++) { C[i] = (float)Math.Cos(2 * Math.PI * i / N); S[i] = (float)-Math.Sin(2 * Math.PI * i / N); } Sort(0, 1, 0, N, 0); }
        static void Sort(int io, int st, int oo, int n, int lev) { if (n == 1) { Order[oo] = io; return; } int p = F[lev], m = n / p; for (int q = 0; q < p; q++) Sort(io + q * st, st * p, oo + q * m, m, lev + 1); }
        // Forward: inr/ini -> outr/outi
        public unsafe void Run(float[] inr, float[] ini, float[] outr, float[] outi)
        {
            fixed (float* ir = inr, ii = ini, or = outr, oi = outi, c = C, s = S) fixed (int* at = Order)
            {
                const float c1 = 0.309016994f, c2 = -0.809016994f, s1 = 0.951056516f, s2 = 0.587785252f, h = 0.866025404f;
                for (int i = 0; i < N; i += 5) // groups of 5, straight from the input
                {
                    int x0 = at[i], x1 = at[i + 1], x2 = at[i + 2], x3 = at[i + 3], x4 = at[i + 4];
                    float a0 = ir[x0], b0 = ii[x0], pr = ir[x1] + ir[x4], pi = ii[x1] + ii[x4], dr = ir[x1] - ir[x4], di = ii[x1] - ii[x4], qr = ir[x2] + ir[x3], qi = ii[x2] + ii[x3], er = ir[x2] - ir[x3], ei = ii[x2] - ii[x3];
                    float m1r = a0 + c1 * pr + c2 * qr, m1i = b0 + c1 * pi + c2 * qi, m2r = a0 + c2 * pr + c1 * qr, m2i = b0 + c2 * pi + c1 * qi, n1r = s1 * dr + s2 * er, n1i = s1 * di + s2 * ei, n2r = s2 * dr - s1 * er, n2i = s2 * di - s1 * ei;
                    or[i] = a0 + pr + qr; oi[i] = b0 + pi + qi; or[i + 1] = m1r + n1i; oi[i + 1] = m1i - n1r; or[i + 4] = m1r - n1i; oi[i + 4] = m1i + n1r; or[i + 2] = m2r + n2i; oi[i + 2] = m2i - n2r; or[i + 3] = m2r - n2i; oi[i + 3] = m2i + n2r;
                }
                for (int o = 0; o < N; o += 15) // groups of 3
                    for (int k = 0; k < 5; k++)
                    {
                        int i0 = o + k, i1 = i0 + 5, i2 = i0 + 10, w = k * 64; float a = or[i1], b = oi[i1], r1 = a * c[w] - b * s[w], q1 = a * s[w] + b * c[w]; w *= 2; a = or[i2]; b = oi[i2]; float r2 = a * c[w] - b * s[w], q2 = a * s[w] + b * c[w];
                        float sr = r1 + r2, si = q1 + q2, dr = (r1 - r2) * h, di = (q1 - q2) * h, r0 = or[i0], q0 = oi[i0], mr = r0 - .5f * sr, mi = q0 - .5f * si;
                        or[i0] = r0 + sr; oi[i0] = q0 + si; or[i1] = mr + di; oi[i1] = mi - dr; or[i2] = mr - di; oi[i2] = mi + dr;
                    }
                for (int m = 15; m < N; m *= 4) // groups of 4
                {
                    int n = m * 4, tw = N / n;
                    for (int o = 0; o < N; o += n)
                        for (int k = 0; k < m; k++)
                        {
                            int i0 = o + k, i1 = i0 + m, i2 = i1 + m, i3 = i2 + m, w = k * tw, w2 = w * 2, w3 = w * 3;
                            float a = or[i1], b = oi[i1], r1 = a * c[w] - b * s[w], q1 = a * s[w] + b * c[w]; a = or[i2]; b = oi[i2]; float r2 = a * c[w2] - b * s[w2], q2 = a * s[w2] + b * c[w2]; a = or[i3]; b = oi[i3]; float r3 = a * c[w3] - b * s[w3], q3 = a * s[w3] + b * c[w3];
                            float r0 = or[i0], q0 = oi[i0], t0r = r0 + r2, t0i = q0 + q2, t1r = r0 - r2, t1i = q0 - q2, t2r = r1 + r3, t2i = q1 + q3, t3r = r1 - r3, t3i = q1 - q3;
                            or[i0] = t0r + t2r; oi[i0] = t0i + t2i; or[i2] = t0r - t2r; oi[i2] = t0i - t2i; or[i1] = t1r + t3i; oi[i1] = t1i - t3r; or[i3] = t1r - t3i; oi[i3] = t1i + t3r;
                        }
                }
            }
        }
    }

    // Neural noise suppression. A C# port of RNNoise 0.1 (Jean-Marc Valin, Mozilla, Xiph.Org; BSD license, see assets\licenses\rnnoise.txt).
    // The same 10 ms frames can also run the plain reduction (steady background and sudden knocks) without the network.
    class Denoiser
    {
        const int FS = 480, WS = 960, FQ = 481, NB = 22, PMIN = 60, PMAX = 768, PF = 960, PB = PMAX + PF, CM = 8, ND = 6, NF = NB + 3 * ND + 2;
        static readonly int[] Eb = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 14, 16, 20, 24, 28, 34, 40, 48, 60, 78, 100 };
        static readonly float[] Win = new float[FS], Dct = new float[NB * NB], Tanh = new float[201];

        class Layer { public float[] W, R, B; public int M, N; }
        static Layer inDense, vadGru, noiseGru, denGru, denOut, vadOut; static readonly object lk = new object(); static bool loaded;
        static float[] start; // what the network remembers after hearing speech; without it, steady noise at the beginning is let through until the first word

        static Denoiser()
        {
            for (int i = 0; i < FS; i++) { double s = Math.Sin(.5 * Math.PI * (i + .5) / FS); Win[i] = (float)Math.Sin(.5 * Math.PI * s * s); }
            for (int i = 0; i < NB; i++) for (int j = 0; j < NB; j++) Dct[i * NB + j] = (float)(Math.Cos((i + .5) * j * Math.PI / NB) * (j == 0 ? Math.Sqrt(.5) : 1));
            for (int i = 0; i < 201; i++) Tanh[i] = (float)Math.Tanh(i / 25.0);
        }
        public static void LoadModel()
        {
            lock (lk)
            {
                if (loaded) return;
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("rnn.bin"))
                {
                    var m = new MemoryStream(); s.CopyTo(m); m.Position = 0;
                    inDense = L2(m, 42, 24); vadGru = G(m, 24, 24); noiseGru = G(m, 90, 48); denGru = G(m, 114, 96); denOut = L2(m, 96, 22); vadOut = L2(m, 24, 1); var sb = new byte[168 * 4]; if (m.Read(sb, 0, sb.Length) != sb.Length) throw new EndOfStreamException(); start = new float[168]; Buffer.BlockCopy(sb, 0, start, 0, sb.Length);
                    if (m.Position != m.Length) throw new InvalidDataException("rnn.bin");
                }
                loaded = true;
            }
        }
        static float[] Rd(Stream s, int n) { var b = new byte[n]; if (s.Read(b, 0, n) != n) throw new EndOfStreamException(); var o = new float[n]; for (int i = 0; i < n; i++) o[i] = (sbyte)b[i]; return o; }
        // o += w * v, four numbers at a time
        static unsafe void Add(float[] o, int oo, float[] w, int at, float v, int n)
        {
            fixed (float* a = o, b = w)
            {
                float* p = a + oo, q = b + at; var k = new Vector4(v); int i = 0;
                for (; i <= n - 8; i += 8) { *(Vector4*)(p + i) += *(Vector4*)(q + i) * k; *(Vector4*)(p + i + 4) += *(Vector4*)(q + i + 4) * k; }
                for (; i < n; i++) p[i] += q[i] * v;
            }
        }
        static Layer L2(Stream s, int m, int n) { return new Layer { M = m, N = n, W = Rd(s, m * n), B = Rd(s, n) }; }
        static Layer G(Stream s, int m, int n) { return new Layer { M = m, N = n, W = Rd(s, 3 * m * n), R = Rd(s, 3 * n * n), B = Rd(s, 3 * n) }; }

        // ---------- network ----------
        static float Tan(float x)
        {
            if (!(x < 8)) return 1; if (!(x > -8)) return -1;
            float sg = 1; if (x < 0) { x = -x; sg = -1; }
            int i = (int)(.5f + 25 * x); x -= .04f * i; float y = Tanh[i], dy = 1 - y * y; return sg * (y + x * dy * (1 - y * x));
        }
        static float Sig(float x) { return .5f + .5f * Tan(.5f * x); }
        readonly float[] acc = new float[288], zz = new float[96], rr = new float[96], hh = new float[96], dense = new float[24], vadSt = new float[24], noiseSt = new float[48], denSt = new float[96], nIn = new float[90], dIn = new float[114], vad1 = new float[1];
        void Dense(Layer l, float[] o, float[] x, bool sig)
        {
            int n = l.N; for (int i = 0; i < n; i++) acc[i] = l.B[i];
            for (int j = 0; j < l.M; j++) { Add(acc, 0, l.W, j * n, x[j], n); }
            for (int i = 0; i < n; i++) o[i] = sig ? Sig(acc[i] / 256f) : Tan(acc[i] / 256f);
        }
        void Gru(Layer l, float[] st, float[] x)
        {
            int n = l.N, s = 3 * n; for (int i = 0; i < s; i++) acc[i] = l.B[i];
            for (int j = 0; j < l.M; j++) { float v = x[j]; if (v == 0) continue; Add(acc, 0, l.W, j * s, v, s); }
            for (int j = 0; j < n; j++) { float v = st[j]; if (v == 0) continue; Add(acc, 0, l.R, j * s, v, 2 * n); }
            for (int i = 0; i < n; i++) { zz[i] = Sig(acc[i] / 256f); rr[i] = Sig(acc[n + i] / 256f); }
            for (int j = 0; j < n; j++) { float v = st[j] * rr[j]; if (v == 0) continue; Add(acc, 2 * n, l.R, j * s + 2 * n, v, n); }
            for (int i = 0; i < n; i++) { float h = acc[2 * n + i] / 256f; if (h < 0) h = 0; hh[i] = zz[i] * st[i] + (1 - zz[i]) * h; }
            Array.Copy(hh, st, n);
        }
        bool primed;
        void Net(float[] g, float[] f)
        {
            if (!primed) { primed = true; Array.Copy(start, 0, vadSt, 0, 24); Array.Copy(start, 24, noiseSt, 0, 48); Array.Copy(start, 72, denSt, 0, 96); }
            Dense(inDense, dense, f, false); Gru(vadGru, vadSt, dense); Dense(vadOut, vad1, vadSt, true);
            Array.Copy(dense, 0, nIn, 0, 24); Array.Copy(vadSt, 0, nIn, 24, 24); Array.Copy(f, 0, nIn, 48, 42); Gru(noiseGru, noiseSt, nIn);
            Array.Copy(vadSt, 0, dIn, 0, 24); Array.Copy(noiseSt, 0, dIn, 24, 48); Array.Copy(f, 0, dIn, 72, 42); Gru(denGru, denSt, dIn); Dense(denOut, g, denSt, true);
        }

        // ---------- analysis ----------
        readonly Fft960 fft = new Fft960(); readonly float[] fr = new float[WS], fi = new float[WS], orr = new float[WS], oii = new float[WS];
        readonly float[] anaMem = new float[FS], synMem = new float[FS], pbuf = new float[PB], x = new float[WS], p = new float[WS], inp = new float[FS];
        readonly float[] Xr = new float[FQ], Xi = new float[FQ], Pr = new float[FQ], Pi = new float[FQ], Ex = new float[NB], Ep = new float[NB], Exp = new float[NB], feat = new float[NF], gain = new float[NB], gf = new float[FQ], Ly = new float[NB], tmp = new float[NB], rb = new float[NB], nE = new float[NB];
        readonly float[][] ceps = new float[CM][]; int memId, lastPeriod; float lastGain, hp0, hp1;
        readonly float[] lp = new float[PB / 2], x4 = new float[PF / 4], y4 = new float[(PF + PMAX - 3 * PMIN) / 4], xc = new float[(PMAX - 3 * PMIN) / 2], yyl = new float[PMAX / 2 + 1], ac = new float[5], lpc = new float[4], lpc2 = new float[5];
        public Denoiser() { for (int i = 0; i < CM; i++) ceps[i] = new float[NB]; for (int i = 0; i < FQ; i++) { nMin[i] = 1e12f; nCur[i] = 1e12f; } }

        static void Window(float[] a) { for (int i = 0; i < FS; i++) { a[i] *= Win[i]; a[WS - 1 - i] *= Win[i]; } }
        void Forward(float[] a, float[] re, float[] im)
        {
            Array.Copy(a, fr, WS); Array.Clear(fi, 0, WS); fft.Run(fr, fi, orr, oii);
            for (int i = 0; i < FQ; i++) { re[i] = orr[i] / WS; im[i] = oii[i] / WS; }
        }
        static void Corr(float[] e, float[] ar, float[] ai, float[] br, float[] bi)
        {
            Array.Clear(e, 0, NB);
            for (int i = 0; i < NB - 1; i++)
            {
                int bs = (Eb[i + 1] - Eb[i]) * 4, o = Eb[i] * 4;
                for (int j = 0; j < bs; j++) { float f = (float)j / bs, t = ar[o + j] * br[o + j] + ai[o + j] * bi[o + j]; e[i] += (1 - f) * t; e[i + 1] += f * t; }
            }
            e[0] *= 2; e[NB - 1] *= 2;
        }
        static void Interp(float[] g, float[] b)
        {
            Array.Clear(g, 0, FQ);
            for (int i = 0; i < NB - 1; i++) { int bs = (Eb[i + 1] - Eb[i]) * 4, o = Eb[i] * 4; for (int j = 0; j < bs; j++) { float f = (float)j / bs; g[o + j] = (1 - f) * b[i] + f * b[i + 1]; } }
        }
        static void DoDct(float[] o, float[] a) { double k = Math.Sqrt(2.0 / 22); for (int i = 0; i < NB; i++) { float s = 0; for (int j = 0; j < NB; j++) s += a[j] * Dct[j * NB + i]; o[i] = (float)(s * k); } }

        static unsafe float Dot(float[] a, int ao, float[] b, int bo, int n)
        {
            fixed (float* x = a, y = b)
            {
                float* p = x + ao, q = y + bo; Vector4 u = Vector4.Zero, v = Vector4.Zero; int i = 0;
                for (; i <= n - 8; i += 8) { u += *(Vector4*)(p + i) * *(Vector4*)(q + i); v += *(Vector4*)(p + i + 4) * *(Vector4*)(q + i + 4); }
                float s = Vector4.Dot(u + v, Vector4.One); for (; i < n; i++) s += p[i] * q[i]; return s;
            }
        }
        void Downsample()
        {
            int n = PB / 2; for (int i = 1; i < n; i++) lp[i] = .5f * (.5f * (pbuf[2 * i - 1] + pbuf[2 * i + 1]) + pbuf[2 * i]); lp[0] = .5f * (.5f * pbuf[1] + pbuf[0]);
            for (int k = 0; k < 5; k++) { float s = 0; for (int i = k; i < n; i++) s += lp[i] * lp[i - k]; ac[k] = s; }
            ac[0] *= 1.0001f; for (int i = 1; i <= 4; i++) ac[i] -= ac[i] * (.008f * i) * (.008f * i);
            Array.Clear(lpc, 0, 4); float err = ac[0];
            if (ac[0] != 0)
                for (int i = 0; i < 4; i++)
                {
                    float q = 0; for (int j = 0; j < i; j++) q += lpc[j] * ac[i - j]; q += ac[i + 1]; float r = -q / err; lpc[i] = r;
                    for (int j = 0; j < (i + 1) >> 1; j++) { float a = lpc[j], b = lpc[i - 1 - j]; lpc[j] = a + r * b; lpc[i - 1 - j] = b + r * a; }
                    err -= r * r * err; if (err < .001f * ac[0]) break;
                }
            float t = 1; for (int i = 0; i < 4; i++) { t *= .9f; lpc[i] *= t; }
            lpc2[0] = lpc[0] + .8f; lpc2[1] = lpc[1] + .8f * lpc[0]; lpc2[2] = lpc[2] + .8f * lpc[1]; lpc2[3] = lpc[3] + .8f * lpc[2]; lpc2[4] = .8f * lpc[3];
            float m0 = 0, m1 = 0, m2 = 0, m3 = 0, m4 = 0;
            for (int i = 0; i < n; i++) { float v = lp[i], s = v + lpc2[0] * m0 + lpc2[1] * m1 + lpc2[2] * m2 + lpc2[3] * m3 + lpc2[4] * m4; m4 = m3; m3 = m2; m2 = m1; m1 = m0; m0 = v; lp[i] = s; }
        }
        static void Best(float[] c, float[] y, int len, int max, out int b0, out int b1)
        {
            float syy = 1, n0 = -1, n1 = -1, d0 = 0, d1 = 0; b0 = 0; b1 = 1; for (int j = 0; j < len; j++) syy += y[j] * y[j];
            for (int i = 0; i < max; i++)
            {
                if (c[i] > 0)
                {
                    float q = c[i] * 1e-12f, num = q * q;
                    if (num * d1 > n1 * syy)
                    {
                        if (num * d0 > n0 * syy) { n1 = n0; d1 = d0; b1 = b0; n0 = num; d0 = syy; b0 = i; }
                        else { n1 = num; d1 = syy; b1 = i; }
                    }
                }
                syy += y[i + len] * y[i + len] - y[i] * y[i]; if (syy < 1) syy = 1;
            }
        }
        int Search()
        {
            int len = PF, max = PMAX - 3 * PMIN, xo = PMAX / 2, b0, b1;
            for (int j = 0; j < len / 4; j++) x4[j] = lp[xo + 2 * j]; for (int j = 0; j < (len + max) / 4; j++) y4[j] = lp[2 * j];
            for (int i = 0; i < max / 4; i++) xc[i] = Dot(x4, 0, y4, i, len / 4);
            Best(xc, y4, len / 4, max / 4, out b0, out b1);
            for (int i = 0; i < max / 2; i++) { xc[i] = 0; if (Math.Abs(i - 2 * b0) > 2 && Math.Abs(i - 2 * b1) > 2) continue; xc[i] = Math.Max(-1, Dot(lp, xo, lp, i, len / 2)); }
            Best(xc, lp, len / 2, max / 2, out b0, out b1); int off = 0;
            if (b0 > 0 && b0 < max / 2 - 1) { float a = xc[b0 - 1], b = xc[b0], c = xc[b0 + 1]; if (c - a > .7f * (b - a)) off = 1; else if (a - c > .7f * (b - c)) off = -1; }
            return 2 * b0 - off;
        }
        static readonly int[] Sec = { 0, 0, 3, 2, 3, 2, 5, 2, 3, 2, 3, 2, 5, 2, 3, 2 };
        static float PGain(float xy, float xx, float yy) { return (float)(xy / Math.Sqrt(1 + xx * yy)); }
        float Undouble(ref int t0)
        {
            int max = PMAX / 2, min = PMIN / 2, n = PF / 2, o = max, prev = lastPeriod / 2, T0 = Math.Min(t0 / 2, max - 1), T = T0;
            float xx = Dot(lp, o, lp, o, n), xy = Dot(lp, o, lp, o - T0, n), yy = xx; yyl[0] = xx;
            for (int i = 1; i <= max; i++) { yy += lp[o - i] * lp[o - i] - lp[o + n - i] * lp[o + n - i]; yyl[i] = Math.Max(0, yy); }
            float bxy = xy, byy = yyl[T0], g0 = PGain(xy, xx, byy), g = g0;
            for (int k = 2; k <= 15; k++)
            {
                int t1 = (2 * T0 + k) / (2 * k); if (t1 < min) break; int t1b = k == 2 ? (t1 + T0 > max ? T0 : T0 + t1) : (2 * Sec[k] * T0 + k) / (2 * k);
                float v = .5f * (Dot(lp, o, lp, o - t1, n) + Dot(lp, o, lp, o - t1b, n)), y2 = .5f * (yyl[t1] + yyl[t1b]), g1 = PGain(v, xx, y2);
                float cont = Math.Abs(t1 - prev) <= 1 ? lastGain : (Math.Abs(t1 - prev) <= 2 && 5 * k * k < T0 ? .5f * lastGain : 0);
                float th = Math.Max(.3f, .7f * g0 - cont); if (t1 < 3 * min) th = Math.Max(.4f, .85f * g0 - cont); else if (t1 < 2 * min) th = Math.Max(.5f, .9f * g0 - cont);
                if (g1 > th) { bxy = v; byy = y2; T = t1; g = g1; }
            }
            bxy = Math.Max(0, bxy); float pg = byy <= bxy ? 1 : bxy / (byy + 1);
            float c0 = Dot(lp, o, lp, o - (T - 1), n), c1 = Dot(lp, o, lp, o - T, n), c2 = Dot(lp, o, lp, o - (T + 1), n); int off = 0;
            if (c2 - c0 > .7f * (c1 - c0)) off = 1; else if (c0 - c2 > .7f * (c1 - c2)) off = -1;
            if (pg > g) pg = g; t0 = Math.Max(PMIN, 2 * T + off); return pg;
        }

        bool Features()
        {
            Array.Copy(pbuf, FS, pbuf, 0, PB - FS); Array.Copy(inp, 0, pbuf, PB - FS, FS);
            float all = 0; for (int i = 0; i < NB; i++) all += Ex[i]; if (all < .04f) { lastGain = 0; return false; } // silence (muted): nothing to look for
            Downsample(); int pi = PMAX - Search(); lastGain = Undouble(ref pi); lastPeriod = pi;
            for (int i = 0; i < WS; i++) p[i] = pbuf[PB - WS - pi + i];
            Window(p); Forward(p, Pr, Pi); Corr(Ep, Pr, Pi, Pr, Pi); Corr(Exp, Xr, Xi, Pr, Pi);
            for (int i = 0; i < NB; i++) Exp[i] = (float)(Exp[i] / Math.Sqrt(.001 + Ex[i] * Ep[i]));
            DoDct(tmp, Exp); for (int i = 0; i < ND; i++) feat[NB + 2 * ND + i] = tmp[i];
            feat[NB + 2 * ND] -= 1.3f; feat[NB + 2 * ND + 1] -= .9f; feat[NB + 3 * ND] = .01f * (pi - 300);
            float lm = -2, fo = -2, E = 0;
            for (int i = 0; i < NB; i++) { Ly[i] = (float)Math.Log10(1e-2 + Ex[i]); Ly[i] = Math.Max(lm - 7, Math.Max(fo - 1.5f, Ly[i])); lm = Math.Max(lm, Ly[i]); fo = Math.Max(fo - 1.5f, Ly[i]); E += Ex[i]; }
            if (E < .04f) return false;
            DoDct(tmp, Ly); Array.Copy(tmp, feat, NB); feat[0] -= 12; feat[1] -= 4;
            float[] c0 = ceps[memId], c1 = ceps[(memId + CM - 1) % CM], c2 = ceps[(memId + CM - 2) % CM]; Array.Copy(feat, c0, NB); memId = (memId + 1) % CM;
            for (int i = 0; i < ND; i++) { feat[i] = c0[i] + c1[i] + c2[i]; feat[NB + i] = c0[i] - c2[i]; feat[NB + ND + i] = c0[i] - 2 * c1[i] + c2[i]; }
            float sv = 0;
            for (int i = 0; i < CM; i++)
            {
                float md = 1e15f; for (int j = 0; j < CM; j++) { if (j == i) continue; float d = 0; for (int k = 0; k < NB; k++) { float t = ceps[i][k] - ceps[j][k]; d += t * t; } if (d < md) md = d; }
                sv += md;
            }
            feat[NB + 3 * ND + 1] = sv / CM - 2.1f; return true;
        }

        void PitchFilter()
        {
            for (int i = 0; i < NB; i++)
            {
                double r; float g = gain[i], e = Exp[i]; if (e > g) r = 1; else r = e * e * (1 - g * g) / (.001 + g * g * (1 - e * e));
                r = Math.Sqrt(Math.Min(1, Math.Max(0, r))); rb[i] = (float)(r * Math.Sqrt(Ex[i] / (1e-8 + Ep[i])));
            }
            Interp(gf, rb); for (int i = 0; i < FQ; i++) { Xr[i] += gf[i] * Pr[i]; Xi[i] += gf[i] * Pi[i]; }
            Corr(nE, Xr, Xi, Xr, Xi); for (int i = 0; i < NB; i++) rb[i] = (float)Math.Sqrt(Ex[i] / (1e-8 + nE[i]));
            Interp(gf, rb); for (int i = 0; i < FQ; i++) { Xr[i] *= gf[i]; Xi[i] *= gf[i]; }
        }

        // ---------- plain reduction ----------
        readonly float[] sm = new float[FQ], sl = new float[FQ], nMin = new float[FQ], nCur = new float[FQ], gs = new float[FQ]; int nCount; float hiSlow = 1e-3f, loSlow = 1e-3f, knock = 1;
        float quiet; readonly float[] aiG = new float[FQ]; float aiFloor = 1; bool aiRan; // what the network already took, so the plain reduction cannot stack below its limit
        void Reduce(float bg, float impact, bool afterAi)
        {
            float hi = 0, lo = 0; bool roll = ++nCount >= 150; if (roll) nCount = 0;
            for (int i = 0; i < FQ; i++)
            {
                float e = Xr[i] * Xr[i] + Xi[i] * Xi[i]; sm[i] += (e - sm[i]) * .3f; if (i > 60) hi += e; else if (i > 1 && i < 22) lo += e;
                sl[i] += (e - sl[i]) * (sl[i] == 0 ? 1 : .1f); if (sl[i] < nCur[i]) nCur[i] = sl[i]; if (nCur[i] < nMin[i]) nMin[i] = nCur[i]; if (roll) { nMin[i] = nCur[i]; nCur[i] = sl[i]; }
            }
            if (bg > 0)
            {
                float floor = (float)Math.Pow(10, -bg * 12 / 20), over = 1f + 0.8f * bg; // gentle: a harder cut ate quiet or distant speech
                for (int i = 0; i < FQ; i++)
                {
                    float nz = Math.Min(nMin[i], 1e11f) * over, want = Math.Max(floor, 1 - nz / Math.Max(1e-9f, sm[i])); // sm follows speech, nMin follows the room
                    gs[i] += (want - gs[i]) * (want > gs[i] ? .7f : .35f);
                }
                for (int i = 0; i < FQ; i++) { float g = i > 0 && i < FQ - 1 ? .25f * gs[i - 1] + .5f * gs[i] + .25f * gs[i + 1] : gs[i]; if (afterAi && aiRan) g = Math.Max(g, Math.Min(1, aiFloor / Math.Max(aiG[i], 1e-6f))); Xr[i] *= g; Xi[i] *= g; }
            }
            // A knock or key press is a sudden burst of treble with no voice under it
            bool hit = hi > hiSlow * 10 && hi > 1f && loSlow < hi * 4; hiSlow += (hi - hiSlow) * (hi > hiSlow ? .12f : .25f); loSlow += (lo - loSlow) * .2f;
            knock = hit ? 1 - .93f * impact : Math.Min(1, knock + .25f);
            if (impact > 0 && knock < 1) for (int i = 0; i < FQ; i++) { Xr[i] *= knock; Xi[i] *= knock; }
        }

        // One 10 ms frame, samples in -1..1. ai 0..1 strength (0 = network off); bg and impact 0..1 for the plain reduction. Returns speech probability.
        public float Frame(float[] b, int off, float ai, float bg, float impact)
        {
            for (int i = 0; i < FS; i++)
            {
                float v = b[off + i] * 32768f, y = v + hp0; hp0 = hp1 + (float)(-2.0 * v + 1.99599 * y); hp1 = (float)(1.0 * v - .99600 * y); inp[i] = y;
            }
            if (Math.Abs(hp0) < 1e-10f && Math.Abs(hp1) < 1e-10f) hp0 = hp1 = 0;
            Array.Copy(anaMem, x, FS); Array.Copy(inp, 0, x, FS, FS); Array.Copy(inp, anaMem, FS); Window(x); Forward(x, Xr, Xi); Corr(Ex, Xr, Xi, Xr, Xi);
            float vad = 0; aiRan = false;
            if (ai > 0)
            {
                if (Features())
                {
                    Net(gain, feat); vad = vad1[0]; PitchFilter(); float fe = 0; for (int i = 0; i < FQ; i++) fe += Xr[i] * Xr[i] + Xi[i] * Xi[i]; quiet = quiet <= 0 ? fe : (fe < quiet ? quiet + (fe - quiet) * .2f : quiet * 1.004f); bool still = fe < quiet * 1.5f; float floor = (float)Math.Pow(10, -Math.Max(8 + ai * 10, still ? 28 * ai : 0) / 20); for (int i = 0; i < NB; i++) if (gain[i] < floor) gain[i] = floor; // the cut stops at -18 dB while sound rises above the room (deeper cuts erased quiet words); frames as quiet as the room go to -28 dB so its noise does not ride along
                    Interp(gf, gain); for (int i = 0; i < FQ; i++) { Xr[i] *= gf[i]; Xi[i] *= gf[i]; } Array.Copy(gf, aiG, FQ); aiFloor = floor; aiRan = true;
                }
            }
            if (ai <= 0 || bg > 0) Reduce(bg, ai > 0 ? 0 : impact, ai > 0); // after the network: whatever steady noise is left
            // inverse through the forward transform of the conjugate
            for (int i = 0; i < FQ; i++) { fr[i] = Xr[i]; fi[i] = -Xi[i]; } for (int i = FQ; i < WS; i++) { fr[i] = Xr[WS - i]; fi[i] = Xi[WS - i]; }
            fft.Run(fr, fi, orr, oii); Array.Copy(orr, x, WS); Window(x);
            for (int i = 0; i < FS; i++) b[off + i] = (x[i] + synMem[i]) / 32768f; Array.Copy(x, FS, synMem, 0, FS);
            return vad;
        }
    }
}
