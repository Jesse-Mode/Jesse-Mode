using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace JesseMode
{
    [ComImport, Guid("ca86aa50-c46e-429e-ab27-16d6ac6844cb"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGrab2
    {
        [PreserveSig] int OnClockStart(long a, long b); [PreserveSig] int OnClockStop(long a); [PreserveSig] int OnClockPause(long a); [PreserveSig] int OnClockRestart(long a); [PreserveSig] int OnClockSetRate(long a, float r);
        [PreserveSig] int OnSetPresentationClock(IntPtr c);
        [PreserveSig] int OnProcessSample(ref Guid major, int flags, long t, long d, IntPtr data, int n);
        [PreserveSig] int OnShutdown();
        [PreserveSig] int OnProcessSampleEx(ref Guid major, int flags, long t, long d, IntPtr data, int n, IntPtr attrs);
    }
    [ComImport, Guid("8C7B80BF-EE42-4b59-B1DF-55668E1BDCA8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGrab
    {
        [PreserveSig] int OnClockStart(long a, long b); [PreserveSig] int OnClockStop(long a); [PreserveSig] int OnClockPause(long a); [PreserveSig] int OnClockRestart(long a); [PreserveSig] int OnClockSetRate(long a, float r);
        [PreserveSig] int OnSetPresentationClock(IntPtr c);
        [PreserveSig] int OnProcessSample(ref Guid major, int flags, long t, long d, IntPtr data, int n);
        [PreserveSig] int OnShutdown();
    }
    // Receives the finished H.264 frames
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public class Grabber : IGrab, IGrab2
    {
        internal Action<long, byte[]> Got;
        int Take(long t, IntPtr data, int n) { try { var b = new byte[n]; Marshal.Copy(data, b, 0, n); Got(t, b); } catch (Exception e) { Media.Error = e; } return 0; }
        public int OnClockStart(long a, long b) { return 0; } public int OnClockStop(long a) { return 0; } public int OnClockPause(long a) { return 0; } public int OnClockRestart(long a) { return 0; } public int OnClockSetRate(long a, float r) { return 0; }
        public int OnSetPresentationClock(IntPtr c) { return 0; } public int OnShutdown() { return 0; }
        public int OnProcessSample(ref Guid m, int f, long t, long d, IntPtr data, int n) { return Take(t, data, n); }
        public int OnProcessSampleEx(ref Guid m, int f, long t, long d, IntPtr data, int n, IntPtr a) { return Take(t, data, n); }
    }

    // Windows Media Foundation: video and sound into MP4
    static class Media
    {
        public static Exception Error;
        [DllImport("mfplat.dll")] static extern int MFStartup(int v, int f);
        [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IntPtr t);
        [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out IntPtr a, int n);
        [DllImport("mfplat.dll")] public static extern int MFCreateSample(out IntPtr s);
        [DllImport("mfplat.dll")] public static extern int MFCreateMemoryBuffer(int n, out IntPtr b);
        [DllImport("mfplat.dll")] public static extern int MFCreateDXGIDeviceManager(out int token, out IntPtr m);
        [DllImport("mfplat.dll")] public static extern int MFCreateDXGISurfaceBuffer(ref Guid iid, IntPtr tex, int sub, bool bottomUp, out IntPtr b);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] public static extern int MFCreateSinkWriterFromURL(string url, IntPtr stream, IntPtr attrs, out IntPtr w);
        [DllImport("mfreadwrite.dll")] public static extern int MFCreateSinkWriterFromMediaSink(IntPtr sink, IntPtr attrs, out IntPtr w);
        [DllImport("mf.dll")] public static extern int MFCreateSampleGrabberSinkActivate(IntPtr type, IntPtr cb, out IntPtr act);
        static bool started; static readonly object lk = new object();
        public static void Start() { lock (lk) { if (!started) { Com.Ok(MFStartup(0x20070, 0), "MFStartup"); started = true; } } }

        public static Guid Fourcc(int v) { return new Guid(v, 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71); }
        static readonly Guid H264 = Fourcc(0x34363248), Nv12 = Fourcc(0x3231564E), Video = Fourcc(0x73646976), Audio = Fourcc(0x73647561), Pcm = Fourcc(1), Aac = Fourcc(0x1610);
        public static readonly Guid CleanPoint = new Guid("9cdf01d8-a0f0-43ba-b077-eaa06cbd728a");
        public static void G(IntPtr a, string k, Guid v) { Guid g = new Guid(k); Com.Ok(Com.M<Com.SetG>(a, 24)(a, ref g, ref v), "SetGUID"); }
        public static void I(IntPtr a, string k, int v) { Guid g = new Guid(k); Com.Ok(Com.M<Com.SetI>(a, 21)(a, ref g, v), "SetUINT32"); }
        public static void Lg(IntPtr a, string k, int hi, int lo) { Guid g = new Guid(k); Com.Ok(Com.M<Com.SetL>(a, 22)(a, ref g, ((long)hi << 32) | (uint)lo), "SetUINT64"); }
        const string Major = "48eba18e-f8c9-4687-bf11-0a74c9f96a8f", Sub = "f7e34c9a-42e8-4714-b74b-cb29d72c35e5";
        static IntPtr Type(Guid major, Guid sub) { IntPtr t; Com.Ok(MFCreateMediaType(out t), "type"); G(t, Major, major); G(t, Sub, sub); return t; }
        static void Shape(IntPtr t, int w, int h, int fps)
        {
            I(t, "e2724bb8-e676-4806-b4b2-a8d6efb44ccd", 2); Lg(t, "1652c33d-d6b2-4012-b834-72030849a37d", w, h); Lg(t, "c459a2e8-3d2c-4e44-b132-fee5156c7bb0", fps, 1); Lg(t, "c6376a1e-8d0a-4027-be45-6d9a0ad39bb6", 1, 1);
            I(t, "3e23d450-2c75-4d25-a00e-b91670d12327", 1); I(t, "dbfbe4d7-0740-4ee0-8192-850ab0e21935", 2); I(t, "5fb0fce9-be5c-4935-a811-ec838f8eed93", 5); I(t, "c21b8ee5-b956-4071-8daf-325edf5cab11", 2);
        }
        public static IntPtr H264Type(int w, int h, int fps, int bitrate, byte[] header)
        {
            var t = Type(Video, H264); Shape(t, w, h, fps); I(t, "20332624-fb0d-4d9e-bd0d-cbf6786c102e", bitrate); I(t, "ad76a80b-2d5c-4e0b-b375-64e520137036", 100); I(t, "c16eb52b-73a1-476f-8d62-839d6a020652", fps);
            if (header != null) { Guid g = new Guid("3c036de7-3ad0-4c9e-9216-ee6d6ac21cb3"); Com.Ok(Com.M<Com.SetB>(t, 26)(t, ref g, header, header.Length), "header"); }
            return t;
        }
        public static IntPtr Nv12Type(int w, int h, int fps) { var t = Type(Video, Nv12); Shape(t, w, h, fps); return t; }
        public static IntPtr SoundType(bool aac)
        {
            var t = Type(Audio, aac ? Aac : Pcm); I(t, "37e48bf5-645e-4c5b-89de-ada9e29b696a", 2); I(t, "5faeeae7-0290-4c31-9e8a-c534f68d9dba", 48000); I(t, "f2deb57f-40fa-4764-aa33-ed4f2d1ff669", 16);
            I(t, "1aab75c8-cfef-451c-ab95-ac034b8e1731", aac ? 24000 : 192000); if (!aac) I(t, "322de230-9eeb-43bd-ab7a-ff412251541d", 4); return t;
        }
        // A sound-only file: MP3, or AAC in an M4A; bytesPerSec is the quality (16000 = 128 kbps)
        public static IntPtr SoundOut(bool mp3, int bytesPerSec)
        {
            var t = Type(Audio, mp3 ? Fourcc(0x55) : Aac); I(t, "37e48bf5-645e-4c5b-89de-ada9e29b696a", 2); I(t, "5faeeae7-0290-4c31-9e8a-c534f68d9dba", 48000);
            if (!mp3) I(t, "f2deb57f-40fa-4764-aa33-ed4f2d1ff669", 16);
            I(t, "1aab75c8-cfef-451c-ab95-ac034b8e1731", bytesPerSec); return t;
        }
        // Cuts the leading parts of one H.264 frame: is it a full picture, and its settings (SPS and PPS)
        public static bool Parse(byte[] b, out byte[] header)
        {
            header = null; bool key = false; var h = new List<byte>(); int i = 0;
            while (i + 3 < b.Length)
            {
                if (!(b[i] == 0 && b[i + 1] == 0 && b[i + 2] == 1)) { i++; continue; }
                int at = i + 3, type = b[at] & 31; if (type == 5) { key = true; break; } if (type == 1) break;
                int e = at; while (e + 3 < b.Length && !(b[e] == 0 && b[e + 1] == 0 && (b[e + 2] == 1 || (b[e + 2] == 0 && b[e + 3] == 1)))) e++;
                if (type == 7 || type == 8) { h.AddRange(new byte[] { 0, 0, 0, 1 }); for (int k = at; k < e; k++) h.Add(b[k]); }
                i = e;
            }
            if (h.Count > 0) header = h.ToArray(); return key;
        }
    }

    // One sink writer: a file, or a memory receiver. Video comes from the graphics card or as ready H.264.
    class Writer : IDisposable
    {
        delegate int WriteD(IntPtr t, int stream, IntPtr sample);
        delegate int AddD(IntPtr t, IntPtr type, out int idx);
        delegate int InD(IntPtr t, int idx, IntPtr type, IntPtr enc);
        delegate int ResetD(IntPtr t, IntPtr dev, int token);
        public bool Offline; public int SrcW, SrcH; IntPtr last; IntPtr w, sink, act, man; int vs = -1, sound = -1; Gpu g; Grabber grab; Scaler scale; int W, H, fps; bool begun;
        class Slot { public IntPtr Tex, Buf, Sample; public int R0, R1, R2; }
        readonly List<Slot> pool = new List<Slot>(); public int Dropped;

        IntPtr Attr(bool hw, bool file)
        {
            IntPtr a; Com.Ok(Media.MFCreateAttributes(out a, 6), "attr"); Media.I(a, "a634a91c-822b-41b9-a494-4de4643612b0", hw ? 1 : 0); 
            if (g != null)
            {
                Media.I(a, "08b845d8-2b74-4afe-9d53-be16d2d5ae4f", 1); if (!file) Media.I(a, "9c27891a-ed7a-40e1-88e8-b22727a024ee", 1);
                int tok; Com.Ok(Media.MFCreateDXGIDeviceManager(out tok, out man), "manager"); Com.Ok(Com.M<ResetD>(man, 7)(man, g.Dev, tok), "reset device");
                Guid k = new Guid("ec822da2-e1e9-4b29-a0d8-563c719f5269"); Com.Ok(Com.M<Com.SetP>(a, 27)(a, ref k, man), "d3d");
            }
            return a;
        }
        int Add(IntPtr o, IntPtr i)
        {
            int n; try { Com.Ok(Com.M<AddD>(w, 3)(w, o, out n), "AddStream"); Com.Ok(Com.M<InD>(w, 4)(w, n, i, IntPtr.Zero), "SetInput"); } finally { Marshal.Release(o); if (i != o) Marshal.Release(i); }
            return n;
        }
        void Begin() { Com.Ok(Com.M<Com.P0>(w, 5)(w), "BeginWriting"); begun = true; }

        // Records the screen into a file
        public Writer(Gpu gpu, string path, int width, int height, int f, int bitrate, bool withSound)
        {
            Media.Start(); g = gpu; W = width; H = height; fps = f;
            for (int hw = 1; ; hw--)
                try
                {
                    IntPtr a = Attr(hw == 1, true); try { Com.Ok(Media.MFCreateSinkWriterFromURL(path, IntPtr.Zero, a, out w), "writer"); } finally { Marshal.Release(a); }
                    vs = Add(Media.H264Type(W, H, fps, bitrate, null), Media.Nv12Type(W, H, fps)); if (withSound) sound = Add(Media.SoundType(true), Media.SoundType(false)); Begin(); return;
                }
                catch (MediaException) { Dispose(); if (hw == 0) throw; }
        }
        // Sends the encoded screen to a method
        public Writer(Gpu gpu, int width, int height, int f, int bitrate, Action<long, byte[]> got)
        {
            Media.Start(); g = gpu; W = width; H = height; fps = f;
            for (int hw = 1; ; hw--)
                try
                {
                    grab = new Grabber { Got = got }; IntPtr t = Media.H264Type(W, H, fps, bitrate, null), cb = Marshal.GetComInterfaceForObject(grab, typeof(IGrab));
                    try { Com.Ok(Media.MFCreateSampleGrabberSinkActivate(t, cb, out act), "grabber"); } finally { Marshal.Release(cb); Marshal.Release(t); }
                    Media.I(act, "0efda2c0-2b69-4e2e-ab8d-46dcbff7d25d", 1);
                    Guid iid = new Guid("6ef2a660-47c0-4666-b13d-cbb717f2fa2c"); Com.Ok(Com.M<ActD>(act, 33)(act, ref iid, out sink), "activate");
                    IntPtr a = Attr(hw == 1, false); try { Com.Ok(Media.MFCreateSinkWriterFromMediaSink(sink, a, out w), "writer"); } finally { Marshal.Release(a); }
                    vs = 0; IntPtr i = Media.Nv12Type(W, H, fps); try { Com.Ok(Com.M<InD>(w, 4)(w, 0, i, IntPtr.Zero), "SetInput"); } finally { Marshal.Release(i); }
                    Begin(); return;
                }
                catch (MediaException) { Dispose(); if (hw == 0) throw; }
        }
        delegate int ActD(IntPtr t, ref Guid iid, out IntPtr o);
        // Puts ready H.264 and raw sound into a file
        public Writer(string path, int width, int height, int f, int bitrate, byte[] header, bool withSound)
        {
            Media.Start(); fps = f;
            try
            {
                IntPtr a = Attr(false, true); try { Com.Ok(Media.MFCreateSinkWriterFromURL(path, IntPtr.Zero, a, out w), "writer"); } finally { Marshal.Release(a); }
                IntPtr t = Media.H264Type(width, height, f, bitrate, header); vs = Add(t, t); if (withSound) sound = Add(Media.SoundType(true), Media.SoundType(false)); Begin();
            }
            catch { Dispose(); throw; }
        }

        // A file with sound only (One Sound saves with it); feed it 16-bit stereo 48 kHz with Sound()
        public Writer(string path, bool mp3, int bytesPerSec)
        {
            Media.Start();
            try
            {
                IntPtr a = Attr(false, true); try { Com.Ok(Media.MFCreateSinkWriterFromURL(path, IntPtr.Zero, a, out w), "writer"); } finally { Marshal.Release(a); }
                sound = Add(Media.SoundOut(mp3, bytesPerSec), Media.SoundType(false)); Begin();
            }
            catch { Dispose(); throw; }
        }

        Slot Free()
        {
            foreach (var s in pool) if (Com.Refs(s.Sample) <= s.R0 && Com.Refs(s.Buf) <= s.R1 && Com.Refs(s.Tex) <= s.R2) return s;
            if (pool.Count >= 24)
            {
                if (!Offline) { Dropped++; return null; }
                for (int i = 0; i < 2500; i++) { Thread.Sleep(2); foreach (var s in pool) if (Com.Refs(s.Sample) <= s.R0 && Com.Refs(s.Buf) <= s.R1 && Com.Refs(s.Tex) <= s.R2) return s; } // a file, not live: wait for the encoder
                Dropped++; return null;
            }
            var n = new Slot { Tex = g.NewTex(W, H, 103, 0, 0x20, 0, 0) }; pool.Add(n);
            if (scale != null) scale.Run(last != IntPtr.Zero ? last : g.Picture(false), n.Tex); // the resizer keeps its own link to the texture, so count after it is made
            Guid iid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"); Com.Ok(Media.MFCreateDXGISurfaceBuffer(ref iid, n.Tex, 0, false, out n.Buf), "surface");
            IntPtr b2 = Com.As(n.Buf, "7DC9D5F9-9ED9-44ec-9BBF-0600BB589FBB"); int len; Com.M<Com.OI>(b2, 7)(b2, out len); Marshal.Release(b2); Com.M<Com.PI>(n.Buf, 6)(n.Buf, len);
            Com.Ok(Media.MFCreateSample(out n.Sample), "sample"); Com.M<Com.PP>(n.Sample, 42)(n.Sample, n.Buf);
            n.R0 = Com.Refs(n.Sample); n.R1 = Com.Refs(n.Buf); n.R2 = Com.Refs(n.Tex); return n;
        }
        // The screen size changed: the resizer is made again for the new size
        public void Resized() { if (scale != null) { scale.Dispose(); scale = null; } }
        public void Frame(IntPtr picture, long t)
        {
            last = picture; if (scale == null) { scale = new Scaler(g, W, H, true, SrcW, SrcH); foreach (var p in pool) scale.Run(picture, p.Tex); }
            var s = Free(); if (s == null) return; scale.Run(picture, s.Tex);
            Com.M<Com.PL>(s.Sample, 36)(s.Sample, t); Com.M<Com.PL>(s.Sample, 38)(s.Sample, 10000000L / fps);
            Com.Ok(Com.M<WriteD>(w, 6)(w, vs, s.Sample), "frame");
        }
        void Put(int stream, byte[] d, int n, long t, long dur, bool key)
        {
            IntPtr b = IntPtr.Zero, s = IntPtr.Zero;
            try
            {
                Com.Ok(Media.MFCreateMemoryBuffer(n, out b), "buffer"); IntPtr p; Com.Ok(Com.M<LockD>(b, 3)(b, out p, IntPtr.Zero, IntPtr.Zero), "lock"); Marshal.Copy(d, 0, p, n); Com.M<Com.P0>(b, 4)(b); Com.M<Com.PI>(b, 6)(b, n);
                Com.Ok(Media.MFCreateSample(out s), "sample"); Com.M<Com.PP>(s, 42)(s, b); Com.M<Com.PL>(s, 36)(s, t); Com.M<Com.PL>(s, 38)(s, dur); if (key) Media.I(s, "9cdf01d8-a0f0-43ba-b077-eaa06cbd728a", 1);
                Com.Ok(Com.M<WriteD>(w, 6)(w, stream, s), "write");
            }
            finally { Com.Free(ref s); Com.Free(ref b); }
        }
        delegate int LockD(IntPtr t, out IntPtr p, IntPtr a, IntPtr b);
        public bool HasSound { get { return sound >= 0; } }
        public void Sound(byte[] pcm, int n, long t) { if (sound >= 0) Put(sound, pcm, n, t, n / 4 * 10000000L / 48000, true); }
        public void Encoded(byte[] d, long t, bool key) { Put(vs, d, d.Length, t, 10000000L / fps, key); }
        public void Finish() { if (begun) { begun = false; Com.Ok(Com.M<Com.P0>(w, 11)(w), "finish"); } }
        public void Dispose()
        {
            if (scale != null) { scale.Dispose(); scale = null; }
            Com.Free(ref w);
            if (sink != IntPtr.Zero) { Com.M<Com.P0>(sink, 11)(sink); Com.Free(ref sink); } // IMFMediaSink::Shutdown
            Com.Free(ref act); foreach (var s in pool) { Com.Free(ref s.Sample); Com.Free(ref s.Buf); Com.Free(ref s.Tex); } pool.Clear(); Com.Free(ref man); begun = false;
        }
    }
}
