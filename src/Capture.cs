using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace JesseMode
{
    // Choices of one kind of video
    public class VideoSet
    {
        public int Fps = 60, Quality = 2; public string Size = Best(Screens.MaxHeight()), Dir = ""; public bool Mic = true, Game = true, Cursor = true, Own = false; // Own: Jesse Mode's own floating windows and messages are part of the recording
        public static readonly int ScreenHz = Screens.MaxHz(); // the fastest screen, as it is set now
        public static readonly int[] FpsList = Rates(ScreenHz); public static readonly string[] Sizes = { "2160", "1440", "1080", "720", "480" };
        // Only what this computer's screen shows: a 60 Hz screen has no more than 60 new pictures a second, a 300 Hz one has 300
        public static int[] Rates(int hz)
        {
            if (hz < 24) hz = 60; // unknown
            var l = new List<int> { 24, 30 };
            foreach (int r in new[] { 60, 90, 120, 144, 165, 240, 360 }) if (r <= hz + 2) l.Add(r); // 59.94 Hz counts as 60
            if (hz > 30 && l.All(x => Math.Abs(x - hz) > 2)) l.Add(hz); // 50, 75, 100, 180, 300 Hz...
            l.Sort(); return l.ToArray();
        }
        public void Fix() { if (!FpsList.Contains(Fps)) Fps = FpsList.Where(x => x <= Fps).DefaultIfEmpty(FpsList[0]).Max(); Quality = Math.Max(0, Math.Min(3, Quality)); if (!Sizes.Contains(Size)) Size = Best(Screens.MaxHeight()); Dir = Dir ?? ""; }
        // The largest of the sizes this screen can fill: for a new user, and in place of the old "same as screen"
        public static string Best(int high) { return Sizes.FirstOrDefault(x => int.Parse(x) <= high) ?? Sizes.Last(); }
        public string Folder(string sub) { return Dir != "" ? Dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "JesseMode", sub); }
        public VideoSet Copy() { return (VideoSet)MemberwiseClone(); }
        // Picture size inside the screen's shape: never larger than the screen, always even
        public void Fit(int sw, int sh, out int w, out int h)
        {
            h = Math.Min(sh, int.Parse(Size)); double k = h / (double)sh; w = (int)Math.Round(sw * k);
            if (w > 4096) { h = (int)(h * 4096.0 / w); w = 4096; } w &= ~1; h &= ~1;
        }
        public int Bitrate(int w, int h) { double[] bpp = { 0.045, 0.075, 0.12, 0.19 }; return (int)Math.Max(1500000, Math.Min(120e6, bpp[Quality] * w * h * Math.Pow(Fps / 30.0, 0.75) * 30)); }
    }

    // The refresh rate of the screens
    static class Screens
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayDevice { public int Cb; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text; public int State; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id, Key; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public short Spec, Driver, Size, Extra; public int Fields, X, Y, Orientation, Fixed;
            public short Color, Duplex, YRes, TT, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public short LogPixels;
            public int Bits, Width, Height, Flags, Hz, Icm, IcmIntent, Media, Dither, R1, R2, PanW, PanH; // 220 bytes, as Windows has it
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string dev, int i, ref DisplayDevice d, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string dev, int mode, ref DevMode m);
        public static int MaxHz() { int high; return Max(out high); }
        public static int MaxHeight() { int high; Max(out high); return high > 0 ? high : 1080; }
        // The fastest rate and the tallest picture of the screens in use
        static int Max(out int high)
        {
            int best = 0; high = 0;
            try
            {
                for (int i = 0; i < 16; i++)
                {
                    var d = new DisplayDevice(); d.Cb = Marshal.SizeOf(d); if (!EnumDisplayDevicesW(null, i, ref d, 0)) break;
                    if ((d.State & 1) == 0) continue; // not on the desktop
                    var m = new DevMode(); m.Size = (short)Marshal.SizeOf(m);
                    if (!EnumDisplaySettingsW(d.Name, -1, ref m)) continue; high = Math.Max(high, m.Height); if (m.Hz > 1) best = Math.Max(best, m.Hz); // -1: as it is set now; 0 and 1 mean "the hardware's default"
                }
            }
            catch (Exception) { }
            return best;
        }
    }

    static class Clock { static readonly Stopwatch s = Stopwatch.StartNew(); public static long Now { get { return (long)(s.ElapsedTicks * (10000000.0 / Stopwatch.Frequency)); } } } // 100 ns

    // Sound of the computer and of the microphone, placed on one time line so it can be mixed for any recording
    class SoundHub : IDisposable
    {
        const int N = 48000 * 6; // 6 seconds
        readonly float[] sys = new float[N * 2], mic = new float[N]; long sysAt, micAt; readonly object lk = new object();
        readonly Engine eng; Thread t; volatile bool stop; volatile string dev = "";
        public SoundHub(Engine e) { eng = e; eng.Tap = Mic; t = new Thread(Loop) { IsBackground = true, Name = "jm-loop", Priority = ThreadPriority.AboveNormal }; t.SetApartmentState(ApartmentState.MTA); t.Start(); }
        static long Pos(long now) { return now * 48 / 10000; }
        // Where new data goes: right after the last piece, or at the clock after a silence
        static long Place(ref long at, int n, long now) { long want = Pos(now) - n; if (Math.Abs(at - want) > 3800) at = Math.Max(0, want); long r = at; at += n; return r; }
        void Mic(float[] b, int n)
        {
            lock (lk) { long from = micAt, p = Place(ref micAt, n, Clock.Now); Wipe(mic, from, p, 1); for (int i = 0; i < n; i++) mic[(p + i) % N] = b[i]; }
        }
        static void Wipe(float[] d, long from, long to, int ch) { if (to <= from) return; if (to - from > N) from = to - N; for (long i = from; i < to; i++) for (int c = 0; c < ch; c++) d[i % N * ch + c] = 0; }
        void Loop()
        {
            while (!stop)
            {
                try
                {
                    string id = dev = Devices.ResolveId("", Devices.Render); long check = Clock.Now + 20000000; var buf = new float[0];
                    using (var s = new AudioStream(id, Devices.Render, 2, true))
                        while (!stop)
                        {
                            s.Event.WaitOne(50);
                            if (Clock.Now > check) { check = Clock.Now + 20000000; if (Devices.ResolveId("", Devices.Render) != id) break; }
                            uint pk; AudioException.Check(s.In.GetNextPacketSize(out pk));
                            while (pk > 0)
                            {
                                IntPtr p; uint fr, fl; long a, q; AudioException.Check(s.In.GetBuffer(out p, out fr, out fl, out a, out q)); int n = (int)fr;
                                if (buf.Length < n * 2) buf = new float[n * 2]; if ((fl & 2) != 0) Array.Clear(buf, 0, n * 2); else Marshal.Copy(p, buf, 0, n * 2);
                                AudioException.Check(s.In.ReleaseBuffer(fr));
                                lock (lk) { long from = sysAt, at = Place(ref sysAt, n, Clock.Now); Wipe(sys, from, at, 2); for (int i = 0; i < n; i++) { long k = (at + i) % N * 2; sys[k] = buf[2 * i]; sys[k + 1] = buf[2 * i + 1]; } }
                                AudioException.Check(s.In.GetNextPacketSize(out pk));
                            }
                        }
                }
                catch (Exception) { for (int i = 0; i < 10 && !stop; i++) Thread.Sleep(100); }
            }
        }
        // Newest position that is safe to read: sound arrives a little late
        public static long Safe(long now) { return Pos(now) - 14400; }
        public float GameRms, MicRms;
        public byte[] Read(long pos, int n, bool game, bool voice)
        {
            var o = new byte[n * 4]; double gs = 0, ms = 0; bool twice = eng.VoiceIsOn(dev);
            lock (lk)
                for (int i = 0; i < n; i++)
                {
                    long p = pos + i; float l = 0, r = 0, m = 0;
                    if (p >= 0 && p < sysAt && p >= sysAt - N) { l = sys[p % N * 2]; r = sys[p % N * 2 + 1]; }
                    if (p >= 0 && p < micAt && p >= micAt - N) m = mic[p % N];
                    gs += l * l + r * r; ms += m * m;
                    float x = game ? l : 0, y = game ? r : 0; if (voice && !(twice && game)) { x += m; y += m; }
                    short a = Clip(x), b = Clip(y); o[4 * i] = (byte)a; o[4 * i + 1] = (byte)(a >> 8); o[4 * i + 2] = (byte)b; o[4 * i + 3] = (byte)(b >> 8);
                }
            if (n > 0) { GameRms = (float)Math.Sqrt(gs / (2 * n)); MicRms = (float)Math.Sqrt(ms / n); }
            return o;
        }
        static short Clip(float v) { float a = Math.Abs(v); if (a > 0.8f) { a = 0.8f + 0.19f * (float)Math.Tanh((a - 0.8f) / 0.19f); v = v < 0 ? -a : a; } return (short)(v * 32767); }
        public void Dispose() { stop = true; eng.Tap = null; t.Join(1500); }
    }

    abstract class VideoSink
    {
        public int Fps; public long Next; public bool Cursor; public Writer W;
        public abstract void Tick(Gpu g, IntPtr pic, long now);
        public abstract void End(); // last call, on the capture thread
        public Action<string> Failed;
    }

    // Reads the screen only while something needs it
    class ScreenCap : IDisposable
    {
        readonly Engine eng; readonly List<VideoSink> sinks = new List<VideoSink>(); readonly Queue<Action<Gpu>> todo = new Queue<Action<Gpu>>();
        Thread t; volatile bool stop; readonly object lk = new object(); public SoundHub Sound;
        [DllImport("winmm.dll")] static extern int timeBeginPeriod(int ms);
        [DllImport("winmm.dll")] static extern int timeEndPeriod(int ms);
        public ScreenCap(Engine e) { eng = e; }
        public void Do(Action<Gpu> a) { lock (lk) { todo.Enqueue(a); if (t == null && !stop) { t = new Thread(Run) { IsBackground = true, Name = "jm-screen", Priority = ThreadPriority.AboveNormal }; t.SetApartmentState(ApartmentState.MTA); t.Start(); } Monitor.PulseAll(lk); } }
        // The sink is made on the capture thread, because it needs the graphics card. fail gets the reason.
        public void Add(Func<Gpu, VideoSink> make, Action<VideoSink> ok, Action<string> fail)
        {
            Do(delegate(Gpu g)
            {
                if (g == null) { fail(gpuError); return; }
                try { if (Sound == null) Sound = new SoundHub(eng); var s = make(g); s.Next = Clock.Now; sinks.Add(s); ok(s); } catch (Exception e) { Program_Log(e); fail(e.Message); }
            });
        }
        public void Remove(VideoSink s, Action done) { Do(delegate { if (sinks.Remove(s)) { try { s.End(); } catch (Exception e) { Program_Log(e); if (s.Failed != null) s.Failed(e.Message); } } if (done != null) done(); }); }
        public static Action<Exception> Program_Log = delegate { };
        string gpuError = "";
        void Run()
        {
            Gpu g = null; timeBeginPeriod(1); long idleFrom = Clock.Now;
            try
            {
                while (true)
                {
                    Action<Gpu> a = null;
                    lock (lk)
                    {
                        if (todo.Count > 0) a = todo.Dequeue();
                        else if (sinks.Count == 0)
                        {
                            if (stop || Clock.Now - idleFrom > 20000000) { t = null; break; }
                            Monitor.Wait(lk, 200); continue;
                        }
                    }
                    if (a != null)
                    {
                        if (g == null) try { g = new Gpu(); g.BeforeResize = delegate { foreach (var s in sinks) { s.W.Resized(); var r = s as ReplaySink; if (r != null) r.Resized(); var k = s as RecordSink; if (k != null && k.Win == null) k.Resized(); } }; for (int i = 0; i < 40 && !g.Ready; i++) { g.Update(); if (!g.Ready) Thread.Sleep(20); } if (!g.Ready) throw new MediaException(unchecked((int)0x887A0027), "screen"); } catch (Exception e) { Program_Log(e); gpuError = e.Message; if (g != null) { g.Dispose(); g = null; } }
                        try { a(g); } catch (Exception e) { Program_Log(e); }
                        idleFrom = Clock.Now; continue;
                    }
                    long now = Clock.Now, next = sinks.Min(s => s.Next);
                    if (next > now) { int ms = (int)((next - now) / 10000); Thread.Sleep(Math.Max(1, Math.Min(ms, 20))); continue; }
                    g.Update(); now = Clock.Now; IntPtr plain = g.Picture(false), cur = IntPtr.Zero;
                    foreach (var s in sinks.Where(x => x.Next <= now).ToArray())
                    {
                        long step = 10000000 / s.Fps; s.Next += step; if (now - s.Next > step * 4) s.Next = now + step; // fell behind: do not try to catch up
                        IntPtr pic = plain; if (s.Cursor) { if (cur == IntPtr.Zero) cur = g.Picture(true); pic = cur; }
                        try { s.Tick(g, pic, now); }
                        catch (Exception e) { Program_Log(e); sinks.Remove(s); try { s.End(); } catch (Exception x) { Program_Log(x); } if (s.Failed != null) s.Failed(e.Message); }
                    }
                }
            }
            catch (Exception e) { Program_Log(e); lock (lk) t = null; foreach (var s in sinks.ToArray()) { try { s.End(); } catch (Exception) { } if (s.Failed != null) s.Failed(e.Message); } sinks.Clear(); }
            finally { timeEndPeriod(1); if (g != null) g.Dispose(); var h = Sound; Sound = null; if (h != null) h.Dispose(); }
        }
        // One picture of the screen. format 0: PNG, 1: high JPG, 2: small JPG
        public void Shot(string path, int format, bool cursor, Action<string> done)
        {
            Do(delegate(Gpu g)
            {
                if (g == null) { done(gpuError); return; }
                g.Update(); int w = g.W, h = g.H; var b = g.Read(g.Picture(cursor), w, h);
                Task.Factory.StartNew(delegate
                {
                    string err = null;
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb))
                        {
                            var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb); Marshal.Copy(b, 0, d.Scan0, b.Length); bmp.UnlockBits(d);
                            if (format == 0) bmp.Save(path, ImageFormat.Png);
                            else { var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, format == 1 ? 93L : 70L); bmp.Save(path, ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), ep); }
                        }
                    }
                    catch (Exception e) { err = e.Message; }
                    done(err);
                });
            });
        }
        public void Dispose()
        {
            Thread th; lock (lk) { stop = true; th = t; if (th != null) { todo.Enqueue(delegate { foreach (var s in sinks.ToArray()) try { s.End(); } catch (Exception e) { Program_Log(e); } sinks.Clear(); }); Monitor.PulseAll(lk); } }
            if (th != null) th.Join(15000); // a recording must be closed properly or the file is lost
        }
    }

    // Screen recording into a file
    class RecordSink : VideoSink
    {
        readonly VideoSet set; readonly ScreenCap scr; public readonly string Path_; long start = -1, pausedAt = -1, lost, audioAt = -1, audioOut; volatile bool paused; bool wasPaused;
        public bool Paused { get { return paused; } set { paused = value; } }
        public long Length; // 100 ns
        public readonly WinCap Win; // only one program, or null for the whole screen
        // A small copy of what is recorded, a few times a second, for the record page: BGRA bytes, width, height
        public volatile Action<byte[], int, int> Preview; long peekAt; Scaler peek; IntPtr peekTex; int pw, ph;
        // The camera: alone, or a small picture on top of the screen at CamX, CamY (fractions of the picture) and CamS wide (fraction of its width)
        public readonly CamFeed Cam; readonly bool camOnly; public volatile float CamX, CamY, CamS;
        IntPtr camTex, camSmall, mix; Scaler camScale; long camSeen; bool camGot; int mixW, mixH;
        public RecordSink(ScreenCap s, Gpu g, VideoSet v, string path, IntPtr hwnd = default(IntPtr), CamFeed cam = null, bool camAlone = false)
        {
            scr = s; set = v; Path_ = path; Fps = v.Fps; Cursor = v.Cursor; int w, h; Cam = cam; camOnly = cam != null && camAlone; CamX = 0.76f; CamY = 0.7f; CamS = 0.22f;
            try
            {
                if (camOnly) { Cursor = false; hwnd = IntPtr.Zero; camTex = g.NewTex(cam.W, cam.H, 87, 0, 0x28, 0, 0); }
                else if (cam != null) camTex = g.NewTex(cam.W, cam.H, 87, 0, 0x28, 0, 0);
                if (hwnd != IntPtr.Zero) { Win = new WinCap(g, hwnd, v.Cursor); Cursor = false; } // the window comes with its own pointer
                int sw = SrcW(g), sh = SrcH(g);
                v.Fit(sw, sh, out w, out h); w = Math.Max(2, w); h = Math.Max(2, h); Directory.CreateDirectory(Path.GetDirectoryName(path));
                W = new Writer(g, path, w, h, Fps, v.Bitrate(w, h), v.Mic || v.Game); if (Win != null || camOnly) { W.SrcW = sw; W.SrcH = sh; }
            }
            catch { if (Win != null) Win.Dispose(); FreeCam(); throw; }
        }
        int SrcW(Gpu g) { return camOnly ? Cam.W : Win != null ? Win.W : g.W; }
        int SrcH(Gpu g) { return camOnly ? Cam.H : Win != null ? Win.H : g.H; }
        // The newest camera picture into its texture; false while the camera has given nothing yet
        bool PullCam(Gpu g, out bool fresh)
        {
            fresh = false; if (Cam.Error != null) throw new MediaException(-1, Cam.Error);
            var b = Cam.Newest(ref camSeen); if (b != null) { g.Upload(camTex, b, Cam.W); camGot = fresh = true; }
            return camGot;
        }
        // The screen with the camera on top, in a texture of our own (the screen picture is shared with Moments)
        IntPtr WithCam(Gpu g, IntPtr pic, bool fresh)
        {
            int sw = SrcW(g), sh = SrcH(g);
            if (mix == IntPtr.Zero || mixW != sw || mixH != sh) { Com.Free(ref mix); mix = g.NewTex(sw, sh, 87, 0, 0x28, 0, 0); mixW = sw; mixH = sh; }
            int bw = Math.Max(64, Math.Min(sw, (int)Math.Round(CamS * sw))) & ~1, bh = Math.Max(2, Math.Min(sh, (int)Math.Round((double)bw * Cam.H / Cam.W))) & ~1;
            if (camScale == null || camScale.W != bw || camScale.H != bh) { if (camScale != null) camScale.Dispose(); Com.Free(ref camSmall); camScale = new Scaler(g, bw, bh, false, Cam.W, Cam.H); camSmall = g.NewTex(bw, bh, 87, 0, 0x28, 0, 0); fresh = true; }
            if (fresh) camScale.Run(camTex, camSmall);
            int x = Math.Max(0, Math.Min(sw - bw, (int)Math.Round(CamX * sw))), y = Math.Max(0, Math.Min(sh - bh, (int)Math.Round(CamY * sh)));
            g.Copy(mix, pic); g.CopyAt(mix, x, y, camSmall); return mix;
        }
        void FreeCam() { if (camScale != null) { camScale.Dispose(); camScale = null; } Com.Free(ref camSmall); Com.Free(ref camTex); Com.Free(ref mix); if (Cam != null) CamFeed.Done(Cam); }
        public override void Tick(Gpu g, IntPtr pic, long now)
        {
            if (Win != null) { Win.Pump(); if (!Win.Got) return; pic = Win.Tex; } // nothing from the window yet
            if (Cam != null)
            {
                bool fresh; bool got = PullCam(g, out fresh);
                if (camOnly) { if (!got) return; pic = camTex; }
                else if (got) pic = WithCam(g, pic, fresh);
            }
            if (start < 0) { start = now; audioAt = SoundHub.Safe(now) + 14400; }
            bool p = paused;
            if (p != wasPaused)
            {
                wasPaused = p;
                if (p) { Sound(now, now); pausedAt = now; } else { lost += now - pausedAt; audioAt = SoundHub.Safe(now) + 14400; }
            }
            if (p) return;
            Length = now - start - lost; W.Frame(pic, Length); Sound(now, SoundTo(now));
            Peek(g, pic, now);
        }
        void Peek(Gpu g, IntPtr pic, long now)
        {
            var show = Preview; if (show == null || now - peekAt < 2000000) return; peekAt = now;
            try
            {
                int sw = SrcW(g), sh = SrcH(g);
                if (peek == null) { pw = 640; ph = Math.Max(2, (int)(640.0 * sh / sw) & ~1); if (ph > 480) { ph = 480; pw = Math.Max(2, (int)(480.0 * sw / sh) & ~1); } peek = new Scaler(g, pw, ph, false, sw, sh); peekTex = g.NewTex(pw, ph, 87, 0, 0x20, 0, 0); }
                peek.Run(pic, peekTex); show(g.Read(peekTex, pw, ph), pw, ph);
            }
            catch (MediaException) { Preview = null; Resized(); } // the preview is a nicety: the recording goes on without it
        }
        public void Resized() { if (peek != null) { peek.Dispose(); peek = null; } Com.Free(ref peekTex); }
        long SoundTo(long now) { return now - 3000000; }
        void Sound(long now, long upTo)
        {
            if (!W.HasSound) return; long to = upTo * 48 / 10000; int n = (int)Math.Min(to - audioAt, 48000); if (n < 480) return;
            W.Sound(scr.Sound.Read(audioAt, n, set.Game, set.Mic), n * 4, audioOut * 10000000 / 48000); audioAt += n; audioOut += n;
        }
        public override void End()
        {
            try { if (start >= 0 && !wasPaused) { Thread.Sleep(60); Sound(Clock.Now, start + lost + Length); } W.Finish(); } finally { W.Dispose(); Resized(); if (Win != null) Win.Dispose(); FreeCam(); }
        }
    }

    // The last minutes, kept on disk in small files that are deleted as they get old
    class ReplayStore : IDisposable
    {
        class Seg { public string File; public FileStream F; public long Last; }
        struct Item { public Seg S; public long Off, T; public int Len; public bool Key, Snd; }
        readonly string dir; readonly List<Seg> segs = new List<Seg>(); readonly List<Item> items = new List<Item>(); readonly object lk = new object(); byte[] header; int busy; bool dead;
        public long Keep; public long Newest; readonly int w, h, fps, rate; readonly bool snd;
        public static readonly string Root = Path.Combine(Path.GetTempPath(), "JesseModeMoments");
        public ReplayStore(int w_, int h_, int f, int bitrate, bool sound, long keep) { w = w_; h = h_; fps = f; rate = bitrate; snd = sound; Keep = keep; dir = Path.Combine(Root, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir); }
        public void Video(long t, byte[] b) { byte[] hd; bool key = Media.Parse(b, out hd); lock (lk) { if (hd != null && header == null) header = hd; Put(t, b, key, false); } }
        public void Audio(long t, byte[] b) { lock (lk) Put(t, b, false, true); }
        void Put(long t, byte[] b, bool key, bool s)
        {
            if (dead) return; Seg g = segs.Count > 0 ? segs[segs.Count - 1] : null;
            if (g == null || (key && t - FirstOf(g) > 50000000)) { g = new Seg { File = Path.Combine(dir, t + ".bin") }; g.F = new FileStream(g.File, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 18); segs.Add(g); Prune(t); }
            items.Add(new Item { S = g, Off = g.F.Position, Len = b.Length, T = t, Key = key, Snd = s }); g.F.Write(b, 0, b.Length); g.Last = Math.Max(g.Last, t); Newest = Math.Max(Newest, t);
        }
        long FirstOf(Seg g) { string n = Path.GetFileNameWithoutExtension(g.File); return long.Parse(n); }
        void Prune(long now)
        {
            if (busy > 0) return; int n = 0; while (n < segs.Count - 1 && segs[n].Last < now - Keep - 150000000) n++;
            for (int i = 0; i < n; i++) { var g = segs[0]; segs.RemoveAt(0); items.RemoveAll(x => x.S == g); Kill(g); }
        }
        static void Kill(Seg g) { try { g.F.Dispose(); File.Delete(g.File); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        // Writes from..to into an MP4. Starts at the full picture just before "from".
        public double Export(long from, long to, string path)
        {
            List<Item> l; byte[] hd;
            lock (lk)
            {
                if (dead) throw new InvalidOperationException("closed"); hd = header; int first = -1;
                for (int i = 0; i < items.Count; i++) if (!items[i].Snd && items[i].Key && (first < 0 || items[i].T <= from)) first = i;
                if (first < 0 || hd == null) throw new InvalidOperationException(L.T("لم يُسجّل شيء بعد")); long t0 = items[first].T;
                l = items.Where(x => x.T >= t0 && x.T <= to).OrderBy(x => x.T).ToList(); foreach (var s in segs) s.F.Flush(); busy++;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)); long t0 = l.First(x => !x.Snd && x.Key).T, end = t0; var open = new Dictionary<Seg, FileStream>();
                try
                {
                    using (var wr = new Writer(path, w, h, fps, rate, hd, snd))
                    {
                        foreach (var x in l)
                        {
                            FileStream f; if (!open.TryGetValue(x.S, out f)) open[x.S] = f = new FileStream(x.S.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 18);
                            var b = new byte[x.Len]; f.Position = x.Off; int got = 0; while (got < b.Length) { int k = f.Read(b, got, b.Length - got); if (k <= 0) throw new EndOfStreamException(); got += k; }
                            if (x.Snd) wr.Sound(b, b.Length, x.T - t0); else wr.Encoded(b, x.T - t0, x.Key); end = Math.Max(end, x.T);
                        }
                        wr.Finish();
                    }
                }
                finally { foreach (var f in open.Values) f.Dispose(); }
                return (end - t0) / 1e7;
            }
            finally { lock (lk) { busy--; if (dead && busy == 0) Clear(); } }
        }
        void Clear() { foreach (var g in segs) Kill(g); segs.Clear(); items.Clear(); try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        public void Dispose() { lock (lk) { dead = true; if (busy == 0) Clear(); } }
        // Files left by a crash
        public static void Sweep() { try { if (Directory.Exists(Root)) Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    class ReplaySink : VideoSink
    {
        readonly ScreenCap scr; readonly VideoSet set; public readonly ReplayStore Store; public Excite Judge; public volatile bool Watch; public Action<double> Found; long start = -1, audioAt, judgeAt, motionAt, gameAt; bool inGame, d1, d2; int clicks; float motion, gr, mr;
        Scaler tiny; IntPtr tinyTex; byte[] before;
        public bool InGame { get { return inGame; } }
        public ReplaySink(ScreenCap s, Gpu g, VideoSet v, double seconds, double sens)
        {
            scr = s; set = v; Fps = v.Fps; Cursor = v.Cursor; int w, h; v.Fit(g.W, g.H, out w, out h); int br = v.Bitrate(w, h); Judge = new Excite { Sensitivity = sens };
            Store = new ReplayStore(w, h, Fps, br, v.Mic || v.Game, (long)(seconds * 1e7)); try { W = new Writer(g, w, h, Fps, br, Store.Video); } catch { Store.Dispose(); throw; }
        }
        public long Now { get { return start < 0 ? 0 : Clock.Now - start; } }
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int k);
        void Clicks() { bool a = GetAsyncKeyState(1) < 0, b = GetAsyncKeyState(2) < 0; if (a && !d1) clicks++; if (b && !d2) clicks++; d1 = a; d2 = b; }
        public override void Tick(Gpu g, IntPtr pic, long now)
        {
            if (Media.Error != null) { var e = Media.Error; Media.Error = null; throw e; }
            if (start < 0) { start = now; audioAt = now * 48 / 10000; judgeAt = motionAt = now; }
            W.Frame(pic, now - start);
            int n = (int)Math.Min(SoundHub.Safe(now) - audioAt, 48000);
            if (n >= 960) { var b = scr.Sound.Read(audioAt, n, set.Game, set.Mic); gr = Math.Max(gr, scr.Sound.GameRms); mr = Math.Max(mr, scr.Sound.MicRms); if (set.Mic || set.Game) Store.Audio((audioAt * 10000 / 48) - start, b); audioAt += n; }
            if (!Watch) { Judge.Reset(); return; }
            Clicks();
            if (now - gameAt > 10000000) { gameAt = now; bool was = inGame; inGame = Foreground.Game() != ""; if (inGame != was) Judge.Reset(); }
            if (inGame && now - motionAt > 2000000) { motionAt = now; Motion(g, pic); }
            if (now - judgeAt >= 1000000)
            {
                judgeAt = now; if (inGame && Judge.Feed(gr, mr, clicks, motion)) { var f = Found; if (f != null) f(Judge.Score); }
                gr = mr = 0; clicks = 0;
            }
        }
        void Motion(Gpu g, IntPtr pic)
        {
            const int tw = 64, th = 36; if (tiny == null) { tiny = new Scaler(g, tw, th, false); if (tinyTex == IntPtr.Zero) tinyTex = g.NewTex(tw, th, 87, 0, 0x20, 0, 0); }
            tiny.Run(pic, tinyTex); var b = g.Read(tinyTex, tw, th);
            if (before != null) { long d = 0; for (int i = 0; i < b.Length; i += 4) d += Math.Abs(b[i + 1] - before[i + 1]) + Math.Abs(b[i + 2] - before[i + 2]); motion = d / (float)(tw * th * 2 * 255); }
            before = b;
        }
        public void Resized() { if (tiny != null) { tiny.Dispose(); tiny = null; } }
        public override void End() { try { W.Finish(); } catch (MediaException) { } finally { Resized(); Com.Free(ref tinyTex); W.Dispose(); Store.Dispose(); } }
    }

    // Guesses an exciting moment from sudden changes, compared with what is usual for this game. Fed 10 times a second.
    class Excite
    {
        public double Sensitivity = 50; // 0..100
        public int Off; // signals the user switched off for this game: 1 game sound, 2 voice, 4 clicks, 8 motion
        public double Score; int ticks, rest; readonly double[] mean = new double[4], dev = new double[4], heat = new double[4]; double[] fast = new double[4];
        static readonly double[] Weight = { 0.34, 0.40, 0.26, 0.22 };
        public void Reset() { ticks = 0; rest = 0; Score = 0; Array.Clear(mean, 0, 4); Array.Clear(dev, 0, 4); Array.Clear(heat, 0, 4); Array.Clear(fast, 0, 4); }
        public double Threshold { get { return 0.9 - Sensitivity / 100 * 0.65; } }
        static double Db(double v) { return 20 * Math.Log10(Math.Max(v, 0.0005)); }
        public bool Feed(double game, double mic, int clicks, double motion)
        {
            double[] x = { Db(game), Db(mic), clicks, motion * 100 }, floor = { 3, 5, 0.25, 2 }; double s = 0; ticks++;
            for (int i = 0; i < 4; i++)
            {
                fast[i] = ticks == 1 ? x[i] : fast[i] + (x[i] - fast[i]) * (i == 2 ? 0.12 : 0.4);
                double k = ticks < 100 ? 1.0 / ticks : 0.004, d = fast[i] - mean[i]; double z = ticks < 100 ? 0 : d / Math.Max(floor[i], dev[i]);
                mean[i] += d * k; dev[i] += (Math.Abs(d) - dev[i]) * k;
                double v = Math.Max(0, Math.Min(1, (z - 1.5) / 2.5)); heat[i] = Math.Max(v, heat[i] * 0.965); if ((Off >> i & 1) == 0) s += heat[i] * Weight[i]; // different signs close together add up
            }
            Score = Math.Min(1, s); if (rest > 0) { rest--; return false; }
            if (ticks < 200 || Score < Threshold) return false;
            rest = 300; return true; // at most one in 30 seconds
        }
    }

    // What the player is looking at
    static class Foreground
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RectI r);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RectI r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref PointI p);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        static readonly string[] Shell = { "Progman", "WorkerW", "Shell_TrayWnd", "XamlExplorerHostIslandWindow", "Windows.UI.Core.CoreWindow", "MultitaskingViewFrame", "ForegroundStaging", "LockScreenControllerProxyWindow" };
        static readonly string[] NotGames = { "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "explorer", "vlc", "mpc-hc64", "wmplayer", "microsoft.media.player", "powerpnt", "netflix", "spotify", "discord", "obs64", "code", "devenv", "applicationframehost" };
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(int me, int other, bool on);
        [DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        // Brings one of our windows in front of the browser, after a sign-in there. Windows does not let a program that is
        // behind take the front by itself, so it joins the input of the window in front for a moment (and, if that is not
        // enough, a tap of Alt, which counts as the user's own input).
        public static void Bring(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            if (IsIconic(h)) ShowWindow(h, 9); // restore
            IntPtr fg = GetForegroundWindow(); if (fg == h) return;
            int pid, other = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out pid), me = GetCurrentThreadId();
            bool joined = other != 0 && other != me && AttachThreadInput(me, other, true);
            try { BringWindowToTop(h); SetForegroundWindow(h); }
            finally { if (joined) AttachThreadInput(me, other, false); }
            if (GetForegroundWindow() != h) { keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); SetForegroundWindow(h); }
        }
        static int lastPid; static string lastName = "";
        static bool Mine(IntPtr h) { int pid; GetWindowThreadProcessId(h, out pid); return pid == Process.GetCurrentProcess().Id; }
        static string Name(IntPtr h) { int pid; GetWindowThreadProcessId(h, out pid); if (pid != lastPid) { lastPid = pid; try { using (var p = Process.GetProcessById(pid)) lastName = p.ProcessName.ToLowerInvariant(); } catch (Exception) { lastName = ""; } } return lastName; }
        static bool Usable(IntPtr h) { if (h == IntPtr.Zero || IsIconic(h) || Mine(h)) return false; var s = new System.Text.StringBuilder(128); GetClassName(h, s, 128); return !Shell.Contains(s.ToString()); }
        // A program that fills a whole screen and is not a browser or a player
        public static bool Fills()
        {
            IntPtr h = GetForegroundWindow(); if (!Usable(h)) return false; RectI r; if (!GetWindowRect(h, out r)) return false; var m = System.Windows.Forms.Screen.FromHandle(h).Bounds;
            return r.L <= m.Left && r.T <= m.Top && r.R >= m.Right && r.B >= m.Bottom && !NotGames.Contains(Name(h));
        }
        // The program in front when it is a game: one the app knows by name (even in a window), or any program that fills a screen. "" otherwise.
        public static string Game()
        {
            IntPtr h = GetForegroundWindow(); if (!Usable(h)) return ""; string n = Name(h); if (n == "") return "";
            if (GameBook.Find(n) != null) return n; return Fills() ? n : "";
        }
        // The file of the program in front (for its icon). "" when Windows does not allow reading it.
        public static string PathOf()
        {
            try { IntPtr h = GetForegroundWindow(); int pid; GetWindowThreadProcessId(h, out pid); using (var p = Process.GetProcessById(pid)) return p.MainModule.FileName; }
            catch (Exception) { return ""; }
        }
        // Centre of the game's picture, or of the screen
        public static Point Centre(bool game)
        {
            IntPtr h = GetForegroundWindow(); var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            if (game && Usable(h))
            {
                RectI c; var p = new PointI();
                if (GetClientRect(h, out c) && ClientToScreen(h, ref p) && c.R > 600 && c.B > 400 && !NotGames.Contains(Name(h))) return new Point(p.X + c.R / 2, p.Y + c.B / 2);
                if (c.R > 600) b = System.Windows.Forms.Screen.FromHandle(h).Bounds;
            }
            return new Point(b.Left + b.Width / 2, b.Top + b.Height / 2);
        }
    }
}

