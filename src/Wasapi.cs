using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace JesseMode
{
    // Minimal Windows Core Audio (WASAPI) bindings. No third-party libraries.
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct PropertyKey { public Guid FmtId; public int Pid; }

    [StructLayout(LayoutKind.Sequential)]
    struct PropVariant
    {
        public ushort Vt; public ushort R1; public ushort R2; public ushort R3;
        public IntPtr P1; public IntPtr P2;
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint i, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint flags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long def, out long min);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
    }

    [ComImport, Guid("726778CD-F60A-4eda-82DE-E47610CD78AA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient2
    {
        void c1(); void c2(); void c3(); void c4(); void c5(); void c6(); void c7(); void c8(); void c9(); void c10(); void c11(); void c12(); // IAudioClient
        [PreserveSig] int IsOffloadCapable(int category, out int capable);
        [PreserveSig] int SetClientProperties(IntPtr props);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out long devPos, out long qpc);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    public class AudioDevice
    {
        public string Id; public string Name;
        public override string ToString() { return Name; }
    }

    public class AudioException : Exception
    {
        public int Code;
        public AudioException(int hr) : base(Describe(hr)) { Code = hr; }
        static string Describe(int hr)
        {
            switch ((uint)hr)
            {
                case 0x80070005: return L.T("Windows يمنع الوصول للمايك. فعّله من: الإعدادات ← الخصوصية ← الميكروفون");
                case 0x88890004: return L.T("تم فصل الجهاز");
                case 0x8889000A: return L.T("الجهاز مستخدم حصريًا من برنامج آخر");
                case 0x80070490: return L.T("الجهاز غير موجود أو مفصول");
                case 0x88890008: return L.T("صيغة الجهاز غير مدعومة");
                case 0x88890010: return L.T("خدمة الصوت في Windows متوقفة");
                default: return L.T("خطأ في جهاز الصوت (0x") + hr.ToString("X8") + ")";
            }
        }
        public static void Check(int hr) { if (hr < 0) throw new AudioException(hr); }
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    class PolicyConfigCom { }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        void a(); void b(); void c(); void d(); void e(); void f(); void g(); void h(); void i();
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int fxStore, ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }

    static class Devices
    {
        public const int Render = 0, Capture = 1;

        static IMMDeviceEnumerator NewEnum() { return (IMMDeviceEnumerator)(new MMDeviceEnumeratorCom()); }

        public static List<AudioDevice> List(int flow, bool names = true)
        {
            var list = new List<AudioDevice>();
            try
            {
                var en = NewEnum();
                IMMDeviceCollection col;
                if (en.EnumAudioEndpoints(flow, 1, out col) < 0) return list;
                uint n; col.GetCount(out n);
                for (uint i = 0; i < n; i++)
                {
                    IMMDevice d; if (col.Item(i, out d) < 0) continue;
                    string id; if (d.GetId(out id) < 0) continue;
                    list.Add(new AudioDevice { Id = id, Name = names ? GetName(d) : "" });
                }
            }
            catch (COMException) { }
            return list;
        }

        // The VB-CABLE pair, under its own name or already renamed
        public static AudioDevice FindCable(int flow)
        {
            foreach (var d in List(flow))
            {
                string n = (d.Name ?? "").ToUpperInvariant();
                if (n.Contains("VB-AUDIO VIRTUAL CABLE") && !n.Contains("16")) return d;
            }
            return null;
        }

        // Same rename the Windows sound panel does; no admin rights needed
        public static bool Rename(string id, string name)
        {
            var key = new PropertyKey { FmtId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 2 };
            var pv = new PropVariant { Vt = 31, P1 = Marshal.StringToCoTaskMemUni(name) };
            try { return ((IPolicyConfig)new PolicyConfigCom()).SetPropertyValue(id, 0, ref key, ref pv) >= 0; }
            catch (Exception) { return false; }
            finally { Marshal.FreeCoTaskMem(pv.P1); }
        }

        public static bool SetDefault(string id)
        {
            try { var p = (IPolicyConfig)new PolicyConfigCom(); return p.SetDefaultEndpoint(id, 0) >= 0 & p.SetDefaultEndpoint(id, 1) >= 0; } catch (Exception) { return false; }
        }

        // True for loudspeakers (Windows form factor 1): a microphone nearby would hear them
        public static bool IsSpeaker(string id)
        {
            try
            {
                IPropertyStore ps; if (Open(id, Render).OpenPropertyStore(0, out ps) < 0) return false;
                var key = new PropertyKey { FmtId = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), Pid = 0 }; PropVariant pv;
                if (ps.GetValue(ref key, out pv) < 0) return false;
                bool sp = pv.Vt == 19 && pv.P1.ToInt64() == 1; PropVariantClear(ref pv); return sp;
            }
            catch (Exception) { return false; }
        }

        static string GetName(IMMDevice d)
        {
            IPropertyStore ps;
            if (d.OpenPropertyStore(0, out ps) < 0) return "?";
            var key = new PropertyKey { FmtId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };
            PropVariant pv;
            if (ps.GetValue(ref key, out pv) < 0) return "?";
            string s = pv.Vt == 31 ? Marshal.PtrToStringUni(pv.P1) : "?";
            PropVariantClear(ref pv);
            return s;
        }

        // Empty id = the Windows default device
        public static IMMDevice Open(string id, int flow)
        {
            var en = NewEnum(); IMMDevice d;
            if (string.IsNullOrEmpty(id)) AudioException.Check(en.GetDefaultAudioEndpoint(flow, 0, out d));
            else AudioException.Check(en.GetDevice(id, out d));
            int st; d.GetState(out st);
            if (st != 1) throw new AudioException(unchecked((int)0x80070490));
            return d;
        }

        public static string ResolveId(string id, int flow)
        {
            if (!string.IsNullOrEmpty(id)) return id;
            try
            {
                var en = NewEnum(); IMMDevice d; string s;
                if (en.GetDefaultAudioEndpoint(flow, 0, out d) < 0) return "";
                d.GetId(out s); return s;
            }
            catch (COMException) { return ""; }
        }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant pv);
    }

    // One shared-mode, event-driven stream: 48 kHz float.
    class AudioStream : IDisposable
    {
        public const int Rate = 48000;
        public int Channels; public uint BufferFrames;
        public IAudioRenderClient Out; public IAudioCaptureClient In;
        IMMDevice dev;
        IAudioClient client; System.Threading.AutoResetEvent evt;
        public System.Threading.WaitHandle Event { get { return evt; } }

        public AudioStream(string id, int flow, int channels) : this(id, flow, channels, false) { }
        readonly bool loop; // read what a speaker is playing
        bool raw; public static bool RawMic = true;
        public bool IsRaw { get { return raw; } } public int DeviceRate; // the device's own sample rate (diagnostics)
        public AudioStream(string id, int flow, int channels, bool loopback)
        {
            try
            {
                loop = loopback; dev = Devices.Open(id, flow);
                // Microphones: ask for the raw signal, without the driver's own noise removal and level tricks, which cut words out
                raw = flow == Devices.Capture && !loop && RawMic;
                int hr = Init(channels);
                if (hr < 0 && flow == Devices.Capture) hr = Init(2);
                if (hr < 0 && raw) { raw = false; hr = Init(channels); if (hr < 0 && flow == Devices.Capture) hr = Init(2); }
                AudioException.Check(hr);
                AudioException.Check(client.GetBufferSize(out BufferFrames));
                evt = new System.Threading.AutoResetEvent(false);
                AudioException.Check(client.SetEventHandle(evt.SafeWaitHandle.DangerousGetHandle()));
                object o;
                Guid iid = flow == Devices.Render && !loop ? new Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2") : new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
                AudioException.Check(client.GetService(ref iid, out o));
                if (flow == Devices.Render && !loop) Out = (IAudioRenderClient)o; else In = (IAudioCaptureClient)o;
                AudioException.Check(client.Start());
            }
            catch { Dispose(); throw; }
        }

        int Init(int channels)
        {
            if (client != null) { Marshal.ReleaseComObject(client); client = null; }
            Guid iid = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
            object o; AudioException.Check(dev.Activate(ref iid, 23, IntPtr.Zero, out o));
            client = (IAudioClient)o; Channels = channels;
            IntPtr mf; if (client.GetMixFormat(out mf) >= 0) { DeviceRate = Marshal.ReadInt32(mf, 4); Marshal.FreeCoTaskMem(mf); }
            if (raw)
            {
                // AudioClientProperties { cbSize, bIsOffload, eCategory = Other, Options = RAW }
                IntPtr pr = Marshal.AllocHGlobal(16);
                try { Marshal.WriteInt32(pr, 0, 16); Marshal.WriteInt32(pr, 4, 0); Marshal.WriteInt32(pr, 8, 0); Marshal.WriteInt32(pr, 12, 1); if (((IAudioClient2)client).SetClientProperties(pr) < 0) raw = false; }
                catch (InvalidCastException) { raw = false; }
                finally { Marshal.FreeHGlobal(pr); }
            }
            IntPtr f = Marshal.AllocHGlobal(18);
            try
            {
                Marshal.WriteInt16(f, 0, 3);
                Marshal.WriteInt16(f, 2, (short)channels);
                Marshal.WriteInt32(f, 4, Rate);
                Marshal.WriteInt32(f, 8, Rate * channels * 4);
                Marshal.WriteInt16(f, 12, (short)(channels * 4));
                Marshal.WriteInt16(f, 14, 32);
                Marshal.WriteInt16(f, 16, 0);
                return client.Initialize(0, (loop ? 0x00020000u : 0u) | 0x00040000u | 0x80000000u | 0x08000000u, 300000, 0, f, IntPtr.Zero);
            }
            finally { Marshal.FreeHGlobal(f); }
        }

        public uint Padding() { uint p; AudioException.Check(client.GetCurrentPadding(out p)); return p; }

        public void Dispose()
        {
            if (client != null) client.Stop();
            if (Out != null) Marshal.ReleaseComObject(Out);
            if (In != null) Marshal.ReleaseComObject(In);
            if (client != null) Marshal.ReleaseComObject(client);
            Out = null; In = null; client = null;
            if (evt != null) { evt.Dispose(); evt = null; }
        }
    }
}
