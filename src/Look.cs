using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace JesseMode
{
    // Small shared animations
    public static class Fx
    {
        static DoubleAnimation A(double from, double to, int ms, int delay, IEasingFunction e) { return new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = e, FillBehavior = FillBehavior.Stop }; }
        static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };
        public static void Slide(TranslateTransform t, double y)
        {
            if (!SystemParameters.ClientAreaAnimation) { t.Y = y; return; }
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(320)) { EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } });
        }
        // ---- pages and tabs ----
        // Arrives: fades in while it slides from (x, y) to its place. The page is drawn once as a picture and the picture moves, so a full page stays smooth.
        public static void Come(FrameworkElement e, double x, double y, int delay)
        {
            Rest(e); e.Visibility = Visibility.Visible; if (Still(e)) return;
            var t = new TranslateTransform(); e.RenderTransform = t; Picture(e);
            e.BeginAnimation(UIElement.OpacityProperty, Wait(0, 1, 220, delay));
            var ax = Wait(x, 0, 420, delay); ax.Completed += delegate { if (e.RenderTransform == t) Rest(e); };
            t.BeginAnimation(TranslateTransform.XProperty, ax); t.BeginAnimation(TranslateTransform.YProperty, Wait(y, 0, 420, delay));
        }
        // Leaves: fades out toward (x, y), then takes no place. Coming back before the end cancels it.
        public static void Go(FrameworkElement e, double x, double y)
        {
            if (Still(e)) { Gone(e); return; }
            Rest(e); e.IsHitTestVisible = false; var t = new TranslateTransform(); e.RenderTransform = t; Picture(e);
            var a = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(110)) { EasingFunction = Out };
            a.Completed += delegate { if (e.RenderTransform == t) Gone(e); };
            e.BeginAnimation(UIElement.OpacityProperty, a);
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, x, a.Duration) { EasingFunction = Out }); t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, y, a.Duration) { EasingFunction = Out });
        }
        public static void Gone(FrameworkElement e) { e.Visibility = Visibility.Collapsed; Rest(e); }
        // No movement: turned off in Windows, or nobody is looking
        static bool Still(FrameworkElement e) { var h = Window.GetWindow(e); return !SystemParameters.ClientAreaAnimation || h == null || !h.IsVisible || h.WindowState == WindowState.Minimized; }
        static void Rest(FrameworkElement e)
        {
            e.BeginAnimation(UIElement.OpacityProperty, null); e.ClearValue(UIElement.RenderTransformProperty); e.ClearValue(UIElement.CacheModeProperty); e.ClearValue(UIElement.IsHitTestVisibleProperty);
        }
        static void Picture(FrameworkElement e)
        {
            var s = PresentationSource.FromVisual(e); e.CacheMode = new BitmapCache(s == null || s.CompositionTarget == null ? 1 : s.CompositionTarget.TransformToDevice.M11) { SnapsToDevicePixels = true };
        }
        // Holds the first value during the delay, so nothing flashes before it arrives
        static DoubleAnimationUsingKeyFrames Wait(double from, double to, int ms, int delay)
        {
            var k = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            k.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero))); if (delay > 0) k.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay))));
            k.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay + ms)), Out)); return k;
        }
        public static void Pop(FrameworkElement e, double from)
        {
            if (!SystemParameters.ClientAreaAnimation || e is TextBlock) return; // words never pop
            var s = e.RenderTransform as ScaleTransform; if (s == null || s.IsFrozen) { s = new ScaleTransform(); e.RenderTransform = s; }
            e.RenderTransformOrigin = new Point(0.5, 0.5); var ease = new ElasticEase { Oscillations = 1, Springiness = 5 };
            s.BeginAnimation(ScaleTransform.ScaleXProperty, A(from, 1, 450, 0, ease)); s.BeginAnimation(ScaleTransform.ScaleYProperty, A(from, 1, 450, 0, ease));
        }
        public static void Blink(UIElement e)
        {
            // Any running animation makes WPF redraw at the full speed of the screen, even when nobody can see it. So: only while visible, and slowly.
            if (!SystemParameters.ClientAreaAnimation) return; Window host = null;
            Action set = delegate
            {
                bool on = e.IsVisible && (host == null || host.WindowState != WindowState.Minimized);
                e.BeginAnimation(UIElement.OpacityProperty, on ? Slow(new DoubleAnimation(1, 0.15, TimeSpan.FromMilliseconds(700)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }, 15) : null);
            };
            e.IsVisibleChanged += delegate { if (host == null && (host = Window.GetWindow(e)) != null) host.StateChanged += delegate { set(); }; set(); };
        }
        public static DoubleAnimation Slow(DoubleAnimation a, int fps) { Timeline.SetDesiredFrameRate(a, fps); return a;
        }
    }

    // A Border with soft, smoothly rounded corners (like Apple's). CornerRadius is drawn a quarter larger, so every box in the app looks rounder.
    // A StackPanel that never cuts what its children draw past its edges (a card that grows under the mouse)
    public class OpenGrid : Grid { protected override Geometry GetLayoutClip(Size layoutSlotSize) { return null; } }
    public class Open : StackPanel
    {
        protected override Geometry GetLayoutClip(Size layoutSlotSize) { return null; }
    }

    public class Cut : Border
    {
        // 0 to 1: how much the box is shaded. A button is shaded under the mouse, and more while it is pressed.
        public static readonly DependencyProperty ShadeProperty = DependencyProperty.Register("Shade", typeof(double), typeof(Cut), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public double Shade { get { return (double)GetValue(ShadeProperty); } set { SetValue(ShadeProperty, value); } }
        public bool Circle { get; set; } // a small box is shaded as a circle: for the veil over round buttons
        // darker; on the greys of the dark look, lighter, or it would not be seen
        static Brush Veil(Brush under, double shade)
        {
            var s = under as SolidColorBrush; Color c = s == null ? Colors.Transparent : s.Color; bool grey = under == null || s != null && (c.A < 128 || Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) < 40);
            byte v = (byte)(Pal.Dark && grey ? 255 : 0); var b = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Min(1, shade)), v, v, v)); b.Freeze(); return b;
        }
        public bool ClipChild { get; set; }

        static Geometry Shape(Rect r, CornerRadius c)
        {
            double max = Math.Min(r.Width, r.Height) / 2;
            Func<double, double> R = delegate(double v) { return Math.Max(0, Math.Min(v * 1.25, max)); };
            double a = R(c.TopLeft), b = R(c.TopRight), d = R(c.BottomRight), e = R(c.BottomLeft);
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                const double k = 0.448; // a quarter circle drawn as one curve
                x.BeginFigure(new Point(r.Left + a, r.Top), true, true);
                x.LineTo(new Point(r.Right - b, r.Top), true, true);
                x.BezierTo(new Point(r.Right - b * k, r.Top), new Point(r.Right, r.Top + b * k), new Point(r.Right, r.Top + b), true, true);
                x.LineTo(new Point(r.Right, r.Bottom - d), true, true);
                x.BezierTo(new Point(r.Right, r.Bottom - d * k), new Point(r.Right - d * k, r.Bottom), new Point(r.Right - d, r.Bottom), true, true);
                x.LineTo(new Point(r.Left + e, r.Bottom), true, true);
                x.BezierTo(new Point(r.Left + e * k, r.Bottom), new Point(r.Left, r.Bottom - e * k), new Point(r.Left, r.Bottom - e), true, true);
                x.LineTo(new Point(r.Left, r.Top + a), true, true);
                x.BezierTo(new Point(r.Left, r.Top + a * k), new Point(r.Left + a * k, r.Top), new Point(r.Left + a, r.Top), true, true);
            }
            g.Freeze(); return g;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = RenderSize.Width, h = RenderSize.Height, t = BorderThickness.Left;
            if (w <= t || h <= t) return;
            Pen pen = BorderBrush != null && t > 0 ? new Pen(BorderBrush, t) : null;
            var box = Shape(new Rect(t / 2, t / 2, w - t, h - t), Circle && Math.Min(w, h) <= 64 ? new CornerRadius(64) : CornerRadius);
            dc.DrawGeometry(Background, pen, box);
            if (Shade > 0) dc.DrawGeometry(Veil(Background, Shade), null, box);
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            if (ClipChild) Clip = Shape(new Rect(RenderSize), CornerRadius);
        }
    }

    // Light (red and white) or dark (soft matte grey) colours. Chosen once at startup; changing it restarts the app.
    public static class Pal
    {
        public static bool Dark { get; private set; }
        public static readonly Color Accent = Hex("#E80028");
        // Brushes for code that draws by itself (meters, discs, waves), set by Apply
        public static Brush Track = Solid("#DCDCE2"), WaveOff = Solid("#F2C4CC"), RingIdle = Solid("#D5D5DB"), Ink = Solid("#1D1D1F");
        public static readonly Brush AccentBrush = Solid("#E80028");

        static readonly string[][] DarkSet = {
            new[] { "Bg", "#1F2023", "#1C1D20", "#26191C" }, new[] { "HeroBg", "#3A1E25", "#2C2428", "#27282C" }, new[] { "Red", "#F0153A", "#C8002A" },
            new[] { "RedEdge", "#5B2A32" }, new[] { "Edge", "#34353A" }, new[] { "Panel", "#26272B" }, new[] { "Card", "#2F3035" }, new[] { "CardHi", "#3A3B41" },
            new[] { "Line", "#3C3D43" }, new[] { "Track", "#45464D" }, new[] { "Scroll", "#56575F" }, new[] { "RedHi", "#FF3355" }, new[] { "RedDark", "#4A222A" },
            new[] { "Text", "#ECECEF" }, new[] { "Dim", "#A3A4AB" } };

        // mode: "dark", "light" or "system" (follows the Windows app colour)
        public static bool IsDark(string mode)
        {
            if (mode == "dark") return true; if (mode != "system") return false;
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) { var v = k == null ? null : k.GetValue("AppsUseLightTheme"); return v is int && (int)v == 0; } }
            catch (Exception) { return false; }
        }
        // Reads Theme.xaml; for dark, the palette colours are swapped in the text first, because its styles keep the brushes they were parsed with
        public static ResourceDictionary Theme(bool dark)
        {
            Dark = dark; string x;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml")) using (var r = new System.IO.StreamReader(s)) x = r.ReadToEnd();
            if (dark)
            {
                foreach (var row in DarkSet)
                {
                    var m = System.Text.RegularExpressions.Regex.Match(x, @"<\w+ x:Key=""" + row[0] + @"""[^\n]*"); if (!m.Success) continue;
                    int i = 1; string line = System.Text.RegularExpressions.Regex.Replace(m.Value, "Color=\"#[0-9A-Fa-f]+\"", c => i < row.Length ? "Color=\"" + row[i++] + "\"" : c.Value);
                    x = x.Substring(0, m.Index) + line + x.Substring(m.Index + m.Length);
                }
                Track = Solid("#45464D"); WaveOff = Solid("#5B2A32"); RingIdle = Solid("#4A4B52"); Ink = Solid("#ECECEF");
            }
            return (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(x);
        }
        public static Color Hex(string s) { return (Color)ColorConverter.ConvertFromString(s); }
        static Brush Solid(string s) { var b = new SolidColorBrush(Hex(s)); b.Freeze(); return b; }
    }

    // Live level history drawn as centered bars
    public class Wave : FrameworkElement
    {
        const double Step = 5, Bar = 3;
        static readonly Brush On = Solid("#E80028");
        static Brush Off { get { return Pal.WaveOff; } }
        readonly double[] v = new double[240]; double phase; public bool Alive { get; set; } int pos, quiet;
        static Brush Solid(string s) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s)); b.Freeze(); return b; }

        public void Push(double level)
        {
            if (double.IsNaN(level)) level = 0;
            level = Math.Max(0, Math.Min(1, level));
            quiet = level > 0 ? 0 : Math.Min(quiet + 1, v.Length + 1);
            v[pos] = level; pos = (pos + 1) % v.Length;
            phase += 0.16; if (Alive || quiet <= v.Length) InvalidateVisual(); // silent and already flat: nothing to redraw
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = RenderSize.Width, h = RenderSize.Height;
            int n = Math.Min(v.Length, (int)(w / Step));
            for (int i = 0; i < n; i++)
            {
                double x = v[(pos - n + i + v.Length) % v.Length], bh = Math.Max(Alive ? Bar + 3 + 3 * Math.Sin(phase + i * 0.35) : Bar, x * h);
                dc.DrawRectangle(x > 0.02 ? On : Off, null, new Rect(i * Step, (h - bh) / 2, Bar, bh));
            }
        }
    }
}
