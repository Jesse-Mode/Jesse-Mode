using System;
using System.Runtime.InteropServices;

namespace JesseMode
{
    // Reads an MP4's pictures into a BGRA texture on the graphics card, one at a time (the 9:16 clip).
    // Decoding runs on the graphics card when it can; otherwise Windows decodes in memory and the picture is uploaded.
    class VideoReader : IDisposable
    {
        public int W, H; public double Fps; public long Duration; // 100 ns
        readonly Gpu g; IntPtr reader, man, tex; long skipBefore = -1; byte[] cpu;

        delegate int ResetD(IntPtr t, IntPtr dev, int token);
        delegate int SelD(IntPtr t, int stream, int on);
        delegate int TypeD(IntPtr t, int stream, out IntPtr type);
        delegate int SetTypeD(IntPtr t, int stream, IntPtr reserved, IntPtr type);
        delegate int PosD(IntPtr t, ref Guid fmt, IntPtr pv);
        delegate int ReadD(IntPtr t, int stream, int flags, out int actual, out int sflags, out long ts, out IntPtr sample);
        delegate int AttrD(IntPtr t, int stream, ref Guid k, IntPtr pv);
        delegate int GetLD(IntPtr t, ref Guid k, out long v);
        delegate int ResD(IntPtr t, ref Guid iid, out IntPtr o);
        delegate int SubD(IntPtr t, out int sub);
        delegate int Lock2D(IntPtr t, out IntPtr line0, out int pitch);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSourceReaderFromURL(string url, IntPtr attrs, out IntPtr reader);

        const int FirstVideo = unchecked((int)0xFFFFFFFC), All = unchecked((int)0xFFFFFFFE), Source = unchecked((int)0xFFFFFFFF);

        public VideoReader(Gpu gpu, string path)
        {
            g = gpu; Media.Start();
            try
            {
                IntPtr a; Com.Ok(Media.MFCreateAttributes(out a, 4), "attr");
                try
                {
                    Media.I(a, "a634a91c-822b-41b9-a494-4de4643612b0", 1); // hardware decoding
                    Media.I(a, "0f81da2c-b537-4672-a8b2-a681b17307a3", 1); // turn the decoder's pictures into BGRA
                    int tok; Com.Ok(Media.MFCreateDXGIDeviceManager(out tok, out man), "manager"); Com.Ok(Com.M<ResetD>(man, 7)(man, g.Dev, tok), "reset device");
                    Guid k = new Guid("ec822da2-e1e9-4b29-a0d8-563c719f5269"); Com.Ok(Com.M<Com.SetP>(a, 27)(a, ref k, man), "d3d");
                    Com.Ok(MFCreateSourceReaderFromURL(path, a, out reader), "open video");
                }
                finally { Marshal.Release(a); }
                Com.M<SelD>(reader, 4)(reader, All, 0); Com.Ok(Com.M<SelD>(reader, 4)(reader, FirstVideo, 1), "no video");
                IntPtr ty; Com.Ok(Media.MFCreateMediaType(out ty), "type");
                try
                {
                    Media.G(ty, "48eba18e-f8c9-4687-bf11-0a74c9f96a8f", Media.Fourcc(0x73646976)); Media.G(ty, "f7e34c9a-42e8-4714-b74b-cb29d72c35e5", Media.Fourcc(21)); // video, ARGB32 = BGRA
                    Com.Ok(Com.M<SetTypeD>(reader, 7)(reader, FirstVideo, IntPtr.Zero, ty), "bgra");
                }
                finally { Marshal.Release(ty); }
                Shape();
                IntPtr pv = Marshal.AllocHGlobal(24);
                try
                {
                    for (int i = 0; i < 24; i++) Marshal.WriteByte(pv, i, 0);
                    Guid d = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a"); // MF_PD_DURATION
                    if (Com.M<AttrD>(reader, 12)(reader, Source, ref d, pv) >= 0) Duration = Marshal.ReadInt64(pv, 8);
                }
                finally { Marshal.FreeHGlobal(pv); }
            }
            catch { Dispose(); throw; }
        }
        // Size and speed from the current picture type; a new texture when the size changes
        void Shape()
        {
            IntPtr ty; Com.Ok(Com.M<TypeD>(reader, 6)(reader, FirstVideo, out ty), "current type");
            try
            {
                Guid fs = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), fr = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"); long s, r;
                Com.Ok(Com.M<GetLD>(ty, 8)(ty, ref fs, out s), "frame size"); int w = (int)(s >> 32), h = (int)(s & 0xFFFFFFFF);
                Fps = Com.M<GetLD>(ty, 8)(ty, ref fr, out r) >= 0 && (r & 0xFFFFFFFF) != 0 ? (double)(r >> 32) / (r & 0xFFFFFFFF) : 30;
                if (w != W || h != H || tex == IntPtr.Zero) { Com.Free(ref tex); W = w; H = h; tex = g.NewTex(W, H, 87, 0, 0x28, 0, 0); cpu = null; }
            }
            finally { Marshal.Release(ty); }
        }

