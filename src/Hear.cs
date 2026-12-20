using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace JesseMode
{
    // Windows 10 2004+ / 11: a stream of what one program plays, or of everything except one program ("process loopback")
    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceAsyncOperation { [PreserveSig] int GetActivateResult(out int hr, [MarshalAs(UnmanagedType.IUnknown)] out object iface); }
    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivateAudioInterfaceCompletionHandler { [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation op); }
    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAgileObject { } // Windows calls the handler back on its own thread: it must say it can be called from any thread

    // Told by Windows when the stream is ready (public and COM-visible, like Media.cs's Grabber, so Windows can call it)
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public class HearDone : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        internal readonly ManualResetEvent E = new ManualResetEvent(false);
        int IActivateAudioInterfaceCompletionHandler.ActivateCompleted(IActivateAudioInterfaceAsyncOperation op) { E.Set(); return 0; }
    }

    static class ProcLoop
    {
        [DllImport("Mmdevapi.dll", ExactSpelling = true)]
        static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid iid, ref PropVariant p, IActivateAudioInterfaceCompletionHandler h, out IActivateAudioInterfaceAsyncOperation op);

        // include: only this program and the programs it started. Otherwise: everything except them.
        public static IAudioClient Open(int pid, bool include)
        {
            // AUDIOCLIENT_ACTIVATION_PARAMS { ActivationType = PROCESS_LOOPBACK, TargetProcessId, ProcessLoopbackMode }
            IntPtr prm = Marshal.AllocHGlobal(12);
            try
            {
                Marshal.WriteInt32(prm, 0, 1); Marshal.WriteInt32(prm, 4, pid); Marshal.WriteInt32(prm, 8, include ? 0 : 1);
                var pv = new PropVariant { Vt = 65, P1 = new IntPtr(12), P2 = prm }; // VT_BLOB { cbSize, pBlobData }
                Guid iid = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"); var d = new HearDone(); IActivateAudioInterfaceAsyncOperation op;
                AudioException.Check(ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, ref pv, d, out op));
                if (!d.E.WaitOne(5000)) throw new TimeoutException("process loopback");
                int hr; object o; AudioException.Check(op.GetActivateResult(out hr, out o)); AudioException.Check(hr);
                return (IAudioClient)o;
            }
            finally { Marshal.FreeHGlobal(prm); }
        }
    }

    // What the user hears (the players in the voice chat, the game), the last seconds of it kept in memory on one time line
    class HearRing : IDisposable
    {
        public const int Max = 20; // seconds kept
        const int N = 48000 * Max;
        readonly float[] buf = new float[N * 2]; long at; readonly object lk = new object();
        readonly Thread t; volatile bool stop; readonly string app;
        public volatile bool Ready, Waiting; // Waiting: the chosen program is not open
        public volatile float Level; // how loud it is right now, 0 to 1
        public volatile string Error;
        static volatile bool noProc; // this Windows cannot give a stream without Jesse Mode in it

        // app: the exe name to listen to, or "" for everything except Jesse Mode itself
        public HearRing(string appExe) { app = appExe ?? ""; t = new Thread(Loop) { IsBackground = true, Name = "jm-hear", Priority = ThreadPriority.AboveNormal }; t.SetApartmentState(ApartmentState.MTA); t.Start(); }
        static long Pos(long now) { return now * 48 / 10000; }

        void Loop()
        {
            while (!stop)
            {
                try { Error = null; Run(); }
                catch (Exception e) { Ready = false; Error = e.Message; for (int i = 0; i < 20 && !stop; i++) Thread.Sleep(100); }
            }
            Ready = false;
        }

        void Run()
        {
            int pid; bool include = app != "";
            if (include) { pid = Root(app); Waiting = pid == 0; if (pid == 0) { Ready = false; for (int i = 0; i < 15 && !stop; i++) Thread.Sleep(100); return; } }
            else { Waiting = false; pid = Process.GetCurrentProcess().Id; }
            IAudioClient c = null;
            if (!include && noProc) { RunSpeaker(); return; }
            try { c = ProcLoop.Open(pid, include); }
            catch (Exception) { if (include) throw; noProc = true; } // older Windows: only the whole speaker can be heard
            if (c == null) { RunSpeaker(); return; }
            IAudioCaptureClient cap = null; var evt = new AutoResetEvent(false);
            try
            {
                IntPtr f = Marshal.AllocHGlobal(18);
                try
                {
                    // 16-bit stereo 48 kHz: the format process loopback is known to give
                    Marshal.WriteInt16(f, 0, 1); Marshal.WriteInt16(f, 2, 2); Marshal.WriteInt32(f, 4, 48000); Marshal.WriteInt32(f, 8, 48000 * 4); Marshal.WriteInt16(f, 12, 4); Marshal.WriteInt16(f, 14, 16); Marshal.WriteInt16(f, 16, 0);
                    int hr = c.Initialize(0, 0x00020000u | 0x00040000u | 0x80000000u | 0x08000000u, 200000, 0, f, IntPtr.Zero);
                    if (hr < 0 && !include) noProc = true; // next time the whole speaker is used
                    AudioException.Check(hr);
                }
                finally { Marshal.FreeHGlobal(f); }
                AudioException.Check(c.SetEventHandle(evt.SafeWaitHandle.DangerousGetHandle()));
                Guid iid = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"); object o; AudioException.Check(c.GetService(ref iid, out o)); cap = (IAudioCaptureClient)o;
                AudioException.Check(c.Start()); Ready = true;
                var tmp = new float[0]; long check = Clock.Now + 20000000;
                while (!stop)
                {
                    evt.WaitOne(50);
                    if (include && Clock.Now > check) { check = Clock.Now + 20000000; if (!Alive(pid)) break; } // the program closed: find it again when it opens
                    uint pk; AudioException.Check(cap.GetNextPacketSize(out pk));
                    while (pk > 0)
                    {
                        IntPtr p; uint fr, fl; long a, q; AudioException.Check(cap.GetBuffer(out p, out fr, out fl, out a, out q)); int n = (int)fr;
                        if (tmp.Length < n * 2) tmp = new float[n * 2];
                        if ((fl & 2) != 0) Array.Clear(tmp, 0, n * 2); else for (int i = 0; i < n * 2; i++) tmp[i] = Marshal.ReadInt16(p, i * 2) / 32768f;
                        AudioException.Check(cap.ReleaseBuffer(fr)); Put(tmp, n);
                        AudioException.Check(cap.GetNextPacketSize(out pk));
                    }
                    Quiet();
                }
            }
            finally { Ready = false; try { c.Stop(); } catch (Exception) { } if (cap != null) Marshal.ReleaseComObject(cap); Marshal.ReleaseComObject(c); evt.Dispose(); }
        }

        // The old way: everything the speakers play, Jesse Mode's own sounds too
        void RunSpeaker()
        {
            string id = Devices.ResolveId("", Devices.Render); long check = Clock.Now + 20000000; var tmp = new float[0];
            using (var s = new AudioStream(id, Devices.Render, 2, true))
            {
                Ready = true;
                while (!stop)
                {
                    s.Event.WaitOne(50);
                    if (Clock.Now > check) { check = Clock.Now + 20000000; if (Devices.ResolveId("", Devices.Render) != id) break; }
                    uint pk; AudioException.Check(s.In.GetNextPacketSize(out pk));
                    while (pk > 0)
                    {
                        IntPtr p; uint fr, fl; long a, q; AudioException.Check(s.In.GetBuffer(out p, out fr, out fl, out a, out q)); int n = (int)fr;
                        if (tmp.Length < n * 2) tmp = new float[n * 2]; if ((fl & 2) != 0) Array.Clear(tmp, 0, n * 2); else Marshal.Copy(p, tmp, 0, n * 2);
                        AudioException.Check(s.In.ReleaseBuffer(fr)); Put(tmp, n);
                        AudioException.Check(s.In.GetNextPacketSize(out pk));
                    }
                    Quiet();
                }
            }
            Ready = false;
        }

        // New sound goes right after the last piece, or at the clock after a silence (nothing arrives while nothing plays)
        void Put(float[] b, int n)
        {
            double sum = 0;
            lock (lk)
            {
                long want = Pos(Clock.Now) - n, from = at; if (Math.Abs(at - want) > 4800) at = Math.Max(at, want);
                for (long i = from; i < at; i++) { long k = i % N * 2; buf[k] = 0; buf[k + 1] = 0; } // the silence in between
                for (int i = 0; i < n; i++) { long k = (at + i) % N * 2; buf[k] = b[2 * i]; buf[k + 1] = b[2 * i + 1]; sum += b[2 * i] * b[2 * i] + b[2 * i + 1] * b[2 * i + 1]; }
                at += n;
            }
            if (n > 0) Level = (float)Math.Min(1, Math.Sqrt(sum / (2 * n)) * 4);
        }
        long lastAt; void Quiet() { if (at == lastAt) Level *= 0.8f; lastAt = at; }

        // The last seconds up to now, stereo 48 kHz. Silence where nothing was played.
        public float[] Last(double sec)
        {
            int n = (int)(Math.Min(Max, sec) * 48000); var o = new float[n * 2]; long end = Pos(Clock.Now) - 2400; // sound arrives a little late
            lock (lk)
            {
                if (at > end) end = at;
                for (int i = 0; i < n; i++) { long p = end - n + i; if (p < 0 || p >= at || p < at - N) continue; long k = p % N * 2; o[2 * i] = buf[k]; o[2 * i + 1] = buf[k + 1]; }
            }
            return o;
        }

        public void Dispose() { stop = true; t.Join(1500); }

        // ---------- finding the program ----------
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Entry { public int Size, Usage, Pid; public IntPtr Heap; public int Module, Threads, Parent, Base, Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(int flags, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr h, ref Entry e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr h, ref Entry e);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        // The first process of a program (Discord has many: the others are its children, so listening to the first hears them all)
        static int Root(string exe)
        {
            var all = new Dictionary<int, KeyValuePair<string, int>>(); IntPtr h = CreateToolhelp32Snapshot(2, 0); if (h == new IntPtr(-1)) return 0;
            try { var e = new Entry { Size = Marshal.SizeOf(typeof(Entry)) }; if (Process32FirstW(h, ref e)) do all[e.Pid] = new KeyValuePair<string, int>(e.Exe ?? "", e.Parent); while (Process32NextW(h, ref e)); }
            finally { CloseHandle(h); }
            string want = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe : exe + ".exe";
            foreach (var kv in all)
            {
                if (!string.Equals(kv.Value.Key, want, StringComparison.OrdinalIgnoreCase)) continue;
                KeyValuePair<string, int> par; if (!all.TryGetValue(kv.Value.Value, out par) || !string.Equals(par.Key, want, StringComparison.OrdinalIgnoreCase)) return kv.Key;
            }
            return 0;
        }
        static bool Alive(int pid) { try { using (var p = Process.GetProcessById(pid)) return !p.HasExited; } catch (Exception) { return false; } }
    }

    // A saved piece of what the user heard
    public class Heard { public string Id, File, Name; public long When; public double Sec, Vol = 100, TrimA, TrimB; } // Vol 0 in older files = 100; TrimB 0 = to the end

    static class HeardFiles
    {
        public static string Dir { get { return Path.Combine(Settings.Dir, "heard"); } }
        public static string PathOf(Heard h) { return Path.Combine(Dir, Path.GetFileName(h.File)); }
        // Cuts the silence at both ends, keeping a little. Null when nothing was heard at all.
        public static float[] Trim(float[] s)
        {
            int n = s.Length / 2, a = -1, b = -1; const float floor = 0.004f; // about -48 dB
            for (int i = 0; i < n; i++) if (Math.Abs(s[2 * i]) > floor || Math.Abs(s[2 * i + 1]) > floor) { if (a < 0) a = i; b = i; }
            if (a < 0 || b - a < 2400) return null; // under 0.05 s of sound
            a = Math.Max(0, a - 9600); b = Math.Min(n - 1, b + 9600); // 0.2 s before and after
            var o = new float[(b - a + 1) * 2]; Array.Copy(s, a * 2, o, 0, o.Length); return o;
        }
        // 16-bit stereo 48 kHz WAV, the decoder reads it back
        public static void Save(string path, float[] s)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)); int data = s.Length * 2;
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(new[] { 'R', 'I', 'F', 'F' }); w.Write(36 + data); w.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' }); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(48000); w.Write(48000 * 4); w.Write((short)4); w.Write((short)16);
                w.Write(new[] { 'd', 'a', 't', 'a' }); w.Write(data);
                foreach (var v in s) w.Write((short)(Math.Max(-1f, Math.Min(1f, v)) * 32767));
            }
        }
        // Loudness of each of the parts, 0 to 1, for the picture on the bubble
        public static float[] Shape(float[] s, int parts)
        {
            var o = new float[parts]; int n = s.Length / 2; if (n == 0) return o; float top = 0.0001f;
            for (int k = 0; k < parts; k++) { int a = k * n / parts, b = Math.Max(a + 1, (k + 1) * n / parts); double sum = 0; for (int i = a; i < b && i < n; i++) sum += s[2 * i] * s[2 * i] + s[2 * i + 1] * s[2 * i + 1]; o[k] = (float)Math.Sqrt(sum / (2 * (b - a))); top = Math.Max(top, o[k]); }
            for (int k = 0; k < parts; k++) o[k] /= top; return o;
        }
    }
}
