using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace JesseMode
{
    // Editing a recording or a moment: cut its edges, delete parts, save the rest as a new file next to it
    public static class VideoEdit
    {
        public struct Span { public double A, B; } // seconds

        // The parts left after the cuts, in order: cuts are clamped to 0..len and merged when they overlap or touch
        public static List<Span> Keep(double len, IList<Span> cuts)
        {
            var c = new List<Span>();
            foreach (var s in cuts) { double a = Math.Max(0, Math.Min(s.A, s.B)), b = Math.Min(len, Math.Max(s.A, s.B)); if (b > a) c.Add(new Span { A = a, B = b }); }
            c.Sort(delegate(Span x, Span y) { return x.A.CompareTo(y.A); });
            var keep = new List<Span>(); double at = 0;
            foreach (var s in c) { if (s.A > at) keep.Add(new Span { A = at, B = s.A }); at = Math.Max(at, s.B); }
            if (len > at) keep.Add(new Span { A = at, B = len });
            return keep;
        }
        public static double Total(IList<Span> keep) { double t = 0; foreach (var s in keep) t += s.B - s.A; return t; }

        // "name معدل.mp4" (Arabic) or "name edits.mp4", then " (2)", " (3)"… when taken
        public static string OutName(string path, bool arabic)
        {
            string dir = Path.GetDirectoryName(path), stem = Path.GetFileNameWithoutExtension(path) + (arabic ? " معدل" : " edits");
            string p = Path.Combine(dir, stem + ".mp4");
            for (int i = 2; File.Exists(p); i++) p = Path.Combine(dir, stem + " (" + i + ").mp4");
            return p;
        }
        // The source's own average, so the edit looks like the original: 4 to 50 Mbps
        public static int Bitrate(long bytes, double sec) { if (sec <= 0) return 4000000; return (int)Math.Max(4000000, Math.Min(50000000, bytes * 8 / sec)); }

        // n small pictures along the video (at the middle of each nth), each h high, as BGRA rows of w*4 bytes: the edit window's track
        public static List<byte[]> Strip(string path, int n, int h, out int w)
        {
            var l = new List<byte[]>(); w = 0;
            using (var g = Gpu.ForFiles()) using (var r = new VideoReader(g, path))
            {
                w = Math.Max(2, (int)Math.Round((double)h * r.W / Math.Max(1, r.H)) & ~1); IntPtr small = g.NewTex(w, h, 87, 0, 0x28, 0, 0);
                try
                {
                    using (var sc = new Scaler(g, w, h, false, r.W, r.H))
                        for (int i = 0; i < n; i++)
                        {
                            r.Seek((long)(r.Duration * (i + 0.5) / n)); IntPtr tex; long t;
                            if (!r.Next(out tex, out t)) break;
                            sc.Run(tex, small); l.Add(g.Read(small, w, h));
                        }
                }
                finally { Com.Free(ref small); }
            }
            return l;
        }
        // Re-encodes the kept parts one after another on the graphics card; false when cancelled. Throws on errors. dst is removed unless done.
        public static bool Make(string src, string dst, IList<Span> keep, Action<double> progress, Func<bool> cancelled)
        {
            bool done = false; Gpu g = null; VideoReader r = null; Writer w = null;
            try
            {
                g = Gpu.ForFiles(); r = new VideoReader(g, src);
                bool hasSound = false; try { Decoder.Stream(src, keep.Count > 0 ? keep[0].A : 0, keep.Count > 0 ? keep[0].A + 1 : 1, delegate(float[] f) { hasSound = true; return false; }); } catch (Exception) { }
                int fps = Math.Max(1, (int)Math.Round(r.Fps));
                w = new Writer(g, dst, r.W, r.H, fps, Bitrate(new FileInfo(src).Length, r.Duration / 1e7), hasSound) { SrcW = r.W, SrcH = r.H, Offline = true };
                long total = (long)(Total(keep) * 1e7), outAt = 0, slot = -1, outS = 0, half = (long)(5e6 / fps); var tick = Stopwatch.StartNew(); var pcm = new byte[4800 * 4];
                for (int k = 0; k < keep.Count; k++)
                {
                    long A = (long)(keep[k].A * 1e7), B = (long)(keep[k].B * 1e7);
                    r.Seek(A); IntPtr tex = IntPtr.Zero; long t = 0; bool held = false, more = true;
                    // 10 s windows: the window's sound, then its pictures, so neither runs far ahead and nothing long sits in memory
                    for (long w0 = A; w0 < B; w0 += 100000000)
                    {
                        long w1 = Math.Min(B, w0 + 100000000);
                        if (hasSound) // exactly as many samples as the output clock asks for, so the joins stay in step
                        {
                            long want = (long)Math.Round((outAt + (w1 - A)) * 48000 / 1e7) - outS; var buf = new float[want * 2]; long got = 0;
                            try { Decoder.Stream(src, w0 / 1e7, w1 / 1e7, delegate(float[] f) { long c = Math.Min(f.Length, buf.Length - got); Array.Copy(f, 0, buf, got, c); got += c; return got < buf.Length; }); } catch (Exception) { }
                            for (long f0 = 0; f0 < want; f0 += 4800)
                            {
                                int n = 0, m = (int)Math.Min(4800, want - f0);
                                for (int q = 0; q < m; q++)
                                {
                                    long p = (f0 + q) * 2; short x = (short)(Math.Max(-1, Math.Min(1, buf[p])) * 32767), y = (short)(Math.Max(-1, Math.Min(1, buf[p + 1])) * 32767);
                                    pcm[n++] = (byte)x; pcm[n++] = (byte)(x >> 8); pcm[n++] = (byte)y; pcm[n++] = (byte)(y >> 8);
                                }
                                w.Sound(pcm, n, (outS + f0) * 10000000 / 48000);
                            }
                            outS += want;
                        }
                        while (more)
                        {
                            if (!held) { if (!r.Next(out tex, out t)) { more = false; break; } held = true; }
                            if (cancelled()) return false;
                            if (t >= w1) break; // belongs to the next window (or past this part)
                            held = false;
                            if (t < A - half) continue;
                            long rel = outAt + Math.Max(0, t - A);
                            if (!Vertical.Due(rel, fps, ref slot)) continue;
                            w.Frame(tex, rel);
                            if (tick.ElapsedMilliseconds >= 100) { tick.Restart(); progress(Math.Min(1, (double)rel / Math.Max(1, total))); }
                        }
                    }
                    outAt += B - A;
                }
                if (cancelled()) return false;
                w.Finish(); progress(1); done = true; return true;
            }
            finally
            {
                if (w != null) w.Dispose(); if (r != null) r.Dispose(); if (g != null) g.Dispose();
                if (!done) try { File.Delete(dst); } catch (Exception) { }
            }
        }
    }
}
