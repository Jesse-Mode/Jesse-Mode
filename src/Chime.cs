using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace JesseMode
{
    // A different short sound for each thing the user may not be looking at: the mic, recording, clips and screenshots
    static class Chime
    {
        public static bool Enabled = true; static double vol = 60;
        static readonly Dictionary<string, GCHandle> made = new Dictionary<string, GCHandle>();
        [DllImport("winmm.dll", EntryPoint = "PlaySoundW")] static extern bool PlaySound(IntPtr data, IntPtr mod, uint flags);
        public static void Volume(double percent)
        {
            if (vol == percent) return; vol = percent; if (made.Count > 0) PlaySound(IntPtr.Zero, IntPtr.Zero, 0); // stop before the buffers go away (nothing of ours to stop at launch)
            foreach (var h in made.Values) h.Free(); made.Clear();
        }
        static GCHandle custom; // the reaction chosen with «تعيين كإشعار»: it plays instead of every chime
        public static void UseFile(string path)
        {
            if (custom.IsAllocated) { PlaySound(IntPtr.Zero, IntPtr.Zero, 0); custom.Free(); }
            if (path == null) return; try { custom = GCHandle.Alloc(File.ReadAllBytes(path), GCHandleType.Pinned); } catch { }
        }
        public static void Play(string id)
        {
            if (!Enabled || vol <= 0) return; GCHandle h;
            if (custom.IsAllocated) { PlaySound(custom.AddrOfPinnedObject(), IntPtr.Zero, 0x0004 | 0x0001 | 0x0002); return; }
            if (!made.TryGetValue(id, out h)) { var b = Wav(id, vol); if (b == null) return; made[id] = h = GCHandle.Alloc(b, GCHandleType.Pinned); }
            PlaySound(h.AddrOfPinnedObject(), IntPtr.Zero, 0x0004 | 0x0001 | 0x0002); // memory, async, no default sound
        }
        // Each note: start (s), length (s), pitch (Hz)
        static double[][] Notes(string id)
        {
            switch (id)
            {
                case "mic-on": return new[] { new[] { 0, 0.1, 660.0 }, new[] { 0.08, 0.2, 988.0 } };
                case "mic-off": return new[] { new[] { 0, 0.1, 784.0 }, new[] { 0.08, 0.22, 440.0 } };
                case "rec": return new[] { new[] { 0, 0.12, 523.0 }, new[] { 0.1, 0.12, 659.0 }, new[] { 0.2, 0.3, 784.0 } };
                case "stop": return new[] { new[] { 0, 0.12, 784.0 }, new[] { 0.1, 0.12, 659.0 }, new[] { 0.2, 0.34, 392.0 } };
                case "pause": return new[] { new[] { 0, 0.11, 587.0 }, new[] { 0.16, 0.15, 587.0 } };
                case "play": return new[] { new[] { 0, 0.11, 587.0 }, new[] { 0.13, 0.22, 880.0 } };
                case "clip": return new[] { new[] { 0, 0.09, 1047.0 }, new[] { 0.07, 0.09, 1319.0 }, new[] { 0.14, 0.34, 1568.0 } };
                case "saved": return new[] { new[] { 0, 0.14, 1319.0 }, new[] { 0.12, 0.4, 1760.0 } };
                case "shot": return new double[0][];
                default: return null;
            }
        }
        internal static byte[] Wav(string id, double percent)
        {
            var notes = Notes(id); if (notes == null) return null;
            const int sr = 44100; double len = 0.26; foreach (var q in notes) len = Math.Max(len, q[0] + q[1]); int n = (int)(sr * (len + 0.03));
            var x = new double[n]; var r = new Random(7);
            foreach (var q in notes)
                for (int i = 0, at = (int)(q[0] * sr), c = (int)(q[1] * sr); i < c && at + i < n; i++)
                {
                    double t = i / (double)sr, e = Math.Min(1, t / 0.006) * Math.Exp(-t * 7 / q[1] * 0.6) * Math.Min(1, (c - i) / (sr * 0.02));
                    x[at + i] += e * (0.5 * Math.Sin(2 * Math.PI * q[2] * t) + 0.14 * Math.Sin(4 * Math.PI * q[2] * t) + 0.05 * Math.Sin(6 * Math.PI * q[2] * t));
                }
            if (id == "shot") // two clicks, like a camera shutter
                foreach (double s in new[] { 0.0, 0.11 })
                    for (int i = 0, at = (int)(s * sr); i < sr * 0.07 && at + i < n; i++) { double t = i / (double)sr; x[at + i] += Math.Exp(-t * 85) * (0.55 * (r.NextDouble() * 2 - 1) + 0.3 * Math.Sin(2 * Math.PI * 2100 * t)) * Math.Min(1, t / 0.0008); }
            var m = new MemoryStream(); var w = new BinaryWriter(m);
            w.Write("RIFF".ToCharArray()); w.Write(36 + n * 2); w.Write("WAVEfmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(sr); w.Write(sr * 2); w.Write((short)2); w.Write((short)16); w.Write("data".ToCharArray()); w.Write(n * 2);
            foreach (double v in x) w.Write((short)(32000 * Math.Max(-1, Math.Min(1, v * percent / 100))));
            return m.ToArray();
        }
    }
}
