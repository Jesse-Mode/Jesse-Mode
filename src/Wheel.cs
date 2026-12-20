using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace JesseMode
{
    // The reactions wheel (Alt+X): hold the shortcut, the wheel shows in the middle of the screen with the logo in the middle
    // and the reactions around it. The mouse moves a pointer instead of the cursor (the cursor is hidden and the game does
    // not see the movement). Letting go of the shortcut plays the reaction pointed at, after a short countdown.
    partial class MainUi
    {
        Window wheelWin; Canvas wheelArt; readonly List<Disc> wheelPics = new List<Disc>(); List<Sound> wheelSounds = new List<Sound>();
        Path wheelArc; Grid wheelMid, wheelCancel; double[] wheelAngles = new double[0]; Disc wheelLogo;
        double wheelX, wheelY; int wheelPick = -1; bool wheelOpen; Hotkey wheelKey; DispatcherTimer wheelTimer, wheelWait;
        int wheelTopN; Point wheelSaved; int wheelCx, wheelCy; IntPtr wheelHook; LLProc wheelProc; DateTime wheelAt;

        const double WheelR = 150, WheelPic = 66, WheelMidR = 62; // at size 100%
        double WheelScale { get { return st.WheelSize / 100.0; } }
        double WheelSide { get { return (WheelR + WheelPic / 2 + 34) * 2; } }

        // The shortcut was pressed
        void WheelDown()
        {
            if (st.NoWheel || wheelOpen) return;
            if (wheelWait != null) { WheelCancelWait(); }
            wheelSounds = sounds.Take(Pro.WheelCountFor(st.WheelCount, Pro.On)).ToList();
            if (wheelSounds.Count == 0) { Say("", L.T("لا توجد رياكشنات في العجلة بعد. أضف رياكشنات من صفحة الرياكشنات.")); return; }
            wheelKey = st.Hotkeys.FirstOrDefault(h => h.Action == "act:wheel");
            if (wheelWin == null) WheelBuild();
            if (wheelDemo != null) wheelDemo.Stop();
            WheelLayout();
            wheelX = wheelY = 0; wheelPick = -1; wheelOpen = true; wheelAt = DateTime.UtcNow; WheelFace();

            // on the screen of the game (the window in front), in the middle
            wheelWin.Opacity = 0; wheelWin.Show(); Float.Through(wheelWin, false); WheelPlace(GetForegroundWindow());
            wheelWin.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(110)));
            Fx.Pop(wheelArt, 0.86);

            // the cursor goes under the wheel (where it is hidden) and stays there; its movement only moves the pointer
            POINT p; GetCursorPos(out p); wheelSaved = new Point(p.X, p.Y); SetCursorPos(wheelCx, wheelCy);
            if (wheelProc == null) wheelProc = WheelMouse;
            wheelHook = SetWindowsHookEx(14, wheelProc, GetModuleHandle(null), 0); // WH_MOUSE_LL
            if (wheelTimer == null) { wheelTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) }; wheelTimer.Tick += delegate { WheelTick(); }; }
            wheelTimer.Start();
        }

        // In the middle of the screen that shows this window, at the size chosen in the settings
        void WheelPlace(IntPtr on)
        {
            var scr = System.Windows.Forms.Screen.FromHandle(on).Bounds;
            double k = HwndSource.FromHwnd(hwnd).CompositionTarget.TransformToDevice.M11; // from the window's handle: the window itself may never have been shown (a start in the tray)
            int side = Math.Min((int)Math.Round(WheelSide * WheelScale * k), Math.Min(scr.Width, scr.Height));
            wheelCx = scr.Left + scr.Width / 2; wheelCy = scr.Top + scr.Height / 2;
            SetWindowPos(new WindowInteropHelper(wheelWin).Handle, new IntPtr(-1), wheelCx - side / 2, wheelCy - side / 2, side, side, 0x0010 | 0x0040); // topmost, no activate, show
        }
        // While its size is being set, the wheel itself is on the screen at that size. The mouse goes through it.
        DispatcherTimer wheelDemo;
        void WheelDemo()
        {
            if (wheelOpen || !w.IsVisible) return; if (wheelWin == null) WheelBuild();
            if (wheelDemo == null) { wheelDemo = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) }; wheelDemo.Tick += delegate { wheelDemo.Stop(); WheelHide(); }; }
            if (!wheelDemo.IsEnabled)
            {
                wheelSounds = sounds.Take(Pro.WheelCountFor(st.WheelCount, Pro.On)).ToList(); WheelLayout(); wheelX = wheelY = 0; wheelPick = -1; WheelFace();
                wheelWin.BeginAnimation(UIElement.OpacityProperty, null); wheelWin.Opacity = 0.9; wheelWin.Show(); Float.Through(wheelWin, true);
            }
            wheelDemo.Stop(); wheelDemo.Start(); WheelPlace(hwnd);
        }

        // Every mouse event while the wheel is open: the movement moves the pointer, a left click chooses, a right click closes. None reaches the game.
        IntPtr WheelMouse(int code, IntPtr wp, IntPtr lp)
        {
            if (code < 0 || !wheelOpen) return CallNextHookEx(IntPtr.Zero, code, wp, lp);
            int msg = wp.ToInt32();
            if (msg == 0x0200) // move
            {
                var m = (MSLL)Marshal.PtrToStructure(lp, typeof(MSLL));
                double s = 0.35 + st.WheelSens / 50.0, lim = WheelR * 1.2;
                wheelX += (m.x - wheelCx) * s; wheelY += (m.y - wheelCy) * s;
                double len = Math.Sqrt(wheelX * wheelX + wheelY * wheelY); if (len > lim) { wheelX *= lim / len; wheelY *= lim / len; }
                WheelFace();
            }
            else if (msg == 0x0201) w.Dispatcher.BeginInvoke(new Action(delegate { WheelUp(true); }));  // left button: this one, now
            else if (msg == 0x0204) w.Dispatcher.BeginInvoke(new Action(delegate { WheelUp(false); })); // right button: nothing
            return new IntPtr(1);
        }

        // Watches the keys: letting go of any key of the shortcut chooses. Esc closes without playing.
        void WheelTick()
        {
            if (!wheelOpen) { wheelTimer.Stop(); return; }
            if (++wheelTopN % 6 == 0) Float.Top(new WindowInteropHelper(wheelWin).Handle); // a game can take the top back: keep winning it (every ~90ms)
            if (Down(0x1B)) { WheelUp(false); return; }
            if ((DateTime.UtcNow - wheelAt).TotalSeconds > 60) { WheelUp(false); return; } // something went wrong: never keep the mouse
            var h = wheelKey; bool held = h == null || ((h.Vk == 0 || Down(h.Vk)) && ((h.Mods & 1) == 0 || Down(0x12)) && ((h.Mods & 2) == 0 || Down(0x11)) && ((h.Mods & 4) == 0 || Down(0x10)));
            if (!held) WheelUp(true);
        }
        static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        // The wheel lets go of the mouse and goes. With a reaction pointed at: it plays after the countdown (Esc cancels).
        void WheelUp(bool play)
        {
            if (!wheelOpen) return; wheelOpen = false; wheelTimer.Stop();
            if (wheelHook != IntPtr.Zero) { UnhookWindowsHookEx(wheelHook); wheelHook = IntPtr.Zero; }
            SetCursorPos((int)wheelSaved.X, (int)wheelSaved.Y);
            if (!play || wheelPick < 0 || wheelPick >= wheelSounds.Count) { WheelHide(); return; }
            var s = wheelSounds[wheelPick];
            WheelHide(); // the wheel leaves the game screen at once; the countdown runs unseen
            if (st.WheelNoWait) { PlaySound(s); return; }
            var due = DateTime.UtcNow.AddSeconds(st.WheelDelay);
            wheelWait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            wheelWait.Tick += delegate
            {
                if (Down(0x1B)) { WheelCancelWait(); return; }
                if (DateTime.UtcNow >= due) { WheelCancelWait(); PlaySound(s); }
            };
            wheelWait.Start();
        }
        void WheelCancelWait() { if (wheelWait != null) { wheelWait.Stop(); wheelWait = null; } }
        void WheelHide()
        {
            if (wheelWin == null || !wheelWin.IsVisible) return;
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140));
            a.Completed += delegate { if (!wheelOpen && (wheelDemo == null || !wheelDemo.IsEnabled)) wheelWin.Hide(); };
            wheelWin.BeginAnimation(UIElement.OpacityProperty, a);
        }

        // A still copy of the wheel with the same reactions, for the tour
        FrameworkElement WheelPreview(double size)
        {
            var live = wheelArt; wheelArt = new Canvas();
            wheelSounds = sounds.Take(Pro.WheelCountFor(st.WheelCount, Pro.On)).ToList(); WheelLayout();
            var art = wheelArt; wheelArt = live; wheelPick = -1;
            return new Viewbox { Child = art, Width = size, Height = size };
        }

        // ---------- drawing ----------
        void WheelBuild()
        {
            wheelArt = new Canvas { RenderTransformOrigin = new Point(0.5, 0.5) };
            var root = new Viewbox { Child = wheelArt, Stretch = Stretch.Uniform };
            wheelWin = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
                ResizeMode = ResizeMode.NoResize, Focusable = false, FlowDirection = FlowDirection.LeftToRight, Title = "Jesse Mode", Content = root, Cursor = Cursors.None,
                Width = 10, Height = 10, Left = -20000, Top = -20000
            };
            wheelWin.SourceInitialized += delegate { Float.Quiet(wheelWin, false); };
        }
        void WheelLayout()
        {
            double side = WheelSide, c = side / 2; int n = wheelSounds.Count;
            wheelArt.Children.Clear(); wheelPics.Clear(); wheelArt.Width = side; wheelArt.Height = side; wheelAngles = WheelMath.Angles(n);
            var dark = Color.FromArgb(150, 12, 10, 16);
            // a soft dark disc behind it all, so it reads over any game
            wheelArt.Children.Add(At(new Ellipse { Width = side - 8, Height = side - 8, Fill = new RadialGradientBrush(Color.FromArgb(120, 12, 10, 16), Color.FromArgb(0, 12, 10, 16)) { RadiusX = 0.5, RadiusY = 0.5 } }, 4, 4));
            // thin spokes from the middle to each reaction
            for (int i = 0; i <= n; i++)
            {
                double a = wheelAngles[i];
                wheelArt.Children.Add(new Line { X1 = c + Math.Cos(a) * (WheelMidR + 6), Y1 = c + Math.Sin(a) * (WheelMidR + 6), X2 = c + Math.Cos(a) * (WheelR - WheelPic / 2 - 6), Y2 = c + Math.Sin(a) * (WheelR - WheelPic / 2 - 6), Stroke = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), StrokeThickness = 1.5 });
            }
            // the reactions: pictures only, no names
            for (int i = 0; i < n; i++)
            {
                double a = wheelAngles[i], x = c + Math.Cos(a) * WheelR - WheelPic / 2, y = c + Math.Sin(a) * WheelR - WheelPic / 2;
                wheelArt.Children.Add(At(new Ellipse { Width = WheelPic, Height = WheelPic, Fill = new SolidColorBrush(dark) }, x, y));
                var d = new Disc { Width = WheelPic, Height = WheelPic, Source = Pics.Of(wheelSounds[i]), RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1) };
                wheelArt.Children.Add(At(d, x, y)); wheelPics.Add(d);
            }
            // the cancel circle, always at the bottom: letting go on it plays nothing
            {
                double a = wheelAngles[n], x = c + Math.Cos(a) * WheelR - WheelPic / 2, y = c + Math.Sin(a) * WheelR - WheelPic / 2;
                wheelCancel = new Grid { Width = WheelPic, Height = WheelPic, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1) };
                wheelCancel.Children.Add(new Ellipse { Fill = new SolidColorBrush(dark), Stroke = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), StrokeThickness = 2 });
                wheelCancel.Children.Add(new Path { Data = Geometry.Parse("M 0,0 L 22,22 M 22,0 L 0,22"), Stroke = Brushes.White, StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                wheelArt.Children.Add(At(wheelCancel, x, y));
            }
            // the pointer: an arc on the edge of the middle, turned toward the mouse
            wheelArc = new Path { Stroke = B("RedHi"), StrokeThickness = 6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Visibility = Visibility.Collapsed };
            wheelArt.Children.Add(wheelArc);
            // the middle: the logo on a dark disc with a light ring
            wheelMid = new Grid { Width = WheelMidR * 2, Height = WheelMidR * 2 };
            wheelMid.Children.Add(new Ellipse { Fill = new SolidColorBrush(Color.FromArgb(235, 22, 19, 26)), Stroke = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), StrokeThickness = 2 });
            wheelLogo = new Disc { Width = WheelMidR * 2 - 22, Height = WheelMidR * 2 - 22, Source = Splash.Img("logo.png"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            wheelMid.Children.Add(wheelLogo);
            wheelMid.RenderTransformOrigin = new Point(0.5, 0.5); wheelMid.RenderTransform = new ScaleTransform(1, 1);
            wheelArt.Children.Add(At(wheelMid, c - WheelMidR, c - WheelMidR));
        }
        static UIElement At(UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); return e; }

        // Shows where the pointer is: the arc and the reaction pointed at
        void WheelFace()
        {
            int n = wheelSounds.Count; double len = Math.Sqrt(wheelX * wheelX + wheelY * wheelY);
            int pick = -1;
            if (len > WheelR * 0.28 && n > 0)
            {
                double a = Math.Atan2(wheelY, wheelX), best = 9;
                for (int i = 0; i <= n; i++) { double d = Math.Abs(Math.IEEERemainder(a - wheelAngles[i], 2 * Math.PI)); if (d < best) { best = d; pick = i; } }
            }
            if (len > WheelR * 0.12)
            {
                double c = WheelSide / 2, r = WheelMidR + 9, a = Math.Atan2(wheelY, wheelX), half = Math.PI / Math.Max(4, n + 1);
                var p0 = new Point(c + Math.Cos(a - half) * r, c + Math.Sin(a - half) * r); var p1 = new Point(c + Math.Cos(a + half) * r, c + Math.Sin(a + half) * r);
                var g = new PathGeometry(new[] { new PathFigure(p0, new[] { new ArcSegment(p1, new Size(r, r), 0, false, SweepDirection.Clockwise, true) }, false) });
                wheelArc.Data = g; wheelArc.Visibility = Visibility.Visible; wheelArc.Opacity = Math.Min(1, len / (WheelR * 0.4));
            }
            else wheelArc.Visibility = Visibility.Collapsed;
            if (pick == wheelPick) return;
            if (wheelPick >= 0 && wheelPick < wheelPics.Count) { var o = wheelPics[wheelPick]; o.On = false; Grow(o, 1); }
            if (wheelPick == n) { Grow(wheelCancel, 1); ((Ellipse)wheelCancel.Children[0]).Fill = new SolidColorBrush(Color.FromArgb(150, 12, 10, 16)); }
            wheelPick = pick;
            if (pick >= 0 && pick < n) { var d = wheelPics[pick]; d.On = true; Grow(d, 1.16); Click.Play(); }
            else if (pick == n) { Grow(wheelCancel, 1.16); ((Ellipse)wheelCancel.Children[0]).Fill = B("Red"); Click.Play(); }
        }
        static void Grow(UIElement e, double to)
        {
            var s = (ScaleTransform)e.RenderTransform; var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(120)) { EasingFunction = new QuadraticEase() };
            s.BeginAnimation(ScaleTransform.ScaleXProperty, a); s.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        // ---------- the settings: General > Reactions wheel ----------
        void WheelSettings()
        {
            var p = F<StackPanel>("WheelPart"); p.Children.Clear();
            p.Children.Add(Tick(L.T("شغّل عجلة الرياكشنات"), !st.NoWheel, delegate(bool v) { st.NoWheel = !v; Dirty(); }));
            KeyRows(p, "act:wheel");
            int[] counts = { 4, 6, 8, 10, 12 };
            p.Children.Add(Row(L.T("عدد الرياكشنات"), ProPick(counts.Select(x => x.ToString()).ToArray(), Array.IndexOf(counts, Pro.WheelCountFor(st.WheelCount, Pro.On)), delegate(int i) { return counts[i] > Pro.FreeWheel; }, L.T("أكثر من 4 رياكشنات في العجلة"), delegate(int i) { st.WheelCount = counts[i]; Dirty(); })));
            string[] waits = { L.T("فورًا"), "1", "2", "3", "5" }; int[] secs = { 0, 1, 2, 3, 5 };
            p.Children.Add(Row(L.T("العد قبل التشغيل (ث)"), Pick(waits, st.WheelNoWait ? 0 : Math.Max(1, Array.IndexOf(secs, st.WheelDelay)), delegate(int i) { st.WheelNoWait = i == 0; if (i > 0) st.WheelDelay = secs[i]; Dirty(); })));
            Bar(p, L.T("سرعة المؤشر"), 0, 100, st.WheelSens, v => Math.Round(v) + "%", v => { st.WheelSens = v; Dirty(); });
            Bar(p, L.T("حجم العجلة"), 60, 160, st.WheelSize, v => Math.Round(v) + "%", v => { st.WheelSize = v; Dirty(); WheelDemo(); });
            p.Children.Add(new TextBlock { Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Text = L.T("اضغط الاختصار مع الاستمرار: تظهر العجلة وسط الشاشة، والماوس يحرّك المؤشر بدل السهم. أفلت الاختصار ليعمل الرياكشن الذي يشير إليه بعد العد، أو اضغط الزر الأيسر لاختياره، أو Esc للإلغاء. تأخذ العجلة أول الرياكشنات بترتيب صفحة الرياكشنات، من الأعلى مع عقارب الساعة. الدائرة السفلية × تلغي بلا تشغيل.") });
        }

        // ---------- Windows ----------
        delegate IntPtr LLProc(int code, IntPtr wp, IntPtr lp);
        [StructLayout(LayoutKind.Sequential)] struct MSLL { public int x, y; public uint data, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, LLProc fn, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr wp, IntPtr lp);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    }
}
