using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace JesseMode
{
    static partial class Vertical
    {
        // Makes the 9:16 clip of src from a to b seconds, on the graphics card.
        // mark: a premultiplied BGRA picture (the watermark), or null. True when the file is written; false when cancelled.
        // Cancelled or failed: dst is deleted.
        // fill: the game zoomed to fill the whole screen, the sides cut (cropX: 0 left .. 1 right shows which part stays); otherwise the whole game over a blurred copy.
        // caps, draw: the captions (their times from the clip's start) and what turns one into a Captions.W x Captions.H premultiplied BGRA picture.
        public static bool Make(string src, string dst, double a, double b, byte[] mark, int markW, int markH, Action<double> progress, Func<bool> cancelled,
            bool fill = false, double cropX = 0.5, System.Collections.Generic.IList<Captions.Phrase> caps = null, Func<string, byte[]> draw = null, double capY = -1)
        {
            float[] snd = null; try { snd = Decoder.LoadPart(src, a, b); } catch (Exception) { } // only the part kept; no sound: a silent clip
            bool hasSound = snd != null && snd.Length >= 2, done = false;
            Gpu g = null; VideoReader r = null; Scaler down = null, blur = null, fit = null; Writer w = null; IntPtr tiny = IntPtr.Zero, frame = IntPtr.Zero, stage = IntPtr.Zero, capStage = IntPtr.Zero;
            try
            {
                g = Gpu.ForFiles(); r = new VideoReader(g, src);
                int tw = Math.Max(16, (r.W / 20) & ~1), th = Math.Max(16, (r.H / 20) & ~1);
                tiny = g.NewTex(tw, th, 87, 0, 0x28, 0, 0); frame = g.NewTex(W, H, 87, 0, 0x28, 0, 0);
                down = new Scaler(g, tw, th, false, r.W, r.H); blur = new Scaler(g, W, H, false, tw, th); fit = new Scaler(g, W, H, false, r.W, r.H);
                RectI whole = new RectI { R = r.W, B = r.H }, full = new RectI { R = W, B = H }, cover = Cover(tw, th), at = Fit(r.W, r.H), mr = new RectI();
                if (mark != null) { mr = Mark(markW, markH); stage = g.NewTex(markW, markH, 87, 3, 0, 0x30000, 0); }
                RectI crop = Crop(r.W, r.H, cropX), cp = capY < 0 ? Captions.Place() : Captions.Place(capY); bool words = caps != null && caps.Count > 0 && draw != null; int ci = 0; string shown = null; byte[] cpic = null;
                if (words) capStage = g.NewTex(Captions.W, Captions.H, 87, 3, 0, 0x30000, 0);

                int fps = OutFps(r.Fps); long slot = -1;
                w = new Writer(g, dst, W, H, fps, Bitrate(fps), hasSound) { SrcW = W, SrcH = H, Offline = true };
                long A = (long)(a * 1e7), B = (long)(b * 1e7), len = B - A, soundAt = 0; var pcm = new byte[4800 * 4]; var tick = Stopwatch.StartNew();
                Action<long> sound = delegate(long until) // 1/10 s blocks of the cut, timed from 0
                {
                    while (hasSound && soundAt < until && soundAt < len)
                    {
                        long first = soundAt * 48000 / 10000000; int n = 0; // snd starts at a
                        for (int i = 0; i < 4800; i++)
                        {
                            long k = (first + i) * 2; float lft = k + 1 < snd.Length ? snd[k] : 0, rgt = k + 1 < snd.Length ? snd[k + 1] : 0;
                            short x = (short)(Math.Max(-1, Math.Min(1, lft)) * 32767), y = (short)(Math.Max(-1, Math.Min(1, rgt)) * 32767);
                            pcm[n++] = (byte)x; pcm[n++] = (byte)(x >> 8); pcm[n++] = (byte)y; pcm[n++] = (byte)(y >> 8);
                        }
                        w.Sound(pcm, n, soundAt); soundAt += 1000000;
                    }
                };
                r.Seek(A); IntPtr tex; long t;
                while (r.Next(out tex, out t))
                {
                    if (cancelled()) return false;
                    if (t >= B) break;
                    long rel = Math.Max(0, t - A);
                    if (!Due(rel, fps, ref slot)) continue; // a 120 fps game: every other frame
                    if (fill) fit.Run(tex, frame, crop, full, false); // the game, zoomed to fill the screen, the sides cut
                    else
                    {
                        down.Run(tex, tiny);                       // the whole picture, tiny
                        blur.Run(tiny, frame, cover, full, false); // stretched back up: the soft background
                        fit.Run(tex, frame, whole, at, true);      // the game, whole, in the middle
                    }
                    if (words)
                    {
                        double now = rel / 1e7; while (ci < caps.Count && caps[ci].E <= now) ci++;
                        string want = ci < caps.Count && caps[ci].S <= now ? caps[ci].T : null;
                        if (want != shown) { shown = want; cpic = want == null ? null : draw(want); }
                        if (cpic != null && cpic.Length == Captions.W * Captions.H * 4) g.Blend(frame, cp.L, cp.T, capStage, cpic, Captions.W, Captions.H);
                    }
                    if (mark != null) g.Blend(frame, mr.L, mr.T, stage, mark, markW, markH);
                    sound(rel + 1000000); w.Frame(frame, rel);
                    if (tick.ElapsedMilliseconds >= 100) { tick.Restart(); progress(Math.Min(1, (double)rel / len)); }
                }
                if (cancelled()) return false;
                sound(len); w.Finish(); progress(1); done = true; return true;
            }
            finally
            {
                if (w != null) w.Dispose(); if (fit != null) fit.Dispose(); if (blur != null) blur.Dispose(); if (down != null) down.Dispose();
                Com.Free(ref capStage); Com.Free(ref stage); Com.Free(ref frame); Com.Free(ref tiny); if (r != null) r.Dispose(); if (g != null) g.Dispose();
                if (!done) try { File.Delete(dst); } catch (Exception) { }
            }
        }
    }
}
