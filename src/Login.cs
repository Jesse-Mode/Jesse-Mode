using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace JesseMode
{
    // What a new user sees first: the policies to agree to, then sign in, or go on without an account. After an update that changed
    // the policies only the first step shows, then the program opens.
    class Login
    {
        readonly Account acc = new Account(); readonly Action<Settings> go; Settings st; Stage s; bool leaving, changing; readonly bool fresh; int turn;
        public Login(Settings set, bool isNew, Action<Settings> then) { st = set; fresh = isNew; go = then; }

        public static UIElement GoogleMark()
        {
            var g = new Grid { Width = 24, Height = 24 };
            foreach (var p in new[] { "#4285F4|M23.49 12.27c0-.79-.07-1.54-.19-2.27H12v4.51h6.47c-.29 1.48-1.14 2.73-2.4 3.58v3h3.86c2.26-2.09 3.56-5.17 3.56-8.82z", "#34A853|M12 24c3.24 0 5.95-1.08 7.93-2.91l-3.86-3c-1.08.72-2.45 1.16-4.07 1.16-3.13 0-5.78-2.11-6.73-4.96H1.29v3.09C3.26 21.3 7.31 24 12 24z", "#FBBC05|M5.27 14.29c-.25-.72-.38-1.49-.38-2.29s.14-1.57.38-2.29V6.62H1.29C.47 8.24 0 10.06 0 12s.47 3.76 1.29 5.38l3.98-3.09z", "#EA4335|M12 4.75c1.77 0 3.35.61 4.6 1.8l3.42-3.42C17.95 1.19 15.24 0 12 0 7.31 0 3.26 2.7 1.29 6.62l3.98 3.09c.95-2.85 3.6-4.96 6.73-4.96z" })
            { var q = p.Split('|'); g.Children.Add(new Path { Fill = (Brush)new BrushConverter().ConvertFromString(q[0]), Data = Geometry.Parse(q[1]) }); }
            g.FlowDirection = FlowDirection.LeftToRight; return new Border { Background = Brushes.White, Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Child = new Viewbox { Width = 18, Height = 18, Child = g }, FlowDirection = FlowDirection.LeftToRight };
        }
        // The four Microsoft squares
        public static UIElement MicrosoftMark()
        {
            var g = new Grid { Width = 22, Height = 22, FlowDirection = FlowDirection.LeftToRight };
            foreach (var q in new[] { "#F25022|0|0", "#7FBA00|12|0", "#00A4EF|0|12", "#FFB900|12|12" }) { var a = q.Split('|'); g.Children.Add(new Rectangle { Width = 10, Height = 10, Fill = (Brush)new BrushConverter().ConvertFromString(a[0]), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(double.Parse(a[1]), double.Parse(a[2]), 0, 0) }); }
            return new Border { Width = 30, Height = 30, Child = g, FlowDirection = FlowDirection.LeftToRight, Padding = new Thickness(4) };
        }
        public static UIElement DiscordMark()
        {
            const string d = "M20.317 4.3698a19.7913 19.7913 0 0 0 -4.8851-1.5152.0741.0741 0 0 0 -.0785.0371c-.211.3753-.4447.8648-.6083 1.2495-1.8447-.2762-3.68-.2762-5.4868 0-.1636-.3933-.4058-.8742-.6177-1.2495a.077.077 0 0 0 -.0785-.037 19.7363 19.7363 0 0 0 -4.8852 1.515.0699.0699 0 0 0 -.0321.0277C.5334 9.0458-.319 13.5799.0992 18.0578a.0824.0824 0 0 0 .0312.0561c2.0528 1.5076 4.0413 2.4228 5.9929 3.0294a.0777.0777 0 0 0 .0842-.0276c.4616-.6304.8731-1.2952 1.226-1.9942a.076.076 0 0 0 -.0416-.1057c-.6528-.2476-1.2743-.5495-1.8722-.8923a.077.077 0 0 1 -.0076-.1277c.1258-.0943.2517-.1923.3718-.2914a.0743.0743 0 0 1 .0776-.0105c3.9278 1.7933 8.18 1.7933 12.0614 0a.0739.0739 0 0 1 .0785.0095c.1202.099.246.1981.3728.2924a.077.077 0 0 1 -.0066.1276 12.2986 12.2986 0 0 1 -1.873.8914.0766.0766 0 0 0 -.0407.1067c.3604.698.7719 1.3628 1.225 1.9932a.076.076 0 0 0 .0842.0286c1.961-.6067 3.9495-1.5219 6.0023-3.0294a.077.077 0 0 0 .0313-.0552c.5004-5.177-.8382-9.6739-3.5485-13.6604a.061.061 0 0 0 -.0312-.0286zM8.02 15.3312c-1.1825 0-2.1569-1.0857-2.1569-2.419 0-1.3332.9555-2.4189 2.157-2.4189 1.2108 0 2.1757 1.0952 2.1568 2.419 0 1.3332-.9555 2.4189-2.1569 2.4189zm7.9748 0c-1.1825 0-2.1569-1.0857-2.1569-2.419 0-1.3332.9554-2.4189 2.1569-2.4189 1.2108 0 2.1757 1.0952 2.1568 2.419 0 1.3332-.946 2.4189-2.1568 2.4189Z";
            return new Viewbox { Width = 28, Height = 28, FlowDirection = FlowDirection.LeftToRight, Child = new Path { Fill = Brushes.White, Data = Geometry.Parse(d) } };
        }

        Window w; StackPanel body;
        static FlowDirection Dir { get { return L.En ? FlowDirection.LeftToRight : FlowDirection.RightToLeft; } }
        static Brush B(string k) { return (Brush)Application.Current.Resources[k]; }
        public void Show()
        {
            w = new Window { Title = L.Name, Width = 570, Height = Account.MicrosoftReady ? 560 : 480, WindowStyle = WindowStyle.None, AllowsTransparency = true, ResizeMode = ResizeMode.CanMinimize, WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Brushes.Transparent, FlowDirection = FlowDirection.LeftToRight, FontFamily = new FontFamily("Segoe UI"), Icon = Splash.Img("JesseMode.ico") };
            var mine = w; w.Closed += delegate { if (mine != w || leaving || changing) return; turn++; acc.Cancel(); Application.Current.Shutdown(); };
            var g = new Grid(); g.MouseLeftButtonDown += delegate { try { mine.DragMove(); } catch (InvalidOperationException) { } };
            var ctl = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 12, 0) };
            var min = Stage.Plain("M0,5 L11,5", "Minimize"); min.Click += delegate { mine.WindowState = WindowState.Minimized; }; var x = Stage.Plain("M0,0 L11,11 M11,0 L0,11", "Close"); x.Click += delegate { mine.Close(); }; ctl.Children.Add(min); ctl.Children.Add(x);
            body = new StackPanel { Margin = new Thickness(38, 46, 38, 24), VerticalAlignment = VerticalAlignment.Center }; g.Children.Add(body); g.Children.Add(ctl);
            w.Content = new Border { CornerRadius = new CornerRadius(22), Background = B("Bg"), BorderBrush = B("RedEdge"), BorderThickness = new Thickness(1.5), Child = g };
            if (Policy.Agreed(st)) Choose(""); else Agree(); w.Show(); w.Activate();
        }
        Window Now { get { return s != null ? s.W : w; } }
        public void Front() { var x = Now; if (x == null) return; if (x.WindowState == WindowState.Minimized) x.WindowState = WindowState.Normal; x.Activate(); Foreground.Bring(new System.Windows.Interop.WindowInteropHelper(x).Handle); }
        TextBlock Text(string t, double size, string color, double top) { var b = new TextBlock { Text = t, FontSize = size, Foreground = B(color), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FlowDirection = Dir, Margin = new Thickness(0, top, 0, 0) }; body.Children.Add(b); return b; }
        void Head(string title, string sub)
        {
            body.Children.Clear(); body.Children.Add(new Image { Source = Splash.Img("logo.png"), Width = 92, Height = 92, HorizontalAlignment = HorizontalAlignment.Center }); RenderOptions.SetBitmapScalingMode(body.Children[0], BitmapScalingMode.Fant);
            Text(title, 25, "Text", 16).FontWeight = FontWeights.Bold; Text(sub, 14.5, "Dim", 6);
        }
        StackPanel Row(double top) { var r = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, top, 0, 0) }; body.Children.Add(r); return r; }

        void Agree()
        {
            Head(L.T("قبل أن تبدأ"), L.T("اقرأ السياسات ووافق عليها لاستخدام البرنامج."));
            var pages = Policy.Pages(Policy.Terms, Policy.Privacy, Policy.Refund); pages.FlowDirection = Dir; pages.HorizontalAlignment = HorizontalAlignment.Center; pages.TextAlignment = TextAlignment.Center; pages.Margin = new Thickness(0, 20, 0, 20); body.Children.Add(pages);
            var box = Policy.Box(L.T("قرأت شروط الاستخدام وسياسة الخصوصية وسياسة الاسترداد، وأوافق عليها.")); box.FlowDirection = Dir; box.HorizontalAlignment = HorizontalAlignment.Center; body.Children.Add(box);
            var say = Text(L.T("وافق أولًا لتتابع."), 13, "RedHi", 10); say.Visibility = Visibility.Hidden; box.Checked += delegate { say.Visibility = Visibility.Hidden; };
            Stage.Make(Dir, Row(10), L.T("أوافق وأتابع"), "#E0122F", null, delegate
            {
                if (box.IsChecked != true) { say.Visibility = Visibility.Visible; box.Focus(); return; }
                st.Agreed = Policy.Version; st.Save(); if (fresh) Choose(""); else Enter();
            });
            LangRow(Agree);
        }
        void Choose(string say)
        {
            Head(L.T("أهلًا بك في JesseMode"), L.T("سجّل الدخول للبدء")); var row = Row(26);
            Stage.Make(Dir, row, L.T("المتابعة عبر Google"), "#2A2A2C", GoogleMark(), delegate { Start("google"); }); // Microsoft shows only once its application id is set (services.json > signIn.microsoftId)
            if (Account.MicrosoftReady) { Stage.Make(Dir, row, L.T("المتابعة عبر Microsoft"), "#2F2F2F", MicrosoftMark(), delegate { Start("microsoft"); }); row = Row(10); }
            Stage.Make(Dir, row, L.T("المتابعة عبر Discord"), "#5865F2", DiscordMark(), delegate { Start("discord"); });
            Text(say != "" ? say : L.T(Account.MicrosoftReady ? "Google يحفظ إعداداتك في حسابك. Microsoft وDiscord يُظهران اسمك وصورتك فقط." : "Google يحفظ إعداداتك في حسابك. Discord يُظهر اسمك وصورتك فقط."), 13, say != "" ? "RedHi" : "Dim", 16);
            var low = Row(14); Stage.Link(Dir, low, L.T("المتابعة بدون حساب"), delegate { Enter(); });
            LangRow(delegate { Choose(""); });
        }
        void LangRow(Action again)
        {
            var lang = Row(16); Button langBtn = null; langBtn = Stage.Make(Dir, lang, L.NameOf(L.Lang), "#2A2A2C", new TextBlock { Text = "\uE774", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16, Foreground = Brushes.White }, delegate { MainUi.LangMenu(langBtn, delegate(string code) { if (code == L.Lang) return; L.Lang = code; st.Lang = code; var old = w; changing = true; Show(); old.Close(); changing = false; }); });
        }
        void Start(string kind)
        {
            bool ready = kind == "discord" ? Account.DiscordReady : kind == "microsoft" ? Account.MicrosoftReady : Account.Ready;
            if (!ready) { Choose(string.Format(L.T("الدخول عبر {0} غير مجهّز بعد في هذه النسخة."), kind == "discord" ? "Discord" : kind == "microsoft" ? "Microsoft" : "Google")); return; }
            int my = ++turn; Head(L.T("جارٍ تسجيل الدخول"), L.T("أكمل تسجيل الدخول في المتصفح ثم ارجع إلى هنا."));
            Stage.Make(Dir, Row(28), L.T("إلغاء"), null, null, delegate { turn++; acc.Cancel(); Choose(""); });
            var d = w.Dispatcher;
            Task.Factory.StartNew(delegate
            {
                string err = null; Settings n = null;
                try
                {
                    acc.SignIn(kind, delegate(string u) { d.BeginInvoke(new Action(delegate { if (my != turn) return; try { Process.Start(u); } catch (Exception) { acc.Cancel(); turn++; Choose(L.T("تعذّر فتح المتصفح")); } })); }, delegate(bool ok) { d.BeginInvoke(new Action(delegate { if (my != turn) return; Front(); if (!ok) return; Head(L.T("تم تسجيل الدخول في المتصفح"), L.T("نكمل هنا…")); Stage.Make(Dir, Row(28), L.T("إلغاء"), null, null, delegate { turn++; acc.Cancel(); Choose(""); }); })); });
                    if (my != turn) { acc.SignOut(); return; }
                    d.BeginInvoke(new Action(delegate { if (my != turn) return; Loading(L.T("أهلًا ") + acc.Name, L.T("نجلب إعداداتك…"), 0.4); Front(); }));
                    // a failed download is not the end: the program asks again once it is open
                    if (acc.CanSync) try { n = acc.Pull(delegate(Settings q) { return q.Files(); }); if (n != null) { n.TakeLocal(st); n.Save(); } } catch (Exception e) { Program.Log(e); n = null; }
                }
                catch (OperationCanceledException) { err = ""; }
                catch (Exception e) { Program.Log(e); err = MainUi.NetError(e); }
                d.BeginInvoke(new Action(delegate { if (my != turn) return; if (err != null) { Front(); Choose(err); return; } if (n != null) st = n; Enter(); }));
            }, TaskCreationOptions.LongRunning);
        }
        // The loading screen takes the place of the sign-in window
        void Loading(string head, string status, double p)
        {
            if (s == null)
            {
                s = new Stage(L.Name, Dir); s.W.Icon = Splash.Img("JesseMode.ico"); s.W.Closed += delegate { if (leaving) return; turn++; acc.Cancel(); Application.Current.Shutdown(); };
                s.W.Show(); changing = true; w.Close(); changing = false; s.W.Activate();
            }
            s.Head.Text = head; s.Status.Text = status; s.Progress(p);
        }
        void Enter()
        {
            int my = ++turn; Loading(L.T("جارٍ تجهيز JesseMode"), L.T("نجهّز المايك والأصوات…"), 0.7);
            s.W.Dispatcher.BeginInvoke(new Action(delegate { if (my != turn) return; go(st); s.Progress(1); leaving = true; s.W.Close(); }), DispatcherPriority.ApplicationIdle); // after the page is drawn
        }
    }
}
