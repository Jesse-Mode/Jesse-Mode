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
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace JesseMode
{
    partial class MainUi
    {
        readonly Window w; readonly Settings st; readonly Engine eng = new Engine();
        readonly List<Voice> voices = new List<Voice>(); readonly List<Sound> sounds = new List<Sound>();
        readonly SoundCache cache = new SoundCache();
        readonly Dictionary<string, Button> voiceCards = new Dictionary<string, Button>(), soundCards = new Dictionary<string, Button>();
        readonly Dictionary<int, string> hotIds = new Dictionary<int, string>(); readonly HashSet<string> hotFailed = new HashSet<string>();
        readonly DispatcherTimer meter = new DispatcherTimer(), slow = new DispatcherTimer(), toastT = new DispatcherTimer(), saveT = new DispatcherTimer();
        WF.NotifyIcon tray; IntPtr hwnd; string cat; bool loading, exiting; Action<Hotkey> capture; HashSet<string> lastPlaying = new HashSet<string>();

        T F<T>(string n) where T : class { return (T)w.FindName(n); }
        Brush B(string k) { return (Brush)Application.Current.Resources[k]; }
        Style S(string k) { return (Style)Application.Current.Resources[k]; }

        public MainUi(Settings s)
        {
            st = s; cat = Library.Cats.Contains(st.VoiceCat) ? st.VoiceCat : Library.Cats[0];
            w = (Window)Program.LoadXaml("Main.xaml"); L.Walk(w); F<Border>("Root").FlowDirection = Dir;
            Click.Enabled = st.ClickSound; Click.Volume(st.ClickVol); Click.Hook(); RestorePlace();
            using (var ic = Assembly.GetExecutingAssembly().GetManifestResourceStream("JesseMode.ico"))
                w.Icon = BitmapFrame.Create(ic, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            F<Image>("Logo").Source = Vinyl.Logo = NoTile((BitmapSource)Splash.Img("logo.png")); // only the J: the tile would be a white box in the dark look
            AutoStart(); BuildLists();
            Pro.Log = Program.Log; Pro.Load(); // before the voices: an agent voice stays on only with Pro
            WireWindow(); WireQuit(); BuildJumpList(); NavArt(); WireBar(); WireVoices(); WireSounds(); WireSettings(); WireSupport(); BuildMixer(); WireAccount(); BuildTray(); BuildCapture(); BuildMix(); BuildPageHelp();
            RefreshVoices(); RefreshSounds();

            eng.MicId = st.MicId; eng.OutId = st.OutId; eng.MonId = st.MonId;
            if (!st.FirstRunDone) { eng.OutId = st.OutId = GuessOutput(); eng.MicId = st.MicId = GuessMic(); }
            else if (!OutIsVirtual()) { eng.OutId = st.OutId = GuessOutput(); SaveNow(); }
            st.WantVirtualMic = false; // the old automatic VB-CABLE setup: JesseMode has its own mic now
            bool wasHearing = st.HearMyself; GuardEcho();
            eng.Muted = st.Muted; ApplyLevels(); ApplyVoice();
            AudioStream.RawMic = !st.WinMicFx || (st.OutId == Engine.Voice && voiceReady); eng.StartAll(); // JesseMode's own mic needs the raw mic, or our voice would come back to us
            FillDevices();

            Fx.Blink(F<System.Windows.Shapes.Ellipse>("LiveDot"));
            hwnd = new WindowInteropHelper(w).EnsureHandle(); int round = 2; try { DwmSetWindowAttribute(hwnd, 33, ref round, 4); } catch (Exception) { } // Windows 11: rounded window corners
            HwndSource.FromHwnd(hwnd).AddHook(Hook);
            RegisterHotkeys(); StartCapture();
            meter.Interval = TimeSpan.FromMilliseconds(33); meter.Tick += delegate { MeterTick(); MixTick(); int ms = Seen ? 33 : 500; if (meter.Interval.Milliseconds != ms) meter.Interval = TimeSpan.FromMilliseconds(ms); }; meter.Start();
            DependencyPropertyChangedEventHandler wake = delegate { if (Seen) meter.Interval = TimeSpan.FromMilliseconds(33); }; w.IsVisibleChanged += wake; w.StateChanged += delegate { wake(null, new DependencyPropertyChangedEventArgs()); };
            slow.Interval = TimeSpan.FromSeconds(3); slow.Tick += delegate { eng.CheckDefaults(); RetryHotkeys(); bool h = st.HearMyself; GuardEcho(); if (h && !st.HearMyself) { UpdateBar(); ShowToast(L.T("أوقفت «اسمع نفسي» لأن الصوت صار يخرج من سماعات خارجية.")); } if (w.IsVisible) { CheckLoop(); CheckNewMic(); } }; slow.Start();
            mixer.Start(); StartSync(); StartUpdates(); StartPro();
            // Without Pro the subscription window shows once at every start: first at the first start, otherwise after the announcement
            bool nag = Pro.Ready && !Pro.On;
            Action setup = delegate { FirstRun(); st.FirstRunDone = st.MicOffered = true; SaveNow(); tourPending = true; }; // the tour follows the welcome (see CloseOverlay) // shown once only, even if closed early
            if (!st.FirstRunDone) { if (nag) AskStart(5000, delegate { if (!st.NoOffer) ProOffer(null); WhenFree(setup); }); else setup(); return; } // no announcement at the first start
            if (!st.MicOffered) OfferMic();
            else if (wasHearing && !st.HearMyself) ShowToast(L.T("أوقفت «اسمع نفسي» لأن صوت السماعات يرجع إلى المايك ويسبب صدى."));
            else if (hotFailed.Count > 0) ShowToast(L.T("بعض الاختصارات يستخدمها برنامج آخر. راجع الاختصارات في الإعدادات."));
            ShowAnnouncement(delegate { if (nag && !st.NoOffer) WhenFree(delegate { if (!Pro.On) ProOffer(null); }); });
        }

        void AutoStart()
        {
            if (Assembly.GetEntryAssembly() != Assembly.GetExecutingAssembly()) return; // a test loaded us
            if (st.StartVer < 1) { st.StartVer = 1; st.StartWithWindows = true; Dirty(); }
            if (st.StartWithWindows) SetStartup(true);
        }

        // ---------- data ----------
        void BuildLists()
        {
            voices.Clear();
            foreach (var v in Library.Voices())
            {
                var t = st.Tweaks.FirstOrDefault(x => x.Id == v.Id); if (t != null) v.P = (double[])t.P.Clone();
                voices.Add(v);
            }
            voices.AddRange(st.CustomVoices);
            foreach (var v in st.CustomVoices) if (string.IsNullOrEmpty(v.Img)) { var like = voices.FirstOrDefault(x => x.Icon == v.Icon); v.Img = like == null ? "natural" : like.Img; }
            if (!voices.Any(v => v.Id == st.CurrentVoice)) st.CurrentVoice = "deep";
            LoadSounds();
        }
        void LoadSounds()
        {
            sounds.Clear();
            foreach (var x in Library.SoundsFor(st)) { var t = st.SoundTweaks.FirstOrDefault(y => y.Id == x.Id); if (t != null) { x.Vol = t.Vol; x.TrimA = t.TrimA; x.TrimB = t.TrimB; if (!string.IsNullOrWhiteSpace(t.Name)) x.Name = t.Name; } sounds.Add(x); }
            sounds.AddRange(st.UserSounds); OrderSounds();
        }
        Voice Cur { get { return voices.First(v => v.Id == st.CurrentVoice); } }
        void Dirty() { saveT.Stop(); saveT.Start(); }
        void SaveNow() { saveT.Stop(); try { st.Save(); QueueSync(); } catch (Exception e) { Program.Log(e); ShowToast(L.T("تعذّر حفظ الإعدادات: ") + e.Message); } }

        // Skip virtual microphones (other voice changers, cables): they would give an echo loop or silence
        static bool Virtual(string n) { n = (n ?? "").ToUpperInvariant(); return n.Contains("VOICEMOD") || n.Contains("CABLE") || n.Contains("VB-AUDIO") || n.Contains("VOICEMEETER") || n.StartsWith("JESSE MODE") || n.StartsWith("JESSEMODE"); }
        static string GuessMic()
        {
            var l = Devices.List(Devices.Capture); string def = Devices.ResolveId("", Devices.Capture);
            var d = l.FirstOrDefault(x => x.Id == def); if (d == null || !Virtual(d.Name)) return "";
            var real = l.FirstOrDefault(x => !Virtual(x.Name) && x.Name.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) < 0) ?? l.FirstOrDefault(x => !Virtual(x.Name));
            return real == null ? "" : real.Id;
        }
        // Hearing yourself through loudspeakers feeds the changed voice back into the mic: a garbled echo after every word
        bool EchoRisk()
        {
            string id = Devices.ResolveId(st.MonId, Devices.Render);
            return id != st.HeadphoneId && Devices.IsSpeaker(id);
        }
        void GuardEcho()
        {
            bool risk = EchoRisk(); eng.OpenSpeakers = risk;
            if (!risk || !st.HearMyself) return;
            st.HearMyself = false; ApplyLevels(); SaveNow();
        }
        void AskHeadphones()
        {
            if (!w.IsVisible || w.WindowState == WindowState.Minimized) { tray.ShowBalloonTip(3000, L.Name, L.T("«اسمع نفسي» يحتاج سماعة رأس. افتح البرنامج لتفعيله."), WF.ToolTipIcon.None); return; }
            var p = OpenOverlay(L.T("هل تلبس سماعة رأس؟"));
            p.Children.Add(new TextBlock { Style = S("Sub"), FontSize = 14, Margin = new Thickness(0, 0, 0, 18), Text = L.T("الصوت يخرج الآن من سماعات خارجية. إذا شغّلت «اسمع نفسي» فسيلتقطه المايك مرة أخرى، ويظهر صدى مشوّش بعد كل كلمة.\n\nلتسمع صوتك بلا صدى، البس سماعة رأس أو استخدم زر «جرّب صوتك».") });
            Buttons(p, L.T("ألبس سماعة رأس"), delegate { CloseOverlay(); st.HeadphoneId = Devices.ResolveId(st.MonId, Devices.Render); eng.OpenSpeakers = false; st.HearMyself = true; ApplyLevels(); UpdateBar(); SaveNow(); }, L.T("إلغاء"), CloseOverlay);
        }
        bool loopRisk;
        void CheckLoop()
        {
            string mid = Devices.ResolveId(st.MicId, 1), oid = st.OutId == "none" ? "none" : Devices.ResolveId(st.OutId, 0);
            var m = Devices.List(1).FirstOrDefault(x => x.Id == mid); var o = Devices.List(0).FirstOrDefault(x => x.Id == oid);
            loopRisk = m != null && o != null && Virtual(m.Name) && Virtual(o.Name);
        }
        // The changed voice may only go into a virtual mic: sent to real headphones or speakers, you would hear yourself all the time
        bool OutIsVirtual()
        {
            if (st.OutId == "none" || st.OutId == Engine.Voice) return true;
            if (string.IsNullOrEmpty(st.OutId)) return false; // the Windows default: your own speakers
            var d = Devices.List(Devices.Render).FirstOrDefault(x => x.Id == st.OutId);
            return d == null || Virtual(d.Name); // a device that is away now is left alone
        }
        // JesseMode's own mic; an older VB-CABLE setup keeps working until the own mic is set up
        static string GuessOutput()
        {
            if (VoiceFx.Installed) return Engine.Voice;
            var cab = Devices.FindCable(Devices.Render); if (cab != null) return cab.Id; // the 2-channel cable, not the 16-channel one
            return Engine.Voice;
        }

        // ---------- window ----------
        void WireWindow()
        {
            saveT.Interval = TimeSpan.FromMilliseconds(700); saveT.Tick += delegate { SaveNow(); };
            toastT.Interval = TimeSpan.FromSeconds(3.5); toastT.Tick += delegate { toastT.Stop(); F<Border>("Toast").Visibility = Visibility.Collapsed; };
            F<Button>("BtnMin").Click += delegate { SystemCommands.MinimizeWindow(w); };
            F<Button>("BtnMax").Click += delegate { if (w.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(w); else SystemCommands.MaximizeWindow(w); };
            F<Button>("BtnClose").Click += delegate { w.Close(); };
            w.StateChanged += delegate { F<Border>("Root").Margin = new Thickness(w.WindowState == WindowState.Maximized ? 7 : 0); };
            w.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e)
            {
                if (exiting) return;
                e.Cancel = true;
                if (st.CloseToTray)
                {
                    EndCapture(); SinkToTray();
                }
                else Shutdown();
        };
            sinkT.Tick += delegate { sinkT.Stop(); if (w.WindowState == WindowState.Minimized) w.Hide(); };
            foreach (var p in Pages)
            {
                string name = p;
                F<RadioButton>("Nav" + p).Checked += delegate
                {
                    ShowPage(name);
            };
            }
            w.PreviewKeyDown += OnKey; w.PreviewKeyUp += OnKeyUp;
            w.Deactivated += delegate { EndCapture(); };
            w.Drop += delegate(object o, DragEventArgs e)
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) { F<RadioButton>("NavSounds").IsChecked = true; if (files.Length == 1) SoundDialog(null, files[0]); else Import(files); }
        };
        }

        // The window goes down to the taskbar first, then disappears from it, so it never just blinks away
        readonly DispatcherTimer sinkT = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        void SinkToTray()
        {
            if (!SystemParameters.MinimizeAnimation) { w.Hide(); return; }
            SystemCommands.MinimizeWindow(w); sinkT.Start();
        }
        public void ShowWindow()
        {
            sinkT.Stop();
            if (w.IsVisible) { if (w.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(w); w.Activate(); return; }
            w.Show(); w.Dispatcher.BeginInvoke(new Action(TitleIcons), DispatcherPriority.Loaded);
            if (Program.TourArg) { Program.TourArg = false; w.Dispatcher.BeginInvoke(new Action(StartTour), DispatcherPriority.ApplicationIdle); }
            if (w.WindowState != WindowState.Minimized) { w.Activate(); ArriveOnPage(); return; }
            // hidden while minimized: restore from the taskbar, with its size (also when it was maximized)
            w.Dispatcher.BeginInvoke(new Action(delegate { SystemCommands.RestoreWindow(w); w.Activate(); }), DispatcherPriority.Background);
        }

        public void Shutdown()
        {
            if (exiting) return;
            if (MixAskExit()) return; // a One Sound mix that was not saved: ask first
            exiting = true;
            projSave.Stop(); ProjSaveNow(); // the open One Sound project, with its last change
            KeepPlace(); SaveNow(); foreach (var id in hotIds.Keys) UnregisterHotKey(hwnd, id);
            tray.Visible = false; tray.Dispose(); meter.Stop(); slow.Stop(); StopCapture(); mixer.Dispose(); acc.Cancel(); eng.Dispose(); Perf.Stop(); w.Close(); Application.Current.Shutdown();
            // Safety net: if some audio or capture thread still keeps the process alive, end it, so nothing is left in the background
            new Thread(delegate() { Thread.Sleep(3000); Environment.Exit(0); }) { IsBackground = true }.Start();
        }

        // "Quit completely" (the button by the logo, the taskbar menu, a second copy started with --quit): never to the tray.
        // If a One Sound mix is unsaved the question is on screen, so the window must be visible to be answered.
        public void QuitNow()
        {
            Shutdown();
            if (!exiting) ShowWindow();
        }

        // The button beside the logo: shown while the mouse is on the logo or on the button, and it slides out and back
        readonly DispatcherTimer quitHide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
        bool quitOut; double quitW;
        void WireQuit()
        {
            var logo = F<Image>("Logo"); var clip = F<Border>("QuitClip"); var btn = F<Button>("BtnQuit");
            MouseEventHandler on = delegate { quitHide.Stop(); QuitSlide(true); };
            MouseEventHandler off = delegate { quitHide.Stop(); quitHide.Start(); }; // a short wait, so the mouse can travel from the logo to the button
            logo.MouseEnter += on; logo.MouseLeave += off; clip.MouseEnter += on; clip.MouseLeave += off;
            quitHide.Tick += delegate { quitHide.Stop(); QuitSlide(false); };
            w.Deactivated += delegate { quitHide.Stop(); QuitSlide(false); };
            btn.Click += delegate { QuitNow(); };
        }
        void QuitSlide(bool open)
        {
            if (open == quitOut) return; quitOut = open;
            var clip = F<Border>("QuitClip"); var btn = F<Button>("BtnQuit");
            if (open) { btn.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); quitW = Math.Ceiling(btn.DesiredSize.Width); btn.Width = quitW; clip.Visibility = Visibility.Visible; }
            double to = open ? quitW : 0;
            if (!SystemParameters.ClientAreaAnimation) { clip.BeginAnimation(FrameworkElement.WidthProperty, null); clip.BeginAnimation(UIElement.OpacityProperty, null); clip.Width = to; clip.Opacity = open ? 1 : 0; if (!open) clip.Visibility = Visibility.Collapsed; return; }
            var wa = new DoubleAnimation(to, TimeSpan.FromMilliseconds(open ? 280 : 180)) { EasingFunction = open ? (IEasingFunction)new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseIn } };
            var oa = new DoubleAnimation(open ? 1 : 0, TimeSpan.FromMilliseconds(open ? 200 : 140));
            if (!open) wa.Completed += delegate { if (!quitOut) clip.Visibility = Visibility.Collapsed; };
            clip.BeginAnimation(FrameworkElement.WidthProperty, wa); clip.BeginAnimation(UIElement.OpacityProperty, oa);
        }

        // Right-click on the taskbar icon: a "Quit completely" entry. It starts the program with --quit, which tells the running copy to close (Program.cs)
        void BuildJumpList()
        {
            try
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                var jl = new System.Windows.Shell.JumpList { ShowRecentCategory = false, ShowFrequentCategory = false };
                jl.JumpItems.Add(new System.Windows.Shell.JumpTask { Title = L.T("إغلاق نهائي"), Description = L.T("إغلاق البرنامج نهائيًا، حتى من الخلفية"), ApplicationPath = exe, Arguments = "--quit", IconResourcePath = exe, IconResourceIndex = 0 });
                System.Windows.Shell.JumpList.SetJumpList(Application.Current, jl); jl.Apply();
            }
            catch (Exception e) { Program.Log(e); }
        }

        void BuildTray()
        {
            tray = new WF.NotifyIcon { Text = L.Name, Visible = true };
            using (var ic = Assembly.GetExecutingAssembly().GetManifestResourceStream("JesseMode.ico")) tray.Icon = new System.Drawing.Icon(ic);
            tray.MouseClick += delegate(object o, WF.MouseEventArgs e) { if (e.Button == WF.MouseButtons.Left) ShowWindow(); };
            var m = new WF.ContextMenuStrip { RightToLeft = L.En ? WF.RightToLeft.No : WF.RightToLeft.Yes };
            m.Items.Add(L.T("فتح JesseMode"), null, delegate { ShowWindow(); });
            m.Items.Add(L.T("تبديل الصوت"), null, delegate { Act("act:toggle"); });
            m.Items.Add(L.T("إغلاق نهائي"), null, delegate { QuitNow(); });
            tray.ContextMenuStrip = m;
        }

        void ShowToast(string s) { F<TextBlock>("ToastText").Text = s; F<Border>("Toast").Visibility = Visibility.Visible; toastT.Stop(); toastT.Start(); }

        // ---------- actions ----------
        void Act(string a)
        {
            if (CapAct(a) || HearAct(a)) { }
            else if (a == "act:toggle") { st.VoiceOn = !st.VoiceOn; ApplyVoice(); Dirty(); }
            else if (a == "act:mute") { eng.Muted = st.Muted = !eng.Muted; Chime.Play(eng.Muted ? "mic-off" : "mic-on"); UpdateBar(); Dirty(); }
            else if (a == "act:monitor" && !st.HearMyself && EchoRisk()) AskHeadphones();
            else if (a == "act:monitor") { st.HearMyself = !st.HearMyself; ApplyLevels(); UpdateBar(); Dirty(); }
            else if (a == "act:noise") { st.NoiseOn = !st.NoiseOn; ApplyLevels(); NoiseFace(); Dirty(); }
            else if (a == "act:wheel") WheelDown();
            else if (a == "act:stop") eng.StopSounds();
            else if (a == "act:next") Step(1);
            else if (a == "act:prev") Step(-1);
            else if (a.StartsWith("voice:"))
            {
                string id = a.Substring(6);
                if (voices.Any(v => v.Id == id))
                {
                    if (st.VoiceOn && st.CurrentVoice == id) { st.VoiceOn = false; ApplyVoice(); Dirty(); } // press again = back to normal
                    else Select(id);
                }
            }
            else if (a.StartsWith("sound:")) { var s = sounds.FirstOrDefault(x => x.Id == a.Substring(6)); if (s != null) PlaySound(s); }
        }
        void Step(int d) { int i = voices.FindIndex(v => v.Id == st.CurrentVoice); Select(voices[((i + d) % voices.Count + voices.Count) % voices.Count].Id); }
        void Select(string id) { st.CurrentVoice = id; st.VoiceOn = true; ApplyVoice(); Dirty(); }
        void ApplyVoice()
        {
            SendVoice(); eng.VoiceOn = st.VoiceOn;
            string hk = st.VoiceOn ? Cur.Id : ""; if (hk != heroKey) { heroKey = hk; F<Disc>("HeroTile").Source = Pics.BuiltIn(st.VoiceOn ? Cur.Img : "natural"); Fx.Pop(F<FrameworkElement>("HeroTile"), 0.55); }
            UpdateBar(); MarkVoices(); BuildEditor();
        }
        string heroKey;
        void SendVoice() { eng.SetVoice(Prm.Scale(Cur.P, st.Strength / 100)); }
        void TryVoice()
        {
            if (eng.Testing) { eng.CancelTest(); return; }
            eng.StopSound("__test");
            if (eng.Muted) { ShowToast(L.T("المايك مكتوم. ألغِ الكتم أولًا.")); return; }
            if (eng.MicStatus != null) { ShowToast(eng.MicStatus); return; }
            eng.StartTest(4);
        }
        void TryTick(HashSet<string> playing)
        {
            var b = F<Button>("BtnTry"); string t = L.T("جرّب صوتك");
            if (eng.TestDone) { float pk = eng.TakeTest("__test"); if (pk <= 0.004f) ShowToast(L.T("لم أسمع صوتًا. تأكد من المايك المختار في الإعدادات.")); }
            else if (eng.Testing) t = L.T("تكلّم الآن… ") + Math.Ceiling(eng.TestLeft);
            else if (playing.Contains("__test")) t = L.T("هكذا يسمعك أصحابك");
            if ((string)b.Content != t) b.Content = t;
        }
        void ApplyLevels()
        {
            eng.AutoGain = st.AutoGain; eng.Eco = st.Eco;
            eng.HearMyself = st.HearMyself; eng.HearSounds = st.HearSounds; eng.SendSounds = st.SendSounds;
            eng.MicGain = (float)(st.MicGain / 100 * st.MicVol / 100); eng.MonVol = (float)(st.MonVol / 100); eng.SoundVol = (float)(st.SoundVol / 100); eng.NoiseOn = st.NoiseOn; eng.NoiseVol = (float)(st.NoiseVol / 100); eng.Fx.Set(st.Mic);
        }

        void WireBar()
        {
            F<Button>("BarPower").Click += delegate { Act("act:toggle"); }; F<Button>("BarHear").Click += delegate { Act("act:monitor"); };
            F<Button>("BarMute").Click += delegate { Act("act:mute"); }; F<Button>("BarStop").Click += delegate { Act("act:stop"); };
            F<Button>("BtnTry").Click += delegate { TryVoice(); };
        }
        void Lit(Button b, bool on) { b.Background = B(on ? "Red" : "Card"); b.BorderBrush = B(on ? "Red" : "Line"); b.Foreground = B(on ? "OnRed" : "Text"); }
        void LitCard(Button b, bool on) { ((Disc)CardBody(b).Children[0]).On = on; }
        // A card is a StackPanel; a Pro-locked card wraps that StackPanel in a Grid (LockCard)
        static StackPanel CardBody(Button b) { var sp = b.Content as StackPanel; if (sp != null) return sp; var g = b.Content as Grid; return g == null ? null : g.Children.OfType<StackPanel>().FirstOrDefault(); }
        void UpdateBar()
        {
            F<TextBlock>("BarVoice").Text = st.VoiceOn ? Cur.Name : L.T("صوتي");
            F<TextBlock>("HeroName").Text = F<TextBlock>("BarVoice").Text; F<TextBlock>("HeroHint").Text = eng.Muted ? L.T("المايك مكتوم") : (st.VoiceOn ? L.T("تكلّم وشاهد صوتك يتحرك هنا") : L.T("اختر صوتًا من القائمة ليتغير صوتك")); F<Wave>("HeroWave").Alive = st.VoiceOn && !eng.Muted;
            F<TextBlock>("BarState").Text = eng.Muted ? L.T("المايك مكتوم") : (st.VoiceOn ? L.T("تغيير الصوت يعمل") : L.T("تغيير الصوت متوقف"));
            F<Cut>("Live").Visibility = st.VoiceOn && !eng.Muted ? Visibility.Visible : Visibility.Collapsed; Lit(F<Button>("BarPower"), st.VoiceOn); Lit(F<Button>("BarHear"), st.HearMyself); Lit(F<Button>("BarMute"), eng.Muted);
            MixBar(); if (bubble != null && bubble.Visible) bubble.Refresh(); F<Button>("BarMute").Content = eng.Muted ? "" : ""; F<Button>("BarMute").ToolTip = eng.Muted ? L.T("إلغاء الكتم") : L.T("كتم المايك");
        }
        static double Db(float v) { return v < 0.001f ? 0 : Math.Min(1, 1 + 20 * Math.Log10(v) / 60); }
        double pulse;
        // Can the user see the main window?
        bool Seen { get { return w.IsVisible && w.WindowState != WindowState.Minimized && !Covered(); } }
        // Another app full-screen in front, on the screen this window is on (a game): nothing of ours can be seen.
        // Asked many times a second, so the answer is kept for half a second.
        int coveredAt; bool coveredWas; static readonly uint myPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        bool Covered()
        {
            int t = Environment.TickCount; if (unchecked(t - coveredAt) < 500 && coveredAt != 0) return coveredWas; coveredAt = t == 0 ? 1 : t;
            coveredWas = false;
            try
            {
                IntPtr fg = GetForegroundWindow(); if (fg == IntPtr.Zero || fg == hwnd) return false;
                uint pid; GetWindowThreadProcessId(fg, out pid); if (pid == myPid) return false;
                var cls = new System.Text.StringBuilder(64); GetClassName(fg, cls, 64); string c = cls.ToString(); if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false; // the desktop is not a game
                IntPtr mon = MonitorFromWindow(fg, 2); if (mon != MonitorFromWindow(hwnd, 2)) return false;
                var mi = new MonInfo { Size = 40 }; RectI r; if (!GetMonitorInfo(mon, ref mi) || !GetWindowRect(fg, out r)) return false;
                coveredWas = r.L <= mi.L && r.T <= mi.T && r.R >= mi.R && r.B >= mi.B;
            }
            catch (Exception) { coveredWas = false; }
            return coveredWas;
        }
        [StructLayout(LayoutKind.Sequential)] struct MonInfo { public int Size; public int L, T, R, B; public int WL, WT, WR, WB; public int Flags; }
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MonInfo i);
        void MeterTick()
        {
            if (!Seen) { if (eng.TestDone) eng.CancelTest(); return; }
            double lv = Db(eng.InLevel); F<Wave>("WvIn").Push(lv); pulse += (lv - pulse) * (lv > pulse ? 0.6 : 0.18);
            if (F<FrameworkElement>("PgVoices").Visibility == Visibility.Visible)
            {
                F<Wave>("HeroWave").Push(lv); var hs = HeroScale(); hs.ScaleX = hs.ScaleY = 1 + pulse * 0.1;
                byte ga = (byte)(st.VoiceOn ? 40 + pulse * 215 : pulse * 120); F<Disc>("HeroTile").Glow = Color.FromArgb(ga, (byte)(90 + pulse * 165), 40, 34);
            } F<ProgressBar>("MtOut").Value = Db(eng.OutLevel);
            var pl = eng.PlayingIds(); TryTick(pl); pl.Remove("__test"); pl.Remove("__mic");
            foreach (var kv in soundCards)
            {
                bool on = pl.Contains(kv.Key); var body = CardBody(kv.Value); var pb = body == null ? null : body.Children.OfType<ProgressBar>().FirstOrDefault(); if (pb == null) continue; if (!on) { if (pb.Opacity > 0) pb.Opacity = 0; continue; } // a card without a hotkey has one line less
                pb.Opacity = 1; pb.Value = eng.Progress(kv.Key);
            }
            if (!pl.SetEquals(lastPlaying)) { foreach (var kv in soundCards) { bool on = pl.Contains(kv.Key); LitCard(kv.Value, on); if (on && !lastPlaying.Contains(kv.Key)) Fx.Pop((FrameworkElement)CardBody(kv.Value).Children[0], 0.6); } lastPlaying = pl; }
            if (F<FrameworkElement>("SetAudio").IsVisible) ShowStatus();
        }
        void ShowStatus()
        {
            Stat("StMic", eng.MicStatus, L.T("المايك يعمل"));
            Stat("StOut", eng.OutStatus ?? (loopRisk ? L.T("تنبيه: المايك والمخرج كلاهما وهمي، وقد يحدث صفير. اختر مايكك الحقيقي.") : null), st.OutId == "none" ? L.T("لم تختر مخرجًا بعد، لذلك لن يسمعك الآخرون بصوتك المعدّل") : L.T("المخرج يعمل"));
            Stat("StMon", eng.MonStatus, L.T("السماعات تعمل"));
            VoiceState();
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        void Stat(string n, string err, string ok) { var t = F<TextBlock>(n); if (t.Text == (err ?? ok)) return; t.Text = err ?? ok; t.Foreground = B(err != null ? "RedHi" : "Dim"); }
    }
}
