using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using D = System.Drawing;
using WF = System.Windows.Forms;

namespace JesseMode
{
    // What to record: open programs, the whole screen, or the camera, each shown as a picture to click
    partial class MainUi
    {
        int srcTab; Action srcDraw; CamFeed tileFeed; DispatcherTimer tileTimer; WriteableBitmap tileBmp; long tileSeen; int camW = 1280, camH = 720;
        List<Cams.Item> camList = new List<Cams.Item>();

        FrameworkElement SourcePicker()
        {
            srcTab = st.CamAlone ? 2 : st.RecApp ? 0 : 1;
            var s = new StackPanel(); var box = Box(s, 18); box.Margin = new Thickness(0, 0, 0, 8);
            // the three tabs, one long rounded bar
            var tabs = new Grid { Margin = new Thickness(0, 0, 0, 16) }; var tabBg = new Cut { Background = B("Card"), CornerRadius = new CornerRadius(12), Padding = new Thickness(5), Child = tabs };
            string[] names = { L.T("التطبيقات"), L.T("الشاشة كاملة"), L.T("الكاميرا") }; string[] glyphs = { "\uE71D", "\uE7F4", "\uE8B8" }; var tabBtns = new List<Button>();
            for (int i = 0; i < 3; i++)
            {
                int k = i; tabs.ColumnDefinitions.Add(new ColumnDefinition());
                var b = new Button { Style = S("Round"), Cursor = Cursors.Hand, Content = new Cut { CornerRadius = new CornerRadius(9), Padding = new Thickness(0, 11, 0, 11), Child = Row(Glyph(glyphs[i], 16), new TextBlock { Text = names[i], FontSize = 16, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }) } };
                ((StackPanel)((Cut)b.Content).Child).HorizontalAlignment = HorizontalAlignment.Center; AutomationProperties.SetName(b, names[i]); b.ToolTip = names[i];
                b.Click += delegate { srcTab = k; if (k == 2) { st.CamAlone = true; } else { st.CamAlone = false; st.RecApp = k == 0; } Dirty(); srcDraw(); recInfo(); };
                Grid.SetColumn(b, i); tabs.Children.Add(b); tabBtns.Add(b);
            }
            s.Children.Add(tabBg);
            var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -14, 0) }; s.Children.Add(grid);
            var foot = new StackPanel { Margin = new Thickness(0, 6, 0, 0) }; s.Children.Add(foot);
            int turn = 0, drawnTab = -1;
            srcDraw = delegate
            {
                for (int i = 0; i < 3; i++) { var c = (Cut)tabBtns[i].Content; bool on = i == srcTab; c.Background = on ? B("Panel") : Brushes.Transparent; c.BorderBrush = on ? B("Line") : null; c.BorderThickness = new Thickness(on ? 1 : 0); foreach (var t in ((Panel)c.Child).Children.OfType<TextBlock>()) { t.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal; t.Foreground = on ? B("Text") : B("Dim"); } }
                if (srcTab != 2) StopTileCam();
                if (drawnTab != srcTab || srcTab == 2) grid.Children.Clear(); drawnTab = srcTab; foot.Children.Clear(); int my = ++turn; // the same tab keeps its old pictures until the new ones are ready, so opening the page does not jump
                if (srcTab == 2) { CamTiles(grid, foot); return; }
                foot.Children.Add(CamOverlayRow());
                bool apps = srcTab == 0;
                if (apps && grid.Children.Count == 0) grid.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("جارٍ عرض البرامج المفتوحة…"), Margin = new Thickness(4, 20, 0, 20) });
                Task.Factory.StartNew(delegate
                {
                    var items = new List<Tuple<object, BitmapSource, string, string>>(); // tag, picture, title, exe path
                    if (apps) foreach (var it in Wins.List()) items.Add(Tuple.Create((object)it, WinThumb(it.H), it.Title, it.Path));
                    else foreach (var sc in WF.Screen.AllScreens.OrderByDescending(x => x.Primary).Take(1)) items.Add(Tuple.Create((object)sc, ScreenThumb(sc), L.T("الشاشة كاملة"), (string)null));
                    Ui(delegate
                    {
                        if (my != turn || exiting) return; grid.Children.Clear();
                        if (items.Count == 0) { grid.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("لا توجد برامج مفتوحة يمكن تسجيلها."), Margin = new Thickness(4, 20, 0, 20) }); return; }
                        foreach (var t in items)
                        {
                            var it = t.Item1 as Wins.Item; bool on = apps ? it != null && it.Exe.Equals(st.RecExe ?? "", StringComparison.OrdinalIgnoreCase) && it.Title == st.RecTitle : true;
                            ImageSource icon = null; if (it != null && it.Path != null && !appIcons.TryGetValue(it.Exe, out icon)) appIcons[it.Exe] = icon = AppIcon(it.Path);
                            var tile = SourceTile(t.Item2, icon, apps ? "\uE71D" : "\uE7F4", t.Item3, on);
                            tile.Click += delegate { if (it != null) { st.RecExe = it.Exe; st.RecTitle = it.Title; st.RecApp = true; } else st.RecApp = false; st.CamAlone = false; Dirty(); srcDraw(); recInfo(); };
                            grid.Children.Add(tile);
                        }
                    });
                });
            };
            box.IsVisibleChanged += delegate { if (box.IsVisible) srcDraw(); else StopTileCam(); };
            var refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; refresh.Tick += delegate { if (box.IsVisible && srcTab != 2 && rec == null && !recBusy && w.IsActive) srcDraw(); }; refresh.Start();
            return box;
        }

        // One picture to click: the thumbnail, then the icon and the name under it
        Button SourceTile(ImageSource pic, ImageSource icon, string glyph, string title, bool on)
        {
            var g = new Grid(); if (pic != null) g.Children.Add(new Image { Source = pic, Stretch = Stretch.Uniform, FlowDirection = FlowDirection.LeftToRight });
            else { var gl = Glyph(glyph, 34); gl.HorizontalAlignment = HorizontalAlignment.Center; gl.Foreground = Brushes.White; gl.Opacity = 0.7; g.Children.Add(gl); }
            var face = new Cut { Background = Brushes.Black, CornerRadius = new CornerRadius(12), ClipChild = true, Height = 150, Child = g, BorderBrush = on ? B("RedHi") : B("Line"), BorderThickness = new Thickness(on ? 3 : 1) };
            var name = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 9, 4, 0) };
            name.Children.Add(icon != null ? (UIElement)new Image { Source = icon, Width = 20, Height = 20, FlowDirection = FlowDirection.LeftToRight } : Glyph(glyph, 16));
            name.Children.Add(new TextBlock { Text = title, FontSize = 14.5, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(9, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260 });
            var s = new StackPanel(); s.Children.Add(face); s.Children.Add(name);
            var b = new Button { Style = S("Round"), Content = s, Margin = new Thickness(0, 0, 14, 14), Cursor = Cursors.Hand, ToolTip = title, HorizontalContentAlignment = HorizontalAlignment.Stretch }; AutomationProperties.SetName(b, title); return b;
        }

        // Under the programs and the screen: the camera on top, and where it goes
        FrameworkElement CamOverlayRow()
        {
            var r = new StackPanel { Orientation = Orientation.Horizontal };
            if (camList.Count == 0) camList = Cams.List();
            if (camList.Count == 0) { r.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("لا توجد كاميرا متصلة لإضافتها فوق التسجيل.") }); return r; }
            var place = new Button { Content = Row(Glyph("", 13), new TextBlock { Text = L.T("مكان الكاميرا"), Margin = new Thickness(6, 0, 0, 0) }), Margin = new Thickness(12, 0, 0, 0), IsEnabled = st.CamOn };
            place.Click += delegate { PlaceCam(); };
            r.Children.Add(Tick(L.T("أضف الكاميرا فوق التسجيل"), st.CamOn, delegate(bool b) { st.CamOn = b; if (st.CamId == null) st.CamId = camList[0].Id; place.IsEnabled = b; Dirty(); if (b) PlaceCam(); }));
            r.Children.Add(place); r.Children.Add(Help(L.T("تظهر صورتك من الكاميرا في زاوية الفيديو. تختار مكانها وحجمها، ويمكنك تحريكها حتى أثناء التسجيل.")));
            return r;
        }

        // The camera tab: each camera with its live picture
        void CamTiles(UniformGrid grid, StackPanel foot)
        {
            camList = Cams.List();
            if (camList.Count == 0) { grid.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("لا توجد كاميرا متصلة."), Margin = new Thickness(4, 20, 0, 20) }); return; }
            if (st.CamId == null || !camList.Any(c => c.Id == st.CamId)) { st.CamId = camList[0].Id; Dirty(); }
            foreach (var c in camList)
            {
                bool on = c.Id == st.CamId; var cam = c; ImageSource pic = null;
                if (on) { tileBmp = null; var img = new WriteableBitmap(16, 9, 96, 96, PixelFormats.Bgr32, null); pic = img; }
                var tile = SourceTile(pic, null, "\uE8B8", c.Name, on);
                tile.Click += delegate { if (st.CamId != cam.Id) { StopTileCam(); st.CamId = cam.Id; } st.CamAlone = true; Dirty(); srcDraw(); recInfo(); };
                grid.Children.Add(tile);
                if (on) StartTileCam(tile, cam.Id);
            }
            foot.Children.Add(new TextBlock { Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Text = L.T("يسجّل الكاميرا وحدها مع الصوت. لتظهر الكاميرا فوق الشاشة، اختر «الشاشة كاملة» أو «التطبيقات» وفعّل «أضف الكاميرا فوق التسجيل».") });
        }
        void StartTileCam(Button tile, string id)
        {
            var img = ((Grid)((Cut)((StackPanel)tile.Content).Children[0]).Child).Children.OfType<Image>().FirstOrDefault(); if (img == null) return;
            if (tileFeed == null || tileFeed.Id != id)
            {
                StopTileCam();
                try { tileFeed = CamFeed.Use(id); camW = tileFeed.W; camH = tileFeed.H; tileSeen = 0; }
                catch (Exception e) { ((Grid)((Cut)((StackPanel)tile.Content).Children[0]).Child).Children.Add(new TextBlock { Text = L.T("تعذّر تشغيل الكاميرا: ") + e.Message, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12), VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center }); return; }
            }
            tileBmp = null; tileSeen = 0; // a new picture box: show the next frame in it
            if (tileTimer == null) { tileTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(66) }; }
            tileTimer.Tick -= TileTick; tileTimer.Tick += TileTick; tileImg = img; tileTimer.Start();
        }
        Image tileImg;
        void TileTick(object o, EventArgs e)
        {
            var f = tileFeed; if (f == null || tileImg == null) return;
            if (f.Error != null) { StopTileCam(); return; }
            var b = f.Newest(ref tileSeen); if (b == null) return;
            if (tileBmp == null || tileBmp.PixelWidth != f.W) { tileBmp = new WriteableBitmap(f.W, f.H, 96, 96, PixelFormats.Bgr32, null); tileImg.Source = tileBmp; }
            tileBmp.WritePixels(new Int32Rect(0, 0, f.W, f.H), b, f.W * 4, 0);
        }
        void StopTileCam() { if (tileTimer != null) tileTimer.Stop(); if (tileFeed != null) { var f = tileFeed; tileFeed = null; CamFeed.Done(f); } tileImg = null; }

        // ---- pictures of windows and of the screen, made off the screen thread ----
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, int flags);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RectI r);
        [DllImport("gdi32.dll", EntryPoint = "DeleteObject")] static extern bool DelObj(IntPtr h);
        static BitmapSource Shrink(D.Bitmap full)
        {
            int tw = 400, th = Math.Max(1, (int)(400.0 * full.Height / full.Width)); if (th > 260) { th = 260; tw = Math.Max(1, (int)(260.0 * full.Width / full.Height)); }
            using (var s = new D.Bitmap(tw, th))
            {
                using (var g = D.Graphics.FromImage(s)) { g.InterpolationMode = D.Drawing2D.InterpolationMode.HighQualityBilinear; g.DrawImage(full, 0, 0, tw, th); }
                var h = s.GetHbitmap();
                try { var b = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); return b; }
                finally { DelObj(h); }
            }
        }
        static BitmapSource WinThumb(IntPtr hw)
        {
            try
            {
                RectI r; if (IsIconic(hw) || !GetWindowRect(hw, out r)) return null; int ww = r.R - r.L, wh = r.B - r.T; if (ww < 8 || wh < 8) return null;
                using (var bm = new D.Bitmap(ww, wh))
                {
                    using (var g = D.Graphics.FromImage(bm)) { IntPtr dc = g.GetHdc(); try { if (!PrintWindow(hw, dc, 2)) return null; } finally { g.ReleaseHdc(dc); } } // 2: also windows drawn by the graphics card
                    int cw, ch; if (Wins.Size(hw, out cw, out ch) && cw < ww && ch < wh) { int ox = (ww - cw) / 2; using (var c = bm.Clone(new D.Rectangle(ox, 0, cw, ch), bm.PixelFormat)) return Shrink(c); } // without the invisible border
                    return Shrink(bm);
                }
            }
            catch (Exception) { return null; }
        }
        static BitmapSource ScreenThumb(WF.Screen sc)
        {
            try { var b = sc.Bounds; using (var bm = new D.Bitmap(b.Width, b.Height)) { using (var g = D.Graphics.FromImage(bm)) g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size); return Shrink(bm); } }
            catch (Exception) { return null; }
        }

        // ---- where the camera sits on the video ----
        void PlaceCam()
        {
            if (camList.Count == 0) camList = Cams.List(); if (camList.Count == 0) return;
            if (st.CamId == null || !camList.Any(c => c.Id == st.CamId)) st.CamId = camList[0].Id;
            CamFeed f; try { f = CamFeed.Use(st.CamId); camW = f.W; camH = f.H; } catch (Exception e) { ShowToast(L.T("تعذّر تشغيل الكاميرا: ") + e.Message); return; }
            double x0 = st.CamX, y0 = st.CamY, s0 = st.CamS;
            var p = new CamPlacer(f, st.CamX, st.CamY, st.CamS);
            p.Moved = delegate(double x, double y, double sz) { var r = rec; if (r != null && r.Cam != null) { r.CamX = (float)x; r.CamY = (float)y; r.CamS = (float)sz; } };
            p.Closed += delegate
            {
                CamFeed.Done(f);
                if (p.Ok) { st.CamX = p.X; st.CamY = p.Y; st.CamS = p.Size; Dirty(); }
                else { var r = rec; if (r != null && r.Cam != null) { r.CamX = (float)x0; r.CamY = (float)y0; r.CamS = (float)s0; } }
            };
            p.Show(); p.Activate();
        }
    }

    // A see-through window over the whole screen: drag the camera picture where it should be in the video, and pull its corner to size it
    class CamPlacer : Window
    {
        public double X, Y, Size; public bool Ok; public Action<double, double, double> Moved;
        readonly CamFeed feed; readonly Canvas c = new Canvas(); readonly Border cam; readonly Image img = new Image { Stretch = Stretch.UniformToFill }; WriteableBitmap bmp; long seen; readonly DispatcherTimer t;
        double SW { get { return ActualWidth > 0 ? ActualWidth : Width; } }
        double SH { get { return ActualHeight > 0 ? ActualHeight : Height; } }
        public CamPlacer(CamFeed f, double x, double y, double size)
        {
            feed = f; X = x; Y = y; Size = size;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false;
            Background = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)); FlowDirection = FlowDirection.LeftToRight;
            // the main screen, in the same units as the window (the recorded screen is the main one)
            Left = 0; Top = 0; Width = SystemParameters.PrimaryScreenWidth; Height = SystemParameters.PrimaryScreenHeight; Content = c;
            // the frame of the video, so it is clear what the fractions mean
            cam = new Border { BorderBrush = (Brush)Application.Current.Resources["RedHi"], BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(4), Background = Brushes.Black, Child = img, Cursor = Cursors.SizeAll, ClipToBounds = true };
            var grip = new System.Windows.Shapes.Ellipse { Width = 22, Height = 22, Fill = (Brush)Application.Current.Resources["RedHi"], Stroke = Brushes.White, StrokeThickness = 3, Cursor = Cursors.SizeNWSE };
            c.Children.Add(cam); c.Children.Add(grip);
            // the help and the buttons, at the top middle
            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            var tip = new TextBlock { Text = L.T("اسحب صورة الكاميرا إلى المكان الذي تريده في الفيديو، واسحب الدائرة لتكبيرها أو تصغيرها."), Foreground = Brushes.White, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 16, 0), FlowDirection = L.En ? FlowDirection.LeftToRight : FlowDirection.RightToLeft };
            var ok = new Button { Content = L.T("تم"), Style = (Style)Application.Current.Resources["Primary"], MinWidth = 90, MinHeight = 36, Margin = new Thickness(0, 0, 8, 0) }; ok.Click += delegate { Ok = true; Close(); };
            var no = new Button { Content = L.T("إلغاء"), MinWidth = 90, MinHeight = 36 }; no.Click += delegate { Close(); };
            if (L.En) { bar.Children.Add(tip); bar.Children.Add(ok); bar.Children.Add(no); } else { bar.Children.Add(no); bar.Children.Add(ok); bar.Children.Add(tip); }
            var pill = new Border { Background = new SolidColorBrush(Color.FromArgb(235, 24, 24, 27)), CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 10, 10, 10), Child = bar };
            c.Children.Add(pill); Canvas.SetTop(pill, 28); pill.SizeChanged += delegate { Canvas.SetLeft(pill, Math.Max(0, (SW - pill.ActualWidth) / 2)); }; SizeChanged += delegate { Canvas.SetLeft(pill, Math.Max(0, (SW - pill.ActualWidth) / 2)); };
            Action lay = delegate
            {
                double w = Size * SW, h = w * feed.H / Math.Max(1, feed.W); cam.Width = w; cam.Height = h;
                X = Math.Max(0, Math.Min(1 - w / SW, X)); Y = Math.Max(0, Math.Min(1 - h / SH, Y));
                Canvas.SetLeft(cam, X * SW); Canvas.SetTop(cam, Y * SH); Canvas.SetLeft(grip, X * SW + w - 13); Canvas.SetTop(grip, Y * SH + h - 13);
                if (Moved != null) Moved(X, Y, Size);
            };
            Loaded += delegate { lay(); };
            Point from = new Point(); double fx = 0, fy = 0, fs = 0; bool moving = false, sizing = false;
            cam.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { moving = true; from = e.GetPosition(c); fx = X; fy = Y; cam.CaptureMouse(); e.Handled = true; };
            grip.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { sizing = true; from = e.GetPosition(c); fs = Size; grip.CaptureMouse(); e.Handled = true; };
            MouseMove += delegate(object o, MouseEventArgs e)
            {
                if (!moving && !sizing) return; var p = e.GetPosition(c);
                if (moving) { X = fx + (p.X - from.X) / SW; Y = fy + (p.Y - from.Y) / SH; }
                else Size = Math.Max(0.08, Math.Min(0.6, fs + (p.X - from.X) / SW));
                lay();
            };
            MouseLeftButtonUp += delegate { moving = sizing = false; cam.ReleaseMouseCapture(); grip.ReleaseMouseCapture(); };
            KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); else if (e.Key == Key.Enter) { Ok = true; Close(); } };
            t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            t.Tick += delegate
            {
                var px = feed.Newest(ref seen); if (px == null) return;
                if (bmp == null) { bmp = new WriteableBitmap(feed.W, feed.H, 96, 96, PixelFormats.Bgr32, null); img.Source = bmp; }
                bmp.WritePixels(new Int32Rect(0, 0, feed.W, feed.H), px, feed.W * 4, 0);
            };
            t.Start(); Closed += delegate { t.Stop(); };
        }
    }
}
