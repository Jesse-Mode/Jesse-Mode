using System;

namespace JesseMode
{
    // The editing of one sound in One Sound. Nothing here touches the original: every change makes the sound again from it,
    // so a tool can be changed or taken back at any time.
    class MixEdit
    {
        public string Effect;            // a voice from the voice changer (its id), or null
        public double[] EffectP;         // that voice's settings
        public double Pitch;             // semitones, -12..12, without changing the speed
        public double Speed = 1;         // 0.5..2: faster is also higher, like a record
        public double Bass, Treble;      // dB, -12..12
        public double Echo, Reverb;      // 0..100
        public double FadeIn, FadeOut;   // seconds
        public double Offset;            // where the sound starts in the mix, in seconds
        public bool Reverse, Normalize;

        public bool Plain { get { return Effect == null && Math.Abs(Pitch) < 0.01 && Math.Abs(Speed - 1) < 0.001 && Math.Abs(Bass) < 0.05 && Math.Abs(Treble) < 0.05 && Echo < 0.5 && Reverb < 0.5 && FadeIn < 0.005 && FadeOut < 0.005 && !Reverse && !Normalize; } }
        public MixEdit Copy() { var e = (MixEdit)MemberwiseClone(); if (EffectP != null) e.EffectP = (double[])EffectP.Clone(); return e; }
    }

    static class MixFx
    {
        const int Rate = 48000;

        // The sound (48 kHz stereo) with every tool applied. voice: false for the music part of a split sound, which takes no voice effect.
        public static float[] Apply(float[] src, MixEdit e, bool voice)
        {
            if (src == null) return null;
            if (e == null || e.Plain) return src;
            float[] d = (float[])src.Clone();
            if (Math.Abs(e.Speed - 1) > 0.001) d = Resample(d, e.Speed);
            if (Math.Abs(e.Pitch) > 0.01) d = PerChannel(d, delegate(float[] m) { return Shift(m, Math.Pow(2, e.Pitch / 12)); });
            if (voice && e.Effect != null && e.EffectP != null) d = PerChannel(d, delegate(float[] m) { return Chain(m, e.EffectP); });
            if (Math.Abs(e.Bass) >= 0.05 || Math.Abs(e.Treble) >= 0.05 || e.Echo >= 0.5 || e.Reverb >= 0.5)
            {
                var p = Prm.Defaults(); p[Prm.Bass] = e.Bass; p[Prm.Treble] = e.Treble;
                if (e.Echo >= 0.5) { p[Prm.EchoMs] = 320; p[Prm.EchoFb] = 35; p[Prm.EchoMix] = e.Echo; }
                p[Prm.Reverb] = e.Reverb;
                if (e.Echo >= 0.5 || e.Reverb >= 0.5) d = Tail(d, 1.5); // room for the echo to die away
                d = PerChannel(d, delegate(float[] m) { return Chain(m, p); });
            }
            if (e.Reverse) Flip(d);
            if (e.Normalize) Loudest(d);
            Fade(d, e.FadeIn, e.FadeOut);
            for (int i = 0; i < d.Length; i++) { float v = d[i]; if (float.IsNaN(v)) d[i] = 0; else if (v > 4) d[i] = 4; else if (v < -4) d[i] = -4; }
            return d;
        }

