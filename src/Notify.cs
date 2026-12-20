using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace JesseMode
{
    // «تعيين كإشعار»: a reaction becomes the sound of JesseMode's own alerts, or of every Windows notification.
    // The sound is written as a WAV under Music\JesseMode (a real folder even for the Store version, so Windows can read it).
    // «إعادة تعيين صوت الإشعارات» in Settings › Audio puts everything back as it was.
    partial class MainUi
    {
        const string WinEvents = @"AppEvents\Schemes\Apps\.Default\";
        // Every Windows sound that announces a notification (not alarms, calls, errors or devices)
        static readonly string[] WinNotifyEvents = { "Notification.Default", "Notification.IM", "Notification.Mail", "Notification.Reminder", "Notification.SMS", "Notification.Proximity", "SystemNotification", "MailBeep", "MessageNudge", "FaxBeep" };
        static string WinKey(string ev) { return WinEvents + ev + @"\.Current"; }
        // The originals, kept as "event<TAB>file", each only the first time JesseMode changes it
        string WinOld(string ev) { foreach (var e in st.NotifyWinOlds) if (e.StartsWith(ev + "\t")) return e.Substring(ev.Length + 1); return null; }

        static string NotifyDir()
        {
            string m = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (string.IsNullOrEmpty(m)) m = Settings.Dir;
            return Path.Combine(m, "JesseMode");
        }

        void NotifyDialog(Sound s)
        {
            var p = OpenOverlay(L.T("تعيين «") + s.Name + L.T("» كصوت إشعار"));
            p.Children.Add(new TextBlock { Text = L.T("أين تريد أن تسمع هذا الرياكشن؟"), Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) });
            Buttons(p, L.T("إشعارات البرنامج"), delegate { CloseOverlay(); SetNotify(s, false); }, L.T("كل إشعارات Windows"), delegate { CloseOverlay(); SetNotify(s, true); });
            var row = p.Children[p.Children.Count - 1] as StackPanel;
            if (row != null) { var c = new Button { Content = L.T("إلغاء"), MinWidth = 80, Margin = new Thickness(10, 0, 0, 0) }; c.Click += delegate { CloseOverlay(); }; row.Children.Add(c); }
            overlayLoose = true; // a click outside closes it
        }

        void SetNotify(Sound s, bool windows)
        {
            double vol = s.Vol / 100;
            Task.Factory.StartNew(delegate
            {
                string path = null, err = null;
                try
                {
                    var d = Sound.Clip(LoadSound(s), s.TrimA, s.TrimB);
                    Directory.CreateDirectory(NotifyDir()); OpenToWindows(NotifyDir());
                    path = Path.Combine(NotifyDir(), windows ? "notify-windows.wav" : "notify-app.wav");
                    File.WriteAllBytes(path, NotifyWav(d, vol));
                }
                catch (Exception e) { err = e.Message; }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (err != null) { ShowToast(s.Name + ": " + err); return; }
                    if (windows)
                    {
                        try
                        {
                            foreach (var ev in WinNotifyEvents)
                                using (var k = Registry.CurrentUser.CreateSubKey(WinKey(ev)))
                                {
                                    string was = k.GetValue("") as string ?? "";
                                    if (WinOld(ev) == null && !was.StartsWith(NotifyDir(), StringComparison.OrdinalIgnoreCase)) st.NotifyWinOlds.Add(ev + "\t" + was);
                                    k.SetValue("", path);
                                }
                            st.NotifyWinSet = true; KeepWinOriginals();
                        }
                        catch (Exception e) { ShowToast(L.T("تعذّر تغيير صوت إشعارات Windows: ") + e.Message); return; }
                        SaveNow(); ShowToast(L.T("صار «") + s.Name + L.T("» صوت كل إشعارات Windows"));
                    }
                    else
                    {
                        st.NotifyApp = path; Chime.UseFile(path); SaveNow();
                        ShowToast(L.T("صار «") + s.Name + L.T("» صوت إشعارات البرنامج")); Chime.Play("saved");
                    }
                    ShowNotifyReset();
                }));
            });
        }

        // Everything back as it was: the app's own chimes, and Windows' sound as it was before JesseMode changed it
        void ResetNotify()
        {
            if (!RestoreWinNotify(false)) return;
            st.NotifyApp = ""; Chime.UseFile(null); SaveNow();
            foreach (var f in new[] { "notify-app.wav", "notify-windows.wav" }) try { File.Delete(Path.Combine(NotifyDir(), f)); } catch { }
            ShowNotifyReset(); ShowToast(L.T("رجع صوت الإشعارات كما كان"));
        }

        // Windows' own sounds back as they were. Also done by itself when the program locks (the reset button is then out of reach),
        // and by the uninstaller, which reads the originals from HKCU\Software\JesseMode\NotifyOriginal (see Setup.cs)
        bool RestoreWinNotify(bool quiet)
        {
            if (!st.NotifyWinSet) return true;
            try
            {
                foreach (var ev in WinNotifyEvents)
                {
                    string old = WinOld(ev); if (old == null) continue; // never changed by JesseMode: left alone
                    using (var k = Registry.CurrentUser.CreateSubKey(WinKey(ev))) k.SetValue("", old);
                }
            }
            catch (Exception e) { if (!quiet) ShowToast(L.T("تعذّر تغيير صوت إشعارات Windows: ") + e.Message); return false; }
            st.NotifyWinSet = false; st.NotifyWinOlds.Clear();
            try { Registry.CurrentUser.DeleteSubKeyTree(NotifyBackup, false); } catch { }
            try { File.Delete(Path.Combine(NotifyDir(), "notify-windows.wav")); } catch { }
            return true;
        }

        // A copy of the originals the uninstaller can read without the settings file
        const string NotifyBackup = @"Software\JesseMode\NotifyOriginal";
        void KeepWinOriginals()
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(NotifyBackup))
                    foreach (var e in st.NotifyWinOlds) { int t = e.IndexOf('\t'); if (t > 0) k.SetValue(e.Substring(0, t), e.Substring(t + 1)); }
            }
            catch { }
        }

        void WireNotify()
        {
            if (st.NotifyWinSet) KeepWinOriginals(); // the copy the uninstaller reads
            if (st.NotifyApp != "" && File.Exists(st.NotifyApp)) Chime.UseFile(st.NotifyApp); else st.NotifyApp = "";
            F<Button>("BtnNotifyReset").Click += delegate { ResetNotify(); };
            ShowNotifyReset();
        }
        void ShowNotifyReset()
        {
            bool any = st.NotifyApp != "" || st.NotifyWinSet;
            F<Button>("BtnNotifyReset").IsEnabled = any;
            F<TextBlock>("StNotify").Text = !any ? L.T("الإشعارات بأصواتها الأصلية.")
                : st.NotifyApp != "" && st.NotifyWinSet ? L.T("إشعارات البرنامج وإشعارات Windows برياكشن من اختيارك.")
                : st.NotifyApp != "" ? L.T("إشعارات البرنامج برياكشن من اختيارك.") : L.T("إشعارات Windows برياكشن من اختيارك.");
        }

        // Windows plays notification sounds from a sandboxed process (like the files in C:WindowsMedia, which allow it):
        // without read access for «ALL APPLICATION PACKAGES» it cannot open our WAV and the notification stays with its old sound
        static void OpenToWindows(string dir)
        {
            try
            {
                var ds = Directory.GetAccessControl(dir);
                foreach (var sid in new[] { "S-1-15-2-1", "S-1-15-2-2" })
                    ds.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier(sid), System.Security.AccessControl.FileSystemRights.ReadAndExecute,
                        System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
                Directory.SetAccessControl(dir, ds);
            }
            catch { } // the sound is still written; only Windows may not be able to play it
        }

        // 16-bit stereo 48 kHz, at the reaction's own volume, at most 10 seconds
        static byte[] NotifyWav(float[] d, double vol)
        {
            int frames = Math.Min(d.Length / 2, 48000 * 10), n = frames * 2, fade = Math.Min(2400, frames / 4);
            var m = new MemoryStream(); var bw = new BinaryWriter(m);
            bw.Write("RIFF".ToCharArray()); bw.Write(36 + n * 2); bw.Write("WAVEfmt ".ToCharArray()); bw.Write(16); bw.Write((short)1); bw.Write((short)2); bw.Write(48000); bw.Write(48000 * 4); bw.Write((short)4); bw.Write((short)16); bw.Write("data".ToCharArray()); bw.Write(n * 2);
            bool cut = d.Length / 2 > frames;
            for (int i = 0; i < n; i++)
            {
                double g = vol; int f = i / 2; if (cut && frames - f < fade) g *= (frames - f) / (double)fade; // a cut sound fades out instead of clicking
                bw.Write((short)(32000 * Math.Max(-1, Math.Min(1, d[i] * g))));
            }
            return m.ToArray();
        }
    }
}
