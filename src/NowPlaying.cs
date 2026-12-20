using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;
using WF = Windows.Foundation;

namespace JesseMode
{
    // The song a music app is playing, as Windows' media controls report it
    class Track
    {
        public string App, Title, Artist; public bool Playing, CanPrev, CanNext; public double Pos, Len; public DateTime At; public byte[] Art;
        public string Key { get { return App + "|" + Title + "|" + Artist; } }
        // Where the song is now: Windows reports the position only now and then
        public double Now { get { double p = Pos + (Playing ? (DateTime.UtcNow - At).TotalSeconds : 0); return Len > 0 ? Math.Max(0, Math.Min(Len, p)) : 0; } }
    }

    // Watches the media sessions of Windows on its own thread and reports the one that matters
    class MediaWatch
    {
        readonly Func<string, bool> allowed; public Action<Track> Changed; volatile bool stop; Thread th; GlobalSystemMediaTransportControlsSession cur; string artKey; byte[] art;
        public MediaWatch(Func<string, bool> allowed) { this.allowed = allowed; }
        public void Start() { if (th != null) return; stop = false; th = new Thread(Loop) { IsBackground = true, Name = "media" }; th.SetApartmentState(ApartmentState.MTA); th.Start(); }
        public void Stop() { stop = true; th = null; cur = null; }

        static T Wait<T>(WF.IAsyncOperation<T> op, int ms)
        {
            var i = (WF.IAsyncInfo)op; var sw = System.Diagnostics.Stopwatch.StartNew();
            while (i.Status == WF.AsyncStatus.Started && sw.ElapsedMilliseconds < ms) Thread.Sleep(4);
            if (i.Status != WF.AsyncStatus.Completed) throw new TimeoutException(); return op.GetResults();
        }
        void Loop()
        {
            GlobalSystemMediaTransportControlsSessionManager m = null;
            while (!stop)
            {
                Track t = null;
                try
                {
                    if (m == null) m = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 3000);
                    var c = m.GetCurrentSession(); string cid = c == null ? null : c.SourceAppUserModelId;
                    GlobalSystemMediaTransportControlsSession best = null; bool bestOn = false;
                    foreach (var s in m.GetSessions())
                    {
                        string id = s.SourceAppUserModelId ?? ""; if (!allowed(id)) continue;
                        bool on = s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                        if (best == null || (on && !bestOn) || (on == bestOn && id == cid)) { best = s; bestOn = on; } // a playing one first, then the one Windows calls current
                    }
                    cur = best;
                    if (best != null)
                    {
                        var pr = Wait(best.TryGetMediaPropertiesAsync(), 2000); var pb = best.GetPlaybackInfo(); var tl = best.GetTimelineProperties();
                        t = new Track
                        {
                            App = best.SourceAppUserModelId, Title = pr.Title, Artist = string.IsNullOrEmpty(pr.Artist) ? pr.AlbumArtist : pr.Artist,
                            Playing = pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing, CanPrev = pb.Controls.IsPreviousEnabled, CanNext = pb.Controls.IsNextEnabled,
                            Pos = tl.Position.TotalSeconds, Len = (tl.EndTime - tl.StartTime).TotalSeconds, At = tl.LastUpdatedTime.UtcDateTime
                        };
                        if (t.At > DateTime.UtcNow || t.At < DateTime.UtcNow.AddDays(-1)) t.At = DateTime.UtcNow;
                        if (t.Key != artKey) { artKey = t.Key; art = null; try { art = Thumb(pr.Thumbnail); } catch (Exception) { } }
                        t.Art = art; if (string.IsNullOrEmpty(t.Title)) t = null;
                    }
                }
                catch (Exception) { m = null; cur = null; } // older Windows or the service restarted: try again next time
                var h = Changed; if (h != null && !stop) h(t);
                for (int i = 0; i < 8 && !stop; i++) Thread.Sleep(100);
            }
        }
        static byte[] Thumb(IRandomAccessStreamReference r)
        {
            if (r == null) return null; var s = Wait(r.OpenReadAsync(), 2000);
            uint n = (uint)Math.Min(s.Size, 4 << 20); if (n == 0) return null;
            var dr = new DataReader(s.GetInputStreamAt(0)); Wait(dr.LoadAsync(n), 2000); var b = new byte[n]; dr.ReadBytes(b); return b;
        }
        // 0 play or pause, 1 next, -1 previous
        public void Do(int k)
        {
            var s = cur; if (s == null) return;
            ThreadPool.QueueUserWorkItem(delegate { try { var asked = k == 0 ? s.TryTogglePlayPauseAsync() : k > 0 ? s.TrySkipNextAsync() : s.TrySkipPreviousAsync(); } catch (Exception) { } });
        }

