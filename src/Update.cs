using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace JesseMode
{
    // The small dark card of the installer and the updater: the logo on the left, one line of text, a thin bar.
    // Before it starts it also shows the choices (folder, desktop shortcut) and its buttons. The X cancels while it works.
    class InstallCard
    {
        public readonly Window W; public readonly StackPanel Extra = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed }; public readonly Button Close; // Extra: the installer fills and shows it
        readonly TextBlock head, note; readonly StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.RightToLeft, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        readonly Grid track = new Grid { Height = 3, Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed }; readonly ScaleTransform fill = new ScaleTransform(0, 1);
        const FlowDirection Rtl = FlowDirection.RightToLeft;
        static Brush C(string s) { var b = (Brush)new BrushConverter().ConvertFromString(s); b.Freeze(); return b; }
        static Color K(string s) { return (Color)ColorConverter.ConvertFromString(s); }

        public InstallCard(string title)
        {
            W = new Window { Title = title, Width = 440 + 2 * Stage.Pad, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.CanMinimize, WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = new FontFamily("Segoe UI"), UseLayoutRounding = true, FlowDirection = FlowDirection.LeftToRight };
            Stage.Round(W);
            var row = new Grid { Margin = new Thickness(14, 14, 24, 14), MinHeight = 86 }; row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition());
            // the program's J, red on a dark tile
            row.Children.Add(new Border { Width = 86, Height = 86, CornerRadius = new CornerRadius(14), Background = C("#1B1F21"), VerticalAlignment = VerticalAlignment.Top, Child = Stage.Mark(48, C("#E80028")) });
            var words = new StackPanel { Margin = new Thickness(18, 8, 0, 0), VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(words, 1);
            head = new TextBlock { FontSize = 15, Foreground = Brushes.White, FlowDirection = Rtl, HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 26, 0) }; words.Children.Add(head);
            words.Children.Add(Extra);
            track.Children.Add(new Rectangle { Fill = C("#1C2022"), RadiusX = 1.5, RadiusY = 1.5 });
            var bar = new LinearGradientBrush(K("#FF8A97"), K("#E80028"), 0); bar.Freeze(); // pale to red, like the bar of the picture
            track.Children.Add(new Rectangle { Fill = bar, RadiusX = 1.5, RadiusY = 1.5, RenderTransform = fill });
            words.Children.Add(track);
            note = new TextBlock { FontSize = 12.5, Foreground = C("#A9B0B3"), FlowDirection = Rtl, HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed }; AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite); words.Children.Add(note);
            words.Children.Add(actions); row.Children.Add(words);
            var root = new Grid { Background = Brushes.Transparent }; root.MouseLeftButtonDown += delegate { try { W.DragMove(); } catch (InvalidOperationException) { } };
            root.Children.Add(row);
            Close = Stage.Cap("M0,0 L9,9 M9,0 L0,9", "إغلاق", true, "#8D9497"); Close.Width = 34; Close.Height = 30; Close.HorizontalAlignment = HorizontalAlignment.Right; Close.Click += delegate { W.Close(); };
            root.Children.Add(Close);
            W.Content = Stage.Frame(C("#30363A"), C("#41484C"), root);
        }
        // The line of the card and the small text under it. Clears the buttons.
        public void Say(string title, string text) { head.Text = title; Note = text; actions.Children.Clear(); actions.Visibility = Visibility.Collapsed; }
        public string Note { set { note.Text = value ?? ""; note.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible; } }
        public Button Add(string text, bool main, Action click)
        {
            var b = new Button { Template = Stage.SoftBox, Content = new TextBlock { Text = text, FontSize = 13.5, FontWeight = main ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Brushes.White }, Background = C(main ? "#E80028" : "#3B4246"), BorderBrush = C(main ? "#E80028" : "#4A5256"), BorderThickness = new Thickness(1), MinWidth = 86, Height = 32, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(actions.Children.Count > 0 ? 8 : 0, 0, 0, 0), Cursor = System.Windows.Input.Cursors.Hand, IsDefault = main };
            AutomationProperties.SetName(b, text); b.Click += delegate { click(); }; actions.Children.Add(b); actions.Visibility = Visibility.Visible; return b;
        }
        // 0 to 1. Below zero hides the bar.
        public void Progress(double v)
        {
            track.Visibility = v < 0 ? Visibility.Collapsed : Visibility.Visible; if (v < 0) v = 0;
            fill.BeginAnimation(ScaleTransform.ScaleXProperty, SystemParameters.ClientAreaAnimation && v > 0 ? new DoubleAnimation(v, TimeSpan.FromMilliseconds(120)) : new DoubleAnimation(v, TimeSpan.Zero));
        }
    }
}

namespace JesseMode
{
    // The window shown when JesseMode is removed: a question, then progress, then done. Light, red and white, rounded like the program.
    class UninstallWindow
    {
        public readonly Window W; readonly TextBlock head, note; public readonly CheckBox Wipe; readonly StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.RightToLeft };
        readonly Border card, track, mark; readonly ScaleTransform fill = new ScaleTransform(0, 1); readonly Image logo; readonly Button close;
        static Brush C(string s) { var b = (Brush)new BrushConverter().ConvertFromString(s); b.Freeze(); return b; }
        const string Red = "#E80028";

