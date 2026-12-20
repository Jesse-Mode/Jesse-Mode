using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace JesseMode
{
    // Windows volume-mixer bindings: the volume of every running app, the master volume, and the output device of one app.
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        void a(); void b();
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s);
    }
    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state); // 0 idle, 1 active, 2 expired
        void b(); void c(); void d(); void e(); void f(); void g(); void h(); void i(); void j();
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float v, IntPtr ctx);
        [PreserveSig] int GetMasterVolume(out float v);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, IntPtr ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }
    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float p); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        void a(); void b(); void c(); void d();
        [PreserveSig] int SetMasterVolumeLevelScalar(float v, IntPtr ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
        void h(); void i(); void j(); void k();
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, IntPtr ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }
    // The interface behind Settings > Sound > Volume mixer (Windows 11 and Windows 10 21H2)
    [ComImport, Guid("ab3d4648-e242-459f-b02f-541c70306324"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    interface IAudioPolicyConfigFactory
    {
        void a(); void b(); void c(); void d(); void e(); void f(); void g(); void h(); void i(); void j(); void k(); void l(); void m(); void n(); void o(); void p(); void q(); void r(); void s();
        [PreserveSig] int SetPersistedDefaultAudioEndpoint(uint pid, int flow, int role, IntPtr deviceId);
    }

    static class AppRoute
    {
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr cls, ref Guid iid, [MarshalAs(UnmanagedType.IInspectable)] out object f);
        [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
        static IAudioPolicyConfigFactory fac; static bool tried;
        // Empty device = follow the Windows default again
        public static bool Set(uint pid, string device)
        {
            try
            {
                if (!tried)
                {
                    tried = true; const string cls = "Windows.Media.Internal.AudioPolicyConfig"; IntPtr h; WindowsCreateString(cls, cls.Length, out h);
                    Guid iid = typeof(IAudioPolicyConfigFactory).GUID; object o; int hr = RoGetActivationFactory(h, ref iid, out o); WindowsDeleteString(h); if (hr >= 0) fac = (IAudioPolicyConfigFactory)o;
                }
                if (fac == null) return false;
                IntPtr d = IntPtr.Zero;
                if (!string.IsNullOrEmpty(device)) { string full = @"\\?\SWD#MMDEVAPI#" + device + "#{e6327cad-dcec-4949-ae8a-991e976a79d2}"; WindowsCreateString(full, full.Length, out d); }
                int a = fac.SetPersistedDefaultAudioEndpoint(pid, 0, 0, d), b = fac.SetPersistedDefaultAudioEndpoint(pid, 0, 1, d);
                if (d != IntPtr.Zero) WindowsDeleteString(d);
                return a >= 0 && b >= 0;
            }
            catch (Exception) { return false; }
        }
    }

    class MixApp { public string Exe, Name, Path, Ch; public float Peak; public bool Capture; }

    // One background thread owns all mixer COM objects. The window only reads snapshots and sets wishes.
    class Mixer : IDisposable
    {
        public static readonly string[] Ch = { "game", "chat", "media", "aux" };
        static readonly string[] Chat = { "discord", "discordptb", "discordcanary", "teamspeak", "ts3client_win64", "teams", "ms-teams", "skype", "zoom", "whatsapp", "telegram", "slack", "mumble", "guilded" };
        static readonly string[] Media = { "spotify", "vlc", "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "wmplayer", "microsoft.media.player", "itunes", "applemusic", "mpc-hc64", "potplayermini64" };
        class Target { public float Vol = 1; public bool Mute; public string Dev = ""; }
        class Ses { public uint Pid; public string Exe; public ISimpleAudioVolume Vol; public IAudioMeterInformation Meter; public bool Touched, LastM; public float LastV = -1; }

        readonly object lk = new object(); readonly Dictionary<string, Target> targets = new Dictionary<string, Target>(); Dictionary<string, string> assign = new Dictionary<string, string>();
        readonly Dictionary<string, Ses> live = new Dictionary<string, Ses>(); readonly Dictionary<uint, string> routed = new Dictionary<uint, string>(); readonly Dictionary<uint, string[]> procs = new Dictionary<uint, string[]>();
        IAudioEndpointVolume master, micEp; string micEpId = ""; float wantMic = -1; IAudioMeterInformation masterMeter; string masterId = ""; float wantMaster = -1; int wantMute = -1;
        volatile bool stop; readonly AutoResetEvent kick = new AutoResetEvent(false); Thread th;
        public volatile bool Visible, MasterMute, RouteFailed; public volatile float MasterVol = 1, MasterPeak, MicWin = -1; public volatile string MicDevice = ""; // MicWin: the Windows volume of the mic, 0..1 (-1 until read)
        string readFrom; // the speakers MasterVol was last read from; null until the first real reading
        public bool ReadMaster(out float volume, out string device) { lock (lk) { volume = MasterVol; device = readFrom; return readFrom != null; } }
        // A channel's level after MASTER moved from "was" to "now": the same amount up or down; all silent at 0, all full at 100
        public static double Follow(double channel, double was, double now) { return now <= 0 ? 0 : now >= 100 ? 100 : Math.Max(0, Math.Min(100, channel + now - was)); }
        volatile MixApp[] snap = new MixApp[0];
        public MixApp[] Apps { get { return snap; } }

        public Mixer() { foreach (var c in Ch) targets[c] = new Target(); targets[""] = new Target(); } // "": programs with no channel, under MASTER
        public void Start() { th = new Thread(Run) { IsBackground = true, Name = "jm-mixer" }; th.SetApartmentState(ApartmentState.MTA); th.Start(); }
        public void Set(string ch, float vol, bool mute, string dev) { lock (lk) { var t = targets[ch]; t.Vol = vol; t.Mute = mute; t.Dev = dev ?? ""; } kick.Set(); }
        public void Assign(Dictionary<string, string> a) { lock (lk) assign = a; kick.Set(); }
        public void SetMaster(float v) { lock (lk) wantMaster = v; MasterVol = v; kick.Set(); }
        public void SetMicWin(float v) { lock (lk) wantMic = v; MicWin = v; kick.Set(); }
        public void MuteMaster(bool m) { lock (lk) wantMute = m ? 1 : 0; MasterMute = m; kick.Set(); }

        public static string Guess(string exe) { return Chat.Contains(exe) ? "chat" : (Media.Contains(exe) ? "media" : ""); }
        string ChannelOf(string exe) { string c; return assign.TryGetValue(exe, out c) ? c : Guess(exe); }

        void Run()
        {
            DateTime next = DateTime.MinValue;
            while (!stop)
            {
                try
                {
                    if (DateTime.UtcNow >= next) { Scan(); next = DateTime.UtcNow.AddSeconds(Visible ? 1 : 5); }
                    Apply(); if (Visible) Meters();
                }
                catch (Exception) { master = null; masterId = ""; micEp = null; micEpId = ""; live.Clear(); next = DateTime.UtcNow.AddSeconds(2); } // audio service restarted or a device vanished
                kick.WaitOne(Visible ? 50 : 1000);
            }
        }

        static T Act<T>(IMMDevice d) where T : class { Guid iid = typeof(T).GUID; object o; return d.Activate(ref iid, 23, IntPtr.Zero, out o) < 0 ? null : o as T; }

        static readonly int Me = OwnId(); static int OwnId() { using (var p = Process.GetCurrentProcess()) return p.Id; }
        void Scan()
        {
            string def = Devices.ResolveId("", Devices.Render);
            if (def != masterId || master == null)
            {
                masterId = def; master = null; masterMeter = null;
                if (def != "") { var d = Devices.Open(def, Devices.Render); master = Act<IAudioEndpointVolume>(d); masterMeter = Act<IAudioMeterInformation>(d); }
            }
            string md = Devices.ResolveId(MicDevice ?? "", Devices.Capture);
            if (md != micEpId || micEp == null) { micEpId = md; micEp = null; if (md != "") micEp = Act<IAudioEndpointVolume>(Devices.Open(md, Devices.Capture)); }
            var seen = new HashSet<string>(); var apps = new Dictionary<string, MixApp>(); int me = Me;
            foreach (int flow in new[] { Devices.Render, Devices.Capture })
                foreach (var dev in Devices.List(flow, false))
                {
                    IAudioSessionManager2 man; try { man = Act<IAudioSessionManager2>(Devices.Open(dev.Id, flow)); } catch (AudioException) { continue; }
                    IAudioSessionEnumerator en; if (man == null || man.GetSessionEnumerator(out en) < 0) continue;
                    int n; en.GetCount(out n);
                    for (int i = 0; i < n; i++)
                    {
                        object o; if (en.GetSession(i, out o) < 0) continue;
                        var c = o as IAudioSessionControl2; uint pid; int state; string sid;
                        if (c == null || c.GetProcessId(out pid) < 0 || pid == 0 || pid == me || c.IsSystemSoundsSession() == 0 || c.GetState(out state) < 0 || state == 2 || c.GetSessionInstanceIdentifier(out sid) < 0) continue;
                        string[] p = Proc(pid); if (p == null) continue;
                        string exe = p[0], key = flow + sid; seen.Add(key);
                        Ses s; if (!live.TryGetValue(key, out s) || s.Pid != pid) live[key] = new Ses { Pid = pid, Exe = exe, Vol = flow == 0 ? o as ISimpleAudioVolume : null, Meter = o as IAudioMeterInformation };
                        string ak = flow + exe;
                        if (!apps.ContainsKey(ak) && (flow == 0 || state == 1)) { string ch; lock (lk) ch = ChannelOf(exe); apps[ak] = new MixApp { Exe = exe, Name = p[1], Path = p[2], Ch = ch, Capture = flow == 1 }; }
                    }
                }
            foreach (var k in live.Keys.Where(x => !seen.Contains(x)).ToList()) live.Remove(k);
            var pids = new HashSet<uint>(live.Values.Select(x => x.Pid));
            foreach (var k in routed.Keys.Where(x => !pids.Contains(x)).ToList()) routed.Remove(k);
            foreach (var k in procs.Keys.Where(x => !pids.Contains(x)).ToList()) procs.Remove(k);
            var old = snap; foreach (var a in apps.Values) { var q = old.FirstOrDefault(x => x.Exe == a.Exe && x.Capture == a.Capture); if (q != null) a.Peak = q.Peak; }
            snap = apps.Values.OrderBy(x => x.Name).ToArray();
        }

        string[] Proc(uint pid)
        {
            string[] r; if (procs.TryGetValue(pid, out r)) return r;
            try
            {
                using (var p = Process.GetProcessById((int)pid))
                {
                    string exe = p.ProcessName.ToLowerInvariant(), name = p.ProcessName, path = PathOf(pid);
                    if (exe == "audiodg" || exe == "idle") return null;
                    try { if (path != null) { string d = FileVersionInfo.GetVersionInfo(path).FileDescription; if (!string.IsNullOrWhiteSpace(d) && d.Length < 40) name = d.Trim(); } } catch (Exception) { }
                    r = new[] { exe, name, path };
                }
            }
            catch (ArgumentException) { return null; } // already closed
            catch (InvalidOperationException) { return null; }
            procs[pid] = r; return r;
        }
        static string PathOf(uint pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return null;
            try { var sb = new StringBuilder(1024); int n = sb.Capacity; return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null; } finally { CloseHandle(h); }
        }

        void Apply()
        {
            float wm; int mm; lock (lk) { wm = wantMaster; mm = wantMute; wantMaster = -1; wantMute = -1; }
            if (master != null)
            {
                if (wm >= 0) master.SetMasterVolumeLevelScalar(wm, IntPtr.Zero);
                if (mm >= 0) master.SetMute(mm == 1, IntPtr.Zero);
                float v; bool b;
                if (wm < 0 && master.GetMasterVolumeLevelScalar(out v) >= 0) lock (lk) if (wantMaster < 0) { MasterVol = v; readFrom = masterId; }
                if (mm < 0 && master.GetMute(out b) >= 0) lock (lk) if (wantMute < 0) MasterMute = b;
            }
            float wk; lock (lk) { wk = wantMic; wantMic = -1; }
            if (micEp != null)
            {
                if (wk >= 0) micEp.SetMasterVolumeLevelScalar(wk, IntPtr.Zero);
                float mv; if (wk < 0 && micEp.GetMasterVolumeLevelScalar(out mv) >= 0) lock (lk) if (wantMic < 0) MicWin = mv;
            }
            else MicWin = -1;
            foreach (var s in live.Values)
            {
                if (s.Vol == null) continue;
                string ch; float v = 1; bool m = false; string dev = "";
                lock (lk) { ch = ChannelOf(s.Exe); Target t; if (targets.TryGetValue(ch, out t)) { v = t.Vol; m = t.Mute; dev = t.Dev; } }
                // At full volume there is nothing to change, so a level the user set in Windows is left alone until a fader moves.
                if ((v < 0.999f || m || s.Touched) && (v != s.LastV || m != s.LastM)) { s.Vol.SetMasterVolume(v, IntPtr.Zero); s.Vol.SetMute(m, IntPtr.Zero); s.Touched = true; s.LastV = v; s.LastM = m; }
                string was; routed.TryGetValue(s.Pid, out was);
                if (dev != (was ?? "")) { routed[s.Pid] = dev; if (!AppRoute.Set(s.Pid, dev)) RouteFailed = true; }
            }
        }

        void Meters()
        {
            float p = 0; if (masterMeter != null) masterMeter.GetPeakValue(out p); MasterPeak = p;
            foreach (var a in snap)
            {
                float mx = 0; foreach (var s in live.Values) if (s.Exe == a.Exe && s.Meter != null && (s.Vol == null) == a.Capture) { float q; if (s.Meter.GetPeakValue(out q) >= 0 && q > mx) mx = q; }
                a.Peak = mx;
            }
        }

        public void Dispose() { stop = true; kick.Set(); if (th != null) th.Join(1500); }

        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint acc, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder s, ref int n);
    }
}
