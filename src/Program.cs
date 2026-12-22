using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

[assembly: AssemblyTitle("Jesse Mode")]
[assembly: AssemblyProduct("Jesse Mode")]
[assembly: AssemblyCompany("Jesse Mode")]
[assembly: AssemblyCopyright("© 2026 Jesse Mode")]
[assembly: AssemblyDescription("Jesse Mode — voice changer, soundboard and mixer")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace JesseMode
{
    static class Program
    {
        static EventWaitHandle showEvt, quitEvt;
        public static bool TourArg;
        [STAThread]
        public static void Main(string[] args)
        {
            // the elevated copy that sets JesseMode's own mic up: no window, and not the single running instance
            if (args.Length == 2 && args[0] == "--voice") { Environment.Exit(VoiceFx.Main(args[1])); return; }
            TourArg = args.Contains("--tour"); // shows the first-run tour now (to check it by hand)
            bool first; var mutex = new Mutex(true, "JesseMode.Single", out first);
            if (!first && args.Contains("--restart")) try { first = mutex.WaitOne(8000); } catch (AbandonedMutexException) { first = true; }
            showEvt = new EventWaitHandle(false, EventResetMode.AutoReset, "JesseMode.Show");
            quitEvt = new EventWaitHandle(false, EventResetMode.AutoReset, "JesseMode.Quit");
            // "Quit completely" from the taskbar menu: this copy only tells the running one to close, and never opens anything itself
            if (args.Contains("--quit")) { if (!first) quitEvt.Set(); return; }
            if (!first) { AllowSetForegroundWindow(-1); showEvt.Set(); return; }
            StartJitProfile(); Perf.Start(); Perf.Mark("Main reached");
            System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Hover.Install(); // a short move on every button the mouse reaches
            app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e) { Log(e.Exception); e.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Log(e.ExceptionObject as Exception); };
            MainUi ui = null; Splash splash = null; Login login = null;
            try
            {
                var set = Settings.Load(); L.Lang = set.Lang;
                // the right shapes of Chinese, Japanese and Korean letters
                try { FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(L.Lang))); } catch (Exception) { }
                bool fresh = !set.FirstRunDone && !args.Contains("--tray") && !args.Contains("--restart") && !new Account().SignedIn;
                if (set.SoftDraw) RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; // drawing on the processor saves about 180 MB, but pages stutter when they change
                splash = args.Contains("--tray") || args.Contains("--restart") ? null : Splash.Start();
                app.Resources = Pal.Theme(Pal.IsDark(set.Theme));
                bool tray = args.Contains("--tray");
                bool ask = !Policy.Agreed(set); // nothing of the program starts before the policies are agreed to: not even the microphone
                if (fresh || ask)
                {
                    login = new Login(set, fresh, delegate(Settings n)
                    {
                        try { L.Lang = n.Lang; ui = new MainUi(n); ui.ShowWindow(); }
                        catch (Exception e) { Log(e); MessageBox.Show(L.T("تعذّر تشغيل JesseMode:\n") + e.Message, L.Name); app.Shutdown(); }
                    });
                }
                else ui = new MainUi(set);
                if (splash != null) splash.Finish(app.Dispatcher, delegate { if (login != null) login.Show(); else ui.ShowWindow(); Perf.Mark("window shown"); });
                else if (login != null) login.Show();
                else if (!tray) { ui.ShowWindow(); Perf.Mark("window shown"); }
            }
            catch (Exception e) { Log(e); if (splash != null) splash.Close(0); MessageBox.Show(L.T("تعذّر تشغيل JesseMode:\n") + e.Message, L.Name); return; }
            ThreadPool.RegisterWaitForSingleObject(showEvt, delegate { app.Dispatcher.BeginInvoke(new Action(delegate { if (ui != null) ui.ShowWindow(); else if (login != null) login.Front(); })); }, null, -1, false);
            ThreadPool.RegisterWaitForSingleObject(quitEvt, delegate { app.Dispatcher.BeginInvoke(new Action(delegate { if (ui != null) ui.QuitNow(); else app.Shutdown(); })); }, null, -1, false);
            app.SessionEnding += delegate { if (ui != null) ui.Shutdown(); };
            app.Run();
            GC.KeepAlive(mutex);
        }
        // Remembers which methods startup needs and compiles them on another core next time
        static void StartJitProfile()
        {
            try { Directory.CreateDirectory(Settings.Dir); System.Runtime.ProfileOptimization.SetProfileRoot(Settings.Dir); System.Runtime.ProfileOptimization.StartProfile("startup.jit"); } catch (Exception) { }
        }
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        public static object LoadXaml(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) return XamlReader.Load(s);
        }
        // True for the Microsoft Store version: it runs as a package, updates come from the Store, and start-up is set by Windows
        public static readonly bool Packaged = InPackage();
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetCurrentPackageFullName(ref int length, System.Text.StringBuilder name);
        static bool InPackage() { try { int n = 0; return GetCurrentPackageFullName(ref n, null) != 15700; } catch (Exception) { return false; } } // 15700: no package

        public static void Log(Exception e)
        {
            try { Directory.CreateDirectory(Settings.Dir); File.AppendAllText(Path.Combine(Settings.Dir, "error.log"), DateTime.Now + " " + e + "\r\n\r\n"); } catch (Exception) { }
        }
    }
}
