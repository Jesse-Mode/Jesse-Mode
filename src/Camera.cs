using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace JesseMode
{
    // Webcams through Media Foundation: the list, and one live feed shared by everyone who needs it
    static class Cams
    {
        public class Item { public string Id, Name; public override string ToString() { return Name; } }
        [DllImport("mf.dll")] static extern int MFEnumDeviceSources(IntPtr attrs, out IntPtr list, out int n);
        [DllImport("ole32.dll")] static extern void CoTaskMemFree(IntPtr p);
        internal delegate int GetStrD(IntPtr t, ref Guid k, out IntPtr s, out int n);
        internal delegate int SetStrD(IntPtr t, ref Guid k, [MarshalAs(UnmanagedType.LPWStr)] string v);
        internal static readonly Guid SourceType = new Guid("c60ac5fe-252a-478f-a0ef-bc8fa5f7cad3"), VidCap = new Guid("8ac3587a-4ae7-42d8-99e0-0a6013eef90f"),
            Link = new Guid("58f0aad8-22bf-4f8a-bb3d-d2c4978c6e2f"), Name = new Guid("60d0e559-52f8-4fa2-bbce-acdb34a8ec01");

        internal static IntPtr VideoAttrs()
        {
            IntPtr a; Com.Ok(Media.MFCreateAttributes(out a, 2), "attributes"); Guid k = SourceType, v = VidCap;
            Com.Ok(Com.M<Com.SetG>(a, 24)(a, ref k, ref v), "source type"); return a;
        }
        static string Str(IntPtr act, Guid k)
        {
            IntPtr s; int n; if (Com.M<GetStrD>(act, 13)(act, ref k, out s, out n) < 0) return null;
            try { return Marshal.PtrToStringUni(s); } finally { CoTaskMemFree(s); }
        }
        public static List<Item> List()
        {
            var l = new List<Item>();
            try
            {
                Media.Start(); IntPtr a = VideoAttrs(), arr; int n;
                try { if (MFEnumDeviceSources(a, out arr, out n) < 0) return l; } finally { Marshal.Release(a); }
                for (int i = 0; i < n; i++)
                {
                    IntPtr act = Marshal.ReadIntPtr(arr, i * IntPtr.Size);
                    try { string id = Str(act, Link); if (id != null) l.Add(new Item { Id = id, Name = Str(act, Name) ?? "Camera" }); } finally { Marshal.Release(act); }
                }
                CoTaskMemFree(arr);
            }
            catch (Exception) { } // no Media Foundation (N editions): no cameras
            return l;
        }
    }

    // One camera, read on its own thread. The newest picture is kept as BGRA bytes, top row first.
    class CamFeed : IDisposable
    {
        [DllImport("mf.dll")] static extern int MFCreateDeviceSource(IntPtr attrs, out IntPtr src);
        [DllImport("mfreadwrite.dll")] static extern int MFCreateSourceReaderFromMediaSource(IntPtr src, IntPtr attrs, out IntPtr reader);
        delegate int NativeD(IntPtr t, int stream, int i, out IntPtr type);
        delegate int SetTypeD(IntPtr t, int stream, IntPtr reserved, IntPtr type);
        delegate int ReadD(IntPtr t, int stream, int flags, out int actual, out int sflags, out long time, out IntPtr sample);
        delegate int GetLD(IntPtr t, ref Guid k, out long v);
        delegate int Lock2D(IntPtr t, out IntPtr scan, out int pitch);
        delegate int LockD(IntPtr t, out IntPtr p, out int max, out int cur);
        const int Video = unchecked((int)0xFFFFFFFC);
        static readonly Guid FrameSize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"),
            Major = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Sub = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
            VideoType = new Guid("73646976-0000-0010-8000-00AA00389B71"), Rgb32 = new Guid("00000016-0000-0010-8000-00AA00389B71"),
            Processing = new Guid("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d"), Stride = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");

        public readonly string Id; public int W, H; public volatile string Error;
        IntPtr src, reader; Thread t; volatile bool stop; readonly object lk = new object();
        byte[] pic; long seq; int stride;

        // ---- shared use: the record page, the placing window and the recording all look at the same camera ----
        static CamFeed live; static int users; static readonly object hub = new object();
        public static CamFeed Use(string id)
        {
            lock (hub)
            {
                if (live != null && live.Id != id && users > 0) throw new InvalidOperationException(L.T("الكاميرا مستخدمة الآن بإعداد آخر."));
                if (live == null || live.Id != id || live.stop) { if (live != null) live.Dispose(); live = null; live = new CamFeed(id); users = 0; }
                users++; return live;
            }
        }
        public static void Done(CamFeed f) { lock (hub) { if (f == null || f != live) return; if (--users <= 0) { live.Dispose(); live = null; users = 0; } } }

        CamFeed(string id)
        {
            Id = id; Media.Start(); IntPtr a = Cams.VideoAttrs();
            try
            {
                Guid k = Cams.Link; Com.Ok(Com.M<Cams.SetStrD>(a, 25)(a, ref k, id), "camera link");
                int hr = MFCreateDeviceSource(a, out src); if (hr < 0) throw new MediaException(hr, L.T("تعذّر فتح الكاميرا"));
            }
            finally { Marshal.Release(a); }
            try { Open(); }
            catch { Dispose(); throw; }
            t = new Thread(Loop) { IsBackground = true, Name = "jm-cam" }; t.SetApartmentState(ApartmentState.MTA); t.Start();
        }
        void Open()
        {
            IntPtr ra; Com.Ok(Media.MFCreateAttributes(out ra, 1), "attributes");
            try { Guid k = Processing; Com.M<Com.SetI>(ra, 21)(ra, ref k, 1); Com.Ok(MFCreateSourceReaderFromMediaSource(src, ra, out reader), "camera reader"); }
            finally { Marshal.Release(ra); }
            // The camera's own modes: the biggest one up to 1280 wide that runs at 25 pictures a second or more
            IntPtr best = IntPtr.Zero; long bw = 0, bh = 0; double bf = 0;
            for (int i = 0; i < 200; i++)
            {
                IntPtr ty; if (Com.M<NativeD>(reader, 5)(reader, Video, i, out ty) < 0) break;
                long fs, fr; Guid k = FrameSize, q = FrameRate; Com.M<GetLD>(ty, 8)(ty, ref k, out fs); Com.M<GetLD>(ty, 8)(ty, ref q, out fr);
                long w = fs >> 32, h = fs & 0xFFFFFFFF; double fps = (fr & 0xFFFFFFFF) == 0 ? 30 : (double)(fr >> 32) / (fr & 0xFFFFFFFF);
                bool better = w <= 1280 && fps >= 24.5 && (w > bw || (w == bw && fps > bf));
                if (best == IntPtr.Zero && w > 0) better = true;
                if (better) { if (best != IntPtr.Zero) Marshal.Release(best); best = ty; bw = w; bh = h; bf = fps; } else Marshal.Release(ty);
            }
            if (best != IntPtr.Zero) { try { Com.M<SetTypeD>(reader, 7)(reader, Video, IntPtr.Zero, best); } finally { Marshal.Release(best); } }
            // Ask for plain 32-bit color; the reader converts
            IntPtr o; Com.Ok(Media.MFCreateMediaType(out o), "type");
            try
            {
                Guid a = Major, b = VideoType, c = Sub, d = Rgb32; Com.M<Com.SetG>(o, 24)(o, ref a, ref b); Com.M<Com.SetG>(o, 24)(o, ref c, ref d);
                if (bw > 0) { Guid f = FrameSize; Com.M<Com.SetL>(o, 22)(o, ref f, (bw << 32) | bh); }
                Com.Ok(Com.M<SetTypeD>(reader, 7)(reader, Video, IntPtr.Zero, o), L.T("الكاميرا لا تدعم الألوان المطلوبة"));
            }
            finally { Marshal.Release(o); }
            IntPtr cur; Com.Ok(Com.M<Com.IOP>(reader, 6)(reader, Video, out cur), "camera type");
            try
            {
                long fs; Guid k = FrameSize; Com.Ok(Com.M<GetLD>(cur, 8)(cur, ref k, out fs), "camera size"); W = (int)(fs >> 32); H = (int)(fs & 0xFFFFFFFF);
                int sd; Guid s = Stride; stride = Com.M<Com.GetI>(cur, 7)(cur, ref s, out sd) >= 0 ? sd : -W * 4; // RGB without a stride is bottom row first
            }
            finally { Marshal.Release(cur); }
            if (W <= 0 || H <= 0) throw new MediaException(-1, L.T("الكاميرا لم تعطِ صورة"));
        }
        void Loop()
        {
            int fails = 0;
            while (!stop)
            {
                int ai, sf; long ts; IntPtr sample;
                int hr = Com.M<ReadD>(reader, 9)(reader, Video, 0, out ai, out sf, out ts, out sample);
                if (stop) { if (sample != IntPtr.Zero) Marshal.Release(sample); break; }
                if (hr < 0 || (sf & 2) != 0) { if (++fails > 20) { Error = L.T("انقطعت الكاميرا"); break; } Thread.Sleep(100); continue; } // 2 = end of stream
                if (sample == IntPtr.Zero) continue; fails = 0;
                try { Take(sample); } catch (Exception e) { Error = e.Message; } finally { Marshal.Release(sample); }
            }
        }
        void Take(IntPtr sample)
        {
            IntPtr buf; Com.Ok(Com.M<Com.OP>(sample, 41)(sample, out buf), "camera buffer");
            try
            {
                var b = new byte[W * H * 4]; Guid i2 = new Guid("7DC9D5F9-9ED9-44ec-9BBF-0600BB589FBB"); IntPtr two;
                if (Marshal.QueryInterface(buf, ref i2, out two) >= 0)
                {
                    try { IntPtr p; int pitch; Com.Ok(Com.M<Lock2D>(two, 3)(two, out p, out pitch), "lock"); try { for (int y = 0; y < H; y++) Marshal.Copy(IntPtr.Add(p, y * pitch), b, y * W * 4, W * 4); } finally { Com.M<Com.P0>(two, 4)(two); } }
                    finally { Marshal.Release(two); }
                }
                else
                {
                    IntPtr p; int max, len; Com.Ok(Com.M<LockD>(buf, 3)(buf, out p, out max, out len), "lock");
                    try { int pitch = Math.Abs(stride); for (int y = 0; y < H; y++) { int row = stride < 0 ? H - 1 - y : y; if ((row + 1) * pitch <= len) Marshal.Copy(IntPtr.Add(p, row * pitch), b, y * W * 4, W * 4); } }
                    finally { Com.M<Com.P0>(buf, 4)(buf); }
                }
                for (int k = 3; k < b.Length; k += 4) b[k] = 255; // the converter leaves alpha at zero
                lock (lk) { pic = b; seq++; }
            }
            finally { Marshal.Release(buf); }
        }
        // The newest picture, if it is newer than the one the caller has (seen)
        public byte[] Newest(ref long seen) { lock (lk) { if (pic == null || seq == seen) return null; seen = seq; return pic; } }
        public void Dispose()
        {
            stop = true; // the reading thread ends after its current picture (a shut-down camera would leave that read waiting forever)
            if (t != null && t != Thread.CurrentThread && !t.Join(3000)) { reader = IntPtr.Zero; src = IntPtr.Zero; return; } // a stuck camera: leave it rather than hang
            if (src != IntPtr.Zero) try { Com.M<Com.P0>(src, 12)(src); } catch (Exception) { } // its light goes off
            Com.Free(ref reader); Com.Free(ref src);
        }
    }
}
