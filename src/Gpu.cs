using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace JesseMode
{
    // Calls to Windows graphics and media objects by method number. Keeps the program free of third-party libraries.
    static class Com
    {
        static readonly Dictionary<KeyValuePair<IntPtr, Type>, Delegate> cache = new Dictionary<KeyValuePair<IntPtr, Type>, Delegate>();
        public static T M<T>(IntPtr o, int slot) where T : class
        {
            if (o == IntPtr.Zero) throw new ObjectDisposedException("com");
            IntPtr f = Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), slot * IntPtr.Size); var k = new KeyValuePair<IntPtr, Type>(f, typeof(T)); Delegate d;
            lock (cache) { if (!cache.TryGetValue(k, out d)) cache[k] = d = Marshal.GetDelegateForFunctionPointer(f, typeof(T)); }
            return (T)(object)d;
        }
        public static void Ok(int hr, string what) { if (hr < 0) throw new MediaException(hr, what); }
        public static IntPtr As(IntPtr o, string iid) { Guid g = new Guid(iid); IntPtr r; Ok(Marshal.QueryInterface(o, ref g, out r), "QI " + iid); return r; }
        public static void Free(ref IntPtr o) { if (o != IntPtr.Zero) { Marshal.Release(o); o = IntPtr.Zero; } }
        public static int Refs(IntPtr o) { Marshal.AddRef(o); return Marshal.Release(o); }

        public delegate int P0(IntPtr t);
        public delegate void V0(IntPtr t);
        public delegate int PI(IntPtr t, int a);
        public delegate int PL(IntPtr t, long a);
        public delegate int PP(IntPtr t, IntPtr a);
        public delegate int PPP(IntPtr t, IntPtr a, IntPtr b);
        public delegate int PIP(IntPtr t, int a, IntPtr b);
        public delegate int PPI(IntPtr t, IntPtr a, int b);
        public delegate int OP(IntPtr t, out IntPtr a);
        public delegate int OI(IntPtr t, out int a);
        public delegate int IOP(IntPtr t, int a, out IntPtr b);
        public delegate int POP(IntPtr t, IntPtr a, out IntPtr b);
        public delegate int SetG(IntPtr t, ref Guid k, ref Guid v);
        public delegate int SetI(IntPtr t, ref Guid k, int v);
        public delegate int SetL(IntPtr t, ref Guid k, long v);
        public delegate int SetP(IntPtr t, ref Guid k, IntPtr v);
        public delegate int SetB(IntPtr t, ref Guid k, byte[] v, int n);
        public delegate int GetI(IntPtr t, ref Guid k, out int v);
    }
    class MediaException : Exception { public int Code; public MediaException(int hr, string what) : base(what + " 0x" + hr.ToString("X8")) { Code = hr; } }

    [StructLayout(LayoutKind.Sequential)] public struct RectI { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct PointI { public int X, Y; }

    // The graphics card: the picture of the main screen, its resizing, and copies to memory
    class Gpu : IDisposable
    {
        public IntPtr Dev, Ctx, VDev, VCtx, Dup; IntPtr output;
        public int W, H, X, Y;
        IntPtr desk, comp; // desk: last picture from Windows, comp: the same with the mouse pointer
        bool have;

        [StructLayout(LayoutKind.Sequential)] public struct Tex { public int W, H, Mips, Arr, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }
        [StructLayout(LayoutKind.Sequential)] struct FrameInfo { public long Present, Mouse; public int Frames, Rects, Masked, PX, PY, PVis, Meta, Shape; }
        [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr Data; public int Pitch, Depth; }
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr f);
        [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr sw, int flags, IntPtr levels, int n, int sdk, out IntPtr dev, out int level, out IntPtr ctx);
        delegate int AcquireD(IntPtr t, int ms, out FrameInfo fi, out IntPtr res);
        delegate int TexD(IntPtr t, ref Tex d, IntPtr init, out IntPtr tex);
        delegate void CopyD(IntPtr t, IntPtr dst, IntPtr src);
        delegate int MapD(IntPtr t, IntPtr res, int sub, int type, int flags, out Mapped m);
        delegate void UnmapD(IntPtr t, IntPtr res, int sub);
        delegate int GetDcD(IntPtr t, int discard, out IntPtr dc);

        public Gpu()
        {
            IntPtr fac = IntPtr.Zero, ad = IntPtr.Zero;
            try
            {
                Guid g = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); Com.Ok(CreateDXGIFactory1(ref g, out fac), "factory");
                IntPtr buf = Marshal.AllocHGlobal(256);
                for (int a = 0; output == IntPtr.Zero && Com.M<Com.IOP>(fac, 12)(fac, a, out ad) >= 0; a++)
                {
                    IntPtr o;
                    for (int i = 0; output == IntPtr.Zero && Com.M<Com.IOP>(ad, 7)(ad, i, out o) >= 0; i++)
                    {
                        Com.M<Com.PP>(o, 7)(o, buf); // name(64) rect attached rotation
                        int l = Marshal.ReadInt32(buf, 64), t = Marshal.ReadInt32(buf, 68);
                        if (l == 0 && t == 0 && Marshal.ReadInt32(buf, 80) != 0) output = o; else Marshal.Release(o);
                    }
                    if (output == IntPtr.Zero) Com.Free(ref ad);
                }
                Marshal.FreeHGlobal(buf);
                if (output == IntPtr.Zero) throw new MediaException(unchecked((int)0x887A0002), "screen");
                int lv; Com.Ok(D3D11CreateDevice(ad, 0, IntPtr.Zero, 0x20 | 0x800, IntPtr.Zero, 0, 7, out Dev, out lv, out Ctx), "device");
                IntPtr mt = Com.As(Dev, "9B7E4E00-342C-4106-A19F-4F2704F689F0"); Com.M<Com.PI>(mt, 5)(mt, 1); Marshal.Release(mt);
                VDev = Com.As(Dev, "10EC4D5B-975A-4689-B9E4-D0AAC30FE333"); VCtx = Com.As(Ctx, "61F21C45-3C0E-4a74-9CEA-67100D9AD5E4");
                Duplicate();
            }
            catch { Dispose(); throw; }
            finally { Com.Free(ref fac); Com.Free(ref ad); }
        }

        // A device for working on video files: no screen, no desktop copy (the 9:16 clip)
        Gpu(bool files)
        {
            try
            {
                int lv; Com.Ok(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20 | 0x800, IntPtr.Zero, 0, 7, out Dev, out lv, out Ctx), "device");
                IntPtr mt = Com.As(Dev, "9B7E4E00-342C-4106-A19F-4F2704F689F0"); Com.M<Com.PI>(mt, 5)(mt, 1); Marshal.Release(mt);
                VDev = Com.As(Dev, "10EC4D5B-975A-4689-B9E4-D0AAC30FE333"); VCtx = Com.As(Ctx, "61F21C45-3C0E-4a74-9CEA-67100D9AD5E4");
            }
            catch { Dispose(); throw; }
        }
        public static Gpu ForFiles() { return new Gpu(true); }

        void Duplicate()
        {
            Com.Free(ref Dup); IntPtr o1 = Com.As(output, "00cddea8-939b-4b83-a340-a685226666cc");
            try { Com.Ok(Com.M<Com.POP>(o1, 22)(o1, Dev, out Dup), "duplicate"); } finally { Marshal.Release(o1); }
        }
        public IntPtr NewTex(int w, int h, int format, int usage, int bind, int cpu, int misc)
        {
            var d = new Tex { W = w, H = h, Mips = 1, Arr = 1, Format = format, Samples = 1, Usage = usage, Bind = bind, Cpu = cpu, Misc = misc };
            IntPtr t; Com.Ok(Com.M<TexD>(Dev, 5)(Dev, ref d, IntPtr.Zero, out t), "texture"); return t;
        }
        void Size(IntPtr tex)
        {
            var d = new Tex(); IntPtr b = Marshal.AllocHGlobal(64); try { Com.M<Com.PP>(tex, 10)(tex, b); d = (Tex)Marshal.PtrToStructure(b, typeof(Tex)); } finally { Marshal.FreeHGlobal(b); }
            if (desk != IntPtr.Zero && d.W == W && d.H == H) return;
            if (BeforeResize != null) BeforeResize(); Com.Free(ref desk); Com.Free(ref comp); // a game changed the screen size
            W = d.W; H = d.H; desk = NewTex(W, H, 87, 0, 0x28, 0, 0); comp = NewTex(W, H, 87, 0, 0x28, 0, 0x200);
        }
        public Action BeforeResize;
        public bool Ready { get { return have; } }
        DateTime retry;
        // Takes the newest picture if there is one. False when the screen cannot be read right now (lock screen, changing mode)
        public bool Update()
        {
            if (Dup == IntPtr.Zero) { if (DateTime.UtcNow < retry) return false; try { Duplicate(); } catch (MediaException) { retry = DateTime.UtcNow.AddMilliseconds(400); return false; } }
            FrameInfo fi; IntPtr res; int hr = Com.M<AcquireD>(Dup, 8)(Dup, have ? 0 : 60, out fi, out res);
            if (hr == unchecked((int)0x887A0027)) return true; // nothing new
            if (hr < 0) { Com.Free(ref Dup); retry = DateTime.UtcNow.AddMilliseconds(200); return false; }
            try
            {
                if (fi.Present != 0 || !have)
                {
                    IntPtr t = Com.As(res, "6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                    try { Size(t); Com.M<CopyD>(Ctx, 47)(Ctx, desk, t); have = true; } finally { Marshal.Release(t); }
                }
            }
            finally { Marshal.Release(res); Com.M<Com.P0>(Dup, 14)(Dup); }
            return true;
        }

        [StructLayout(LayoutKind.Sequential)] struct CursorInfo { public int Size, Flags; public IntPtr Cursor; public PointI Pos; }
        [StructLayout(LayoutKind.Sequential)] struct IconInfo { public bool Icon; public int HX, HY; public IntPtr Mask, Color; }
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo c);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr h, out IconInfo i);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [ThreadStatic] static bool dpiHere;
        // The finished picture, with the pointer when one is shown
        public IntPtr Picture(bool cursor)
        {
            if (cursor)
            {
                if (!dpiHere) { dpiHere = true; try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { } }
                var c = new CursorInfo { Size = Marshal.SizeOf(typeof(CursorInfo)) };
                if (GetCursorInfo(ref c) && (c.Flags & 1) != 0 && c.Cursor != IntPtr.Zero && c.Pos.X >= 0 && c.Pos.Y >= 0 && c.Pos.X < W && c.Pos.Y < H)
                {
                    IconInfo ii; int hx = 0, hy = 0; if (GetIconInfo(c.Cursor, out ii)) { hx = ii.HX; hy = ii.HY; if (ii.Mask != IntPtr.Zero) DeleteObject(ii.Mask); if (ii.Color != IntPtr.Zero) DeleteObject(ii.Color); }
                    Com.M<CopyD>(Ctx, 47)(Ctx, comp, desk); IntPtr s = Com.As(comp, "4AE63092-6327-4c1b-80AE-BFE12EA32B86");
                    try { IntPtr dc; if (Com.M<GetDcD>(s, 11)(s, 0, out dc) >= 0) { DrawIconEx(dc, c.Pos.X - hx, c.Pos.Y - hy, c.Cursor, 0, 0, 0, IntPtr.Zero, 3); Com.M<Com.PP>(s, 12)(s, IntPtr.Zero); } } finally { Marshal.Release(s); }
                    return comp;
                }
            }
            return desk;
        }
        // Copies a BGRA picture into memory, 4 bytes a pixel
        public byte[] Read(IntPtr tex, int w, int h)
        {
            IntPtr st = NewTex(w, h, 87, 3, 0, 0x20000, 0);
            try
            {
                Com.M<CopyD>(Ctx, 47)(Ctx, st, tex); Mapped m; Com.Ok(Com.M<MapD>(Ctx, 14)(Ctx, st, 0, 1, 0, out m), "map");
                var b = new byte[w * h * 4]; for (int y = 0; y < h; y++) Marshal.Copy(IntPtr.Add(m.Data, y * m.Pitch), b, y * w * 4, w * 4);
                Com.M<UnmapD>(Ctx, 15)(Ctx, st, 0); return b;
            }
            finally { Marshal.Release(st); }
        }
        delegate void UpdateD(IntPtr t, IntPtr dst, int sub, IntPtr box, IntPtr data, int pitch, int depth);
        delegate void RegionD(IntPtr t, IntPtr dst, int sub, int x, int y, int z, IntPtr src, int ssub, IntPtr box);
        // A BGRA picture from memory into a texture of the same size
        public void Upload(IntPtr tex, byte[] b, int w)
        {
            var h = GCHandle.Alloc(b, GCHandleType.Pinned);
            try { Com.M<UpdateD>(Ctx, 48)(Ctx, tex, 0, IntPtr.Zero, h.AddrOfPinnedObject(), w * 4, 0); } finally { h.Free(); }
        }
        [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, F, R, B, K; }
        delegate void RegionBoxD(IntPtr t, IntPtr dst, int sub, int x, int y, int z, IntPtr src, int ssub, ref Box box);
        // One slice of a texture array (a decoded picture) into a plain texture, only its w x h top left part
        public void CopySub(IntPtr dst, IntPtr src, int sub, int w, int h) { var b = new Box { R = w, B = h, K = 1 }; Com.M<RegionBoxD>(Ctx, 46)(Ctx, dst, 0, 0, 0, 0, src, sub, ref b); }
        // Lays a premultiplied BGRA picture over the part of target at x, y (through a staging texture of the picture's size)
        public void Blend(IntPtr target, int x, int y, IntPtr stage, byte[] pic, int w, int h)
        {
            var b = new Box { L = x, T = y, R = x + w, B = y + h, K = 1 }; Com.M<RegionBoxD>(Ctx, 46)(Ctx, stage, 0, 0, 0, 0, target, 0, ref b);
            Mapped m; Com.Ok(Com.M<MapD>(Ctx, 14)(Ctx, stage, 0, 3, 0, out m), "map");
            try
            {
                var row = new byte[w * 4];
                for (int r = 0; r < h; r++)
                {
                    IntPtr p = IntPtr.Add(m.Data, r * m.Pitch); Marshal.Copy(p, row, 0, row.Length);
                    for (int i = 0, k = r * w * 4; i < row.Length; i += 4, k += 4) { int a = 255 - pic[k + 3]; if (a == 255) continue; row[i] = (byte)(pic[k] + row[i] * a / 255); row[i + 1] = (byte)(pic[k + 1] + row[i + 1] * a / 255); row[i + 2] = (byte)(pic[k + 2] + row[i + 2] * a / 255); }
                    Marshal.Copy(row, 0, p, row.Length);
                }
            }
            finally { Com.M<UnmapD>(Ctx, 15)(Ctx, stage, 0); }
            CopyAt(target, x, y, stage);
        }
        public void Copy(IntPtr dst, IntPtr src) { Com.M<CopyD>(Ctx, 47)(Ctx, dst, src); }
        // Puts a small texture into a bigger one, its top left corner at x, y
        public void CopyAt(IntPtr dst, int x, int y, IntPtr src) { Com.M<RegionD>(Ctx, 46)(Ctx, dst, 0, x, y, 0, src, 0, IntPtr.Zero); }
        public void Dispose() { Com.Free(ref Dup); Com.Free(ref desk); Com.Free(ref comp); Com.Free(ref VCtx); Com.Free(ref VDev); Com.Free(ref Ctx); Com.Free(ref Dev); Com.Free(ref output); }
    }

    // Resizes the screen picture on the graphics card
    class Scaler : IDisposable
    {
        readonly Gpu g; IntPtr en, vp; readonly Dictionary<IntPtr, IntPtr> ins = new Dictionary<IntPtr, IntPtr>(), outs = new Dictionary<IntPtr, IntPtr>(); readonly int SW, SH; // SW, SH: size of the picture that goes in
        public readonly int W, H;
        [StructLayout(LayoutKind.Sequential)] struct Content { public int Frame, InNum, InDen, InW, InH, OutNum, OutDen, OutW, OutH, Usage; }
        [StructLayout(LayoutKind.Sequential)] struct InDesc { public int Four, Dim, Mip, Arr; }
        [StructLayout(LayoutKind.Sequential)] struct OutDesc { public int Dim, Mip, A, B; }
        [StructLayout(LayoutKind.Sequential)] struct Stream { public int Enable, OutIndex, InField, Past, Future; public IntPtr PPast, In, PFuture, PastR, InR, FutureR; }
        delegate int EnumD(IntPtr t, ref Content c, out IntPtr e);
        delegate int VpD(IntPtr t, IntPtr e, int rate, out IntPtr v);
        delegate int InD(IntPtr t, IntPtr res, IntPtr e, ref InDesc d, out IntPtr v);
        delegate int OutD(IntPtr t, IntPtr res, IntPtr e, ref OutDesc d, out IntPtr v);
        delegate int BltD(IntPtr t, IntPtr vp, IntPtr view, int frame, int n, ref Stream s);
        delegate void RectD(IntPtr t, IntPtr vp, int stream, int on, ref RectI r);
        delegate void TargetD(IntPtr t, IntPtr vp, int on, ref RectI r);
        delegate void ColD(IntPtr t, IntPtr vp, ref int c);
        delegate void SColD(IntPtr t, IntPtr vp, int stream, ref int c);
        delegate void AutoD(IntPtr t, IntPtr vp, int stream, int on);
        public Scaler(Gpu gpu, int w, int h, bool yuv, int sw = 0, int sh = 0)
        {
            g = gpu; W = w; H = h; SW = sw > 0 ? sw : g.W; SH = sh > 0 ? sh : g.H; var c = new Content { InNum = 60, InDen = 1, OutNum = 60, OutDen = 1, InW = SW, InH = SH, OutW = w, OutH = h };
            try
            {
                Com.Ok(Com.M<EnumD>(g.VDev, 10)(g.VDev, ref c, out en), "vp enum"); Com.Ok(Com.M<VpD>(g.VDev, 4)(g.VDev, en, 0, out vp), "vp");
                int i = 0; Com.M<SColD>(g.VCtx, 28)(g.VCtx, vp, 0, ref i); int o = yuv ? 0x14 : 0; Com.M<ColD>(g.VCtx, 15)(g.VCtx, vp, ref o);
                Com.M<AutoD>(g.VCtx, 37)(g.VCtx, vp, 0, 0);
            }
            catch { Dispose(); throw; }
        }
        public void Run(IntPtr src, IntPtr dst)
        {
            if (target) { var z = new RectI(); Com.M<TargetD>(g.VCtx, 13)(g.VCtx, vp, 0, ref z); target = false; }
            IntPtr a, b;
            if (!ins.TryGetValue(src, out a)) { var d = new InDesc { Dim = 1 }; Com.Ok(Com.M<InD>(g.VDev, 8)(g.VDev, src, en, ref d, out a), "vp in"); ins[src] = a; }
            if (!outs.TryGetValue(dst, out b)) { var d = new OutDesc { Dim = 1 }; Com.Ok(Com.M<OutD>(g.VDev, 9)(g.VDev, dst, en, ref d, out b), "vp out"); outs[dst] = b; }
            var r = new RectI { R = SW, B = SH }; Com.M<RectD>(g.VCtx, 30)(g.VCtx, vp, 0, 1, ref r);
            var q = new RectI { R = W, B = H }; Com.M<RectD>(g.VCtx, 31)(g.VCtx, vp, 0, 1, ref q);
            var s = new Stream { Enable = 1, In = a }; Com.Ok(Com.M<BltD>(g.VCtx, 53)(g.VCtx, vp, b, 0, 1, ref s), "vp blt");
        }
        bool target;
        // Draws the from part of src into the to part of dst. keepRest: the rest of dst is left as it is (output target rectangle = to)
        public void Run(IntPtr src, IntPtr dst, RectI from, RectI to, bool keepRest)
        {
            IntPtr a, b;
            if (!ins.TryGetValue(src, out a)) { var d = new InDesc { Dim = 1 }; Com.Ok(Com.M<InD>(g.VDev, 8)(g.VDev, src, en, ref d, out a), "vp in"); ins[src] = a; }
            if (!outs.TryGetValue(dst, out b)) { var d = new OutDesc { Dim = 1 }; Com.Ok(Com.M<OutD>(g.VDev, 9)(g.VDev, dst, en, ref d, out b), "vp out"); outs[dst] = b; }
            Com.M<TargetD>(g.VCtx, 13)(g.VCtx, vp, keepRest ? 1 : 0, ref to); target = keepRest;
            Com.M<RectD>(g.VCtx, 30)(g.VCtx, vp, 0, 1, ref from);
            Com.M<RectD>(g.VCtx, 31)(g.VCtx, vp, 0, 1, ref to);
            var s = new Stream { Enable = 1, In = a }; Com.Ok(Com.M<BltD>(g.VCtx, 53)(g.VCtx, vp, b, 0, 1, ref s), "vp blt");
        }
        public void Dispose() { foreach (var p in ins.Values) Marshal.Release(p); foreach (var p in outs.Values) Marshal.Release(p); ins.Clear(); outs.Clear(); Com.Free(ref vp); Com.Free(ref en); }
    }
}

