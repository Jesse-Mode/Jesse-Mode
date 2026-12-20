using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.ServiceProcess;
using Microsoft.Win32;

namespace JesseMode
{
    // JesseMode's own microphone, with nothing else to install: a Windows audio effect (apo\JesseApo.cpp) that sits on the
    // user's real mics. While JesseMode runs, every other app (Discord, games) hears the changed voice from its usual mic;
    // when JesseMode is closed the mic passes through untouched. JesseMode itself reads the raw mic, which skips effects.
    // Setting it up writes to the machine's registry, so it runs as a separate elevated copy: JesseMode.exe --voice install|remove
    static class VoiceFx
    {
        public const string Clsid = "{E39461F3-5344-45A7-8CE9-81E953D9DB7A}";
        // The effect sits with the mic's endpoint effects: the one place every app's sound passes, raw streams too
        // (Discord opens the mic raw, and Windows skips stream effects for those).
        const string EndpointFx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},15";    // the composite endpoint effects, a list
        const string OldEndpointFx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},7";  // the older single endpoint effect
        // the first version used the stream effects (and their modes): cleaned up when found
        const string StreamFx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},13", Modes = "{d3993a3f-99c2-4402-b5ec-a92a0367664b},5";
        static bool Has(RegistryKey fx, string name) { return fx != null && (fx.GetValue(name) as string[] ?? new string[0]).Any(x => string.Equals(x, Clsid, StringComparison.OrdinalIgnoreCase)); }
        static void TakeOut(RegistryKey fx, string name)
        {
            if (!Has(fx, name)) return;
            var rest = ((string[])fx.GetValue(name)).Where(x => !string.Equals(x, Clsid, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (rest.Length > 0) fx.SetValue(name, rest, RegistryValueKind.MultiString); else fx.DeleteValue(name, false);
        }
        const string Endpoints = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture";
        // These names stay from before the program became Jesse Mode: they are part of the effect already installed on users' mics.
        // New ones would ask every user to set the mic up again. Nobody sees them.
        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Jesse Mode Voice"); } }
        static string Dll { get { return Path.Combine(Dir, "JesseModeVoice.dll"); } }
        static string Data { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Jesse Mode Voice"); } }

        static RegistryKey Hklm { get { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); } }

        // Set up on this PC: registered, the DLL in place, and on at least one mic
        public static bool Installed
        {
            get
            {
                try
                {
                    using (var k = Hklm.OpenSubKey(@"SOFTWARE\Classes\CLSID\" + Clsid + @"\InprocServer32"))
                        if (k == null || !File.Exists(k.GetValue("") as string ?? "")) return false;
                    return MicsWithIt().Count > 0;
                }
                catch (Exception) { return false; }
            }
        }
        // The endpoint guids of the mics the effect is on
        public static List<string> MicsWithIt()
        {
            var l = new List<string>();
            using (var root = Hklm.OpenSubKey(Endpoints))
                if (root != null) foreach (var g in root.GetSubKeyNames())
                    using (var fx = root.OpenSubKey(g + @"\FxProperties"))
                        if (Has(fx, EndpointFx)) l.Add(g.ToLowerInvariant());
            return l;
        }
        // "{0.0.1.00000000}.{guid}" -> "{guid}"
        public static string Guid(string endpointId) { int i = (endpointId ?? "").LastIndexOf('.'); return i < 0 ? "" : endpointId.Substring(i + 1).ToLowerInvariant(); }
        public static bool OnMic(string endpointId) { try { return MicsWithIt().Contains(Guid(endpointId)); } catch (Exception) { return false; } }

        // Asks Windows for administrator rights (one prompt) and sets the effect up or takes it away. True when it worked.
        public static bool Run(bool install, out string error)
        {
            error = null;
            try
            {
                var p = Process.Start(new ProcessStartInfo(Assembly.GetEntryAssembly().Location, "--voice " + (install ? "install" : "remove")) { Verb = "runas", UseShellExecute = true });
                p.WaitForExit(); if (p.ExitCode == 0) return true;
                error = ReadError() ?? ("code " + p.ExitCode); return false;
            }
            catch (Exception e)
            {
                var w = e as System.ComponentModel.Win32Exception;
                error = w != null && w.NativeErrorCode == 1223 ? "" : e.Message; // 1223: the user said no to the prompt
                return false;
            }
        }
        static string ReadError() { try { string f = Path.Combine(Path.GetTempPath(), "JesseModeVoice-error.txt"); if (!File.Exists(f)) return null; string s = File.ReadAllText(f); File.Delete(f); return s; } catch (Exception) { return null; } }

        // ---------- the elevated part ----------
        public static int Main(string what)
        {
            try
            {
                if (what == "install") Install(); else if (what == "remove") Remove(); else return 2;
                return 0;
            }
            catch (Exception e)
            {
                Program.Log(e);
                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "JesseModeVoice-error.txt"), e.Message); } catch (Exception) { }
                return 1;
            }
        }

        static void Install()
        {
            byte[] dll; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("JesseModeVoice.dll")) { if (s == null) throw new InvalidOperationException("JesseModeVoice.dll is missing from this build"); dll = new byte[s.Length]; s.Read(dll, 0, dll.Length); }
            Directory.CreateDirectory(Dir); Directory.CreateDirectory(Path.Combine(Data, "backup"));
            // the effect's short log: the audio service (Local Service) may write it
            var acl = Directory.GetAccessControl(Data);
            acl.AddAccessRule(new FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier("S-1-5-19"), FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.SetAccessControl(Data, acl);

            bool same = File.Exists(Dll) && File.ReadAllBytes(Dll).SequenceEqual(dll);
            using (var audio = new ServiceController("audiosrv"))
            try
            {
                if (!same) { Stop(audio); File.WriteAllBytes(Dll, dll); } // the audio service holds the old one open
                using (var hk = Hklm)
                {
                    using (var k = hk.CreateSubKey(@"SOFTWARE\Classes\CLSID\" + Clsid)) k.SetValue("", "Jesse Mode Voice");
                    using (var k = hk.CreateSubKey(@"SOFTWARE\Classes\CLSID\" + Clsid + @"\InprocServer32")) { k.SetValue("", Dll); k.SetValue("ThreadingModel", "Both"); }
                    using (var k = hk.CreateSubKey(@"SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\" + Clsid))
                    {
                        k.SetValue("FriendlyName", "Jesse Mode Voice"); k.SetValue("Copyright", "Jesse Mode");
                        foreach (var v in new Dictionary<string, int> { { "MajorVersion", 1 }, { "MinorVersion", 0 }, { "Flags", 6 }, { "MinInputConnections", 1 }, { "MaxInputConnections", 1 }, { "MinOutputConnections", 1 }, { "MaxOutputConnections", 1 }, { "MaxInstances", -1 }, { "NumAPOInterfaces", 1 } })
                            k.SetValue(v.Key, v.Value, RegistryValueKind.DWord);
                        k.SetValue("APOInterface0", "{FD7F2B29-24D0-4B5C-B177-592C39F9CA10}");
                    }
                }
                // every real mic: the user may pick any of them in Discord
                int done = 0;
                foreach (var g in RealMics()) try { AddTo(g); done++; } catch (Exception e) { Program.Log(e); }
                if (done == 0) throw new InvalidOperationException("no microphone could take the effect");
            }
            finally { Restart(audio); } // Windows' sound always comes back, whatever happened
        }

        // The mics that are plugged in and are not other voice changers or cables, read where their settings are
        static List<string> RealMics()
        {
            var l = new List<string>();
            using (var root = Hklm.OpenSubKey(Endpoints))
                if (root != null) foreach (var g in root.GetSubKeyNames())
                    using (var k = root.OpenSubKey(g))
                    using (var p = root.OpenSubKey(g + @"\Properties"))
                    {
                        if (k == null || p == null || !(k.GetValue("DeviceState") is int) || (int)k.GetValue("DeviceState") != 1) continue; // 1: active
                        if (VirtualName(p.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string) || VirtualName(p.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6") as string)) continue;
                        l.Add(g.ToLowerInvariant());
                    }
            return l;
        }

        static void AddTo(string g)
        {
            using (var fx = FxKey(g))
            {
                string backup = Path.Combine(Data, "backup", g.Trim('{', '}') + ".txt");
                TakeOut(fx, StreamFx); // from the first version
                var old = fx.GetValue(EndpointFx) as string[];
                // the mic's own setting, kept once, so removing puts it back exactly ("v2": the endpoint list)
                if (!File.Exists(backup)) File.WriteAllLines(backup, new[] { "v2", Line(old) });
                // without a list, the mic may use the older single effect: keep it first in the list, or the list would replace it
                var list = new List<string>(old ?? (fx.GetValue(OldEndpointFx) is string ? new[] { (string)fx.GetValue(OldEndpointFx) } : new string[0]));
                list.RemoveAll(x => string.Equals(x, Clsid, StringComparison.OrdinalIgnoreCase)); list.Add(Clsid); // ours runs last, after the mic's own
                fx.SetValue(EndpointFx, list.ToArray(), RegistryValueKind.MultiString);
            }
        }

        static void Remove()
        {
            using (var audio = new ServiceController("audiosrv"))
            try
            {
                using (var root = Hklm.OpenSubKey(Endpoints))
                    if (root != null) foreach (var g in root.GetSubKeyNames())
                    {
                        string backup = Path.Combine(Data, "backup", g.Trim('{', '}').ToLowerInvariant() + ".txt");
                        try
                        {
                            using (var probe = root.OpenSubKey(g + @"\FxProperties"))
                                if (!Has(probe, EndpointFx) && !Has(probe, StreamFx)) { if (File.Exists(backup)) File.Delete(backup); continue; }
                            using (var fx = FxKey(g.ToLowerInvariant()))
                            {
                                var b = File.Exists(backup) ? File.ReadAllLines(backup) : new string[0];
                                if (b.Length >= 2 && b[0] == "v2") Put(fx, EndpointFx, b[1]);
                                else if (b.Length >= 2) { Put(fx, StreamFx, b[0]); Put(fx, Modes, b[1]); } // the first version's backup
                                TakeOut(fx, EndpointFx); TakeOut(fx, StreamFx); // anything of ours still left
                                if (File.Exists(backup)) File.Delete(backup);
                            }
                        }
                        catch (Exception e) { Program.Log(e); }
                    }
                Stop(audio);
                using (var hk = Hklm)
                {
                    hk.DeleteSubKeyTree(@"SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\" + Clsid, false);
                    hk.DeleteSubKeyTree(@"SOFTWARE\Classes\CLSID\" + Clsid, false);
                }
                try { if (File.Exists(Dll)) File.Delete(Dll); if (Directory.Exists(Dir) && !Directory.EnumerateFileSystemEntries(Dir).Any()) Directory.Delete(Dir); } catch (Exception e) { Program.Log(e); }
            }
            finally { Restart(audio); }
        }

        // The mic's effect settings: Windows lets administrators set values there, not take the whole key
        static RegistryKey FxKey(string g)
        {
            var fx = Hklm.OpenSubKey(Endpoints + @"\" + g + @"\FxProperties", RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.SetValue | RegistryRights.ReadKey);
            if (fx == null) throw new InvalidOperationException("the mic has no effect settings: " + g);
            return fx;
        }
        static string Line(string[] v) { return v == null ? "<none>" : string.Join("|", v); }
        static void Put(RegistryKey k, string name, string line) { if (line == "<none>") k.DeleteValue(name, false); else k.SetValue(name, line.Split('|'), RegistryValueKind.MultiString); }

        static void Stop(ServiceController s)
        {
            s.Refresh(); if (s.Status == ServiceControllerStatus.Stopped) return;
            s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
        }
        static void Restart(ServiceController s)
        {
            try { Stop(s); } catch (Exception e) { Program.Log(e); }
            s.Refresh(); if (s.Status != ServiceControllerStatus.Running) { s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20)); }
        }

        // Other voice changers and cables: they are not real mics
        public static bool VirtualName(string n) { n = (n ?? "").ToUpperInvariant(); return n.Contains("VOICEMOD") || n.Contains("CABLE") || n.Contains("VB-AUDIO") || n.Contains("VOICEMEETER") || n.StartsWith("JESSE MODE") || n.StartsWith("JESSEMODE"); }
    }
}
