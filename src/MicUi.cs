using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Media;

namespace JesseMode
{
    // Equalizer graph: drag a point to change it, mouse wheel for its width, double click to reset it
    public class EqGraph : FrameworkElement
    {
        static readonly Color[] Cols = C("#E80028", "#FF6A2B", "#FF9F1C", "#FFD166", "#B8E04A", "#3DDC84", "#2EC4B6", "#4CA8FF", "#8F7BFF", "#E45CD8");
        static Color[] C(params string[] s) { return s.Select(x => (Color)ColorConverter.ConvertFromString(x)).ToArray(); }
        static SolidColorBrush Br(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }
        // read once, after Pal has chosen light or dark
        static readonly bool Dk = Pal.Dark;
        static readonly Brush Dim = Br(Dk ? "#A3A4AB" : "#6E6E76"), Txt = Br(Dk ? "#ECECEF" : "#1D1D1F"), Back = Br(Dk ? "#1E1F22" : "#FAFAFB"), Band = Br(Dk ? "#26272B" : "#F0F0F3"), Tip = Br(Dk ? "#E62F3035" : "#F2FFFFFF"); static readonly Pen Grid = P(Dk ? "#34353A" : "#E3E3E8"), Mid = P(Dk ? "#5B2A32" : "#F2B6C0"), Curve = new Pen(Br("#E80028"), 2.5);
        static Pen P(string c) { var p = new Pen(Br(c), 1); p.Freeze(); return p; }
        static readonly Typeface Face = new Typeface("Segoe UI");
        internal MicSet Set; public event Action Changed; int drag = -1, hover = -1; readonly Peak pk = new Peak();
        public int Focused { get { return drag >= 0 ? drag : hover; } }
        public EqGraph() { FlowDirection = FlowDirection.LeftToRight; Focusable = true; Cursor = Cursors.Hand; ClipToBounds = true; }
        const double L0 = 40, T0 = 26, B0 = 24, R0 = 14, MaxDb = 15;
        double W { get { return Math.Max(10, RenderSize.Width - L0 - R0); } }
        double H { get { return Math.Max(10, RenderSize.Height - T0 - B0); } }
        double X(double f) { return L0 + W * Math.Log10(f / 20) / 3; }
        double Y(double db) { return T0 + H * (MaxDb - db) / (2 * MaxDb); }
        static string Hz(double f) { return f >= 1000 ? (f / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k" : f.ToString("0"); }
        void Text(DrawingContext dc, string s, double size, Brush b, double x, double y, int al, bool bold)
        {
            var t = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, b); if (bold) t.SetFontWeight(FontWeights.SemiBold);
            dc.DrawText(t, new Point(al == 0 ? x : al == 1 ? x - t.Width / 2 : x - t.Width, y - t.Height / 2));
        }
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Back, null, new Rect(RenderSize)); if (Set == null || RenderSize.Width < 100) return;
            string[] n = { "SUB BASS", "BASS", "LOW MIDS", "MID RANGE", "UPPER MIDS", "HIGHS" }; double[] e = { 20, 60, 250, 500, 2000, 6000, 20000 };
            for (int i = 0; i < 6; i++) { double a = X(e[i]), z = X(e[i + 1]); if (i % 2 == 0) dc.DrawRectangle(Band, null, new Rect(a, T0, z - a, H)); Text(dc, n[i], 10, Dim, (a + z) / 2, T0 / 2, 1, true); }
            for (int d = -12; d <= 12; d += 6) { dc.DrawLine(d == 0 ? Mid : Grid, new Point(L0, Y(d)), new Point(L0 + W, Y(d))); Text(dc, (d > 0 ? "+" : "") + d, 10.5, Dim, L0 - 7, Y(d), 2, false); }
            foreach (double f in new[] { 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000.0 }) Text(dc, Hz(f), 10.5, Dim, X(f), T0 + H + B0 / 2, f > 15000 ? 2 : 1, false);
            int steps = (int)(W / 3); var tot = new double[steps + 1]; dc.PushOpacity(Set.EqOn ? 1 : .35);
            for (int b = 0; b < MicSet.Bands; b++)
            {
                if (Math.Abs(Set.G[b]) < .05) continue; pk.Set(Set.F[b], Set.G[b], Set.Q[b]); var one = new StreamGeometry();
                using (var g = one.Open()) { g.BeginFigure(new Point(L0, Y(0)), true, true); for (int i = 0; i <= steps; i++) { double v = pk.Db(20 * Math.Pow(1000, (double)i / steps)); tot[i] += v; g.LineTo(new Point(L0 + W * i / steps, Y(v)), false, false); } g.LineTo(new Point(L0 + W, Y(0)), false, false); }
                var c = Cols[b]; dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(38, c.R, c.G, c.B)), null, one);
            }
            var line = new StreamGeometry(); using (var g = line.Open()) for (int i = 0; i <= steps; i++) { var p = new Point(L0 + W * i / steps, Y(Math.Max(-MaxDb, Math.Min(MaxDb, tot[i])))); if (i == 0) g.BeginFigure(p, false, false); else g.LineTo(p, true, true); }
            dc.DrawGeometry(null, Curve, line);
            for (int b = 0; b < MicSet.Bands; b++)
            {
                var p = new Point(X(Set.F[b]), Y(Set.G[b])); bool hot = b == Focused; if (hot) dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(70, Cols[b].R, Cols[b].G, Cols[b].B)), null, p, 15, 15);
                dc.DrawEllipse(new SolidColorBrush(Cols[b]), new Pen(Brushes.Black, 2), p, hot ? 10 : 8.5, hot ? 10 : 8.5); Text(dc, (b + 1).ToString(), 9, Brushes.Black, p.X, p.Y, 1, true);
            }
            dc.Pop();
            if (Focused >= 0) { int b = Focused; string s = Hz(Set.F[b]) + " Hz   " + Set.G[b].ToString("+0.0;-0.0;0", CultureInfo.InvariantCulture) + " dB   Q " + Set.Q[b].ToString("0.0", CultureInfo.InvariantCulture); double tx = Math.Min(L0 + W - 130, Math.Max(L0, X(Set.F[b]) - 65)), ty = Y(Set.G[b]) > T0 + 46 ? Y(Set.G[b]) - 40 : Y(Set.G[b]) + 18; dc.DrawRoundedRectangle(Tip, Grid, new Rect(tx, ty, 140, 22), 5, 5); Text(dc, s, 11, Txt, tx + 70, ty + 11, 1, false); }
        }
        int Hit(Point p) { int r = -1; double best = 18 * 18; for (int b = 0; b < MicSet.Bands; b++) { double dx = X(Set.F[b]) - p.X, dy = Y(Set.G[b]) - p.Y, d = dx * dx + dy * dy; if (d < best) { best = d; r = b; } } return r; }
        void Fire() { InvalidateVisual(); if (Changed != null) Changed(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (Set == null) return; int h = Hit(e.GetPosition(this)); e.Handled = true; if (h < 0) return;
            if (e.ClickCount == 2) { Set.G[h] = 0; Set.F[h] = MicSet.DefF()[h]; Set.Q[h] = MicSet.DefQ()[h]; Fire(); return; }
            drag = h; CaptureMouse(); InvalidateVisual();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Set == null) return; var p = e.GetPosition(this);
            if (drag < 0) { int h = Hit(p); if (h != hover) { hover = h; InvalidateVisual(); } return; }
            // a point stays between its neighbours
            double f = 20 * Math.Pow(1000, (p.X - L0) / W), lo = drag == 0 ? 20 : Set.F[drag - 1] * 1.05, hi = drag == MicSet.Bands - 1 ? 20000 : Set.F[drag + 1] / 1.05;
            Set.F[drag] = Math.Round(Math.Max(lo, Math.Min(hi, f))); double g = MaxDb - (p.Y - T0) / H * 2 * MaxDb; g = Math.Max(-12, Math.Min(12, g)); Set.G[drag] = Math.Abs(g) < .3 ? 0 : Math.Round(g, 1); Fire();
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (drag >= 0) { drag = -1; ReleaseMouseCapture(); InvalidateVisual(); } }
        protected override void OnLostMouseCapture(MouseEventArgs e) { drag = -1; InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { if (drag < 0 && hover >= 0) { hover = -1; InvalidateVisual(); } }
        protected override void OnMouseWheel(MouseWheelEventArgs e) { if (Set == null || Focused < 0) return; e.Handled = true; int b = Focused; Set.Q[b] = Math.Round(Math.Max(.3, Math.Min(8, Set.Q[b] * (e.Delta > 0 ? 1.12 : 1 / 1.12))), 2); Fire(); }
    }

    // Tabs of the mixer page: the mixer itself, one page per channel, and the microphone
    partial class MainUi
    {
        string mixTab = "mixer"; ComboBox micCombo2; readonly List<Action> devFills = new List<Action>(); FrameworkElement mixTools, mixBack; TextBlock mixTitle;
        static readonly string[] MixIds = { "mixer", "game", "chat", "media", "aux", "mic" };
        // The bar above the mixer: ChatMix and white noise, or the way back from one channel's settings
        void BuildMixTabs()
        {
            var top = F<Grid>("MixTabs");
            var tools = new StackPanel { Orientation = Orientation.Horizontal }; mixTools = tools;
            F<Panel>("DockTools").Children.Insert(0, NoiseBox()); // white noise lives in the bar at the bottom; ChatMix under GAME and CHAT
            tools.Children.Add(new TextBlock { Style = S("H1"), Text = L.T("لوحة التحكم"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }); // the page title, like the other pages
            tools.Children.Add(Help(L.T("اسحب أي برنامج إلى قناة، أو اضغط عليه لاختيار القناة. يظهر البرنامج في لوحة التحكم عندما يفتح صوتًا. زر «إعداد» فوق كل قناة يفتح إعداداتها. MASTER هو صوت Windows نفسه: يتحرك مع أزرار الصوت وشريط المهام ويحركهما. والقنوات المربوطة به تتحرك معه بالمقدار نفسه: عند 0 تصير 0، وعند 100 تصير 100. زر الربط فوق كل قناة يفكها أو يربطها، والمايك مفكوك حتى تربطه.")));
            var back = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed }; mixBack = back;
            var bb = new Button { Content = Row(Glyph(L.En ? "\uE72B" : "\uE72A", 13), new TextBlock { Text = L.T("لوحة التحكم"), Margin = new Thickness(8, 0, 0, 0), FontWeight = FontWeights.SemiBold }), Padding = new Thickness(14, 8, 16, 8), ToolTip = L.T("الرجوع إلى لوحة التحكم") };
            bb.Click += delegate { ShowMixTab("mixer"); }; back.Children.Add(bb);
            mixTitle = new TextBlock { FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; back.Children.Add(mixTitle);
            top.Children.Add(tools); top.Children.Add(back);
            BuildMicPage(); ShowMixTab("mixer"); // the mixer always opens on its levels
        }
        static StackPanel Row(params UIElement[] els) { var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; foreach (var e in els) p.Children.Add(e); return p; }
        Cut Pill(UIElement child) { return new Cut { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 10, 0), MinHeight = 46, Child = child }; }
        // A small "?" that shows the explanation when the pointer rests on it
        FrameworkElement Help(string text) { var h = new ContentControl { Style = S("Help"), ToolTip = text }; System.Windows.Automation.AutomationProperties.SetHelpText(h, text); System.Windows.Automation.AutomationProperties.SetName(h, L.T("شرح")); return h; }

        UIElement ChatMixBox()
        {
            var cm = new Slider { Minimum = -100, Maximum = 100, Value = st.ChatMix, SmallChange = 1, LargeChange = 10, Width = 135, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = L.T("نقرتان للرجوع إلى الوسط") };
            System.Windows.Automation.AutomationProperties.SetName(cm, "ChatMix");
            chatMixText = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.Bold, Width = 146, /* fixed: the number changing never pushes the slider */ VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight };
            cm.ValueChanged += delegate { double v = Math.Abs(cm.Value) < 4 ? 0 : cm.Value; st.ChatMix = v; MixText(); PushMix(); Dirty(); };
            cm.MouseDoubleClick += delegate { cm.Value = 0; };
            var a = Glyph("\uE7FC", 15); a.ToolTip = "Game"; var b = Glyph("\uE8F2", 15); b.ToolTip = "Chat";
            var row = Row(chatMixText, a, cm, b, Help(L.T("يوازن بين صوت الألعاب وصوت المحادثة: حرّكه نحو Game ليعلو صوت اللعبة، أو نحو Chat ليعلو صوت أصحابك.")));
            row.FlowDirection = FlowDirection.LeftToRight; return row;
        }

        Button noiseBtn; Popup noisePop; DispatcherTimer noiseHide;
        // The white noise in the bar at the bottom: only its icon. Its volume shows above the icon, outside the bar,
        // when it is turned on and while the pointer is on the icon or on the volume.
        UIElement NoiseBox()
        {
            var ic = new System.Windows.Shapes.Path { Data = Bubble.Noise, Width = 20, Height = 20, Stretch = Stretch.Uniform, StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            ic.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
            noiseBtn = new Button { Content = ic, Width = 46, Height = 46, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 0) };
            ToolTipService.SetInitialShowDelay(noiseBtn, 200); System.Windows.Automation.AutomationProperties.SetName(noiseBtn, L.T("الضوضاء البيضاء"));
            noiseBtn.Click += delegate { Act("act:noise"); };
            var vol = new Slider { Minimum = 1, Maximum = 100, Value = st.NoiseVol, SmallChange = 1, LargeChange = 10, Width = 170, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, ToolTip = L.T("مستوى الضوضاء البيضاء") };
            System.Windows.Automation.AutomationProperties.SetName(vol, L.T("مستوى الضوضاء البيضاء"));
            var pct = Num(); pct.MinWidth = 40; pct.Margin = new Thickness(8, 0, 0, 0); pct.Text = st.NoiseVol.ToString("0") + "%";
            vol.ValueChanged += delegate { st.NoiseVol = Math.Round(vol.Value); pct.Text = st.NoiseVol.ToString("0") + "%"; ApplyLevels(); Dirty(); };
            var body = Row(vol, pct); body.FlowDirection = FlowDirection.LeftToRight; // lying flat, above the icon
            var card = new Cut { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 8, 12, 8), Child = body, Margin = new Thickness(8, 8, 8, 14), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.22 } };
            noisePop = new Popup { PlacementTarget = noiseBtn, Placement = PlacementMode.Custom, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade, StaysOpen = true, Child = card };
            noisePop.CustomPopupPlacementCallback = delegate(Size pop, Size target, Point o) { return new[] { new CustomPopupPlacement(new Point((target.Width - pop.Width) / 2, -pop.Height - 34), PopupPrimaryAxis.Horizontal) }; }; // centred above the icon
            noiseHide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
            noiseHide.Tick += delegate { if (noiseBtn.IsMouseOver || card.IsMouseOver || vol.IsMouseCaptureWithin) return; noiseHide.Stop(); noisePop.IsOpen = false; };
            Action peek = delegate { if (!st.NoiseOn || !w.IsActive && !noiseBtn.IsMouseOver) return; noisePop.IsOpen = true; noiseHide.Stop(); noiseHide.Start(); };
            noiseBtn.MouseEnter += delegate { peek(); }; card.MouseEnter += delegate { noiseHide.Stop(); }; card.MouseLeave += delegate { noiseHide.Start(); }; noiseBtn.MouseLeave += delegate { if (noisePop.IsOpen) noiseHide.Start(); };
            w.Deactivated += delegate { noisePop.IsOpen = false; }; w.LocationChanged += delegate { noisePop.IsOpen = false; }; // a popup does not follow the window
            NoiseFace(); return noiseBtn;
        }
        void NoiseFace()
        {
            if (noiseBtn == null) return; Lit(noiseBtn, st.NoiseOn); System.Windows.Automation.AutomationProperties.SetName(noiseBtn, st.NoiseOn ? L.T("إيقاف الضوضاء البيضاء") : L.T("تشغيل الضوضاء البيضاء")); /* no tooltip on hover */
            if (!st.NoiseOn) { noisePop.IsOpen = false; noiseHide.Stop(); }
            else if (noiseBtn.IsMouseOver) { noisePop.IsOpen = true; noiseHide.Stop(); noiseHide.Start(); } // just turned on: its volume shows above
            if (bubble != null && bubble.Visible) bubble.Refresh();
        }
        void ShowMixTab(string id)
        {
            bool moves = mixTab != id && page == "Mixer" && PageSettled; mixTab = id; if (st.MixTab != id) { st.MixTab = id; Dirty(); }
            mixTools.Visibility = id == "mixer" ? Visibility.Visible : Visibility.Collapsed; mixBack.Visibility = id == "mixer" ? Visibility.Collapsed : Visibility.Visible;
            mixTitle.Text = id == "mic" ? L.T("إعداد المايك") : L.T("إعداد") + " " + ChanName(id);
            F<FrameworkElement>("MixBoard").Visibility = id == "mixer" ? Visibility.Visible : Visibility.Collapsed; F<FrameworkElement>("MicScroll").Visibility = id == "mic" ? Visibility.Visible : Visibility.Collapsed; F<FrameworkElement>("ChanScroll").Visibility = id == "mixer" || id == "mic" ? Visibility.Collapsed : Visibility.Visible;
            if (id == "mixer") foreach (var f in devFills) f();
            else if (id == "mic") { loading = true; FillOne(micCombo2, 0); loading = false; FillOne(micCombo2, 0); micLoading = true; micVolS.Value = st.MicVol; micLoading = false; }
            else BuildChannel(id);
            if (moves) Fx.Come(F<FrameworkElement>(id == "mixer" ? "MixBoard" : id == "mic" ? "MicScroll" : "ChanScroll"), id == "mixer" ? -36 : 36, 0, 0);
        }

        // ---------- one app channel ----------
        Level chMeter; Button chMute; WrapPanel chMine, chOther; string chSig; TextBlock chNone;
        static string ChanName(string id) { for (int i = 0; i < 6; i++) if (Columns[i, 0] == id) return Columns[i, 1]; return id; }
        Cut Box(UIElement child, double pad) { return new Cut { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(pad), Margin = new Thickness(0, 0, 8, 8), Child = child }; }
        TextBlock Head(string s) { return new TextBlock { Text = s, FontSize = 14, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center }; }
        static TextBlock Num() { return new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center }; }
        void BuildChannel(string id)
        {
            var p = F<StackPanel>("ChanHost"); p.Children.Clear(); var ch = Chan(id); string[] about = { "أصوات الألعاب", "برامج المحادثة مثل Discord", "الموسيقى والمتصفح", "أي برامج أخرى" }; int k = Array.IndexOf(Mixer.Ch, id);
            var top = new StackPanel(); top.Children.Add(k >= 0 && k < 4 ? (UIElement)Row(Head(ChanName(id)), Help(L.T(about[k]))) : Head(ChanName(id)));
            var vg = new Grid { Margin = new Thickness(0, 14, 0, 0) }; foreach (var wd in new[] { 110.0, 0, 64, 54 }) vg.ColumnDefinitions.Add(new ColumnDefinition { Width = wd == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(wd) });
            var vol = new Slider { Maximum = 100, Value = Shown(ch), SmallChange = 1, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center, ToolTip = L.T("نقرتان للرجوع إلى 100%") }; var pct = Num(); pct.Text = Shown(ch).ToString("0") + "%";
            vol.ValueChanged += delegate { pct.Text = vol.Value.ToString("0") + "%"; cols[id].Fader.Value = vol.Value; }; vol.MouseDoubleClick += delegate { vol.Value = 100; };
            chMute = new Button { Style = S("MixMute"), HorizontalAlignment = HorizontalAlignment.Right, ToolTip = L.T("كتم الصوت") }; chMute.Click += delegate { ch.Mute = !ch.Mute; PushMix(); Dirty(); MuteFace(ch.Mute); };
            Action<UIElement, int> put = delegate(UIElement e, int c) { Grid.SetColumn(e, c); vg.Children.Add(e); };
            put(new TextBlock { Text = L.T("مستوى الصوت"), VerticalAlignment = VerticalAlignment.Center }, 0); put(vol, 1); put(pct, 2); put(chMute, 3); top.Children.Add(vg); MuteFace(ch.Mute);
            var mg = new Grid { Margin = new Thickness(110, 8, 118, 0), Height = 7 }; chMeter = new Level { Width = 7, Fill = B("Red"), FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left }; // a vertical bar laid on its side
            mg.SizeChanged += delegate { chMeter.Height = Math.Max(1, mg.ActualWidth); }; chMeter.LayoutTransform = new RotateTransform(L.En ? 90 : -90); mg.Children.Add(chMeter); top.Children.Add(mg);
            var dg = new Grid { Margin = new Thickness(0, 14, 0, 0) }; dg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) }); dg.ColumnDefinitions.Add(new ColumnDefinition());
            var dev = new ComboBox { FlowDirection = FlowDirection.LeftToRight, Height = 36 }; Grid.SetColumn(dev, 1); dg.Children.Add(new TextBlock { Text = L.T("السماعة"), VerticalAlignment = VerticalAlignment.Center }); dg.Children.Add(dev); WireMixDev(new Col { Id = id, Dev = dev }, ch);
            System.Windows.Automation.AutomationProperties.SetName(vol, L.T("مستوى الصوت")); System.Windows.Automation.AutomationProperties.SetName(dev, L.T("السماعة")); System.Windows.Automation.AutomationProperties.SetName(chMute, L.T("كتم الصوت"));
            top.Children.Add(dg); p.Children.Add(Box(top, 18));

            var ap = new StackPanel(); ap.Children.Add(Head(L.T("برامج هذه القناة"))); chMine = new WrapPanel { Margin = new Thickness(0, 10, 0, 0), MinHeight = 44 }; ap.Children.Add(chMine);
            chNone = new TextBlock { Style = S("Sub"), Text = L.T("لا توجد برامج هنا الآن. اضغط على برنامج من القائمة التالية لإضافته.") }; ap.Children.Add(chNone); p.Children.Add(Box(ap, 18));
            var op = new StackPanel(); op.Children.Add(Row(Head(L.T("برامج أخرى تعمل الآن")), Help(L.T("اضغط على البرنامج لنقله إلى هذه القناة. يظهر هنا كل برنامج يفتح صوتًا.")))); chOther = new WrapPanel { Margin = new Thickness(0, 10, 0, 0), MinHeight = 44 }; op.Children.Add(chOther); p.Children.Add(Box(op, 18));
            chSig = null;
        }
        void MuteFace(bool m) { chMute.Content = m ? "" : ""; Lit(chMute, m); }
        FrameworkElement AppRow(MixApp a, string to, string tip)
        {
            ImageSource img; if (!appIcons.TryGetValue(a.Exe, out img)) appIcons[a.Exe] = img = AppIcon(a.Path);
            var sp = new StackPanel { Orientation = Orientation.Horizontal }; sp.Children.Add(img == null ? (UIElement)Glyph("", 18) : new Image { Source = img, Width = 22, Height = 22, FlowDirection = FlowDirection.LeftToRight });
            sp.Children.Add(new TextBlock { Text = a.Name, Margin = new Thickness(9, 0, 9, 0), MaxWidth = 190, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }); var ic = Glyph(to == "" ? "" : "", 11); ic.Foreground = B("Dim"); sp.Children.Add(ic);
            var b = new Button { Content = sp, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10, 8, 10, 8), ToolTip = tip }; System.Windows.Automation.AutomationProperties.SetName(b, a.Name + " - " + tip); b.Click += delegate { Move(a.Exe, to); chSig = null; }; return b;
        }
        void ChanTick()
        {
            var apps = mixer.Apps.Where(a => !a.Capture).ToList(); float pk = 0; foreach (var a in apps) if (a.Ch == mixTab) pk = Math.Max(pk, a.Peak); var ch = Chan(mixTab); chMeter.Push(ch.Mute ? 0 : Db(pk));
            string sig = string.Join("|", apps.Select(a => a.Exe + a.Ch)); if (sig == chSig) return; chSig = sig; chMine.Children.Clear(); chOther.Children.Clear();
            foreach (var a in apps) { if (a.Ch == mixTab) chMine.Children.Add(AppRow(a, "", L.T("إزالة من القناة"))); else chOther.Children.Add(AppRow(a, mixTab, a.Ch == "" ? L.T("أضف إلى القناة") : L.T("الآن في ") + ChanName(a.Ch))); }
            chNone.Visibility = chMine.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed; chMine.Visibility = chMine.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        // ---------- microphone ----------
        readonly EqGraph eq = new EqGraph(); readonly List<Action> micSync = new List<Action>(); bool micLoading; float[] micTake; Disc preDisc; TextBlock preName, preState, compText, gateText, speechText, eqPreName, roomText, snrText, clipText; Button eqSave; Button preStar, recBtn, beforeBtn, afterBtn; WrapPanel favs; Slider micVolS; StackPanel noiseBody;
        List<MicPreset> allPre; List<MicPreset> Pre { get { if (allPre == null) { allPre = MicLib.All(); allPre.AddRange(st.MicPresets); } return allPre; } }
        MicPreset CurPre { get { return Pre.FirstOrDefault(x => x.Id == st.MicPre) ?? Pre.FirstOrDefault(x => x.Id == "m_natural") ?? Pre[0]; } }
        bool IsMine(MicPreset p) { return st.MicPresets.Contains(p); }

        void MicChanged() { if (micLoading) return; ApplyLevels(); Dirty(); PreFace(); }
        void ShowMic() { micLoading = true; foreach (var a in micSync) a(); eq.Set = st.Mic; eq.InvalidateVisual(); micLoading = false; }
        void UsePreset(MicPreset p) { st.Mic = p.Set.Copy(); st.MicPre = p.Id; ShowMic(); ApplyLevels(); Dirty(); PreFace(); Fx.Pop(preDisc, .7); }
        void PreFace()
        {
            var p = CurPre; bool edited = !st.Mic.Same(p.Set); preName.Text = p.Name; preState.Text = edited ? L.T("معدّل") : IsMine(p) ? L.T("من حفظك") : L.T("إعداد جاهز"); preState.Foreground = B(edited ? "RedHi" : "Dim"); preDisc.Source = Pics.BuiltIn("natural");
            bool f = st.MicFavs.Contains(p.Id); preStar.Content = f ? "" : ""; preStar.Foreground = B(f ? "RedHi" : "Dim");
            if (eqPreName != null) { eqPreName.Text = edited ? p.Name + " *" : p.Name; eqSave.Visibility = edited ? Visibility.Visible : Visibility.Collapsed; }
        }
        // The list beside the equalizer: every ready-made and saved setting, the current one ticked
        void PresetDrop(UIElement at)
        {
            var l = new List<object>(); bool mine = false;
            foreach (var x in Pre)
            {
                var pre = x; if (IsMine(x) && !mine) { mine = true; l.Add(new Separator()); }
                var it = Item(x.Name, delegate { UsePreset(pre); FavFace(); }); it.IsCheckable = false; if (x.Id == st.MicPre) { it.FontWeight = FontWeights.Bold; it.Icon = Glyph("", 12); } l.Add(it);
            }
            l.Add(new Separator()); l.Add(Item(L.T("كل الإعدادات الجاهزة…"), delegate { PickPreset(); }));
            var m = new ContextMenu(); foreach (var o in l) m.Items.Add(o); Open(m, at);
        }
        // Save: a setting of your own takes the changes; a ready-made one is kept as it is and the changes become a new setting of yours
        void SaveEdits()
        {
            var p = CurPre; if (IsMine(p)) { p.Set = st.Mic.Copy(); PreFace(); FavFace(); SaveNow(); ShowToast(L.T("تم حفظ التعديلات")); return; }
            SaveAsNew(p);
        }
        void SaveAsNew(MicPreset p)
        {
            Ask(L.T("احفظ كإعداد جديد"), L.T("اسم الإعداد"), IsMine(p) ? p.Name + " 2" : p.Name + L.T(" (خاص بي)"), delegate(string n) { var q = new MicPreset { Id = "mp" + Guid.NewGuid().ToString("N"), Name = n, Img = p.Img, Set = st.Mic.Copy() }; st.MicPresets.Add(q); allPre = null; st.MicPre = q.Id; PreFace(); FavFace(); SaveNow(); ShowToast(L.T("تم حفظ الإعداد")); });
        }
        void FavFace()
        {
            favs.Children.Clear(); st.MicFavs.RemoveAll(x => Pre.All(p => p.Id != x));
            for (int i = 0; i < 9; i++)
            {
                MicPreset p = i < st.MicFavs.Count ? Pre.First(x => x.Id == st.MicFavs[i]) : null;
                if (p == null) { favs.Children.Add(new System.Windows.Shapes.Ellipse { Width = 34, Height = 34, Margin = new Thickness(0, 0, 6, 6), Fill = B("Bg"), Stroke = B("Line"), StrokeThickness = 1 }); continue; }
                var b = new Button { Style = S("Round"), Content = new Disc { Width = 34, Height = 34, Source = Pics.BuiltIn("natural"), On = p.Id == st.MicPre }, Margin = new Thickness(0, 0, 6, 6), ToolTip = p.Name }; System.Windows.Automation.AutomationProperties.SetName(b, p.Name); b.Click += delegate { UsePreset(p); FavFace(); }; favs.Children.Add(b);
            }
        }
        void ToggleFav(string id) { if (!st.MicFavs.Remove(id)) { if (st.MicFavs.Count >= 9) { ShowToast(L.T("المفضلة ممتلئة (9). أزل واحدًا أولًا.")); return; } st.MicFavs.Add(id); } PreFace(); FavFace(); Dirty(); }
        static void Open(ContextMenu m, UIElement at) { m.PlacementTarget = at; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; m.IsOpen = true; }
        Button IconBtn(string glyph, string tip) { var b = new Button { Style = S("Flat"), Content = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14, Padding = new Thickness(7), ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight }; System.Windows.Automation.AutomationProperties.SetName(b, tip); return b; }
        void PresetMenu(UIElement at)
        {
            var p = CurPre; var l = new List<MenuItem>();
            l.Add(Item(L.T("احفظ كإعداد جديد"), delegate { SaveAsNew(p); }));
            if (IsMine(p))
            {
                l.Add(Item(L.T("احفظ التعديلات"), delegate { p.Set = st.Mic.Copy(); PreFace(); SaveNow(); }));
                l.Add(Item(L.T("تغيير الاسم"), delegate { Ask(L.T("تغيير الاسم"), L.T("اسم الإعداد"), p.Name, delegate(string n) { p.Name = n; PreFace(); FavFace(); SaveNow(); }); }));
                l.Add(Item(L.T("حذف"), delegate { Confirm(L.T("حذف الإعداد «") + p.Name + L.T("»؟"), delegate { st.MicPresets.Remove(p); st.MicFavs.Remove(p.Id); allPre = null; UsePreset(Pre.FirstOrDefault(x => x.Id == "m_natural") ?? Pre[0]); FavFace(); SaveNow(); }); }));
            }
            l.Add(Item(L.T("إلغاء التعديلات"), delegate { UsePreset(p); })); Open(Menu(l.ToArray()), at);
        }
        void PickPreset()
        {
            var p = OpenOverlay(L.T("إعدادات المايك الجاهزة")); var q = new TextBox { Height = 38, ToolTip = L.T("ابحث عن إعداد") }; System.Windows.Automation.AutomationProperties.SetName(q, L.T("ابحث عن إعداد")); p.Children.Add(q); var wp = new WrapPanel();
            p.Children.Add(new ScrollViewer { Content = wp, Height = 350, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 14) });
            Action fill = delegate
            {
                wp.Children.Clear();
                foreach (var x in Pre)
                {
                    var pre = x; if (q.Text.Trim() != "" && x.Name.IndexOf(q.Text.Trim(), StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var c = Card(Pics.BuiltIn("natural"), x.Name, st.MicFavs.Contains(x.Id) ? "★" : "", 128); LitCard(c, x.Id == st.MicPre); c.Click += delegate { CloseOverlay(); UsePreset(pre); FavFace(); };
                    c.ContextMenu = Menu(Item(st.MicFavs.Contains(x.Id) ? L.T("إزالة من المفضلة") : L.T("أضف إلى المفضلة"), delegate { ToggleFav(pre.Id); })); wp.Children.Add(c);
                }
                if (wp.Children.Count == 0) wp.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("لا توجد نتائج.") });
            };
            q.TextChanged += delegate { fill(); }; fill(); Buttons(p, L.T("إغلاق"), CloseOverlay, null, null); q.Focus();
        }

        // Heading of one effect: switch, name, menu and help
        Grid FxHead(string name, string help, Func<bool> get, Action<bool> set, Action reset)
        {
            var g = new Grid { MinHeight = 34 }; var ck = new CheckBox { Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Content = Head(name) }; System.Windows.Automation.AutomationProperties.SetName(ck, name);
            if (get == null) g.Children.Add(Head(name)); else { ck.Click += delegate { set(ck.IsChecked == true); MicChanged(); ShowMic(); }; micSync.Add(delegate { ck.IsChecked = get(); }); g.Children.Add(ck); }
            var r = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; var h = Help(help); h.Margin = new Thickness(0, 0, 6, 0); r.Children.Add(h);
            if (reset != null) { var m = IconBtn("", L.T("خيارات ") + name); m.Click += delegate { Open(Menu(Item(L.T("إعادة إلى الوضع الأصلي"), delegate { reset(); ShowMic(); MicChanged(); })), m); }; r.Children.Add(m); }
            g.Children.Add(r); return g;
        }
        FrameworkElement FxSlide(string name, double min, double max, Func<double> get, Action<double> set, Func<double, string> show)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 6, 0, 2) }; var g = new Grid(); var v = Num(); v.Foreground = B("Dim"); g.Children.Add(new TextBlock { Text = name, FontSize = 12.5 }); g.Children.Add(v); sp.Children.Add(g);
            var s = new Slider { Minimum = min, Maximum = max, SmallChange = (max - min) / 100, LargeChange = (max - min) / 10 }; System.Windows.Automation.AutomationProperties.SetName(s, name); s.ValueChanged += delegate { v.Text = show(s.Value); if (micLoading) return; set(s.Value); MicChanged(); };
            micSync.Add(delegate { s.Value = get(); v.Text = show(get()); }); sp.Children.Add(s); return sp;
        }
        // A strength slider with its two ends named, as in the big studio apps
        FrameworkElement MinMax(string name, double min, double max, Func<double> get, Action<double> set)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 6, 0, 2) }; var g = new Grid(); var v = Num(); v.Foreground = B("Dim"); g.Children.Add(new TextBlock { Text = name, FontSize = 12.5 }); g.Children.Add(v); sp.Children.Add(g);
            var rg = new Grid(); rg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); rg.ColumnDefinitions.Add(new ColumnDefinition()); rg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lo = new TextBlock { Text = L.T("أدنى"), Style = S("Sub"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }; var hi = new TextBlock { Text = L.T("أقصى"), Style = S("Sub"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            var s = new Slider { Minimum = min, Maximum = max, SmallChange = (max - min) / 100, LargeChange = (max - min) / 10, VerticalAlignment = VerticalAlignment.Center }; System.Windows.Automation.AutomationProperties.SetName(s, name);
            Func<double, string> show = delegate(double x) { return x.ToString("0") + "%"; };
            s.ValueChanged += delegate { v.Text = show(s.Value); if (micLoading) return; set(s.Value); MicChanged(); };
            micSync.Add(delegate { s.Value = get(); v.Text = show(get()); });
            Grid.SetColumn(s, 1); Grid.SetColumn(hi, 2); rg.Children.Add(lo); rg.Children.Add(s); rg.Children.Add(hi); sp.Children.Add(rg); return sp;
        }
        void BuildMicPage()
        {
            var host = F<StackPanel>("MicHost"); Func<double, string> pc = delegate(double v) { return v.ToString("0") + "%"; }, db = delegate(double v) { return v.ToString("0") + " dB"; };
            Func<double[], Grid> row = delegate(double[] ws) { var g = new Grid(); foreach (var x in ws) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(x, GridUnitType.Star) }); host.Children.Add(g); return g; };
            Action<Grid, int, UIElement> put = delegate(Grid g, int c, UIElement e) { Grid.SetColumn(e, c); g.Children.Add(e); };

            // first row: preset, favorites, microphone, test
            var r1 = row(new[] { 1.15, 1.0, 1.15, 1.0 });
            var pg = new StackPanel(); var pt = new Grid(); pt.Children.Add(Head(L.T("الإعداد الحالي"))); var pb = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var find = IconBtn("", L.T("كل الإعدادات الجاهزة")); find.Click += delegate { PickPreset(); }; preStar = IconBtn("", L.T("المفضلة")); preStar.Click += delegate { ToggleFav(CurPre.Id); }; var more = IconBtn("", L.T("خيارات ")); more.Click += delegate { PresetMenu(more); };
            pb.Children.Add(preStar); pb.Children.Add(find); pb.Children.Add(more); pt.Children.Add(pb); pg.Children.Add(pt);
            preDisc = new Disc { Width = 54, Height = 54 }; preName = new TextBlock { FontSize = 15, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis }; preState = new TextBlock { FontSize = 12 };
            var pn = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) }; pn.Children.Add(preName); pn.Children.Add(preState); var pd = new DockPanel(); DockPanel.SetDock(preDisc, Dock.Left); pd.Children.Add(preDisc); pd.Children.Add(pn);
            var pick = new Button { Style = S("Round"), Content = pd, Margin = new Thickness(0, 8, 0, 0), ToolTip = L.T("كل الإعدادات الجاهزة") }; pick.Click += delegate { PickPreset(); }; tourMarks["mic:preset"] = pick; pg.Children.Add(pick); put(r1, 0, Box(pg, 14));
            var fg = new StackPanel(); var fh = Head(L.T("المفضلة")); fh.Margin = new Thickness(0, 6, 0, 10); fg.Children.Add(fh); favs = new WrapPanel { MaxWidth = 210, HorizontalAlignment = HorizontalAlignment.Left }; fg.Children.Add(favs); put(r1, 1, Box(fg, 14));
            var mg = new StackPanel(); var mh = Head(L.T("المايك")); mh.Margin = new Thickness(0, 6, 0, 8); mg.Children.Add(mh); micCombo2 = new ComboBox { FlowDirection = FlowDirection.LeftToRight, Height = 32, FontSize = 11.5 }; System.Windows.Automation.AutomationProperties.SetName(micCombo2, L.T("المايك الذي تتكلم فيه")); WireDev(micCombo2, 0); mg.Children.Add(micCombo2);
            var mv = new Grid { Margin = new Thickness(0, 8, 0, 0) }; mv.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); mv.ColumnDefinitions.Add(new ColumnDefinition()); mv.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            micVolS = new Slider { Maximum = 100, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; System.Windows.Automation.AutomationProperties.SetName(micVolS, L.T("مستوى الصوت")); var mp = Num(); micVolS.ValueChanged += delegate { mp.Text = pc(micVolS.Value); if (!micLoading) cols["mic"].Fader.Value = micVolS.Value; }; micLoading = true; micVolS.Value = st.MicVol; mp.Text = pc(st.MicVol); micLoading = false;
            put(mv, 0, new TextBlock { Text = L.T("المستوى"), VerticalAlignment = VerticalAlignment.Center }); put(mv, 1, micVolS); put(mv, 2, mp); mg.Children.Add(mv); put(r1, 2, Box(mg, 14));
            var tg = new StackPanel(); tg.Children.Add(FxHead(L.T("تجربة"), L.T("سجّل صوتك حتى 10 ثوانٍ، ثم اسمعه قبل التنقية وبعدها. غيّر أي إعداد واضغط «بعد» لتسمع الفرق. لا يسمعها غيرك."), null, null, null));
            recBtn = new Button { Style = S("Primary"), Margin = new Thickness(0, 2, 0, 6), Padding = new Thickness(8, 6, 8, 6) }; recBtn.Click += delegate { RecClick(); }; tg.Children.Add(recBtn); tourMarks["mic:test"] = recBtn;
            var tr = new Grid(); tr.ColumnDefinitions.Add(new ColumnDefinition()); tr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) }); tr.ColumnDefinitions.Add(new ColumnDefinition());
            beforeBtn = new Button { Content = L.T("قبل"), Padding = new Thickness(6, 5, 6, 5) }; afterBtn = new Button { Content = L.T("بعد"), Padding = new Thickness(6, 5, 6, 5) }; beforeBtn.Click += delegate { PlayTake(false); }; afterBtn.Click += delegate { PlayTake(true); }; tourMarks["mic:after"] = afterBtn; put(tr, 0, beforeBtn); put(tr, 2, afterBtn); tg.Children.Add(tr); put(r1, 3, Box(tg, 14));

            // equalizer, with the ready-made settings beside it and a save button that shows once they are changed
            var eg = new StackPanel(); var eqHead = FxHead(L.T("المعادل"), L.T("اسحب أي نقطة لأعلى لتقوية ذلك الجزء من صوتك أو لأسفل لتخفيفه. عجلة الفأرة تغيّر العرض، ونقرتان ترجعان النقطة."), delegate { return st.Mic.EqOn; }, delegate(bool b) { st.Mic.EqOn = b; }, delegate { var d = new MicSet(); st.Mic.F = d.F; st.Mic.G = d.G; st.Mic.Q = d.Q; });
            var eqTools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            eqPreName = new TextBlock { FontWeight = FontWeights.SemiBold, MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
            var eqPre = new Button { Content = Row(Glyph("\uE9E9", 13), eqPreName, Glyph("\uE70D", 10)), Padding = new Thickness(12, 6, 12, 6), ToolTip = L.T("الأنماط الجاهزة للمايك") }; System.Windows.Automation.AutomationProperties.SetName(eqPre, L.T("الأنماط الجاهزة للمايك"));
            eqPre.Click += delegate { PresetDrop(eqPre); }; eqTools.Children.Add(eqPre);
            eqSave = new Button { Style = S("Primary"), Content = Row(Glyph("\uE74E", 13), new TextBlock { Text = L.T("حفظ"), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0), ToolTip = L.T("احفظ تعديلاتك على هذا النمط") };
            System.Windows.Automation.AutomationProperties.SetName(eqSave, L.T("احفظ تعديلاتك على هذا النمط")); eqSave.Click += delegate { SaveEdits(); }; eqTools.Children.Add(eqSave);
            eqHead.Children.Add(eqTools); eg.Children.Add(eqHead);
            eq.Height = 250; eq.Margin = new Thickness(0, 6, 0, 0); eq.Changed += MicChanged; System.Windows.Automation.AutomationProperties.SetName(eq, L.T("المعادل")); eg.Children.Add(eq); host.Children.Add(Box(eg, 14));

            // AI noise cancellation: the whole width, like the other big switch, with what is measured live beside it
            var ai = new StackPanel(); ai.Children.Add(FxHead(L.T("إلغاء الضوضاء الذكي"), L.T("ذكاء اصطناعي يعمل داخل جهازك: يترك صوت الكلام ويحذف المروحة ولوحة المفاتيح وضوضاء الغرفة. يضيف تأخيرًا 10 أجزاء من الألف من الثانية."), delegate { return st.Mic.AiOn; }, delegate(bool b) { st.Mic.AiOn = b; }, delegate { st.Mic.Ai = 60; }));
            var ag = new Grid { Margin = new Thickness(0, 4, 0, 0) }; ag.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) }); ag.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) }); ag.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var aiBody = new StackPanel(); aiBody.Children.Add(MinMax(L.T("القوة"), 1, 100, delegate { return Math.Max(1, st.Mic.Ai); }, delegate(double v) { st.Mic.Ai = v; }));
            speechText = new TextBlock { Style = S("Sub"), Margin = new Thickness(0, 8, 0, 0) }; aiBody.Children.Add(speechText);
            micSync.Add(delegate { aiBody.IsEnabled = st.Mic.AiOn; aiBody.Opacity = st.Mic.AiOn ? 1 : .45; }); put(ag, 0, aiBody);
            var meas = new StackPanel(); var mt = new StackPanel { Orientation = Orientation.Horizontal }; var mth = new TextBlock { Text = L.T("قياس حي لصوتك"), FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }; mt.Children.Add(mth);
            var mhh = Help(L.T("أرقام تُقاس الآن من صوتك الحقيقي، لا تقديرات. «ضوضاء الغرفة» مستواها حين تسكت، و«حُذف منها» كم خفّضتها التنقية، و«نقاء الصوت» كم يعلو كلامك فوق الضوضاء قبل التنقية وبعدها. كلما زاد الرقم كان صوتك أوضح.")); mhh.Margin = new Thickness(6, 0, 0, 0); mt.Children.Add(mhh); meas.Children.Add(mt);
            roomText = new TextBlock { Style = S("Sub"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap }; snrText = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            clipText = new TextBlock { FontSize = 12.5, Foreground = B("RedHi"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, Text = L.T("المايك يقطع الصوت (Clipping): اخفض مستوى المايك في إعدادات Windows، فهذا لا يُصلَح بعد التسجيل."), Visibility = Visibility.Collapsed };
            meas.Children.Add(roomText); meas.Children.Add(snrText); meas.Children.Add(clipText); put(ag, 2, meas); ai.Children.Add(ag); host.Children.Add(Box(ai, 14));

            // noise reduction and the gate, side by side; the compressor under them
            var r2 = row(new[] { 1.0, 1 });
            var nr = new StackPanel(); nr.Children.Add(FxHead(L.T("تخفيف الضوضاء"), L.T("«الخلفية» للمروحة والمكيف، وتعمل أيضًا مع إلغاء الضوضاء الذكي لإزالة ما يبقى منهما. «الطرقات» للوحة المفاتيح."), null, null, delegate { st.Mic.Bg = st.Mic.Impact = 50; }));
            var bgBody = new StackPanel(); nr.Children.Add(bgBody); noiseBody = new StackPanel(); nr.Children.Add(noiseBody);
            Action<StackPanel, string, Func<bool>, Action<bool>> tog = delegate(StackPanel to, string n, Func<bool> g, Action<bool> s) { var c = new CheckBox { Content = n, Margin = new Thickness(0, 4, 0, 0) }; c.Click += delegate { s(c.IsChecked == true); MicChanged(); }; micSync.Add(delegate { c.IsChecked = g(); }); to.Children.Add(c); };
            tog(bgBody, L.T("الخلفية"), delegate { return st.Mic.BgOn; }, delegate(bool b) { st.Mic.BgOn = b; }); bgBody.Children.Add(FxSlide(L.T("القوة"), 0, 100, delegate { return st.Mic.Bg; }, delegate(double v) { st.Mic.Bg = v; }, pc));
            tog(noiseBody, L.T("الطرقات"), delegate { return st.Mic.ImpactOn; }, delegate(bool b) { st.Mic.ImpactOn = b; }); noiseBody.Children.Add(FxSlide(L.T("القوة"), 0, 100, delegate { return st.Mic.Impact; }, delegate(double v) { st.Mic.Impact = v; }, pc));
            var nt = new TextBlock { Style = S("Sub"), Text = L.T("الطرقات متوقفة لأن إلغاء الضوضاء الذكي يعمل"), Margin = new Thickness(0, 6, 0, 0) }; nr.Children.Add(nt); micSync.Add(delegate { noiseBody.IsEnabled = !st.Mic.AiOn; noiseBody.Opacity = st.Mic.AiOn ? .4 : 1; nt.Visibility = st.Mic.AiOn ? Visibility.Visible : Visibility.Collapsed; }); put(r2, 0, Box(nr, 14));
            var gt = new StackPanel(); gt.Children.Add(FxHead(L.T("بوابة الصوت"), L.T("تسكت المايك تمامًا حين لا تتكلم. كل صوت أضعف من الحد لا يمر."), delegate { return st.Mic.GateOn; }, delegate(bool b) { st.Mic.GateOn = b; }, delegate { st.Mic.GateDb = -60; st.Mic.GateAuto = true; }));
            var au = new CheckBox { Content = L.T("حساب الحد تلقائيًا"), Margin = new Thickness(0, 4, 0, 0) }; au.Click += delegate { st.Mic.GateAuto = au.IsChecked == true; MicChanged(); ShowMic(); }; gt.Children.Add(au); var gs = FxSlide(L.T("الحد"), -80, -10, delegate { return st.Mic.GateDb; }, delegate(double v) { st.Mic.GateDb = v; }, db); gt.Children.Add(gs); micSync.Add(delegate { au.IsChecked = st.Mic.GateAuto; gs.IsEnabled = !st.Mic.GateAuto; gs.Opacity = st.Mic.GateAuto ? .4 : 1; });
            gateText = new TextBlock { Style = S("Sub"), Margin = new Thickness(0, 6, 0, 0) }; gt.Children.Add(gateText); put(r2, 1, Box(gt, 14));
            var cp = new StackPanel(); cp.Children.Add(FxHead(L.T("الضاغط"), L.T("يقرّب بين الصوت العالي والمنخفض ليبقى صوتك ثابتًا. «الحد» متى يبدأ، و«النسبة» كم يضغط، و«التعويض» يرفع الصوت بعدها."), delegate { return st.Mic.CompOn; }, delegate(bool b) { st.Mic.CompOn = b; }, delegate { st.Mic.CompThr = -24; st.Mic.CompRatio = 3; st.Mic.CompGain = 4; }));
            var cg = new Grid(); foreach (var x in new[] { 1.0, 0, 1, 0, 1 }) cg.ColumnDefinitions.Add(new ColumnDefinition { Width = x == 0 ? new GridLength(24) : new GridLength(1, GridUnitType.Star) });
            put(cg, 0, FxSlide(L.T("الحد"), -60, 0, delegate { return st.Mic.CompThr; }, delegate(double v) { st.Mic.CompThr = v; }, db)); put(cg, 2, FxSlide(L.T("النسبة"), 1, 20, delegate { return st.Mic.CompRatio; }, delegate(double v) { st.Mic.CompRatio = v; }, delegate(double v) { return v.ToString("0.0") + " : 1"; })); put(cg, 4, FxSlide(L.T("التعويض"), 0, 24, delegate { return st.Mic.CompGain; }, delegate(double v) { st.Mic.CompGain = v; }, db)); cp.Children.Add(cg);
            compText = new TextBlock { Style = S("Sub"), Margin = new Thickness(0, 6, 0, 0) }; cp.Children.Add(compText); host.Children.Add(Box(cp, 14));
            ShowMic(); PreFace(); FavFace();
        }
        void RecClick()
        {
            if (eng.Recording) { micTake = eng.StopRaw(); CheckTake(); return; }
            if (eng.Muted) { ShowToast(L.T("المايك مكتوم. ألغِ الكتم أولًا.")); return; }
            if (eng.MicStatus != null) { ShowToast(eng.MicStatus); return; }
            eng.StopSound("__mic"); eng.StartRaw(10);
        }
        void CheckTake() { if (micTake != null && (micTake.Length < 4800 || micTake.All(x => Math.Abs(x) < .002f))) { micTake = null; ShowToast(L.T("لم أسمع صوتًا. تأكد من المايك المختار في الإعدادات.")); } }
        void PlayTake(bool after)
        {
            var t = micTake; if (t == null) return; var set = after ? st.Mic.Copy() : null; eng.StopSound("__mic");
            System.Threading.Tasks.Task.Factory.StartNew(delegate { try { eng.PlayRaw("__mic", t, set); } catch (Exception e) { Program.Log(e); } });
        }
        void MicTick()
        {
            if (eng.RawFull) { micTake = eng.StopRaw(); CheckTake(); }
            string t = eng.Recording ? L.T("إيقاف") + "  " + Math.Max(0, Math.Ceiling(10 - eng.RawSeconds)) : "●  " + L.T("سجّل"); if ((string)recBtn.Content != t) recBtn.Content = t;
            beforeBtn.IsEnabled = afterBtn.IsEnabled = micTake != null && !eng.Recording;
            SetText(speechText, !st.Mic.AiOn ? L.T("متوقف") : eng.Fx.Speech > .5f ? L.T("يسمع كلامًا الآن") : L.T("لا يوجد كلام"));
            SetText(gateText, !st.Mic.GateOn ? L.T("متوقف") : (eng.GateShut ? L.T("مغلقة") : L.T("مفتوحة")) + "   ‎" + Math.Max(-90, 20 * Math.Log10(Math.Max(1e-5, eng.GateLevel))).ToString("0") + " dB");
            SetText(compText, (!st.Mic.CompOn ? L.T("متوقف") : L.T("يخفض الآن: ") + "‎" + eng.Fx.Reduction.ToString("0") + " dB") + (eng.Fx.Limiting > .5f ? "   ·   " + L.T("الحماية من التشويش تعمل: ") + "‎" + eng.Fx.Limiting.ToString("0") + " dB" : ""));
            var m = eng.Fx.Meter; bool live = eng.MicStatus == null && !eng.Muted;
            if (!live) { SetText(roomText, L.T("المايك لا يعمل الآن، فلا شيء يُقاس.")); SetText(snrText, ""); }
            else if (!m.Ready) { SetText(roomText, L.T("تكلّم قليلًا ثم اسكت لحظة، لنقيس الغرفة وصوتك…")); SetText(snrText, ""); }
            else
            {
                SetText(roomText, string.Format(L.T("ضوضاء الغرفة: {0} dB   ·   حُذف منها: {1} dB"), "‎" + m.RoomDb.ToString("0"), "‎" + m.CutDb.ToString("0")));
                SetText(snrText, string.Format(L.T("نقاء الصوت: {0} dB قبل التنقية ← {1} dB بعدها"), "‎" + m.SnrIn.ToString("0"), "‎" + m.SnrOut.ToString("0")));
            }
            var cv = Environment.TickCount - eng.ClipAt < 3000 && live ? Visibility.Visible : Visibility.Collapsed; if (clipText.Visibility != cv) clipText.Visibility = cv;
        }
        static void SetText(TextBlock t, string s) { if (t.Text != s) t.Text = s; }
    }
}
