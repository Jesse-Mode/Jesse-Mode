using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace JesseMode
{
    // A window for any colour: a square for how strong and how bright, a strip for the colour itself,
    // and a strip that lightens it to white or darkens it to black. That strip only changes the result: the point in the square stays where the user put it. The change shows at once; «إلغاء» or a click outside puts the old colour back.
    partial class MainUi
    {
        Action overlayOutside; // set by a window that decides itself what a click outside means

        void PickColor(string start, Action<string> live)
        {
            Color orig; try { orig = (Color)ColorConverter.ConvertFromString(start); } catch (Exception) { orig = Colors.White; }
            double h, s, v, tl = 0; ToHsv(orig, out h, out s, out v); bool typing = false; // tl: -1 black … 0 the colour itself … +1 white
            var p = OpenOverlay(L.T("لون مخصص")); F<StackPanel>("OverlayBody").Width = 500;
            const double W = 260, H = 200, SW = 24;

            var hue = new SolidColorBrush();
            var sq = new Grid { Width = W, Height = H, Cursor = Cursors.Cross, Background = hue, Clip = new RectangleGeometry(new Rect(0, 0, W, H), 10, 10) };
            sq.Children.Add(new Rectangle { Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
            sq.Children.Add(new Rectangle { Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
            var dot = new Grid { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            dot.Children.Add(new Ellipse { Stroke = Brushes.Black, StrokeThickness = 1 }); dot.Children.Add(new Ellipse { Stroke = Brushes.White, StrokeThickness = 2.5, Margin = new Thickness(1) });
            var sqHost = new Grid { Width = W, Height = H }; sqHost.Children.Add(sq); sqHost.Children.Add(dot);

            var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            for (int i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(Hsv(i * 60, 1, 1), i / 6.0));
            var light = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            light.GradientStops.Add(new GradientStop(Colors.White, 0)); var mid = new GradientStop(Colors.Red, 0.5); light.GradientStops.Add(mid); light.GradientStops.Add(new GradientStop(Colors.Black, 1));
            Func<Brush, string, Grid> strip = delegate(Brush fill, string tip)
            {
                var g = new Grid { Width = SW, Height = H, Margin = new Thickness(14, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = tip };
                g.Children.Add(new Border { Background = fill, CornerRadius = new CornerRadius(8), BorderBrush = B("Line"), BorderThickness = new Thickness(1) });
                g.Children.Add(new Border { Height = 8, Margin = new Thickness(-4, 0, -4, 0), VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(4), BorderBrush = Brushes.White, BorderThickness = new Thickness(2.5), Background = Brushes.Transparent, IsHitTestVisible = false, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.8 } });
                return g;
            };
            var hueStrip = strip(rainbow, L.T("اللون")); var lightStrip = strip(light, L.T("أفتح / أغمق") + " · " + L.T("زر الفأرة الأيمن يرجعه للوسط"));

            var now = new Cut { Height = 46, CornerRadius = new CornerRadius(10), BorderBrush = B("Line"), BorderThickness = new Thickness(1) };
            var was = new Cut { Height = 46, CornerRadius = new CornerRadius(10), BorderBrush = B("Line"), BorderThickness = new Thickness(1), Background = new SolidColorBrush(orig), Cursor = Cursors.Hand, ToolTip = L.T("ارجع إلى اللون الأصلي") };
            var hex = new TextBox { Height = 36, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 7, Margin = new Thickness(0, 14, 0, 0) };
            var side = new StackPanel { Width = 120, Margin = new Thickness(18, 0, 0, 0), FlowDirection = L.En ? FlowDirection.LeftToRight : FlowDirection.RightToLeft };
            side.Children.Add(new TextBlock { Text = L.T("الحالي"), Style = S("Sub"), Margin = new Thickness(0, 0, 0, 5) }); side.Children.Add(now);
            side.Children.Add(new TextBlock { Text = L.T("الأصلي"), Style = S("Sub"), Margin = new Thickness(0, 12, 0, 5) }); side.Children.Add(was);
            hex.FlowDirection = FlowDirection.LeftToRight; side.Children.Add(hex);

            Action draw = delegate
            {
                var bs = Hsv(h, s, v); hue.Color = Hsv(h, 1, 1); mid.Color = bs;
                dot.Margin = new Thickness(s * W - 9, (1 - v) * H - 9, 0, 0);
                ((FrameworkElement)hueStrip.Children[1]).Margin = new Thickness(-4, h / 360 * H - 4, -4, 0);
                ((FrameworkElement)lightStrip.Children[1]).Margin = new Thickness(-4, (1 - tl) / 2 * H - 4, -4, 0);
                var c = Mix(bs, tl > 0 ? Colors.White : Colors.Black, Math.Abs(tl)); now.Background = new SolidColorBrush(c); string x = Hex(c);
                if (!typing) { typing = true; hex.Text = x; typing = false; } live(x); // typing: the box must not feed this colour back into the square
            };
            Func<double, double> one = delegate(double d) { return Math.Max(0, Math.Min(1, d)); };
            Drag(sq, delegate(Point at) { s = one(at.X / W); v = one(1 - at.Y / H); draw(); });
            Drag(hueStrip, delegate(Point at) { h = one(at.Y / H) * 359.9; draw(); });
            Drag(lightStrip, delegate(Point at) { tl = Math.Round(one(at.Y / H) * -2 + 1, 2); if (Math.Abs(tl) < 0.04) tl = 0; draw(); }); // snaps back to the colour itself near the middle
            lightStrip.MouseRightButtonUp += delegate { tl = 0; draw(); }; // right click: back to the colour itself
            was.MouseLeftButtonDown += delegate { ToHsv(orig, out h, out s, out v); tl = 0; draw(); };
            hex.TextChanged += delegate
            {
                string x = hex.Text.Trim(); if (typing || !System.Text.RegularExpressions.Regex.IsMatch(x, "^#[0-9a-fA-F]{6}$")) return;
                typing = true; ToHsv((Color)ColorConverter.ConvertFromString(x), out h, out s, out v); tl = 0; draw(); typing = false;
            };

            var row = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18) };
            row.Children.Add(sqHost); row.Children.Add(hueStrip); row.Children.Add(lightStrip); row.Children.Add(side); p.Children.Add(row);
            draw();
            Action cancel = delegate { live(Hex(orig)); CloseOverlay(); };
            Buttons(p, L.T("تم"), delegate { CloseOverlay(); }, L.T("إلغاء"), cancel);
            overlayOutside = cancel;
        }

        // Follows the mouse while the button is held, even outside the element
        static void Drag(FrameworkElement e, Action<Point> at)
        {
            e.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs a) { e.CaptureMouse(); at(a.GetPosition(e)); a.Handled = true; };
            e.MouseMove += delegate(object o, MouseEventArgs a) { if (e.IsMouseCaptured) at(a.GetPosition(e)); };
            e.MouseLeftButtonUp += delegate { e.ReleaseMouseCapture(); };
        }

        static Color Hsv(double h, double s, double v)
        {
            h = (h % 360 + 360) % 360; double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c, r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; } else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
            return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
        }
        static void ToHsv(Color c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            v = max; s = max == 0 ? 0 : d / max;
            if (d == 0) h = 0; else if (max == r) h = 60 * ((g - b) / d % 6); else if (max == g) h = 60 * ((b - r) / d + 2); else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }
        static Color Mix(Color a, Color b, double k) { return Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * k), (byte)Math.Round(a.G + (b.G - a.G) * k), (byte)Math.Round(a.B + (b.B - a.B) * k)); }
        static string Hex(Color c) { return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B); }

        // The logo without its white tile: only the J, on whatever the window's colour is (light or dark)
        static BitmapSource NoTile(BitmapSource src)
        {
            var b = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0); int w = b.PixelWidth, hh = b.PixelHeight, st = w * 4; var px = new byte[st * hh]; b.CopyPixels(px, st, 0);
            int ink = 255; for (int i = 0; i < px.Length; i += 4) if (px[i + 3] > 200 && px[i + 1] < ink) ink = px[i + 1]; // the J's own green: how far from white it is
            double span = Math.Max(40, 255 - ink);
            for (int i = 0; i < px.Length; i += 4)
            {
                double a = Math.Max(0, Math.Min(1, (255 - px[i + 1]) / span)); // a pixel is part J, part white: undo the white
                for (int k = 0; k < 3; k++) px[i + k] = a < 0.004 ? (byte)0 : (byte)Math.Max(0, Math.Min(255, (px[i + k] - (1 - a) * 255) / a));
                px[i + 3] = (byte)(px[i + 3] * a);
            }
            var r = BitmapSource.Create(w, hh, b.DpiX, b.DpiY, PixelFormats.Bgra32, null, px, st); r.Freeze(); return r;
        }
    }
}
