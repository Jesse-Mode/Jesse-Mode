using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace JesseMode
{
    // A right click on a reaction plays it after a few seconds, with a countdown over its picture.
    // A second right click, or a left click, cancels the wait.
    partial class MainUi
    {
        class Wait { public DispatcherTimer T; public FrameworkElement Face; public Grid Host; }
        readonly Dictionary<string, Grid> laterHosts = new Dictionary<string, Grid>();
        readonly Dictionary<string, Wait> waits = new Dictionary<string, Wait>();

        void PlayLater(Sound s)
        {
            if (waits.ContainsKey(s.Id)) { CancelLater(s.Id); return; }
            int left = st.DelaySec; var w0 = new Wait(); waits[s.Id] = w0;
            Grid host; if (laterHosts.TryGetValue(s.Id, out host)) { w0.Host = host; w0.Face = Countdown(host, s.Id, left); }
            var num = w0.Face == null ? null : (TextBlock)((Grid)w0.Face).Children[2];
            w0.T = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            w0.T.Tick += delegate
            {
                left--;
                if (left > 0) { if (num != null) { num.Text = left.ToString(); Fx.Pop(num, 0.6); } return; }
                CancelLater(s.Id); PlaySound(s);
            };
            w0.T.Start();
        }
        void CancelLater(string id)
        {
            Wait w0; if (!waits.TryGetValue(id, out w0)) return; waits.Remove(id); w0.T.Stop();
            if (w0.Face != null && w0.Host != null) { var f = w0.Face; var h = w0.Host; var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160)); a.Completed += delegate { h.Children.Remove(f); }; f.BeginAnimation(UIElement.OpacityProperty, a); }
        }

        // A dark circle over the picture: a ring that empties over the whole wait, and the seconds left in the middle
        FrameworkElement Countdown(Grid host, string id, int secs)
        {
            Disc pic = null; foreach (var c in host.Children) { var b = c as Button; var sp = b == null ? null : b.Content as StackPanel; if (sp != null && sp.Children.Count > 0) pic = sp.Children[0] as Disc; }
            double size = pic != null ? pic.ActualWidth : 78; Point at = pic != null && pic.IsVisible ? pic.TranslatePoint(new Point(0, 0), host) : new Point((host.ActualWidth - size) / 2, 10);
            var cardM = pic != null ? ((FrameworkElement)host.Children[0]).Margin : new Thickness(); var g = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(cardM.Left, at.Y, cardM.Right, 0), IsHitTestVisible = false, FlowDirection = FlowDirection.LeftToRight };
            g.Children.Add(new Ellipse { Fill = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)) });
            double th = 4, len = Math.PI * (size - th) / th; // dash lengths are in stroke widths
            var ring = new Ellipse { Stroke = B("RedHi"), StrokeThickness = th, StrokeDashArray = new DoubleCollection { len, len }, StrokeDashCap = PenLineCap.Flat, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(-90) };
            ring.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(0, len, TimeSpan.FromSeconds(secs)));
            g.Children.Add(ring);
            var num = new TextBlock { Text = secs.ToString(), Foreground = Brushes.White, FontSize = size * 0.42, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5) };
            g.Children.Add(num); host.Children.Add(g); Fx.Pop(g, 0.7); Fx.Pop(num, 0.6);
            return g;
        }
    }
}
