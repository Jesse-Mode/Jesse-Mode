using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using JesseMode;
using Microsoft.Win32;

[assembly: AssemblyTitle("Jesse Mode Setup")]
[assembly: AssemblyProduct("Jesse Mode")]
[assembly: AssemblyCompany("Jesse Mode")]
[assembly: AssemblyCopyright("© 2026 Jesse Mode")]
[assembly: AssemblyDescription("Jesse Mode — installer")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

// Per-user installer (no admin rights). The same exe is kept as the uninstaller.
static class Setup
{
    // The version of the program inside this installer (build.ps1 writes it from Program.cs), written like the update window: 1.2, 1.00
    static readonly string Ver = PayloadVer();
    static string PayloadVer()
    {
        try { using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("ver.txt")) { Version v; if (r != null && Version.TryParse(new StreamReader(r).ReadToEnd().Trim(), out v)) return v.Build > 0 ? v.ToString(3) : v.Minor == 0 ? v.Major + ".00" : v.ToString(2); } } catch (Exception) { }
        return "1.00";
    }
    static readonly string Default = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "JesseMode");
    static readonly string Before = Installed();
    static string Dir = Before ?? Default; // the user can choose another folder
    // Where it is installed now, or null. The uninstaller always means its own folder.
    static string Installed()
    {
        string self = Assembly.GetExecutingAssembly().Location; if (string.Equals(Path.GetFileName(self), "uninstall.exe", StringComparison.OrdinalIgnoreCase)) return Path.GetDirectoryName(self);
        var args = Environment.GetCommandLineArgs(); int at = Array.IndexOf(args, "/dir"); // the copy in Temp that the uninstaller started
        if (at > 0 && at + 1 < args.Length && Path.IsPathRooted(args[at + 1]) && File.Exists(Path.Combine(args[at + 1], "uninstall.exe"))) return args[at + 1].TrimEnd('\\');
        using (var k = Registry.CurrentUser.OpenSubKey(Reg)) { string s = k == null ? null : k.GetValue("InstallLocation") as string; try { return string.IsNullOrEmpty(s) || !Path.IsPathRooted(s) || !File.Exists(Path.Combine(s, "JesseMode.exe")) ? null : s; } catch (ArgumentException) { return null; } }
    }
    // The program always gets a folder of its own, so it never mixes with other files
    internal static string Own(string pick) { return string.Equals(Path.GetFileName(pick.TrimEnd('\\')), "JesseMode", StringComparison.OrdinalIgnoreCase) ? pick.TrimEnd('\\') : Path.Combine(pick, "JesseMode"); }
    static string Exe { get { return Path.Combine(Dir, "JesseMode.exe"); } }
    static string Unins { get { return Path.Combine(Dir, "uninstall.exe"); } }
    const string Reg = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\JesseMode";
    static string Desktop { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Jesse Mode.lnk"); } }
    static string StartMenu { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Jesse Mode.lnk"); } }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool SetDefaultDllDirectories(uint flags);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern bool SetDllDirectory(string path);

    [STAThread]
    static int Main(string[] a)
    {
        // The installer usually runs from Downloads: never load a DLL that was dropped next to it
        try { SetDllDirectory(""); SetDefaultDllDirectories(0x800); } catch (Exception) { }
        Stage.Soft = true; // the program's rounded look
        bool silent = a.Contains("/S"), un = a.Contains("/uninstall");
        // A program cannot delete its own file while it runs: the uninstaller hands over to a copy of itself in Temp
        string self = Assembly.GetExecutingAssembly().Location;
        if (un && string.Equals(Path.GetFileName(self), "uninstall.exe", StringComparison.OrdinalIgnoreCase))
            try
            {
                string tmp = Path.Combine(Path.GetTempPath(), "JesseMode-uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe"); File.Copy(self, tmp, true);
                var p = Process.Start(new ProcessStartInfo(tmp, string.Join(" ", a.Where(x => x.StartsWith("/")).ToArray()) + " /dir \"" + Path.GetDirectoryName(self) + "\"") { UseShellExecute = false });
                if (silent) p.WaitForExit(); return 0;
            }
            catch (Exception) { } // if the copy fails, uninstall from here and leave the last file behind
        try
        {
            if (silent) { if (un) { Uninstall(); SelfDelete(); } else Install(true, null); return 0; }
            if (un) { Remove(); return 0; }
            if (a.Contains("/auto") && Before != null) { Update(true); return 0; } // the program asked for this update and has already closed
            if (!un && Before != null && !a.Contains("/full")) Update(false); else Show(un); return 0;
        }
        catch (Exception e) { if (!silent) MessageBox.Show(e.Message, "Jesse Mode"); return 1; }
    }

    static void CloseRunning()
    {
        foreach (var p in Process.GetProcessesByName("JesseMode"))
            try { if (string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase) || (Before != null && string.Equals(p.MainModule.FileName, Path.Combine(Before, "JesseMode.exe"), StringComparison.OrdinalIgnoreCase))) { p.Kill(); p.WaitForExit(4000); } }
            catch (System.ComponentModel.Win32Exception) { } catch (InvalidOperationException) { }
    }

    // Unpacks beside the old program first, so cancelling leaves it as it was. Progress gives false to cancel.
    static void Install(bool desktop, Func<long, long, bool> progress)
    {
        Directory.CreateDirectory(Dir); string fresh = Exe + ".new";
        try
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload")) using (var f = File.Create(fresh))
            {
                var buf = new byte[16384]; int n; long all = s.Length, got = 0;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    f.Write(buf, 0, n); got += n; if (progress == null) continue;
                    if (!progress(got, all)) throw new OperationCanceledException(); Thread.Sleep(10); // slow enough to see, and to cancel
                }
            }
            if (progress != null && !progress(-1, 0)) throw new OperationCanceledException();
            CloseRunning();
            for (int i = 0; ; i++)
                try { File.Copy(fresh, Exe, true); break; }
                catch (IOException) { if (i > 10) throw; Thread.Sleep(300); }
                catch (UnauthorizedAccessException) { if (i > 10) throw; Thread.Sleep(300); }
        }
        finally { try { File.Delete(fresh); } catch (IOException) { } }
        string self = Assembly.GetExecutingAssembly().Location;
        if (!string.Equals(self, Unins, StringComparison.OrdinalIgnoreCase)) File.Copy(self, Unins, true);
        Link(StartMenu); if (desktop) Link(Desktop);
        using (var k = Registry.CurrentUser.CreateSubKey(Reg))
        {
            k.SetValue("DisplayName", "Jesse Mode"); k.SetValue("DisplayVersion", Ver); k.SetValue("Publisher", "Jesse Mode"); k.SetValue("DisplayIcon", Exe); k.SetValue("InstallLocation", Dir);
            k.SetValue("UninstallString", "\"" + Unins + "\" /uninstall"); k.SetValue("QuietUninstallString", "\"" + Unins + "\" /uninstall /S");
            k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024 + 1)); k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
        }
        LeaveOldFolder();
    }

    // Installed somewhere else before: only our own two files are removed there
    static void LeaveOldFolder()
    {
        if (Before == null || string.Equals(Before, Dir, StringComparison.OrdinalIgnoreCase)) return;
        foreach (var n in new[] { "JesseMode.exe", "uninstall.exe" })
            for (int i = 0; i < 10; i++) try { File.Delete(Path.Combine(Before, n)); break; } catch (IOException) { Thread.Sleep(200); } catch (UnauthorizedAccessException) { Thread.Sleep(200); }
        try { Directory.Delete(Before); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (k != null && k.GetValue("JesseMode") != null) k.SetValue("JesseMode", "\"" + Exe + "\" --tray");
        if (File.Exists(Desktop)) Link(Desktop);
    }

    static void Link(string path)
    {
        object sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        Func<object, string, BindingFlags, object[], object> call = (o, n, f, p) => o.GetType().InvokeMember(n, f, null, o, p);
        object l = call(sh, "CreateShortcut", BindingFlags.InvokeMethod, new object[] { path });
        call(l, "TargetPath", BindingFlags.SetProperty, new object[] { Exe }); call(l, "WorkingDirectory", BindingFlags.SetProperty, new object[] { Dir });
        call(l, "Save", BindingFlags.InvokeMethod, new object[0]);
    }

    static void Uninstall()
    {
        CloseRunning();
        foreach (var f in new[] { Desktop, StartMenu }) if (File.Exists(f)) File.Delete(f);
        RemoveVoice(); // the mic effect would otherwise stay on the mic with nothing to feed it
        RestoreNotify();
        if (File.Exists(Exe)) File.Delete(Exe);
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (k != null) k.DeleteValue("JesseMode", false);
        Registry.CurrentUser.DeleteSubKeyTree(Reg, false);
    }
    // «تعيين كإشعار» may have given Windows' notifications a reaction's sound: put back the originals the program kept
    // (HKCU\Software\JesseMode\NotifyOriginal, see Notify.cs), and remove the sound files from Music\JesseMode
    static void RestoreNotify()
    {
        string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), ours = string.IsNullOrEmpty(music) ? null : Path.Combine(music, "JesseMode");
        const string key = @"Software\JesseMode";
        try
        {
            using (var b = Registry.CurrentUser.OpenSubKey(key + @"\NotifyOriginal"))
                if (b != null)
                    foreach (var ev in b.GetValueNames())
                    {
                        if (ev == "" || ev.IndexOfAny(new[] { '\\', '/' }) >= 0) continue;
                        using (var k = Registry.CurrentUser.OpenSubKey(@"AppEvents\Schemes\Apps\.Default\" + ev + @"\.Current", true))
                            if (k != null && ours != null && (k.GetValue("") as string ?? "").StartsWith(ours + "\\", StringComparison.OrdinalIgnoreCase)) k.SetValue("", b.GetValue(ev) as string ?? ""); // only if it is still ours
                    }
            Registry.CurrentUser.DeleteSubKeyTree(key + @"\NotifyOriginal", false); bool empty;
            using (var j = Registry.CurrentUser.OpenSubKey(key)) empty = j != null && j.SubKeyCount == 0 && j.ValueCount == 0;
            if (empty) Registry.CurrentUser.DeleteSubKey(key, false);
        }
        catch (Exception) { }
        if (ours == null) return;
        foreach (var f in new[] { "notify-app.wav", "notify-windows.wav" }) try { File.Delete(Path.Combine(ours, f)); } catch (Exception) { }
        try { if (Directory.Exists(ours) && Directory.GetFileSystemEntries(ours).Length == 0) Directory.Delete(ours); } catch (Exception) { }
    }
    // Jesse Mode's own mic (an audio effect on the real mic, see VoiceFx.cs) is taken off by the program itself, with one Windows prompt
    static void RemoveVoice()
    {
        try
        {
            using (var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Classes\CLSID\{E39461F3-5344-45A7-8CE9-81E953D9DB7A}"))
                if (k == null || !File.Exists(Exe)) return;
            var p = Process.Start(new ProcessStartInfo(Exe, "--voice remove") { Verb = "runas", UseShellExecute = true });
            p.WaitForExit(120000);
        }
        catch (Exception) { } // the user said no to the prompt: the program is still removed
    }
    // this exe is still running: remove it (and the then-empty folder) a moment after it closes
    static void SelfDelete()
    {
        // the uninstaller runs from a copy in Temp (see Main), so the real one can simply be deleted here
        try { File.Delete(Unins); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        try { Directory.Delete(Dir); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // The uninstall window: asks, removes, and says it is done. Settings are kept unless the user ticks the box.
    static void Remove()
    {
        var app = new Application(); var u = new UninstallWindow(Icon()); bool busy = false, gone = false;
        u.W.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e) { if (busy) e.Cancel = true; };
        u.Ask();
        u.Add("إزالة", true, delegate
        {
            bool wipe = u.Wipe.IsChecked == true; busy = true; u.Working();
            new Thread((ThreadStart)delegate
            {
                string err = null; var sw = Stopwatch.StartNew();
                try { Uninstall(); gone = true; if (wipe) Wipe(); } catch (Exception e) { err = e.Message; }
                int left = 1000 - (int)sw.ElapsedMilliseconds; if (left > 0) Thread.Sleep(left); // long enough to see it happen
                u.W.Dispatcher.BeginInvoke(new Action(delegate { busy = false; u.Done(err); u.Add("إغلاق", true, delegate { u.W.Close(); }); }));
            }) { IsBackground = false }.Start();
        });
        u.Add("إلغاء", false, delegate { u.W.Close(); });
        app.Run(u.W);
        if (gone) SelfDelete();
    }
    // Settings, sounds and reactions of this Windows user, and the temporary Moments files. Recordings and pictures are never touched.
    static void Wipe()
    {
        foreach (var d in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JesseMode"), Path.Combine(Path.GetTempPath(), "JesseModeMoments") })
            try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static System.Windows.Media.ImageSource Icon() { using (var ls = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png")) return System.Windows.Media.Imaging.BitmapFrame.Create(ls, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad); }
    // Already installed: the small update window. Same folder, same shortcuts, settings untouched.
    static void Update(bool auto)
    {
        if (auto) foreach (var p in Process.GetProcessesByName("JesseMode")) try { p.WaitForExit(10000); } catch (Exception) { } // give it time to save
        string from; using (var k = Registry.CurrentUser.OpenSubKey(Reg)) from = k == null ? null : k.GetValue("DisplayVersion") as string;
        Version o, n = new Version(Ver); bool known = Version.TryParse(from ?? "", out o), same = known && o == n, older = known && o > n;
        var app = new Application(); var u = new InstallCard("Jesse Mode Update"); u.W.Icon = Icon(); bool busy = false, stop = false;
        u.W.Closing += delegate(object x, System.ComponentModel.CancelEventArgs e) { if (busy) { stop = true; e.Cancel = true; } }; // the X cancels while it works
        string what = known && !same ? "من " + from + " إلى " + Ver + ". إعداداتك وأصواتك تبقى كما هي." : "الإصدار " + Ver + ". إعداداتك وأصواتك تبقى كما هي.";
        Action begin = null, first = delegate
        {
            u.Add(same ? "إعادة التثبيت" : older ? "الرجوع إلى " + Ver : "تحديث الآن", true, delegate { begin(); }); u.Add("لاحقًا", false, delegate { u.W.Close(); });
        };
        begin = delegate
        {
            u.Say("جارٍ تثبيت التحديث", ""); u.Progress(0); busy = true; stop = false; u.Close.ToolTip = "إلغاء";
            Work(false, delegate(long got, long all)
            {
                u.W.Dispatcher.BeginInvoke(new Action(delegate { if (got < 0) { u.Close.IsEnabled = false; u.Note = "نضع الإصدار الجديد في مكانه…"; return; } u.Progress((double)got / all); u.Note = got * 100 / all + "%"; }));
                return !stop;
            }, delegate(Exception err)
            {
                u.W.Dispatcher.BeginInvoke(new Action(delegate
                {
                    busy = false; u.Close.IsEnabled = true; u.Close.ToolTip = "إغلاق";
                    if (err != null) { u.Progress(-1); u.Say(err is OperationCanceledException ? "أُلغي التحديث" : "تعذّر التحديث", err is OperationCanceledException ? "إصدارك الحالي ما زال كما هو." : err.Message); first(); return; }
                    u.Progress(1); u.Say("تم التحديث", "Jesse Mode " + Ver + " جاهز."); u.Add("تشغيل", true, delegate { Process.Start(Exe); u.W.Close(); }); u.Add("إغلاق", false, delegate { u.W.Close(); });
                    if (auto) { Process.Start(Exe); var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) }; t.Tick += delegate { t.Stop(); u.W.Close(); }; t.Start(); }
                }));
            });
        };
        u.Say(same ? "لديك هذا الإصدار بالفعل" : older ? "لديك إصدار أحدث" : "يوجد تحديث لبرنامج Jesse Mode", what); if (auto) { u.W.ContentRendered += delegate { begin(); }; u.W.Closed += delegate { if (Process.GetProcessesByName("JesseMode").Length == 0 && File.Exists(Exe)) Process.Start(Exe); }; } else first(); // never leave the user without the program
        app.Run(u.W);
    }
    static void Work(bool desktop, Func<long, long, bool> progress, Action<Exception> done)
    {
        var t = new Thread((ThreadStart)delegate { Exception err = null; try { Install(desktop, progress); } catch (Exception e) { err = e; } done(err); });
        t.SetApartmentState(ApartmentState.STA); t.Start(); // the shortcut maker needs it
    }

    class Over : System.Windows.Forms.IWin32Window { readonly IntPtr h; public Over(IntPtr x) { h = x; } public IntPtr Handle { get { return h; } } }
    // The first installation: the same small card as the update, with the folder and the desktop shortcut to choose first
    static void Show(bool un)
    {
        var app = new Application(); var s = new InstallCard("Jesse Mode Setup"); bool busy = false, stop = false;
        s.W.Icon = Icon();
        s.W.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e) { if (busy) { stop = true; e.Cancel = true; } }; // the X cancels while it installs
        var dim = (Brush)new BrushConverter().ConvertFromString("#A9B0B3");
        var where = new TextBlock { Text = Dir, Foreground = Brushes.White, FontSize = 12.5, MaxWidth = 190, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, ToolTip = Dir, Margin = new Thickness(6, 0, 4, 0) };
        var place = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.RightToLeft, HorizontalAlignment = HorizontalAlignment.Left };
        place.Children.Add(new TextBlock { Text = "المكان:", Foreground = dim, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center }); place.Children.Add(where);
        var change = Stage.Link(FlowDirection.RightToLeft, place, "تغيير", delegate
        {
            using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "اختر مكان تثبيت Jesse Mode", SelectedPath = Directory.Exists(Dir) ? Dir : Path.GetDirectoryName(Dir) })
                if (d.ShowDialog(new Over(new System.Windows.Interop.WindowInteropHelper(s.W).Handle)) == System.Windows.Forms.DialogResult.OK) { Dir = Own(d.SelectedPath); where.Text = Dir; where.ToolTip = Dir; }
        });
        change.Padding = new Thickness(6, 2, 6, 2); ((TextBlock)change.Content).FontSize = 12.5;
        var ck = new CheckBox { Content = new TextBlock { Text = "اختصار على سطح المكتب", Foreground = Brushes.White, FontSize = 12.5 }, IsChecked = true, FlowDirection = FlowDirection.RightToLeft, HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), Cursor = System.Windows.Input.Cursors.Hand };
        s.Extra.Children.Add(place); s.Extra.Children.Add(ck); s.Extra.Visibility = Visibility.Visible;
        Action first = null, begin = null;
        begin = delegate
        {
            bool desk = ck.IsChecked == true; s.Extra.Visibility = Visibility.Collapsed; s.Say("جارٍ تثبيت Jesse Mode", ""); s.Progress(0); busy = true; stop = false; s.Close.ToolTip = "إلغاء";
            Work(desk, delegate(long got, long all)
                    {
                        s.W.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (got < 0) { s.Close.IsEnabled = false; s.Note = "نضع البرنامج في مكانه…"; return; }
                            s.Progress((double)got / all); s.Note = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}%  ‎{1:0.0}/{2:0.0} MB", got * 100 / all, got / 1048576.0, all / 1048576.0);
                        }));
                        return !stop;
                    }, delegate(Exception err)
            {
                s.W.Dispatcher.BeginInvoke(new Action(delegate
                {
                    busy = false; s.Close.IsEnabled = true; s.Close.ToolTip = "إغلاق";
                    if (err != null) { s.Progress(-1); s.Extra.Visibility = Visibility.Visible; s.Say(err is OperationCanceledException ? "أُلغي التثبيت" : "تعذّر التثبيت", err is OperationCanceledException ? "لم يتغير شيء في جهازك." : err is UnauthorizedAccessException ? "لا يمكن الكتابة في هذا المجلد. اختر مكانًا آخر." : err.Message); first(); return; }
                    s.Progress(1); s.Say("تم تثبيت Jesse Mode", "البرنامج جاهز."); s.Add("تشغيل", true, delegate { Process.Start(Exe); s.W.Close(); }); s.Add("إغلاق", false, delegate { s.W.Close(); });
                }));
            });
        };
        first = delegate { s.Add("تثبيت", true, delegate { begin(); }); s.Add("إلغاء", false, delegate { s.W.Close(); }); };
        s.Say("تثبيت Jesse Mode", ""); first(); app.Run(s.W);
    }
}