namespace JesseMode
{
    // One window through Windows Graphics Capture: only that program, even when other windows cover it.
    // Its picture is copied into a texture of the size the window had at the start.
    class WinCap : IDisposable
    {
        [DllImport("combase.dll")] static extern int RoInitialize(int t);
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr cls, ref Guid iid, out IntPtr f);
        [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int n, out IntPtr h);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
        [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr dev);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct SizeI { public int W, H; }
        [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, F, R, B, K; }
        delegate int ForWindowD(IntPtr t, IntPtr hwnd, ref Guid iid, out IntPtr item);
        delegate int SizeD(IntPtr t, out SizeI s);
        delegate int PoolD(IntPtr t, IntPtr dev, int fmt, int n, SizeI size, out IntPtr pool);
        delegate int RecreateD(IntPtr t, IntPtr dev, int fmt, int n, SizeI size);
        delegate int IfD(IntPtr t, ref Guid iid, out IntPtr o);
        delegate void RegionD(IntPtr t, IntPtr dst, int sub, int x, int y, int z, IntPtr src, int ssub, ref Box b);
        delegate void CopyD(IntPtr t, IntPtr dst, IntPtr src);

        readonly Gpu g; IntPtr item, dev, pool, session, black; SizeI size, shown; public readonly IntPtr Hwnd; public readonly int W, H; public IntPtr Tex; public bool Got;
        public bool Gone { get { return !IsWindow(Hwnd); } }

