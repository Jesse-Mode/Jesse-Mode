using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace JesseMode
{
    // Tests of recording. The live part really records the screen: Tests.exe cap <folder>
    static class CapTests
    {
        public static void Logic(Action<bool, string> ok)
        {
            var r = new Random(5); Func<double, double> near = delegate(double q) { return q * (0.85 + r.NextDouble() * 0.3); };
            var e = new Excite(); int hits = 0; for (int i = 0; i < 3000; i++) if (e.Feed(near(0.05), near(0.002), r.Next(20) == 0 ? 1 : 0, near(0.04))) hits++;
            ok(hits == 0, "moments: calm play gives no clip (" + hits + ")");
            hits = 0; for (int i = 0; i < 30; i++) if (e.Feed(near(0.4), near(0.15), r.Next(2), near(0.15))) hits++; ok(hits == 1, "moments: a burst gives one clip (" + hits + ")");
            hits = 0; for (int i = 0; i < 200; i++) if (e.Feed(near(0.4), near(0.15), 1, near(0.15))) hits++; ok(hits == 0, "moments: no second clip at once");
            var lo = new Excite { Sensitivity = 0 }; var hi = new Excite { Sensitivity = 100 }; int a = 0, b = 0; for (int i = 0; i < 1500; i++) { double g = i % 500 > 480 ? 0.3 : near(0.05); if (lo.Feed(g, 0.002, 0, near(0.04))) a++; if (hi.Feed(g, 0.002, 0, near(0.04))) b++; }
            ok(a == 0 && b > 0, "moments: sensitivity matters " + a + "/" + b);
            var v = new VideoSet { Size = "1080" }; int w, h; v.Fit(2560, 1600, out w, out h); ok(w == 1728 && h == 1080, "size " + w + "x" + h); v.Size = "2160"; v.Fit(1366, 768, out w, out h); ok(w == 1366 && h == 768, "never enlarged");
            byte[] hd; var key = new byte[] { 0, 0, 0, 1, 9, 16, 0, 0, 0, 1, 0x67, 1, 2, 0, 0, 0, 1, 0x68, 3, 0, 0, 1, 0x65, 7, 7, 7 }; ok(Media.Parse(key, out hd) && hd.Length == 13, "h264 parse " + (hd == null ? 0 : hd.Length)); ok(!Media.Parse(new byte[] { 0, 0, 0, 1, 0x41, 1, 1, 1 }, out hd), "h264 not key");
        }
        public static void Live(string dir)
        {
            ScreenCap.Program_Log = delegate(Exception x) { Console.WriteLine("LOG " + x); };
            var eng = new Engine { OutId = "none" }; eng.StartAll(); var scr = new ScreenCap(eng); var evt = new AutoResetEvent(false); RecordSink rec = null; ReplaySink rep = null;
            var set = new VideoSet { Fps = 60, Size = "1080" };
            scr.Shot(Path.Combine(dir, "shot.png"), 0, true, delegate(string s) { Console.WriteLine("shot " + (s ?? "ok")); evt.Set(); }); evt.WaitOne(8000);
            scr.Add(delegate(Gpu g) { return rec = new RecordSink(scr, g, set, Path.Combine(dir, "rec.mp4")); }, delegate { Console.WriteLine("rec on"); evt.Set(); }, delegate(string s) { Console.WriteLine("REC FAIL " + s); evt.Set(); }); evt.WaitOne(8000);
            scr.Add(delegate(Gpu g) { return rep = new ReplaySink(scr, g, set, 6, 50); }, delegate { Console.WriteLine("replay on"); evt.Set(); }, delegate(string s) { Console.WriteLine("REPLAY FAIL " + s); evt.Set(); }); evt.WaitOne(8000);
            var cpu = Process.GetCurrentProcess().TotalProcessorTime; var sw = Stopwatch.StartNew();
            Thread.Sleep(4000); if (rec != null) rec.Paused = true; Thread.Sleep(3000); if (rec != null) rec.Paused = false; Thread.Sleep(4000);
            Console.WriteLine("cpu of one core " + ((Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds / sw.ElapsedMilliseconds * 100).ToString("0") + "%  memory " + Process.GetCurrentProcess().PrivateMemorySize64 / 1048576 + " MB");
            if (rep != null) try { long n = rep.Now; Console.WriteLine("export " + rep.Store.Export(n - 60000000, n, Path.Combine(dir, "clip.mp4")).ToString("0.0") + " s"); } catch (Exception x) { Console.WriteLine("EXPORT FAIL " + x); }
            if (rec != null) { Console.WriteLine("rec length " + rec.Length / 1e7 + " dropped " + rec.W.Dropped); scr.Remove(rec, delegate { evt.Set(); }); evt.WaitOne(15000); }
            if (rep != null) { Console.WriteLine("replay dropped " + rep.W.Dropped); scr.Remove(rep, delegate { evt.Set(); }); evt.WaitOne(15000); }
            // one program's window, with the small preview pictures
            var wl = Wins.List(); var win = wl.Count > 0 ? wl[0] : null; int peeks = 0; RecordSink wrec = null;
            if (win == null) Console.WriteLine("WIN FAIL no window to record");
            else
            {
                Console.WriteLine("window: " + win.Exe + " / " + win.Title);
                scr.Add(delegate(Gpu g) { wrec = new RecordSink(scr, g, set, Path.Combine(dir, "win.mp4"), win.H); wrec.Preview = delegate(byte[] b, int pw, int ph) { if (peeks++ == 0) Console.WriteLine("preview " + pw + "x" + ph + " " + b.Length); }; return wrec; }, delegate { evt.Set(); }, delegate(string s) { Console.WriteLine("WIN FAIL " + s); evt.Set(); }); evt.WaitOne(8000);
                Thread.Sleep(3000);
                if (wrec != null) { Console.WriteLine("win size " + wrec.Win.W + "x" + wrec.Win.H + " got " + wrec.Win.Got + " length " + wrec.Length / 1e7 + " previews " + peeks); scr.Remove(wrec, delegate { evt.Set(); }); evt.WaitOne(15000); Console.WriteLine("win.mp4 " + new FileInfo(Path.Combine(dir, "win.mp4")).Length + " bytes"); }
            }
            // the camera alone, then on top of the screen
            var cams = Cams.List(); Console.WriteLine("cameras " + cams.Count);
            foreach (bool alone in new[] { true, false })
            {
                if (cams.Count == 0) break; string f = Path.Combine(dir, alone ? "cam.mp4" : "screencam.mp4"); RecordSink crec = null; byte[] look = null; int lw = 0, lh = 0;
                CamFeed feed; try { feed = CamFeed.Use(cams[0].Id); } catch (Exception e) { Console.WriteLine("CAM FAIL " + e.Message); break; }
                scr.Add(delegate(Gpu g) { crec = new RecordSink(scr, g, set, f, IntPtr.Zero, feed, alone); crec.Preview = delegate(byte[] b, int pw, int ph) { look = b; lw = pw; lh = ph; }; return crec; }, delegate { evt.Set(); }, delegate(string s) { Console.WriteLine("CAM FAIL " + s); evt.Set(); }); evt.WaitOne(8000);
                Thread.Sleep(3000);
                if (crec != null) { scr.Remove(crec, delegate { evt.Set(); }); evt.WaitOne(15000); Console.WriteLine((alone ? "camera alone " : "screen+camera ") + feed.W + "x" + feed.H + " length " + crec.Length / 1e7 + " file " + new FileInfo(f).Length + " bytes, preview " + lw + "x" + lh); }
                if (look != null) using (var bm = new System.Drawing.Bitmap(lw, lh, System.Drawing.Imaging.PixelFormat.Format32bppRgb)) { var d = bm.LockBits(new System.Drawing.Rectangle(0, 0, lw, lh), System.Drawing.Imaging.ImageLockMode.WriteOnly, bm.PixelFormat); System.Runtime.InteropServices.Marshal.Copy(look, 0, d.Scan0, look.Length); bm.UnlockBits(d); bm.Save(f + ".png"); }
            }
            scr.Dispose(); eng.Dispose(); Console.WriteLine("left in temp: " + (Directory.Exists(ReplayStore.Root) ? Directory.GetDirectories(ReplayStore.Root).Length : 0));
        }
        // The 9:16 clip: reading a video into GPU pictures, and making the clip (needs a graphics card)
        public static void Clip(Action<bool, string> ok)
        {
            string dir = Path.Combine(Path.GetTempPath(), "jvclip"); Directory.CreateDirectory(dir); foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
            string src = Path.Combine(dir, "src.mp4");
            try { MakeTest(src, 1280, 720, 4, true); } catch (Exception e) { ok(false, "clip: test video " + e.Message); return; }
            using (var g = Gpu.ForFiles()) using (var r = new VideoReader(g, src))
            {
                ok(r.W == 1280 && r.H == 720 && Math.Abs(r.Fps - 60) < 0.5 && Math.Abs(r.Duration / 1e7 - 4) < 0.2, "reader: size, speed and length (" + r.W + "x" + r.H + " " + r.Fps + " " + r.Duration / 1e7 + ")");
                r.Seek(30000000); IntPtr tex; long t; bool got = r.Next(out tex, out t);
                ok(got && t >= 29000000 && t < 31000000, "reader: seek lands near 3 s (" + t + ")");
                ok(got && Pixel(g, tex, r.W, r.H, 640, 360) == "blue", "reader: the picture at 3 s is blue");
                int n = 1; while (r.Next(out tex, out t)) n++; ok(n >= 50 && n <= 70, "reader: about 60 frames after 3 s (" + n + ")");
            }
            // only the part of the sound that the clip needs (a long moment must not be read whole)
            {
                var whole = Decoder.Load(src, 0); var part = Decoder.LoadPart(src, 1, 3);
                bool same = part.Length > 0; for (int i = 0; i < Math.Min(part.Length, 2000) && same; i++) same = Math.Abs(part[i] - whole[96000 + i]) < 0.02;
                ok(Math.Abs(part.Length / 96000.0 - 2) < 0.05 && same, "sound part: 2 s from 1 s, the same samples (" + part.Length / 96000.0 + ")");
                ok(Decoder.LoadPart(src, 3.5, 10).Length / 96000.0 < 0.6, "sound part: past the end stops at the end");
                var str = new List<float>(); Decoder.Stream(src, 1, 3, delegate(float[] f) { str.AddRange(f); return true; });
                bool same2 = Math.Abs(str.Count - part.Length) <= 4; for (int i = 0; i < Math.Min(str.Count, 2000) && same2; i++) same2 = Math.Abs(str[i] - part[i]) < 0.02;
                ok(same2, "sound stream: 1..3 s jumps there and gives the same samples (" + str.Count / 96000.0 + ")");
            }
            // making the clip
            var dst = Path.Combine(dir, "out 9x16.mp4"); var mark = new byte[200 * 40 * 4]; for (int i = 0; i < mark.Length; i++) mark[i] = 255;
            ok(Vertical.Make(src, dst, 1, 4, mark, 200, 40, delegate(double p) { }, delegate { return false; }), "make: done");
            using (var g = Gpu.ForFiles()) using (var r = new VideoReader(g, dst))
            {
                ok(r.W == 1080 && r.H == 1920 && Math.Abs(r.Duration / 1e7 - 3) < 0.2, "make: 1080x1920, 3 s (" + r.W + "x" + r.H + ", " + r.Duration / 1e7 + ")");
                r.Seek(20000000); IntPtr tex; long t; r.Next(out tex, out t);
                ok(Pixel(g, tex, r.W, r.H, 540, 960) == "blue", "make: the game is in the middle (" + Pixel(g, tex, r.W, r.H, 540, 960) + ")");
                ok(Pixel(g, tex, r.W, r.H, 540, 200) == "blue", "make: the band above is the blurred game, not black (" + Pixel(g, tex, r.W, r.H, 540, 200) + ")");
                ok(Pixel(g, tex, r.W, r.H, 540, 1780) == "white", "make: the watermark is there (" + Pixel(g, tex, r.W, r.H, 540, 1780) + ")");
            }
            ok(Decoder.Load(dst, 0).Length / 96000.0 > 2.8, "make: the clip has its sound");
            var stop = Path.Combine(dir, "stop 9x16.mp4"); int calls = 0;
            ok(!Vertical.Make(src, stop, 0, 4, null, 0, 0, delegate(double p) { calls++; }, delegate { return calls > 0; }) && !File.Exists(stop), "make: cancel leaves no file");
            // a silent source, made while another encoder runs (as when the moments buffer is on)
            string silent = Path.Combine(dir, "silent.mp4"); MakeTest(silent, 1280, 720, 3, false);
            using (var g2 = Gpu.ForFiles()) using (var busy = new Writer(g2, Path.Combine(dir, "busy.mp4"), 1280, 720, 60, 8000000, false))
                ok(Vertical.Make(silent, Path.Combine(dir, "silent 9x16.mp4"), 0, 3, null, 0, 0, delegate { }, delegate { return false; }), "make: a silent source while another encoder runs");
            // video edit: keep 0..1 and 3..4 of the 4 s red-then-blue video: 2 s, red first, blue last, sound as long as the picture
            {
                string eo = Path.Combine(dir, "src edits.mp4"); var keep = new List<VideoEdit.Span> { new VideoEdit.Span { A = 0, B = 1 }, new VideoEdit.Span { A = 3, B = 4 } };
                ok(VideoEdit.Make(src, eo, keep, delegate { }, delegate { return false; }), "edit: done");
                using (var g4 = Gpu.ForFiles()) using (var r4 = new VideoReader(g4, eo))
                {
                    ok(r4.W == 1280 && r4.H == 720 && Math.Abs(r4.Fps - 60) < 0.5 && Math.Abs(r4.Duration / 1e7 - 2) < 0.1, "edit: done, 2 s, same size (" + r4.W + "x" + r4.H + " " + r4.Fps + " " + r4.Duration / 1e7 + ")");
                    IntPtr tex; long t; string first = null, lastc = null; while (r4.Next(out tex, out t)) { string c = Pixel(g4, tex, r4.W, r4.H, 640, 360); if (first == null) first = c; lastc = c; }
                    ok(first == "red" && lastc == "blue", "edit: first picture red, last blue (" + first + ", " + lastc + ")");
                }
                double sl = Decoder.Load(eo, 0).Length / 96000.0; ok(Math.Abs(sl - 2) < 0.05, "edit: sound length matches (" + sl + ")");
                int sw; var strip = VideoEdit.Strip(src, 4, 90, out sw);
                Func<byte[], string> col = delegate(byte[] px) { int i = (45 * sw + sw / 2) * 4; return px[i + 2] > 150 && px[i] < 90 ? "red" : px[i] > 150 && px[i + 2] < 90 ? "blue" : "other"; };
                ok(strip.Count == 4 && sw == 160 && strip[0].Length == 160 * 90 * 4 && col(strip[0]) == "red" && col(strip[3]) == "blue", "edit: 4 track pictures, 160x90, red then blue (" + strip.Count + " " + sw + ")");
                // a long part is read in 10 s windows: the steady tone must run on without a gap or a click where windows meet
                string lng = Path.Combine(dir, "long.mp4"), lo = Path.Combine(dir, "long edits.mp4"); MakeTest(lng, 320, 180, 25, true);
                ok(VideoEdit.Make(lng, lo, new List<VideoEdit.Span> { new VideoEdit.Span { A = 0, B = 25 } }, delegate { }, delegate { return false; }), "edit: a 25 s part");
                var ls = Decoder.Load(lo, 0); double worst = 0; int at = 0;
                for (int i = 2 * 48000; i + 1 < ls.Length / 2 - 48000; i++) { double d = Math.Abs(ls[(i + 1) * 2] - ls[i * 2]); if (d > worst) { worst = d; at = i; } }
                ok(worst < 0.05 && Math.Abs(ls.Length / 96000.0 - 25) < 0.05, "edit: no click where 10 s windows meet (largest step " + worst.ToString("0.000") + " at " + (at / 48000.0).ToString("0.00") + " s, " + ls.Length / 96000.0 + " s)");
                string ec = Path.Combine(dir, "cancel edits.mp4"); VideoEdit.Make(src, ec, keep, delegate { }, delegate { return true; }); ok(!File.Exists(ec), "edit: cancel leaves no file");
            }
            // a 120 fps source (a fast game) gives a 60 fps clip: phone apps show at most 60
            string fast = Path.Combine(dir, "fast.mp4"), fastOut = Path.Combine(dir, "fast 9x16.mp4"); MakeTest(fast, 1280, 720, 3, true, 120);
            ok(Vertical.Make(fast, fastOut, 0, 3, null, 0, 0, delegate { }, delegate { return false; }), "make: a 120 fps source");
            using (var g3 = Gpu.ForFiles()) using (var r3 = new VideoReader(g3, fastOut))
            {
                IntPtr tex; long t; int n = 0; while (r3.Next(out tex, out t)) n++;
                ok(Math.Abs(r3.Fps - 60) < 0.5 && n >= 170 && n <= 185 && Math.Abs(r3.Duration / 1e7 - 3) < 0.1, "make: a 120 fps source gives 60 fps, 3 s (" + r3.Fps + " " + n + " " + r3.Duration / 1e7 + ")");
            }
            // the zoomed clip: the screen fills the frame, the sides are cut; cropX says which part stays (the test picture: left half red, right half blue)
            string halves = Path.Combine(dir, "halves.mp4"); MakeHalves(halves, 1280, 720, 3);
            foreach (var c in new[] { new { X = 0.0, L = "red", R = "red" }, new { X = 1.0, L = "blue", R = "blue" }, new { X = 0.5, L = "red", R = "blue" } })
            {
                string zo = Path.Combine(dir, "zoom" + c.X + " 9x16.mp4");
                bool made = Vertical.Make(halves, zo, 0, 3, null, 0, 0, delegate { }, delegate { return false; }, true, c.X);
                using (var gz = Gpu.ForFiles()) using (var rz = new VideoReader(gz, zo))
                {
                    IntPtr tex; long t; rz.Seek(10000000); bool got = rz.Next(out tex, out t);
                    string l = got ? Pixel(gz, tex, rz.W, rz.H, 150, 960) : "none", r = got ? Pixel(gz, tex, rz.W, rz.H, 930, 960) : "none", top = got ? Pixel(gz, tex, rz.W, rz.H, 150, 100) : "none";
                    ok(made && l == c.L && r == c.R && top == c.L, "zoom: cropX " + c.X + " shows " + c.L + " on the left and " + c.R + " on the right, to the top edge (" + l + ", " + r + ", " + top + ")");
                }
            }
            // captions: a picture on the clip while its phrase runs, none before and after (the picture here is plain white)
            {
                var caps = new List<Captions.Phrase> { new Captions.Phrase { S = 0.5, E = 1.5, T = "hello" }, new Captions.Phrase { S = 2, E = 2.5, T = "bye" } };
                var drawn = new List<string>(); var white = new byte[Captions.W * Captions.H * 4]; for (int i = 0; i < white.Length; i++) white[i] = 255;
                string co = Path.Combine(dir, "caps 9x16.mp4");
                bool made = Vertical.Make(src, co, 0, 3, null, 0, 0, delegate { }, delegate { return false; }, false, 0.5, caps, delegate(string text) { drawn.Add(text); return white; });
                var cp = Captions.Place(); int cx = (cp.L + cp.R) / 2, cy = (cp.T + cp.B) / 2;
                using (var gc = Gpu.ForFiles()) using (var rc = new VideoReader(gc, co))
                {
                    IntPtr tex; long t; string before = "?", during = "?", between = "?", later = "?";
                    foreach (var at in new[] { 0.2, 1.0, 1.8, 2.8 })
                    {
                        rc.Seek((long)(at * 1e7)); string px = rc.Next(out tex, out t) ? Pixel(gc, tex, rc.W, rc.H, cx, cy) : "none";
                        if (at < 0.5) before = px; else if (at < 1.5) during = px; else if (at < 2) between = px; else later = px;
                    }
                    ok(made && before != "white" && during == "white" && between != "white" && later != "white", "captions: shown only while the phrase runs (" + before + ", " + during + ", " + between + ", " + later + ")");
                }
                ok(drawn.Count == 2 && drawn[0] == "hello" && drawn[1] == "bye", "captions: each phrase is drawn once (" + string.Join("|", drawn) + ")");
                // moved up: the picture is at the new place and no longer at the old one
                string up = Path.Combine(dir, "capsup 9x16.mp4"); double yUp = 0.2; var cu = Captions.Place(yUp);
                bool madeUp = Vertical.Make(src, up, 0, 3, null, 0, 0, delegate { }, delegate { return false; }, false, 0.5, caps, delegate(string text) { return white; }, yUp);
                using (var gu = Gpu.ForFiles()) using (var ru = new VideoReader(gu, up))
                {
                    IntPtr tex; long t; ru.Seek((long)(1.0 * 1e7)); string nw = "?", old = "?";
                    if (ru.Next(out tex, out t)) { nw = Pixel(gu, tex, ru.W, ru.H, (cu.L + cu.R) / 2, (cu.T + cu.B) / 2); old = Pixel(gu, tex, ru.W, ru.H, cx, cy); }
                    ok(madeUp && nw == "white" && old != "white" && cu.T < cp.T, "captions: dragged up they are drawn higher (" + nw + ", " + old + ")");
                }
                string bad = Path.Combine(dir, "badcaps 9x16.mp4");
                ok(Vertical.Make(src, bad, 0, 3, null, 0, 0, delegate { }, delegate { return false; }, false, 0.5, caps, delegate(string text) { return new byte[10]; }), "captions: a picture of the wrong size is left out, the clip is still made");
            }
        }
        // A test video: the left half red, the right half blue, a still picture
        static void MakeHalves(string path, int w, int h, int sec)
        {
            using (var g = Gpu.ForFiles())
            {
                IntPtr tex = g.NewTex(w, h, 87, 0, 0x28, 0, 0);
                try
                {
                    var px = new byte[w * h * 4]; for (int i = 0; i < px.Length; i += 4) { bool left = (i / 4) % w < w / 2; px[i] = (byte)(left ? 0 : 230); px[i + 1] = 0; px[i + 2] = (byte)(left ? 230 : 0); px[i + 3] = 255; } g.Upload(tex, px, w);
                    using (var wr = new Writer(g, path, w, h, 30, 6000000, false)) { wr.Offline = true; wr.SrcW = w; wr.SrcH = h; for (int f = 0; f < sec * 30; f++) wr.Frame(tex, f * 10000000L / 30); wr.Finish(); }
                }
                finally { Marshal.Release(tex); }
            }
        }
        // A test video: red for the first half, then blue, fps a second, with a 440 Hz tone when sound is on
        static void MakeTest(string path, int w, int h, int sec, bool sound, int fps = 60)
        {
            using (var g = Gpu.ForFiles())
            {
                IntPtr red = g.NewTex(w, h, 87, 0, 0x28, 0, 0), blue = g.NewTex(w, h, 87, 0, 0x28, 0, 0);
                try
                {
                    var px = new byte[w * h * 4]; for (int i = 0; i < px.Length; i += 4) { px[i] = 0; px[i + 1] = 0; px[i + 2] = 230; px[i + 3] = 255; } g.Upload(red, px, w);
                    for (int i = 0; i < px.Length; i += 4) { px[i] = 230; px[i + 2] = 0; } g.Upload(blue, px, w);
                    using (var wr = new Writer(g, path, w, h, fps, 8000000, sound))
                    {
                        wr.Offline = true; wr.SrcW = w; wr.SrcH = h; var pcm = new byte[4800 * 4];
                        for (int f = 0; f < sec * fps; f++)
                        {
                            long t = f * 10000000L / fps; wr.Frame(f < sec * fps / 2 ? red : blue, t); int per = fps / 10;
                            if (sound && f % per == 0) { for (int i = 0; i < 4800; i++) { short v = (short)(8000 * Math.Sin(2 * Math.PI * 440 * (f / per * 4800 + i) / 48000.0)); pcm[i * 4] = pcm[i * 4 + 2] = (byte)v; pcm[i * 4 + 1] = pcm[i * 4 + 3] = (byte)(v >> 8); } wr.Sound(pcm, pcm.Length, t); }
                        }
                        wr.Finish();
                    }
                }
                finally { Marshal.Release(red); Marshal.Release(blue); }
            }
        }
        // The colour of one pixel of a BGRA texture: red, blue, white or other
        static string Pixel(Gpu g, IntPtr tex, int w, int h, int x, int y)
        {
            var b = g.Read(tex, w, h); int i = (y * w + x) * 4; int bl = b[i], gr = b[i + 1], rd = b[i + 2];
            if (bl > 200 && gr > 200 && rd > 200) return "white"; if (rd > 150 && bl < 90 && gr < 90) return "red"; if (bl > 150 && rd < 90 && gr < 90) return "blue"; return "other " + rd + "," + gr + "," + bl;
        }
    }
}