        public UninstallWindow(ImageSource icon)
        {
            W = new Window { Title = "Jesse Mode", Width = 470, SizeToContent = SizeToContent.Height, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = new FontFamily("Segoe UI"), UseLayoutRounding = true, FlowDirection = FlowDirection.LeftToRight, Icon = icon };
            var bar = new Grid { Height = 40, Background = Brushes.Transparent, FlowDirection = FlowDirection.LeftToRight }; // caption buttons at the right, like the program
            bar.MouseLeftButtonDown += delegate { try { W.DragMove(); } catch (InvalidOperationException) { } };
            bar.Children.Add(new TextBlock { Text = "Jesse Mode", Foreground = C("#8A8A92"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(22, 0, 22, 0), FlowDirection = FlowDirection.RightToLeft });
            close = Stage.Cap("M0,0 L10,10 M10,0 L0,10", "إغلاق", true, "#6E6E76"); close.HorizontalAlignment = HorizontalAlignment.Right; close.FlowDirection = FlowDirection.LeftToRight;
            close.Click += delegate { W.Close(); }; bar.Children.Add(close);

            var body = new StackPanel { Margin = new Thickness(36, 0, 36, 30) };
            var face = new Grid { Width = 92, Height = 92, HorizontalAlignment = HorizontalAlignment.Center };
            logo = new Image { Source = icon, Width = 92, Height = 92 }; RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.Fant); face.Children.Add(logo);
            mark = new Border { Width = 92, Height = 92, CornerRadius = new CornerRadius(46), Background = C(Red), Visibility = Visibility.Collapsed, Child = new Path { Data = Geometry.Parse("M0,13 L11,24 L32,0"), Stroke = Brushes.White, StrokeThickness = 5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight } };
            face.Children.Add(mark); body.Children.Add(face);
            head = new TextBlock { FontSize = 23, FontWeight = FontWeights.Bold, Foreground = C("#1D1D1F"), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 18, 0, 0) }; body.Children.Add(head);
            note = new TextBlock { FontSize = 14.5, Foreground = C("#6E6E76"), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MinHeight = 20 }; AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite); body.Children.Add(note);
            var cs = new StackPanel(); Wipe = new CheckBox { Content = new TextBlock { Text = "احذف إعداداتي وأصواتي ورياكشناتي أيضًا", FontSize = 14.5, Foreground = C("#1D1D1F"), TextWrapping = TextWrapping.Wrap }, VerticalContentAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand };
            cs.Children.Add(Wipe); cs.Children.Add(new TextBlock { Text = "بدونها تبقى إعداداتك جاهزة إذا ثبّتّ البرنامج مرة أخرى. تسجيلاتك وصورك تبقى في مجلداتها دائمًا.", FontSize = 12.5, Foreground = C("#6E6E76"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(22, 6, 0, 0) });
            card = new Border { Background = C("#F4F4F6"), CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 14, 18, 14), Margin = new Thickness(0, 22, 0, 0), Child = cs }; body.Children.Add(card);
            var tr = new Grid(); tr.Children.Add(new Border { Background = C("#E7E7EC"), CornerRadius = new CornerRadius(3) }); tr.Children.Add(new Border { Background = C(Red), CornerRadius = new CornerRadius(3), RenderTransform = fill, RenderTransformOrigin = new Point(0, 0) });
            track = new Border { Height = 6, Margin = new Thickness(0, 26, 0, 0), Visibility = Visibility.Collapsed, Child = tr, FlowDirection = FlowDirection.LeftToRight }; body.Children.Add(track);
            actions.Margin = new Thickness(0, 24, 0, 0); body.Children.Add(actions);
            var root = new StackPanel { FlowDirection = FlowDirection.RightToLeft }; root.Children.Add(bar); root.Children.Add(body);
            var fr = Stage.Frame(Brushes.White, C("#E1E1E6"), root); ((System.Windows.Media.Effects.DropShadowEffect)fr.Effect).Opacity = 0.18; W.Content = fr;
        }
        public void Ask() { head.Text = "إزالة Jesse Mode؟"; note.Text = "سيُحذف البرنامج واختصاراته من جهازك."; card.Visibility = Visibility.Visible; track.Visibility = Visibility.Collapsed; actions.Children.Clear(); }
        public void Working() { head.Text = "جارٍ إزالة Jesse Mode"; note.Text = "لحظة…"; card.Visibility = Visibility.Collapsed; track.Visibility = Visibility.Visible; actions.Children.Clear(); close.IsEnabled = false; Progress(0.9, 900); }
        public void Done(string error)
        {
            Progress(1, 200); close.IsEnabled = true; actions.Children.Clear(); card.Visibility = Visibility.Collapsed;
            if (error != null) { head.Text = "تعذّرت الإزالة"; note.Text = error; return; }
            head.Text = "تمت إزالة Jesse Mode"; note.Text = "شكرًا لاستخدامك Jesse Mode."; logo.Visibility = Visibility.Collapsed; mark.Visibility = Visibility.Visible;
            mark.RenderTransformOrigin = new Point(0.5, 0.5); var sc = new ScaleTransform(0.6, 0.6); mark.RenderTransform = sc; var a = new DoubleAnimation(1, TimeSpan.FromMilliseconds(380)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } };
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, a); sc.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
        void Progress(double v, int ms) { fill.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(v, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? ms : 1)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }); }
        public Button Add(string text, bool main, Action click)
        {
            var b = new Button { Template = Stage.SoftBox, Content = new TextBlock { Text = text, FontSize = 15, FontWeight = main ? FontWeights.SemiBold : FontWeights.Normal, Foreground = main ? Brushes.White : C("#1D1D1F") }, Background = C(main ? Red : "#EFEFF2"), BorderBrush = C(main ? Red : "#E1E1E6"), BorderThickness = new Thickness(1.5), MinWidth = 120, Padding = new Thickness(22, 10, 22, 11), Margin = new Thickness(5, 0, 5, 0), Cursor = System.Windows.Input.Cursors.Hand, IsDefault = main, IsCancel = !main };
            AutomationProperties.SetName(b, text); b.Click += delegate { click(); }; actions.Children.Add(b); return b;
        }
    }
}