        // The next picture at or after t is what Next gives
        public void Seek(long t)
        {
            IntPtr pv = Marshal.AllocHGlobal(24);
            try
            {
                for (int i = 0; i < 24; i++) Marshal.WriteByte(pv, i, 0); Marshal.WriteInt16(pv, 0, 20); Marshal.WriteInt64(pv, 8, t); // VT_I8
                Guid none = Guid.Empty; Com.Ok(Com.M<PosD>(reader, 8)(reader, ref none, pv), "seek");
            }
            finally { Marshal.FreeHGlobal(pv); }
            skipBefore = t - (long)(5000000 / Math.Max(1, Fps)); // half a picture early is close enough
        }

        // tex: the reader's own BGRA texture, good until the next call. False at the end of the file.
        public bool Next(out IntPtr picture, out long t)
        {
            picture = IntPtr.Zero; t = 0;
            while (true)
            {
                int actual, flags; IntPtr s; Com.Ok(Com.M<ReadD>(reader, 9)(reader, FirstVideo, 0, out actual, out flags, out t, out s), "read");
                if ((flags & 1) != 0) { Com.Free(ref s); throw new MediaException(unchecked((int)0x80004005), "read video"); } // the decoder failed: stop, never loop
                if ((flags & 0x20) != 0) Shape(); // the picture type changed
                if ((flags & 2) != 0) { Com.Free(ref s); return false; } // end of the file
                if (s == IntPtr.Zero) continue;
                try
                {
                    if (skipBefore >= 0 && t < skipBefore) continue;
                    skipBefore = -1; Put(s); picture = tex; return true;
                }
                finally { Marshal.Release(s); }
            }
        }
        void Put(IntPtr sample)
        {
            IntPtr b; Com.Ok(Com.M<Com.IOP>(sample, 40)(sample, 0, out b), "buffer");
            try
            {
                Guid dx = new Guid("e7174cfa-1c9e-48b1-8866-626226bfc258"); IntPtr d;
                if (Marshal.QueryInterface(b, ref dx, out d) >= 0)
                {
                    try
                    {
                        Guid t2 = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"); IntPtr src; int sub;
                        Com.Ok(Com.M<ResD>(d, 3)(d, ref t2, out src), "picture"); Com.Ok(Com.M<SubD>(d, 4)(d, out sub), "slice");
                        try { g.CopySub(tex, src, sub, W, H); } finally { Marshal.Release(src); }
                    }
                    finally { Marshal.Release(d); }
                    return;
                }
                // decoded in memory: copy the rows (the pitch may be bigger than a row, or upside down), then upload
                Guid b2 = new Guid("7DC9D5F9-9ED9-44ec-9BBF-0600BB589FBB"); IntPtr two = Com.As(b, b2.ToString());
                try
                {
                    IntPtr line; int pitch; Com.Ok(Com.M<Lock2D>(two, 3)(two, out line, out pitch), "lock");
                    try { if (cpu == null) cpu = new byte[W * H * 4]; for (int y = 0; y < H; y++) Marshal.Copy(IntPtr.Add(line, y * pitch), cpu, y * W * 4, W * 4); }
                    finally { Com.M<Com.P0>(two, 4)(two); }
                }
                finally { Marshal.Release(two); }
                g.Upload(tex, cpu, W);
            }
            finally { Marshal.Release(b); }
        }

        public void Dispose() { Com.Free(ref reader); Com.Free(ref man); Com.Free(ref tex); }
    }
}