        // A short name for the app behind a media session
        public static string AppName(string id)
        {
            string l = (id ?? "").ToLowerInvariant();
            string[,] known = { { "spotify", "Spotify" }, { "zunemusic", "Media Player" }, { "applemusic", "Apple Music" }, { "itunes", "iTunes" }, { "deezer", "Deezer" }, { "anghami", "Anghami" }, { "tidal", "TIDAL" }, { "youtube", "YouTube Music" }, { "soundcloud", "SoundCloud" }, { "amazonmusic", "Amazon Music" }, { "vlc", "VLC" }, { "brave", "Brave" }, { "msedge", "Edge" }, { "chrome", "Chrome" }, { "firefox", "Firefox" }, { "opera", "Opera" } };
            for (int i = 0; i < known.GetLength(0); i++) if (l.Contains(known[i, 0])) return known[i, 1];
            string n = id ?? ""; int b = n.LastIndexOf('!'); if (b >= 0) n = n.Substring(b + 1); if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
            int d = n.LastIndexOf('.'); if (d >= 0 && d < n.Length - 1) n = n.Substring(d + 1); return n.Length > 24 ? n.Substring(0, 24) : n;
        }
    }

    // The small player at the top of the screen: the song, its picture, play/pause, next, previous, and the AUX level
    class NowPlaying
    {
        public string Pos = "center"; // right, center or left at the top of the screen (Settings)
        const string GPrev = "", GNext = "", GPlay = "", GPause = "", GVol = "", GMusic = "";
        Window w; Grid outer; StackPanel root; Cut card, volCard; Vinyl disc, miniDisc; Button mini; bool small; TextBlock title, artist, app, tPos, tLen, pct, playG; Border barBack, barFill; Grid barRow; Slider sl; Button vol;
        readonly TranslateTransform slide = new TranslateTransform(); readonly TranslateTransform volSlide = new TranslateTransform();
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; DateTime until; Track last; bool volOpen, hiding, setting;
        public Func<double> GetVol; public Action<double> SetVol; public Action<int> Act;
        const double Size = 0.66; // the whole window at 66% of its first size
        const int Idle = 10;      // seconds without a touch before the player fades away and leaves its small record at the top
        static FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        static TextBlock Glyph(string g, double size) { return new TextBlock { Text = g, FontFamily = Icons, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
        Button Btn(string g, double size, string tip, Action a, out TextBlock glyph)
        {
            var tb = Glyph(g, size); tb.SetResourceReference(TextBlock.ForegroundProperty, "Text"); glyph = tb;
            var b = new Button { Style = (Style)Application.Current.Resources["Round"], Width = 38, Height = 38, Content = tb, Focusable = false, ToolTip = tip, Margin = new Thickness(2, 0, 2, 0) };
            b.Click += delegate { until = DateTime.UtcNow.AddSeconds(Idle); a(); }; return b;
        }
        void Make()
        {
            disc = new Vinyl(false) { Width = 72, Height = 72, VerticalAlignment = VerticalAlignment.Center }; // the record turns while the song plays

            title = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }; title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            artist = new TextBlock { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) }; artist.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            app = new TextBlock { FontSize = 11, Margin = new Thickness(0, 3, 0, 0) }; app.SetResourceReference(TextBlock.ForegroundProperty, "RedHi");
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 10, 0) }; words.Children.Add(title); words.Children.Add(artist); words.Children.Add(app);

            TextBlock g;
            var prev = Btn(GPrev, 14, L.T("السابق"), delegate { Act(-1); }, out g);
            var playFace = new Grid { Width = 42, Height = 42 }; playFace.Children.Add(new System.Windows.Shapes.Ellipse { Fill = (Brush)Application.Current.Resources["Red"] }); playG = Glyph(GPause, 16); playG.Foreground = Brushes.White; playFace.Children.Add(playG);
            var play = new Button { Style = (Style)Application.Current.Resources["Round"], Width = 44, Height = 44, Content = playFace, Focusable = false, ToolTip = L.T("تشغيل / إيقاف مؤقت"), Margin = new Thickness(2, 0, 2, 0) };
            play.Click += delegate { until = DateTime.UtcNow.AddSeconds(Idle); Act(0); if (last != null) { last.Pos = last.Now; last.At = DateTime.UtcNow; last.Playing = !last.Playing; Fill(last, false); } };
            var next = Btn(GNext, 14, L.T("التالي"), delegate { Act(1); }, out g);
            vol = Btn(GVol, 15, L.T("مستوى قناة AUX"), ToggleVol, out g);
            var keys = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) }; keys.Children.Add(prev); keys.Children.Add(play); keys.Children.Add(next); keys.Children.Add(new Border { Width = 1, Height = 24, Margin = new Thickness(6, 0, 4, 0) }); ((Border)keys.Children[3]).SetResourceReference(Border.BackgroundProperty, "Line"); keys.Children.Add(vol);

            // the song on top (its record, its name, its line), the buttons under it
            var top = new Grid(); top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); top.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(words, 1); top.Children.Add(disc); top.Children.Add(words);

            tPos = new TextBlock { FontSize = 10.5, Width = 38 }; tLen = new TextBlock { FontSize = 10.5, Width = 38, TextAlignment = TextAlignment.Right }; tPos.SetResourceReference(TextBlock.ForegroundProperty, "Dim"); tLen.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            barBack = new Border { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) }; barBack.SetResourceReference(Border.BackgroundProperty, "Line");
            barFill = new Border { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; barFill.SetResourceReference(Border.BackgroundProperty, "RedHi"); barBack.Child = barFill;
            barRow = new Grid { Margin = new Thickness(0, 10, 0, 0) }; barRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); barRow.ColumnDefinitions.Add(new ColumnDefinition()); barRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(barBack, 1); Grid.SetColumn(tLen, 2); barRow.Children.Add(tPos); barRow.Children.Add(barBack); barRow.Children.Add(tLen);

            var body = new StackPanel(); body.Children.Add(top); body.Children.Add(barRow); body.Children.Add(keys);
            card = new Cut { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Padding = new Thickness(12, 12, 14, 10), Child = body, Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = 0.28 } };
            card.SetResourceReference(Border.BackgroundProperty, "Panel"); card.SetResourceReference(Border.BorderBrushProperty, "Line");

            // The AUX level, across, under the player
            sl = new Slider { Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), Focusable = false };
            pct = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Width = 40, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center }; pct.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            var lbl = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; var vg = Glyph(GVol, 14); vg.SetResourceReference(TextBlock.ForegroundProperty, "RedHi"); lbl.Children.Add(vg);
            var at = new TextBlock { Text = "AUX", FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; at.SetResourceReference(TextBlock.ForegroundProperty, "Text"); lbl.Children.Add(at);
            var vrow = new Grid(); vrow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); vrow.ColumnDefinitions.Add(new ColumnDefinition()); vrow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(sl, 1); Grid.SetColumn(pct, 2); vrow.Children.Add(lbl); vrow.Children.Add(sl); vrow.Children.Add(pct);
            volCard = new Cut { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(18, 8, 18, 0), Child = vrow, Visibility = Visibility.Collapsed, RenderTransform = volSlide, Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Direction = 270, Opacity = 0.22 } };
            volCard.SetResourceReference(Border.BackgroundProperty, "Panel"); volCard.SetResourceReference(Border.BorderBrushProperty, "Line");
            sl.ValueChanged += delegate { pct.Text = sl.Value.ToString("0") + "%"; until = DateTime.UtcNow.AddSeconds(Idle); if (!setting && SetVol != null) SetVol(Math.Round(sl.Value)); };
            sl.MouseDoubleClick += delegate { sl.Value = 100; };

            root = new StackPanel { Margin = new Thickness(16, 6, 16, 22), RenderTransform = slide, LayoutTransform = new ScaleTransform(Size, Size) }; root.Children.Add(card); root.Children.Add(volCard);
            // the small record left at the top when the player fades away: a click brings the player back
            miniDisc = new Vinyl(false) { Width = 30, Height = 30, IsHitTestVisible = false };
            var face = new Grid { Width = 40, Height = 40 }; var back = new System.Windows.Shapes.Ellipse(); back.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Panel"); back.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Line"); face.Children.Add(back); face.Children.Add(miniDisc);
            mini = new Button { Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) }, Content = face, Focusable = false, Cursor = Cursors.Hand, ToolTip = L.T("إظهار المشغل"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 6, 16, 6), Visibility = Visibility.Collapsed, Opacity = 0.75,
                Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Direction = 270, Opacity = 0.3 } };
            System.Windows.Automation.AutomationProperties.SetName(mini, L.T("إظهار المشغل"));
            mini.MouseEnter += delegate { mini.Opacity = 1; }; mini.MouseLeave += delegate { mini.Opacity = 0.75; }; mini.Click += delegate { Show(); };
            outer = new Grid(); outer.Children.Add(root); outer.Children.Add(mini);
            w = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Width = 500 * Size, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Focusable = false, FlowDirection = FlowDirection.LeftToRight, Title = "Jesse Mode", FontFamily = new FontFamily("Segoe UI"), Content = outer };
            w.SourceInitialized += delegate { Float.Quiet(w, false); };
            tick.Tick += delegate { Tick(); };
        }

        static string Time(double s) { if (s < 0 || double.IsNaN(s)) s = 0; var t = TimeSpan.FromSeconds(Math.Floor(s)); return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss"); }
        void Fill(Track t, bool song)
        {
            title.Text = t.Title; artist.Text = t.Artist ?? ""; artist.Visibility = string.IsNullOrEmpty(t.Artist) ? Visibility.Collapsed : Visibility.Visible; app.Text = MediaWatch.AppName(t.App);
            playG.Text = t.Playing ? GPause : GPlay;
            disc.Spinning = miniDisc.Spinning = t.Playing;
            Progress();
        }
        void Progress()
        {
            var t = last; if (t == null) return; bool has = t.Len > 1; barRow.Visibility = has ? Visibility.Visible : Visibility.Collapsed; if (!has) return;
            double now = t.Now; tPos.Text = Time(now); tLen.Text = Time(t.Len); barFill.Width = Math.Max(0, barBack.ActualWidth * now / t.Len);
        }

        // Called about once a second with what is playing (null: nothing)
        public void Update(Track t)
        {
            if (w == null) Make();
            if (t == null) { last = null; if (w.IsVisible && !root.IsMouseOver) Hide(); return; }
            bool song = last == null || last.Key != t.Key, started = t.Playing && (last == null || !last.Playing);
            if (!song && t.Art == null && last.Art != null) t.Art = last.Art;
            last = t; if (w.IsVisible || song || started) Fill(t, song);
            if (t.Playing && (song || started)) Show();
        }
        public void Show()
        {
            if (w == null) Make(); hiding = false;
            var a = SystemParameters.WorkArea; w.Left = Pos == "left" ? a.Left + 16 : Pos == "right" ? a.Right - w.Width - 16 : a.Left + (a.Width - w.Width) / 2; w.Top = a.Top;
            mini.HorizontalAlignment = Pos == "left" ? HorizontalAlignment.Left : Pos == "right" ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            until = DateTime.UtcNow.AddSeconds(Idle);
            bool wasSmall = small; small = false;
            if (wasSmall) { mini.BeginAnimation(UIElement.OpacityProperty, null); mini.Visibility = Visibility.Collapsed; root.Visibility = Visibility.Visible; }
            if (!w.IsVisible || wasSmall)
            {
                if (!w.IsVisible) { volOpen = false; volCard.Visibility = Visibility.Collapsed; w.Show(); }
                root.Opacity = 0;
                var e = new CubicEase { EasingMode = EasingMode.EaseOut };
                slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-60, 0, TimeSpan.FromMilliseconds(380)) { EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } });
                root.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = e });
            }
            else if (root.Opacity < 1 || slide.Y != 0) { slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250))); root.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200))); }
            Float.Top(new WindowInteropHelper(w).Handle); tick.Start(); Progress();
        }
        // Nobody touched the player for a while: it fades away and only its small record stays at the top of the screen
        void Small()
        {
            if (small || hiding || w == null || !w.IsVisible) return; small = true;
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(600)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            a.Completed += delegate
            {
                if (!small) return; root.Visibility = Visibility.Collapsed; volOpen = false; volCard.Visibility = Visibility.Collapsed;
                mini.Visibility = Visibility.Visible; mini.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 0.75, TimeSpan.FromMilliseconds(300)) { FillBehavior = FillBehavior.Stop });
            };
            root.BeginAnimation(UIElement.OpacityProperty, a);
        }
        // Nothing plays any more: the player and its small record both go
        public void Hide()
        {
            if (w == null || !w.IsVisible || hiding) return; hiding = true;
            if (small) { small = false; hiding = false; tick.Stop(); w.Hide(); mini.Visibility = Visibility.Collapsed; root.Visibility = Visibility.Visible; return; }
            var e = new CubicEase { EasingMode = EasingMode.EaseIn };
            var a = new DoubleAnimation(-60, TimeSpan.FromMilliseconds(260)) { EasingFunction = e };
            a.Completed += delegate { if (!hiding) return; hiding = false; tick.Stop(); w.Hide(); volOpen = false; volCard.Visibility = Visibility.Collapsed; };
            slide.BeginAnimation(TranslateTransform.YProperty, a); root.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(240)));
        }
        void Tick()
        {
            if (hiding) return; if (DateTime.UtcNow.Second % 2 == 0) Float.Top(new WindowInteropHelper(w).Handle);
            if (small) return; Progress();
            if (root.IsMouseOver || Mouse.LeftButton == MouseButtonState.Pressed && sl.IsMouseCaptureWithin) until = DateTime.UtcNow.AddSeconds(Idle);
            if (DateTime.UtcNow > until) Small();
        }
        void ToggleVol()
        {
            volOpen = !volOpen; var e = new CubicEase { EasingMode = EasingMode.EaseOut };
            if (volOpen)
            {
                setting = true; sl.Value = GetVol == null ? 100 : GetVol(); pct.Text = sl.Value.ToString("0") + "%"; setting = false;
                volCard.Visibility = Visibility.Visible;
                volSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-18, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = e });
                volCard.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
            }
            else
            {
                var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160)); a.Completed += delegate { if (!volOpen) volCard.Visibility = Visibility.Collapsed; };
                volSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-12, TimeSpan.FromMilliseconds(160))); volCard.BeginAnimation(UIElement.OpacityProperty, a);
            }
        }
        // The AUX level changed somewhere else (the mixer): follow it while the bar is open
        public void VolChanged(double v) { if (sl == null || !volOpen || sl.IsMouseCaptureWithin) return; setting = true; sl.Value = v; setting = false; }
        public void Close() { tick.Stop(); if (w != null) w.Close(); }
    }

    partial class MainUi
    {
        MediaWatch media; NowPlaying np; volatile string[] auxExes = new string[0];
        static readonly string[] MusicApps = { "spotify", "applemusic", "zunemusic", "itunes", "deezer", "anghami", "tidal", "youtube", "ytmusic", "soundcloud", "amazonmusic", "foobar", "musicbee", "aimp", "winamp" };
        bool MediaAllowed(string id)
        {
            string l = id.ToLowerInvariant(); if (MusicApps.Any(l.Contains)) return true;
            foreach (var e in auxExes) if (e.Length > 1 && l.Contains(e)) return true; return false; // any program the user put in the AUX channel
        }
        void BuildNowPlaying()
        {
            np = new NowPlaying { Act = delegate(int k) { if (media != null) media.Do(k); }, GetVol = delegate { return Shown(Chan("aux")); }, Pos = st.NpPos };
            np.SetVol = delegate(double v) { var ch = Chan("aux"); ch.Vol = Own(v); Col c; if (cols.TryGetValue("aux", out c) && c.Fader != null) c.Fader.Value = v; else PushMix(); Dirty(); };
            ApplyNowPlaying();
        }
        void ApplyNowPlaying()
        {
            if (st.NoNowPlaying) { if (media != null) { media.Stop(); media = null; } if (np != null) np.Hide(); return; }
            if (media != null) return;
            media = new MediaWatch(MediaAllowed); var me = media;
            media.Changed = delegate(Track t) { w.Dispatcher.BeginInvoke(new Action(delegate { if (media != me || exiting) return; auxExes = st.Apps.Where(a => a.Ch == "aux").Select(a => Path.GetFileNameWithoutExtension(a.Exe).ToLowerInvariant()).ToArray(); np.Update(t); })); };
            auxExes = st.Apps.Where(a => a.Ch == "aux").Select(a => Path.GetFileNameWithoutExtension(a.Exe).ToLowerInvariant()).ToArray();
            media.Start();
        }
        void StopNowPlaying() { if (media != null) media.Stop(); media = null; if (np != null) np.Close(); }
    }
}
