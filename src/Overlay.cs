using System;
using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using SD = System.Drawing;
using PixelFormat = System.Drawing.Imaging.PixelFormat;
using WF = System.Windows.Forms;

namespace JesseMode
{
    // Small native helpers for windows that float over games and never take the keyboard
    static class Float
    {
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint f);
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
        // The floating windows (messages, the wheel, the small icon): kept out of recordings, unless the user asked to see Jesse Mode in them
        static readonly List<IntPtr> quiet = new List<IntPtr>(); static bool inVideo;
        static bool Hidden { get { return !inVideo && !Environment.GetCommandLineArgs().Contains("--show-overlays"); } }
        public static void Quiet(Window w, bool clickThrough)
        {
            var h = new WindowInteropHelper(w).Handle; SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x80 | (clickThrough ? 0x20 : 0));
            lock (quiet) quiet.Add(h); w.Closed += delegate { lock (quiet) quiet.Remove(h); };
            SetWindowDisplayAffinity(h, Hidden ? 0x11u : 0u); // not part of recordings
        }
        // On while a recording runs and the user chose to show Jesse Mode in it: every floating window, the open ones too, can be seen by the recorder
        public static void InVideo(bool on)
        {
            if (inVideo == on) return; inVideo = on; IntPtr[] all; lock (quiet) all = quiet.ToArray();
            foreach (var h in all) SetWindowDisplayAffinity(h, Hidden ? 0x11u : 0u);
        }
        public static void Through(Window w, bool on) { var h = new WindowInteropHelper(w).Handle; int s = GetWindowLong(h, -20); SetWindowLong(h, -20, on ? s | 0x20 : s & ~0x20); }
        public static void Top(IntPtr h) { SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); }
    }

    // The aiming mark: a see-through window that the mouse passes through. It never touches the game.
    class CrossWindow : WF.Form
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, Alpha, Format; }
        [StructLayout(LayoutKind.Sequential)] struct Sz { public int W, H; }
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PointI p, ref Sz s, IntPtr src, ref PointI sp, int key, ref Blend b, int f);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        CrossSet set; SD.Bitmap art; SD.Point at; readonly DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) }; int n;
        public CrossWindow() { FormBorderStyle = WF.FormBorderStyle.None; ShowInTaskbar = false; StartPosition = WF.FormStartPosition.Manual; t.Tick += delegate { Put(false); if (++n % 5 == 0) Float.Top(Handle); }; }
        protected override WF.CreateParams CreateParams { get { var c = base.CreateParams; c.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8; return c; } }
        protected override bool ShowWithoutActivation { get { return true; } }
        public void Apply(CrossSet c) { set = c; if (art != null) art.Dispose(); art = CrossArt.Draw(c); if (!Visible) Show(); Put(true); Float.Top(Handle); t.Start(); }
        public void Off() { t.Stop(); Hide(); }
        protected override void Dispose(bool all) { t.Stop(); base.Dispose(all); }
        void Put(bool force)
        {
            var c = Foreground.Centre(set.InGame); var p = new SD.Point(c.X - art.Width / 2 + (int)set.X, c.Y - art.Height / 2 + (int)set.Y); if (p == at && !force) return; at = p;
            IntPtr sc = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(sc), bmp = art.GetHbitmap(SD.Color.FromArgb(0)), old = SelectObject(dc, bmp);
            var dst = new PointI { X = p.X, Y = p.Y }; var src = new PointI(); var sz = new Sz { W = art.Width, H = art.Height }; var bl = new Blend { Alpha = 255, Format = 1 };
            UpdateLayeredWindow(Handle, sc, ref dst, ref sz, dc, ref src, 0, ref bl, 2); SelectObject(dc, old); DeleteObject(bmp); DeleteDC(dc); ReleaseDC(IntPtr.Zero, sc);
        }
    }

    // A big message at the top right of the screen, over the game
    class Notice
    {
        Window w; Grid root; TextBlock title, text; readonly DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        static Brush Res(string k) { return (Brush)Application.Current.Resources[k]; }
        void Make()
        {
            title = new TextBlock { FontSize = 21, FontWeight = FontWeights.Bold, Foreground = Res("Text"), TextWrapping = TextWrapping.Wrap };
            text = new TextBlock { FontSize = 14.5, Foreground = Res("Dim"), TextWrapping = TextWrapping.Wrap, MaxHeight = 62, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 5, 0, 0) };
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) }; words.Children.Add(title); words.Children.Add(text);
            var logo = new Image { Source = Splash.Img("logo.png"), Stretch = Stretch.UniformToFill }; RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.Fant);
            var icon = new Cut { Width = 66, Height = 66, Background = Brushes.White, CornerRadius = new CornerRadius(12), ClipChild = true, Child = logo, VerticalAlignment = VerticalAlignment.Center }; // every notice carries the J logo
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(words, 1); g.Children.Add(icon); g.Children.Add(words);
            var card = new Cut { FlowDirection = L.En ? FlowDirection.LeftToRight : FlowDirection.RightToLeft, MinHeight = 112, Background = Res("Panel"), BorderBrush = Res("RedHi"), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(14), Padding = new Thickness(22, 18, 22, 18), Child = g };
            root = new Grid(); root.Children.Add(card); // always left to right, so it slides in from the right edge in both languages
            w = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Focusable = false, FlowDirection = FlowDirection.LeftToRight, Title = "Jesse Mode", FontFamily = new FontFamily("Segoe UI"), Content = root };
            w.SourceInitialized += delegate { Float.Quiet(w, true); }; t.Tick += delegate { t.Stop(); root.Visibility = Visibility.Collapsed; };
        }
        public void Show(string icon, string head, string more)
        {
            if (w == null) Make(); title.Text = head; text.Text = more; text.Visibility = more == "" ? Visibility.Collapsed : Visibility.Visible; root.Visibility = Visibility.Visible;
            var a = SystemParameters.WorkArea; w.Left = a.Right - w.Width - 16; w.Top = a.Top + 16; if (!w.IsVisible) w.Show();
            Float.Top(new WindowInteropHelper(w).Handle); t.Stop(); t.Start();
        }
        public void Close() { t.Stop(); if (w != null) w.Close(); }
    }

    // The small logo on the left edge while the program is out of sight. A click lets the quick buttons fly out around it.
    class Bubble
    {
        public class Item { public string Id, Glyph, Tip; public Geometry Shape; public bool On, Show; }
        // A crosshair: ring, four lines and a dot. The icon font has none.
        public static readonly Geometry Noise = Geometry.Parse("M0,11 L3,7 L5,15 L8,3 L11,19 L14,6 L16,15 L19,8 L22,11");
        public static readonly Geometry Aim = Geometry.Parse("M11,3.5 A7.5,7.5 0 1 1 10.99,3.5 Z M11,0 L11,7 M11,15 L11,22 M0,11 L7,11 M15,11 L22,11 M11,11 L11,11.01");
        class Btn { public Button B; public Ellipse Face; public TextBlock G; public System.Windows.Shapes.Path P; public TranslateTransform Fly = new TranslateTransform(), Bob = new TranslateTransform(); public ScaleTransform Sc = new ScaleTransform(0.2, 0.2); public bool Out; public int At = -1, Of; }
        const double W = 190, H = 280, Core = 46, CX = 34, R = 92;
        readonly Window w; readonly Grid root = new Grid(); readonly Dictionary<string, Btn> btns = new Dictionary<string, Btn>(); readonly Func<List<Item>> items; readonly Action<string> act; readonly DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly Grid core = new Grid { Width = Core, Height = Core, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(CX - Core / 2, 0, 0, 0) };
        readonly Ellipse ring = new Ellipse { StrokeThickness = 2, Margin = new Thickness(-3) }, dot = new Ellipse { Width = 13, Height = 13, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, StrokeThickness = 2, Stroke = Brushes.Black, Visibility = Visibility.Collapsed };
        bool open; DateTime used; public Action Opened, Moved; public double Y { get { return w.Top + H * k / 2; } }
        static Brush Res(string k) { return (Brush)Application.Current.Resources[k]; }

        double k = 1;
        // 1 = normal size
        public double Size { set { double y = Y; k = value; root.LayoutTransform = new ScaleTransform(k, k); w.Width = W * k; w.Height = H * k; Place(y); } }
        public Bubble(Func<List<Item>> list, Action<string> a, double y)
        {
            items = list; act = a;
            w = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, ResizeMode = ResizeMode.NoResize, Width = W, Height = H, Content = root, Focusable = false, FlowDirection = FlowDirection.LeftToRight, Title = "Jesse Mode", FontFamily = new FontFamily("Segoe UI") };
            w.Left = SystemParameters.WorkArea.Left; Place(y); w.SourceInitialized += delegate { Float.Quiet(w, false); };
            ring.Stroke = Res("RedEdge"); dot.Fill = Res("RedHi"); Fx.Blink(dot);
            core.Children.Add(new Ellipse { Fill = Brushes.White }); core.Children.Add(new Image { Source = Splash.Img("logo.png"), Margin = new Thickness(1), Clip = new EllipseGeometry(new Point(22, 22), 22, 22) }); core.Children.Add(ring); core.Children.Add(dot);
            RenderOptions.SetBitmapScalingMode(core, BitmapScalingMode.Fant); core.ToolTip = L.T("اضغط لفتح الأزرار السريعة. اسحب لتحريكها. الزر الأيمن يفتح البرنامج."); System.Windows.Automation.AutomationProperties.SetName(core, "JesseMode"); Panel.SetZIndex(core, 5); root.Children.Add(core);
            double from = 0, top0 = 0; bool down = false, drag = false;
            core.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { down = true; drag = false; from = w.PointToScreen(e.GetPosition(w)).Y; top0 = w.Top; core.CaptureMouse(); e.Handled = true; };
            core.MouseMove += delegate(object o, MouseEventArgs e)
            {
                if (!down) return; double dpi = PresentationSource.FromVisual(w).CompositionTarget.TransformFromDevice.M22, d = (w.PointToScreen(e.GetPosition(w)).Y - from) * dpi;
                if (Math.Abs(d) > 5) drag = true; if (drag) Place(top0 + d + H * k / 2);
            };
            core.MouseLeftButtonUp += delegate { if (!down) return; down = false; core.ReleaseMouseCapture(); if (drag) { if (Moved != null) Moved(); } else { Click.Play(); Toggle(); } };
            core.LostMouseCapture += delegate { down = false; };
            core.MouseRightButtonUp += delegate { if (Opened != null) Opened(); };
            core.MouseEnter += delegate { core.Opacity = 1; }; core.MouseLeave += delegate { if (!open) core.Opacity = 0.75; };
            t.Tick += delegate { Float.Top(new WindowInteropHelper(w).Handle); Refresh(); if (root.IsMouseOver) used = DateTime.UtcNow; if (open && (DateTime.UtcNow - used).TotalSeconds > 7) Toggle(); };
        }
        void Place(double y) { var a = SystemParameters.WorkArea; if (double.IsNaN(y) || y <= 0) y = a.Top + a.Height / 2; w.Top = Math.Max(a.Top + 40, Math.Min(a.Bottom - 40, y)) - H * k / 2; }
        public bool Visible { get { return w.IsVisible; } }
        public void Show() { if (w.IsVisible) return; core.Opacity = 0.75; w.Left = SystemParameters.WorkArea.Left; w.Show(); Fx.Pop(core, 0.3); t.Start(); }
        public void Hide() { if (!w.IsVisible) return; open = false; foreach (var b in btns.Values) { b.Out = false; b.Bob.BeginAnimation(TranslateTransform.YProperty, null); root.Children.Remove(b.B); } btns.Clear(); t.Stop(); w.Hide(); }
        public void Close() { t.Stop(); w.Close(); }
        bool recording; public bool Recording { set { if (recording == value) return; recording = value; dot.Visibility = value ? Visibility.Visible : Visibility.Collapsed; ring.Stroke = Res(value ? "RedHi" : "RedEdge"); } }

        Btn Make(Item it)
        {
            var b = new Btn { Face = new Ellipse { StrokeThickness = 1.5 }, G = new TextBlock { FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White } };
            var g = new Grid { Width = 52, Height = 52, Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) }; b.Face.Width = b.Face.Height = 45; g.Children.Add(b.Face); g.Children.Add(b.G); if (it.Shape != null) g.Children.Add(b.P = new System.Windows.Shapes.Path { Data = it.Shape, Width = 22, Height = 22, Stroke = Brushes.White, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }); string id = it.Id;
            b.B = new Button { Style = (Style)Application.Current.Resources["Round"], Width = 52, Height = 52, Content = g, Focusable = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(CX - 26, 0, 0, 0), RenderTransformOrigin = new Point(0.5, 0.5) };
            var tg = new TransformGroup(); tg.Children.Add(b.Sc); tg.Children.Add(b.Fly); tg.Children.Add(b.Bob); b.B.RenderTransform = tg; b.B.Click += delegate { used = DateTime.UtcNow; act(id); Refresh(); };
            btns[id] = b; root.Children.Add(b.B); return b;
        }
        static void To(Animatable o, DependencyProperty p, double v, int ms, int delay, bool back)
        {
            IEasingFunction e = back ? (IEasingFunction)new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut } : new CubicEase { EasingMode = EasingMode.EaseInOut };
            ((IAnimatable)o).BeginAnimation(p, new DoubleAnimation(v, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? ms : 1)) { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = e });
        }
        void Toggle() { open = !open; used = DateTime.UtcNow; core.Opacity = open ? 1 : 0.75; Fx.Pop(core, 0.75); Refresh(); }
        // Puts every visible button on the arc, and sends the others back behind the logo
        public void Refresh()
        {
            var l = items(); var vis = l.Where(x => x.Show && open).ToList();
            foreach (var it in l)
            {
                int i = vis.IndexOf(it); Btn b; if (!btns.TryGetValue(it.Id, out b)) { if (i < 0) continue; b = Make(it); }
                if (b.G.Text != (it.Glyph ?? "")) { b.G.Text = it.Glyph ?? ""; Fx.Pop(b.G, 0.4); }
                b.Face.Fill = Res(it.On ? "Red" : "Panel"); b.Face.Stroke = Res(it.On ? "RedHi" : "RedEdge"); var ink = it.On ? Brushes.White : Res("Text"); b.G.Foreground = ink; if (b.P != null) b.P.Stroke = ink; if (!it.Tip.Equals(b.B.ToolTip)) { b.B.ToolTip = it.Tip; System.Windows.Automation.AutomationProperties.SetName(b.B, it.Tip); }
                if (i >= 0)
                {
                    if (b.Out && b.At == i && b.Of == vis.Count) continue;
                    double far = vis.Count > 5 ? 104 : R, span = vis.Count > 5 ? 160 : vis.Count > 4 ? 152 : vis.Count > 3 ? 132 : 100, ang = (-span / 2 + span * i / Math.Max(1, vis.Count - 1)) * Math.PI / 180; int d = b.Out ? 0 : i * 55; b.At = i; b.Of = vis.Count;
                    To(b.Fly, TranslateTransform.XProperty, far * Math.Cos(ang), 420, d, true); To(b.Fly, TranslateTransform.YProperty, far * Math.Sin(ang), 420, d, true);
                    if (b.Out) continue;
                    b.Out = true; b.B.IsHitTestVisible = true; b.B.Visibility = Visibility.Visible; To(b.Sc, ScaleTransform.ScaleXProperty, 1, 420, d, true); To(b.Sc, ScaleTransform.ScaleYProperty, 1, 420, d, true);
                    if (SystemParameters.ClientAreaAnimation) b.Bob.BeginAnimation(TranslateTransform.YProperty, Fx.Slow(new DoubleAnimation(-2.5, 2.5, TimeSpan.FromMilliseconds(1300 + i * 170)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }, 24));
                }
                else if (b.Out)
                {
                    b.Out = false; b.B.IsHitTestVisible = false; b.Bob.BeginAnimation(TranslateTransform.YProperty, null);
                    foreach (var p in new[] { TranslateTransform.XProperty, TranslateTransform.YProperty }) To(b.Fly, p, 0, 220, 0, false); foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) To(b.Sc, p, 0.2, 220, 0, false);
                    var gone = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) }; var q = b; gone.Tick += delegate { gone.Stop(); if (!q.Out) q.B.Visibility = Visibility.Hidden; }; gone.Start();
                }
            }
        }
    }
}