        // Plays the sound faster or slower, like turning a record faster: the length and the pitch change together
        public static float[] Resample(float[] d, double speed)
        {
            int frames = d.Length / 2, n = Math.Max(1, (int)(frames / speed)); var o = new float[n * 2];
            for (int i = 0; i < n; i++)
            {
                double x = i * speed; int a = (int)x; double f = x - a; int b = Math.Min(frames - 1, a + 1); if (a >= frames) a = frames - 1;
                o[2 * i] = (float)(d[2 * a] * (1 - f) + d[2 * b] * f); o[2 * i + 1] = (float)(d[2 * a + 1] * (1 - f) + d[2 * b + 1] * f);
            }
            return o;
        }
        static float[] PerChannel(float[] d, Func<float[], float[]> f)
        {
            int frames = d.Length / 2; var l = new float[frames]; var r = new float[frames];
            for (int i = 0; i < frames; i++) { l[i] = d[2 * i]; r[i] = d[2 * i + 1]; }
            l = f(l); r = f(r); var o = new float[frames * 2];
            for (int i = 0; i < frames; i++) { o[2 * i] = l[i]; o[2 * i + 1] = r[i]; }
            return o;
        }
        // A higher or lower pitch at the same speed (the phase vocoder of the voice changer, good for music too)
        static float[] Shift(float[] m, double ratio)
        {
            var sh = new Shifter { Pitch = ratio, Formant = ratio, Mode = 2 }; // the whole sound moves together: right for music and for any sound
            var o = Run(m, 1792, delegate(float[] b, int n) { sh.Process(b, n); });
            // as loud as it was: the shifter's own level follower is made for a live voice, not for a whole sound
            double a = 0, b2 = 0; for (int i = 0; i < m.Length; i++) { a += m[i] * m[i]; b2 += o[i] * o[i]; }
            if (a > 1e-9 && b2 > 1e-9) { float g = (float)Math.Sqrt(a / b2); for (int i = 0; i < o.Length; i++) o[i] *= g; }
            return o;
        }
        // A voice changer setting run over the whole sound. The pitch part comes late by a fixed time, taken back here.
        static float[] Chain(float[] m, double[] p)
        {
            var c = new VoiceChain(p); bool shift = Math.Abs(p[Prm.Pitch]) > 0.01 || Math.Abs(p[Prm.Formant]) > 0.01 || (int)Math.Round(p[Prm.Mode]) != 0;
            int late = !shift ? 0 : (int)Math.Round(p[Prm.Mode]) == 2 ? 1792 : 2304;
            return Run(m, late, delegate(float[] b, int n) { c.Process(b, n); });
        }
        static float[] Run(float[] m, int late, Action<float[], int> f)
        {
            int len = m.Length, total = len + late; const int Block = 4800; var buf = new float[Block]; var o = new float[len];
            for (int at = 0; at < total; at += Block)
            {
                int n = Math.Min(Block, total - at);
                for (int i = 0; i < n; i++) buf[i] = at + i < len ? m[at + i] : 0f;
                f(buf, n);
                for (int i = 0; i < n; i++) { int j = at + i - late; if (j >= 0 && j < len) o[j] = buf[i]; }
            }
            return o;
        }
        static float[] Tail(float[] d, double sec) { var o = new float[d.Length + (int)(sec * Rate) * 2]; Array.Copy(d, o, d.Length); return o; }
        public static void Flip(float[] d)
        {
            int frames = d.Length / 2;
            for (int i = 0, j = frames - 1; i < j; i++, j--) { float l = d[2 * i], r = d[2 * i + 1]; d[2 * i] = d[2 * j]; d[2 * i + 1] = d[2 * j + 1]; d[2 * j] = l; d[2 * j + 1] = r; }
        }
        // As loud as it can be without clipping
        public static void Loudest(float[] d)
        {
            float pk = 0; foreach (var v in d) { float a = Math.Abs(v); if (a > pk) pk = a; }
            if (pk < 1e-4f) return; float g = 0.98f / pk; for (int i = 0; i < d.Length; i++) d[i] *= g;
        }
        public static void Fade(float[] d, double inSec, double outSec)
        {
            int frames = d.Length / 2, a = Math.Min(frames, (int)(inSec * Rate)), b = Math.Min(frames, (int)(outSec * Rate));
            for (int i = 0; i < a; i++) { float g = (float)i / a; d[2 * i] *= g; d[2 * i + 1] *= g; }
            for (int i = 0; i < b; i++) { float g = (float)i / b; int j = frames - 1 - i; d[2 * j] *= g; d[2 * j + 1] *= g; }
        }
    }
}
