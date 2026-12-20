using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace JesseMode
{
    // A button goes in while it is held down, and comes back when it is let go (the mouse or the space key).
    // The styles in Theme.xaml say when: <Setter Property="jv:Press.State" Value="1"/> in their IsPressed trigger.
    public static class Press
    {
        public static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached("State", typeof(int), typeof(Press), new PropertyMetadata(0, Changed));
        public static int GetState(DependencyObject d) { return (int)d.GetValue(StateProperty); }
        public static void SetState(DependencyObject d, int v) { d.SetValue(StateProperty, v); }

        class Dip { public ScaleTransform Scale = new ScaleTransform(); public DateTime At; public double To = 1; }
        static readonly ConditionalWeakTable<UIElement, Dip> dips = new ConditionalWeakTable<UIElement, Dip>();
        const int In = 70, Back = 150; // ms. Even the quickest click is seen: the way back starts only after the way in has ended

        // about 3 pixels on every side, whatever the size
        public static double Depth(double width) { return Math.Max(0.9, Math.Min(0.975, 1 - 6 / Math.Max(1, width))); }
        static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (VisualTreeHelper.GetChildrenCount(d) == 0) return; var face = VisualTreeHelper.GetChild(d, 0) as FrameworkElement; if (face == null) return;
            Dip p; if (!dips.TryGetValue(face, out p)) { p = new Dip(); Over(face, p.Scale); dips.Add(face, p); }
            bool down = (int)e.NewValue == 1, still = !SystemParameters.ClientAreaAnimation; if (down) { p.At = DateTime.UtcNow; p.To = Depth(face.ActualWidth); }
            var a = new DoubleAnimationUsingKeyFrames(); double left = down ? In : Math.Max(0, In - (DateTime.UtcNow - p.At).TotalMilliseconds);
            if (down || left > 0) a.KeyFrames.Add(new LinearDoubleKeyFrame(p.To, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(still ? 0 : left))));
            if (!down) a.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(still ? 0 : left + Back)), new CubicEase { EasingMode = EasingMode.EaseOut }));
            p.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, a); p.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
        // Ours goes next to a transform the template already moves
        public static void Over(UIElement e, params Transform[] mine)
        {
            var g = new TransformGroup(); var old = e.RenderTransform; if (old != null && !old.IsFrozen && old != Transform.Identity) g.Children.Add(old);
            foreach (var t in mine) g.Children.Add(t); e.RenderTransform = g; if (e.RenderTransformOrigin == new Point()) e.RenderTransformOrigin = new Point(0.5, 0.5);
        }
    }

    // When the mouse reaches any button, its icon makes one short move: the gear turns once, other icons wiggle,
    // and words lift a little. It plays once per visit, never in a loop.
    static class Hover
    {
        class Parts { public RotateTransform Turn = new RotateTransform(); public TranslateTransform Lift = new TranslateTransform(); public DateTime Last; }
        static readonly ConditionalWeakTable<UIElement, Parts> made = new ConditionalWeakTable<UIElement, Parts>();
        class Own { public Action Play; public DateTime Last; }
        static readonly ConditionalWeakTable<ButtonBase, Own> own = new ConditionalWeakTable<ButtonBase, Own>();
        // A button that draws its own icon gives its own move
        public static void Set(ButtonBase b, Action play) { own.Remove(b); own.Add(b, new Own { Play = play }); }
        const string Gear = "";

        public static void Install()
        {
            EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.MouseWheelEvent, new System.Windows.Input.MouseWheelEventHandler(Wheel));
            EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.MouseEnterEvent, new System.Windows.Input.MouseEventHandler(delegate(object o, System.Windows.Input.MouseEventArgs e) { Play(o as ButtonBase); }));
        }

        static void Play(ButtonBase b)
        {
            if (b == null || !b.IsEnabled || !SystemParameters.ClientAreaAnimation) return;
            if (b.Name == "BtnMin" || b.Name == "BtnMax" || b.Name == "BtnClose") return; // the window buttons stay still
            Own o; if (own.TryGetValue(b, out o)) { if ((DateTime.UtcNow - o.Last).TotalMilliseconds < 700) return; o.Last = DateTime.UtcNow; o.Play(); return; }
            string glyph; var target = Icon(b, out glyph); if (target == null) return;
            var p = PartsOf(target); if ((DateTime.UtcNow - p.Last).TotalMilliseconds < 500) return; p.Last = DateTime.UtcNow; // a quick pass over many buttons stays calm
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            if (glyph == Gear) p.Turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 180, TimeSpan.FromMilliseconds(650)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop }); // the gear looks the same after half a turn, so it never jumps back
            else if (glyph != null || !(target is ContentPresenter)) p.Turn.BeginAnimation(RotateTransform.AngleProperty, Keys(new[] { 0, -14, 10, -5, 0 }, 460));
            // words in a button stay still (only icons move)
        }
        // ---- the mouse wheel ----
        // WPF moves a fixed 48 pixels for every wheel message, however small: a touchpad or a fine wheel sends many, and the page flies.
        // Here the distance follows the real turn (a full notch is about 48 pixels), and the page glides there.
        class Glide { public double To; public bool On; }
        static readonly ConditionalWeakTable<ScrollViewer, Glide> glides = new ConditionalWeakTable<ScrollViewer, Glide>();
        static void Wheel(object o, System.Windows.Input.MouseWheelEventArgs e)
        {
            var sv = o as ScrollViewer; if (sv == null || e.Handled || sv.ScrollableHeight <= 0 || sv.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled) return;
            var g = glides.GetValue(sv, delegate { return new Glide(); }); double from = g.On ? g.To : sv.VerticalOffset;
            double to = Math.Max(0, Math.Min(sv.ScrollableHeight, from - e.Delta * 0.4)); if ((to == 0 && sv.VerticalOffset == 0) || (to == sv.ScrollableHeight && sv.VerticalOffset >= sv.ScrollableHeight)) { if (!g.On) return; }
            e.Handled = true; g.To = to; if (g.On) return; g.On = true;
            EventHandler step = null; step = delegate
            {
                double now = sv.VerticalOffset, d = g.To - now;
                if (Math.Abs(d) < 0.6 || !sv.IsVisible) { sv.ScrollToVerticalOffset(g.To); g.On = false; System.Windows.Media.CompositionTarget.Rendering -= step; return; }
                sv.ScrollToVerticalOffset(now + d * 0.22);
            };
            System.Windows.Media.CompositionTarget.Rendering += step;
        }
        static DoubleAnimationUsingKeyFrames Keys(int[] v, int ms)
        {
            var k = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            for (int i = 0; i < v.Length; i++) k.KeyFrames.Add(new EasingDoubleKeyFrame(v[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms * i / (v.Length - 1))), new SineEase { EasingMode = EasingMode.EaseInOut }));
            return k;
        }
        // Our transforms go next to any the template already animates (its hover scale keeps working)
        static Parts PartsOf(UIElement e)
        {
            Parts p; if (made.TryGetValue(e, out p)) return p; p = new Parts();
            Press.Over(e, p.Turn, p.Lift); e.RenderTransformOrigin = new Point(0.5, 0.5); made.Add(e, p); return p;
        }
        // The icon inside the button: a glyph, or a drawn shape. Without one, the words.
        static UIElement Icon(ButtonBase b, out string glyph)
        {
            glyph = null; var t = Find<TextBlock>(b, x => !string.IsNullOrEmpty(x.Text) && (x.FontFamily.Source.StartsWith("Segoe MDL2") || x.FontFamily.Source.StartsWith("Segoe Fluent")));
            if (t != null) { glyph = t.Text; return t; }
            var s = Find<System.Windows.Shapes.Path>(b, x => true); if (s != null) { var host = VisualTreeHelper.GetParent(s) as UIElement; return host is Grid && VisualTreeHelper.GetChildrenCount(host) > 1 ? host : s; }
            if (b.Content is string || b.Content is TextBlock) return Find<ContentPresenter>(b, x => true);
            return null; // pictures, cards and tiles have their own hover
        }
        static T Find<T>(DependencyObject d, Func<T, bool> ok) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i); var x = c as T; if (x != null && (!(x is UIElement) || ((UIElement)(object)x).IsVisible) && ok(x)) return x;
                var r = Find(c, ok); if (r != null) return r;
            }
            return null;
        }
    }
}