namespace JesseMode
{
    // Open program windows that can be recorded on their own
    static class Wins
    {
        public class Item { public IntPtr H; public string Exe, Title, Path; public override string ToString() { return Title; } }
        delegate bool EnumD(IntPtr h, IntPtr p);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumD f, IntPtr p);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out RectI v, int n);
        // The visible size of a window, without its shadow
        public static bool Size(IntPtr h, out int w, out int ht) { RectI r; w = ht = 0; if (DwmGetWindowAttribute(h, 9, out r, 16) != 0) return false; w = r.R - r.L; ht = r.B - r.T; return w > 0 && ht > 0; }
        public static List<Item> List()
        {
            var l = new List<Item>(); int me = Process.GetCurrentProcess().Id;
            EnumWindows(delegate(IntPtr h, IntPtr p)
            {
                if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero || (GetWindowLong(h, -20) & 0x80) != 0) return true; // hidden, owned, or a tool window
                int cloak; if (DwmGetWindowAttribute(h, 14, out cloak, 4) == 0 && cloak != 0) return true; // on another desktop, or a suspended store app
                var s = new System.Text.StringBuilder(256); GetWindowText(h, s, 256); string t = s.ToString().Trim(); if (t == "") return true;
                int pid; GetWindowThreadProcessId(h, out pid); if (pid == me) return true;
                string exe = "", path = null; try { using (var pr = Process.GetProcessById(pid)) { exe = pr.ProcessName; try { path = pr.MainModule.FileName; } catch (Exception) { } } } catch (Exception) { return true; }
                if (exe.Equals("explorer", StringComparison.OrdinalIgnoreCase) && t == "Program Manager") return true;
                l.Add(new Item { H = h, Exe = exe, Title = t, Path = path }); return true;
            }, IntPtr.Zero);
            return l;
        }
        // The window the user picked before: the same one if still open, else the same program
        public static Item Find(string exe, string title)
        {
            if (string.IsNullOrEmpty(exe)) return null; var l = List();
            return l.FirstOrDefault(x => x.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase) && x.Title == title) ?? l.FirstOrDefault(x => x.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
        }
    }
}
