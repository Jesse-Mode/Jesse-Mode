using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace JesseMode
{
    // The first-run tour on screen: a small bubble with an arrow at the thing to click, the rest a little darker.
    // Each step moves on when that thing is clicked; Skip ends it. It never blocks the app: only the bubble takes clicks.
    partial class MainUi
    {
        bool tourPending; int tourAt = -1; Tour.Step[] tourSteps; DispatcherTimer tourT; FrameworkElement tourOn; object tourTake0;
        readonly Dictionary<string, FrameworkElement> tourMarks = new Dictionary<string, FrameworkElement>(); // the mic settings' parts, which have no names
        Border tourBubble; TextBlock tourText, tourCount; Button tourSkip; StackPanel tourExtra; Path tourDim; Polygon tourArrow;

        void StartTour()
        {
            var c = F<Canvas>("TourLayer"); if (tourBubble == null) BuildTour(c);
            tourSteps = Tour.Steps; c.Visibility = Visibility.Visible;
            if (tourT == null) { tourT = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; tourT.Tick += delegate { TourTick(); }; }
            TourShow(0); tourT.Start();
        }

        void BuildTour(Canvas c)
        {
            tourDim = new Path { Fill = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), IsHitTestVisible = false };
            tourArrow = new Polygon { Fill = B("Panel"), Stroke = B("RedHi"), StrokeThickness = 1, IsHitTestVisible = false };
            tourText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
            tourCount = new TextBlock { Style = S("Sub"), VerticalAlignment = VerticalAlignment.Center };
            var skip = tourSkip = new Button { Content = L.T("تخطي"), Padding = new Thickness(14, 5, 14, 5) }; skip.Click += delegate { if (tourAt >= 0) TourShow(tourAt + 1); }; // skips this step only; the last one ends the tour
            var foot = new DockPanel(); DockPanel.SetDock(skip, Dock.Right); foot.Children.Add(skip); foot.Children.Add(tourCount);
            tourExtra = new StackPanel(); var sp = new StackPanel(); sp.Children.Add(tourText); sp.Children.Add(tourExtra); sp.Children.Add(foot);
            tourBubble = new Border { Background = B("Panel"), BorderBrush = B("RedHi"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 14, 16, 12), Width = 300, Child = sp };
            c.Children.Add(tourDim); c.Children.Add(tourBubble); c.Children.Add(tourArrow); // the arrow over the bubble's edge
        }

        void TourShow(int i)
        {
            TourDetach();
            // a step whose switch is already where it should be is passed over: clicking it would turn it off
            while (i < tourSteps.Length && (tourSteps[i].Target == "BarPower" && st.VoiceOn || tourSteps[i].Target == "BarHear" && st.HearMyself)) i++;
            if (i >= tourSteps.Length) { TourEnd(true); return; }
            tourAt = i; tourText.Text = tourSteps[i].Text; tourCount.Text = (i + 1) + L.T(" من ") + tourSteps.Length; tourTake0 = micTake;
            TourCard(tourSteps[i].Target.StartsWith("tip:"));
            TourTick();
        }

        // A tip is a wider card with pictures: the wheel itself, and how to set the game screen so the wheel shows over it
        void TourCard(bool tip)
        {
            tourExtra.Children.Clear(); tourBubble.Width = tip ? 480 : 300; tourSkip.Content = L.T(tip ? "فهمت" : "تخطي");
            if (!tip) return;
            string key = KeyText("act:wheel"); tourText.Text = string.Format(tourText.Text, key == "" ? L.T("اختصار العجلة (من الإعدادات)") : "\u200E" + key + "\u200E");
            tourExtra.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(0x17, 0x15, 0x20)), CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(6), FlowDirection = FlowDirection.LeftToRight, Child = WheelPreview(200) });
            tourExtra.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 12, 0, 8), Text = L.T("الأفضل أن تضبط وضع الشاشة في اللعبة على Windowed Fullscreen حتى تظهر العجلة فوق اللعبة:") });
            var pic = new Image { Source = Splash.Img("game-window.png"), Width = 420, Margin = new Thickness(0, 0, 0, 12), FlowDirection = FlowDirection.LeftToRight }; RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.Fant);
            tourExtra.Children.Add(pic);
        }

        FrameworkElement TourTarget(Tour.Step s)
        {
            FrameworkElement e = null; Button b;
            if (s.Target.StartsWith("tip:")) return null;
            if (s.Target.StartsWith("voice:")) { if (voiceCards.TryGetValue(s.Target.Substring(6), out b)) e = b; }
            else if (s.Target.StartsWith("mic:")) tourMarks.TryGetValue(s.Target, out e);
            else e = F<FrameworkElement>(s.Target);
            return e != null && e.IsVisible && e.ActualWidth > 0 ? e : null;
        }

        void TourTick()
        {
            if (tourAt < 0) return;
            var c = F<Canvas>("TourLayer");
            if (F<Grid>("Overlay").Visibility == Visibility.Visible) { c.Visibility = Visibility.Hidden; return; } // a dialog (the headphones warning, the ready-made settings): back after it
            c.Visibility = Visibility.Visible;
            var s = tourSteps[tourAt];
            if (s.Target == "mic:test" && micTake != null && !ReferenceEquals(micTake, tourTake0) && !eng.Recording) { TourShow(tourAt + 1); return; } // moves on once the recording is there
            if (s.Target == "mic:set" && mixTab == "mic") { TourShow(tourAt + 1); return; } // the mic settings are already open
            var t = TourTarget(s);
            if (t != tourOn)
            {
                TourDetach(); tourOn = t;
                if (t != null) { if (s.Target.StartsWith("voice:")) t.BringIntoView(); if (s.Target != "mic:test") { t.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, (RoutedEventHandler)TourClick, true); var rb = t as RadioButton; if (rb != null) rb.Checked += TourClick; } }
            }
            double W = c.ActualWidth, H = c.ActualHeight; if (W <= 0 || H <= 0) return;
            var box = new Tour.Box();
            if (t != null) try { var r = t.TransformToVisual(c).TransformBounds(new Rect(0, 0, t.ActualWidth, t.ActualHeight)); box = new Tour.Box { X = r.X, Y = r.Y, W = r.Width, H = r.Height }; } catch (InvalidOperationException) { }
            tourBubble.Measure(new Size(tourBubble.Width, double.PositiveInfinity)); var bs = tourBubble.DesiredSize;
            Tour.Side side; var p = Tour.Place(box, bs.Width, bs.Height, W, H, out side);
            Canvas.SetLeft(tourBubble, p.X); Canvas.SetTop(tourBubble, p.Y);
            var full = new RectangleGeometry(new Rect(0, 0, W, H));
            tourDim.Data = box.Empty ? (Geometry)full : new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(new Rect(box.X - 6, box.Y - 6, box.W + 12, box.H + 12), 10, 10));
            tourArrow.Visibility = side == Tour.Side.None ? Visibility.Collapsed : Visibility.Visible; if (side == Tour.Side.None) return;
            // the arrow leaves the bubble's edge facing the target, level with the target's middle (kept off the rounded corners)
            double cy = Math.Max(p.Y + 16, Math.Min(p.Y + p.H - 16, box.Y + box.H / 2)), cx = Math.Max(p.X + 16, Math.Min(p.X + p.W - 16, box.X + box.W / 2));
            var pts = new PointCollection();
            if (side == Tour.Side.Left) { pts.Add(new Point(p.X + p.W - 1, cy - 9)); pts.Add(new Point(p.X + p.W + 10, cy)); pts.Add(new Point(p.X + p.W - 1, cy + 9)); }
            else if (side == Tour.Side.Right) { pts.Add(new Point(p.X + 1, cy - 9)); pts.Add(new Point(p.X - 10, cy)); pts.Add(new Point(p.X + 1, cy + 9)); }
            else if (side == Tour.Side.Below) { pts.Add(new Point(cx - 9, p.Y + 1)); pts.Add(new Point(cx, p.Y - 10)); pts.Add(new Point(cx + 9, p.Y + 1)); }
            else { pts.Add(new Point(cx - 9, p.Y + p.H - 1)); pts.Add(new Point(cx, p.Y + p.H + 10)); pts.Add(new Point(cx + 9, p.Y + p.H - 1)); }
            tourArrow.Points = pts;
        }

        // the click does its own work first (opens the page, picks the voice), then the next step shows
        void TourClick(object o, RoutedEventArgs e) { int at = tourAt; w.Dispatcher.BeginInvoke(new Action(delegate { if (tourAt == at) TourShow(at + 1); }), DispatcherPriority.Background); }

        void TourDetach() { if (tourOn != null) { tourOn.RemoveHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, (RoutedEventHandler)TourClick); var rb = tourOn as RadioButton; if (rb != null) rb.Checked -= TourClick; } tourOn = null; } // a click, a key or a screen reader all move it on

        void TourEnd(bool done)
        {
            TourDetach(); tourAt = -1; if (tourT != null) tourT.Stop(); F<Canvas>("TourLayer").Visibility = Visibility.Collapsed;
            if (done) ShowToast(L.T("انتهت الجولة. استمتع!"));
        }
    }
}