        static IntPtr Factory(string cls, string iid)
        {
            IntPtr s, f; Com.Ok(WindowsCreateString(cls, cls.Length, out s), "string"); Guid g = new Guid(iid);
            try { Com.Ok(RoGetActivationFactory(s, ref g, out f), "capture " + cls.Substring(cls.LastIndexOf('.') + 1)); } finally { WindowsDeleteString(s); }
            return f;
        }
        public WinCap(Gpu gpu, IntPtr hwnd, bool cursor)
        {
            g = gpu; Hwnd = hwnd; RoInitialize(1);
            IntPtr f = IntPtr.Zero, dxgi = IntPtr.Zero, insp = IntPtr.Zero;
            try
            {
                f = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", "3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
                Guid ii = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"); Com.Ok(Com.M<ForWindowD>(f, 3)(f, hwnd, ref ii, out item), "capture window"); Com.Free(ref f);
                Com.Ok(Com.M<SizeD>(item, 7)(item, out size), "window size"); W = Math.Max(2, size.W & ~1); H = Math.Max(2, size.H & ~1); shown = size;
                dxgi = Com.As(g.Dev, "54ec77fa-1377-44e6-8c32-88fd5f44c84c"); Com.Ok(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out insp), "capture device"); dev = Com.As(insp, "A37624AB-8D5F-4650-9D3E-9EAE3D9BC670");
                f = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", "589B103F-6BBC-5DF5-A991-02E28B3B66D5");
                Com.Ok(Com.M<PoolD>(f, 6)(f, dev, 87, 2, size, out pool), "capture pool"); Com.Free(ref f);
                Com.Ok(Com.M<Com.POP>(pool, 10)(pool, item, out session), "capture session");
                try { IntPtr s2 = Com.As(session, "2C39AE40-7D2E-5044-804E-8B6799D4CF9E"); Com.M<Com.PI>(s2, 7)(s2, cursor ? 1 : 0); Marshal.Release(s2); } catch (MediaException) { } // older Windows: always with the pointer
                try { IntPtr s3 = Com.As(session, "F2CDD966-22AE-5EA1-9596-3A289344C3BE"); Com.M<Com.PI>(s3, 7)(s3, 0); Marshal.Release(s3); } catch (MediaException) { } // no yellow frame, where Windows allows it
                Tex = g.NewTex(W, H, 87, 0, 0x28, 0, 0); black = g.NewTex(W, H, 87, 0, 0x28, 0, 0);
                Com.Ok(Com.M<Com.P0>(session, 6)(session), "start capture");
            }
            catch { Com.Free(ref f); Dispose(); throw; }
            finally { Com.Free(ref dxgi); Com.Free(ref insp); }
        }
        static void Close(IntPtr o) { try { IntPtr c = Com.As(o, "30D5A829-7FA4-4026-83BB-D75BAE4EA99E"); Com.M<Com.P0>(c, 6)(c); Marshal.Release(c); } catch (MediaException) { } }
        // Takes the newest picture of the window, if there is one
        public void Pump()
        {
            IntPtr fr, last = IntPtr.Zero;
            while (Com.M<Com.OP>(pool, 7)(pool, out fr) >= 0 && fr != IntPtr.Zero) { if (last != IntPtr.Zero) { Close(last); Marshal.Release(last); } last = fr; }
            if (last == IntPtr.Zero) return;
            SizeI cs = new SizeI(); IntPtr surf = IntPtr.Zero, acc = IntPtr.Zero, tex = IntPtr.Zero;
            try
            {
                Com.M<SizeD>(last, 8)(last, out cs); Com.Ok(Com.M<Com.OP>(last, 6)(last, out surf), "frame");
                acc = Com.As(surf, "A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"); Guid t = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"); Com.Ok(Com.M<IfD>(acc, 3)(acc, ref t, out tex), "frame texture");
                if (cs.W < shown.W || cs.H < shown.H) Com.M<CopyD>(g.Ctx, 47)(g.Ctx, Tex, black); // smaller now: no old picture at the edges
                shown = cs; var b = new Box { R = Math.Min(Math.Min(cs.W, size.W), W), B = Math.Min(Math.Min(cs.H, size.H), H), K = 1 };
                if (b.R > 0 && b.B > 0) { Com.M<RegionD>(g.Ctx, 46)(g.Ctx, Tex, 0, 0, 0, 0, tex, 0, ref b); Got = true; }
            }
            finally { Com.Free(ref tex); Com.Free(ref acc); Com.Free(ref surf); Close(last); Marshal.Release(last); }
            if (cs.W > 0 && cs.H > 0 && (cs.W != size.W || cs.H != size.H)) { size = cs; Com.M<RecreateD>(pool, 6)(pool, dev, 87, 2, size); } // the window changed size
        }
        public void Dispose()
        {
            if (session != IntPtr.Zero) Close(session); if (pool != IntPtr.Zero) Close(pool);
            Com.Free(ref session); Com.Free(ref pool); Com.Free(ref item); Com.Free(ref dev); Com.Free(ref Tex); Com.Free(ref black);
        }
    }
}
