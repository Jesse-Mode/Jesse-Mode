using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace JesseMode
{
    // The black window with a big white J and a thin red line. Used by the installer and by the first sign-in page.
    class Stage
    {
        // traced from assets\logo.png, in its 1024 px grid
        public const string J = "M498,197 L792,197 C804,197 811,206 808,218 L727,603 C697,741 575,835 420,835 C294,835 223,771 223,668 C223,649 225,630 229,613 C233,601 242,592 255,592 L422,592 C434,592 441,600 439,611 C435,638 439,650 465,650 C488,650 501,636 508,604 L553,390 L457,390 C446,390 439,381 441,369 L473,217 C476,206 486,197 498,197 Z";
        public readonly Window W; public readonly TextBlock Head, Status; public readonly StackPanel Actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        // Free space between the J and the line
        public readonly StackPanel Extra = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        readonly Grid line = new Grid { Height = 2 }; readonly Rectangle bar = new Rectangle { HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; readonly TranslateTransform slide = new TranslateTransform(); readonly FlowDirection dir;
        const double Wide = 680;
        static Brush C(string s) { var b = (Brush)new BrushConverter().ConvertFromString(s); b.Freeze(); return b; }

        public Stage(string title, FlowDirection textDir)
        {
            dir = textDir;
            W = new Window { Title = "Jesse Mode", Width = 780, Height = 510, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.CanMinimize, WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Brushes.Black, FlowDirection = FlowDirection.LeftToRight, FontFamily = new FontFamily("Segoe UI"), UseLayoutRounding = true };
            var root = new Grid(); foreach (var h in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto }) root.RowDefinitions.Add(new RowDefinition { Height = h });
            Action<UIElement, int> put = delegate(UIElement e, int r) { Grid.SetRow(e, r); root.Children.Add(e); };

            var top = new Grid { Background = Brushes.Transparent, Height = 60 }; top.MouseLeftButtonDown += delegate { try { W.DragMove(); } catch (InvalidOperationException) { } };
            var name = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(new Border { Width = 28, Height = 28, Background = C("#141414"), Child = Mark(16, Brushes.White) }); name.Children.Add(new TextBlock { Text = title, FontSize = 16, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), FlowDirection = dir }); top.Children.Add(name);
            var ctl = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = Soft ? new Thickness(0) : new Thickness(0, 0, 10, 0), VerticalAlignment = Soft ? VerticalAlignment.Top : VerticalAlignment.Stretch };
            var min = Soft ? Cap("M0,5 L10,5", "Minimize", false, "#A8A8A8") : Plain("M0,5 L11,5", "Minimize"); min.Click += delegate { W.WindowState = WindowState.Minimized; };
            var x = Soft ? Cap("M0,0 L10,10 M10,0 L0,10", "Close", true, "#A8A8A8") : Plain("M0,0 L11,11 M11,0 L0,11", "Close"); x.Click += delegate { W.Close(); }; ctl.Children.Add(min); ctl.Children.Add(x); top.Children.Add(ctl); put(top, 0);

            Head = new TextBlock { FontSize = 23, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(40, 14, 40, 0), FlowDirection = dir }; put(Head, 1);
            put(Mark(150, Brushes.White), 2); Extra.Margin = new Thickness(0, 0, 0, 26); put(Extra, 3);
            line.Margin = new Thickness(50, 0, 50, 0); line.Children.Add(new Rectangle { Fill = C("#333333") }); bar.Fill = C("#E80028"); bar.RenderTransform = slide; line.ClipToBounds = true; line.Children.Add(bar); put(line, 4);
            var foot = new Grid { Height = 84, Margin = new Thickness(52, 0, 50, 0) }; foot.ColumnDefinitions.Add(new ColumnDefinition()); foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Status = new TextBlock { FontSize = 15, Foreground = C("#BDBDBD"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 20, 0), FlowDirection = dir }; AutomationProperties.SetLiveSetting(Status, AutomationLiveSetting.Polite);
            foot.Children.Add(Status); Grid.SetColumn(Actions, 1); foot.Children.Add(Actions); put(foot, 5);
            if (!Soft) { W.Content = new Border { Background = Brushes.Black, BorderBrush = C("#262626"), BorderThickness = new Thickness(1), Child = root }; return; }
            Head.FontWeight = FontWeights.SemiBold;
            line.Height = 6; foreach (var r in new[] { (Rectangle)line.Children[0], bar }) { r.RadiusX = 3; r.RadiusY = 3; }
            line.SizeChanged += delegate { line.Clip = new RectangleGeometry(new Rect(0, 0, line.ActualWidth, line.ActualHeight), 3, 3); }; // the sliding piece stays inside the rounded track
            Round(W); W.Width += 2 * Pad; W.Height += 2 * Pad; W.Content = Frame(Brushes.Black, C("#262626"), root);
        }
        // The installer, updater and uninstaller look like the program: rounded window with a shadow, caption buttons that turn red,
        // rounded buttons that glow red and grow a little under the mouse. Their own colours stay. The sign-in page keeps the old look.
        public static bool Soft;
        public const double Pad = 16; // room around the rounded window for its shadow
        public static Border Frame(Brush back, Brush edge, UIElement child)
        {
            return new Border { Background = back, BorderBrush = edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Margin = new Thickness(Pad), Child = child, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = 0.3 } };
        }
        public static void Round(Window w) { w.WindowStyle = WindowStyle.None; w.AllowsTransparency = true; w.Background = Brushes.Transparent; }
        // Shaded under the mouse (a middle grey shows on dark, light and red), and it goes in while it is pressed
        static string Scale(string to, string at)
        {
            string s = "<BeginStoryboard><Storyboard>"; foreach (var x in new[] { "ScaleX", "ScaleY" }) s += "<DoubleAnimation Storyboard.TargetName='sc' Storyboard.TargetProperty='" + x + "' To='" + to + "' Duration='" + at + "'/>"; return s + "</Storyboard></BeginStoryboard>";
        }
        static readonly string Dip = "<Trigger.EnterActions>" + Scale("0.96", "0:0:0.07") + "</Trigger.EnterActions><Trigger.ExitActions>" + Scale("1", "0:0:0.15") + "</Trigger.ExitActions>";
        static ControlTemplate SoftT(string radius, bool cap)
        {
            string hover = cap ? "<Setter TargetName='b' Property='Background' Value='#E80028'/><Setter Property='Foreground' Value='White'/>" : "<Setter TargetName='h' Property='Opacity' Value='0.2'/>";
            return (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>"
                + "<Grid RenderTransformOrigin='0.5,0.5'><Grid.RenderTransform><ScaleTransform x:Name='sc'/></Grid.RenderTransform><Border x:Name='b' CornerRadius='" + radius + "' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>"
                + "<Border x:Name='h' CornerRadius='" + radius + "' Background='#808080' Opacity='0' IsHitTestVisible='False'/></Grid>"
                + "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'>" + hover + "</Trigger>"
                + "<Trigger Property='IsPressed' Value='True'><Setter TargetName='h' Property='Opacity' Value='0.4'/>" + (cap ? "" : Dip) + "</Trigger>"
                + (cap ? "" : "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#E80028'/></Trigger>")
                + "<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
        }
        public static readonly ControlTemplate SoftBox = SoftT("10", false), CapMid = SoftT("0", true), CapEnd = SoftT("0,9,0,0", true);
        // A caption button like the program's (46 wide, red under the mouse). The last one sits in the rounded corner.
        public static Button Cap(string icon, string name, bool end, string color)
        {
            var p = new Path { Data = Geometry.Parse(icon), StrokeThickness = 1.3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            p.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
            var b = new Button { Template = end ? CapEnd : CapMid, Width = 46, Height = 40, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = C(color), Focusable = false, Content = p, VerticalAlignment = VerticalAlignment.Top, ToolTip = name };
            AutomationProperties.SetName(b, name); return b;
        }
        public static Path Mark(double h, Brush b) { return new Path { Data = Geometry.Parse(J), Fill = b, Stretch = Stretch.Uniform, Height = h, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }

        static readonly ControlTemplate Box = (ControlTemplate)XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}' RenderTransformOrigin='0.5,0.5'><Border.RenderTransform><ScaleTransform x:Name='sc'/></Border.RenderTransform><Grid><Rectangle x:Name='h' Fill='White' Opacity='0' Margin='-40'/><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Grid></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='h' Property='Opacity' Value='0.12'/></Trigger><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='White'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='h' Property='Opacity' Value='0.22'/>" + Dip + "</Trigger><Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
        internal static Button Plain(string icon, string name)
        {
            var b = new Button { Template = Box, Width = 40, Height = 40, Background = Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, ClipToBounds = true, Focusable = false, Content = new Path { Data = Geometry.Parse(icon), Stroke = C("#A8A8A8"), StrokeThickness = 1.3 } }; AutomationProperties.SetName(b, name); return b;
        }
        // The outlined button of this window. With a picture it is wide, for choosing how to sign in.
        public Button Add(Panel p, string text, string back, UIElement icon, Action click) { return Make(dir, p, text, back, icon, click); }
        public static Button Make(FlowDirection dir, Panel p, string text, string back, UIElement icon, Action click)
        {
            var t = new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, FlowDirection = dir }; object c = t;
            if (icon != null) { t.Margin = new Thickness(12, 0, 0, 0); var s = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = dir }; s.Children.Add(icon); s.Children.Add(t); c = s; }
            var b = new Button { Template = Soft ? SoftBox : Box, Content = c, MinWidth = icon != null ? 235 : 108, Height = icon != null ? 50 : 42, Padding = new Thickness(16, 0, 16, 0), Background = back == null ? Brushes.Transparent : C(back), BorderBrush = back == null ? C("#B0B0B0") : C(back), BorderThickness = new Thickness(1.5), ClipToBounds = !Soft, Cursor = Cursors.Hand, Margin = new Thickness(p.Children.Count > 0 ? 12 : 0, 0, 0, 0) };
            AutomationProperties.SetName(b, text); b.Click += delegate { click(); }; p.Children.Add(b); return b;
        }
        public static Button Link(FlowDirection dir, Panel p, string text, Action click)
        {
            var b = new Button { Template = Box, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(1), ClipToBounds = true, Padding = new Thickness(10, 5, 10, 5), Cursor = Cursors.Hand, Content = new TextBlock { Text = text, FontSize = 14, Foreground = C("#A8A8A8"), FlowDirection = dir } };
            AutomationProperties.SetName(b, text); b.Click += delegate { click(); }; p.Children.Add(b); return b;
        }
        // 0 to 1. Below zero: busy, with no known end.
        public void Progress(double v)
        {
            slide.BeginAnimation(TranslateTransform.XProperty, null); bar.BeginAnimation(FrameworkElement.WidthProperty, null); slide.X = 0;
            if (v >= 0) { bar.Width = Wide * Math.Min(1, v); return; }
            bar.Width = Wide * 0.28; if (SystemParameters.ClientAreaAnimation) slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-Wide * 0.28, Wide, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever });
        }
        public void Clear() { Extra.Children.Clear(); Actions.Children.Clear(); Status.Text = ""; Progress(0); }
    }
}
