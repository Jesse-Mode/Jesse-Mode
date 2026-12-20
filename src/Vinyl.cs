using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace JesseMode
{
    // A vinyl record: a black disc with grooves, a red label and a gold centre. It turns while its sound plays.
    // With Ring, a dashed circle goes round it with scissors on it (the One Sound circles).
    // The light on the record does not turn with it, like a real reflection; the marks on the label do, so the turning shows.
    class Vinyl : Grid
    {
        readonly RotateTransform turn = new RotateTransform();
        readonly FrameworkElement face;
        bool spinning;

        public Vinyl(bool ring)
        {
            IsHitTestVisible = true; SnapsToDevicePixels = false; FlowDirection = FlowDirection.LeftToRight; // the J reads the same way in Arabic
            double inset = ring ? 0.06 : 0; // the record sits inside the dashed circle
            face = new Face { Inset = inset, RenderTransform = turn, RenderTransformOrigin = new Point(0.5, 0.5) };
            Children.Add(face);
            Children.Add(new Sheen { Inset = inset });
            if (ring) Children.Add(new Ring());
        }

        // Turning at about 33 turns a minute. Stopping slows it down to rest instead of freezing it.
        public bool Spinning
        {
            get { return spinning; }
            set
            {
                if (value == spinning) return; spinning = value;
                double now = turn.Angle % 360;
                if (!SystemParameters.ClientAreaAnimation) { turn.BeginAnimation(RotateTransform.AngleProperty, null); turn.Angle = now; return; }
                if (value)
                    turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(now, now + 360, TimeSpan.FromSeconds(1.8)) { RepeatBehavior = RepeatBehavior.Forever });
                else
                {
                    var a = new DoubleAnimation(now, now + 50, TimeSpan.FromMilliseconds(700)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                    a.Completed += delegate { if (spinning) return; double at = turn.Angle; turn.BeginAnimation(RotateTransform.AngleProperty, null); turn.Angle = at % 360; };
                    turn.BeginAnimation(RotateTransform.AngleProperty, a);
                }
            }
        }

        static Brush Solid(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
        static Pen Line(Brush b, double t) { var p = new Pen(b, t); p.Freeze(); return p; }

        // The J of the logo on the label: its shape only (white is drawn through it). Set once at start.
        public static ImageSource Logo;

        // The turning part: disc, grooves, the red label with the white J
        class Face : FrameworkElement
        {
            public double Inset;
            static readonly Brush Black, Label, Shade = Solid(0xFF, 0x7A, 0x06, 0x14), White = Solid(0xFF, 0xFF, 0xFF, 0xFF), Edge = Solid(0xFF, 0x0A, 0x0A, 0x0B);
            static readonly Pen Groove = Line(Solid(0x60, 0x34, 0x30, 0x2E), 0.6), Gap = Line(Solid(0xA0, 0x48, 0x40, 0x3C), 1.1), Rim = Line(Solid(0xFF, 0x3A, 0x3A, 0x3C), 1);
            static Face()
            {
                var k = new RadialGradientBrush(Color.FromRgb(0x16, 0x14, 0x14), Color.FromRgb(0x05, 0x05, 0x05)); k.Freeze(); Black = k;
                var l = new LinearGradientBrush(Color.FromRgb(0xE4, 0x1E, 0x34), Color.FromRgb(0xA0, 0x0A, 0x1C), new Point(0.25, 0), new Point(0.75, 1)); l.Freeze(); Label = l;
            }
            protected override void OnRender(DrawingContext dc)
            {
                double s = Math.Min(ActualWidth, ActualHeight); if (s < 8) return;
                var c = new Point(ActualWidth / 2, ActualHeight / 2); double r = s / 2 * (1 - 2 * Inset);
                dc.DrawEllipse(Black, Rim, c, r - 0.5, r - 0.5);
                double lr = r * 0.4; // the label
                // grooves, with a few wider gaps between songs
                double step = Math.Max(1.6, r * 0.024);
                int i = 0; for (double g = lr * 1.16; g < r * 0.96; g += step, i++) dc.DrawEllipse(null, i % 7 == 3 ? Gap : Groove, c, g, g);
                dc.DrawEllipse(Edge, null, c, lr * 1.07, lr * 1.07); // the dark ring round the label
                dc.DrawEllipse(Label, null, c, lr, lr);
                if (Logo == null) { dc.DrawEllipse(White, null, c, Math.Max(1.2, r * 0.03), Math.Max(1.2, r * 0.03)); return; }
                // the white J with a dark red shadow, like a printed label; it turns with the record, so the turning shows
                double j = lr * 1.05; var box = new Rect(c.X - j / 2, c.Y - j / 2, j, j);
                double off = Math.Max(1, lr * 0.05);
                var sh = new ImageBrush(Logo) { Stretch = Stretch.Uniform }; // a mask fits the shape it is drawn on
                dc.PushOpacityMask(sh); dc.DrawRectangle(Shade, null, new Rect(box.X + off, box.Y + off, j, j)); dc.Pop();
                var fg = new ImageBrush(Logo) { Stretch = Stretch.Uniform };
                dc.PushOpacityMask(fg); dc.DrawRectangle(White, null, box); dc.Pop();
            }
        }

        // The light on the record, which stays still while it turns: two warm streaks, top left and bottom right
        class Sheen : FrameworkElement
        {
            public double Inset;
            static readonly Brush Light;
            static Sheen()
            {
                var b = new LinearGradientBrush { StartPoint = new Point(0.08, 0.1), EndPoint = new Point(0.92, 0.9) };
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xB0, 0x80, 0x60), 0.0));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0x58, 0xB0, 0x80, 0x60), 0.2));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xB0, 0x80, 0x60), 0.4));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xB0, 0x80, 0x60), 0.6));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0x48, 0xB0, 0x80, 0x60), 0.8));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xB0, 0x80, 0x60), 1.0));
                b.Freeze(); Light = b;
            }
            public Sheen() { IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext dc)
            {
                double s = Math.Min(ActualWidth, ActualHeight); if (s < 8) return;
                var c = new Point(ActualWidth / 2, ActualHeight / 2); double r = s / 2 * (1 - 2 * Inset), lr = r * 0.4;
                var g = new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(c, r, r), new EllipseGeometry(c, lr * 1.07, lr * 1.07));
                dc.DrawGeometry(Light, null, g);
            }
        }

        // The dashed circle round the record and the scissors on it, top right, cutting along the line
        class Ring : FrameworkElement
        {
            public Ring() { IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext dc)
            {
                double s = Math.Min(ActualWidth, ActualHeight); if (s < 8) return;
                var c = new Point(ActualWidth / 2, ActualHeight / 2); double r = s / 2 - Math.Max(1.5, s * 0.012);
                var ink = (Brush)TryFindResource("Text") ?? Brushes.Black; double t = Math.Max(1.4, s * 0.011);
                var dash = new Pen(ink, t) { DashStyle = new DashStyle(new[] { 3.2, 2.4 }, 0), DashCap = PenLineCap.Flat };
                dc.DrawEllipse(null, dash, c, r, r); // a whole dashed circle round the record
            }
        }
    }
}
