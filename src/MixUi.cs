using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace JesseMode
{
    // One sound in the mix: the whole sound (48 kHz stereo) and how loud it goes in.
    // After splitting Voice and Music hold its two parts; each lane can be muted, or played alone (solo), on its own.
    // Src, SrcVoice and SrcMusic are the sound as it came: Data, Voice and Music are made from them with the editing tools (Edit).
    class MixTrack
    {
        public string Name; public float[] Data, Voice, Music, Src, SrcVoice, SrcMusic; public double Vol = 1;
        public bool Mute, MuteVoice, MuteMusic, Solo, SoloVoice, SoloMusic, Separated, Splitting, Working;
        public MixEdit Edit = new MixEdit();
        public object Lane; public object LaneKey { get { return Lane ?? this; } } // pieces cut from one sound share its lane
        public string SrcPath, File, VoiceFile, MusicFile; public byte[] VoiceRaw, MusicRaw; // where it came from; its files in the project; the parts as the server sent them
        public float[] Peaks, VoicePeaks, MusicPeaks; // the loudest sample in every 1/100 second, for the lanes
        public bool Split { get { return Separated && Voice != null && Music != null; } }
        public double Seconds { get { return Data.Length / 2.0 / AudioStream.Rate; } }
        public double End { get { return Edit.Offset + Seconds; } } // where it ends on the time of the mix
        public static float[] PeaksOf(float[] d)
        {
            int frames = d.Length / 2, step = AudioStream.Rate / 100, n = Math.Max(1, (frames + step - 1) / step); var p = new float[n];
            for (int i = 0; i < n; i++) { float m = 0; int a = i * step, b = Math.Min(frames, a + step); for (int j = a; j < b; j++) { float v = Math.Max(Math.Abs(d[2 * j]), Math.Abs(d[2 * j + 1])); if (v > m) m = v; } p[i] = m; }
            return p;
        }
    }

    // One Sound: a small sound editor. Sounds from files, each a record that turns while it plays, edited with the tools
    // (speed, pitch, voice effects, bass and treble, echo, fades, reverse...), split into voice and music, and mixed into one new sound.
    // A Pro page: without Pro its button opens the payment window.
    // The page: records in the middle (two empty circles with + to start; more can be added) and one panel at the bottom
    // with the round buttons and a lane for every sound (its voice and its music once split), each lane with its own mute and solo.
    partial class MainUi
    {
        const string ProMix = "صوت واحد";
        const int MixMax = 12;           // sounds in one mix
        const int MixStart = 2;          // empty circles on an empty page
        const double MixSize = 293;      // a circle
        readonly List<MixTrack> mixTracks = new List<MixTrack>();
        WrapPanel mixStage; StackPanel mixLanes; readonly List<MixWave> mixWaves = new List<MixWave>(); double mixAt;
        TextBlock mixTime; Button mixPlay, mixStopBtn, mixUndoBtn, mixRedoBtn, mixTrimBtn, mixSaveBtn, mixAddBtn;
        int mixSlots = MixStart; MixTrack mixNew; bool mixBusy, mixGrow; ScrollViewer mixStageScroll; Border mixModeHost;

        void BuildMix()
        {
            var page = F<Grid>("PgMix");
            // the top: the title, and on its other side + (add a sound) and the red Save
            var header = new Grid(); header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(Title(L.T(ProMix), "عدّل أصواتك وادمجها في صوت واحد جديد، وافصل الكلام عن الموسيقى."));
            var topActs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, 10) }; Grid.SetColumn(topActs, 1); header.Children.Add(topActs);
            mixAddBtn = MixRound("", L.T("إضافة صوت جديد"), 42, 16); ((TextBlock)mixAddBtn.Content).Foreground = B("RedHi"); mixAddBtn.Margin = new Thickness(0, 0, 10, 0); mixAddBtn.Click += delegate { MixAddCircle(); }; topActs.Children.Add(mixAddBtn);
            var keep = new Button { Content = L.T("حفظ المشروع"), MinWidth = 104, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }; keep.Click += delegate { ProjSaveClick(); }; topActs.Children.Add(keep);
            mixSaveBtn = new Button { Style = S("Primary"), MinWidth = 104, VerticalAlignment = VerticalAlignment.Center }; mixSaveBtn.Click += delegate { MixSave(); }; topActs.Children.Add(mixSaveBtn);
            Action face = delegate { mixSaveBtn.Content = WithLock("تنزيل"); MixToolsFace(); }; face(); proFaces.Add(face);
            topActs.Children.Insert(0, MixConvertButton()); // turn any clip into an MP3
            F<StackPanel>("MixHost").Children.Add(header);

            // the circles
            mixStage = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 6) };
            var sv = mixStageScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = mixStage }; Grid.SetRow(sv, 1); page.Children.Add(sv);

            // the panel: the round buttons on top, the lanes under them
            var top = new Grid();
            foreach (var wd in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) }) top.ColumnDefinitions.Add(new ColumnDefinition { Width = wd });
            mixPlay = MixRound("", L.T("تشغيل"), 52, 18); mixPlay.Click += delegate { if (mixPlaying) MixHead(mixA); MixPlayNow(); }; Grid.SetColumn(mixPlay, 0); top.Children.Add(mixPlay); // play only plays; again = from the start
            mixStopBtn = MixRound("", L.T("إيقاف"), 44, 15); mixStopBtn.Click += delegate { MixStop(); }; Grid.SetColumn(mixStopBtn, 1); top.Children.Add(mixStopBtn);
            mixUndoBtn = MixRound("", L.T("تراجع") + " (Ctrl+Z)", 44, 15); mixUndoBtn.Click += delegate { MixUndoNow(); }; Grid.SetColumn(mixUndoBtn, 2); top.Children.Add(mixUndoBtn);
            mixRedoBtn = MixRound("", L.T("إعادة") + " (Ctrl+Y)", 44, 15); mixRedoBtn.Click += delegate { MixRedoNow(); }; Grid.SetColumn(mixRedoBtn, 3); top.Children.Add(mixRedoBtn);
            foreach (var b in new[] { mixUndoBtn, mixRedoBtn }) { b.IsEnabled = false; ToolTipService.SetShowOnDisabled(b, true); }
            mixTick.Tick += delegate { MixTickNow(); }; mixSoon.Tick += delegate { mixSoon.Stop(); if (mixPlaying) MixPlayNow(); };
            mixTime = new TextBlock { Style = S("Sub"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(10, 0, 10, 0) };
            Grid.SetColumn(mixTime, 4); top.Children.Add(mixTime);
            mixTrimBtn = MixRound("", L.T("قص"), 44, 16); // not shown: the tools have the scissors; it keeps the trim's state
            mixWhole = new Button { Style = S("Flat"), Content = L.T("الصوت كاملًا"), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), ToolTip = L.T("ألغِ القص وارجع للصوت كاملًا") };
            mixWhole.Click += delegate { MixEdges(0, 1); }; Grid.SetColumn(mixWhole, 5); mixWhole.HorizontalAlignment = HorizontalAlignment.Right; top.Children.Add(mixWhole);
            mixModeHost = new Border { HorizontalAlignment = L.En ? HorizontalAlignment.Right : HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }; Grid.SetColumn(mixModeHost, 5); top.Children.Add(mixModeHost);
            foreach (var b in new[] { mixPlay, mixStopBtn, mixSaveBtn, mixAddBtn }) ToolTipService.SetShowOnDisabled(b, true);
            mixLanes = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            // many sounds: the lanes scroll inside the panel, so the records keep their room
            var laneScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 236, Content = mixLanes, Margin = new Thickness(0, 12, 0, 0) };
            var rule = new Border { Height = 1, Background = B("Line"), Margin = new Thickness(-16, 12, -16, 0) };
            laneScroll.Margin = new Thickness(0, 4, 0, 0);
            var panel = new StackPanel(); panel.Children.Add(top); panel.Children.Add(rule); panel.Children.Add(MixRulerRow(laneScroll)); panel.Children.Add(laneScroll);

            // the panel stands out from the page: white, with an edge and a soft shadow
            var box = new Border { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 8, 0, 0), Child = panel,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = 0.14 } };
            Grid.SetRow(box, 2); page.Children.Add(box);

            // the side: projects and the files used lately, beside the records and the panel
            page.ColumnDefinitions.Add(new ColumnDefinition()); page.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) }); page.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) }); Grid.SetColumnSpan(F<StackPanel>("MixHost"), 3);
            var side = MixSide(); Grid.SetColumn(side, 2); Grid.SetRow(side, 1); Grid.SetRowSpan(side, 2); side.Margin = new Thickness(0, 8, 0, 0); page.Children.Add(side);
            MixDraw(); MixUndoHook(); w.SizeChanged += delegate { FitNav(); }; w.Loaded += delegate { FitNav(); };
        }
        Button MixRound(string glyph, string tip, double size, double font)
        {
            var b = new Button { Style = S("Round"), Width = size, Height = size, Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = tip,
                Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = font, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            System.Windows.Automation.AutomationProperties.SetName(b, tip); return b;
        }

        // ---------- the circles ----------
        // Draws the circles again. Every circle that stays slides from where it was to its new place;
        // a new empty circle grows out of the middle of the row.
        void MixDraw()
        {
            var was = new Dictionary<object, Point>();
            foreach (FrameworkElement e in mixStage.Children) if (e.Tag != null && e.IsLoaded) was[e.Tag] = e.TranslatePoint(new Point(e.ActualWidth / 2, 0), mixStage);
            mixStage.Children.Clear(); mixDiscs.Clear();
            var lanes = MixLaneList(); int slots = Math.Min(MixMax, Math.Max(mixSlots, lanes.Count));
            foreach (var l in lanes) mixStage.Children.Add(MixCircle(l[0], l));
            for (int i = lanes.Count; i < slots; i++) mixStage.Children.Add(MixPlus(i));
            object grown = mixGrow ? (object)("plus" + (slots - 1)) : null; var added = mixNew; mixGrow = false; mixNew = null;
            if (grown != null || added != null) mixStage.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (mixStage.Children.Count <= 3) return;
                foreach (FrameworkElement e in mixStage.Children) if (Equals(e.Tag, grown) || (added != null && e.Tag == (object)added)) { MixScrollTo(e); break; }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
            if (SystemParameters.ClientAreaAnimation) mixStage.Dispatcher.BeginInvoke(new Action(delegate
            {
                double mid = mixStage.ActualWidth / 2;
                foreach (FrameworkElement e in mixStage.Children)
                {
                    if (!e.IsLoaded) continue; var now = e.TranslatePoint(new Point(e.ActualWidth / 2, 0), mixStage);
                    Point old; bool born = Equals(e.Tag, grown);
                    if (born) MixMove(e, mid - now.X, 0.15, 520);
                    else if (e.Tag == (object)added) MixMove(e, 0, 0.6, 380);
                    else if (was.TryGetValue(e.Tag, out old) && Math.Abs(old.X - now.X) > 1) MixMove(e, old.X - now.X, 1, 420);
                }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
            if (Math.Abs(MixSeconds - mixLen) > 0.001) { mixLen = MixSeconds; mixA = 0; mixB = 1; }
            MixLanesDraw(); MixFaces(); MixSpin(); MixToolsFace(); ProjDirty();
            if (mixPlaying) { if (MixAudible(true)) MixPlayNow(); else MixStop(); }
        }
        // Moves a circle in from dx pixels away while it grows from the scale given, and fades in when it starts small
        static void MixMove(FrameworkElement e, double dx, double from, int ms)
        {
            var tt = new TranslateTransform(); var s = new ScaleTransform(from, from); var g = new TransformGroup(); g.Children.Add(s); g.Children.Add(tt);
            e.RenderTransform = g; e.RenderTransformOrigin = new Point(0.5, 0.4); var d = TimeSpan.FromMilliseconds(ms);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            if (dx != 0) tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, d) { EasingFunction = ease });
            if (from != 1) { var back = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut }; s.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(from, 1, d) { EasingFunction = back }); s.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(from, 1, d) { EasingFunction = back }); }
            if (from < 0.5) e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms * 0.6)));
        }
        // The empty circle: an outline with + inside. A click opens the file picker.
        FrameworkElement MixPlus(int slot)
        {
            var g = new Grid { Width = MixSize, Height = MixSize };
            g.Children.Add(new Ellipse { Stroke = B("RedHi"), StrokeThickness = 2.5, StrokeDashArray = new DoubleCollection { 4, 3 }, Fill = Brushes.Transparent });
            g.Children.Add(new TextBlock { Text = "+", FontSize = MixSize * 0.3, FontWeight = FontWeights.Light, Foreground = B("RedHi"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, MixSize * 0.05) });
            var b = new Button { Content = g, Cursor = Cursors.Hand, ToolTip = L.T("أضف صوتًا من ملف"), Style = S("Bare"), Focusable = true };
            var hole = (Ellipse)g.Children[0]; b.MouseEnter += delegate { hole.Fill = B("CardHi"); }; b.MouseLeave += delegate { hole.Fill = Brushes.Transparent; };
            System.Windows.Automation.AutomationProperties.SetName(b, L.T("أضف صوتًا من ملف"));
            b.Click += delegate { MixFromFile(); };
            var sp = new StackPanel { Margin = new Thickness(18, 10, 18, 10), Tag = "plus" + slot }; sp.Children.Add(b);
            sp.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("أضف صوتًا من ملف"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) });
            return sp;
        }

        // A sound: a record (it turns while it is heard), and under it its name, its length, its volume and its buttons:
        // the editing tools, voice and music apart, and delete
        readonly Dictionary<MixTrack, Vinyl> mixDiscs = new Dictionary<MixTrack, Vinyl>();
        static string MixLen(double sec) { int s = (int)Math.Round(sec); return (s / 60) + ":" + (s % 60).ToString("00"); }
        double MixSeconds { get { return mixTracks.Count == 0 ? 0 : mixTracks.Max(t => t.End); } }
        void MixTimeText() { double len = MixSeconds; bool cut = mixA > 0.0005 || mixB < 0.9995; mixTime.Text = MixLen(len * mixAt) + " / " + MixLen(len) + (cut ? "   ✂ " + MixLen(len * (mixB - mixA)) : ""); }
        // what the buttons can do now; play, trim and save come to life with the mixing (next stages)
        void MixFaces()
        {
            int slots = Math.Min(MixMax, Math.Max(mixSlots, MixLaneCount));
            mixAddBtn.IsEnabled = slots < MixMax; mixAddBtn.ToolTip = slots < MixMax ? L.T("إضافة صوت جديد") : string.Format(L.T("يمكنك دمج {0} أصوات كحد أقصى."), MixMax);
            mixTrimBtn.IsEnabled = mixSaveBtn.IsEnabled = mixTracks.Count > 0; MixTrimFace();
            if (mixTracks.Count == 0 && mixTrimming) MixTrimMode(false);
            mixPlay.IsEnabled = mixTracks.Count > 0; MixPlayFace();
            mixSaveBtn.ToolTip = mixTracks.Count > 0 ? L.T("احفظ الصوت في ملف") : L.T("أضف صوتًا أولًا");
            MixTimeText();
        }

        // ---------- playing the mix ----------
        // The mix is heard only in your headphones (nobody in the call hears it). It plays from the playhead;
        // a change of volume, mute, playhead or sounds while it plays makes it play again from where it is.
        readonly System.Windows.Threading.DispatcherTimer mixTick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        readonly System.Windows.Threading.DispatcherTimer mixSoon = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        readonly System.Diagnostics.Stopwatch mixClock = new System.Diagnostics.Stopwatch();
        bool mixPlaying, mixTrimming; double mixFrom, mixUntil, mixA, mixB = 1, mixLen; Button mixWhole; const string MixPid = "mix";
        // which parts of a sound are heard: the whole sound, or its voice and/or its music once split.
        // While playing, a lane on solo is heard alone (with any other lanes on solo); saving ignores solo and keeps the mutes.
        bool MixAnySolo { get { return mixTracks.Any(t => t.Split ? t.SoloVoice || t.SoloMusic : t.Solo); } }
        IEnumerable<float[]> MixParts(MixTrack t, bool play)
        {
            bool solo = play && MixAnySolo;
            if (!t.Split) { if (solo ? t.Solo : !t.Mute) yield return t.Data; yield break; }
            if (solo ? t.SoloVoice : !t.MuteVoice) yield return t.Voice; if (solo ? t.SoloMusic : !t.MuteMusic) yield return t.Music;
        }
        bool MixHeard(MixTrack t, bool play) { return MixParts(t, play).Any(); }
        bool MixAudible(bool play) { return mixTracks.Any(t => t.Vol > 0 && MixParts(t, play).Any()); }
        // Adds every heard part times its volume, from one second to another (0 = to the end).
        // If the whole mix would go past full scale it is turned down as a whole, so it never clips and never pumps.
        float[] MixRender(double from, double to, bool play)
        {
            int frames = (int)Math.Round(MixSeconds * AudioStream.Rate);
            int a = Math.Max(0, Math.Min(frames, (int)(from * AudioStream.Rate))), b = to <= 0 ? frames : Math.Max(a, Math.Min(frames, (int)(to * AudioStream.Rate)));
            var o = new float[(b - a) * 2]; var whole = new float[frames * 2];
            foreach (var t in mixTracks) { float v = (float)t.Vol; if (v <= 0) continue; int off = (int)Math.Round(t.Edit.Offset * AudioStream.Rate) * 2; foreach (var d in MixParts(t, play)) { int n = Math.Min(d.Length, whole.Length - off); for (int i = 0; i < n; i++) whole[off + i] += d[i] * v; } }
            float pk = 0; for (int i = 0; i < whole.Length; i++) { float x = Math.Abs(whole[i]); if (x > pk) pk = x; }
            float g = pk > 0.98f ? 0.98f / pk : 1f;
            for (int i = 0; i < o.Length; i++) o[i] = whole[2 * a + i] * g;
            return o;
        }
        void MixPlayNow()
        {
            mixSoon.Stop();
            if (mixTracks.Count == 0) return;
            if (!MixAudible(true)) { ShowToast(L.T("كل المسارات مكتومة.")); MixStop(); return; }
            double len = MixSeconds; if (mixAt < mixA || mixAt >= mixB - 0.001) MixHead(mixA);
            mixFrom = mixAt * len; mixUntil = mixB * len;
            float[] d; try { d = MixRender(mixFrom, mixUntil, true); } catch (OutOfMemoryException) { ShowToast(L.T("الملف كبير جدًا.")); MixStop(); return; }
            if (d.Length < 2) { MixStop(); return; }
            eng.Preview(MixPid, d, 1f); mixClock.Restart(); mixPlaying = true; mixTick.Start(); MixPlayFace(); MixSpin();
        }
        void MixStop()
        {
            mixSoon.Stop(); mixTick.Stop(); mixClock.Stop();
            if (mixPlaying) eng.StopSound(MixPid); mixPlaying = false; MixPlayFace(); MixSpin();
        }
        void MixTickNow()
        {
            if (!mixStage.IsVisible) { MixStop(); return; } // left the page
            double len = MixSeconds, now = mixFrom + mixClock.Elapsed.TotalSeconds;
            if (len <= 0 || now >= mixUntil) { MixStop(); MixHead(mixA); return; }
            MixHead(now / len); MixSpin();
        }
        // moves the playhead on every lane and the time under it
        void MixHead(double f) { mixAt = Math.Max(0, Math.Min(1, f)); foreach (var mw in mixWaves) { mw.At = mixAt; mw.InvalidateVisual(); } MixRulerFace(); MixTimeText(); }
        void MixPlayFace()
        {
            ((TextBlock)mixPlay.Content).Text = ""; mixStopBtn.IsEnabled = mixPlaying;
            string tip = mixTracks.Count == 0 ? L.T("أضف صوتًا أولًا") : mixPlaying ? L.T("تشغيل من البداية") : L.T("تشغيل");
            mixPlay.ToolTip = tip; System.Windows.Automation.AutomationProperties.SetName(mixPlay, tip);
        }

        // ---------- voice and music apart (on the server) ----------
        // The first click sends the sound to the server, which splits it (about 10-30 seconds; a long one goes piece by piece, SplitPieces); then the sound has two lanes,
        // its voice and its music, each with its own mute. After that the button switches between the two parts and the whole sound.
        void MixSplitClick(Button at, MixTrack t)
        {
            if (t.Splitting) { ShowToast(L.T("جارٍ الفصل…")); return; }
            if (t.Voice == null) { MixSplit(t); return; }
            var m = new ContextMenu { FlowDirection = Dir, PlacementTarget = at, Placement = PlacementMode.Bottom };
            var apart = new MenuItem { Header = L.T("الكلام والموسيقى منفصلان"), IsCheckable = true, IsChecked = t.Separated };
            var whole = new MenuItem { Header = L.T("الصوت كاملًا"), IsCheckable = true, IsChecked = !t.Separated };
            apart.Click += delegate { t.Separated = true; MixDraw(); }; whole.Click += delegate { t.Separated = false; MixDraw(); };
            m.Items.Add(apart); m.Items.Add(whole); m.IsOpen = true;
        }
        void MixSplit(MixTrack t)
        {
            if (!Pro.On) { ProOffer(L.T("فصل الكلام")); return; }
            if (!Pro.HasSession) { ShowToast(L.T("سجّل الدخول بحسابك أولًا، ثم حاول.")); return; }
            if (t.Src.Length / 2 > SplitPieces.Longest * SplitPieces.Rate + SplitPieces.Rate / 2) { ShowToast(MixSplitError(new ProException("split_size"))); return; }
            t.Splitting = true; MixDraw();
            var data = t.Src;
            Task.Factory.StartNew(delegate
            {
                float[] voice = null, music = null; byte[] vraw = null, mraw = null; string bad = null; Pro.JobR first = null;
                try
                {
                    var plan = SplitPieces.Plan(data.Length / 2);
                    if (plan.Length == 1) { if (!MixSplitOne(data, ref first, out voice, out music, out vraw, out mraw)) bad = L.T("تعذّر فصل هذا الصوت. جرّب صوتًا آخر."); }
                    else
                    {
                        voice = new float[data.Length]; music = new float[data.Length];
                        foreach (var piece in plan)
                        {
                            float[] v, m; byte[] x, y;
                            if (!MixSplitOne(SplitPieces.Cut(data, piece), ref first, out v, out m, out x, out y)) { bad = L.T("تعذّر فصل هذا الصوت. جرّب صوتًا آخر."); break; }
                            SplitPieces.Put(voice, v, piece); SplitPieces.Put(music, m, piece);
                        }
                        if (bad == null) { vraw = MixMp3(voice, 1); mraw = MixMp3(music, 1); } // what the project keeps
                    }
                }
                catch (ProException e) { Program.Log(new Exception("split: " + e.Code)); bad = MixSplitError(e); }
                catch (TimeoutException) { bad = L.T("استغرق الفصل وقتًا طويلًا. حاول مرة أخرى."); }
                catch (System.Net.WebException e) { Program.Log(e); bad = L.T("تعذّر الاتصال بالخادم. تأكد من الإنترنت ثم حاول."); }
                catch (OutOfMemoryException) { bad = L.T("الملف كبير جدًا."); }
                catch (Exception e) { Program.Log(e); bad = L.T("تعذّر فصل هذا الصوت. جرّب صوتًا آخر."); }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    t.Splitting = false;
                    if (!mixTracks.Contains(t)) return; // deleted while it was being split
                    if (bad != null) { MixDraw(); ShowToast(bad); return; }
                    t.SrcVoice = voice; t.SrcMusic = music; t.VoiceRaw = vraw; t.MusicRaw = mraw; t.VoiceFile = t.MusicFile = null; t.Separated = true;
                    MixApply(t, t.Edit, t.Name + ": " + (first != null && first.of > 0 ? string.Format(L.T("تم فصل الكلام عن الموسيقى. بقي لك {0} من {1}."), first.left, first.of) : L.T("تم فصل الكلام عن الموسيقى."))); // the editing tools go on the two parts too
                }));
            });
        }
        // One request: the sound goes as an MP3 (192 kbps), then we ask until its two parts are ready. False: the service could not split it.
        static bool MixSplitOne(float[] data, ref Pro.JobR first, out float[] voice, out float[] music, out byte[] vraw, out byte[] mraw)
        {
            voice = music = null; vraw = mraw = null;
            var started = Pro.SplitStart(MixMp3(data, 1), first == null ? null : first.job); if (first == null) first = started; string job = started.job; Pro.SplitR r; var clock = System.Diagnostics.Stopwatch.StartNew(); int lost = 0;
            while (true)
            {
                System.Threading.Thread.Sleep(2000); if (clock.Elapsed.TotalSeconds > 240) throw new TimeoutException();
                try { r = Pro.SplitStatus(job); lost = 0; } catch (System.Net.WebException) { if (++lost > 5) throw; continue; } // a short break in the line
                if (r.state == "failed") return false;
                if (r.state == "done") break;
            }
            voice = MixFetch(job, "voice", r.voice, data.Length, out vraw); music = MixFetch(job, "music", r.music, data.Length, out mraw); return true;
        }
        static string MixSplitError(ProException e)
        {
            switch (e.Code)
            {
                case "pro": return L.T("الفصل متاح لمشتركي Pro فقط.");
                case "split_limit": return string.Format(L.T("استخدمت كل مرات الفصل ({0} كل {1} يومًا). يمكنك الفصل من جديد في {2}."), e.Of, e.Days, new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(e.Until).ToLocalTime().ToString("yyyy/MM/dd HH:mm", System.Globalization.CultureInfo.InvariantCulture));
                case "signin": return L.T("انتهت جلستك. سجّل الدخول من جديد ثم حاول.");
                case "split_size": return string.Format(L.T("الفصل متاح لصوت مدته {0} دقائق أو أقل. قصّه أولًا."), SplitPieces.Longest / 60);
                case "split_format": return L.T("تعذّر تجهيز الصوت للفصل.");
                case "busy": return L.T("طلبات كثيرة في وقت قصير. انتظر دقيقة ثم حاول.");
                default: return L.T("خدمة الفصل غير متاحة الآن. حاول لاحقًا.");
            }
        }
        static byte[] MixMp3(float[] d, int q)
        {
            string p = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jesse-split-" + Guid.NewGuid().ToString("N") + ".mp3");
            try { MixWrite(p, d, "mp3", q); return File.ReadAllBytes(p); } finally { try { File.Delete(p); } catch { } }
        }
        // One part back from the server: straight from its link, or through the server if the link needs it. Made the same length as the sound.
        static float[] MixFetch(string job, string part, string url, int len, out byte[] raw)
        {
            byte[] b = SplitPieces.Inside(url);
            if (b == null && !string.IsNullOrEmpty(url) && url.StartsWith("https://"))
                try { using (var wc = new System.Net.WebClient()) { wc.Headers["User-Agent"] = "JesseMode"; b = wc.DownloadData(url); } } catch (System.Net.WebException e) { Program.Log(e); b = null; }
            if (b == null || b.Length < 100)
                try { b = Pro.SplitFile(job, part); } catch (ProException e) { Program.Log(new Exception("split part " + part + " (" + SplitPieces.Kind(url) + "): " + e.Code)); throw; }
            raw = b;
            string p = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jesse-" + part + "-" + Guid.NewGuid().ToString("N") + ".mp3");
            try
            {
                File.WriteAllBytes(p, b); var d = Decoder.Load(p);
                if (d == null || d.Length < 2) throw new InvalidDataException("empty part");
                var o = new float[len]; Array.Copy(d, o, Math.Min(len, d.Length)); return o;
            }
            finally { try { File.Delete(p); } catch { } }
        }

        // ---------- trimming ----------
        // The scissors show two edges on every lane; drag them to keep only the part between. Play and save use that part.
        void MixTrimMode(bool on)
        {
            mixTrimming = on && mixTracks.Count > 0; foreach (var mw in mixWaves) { mw.Trimming = mixTrimming; mw.InvalidateVisual(); }
            MixTrimFace(); MixToolsFace();
        }
        void MixTrimFace()
        {
            // on: a red ring and a red icon; off: back to the button's own look
            var ico = (TextBlock)mixTrimBtn.Content;
            if (mixTrimming) { mixTrimBtn.Background = B("CardHi"); mixTrimBtn.BorderBrush = B("RedHi"); mixTrimBtn.BorderThickness = new Thickness(1.5); ico.Foreground = B("RedHi"); }
            else { mixTrimBtn.ClearValue(Control.BackgroundProperty); mixTrimBtn.ClearValue(Control.BorderBrushProperty); mixTrimBtn.ClearValue(Control.BorderThicknessProperty); ico.ClearValue(TextBlock.ForegroundProperty); }
            string tip = mixTracks.Count == 0 ? L.T("أضف صوتًا أولًا") : mixTrimming ? L.T("إنهاء القص") : L.T("قص: اسحب الحافتين لتختار الجزء الذي يبقى");
            mixTrimBtn.ToolTip = tip; System.Windows.Automation.AutomationProperties.SetName(mixTrimBtn, tip);
            mixWhole.Visibility = mixTrimming && (mixA > 0.0005 || mixB < 0.9995) ? Visibility.Visible : Visibility.Collapsed;
        }
        void MixEdges(double a, double b)
        {
            mixA = a; mixB = b; foreach (var mw in mixWaves) { mw.A = a; mw.B = b; mw.InvalidateVisual(); }
            if (mixAt < a || mixAt > b) MixHead(a); else MixTimeText();
            MixTrimFace(); ProjDirty(); if (mixPlaying) { mixSoon.Stop(); mixSoon.Start(); }
        }

        // ---------- saving ----------
        // Asks the format and quality, then where to save (the Windows file window). Muted lanes are left out, only the cut part is kept.
        string mixFmt = "mp3"; int mixQ = 1; // 0..2: low, medium, high
        Action mixAfterSave; string mixSavedSig = "";
        void MixSave() { MixSave(null); }
        void MixSave(Action after)
        {
            mixAfterSave = after;
            if (mixTracks.Count == 0) { ShowToast(L.T("لا يوجد صوت لحفظه. أضف صوتًا أولًا.")); return; }
            if (!MixAudible(false)) { ShowToast(L.T("كل المسارات مكتومة. لا يوجد صوت لحفظه.")); return; }
            MixStop();
            if (!Pro.On) { projSave.Stop(); ProjSaveNow(); mixAfterSave = null; ProOffer(L.T("تنزيل الصوت"), projSig == null ? null : L.T("مشروعك محفوظ في «المشاريع»، ويمكنك تنزيله متى اشتركت.")); return; }
            var p = OpenOverlay(L.T("حفظ الصوت")); p.Width = 460;
            p.Children.Add(new TextBlock { Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14), Text = string.Format(L.T("المدة {0}. المسارات المكتومة لا تدخل في الملف."), MixLen(MixSeconds * (mixB - mixA))) });
            p.Children.Add(new TextBlock { Text = L.T("الصيغة"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            var fmts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            p.Children.Add(fmts);
            p.Children.Add(new TextBlock { Text = L.T("الجودة"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            var q = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 18) }; p.Children.Add(q);
            Action fill = delegate
            {
                q.Items.Clear();
                foreach (var s in MixQualities(mixFmt)) q.Items.Add(s);
                q.SelectedIndex = Math.Min(mixQ, q.Items.Count - 1);
            };
            foreach (var f in new[] { "mp3", "wav", "m4a" })
            {
                string key = f; var rb = new RadioButton { Content = f.ToUpperInvariant(), GroupName = "mixfmt", IsChecked = f == mixFmt, Margin = new Thickness(0, 0, 18, 0), VerticalContentAlignment = VerticalAlignment.Center };
                rb.Checked += delegate { mixFmt = key; fill(); }; fmts.Children.Add(rb);
            }
            fill(); q.SelectionChanged += delegate { if (q.SelectedIndex >= 0) mixQ = q.SelectedIndex; };
            Buttons(p, L.T("اختر مكان الحفظ…"), delegate { CloseOverlay(); MixSaveTo(); }, L.T("إلغاء"), CloseOverlay);
        }
        static string[] MixQualities(string fmt)
        {
            if (fmt == "wav") return new[] { L.T("16 بت (حجم أصغر)"), L.T("24 بت"), L.T("32 بت عشري (أعلى دقة)") };
            if (fmt == "m4a") return new[] { "128 kbps", "160 kbps", "192 kbps" };
            return new[] { "128 kbps", "192 kbps", "320 kbps" };
        }
        void MixSaveTo()
        {
            string fmt = mixFmt; int qi = mixQ;
            var dlg = new Microsoft.Win32.SaveFileDialog { Title = L.T("احفظ الصوت"), FileName = string.Join(" + ", mixTracks.Select(t => t.Name).Distinct()).Replace(":", ""), DefaultExt = "." + fmt, AddExtension = true, OverwritePrompt = true,
                Filter = fmt.ToUpperInvariant() + " (*." + fmt + ")|*." + fmt };
            if (dlg.FileName.Length > 80) dlg.FileName = dlg.FileName.Substring(0, 80);
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) dlg.FileName = dlg.FileName.Replace(c.ToString(), "");
            if (dlg.ShowDialog(w) != true) { mixAfterSave = null; return; }
            string path = dlg.FileName; double len = MixSeconds; float[] d; string sig = MixSig();
            try { d = MixRender(mixA * len, mixB * len, false); } catch (OutOfMemoryException) { ShowToast(L.T("الملف كبير جدًا.")); return; }
            if (d.Length < 2) { ShowToast(L.T("لا يوجد صوت لحفظه. أضف صوتًا أولًا.")); return; }
            MixFade(d, mixA > 0.0005, mixB < 0.9995);
            mixSaveBtn.IsEnabled = false; ShowToast(L.T("جارٍ الحفظ…"));
            Task.Factory.StartNew(delegate
            {
                string bad = null;
                try { MixWrite(path, d, fmt, qi); }
                catch (UnauthorizedAccessException) { bad = L.T("لا توجد صلاحية للحفظ في هذا المكان. اختر مجلدًا آخر."); }
                catch (IOException e) { bad = e.Message; }
                catch (Exception e) { Program.Log(e); bad = L.T("تعذّر إنشاء الملف بهذه الصيغة. جرّب WAV."); }
                if (bad != null) try { if (File.Exists(path) && new FileInfo(path).Length < 64) File.Delete(path); } catch { }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    mixSaveBtn.IsEnabled = mixTracks.Count > 0;
                    ShowToast(bad != null ? L.T("لم يتم الحفظ: ") + bad : L.T("تم الحفظ: ") + System.IO.Path.GetFileName(path));
                    var after = mixAfterSave; mixAfterSave = null; if (bad == null) { mixSavedSig = sig; if (after != null) after(); }
                }));
            });
        }
        // A cut that starts or ends inside a sound fades in or out over 10 ms, so it does not click
        static void MixFade(float[] d, bool head, bool tail)
        {
            int n = Math.Min(d.Length / 4, AudioStream.Rate / 100);
            for (int i = 0; i < n; i++) { float g = (float)i / n; if (head) { d[2 * i] *= g; d[2 * i + 1] *= g; } if (tail) { int j = d.Length / 2 - 1 - i; d[2 * j] *= g; d[2 * j + 1] *= g; } }
        }
        // Writes the sound: WAV by itself, MP3 and M4A through Windows' own encoders
        static void MixWrite(string path, float[] d, string fmt, int q)
        {
            if (fmt == "wav") { MixWav(path, d, q == 0 ? 16 : q == 1 ? 24 : 32); return; }
            bool mp3 = fmt == "mp3"; int kbps = mp3 ? new[] { 128, 192, 320 }[q] : new[] { 128, 160, 192 }[q];
            string tmp = path + ".part"; if (File.Exists(tmp)) File.Delete(tmp);
            // the writer picks the file type from the ending, so it writes to a name that keeps the real ending
            string work = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path), "~" + Guid.NewGuid().ToString("N").Substring(0, 8) + "." + fmt);
            try
            {
                using (var wr = new Writer(work, mp3, kbps * 125))
                {
                    int chunk = AudioStream.Rate / 10; var buf = new byte[chunk * 4]; long frames = d.Length / 2;
                    for (long at = 0; at < frames; at += chunk)
                    {
                        int n = (int)Math.Min(chunk, frames - at);
                        for (int i = 0; i < n * 2; i++) { int s = (int)Math.Round(Math.Max(-1f, Math.Min(1f, d[at * 2 + i])) * 32767); buf[2 * i] = (byte)s; buf[2 * i + 1] = (byte)(s >> 8); }
                        wr.Sound(buf, n * 4, at * 10000000L / AudioStream.Rate);
                    }
                    wr.Finish();
                }
                if (File.Exists(path)) File.Delete(path); File.Move(work, path);
            }
            finally { try { if (File.Exists(work)) File.Delete(work); } catch { } }
        }
        static void MixWav(string path, float[] d, int bits)
        {
            int bytes = bits / 8, block = 2 * bytes; long data = (long)d.Length * bytes; if (data > int.MaxValue - 64) throw new IOException(L.T("الملف كبير جدًا."));
            using (var f = new BinaryWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16)))
            {
                f.Write(new[] { 'R', 'I', 'F', 'F' }); f.Write((int)(36 + data)); f.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
                f.Write(16); f.Write((short)(bits == 32 ? 3 : 1)); f.Write((short)2); f.Write(AudioStream.Rate); f.Write(AudioStream.Rate * block); f.Write((short)block); f.Write((short)bits);
                f.Write(new[] { 'd', 'a', 't', 'a' }); f.Write((int)data);
                foreach (var v0 in d)
                {
                    float v = Math.Max(-1f, Math.Min(1f, v0));
                    if (bits == 32) f.Write(v);
                    else if (bits == 24) { int s = (int)Math.Round(v * 8388607); f.Write((byte)s); f.Write((byte)(s >> 8)); f.Write((byte)(s >> 16)); }
                    else f.Write((short)Math.Round(v * 32767));
                }
            }
        }

        // ---------- the editing tools ----------
        // Makes the sound again from the original with these tools, away from the window; the record says "applying" meanwhile.
        void MixApply(MixTrack t, MixEdit e, string done)
        {
            t.Working = true; MixDraw();
            var src = t.Src; var sv = t.SrcVoice; var sm = t.SrcMusic;
            Task.Factory.StartNew(delegate
            {
                float[] d = null, v = null, m = null; string bad = null;
                try { d = MixFx.Apply(src, e, true); if (sv != null) { v = MixFx.Apply(sv, e, true); m = MixFx.Apply(sm, e, false); } }
                catch (OutOfMemoryException) { bad = L.T("الملف كبير جدًا."); }
                catch (Exception x) { Program.Log(x); bad = L.T("تعذّر تطبيق التعديلات على هذا الصوت."); }
                float[] p = null, pv = null, pm = null; if (bad == null) { p = MixTrack.PeaksOf(d); if (v != null) { pv = MixTrack.PeaksOf(v); pm = MixTrack.PeaksOf(m); } }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    t.Working = false;
                    if (!mixTracks.Contains(t)) return;
                    if (bad == null)
                    {
                        t.Edit = e; t.Data = d; t.Peaks = p;
                        if (v != null) { t.Voice = v; t.Music = m; t.VoicePeaks = pv; t.MusicPeaks = pm; }
                    }
                    MixDraw(); if (bad != null || done != null) ShowToast(bad ?? done);
                }));
            });
        }
        // The tools of one sound, in a window: change them, then Apply. "Back to the original" clears them all.
        void MixTools(MixTrack t)
        {
            if (t.Working || t.Splitting) return;
            var e = t.Edit.Copy();
            var p = OpenOverlay(L.T("أدوات التعديل") + ": " + t.Name); p.Width = 560;
            var body = new StackPanel(); var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(320, w.ActualHeight - 260), Content = body, Margin = new Thickness(0, 0, 0, 12) }; p.Children.Add(sv);
            Action<string> head = delegate(string s) { body.Children.Add(new TextBlock { Text = s, FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, body.Children.Count == 0 ? 0 : 14, 0, 6) }); };
            Func<string, double, double, double, double, Func<double, string>, Action<double>, Slider> slide = delegate(string label, double min, double max, double val, double step, Func<double, string> show, Action<double> set)
            {
                var g = new Grid { Margin = new Thickness(0, 2, 0, 2) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
                var lb = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                var sl = new Slider { Minimum = min, Maximum = max, Value = val, SmallChange = step, LargeChange = step * 5, IsSnapToTickEnabled = true, TickFrequency = step, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                System.Windows.Automation.AutomationProperties.SetName(sl, label);
                var nb = new TextBlock { Text = show(val), VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, TextAlignment = TextAlignment.Right, FontWeight = FontWeights.SemiBold };
                sl.ValueChanged += delegate { set(sl.Value); nb.Text = show(sl.Value); };
                Grid.SetColumn(sl, 1); Grid.SetColumn(nb, 2); g.Children.Add(lb); g.Children.Add(sl); g.Children.Add(nb); body.Children.Add(g); return sl;
            };
            Func<double, string> dbs = delegate(double v) { return (v > 0 ? "+" : "") + v.ToString("0") + " dB"; };
            Func<double, string> secs = delegate(double v) { return v.ToString("0.0") + " " + L.T("ث"); };
            Func<double, string> pcts = delegate(double v) { return v.ToString("0") + "%"; };

            head(L.T("الصوت"));
            var fx = new ComboBox { MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left };
            fx.Items.Add(L.T("بدون تأثير")); foreach (var v in voices) fx.Items.Add(v.Name);
            int at = e.Effect == null ? 0 : voices.FindIndex(v => v.Id == e.Effect) + 1; fx.SelectedIndex = Math.Max(0, at);
            fx.SelectionChanged += delegate { int i = fx.SelectedIndex; if (i <= 0) { e.Effect = null; e.EffectP = null; } else { var v = voices[i - 1]; e.Effect = v.Id; e.EffectP = Prm.Sanitize(v.P); } };
            var fr = new Grid { Margin = new Thickness(0, 2, 0, 2) }; fr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) }); fr.ColumnDefinitions.Add(new ColumnDefinition());
            var fl = new TextBlock { Text = L.T("تأثير من تعديل الأصوات"), VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(fx, 1); fr.Children.Add(fl); fr.Children.Add(fx); body.Children.Add(fr);
            if (t.SrcVoice != null) body.Children.Add(new TextBlock { Style = S("Sub"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(150, 2, 0, 4), Text = L.T("بعد الفصل، التأثير يغيّر الكلام فقط وتبقى الموسيقى كما هي.") });
            var pitch = slide(L.T("حدّة الصوت"), -12, 12, e.Pitch, 1, delegate(double v) { return (v > 0 ? "+" : "") + v.ToString("0"); }, delegate(double v) { e.Pitch = v; });
            var speed = slide(L.T("السرعة"), 50, 200, Math.Round(e.Speed * 100), 5, pcts, delegate(double v) { e.Speed = v / 100; });

            head(L.T("المعادل والمكان"));
            var bass = slide(L.T("الجهير (Bass)"), -12, 12, e.Bass, 1, dbs, delegate(double v) { e.Bass = v; });
            var treb = slide(L.T("الحاد (Treble)"), -12, 12, e.Treble, 1, dbs, delegate(double v) { e.Treble = v; });
            var echo = slide(L.T("الصدى"), 0, 100, e.Echo, 5, pcts, delegate(double v) { e.Echo = v; });
            var rev = slide(L.T("اتساع المكان"), 0, 100, e.Reverb, 5, pcts, delegate(double v) { e.Reverb = v; });

            head(L.T("البداية والنهاية"));
            var fin = slide(L.T("ظهور تدريجي"), 0, 10, e.FadeIn, 0.5, secs, delegate(double v) { e.FadeIn = v; });
            var fout = slide(L.T("اختفاء تدريجي"), 0, 10, e.FadeOut, 0.5, secs, delegate(double v) { e.FadeOut = v; });
            var off = slide(L.T("يبدأ في الدمج عند"), 0, 120, e.Offset, 0.5, secs, delegate(double v) { e.Offset = v; });
            var rv = new CheckBox { Content = L.T("عكس الصوت (من النهاية إلى البداية)"), IsChecked = e.Reverse, Margin = new Thickness(0, 10, 0, 0) }; rv.Checked += delegate { e.Reverse = true; }; rv.Unchecked += delegate { e.Reverse = false; }; body.Children.Add(rv);
            var nz = new CheckBox { Content = L.T("رفع الصوت لأعلى مستوى بدون تشويه"), IsChecked = e.Normalize, Margin = new Thickness(0, 8, 0, 0) }; nz.Checked += delegate { e.Normalize = true; }; nz.Unchecked += delegate { e.Normalize = false; }; body.Children.Add(nz);

            var reset = new Button { Style = S("Flat"), Content = L.T("إرجاع الصوت الأصلي"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
            reset.Click += delegate { fx.SelectedIndex = 0; foreach (var sl in new[] { pitch, bass, treb, echo, rev, fin, fout, off }) sl.Value = 0; speed.Value = 100; rv.IsChecked = nz.IsChecked = false; };
            p.Children.Add(reset);
            Buttons(p, L.T("تطبيق"), delegate
            {
                CloseOverlay(); if (!mixTracks.Contains(t)) return;
                var was = t.Edit;
                if (MixSameExceptOffset(was, e)) { t.Edit = e; MixDraw(); ShowToast(L.T("تم تطبيق التعديلات")); return; } // only the start moved: nothing to make again
                MixApply(t, e, L.T("تم تطبيق التعديلات"));
            }, L.T("إلغاء"), CloseOverlay);
        }
        static bool MixSameExceptOffset(MixEdit a, MixEdit b)
        {
            return a.Effect == b.Effect && a.Pitch == b.Pitch && a.Speed == b.Speed && a.Bass == b.Bass && a.Treble == b.Treble && a.Echo == b.Echo && a.Reverb == b.Reverb
                && a.FadeIn == b.FadeIn && a.FadeOut == b.FadeOut && a.Reverse == b.Reverse && a.Normalize == b.Normalize;
        }

        // The + in the panel: a third empty circle grows out of the middle
        void MixAddCircle()
        {
            int slots = Math.Min(MixMax, Math.Max(mixSlots, MixLaneCount));
            if (slots >= MixMax) { ShowToast(string.Format(L.T("يمكنك دمج {0} أصوات كحد أقصى."), MixMax)); return; }
            mixSlots = slots + 1; mixGrow = true; MixDraw();
            // the file window opens right after the circle shows; if nothing is chosen the new circle goes again
            w.Dispatcher.BeginInvoke(new Action(delegate
            {
                int had = MixLaneCount; MixFromFile();
                if (!mixBusy && MixLaneCount == had) { mixSlots = Math.Max(MixStart, Math.Max(MixLaneCount, mixSlots - 1)); MixDraw(); }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        // Glides the records' page down (or up) until this circle is in sight
        void MixScrollTo(FrameworkElement e)
        {
            var sv = mixStageScroll; if (sv == null || !e.IsLoaded) return;
            double top = e.TranslatePoint(new Point(0, 0), mixStage).Y, want = Math.Max(0, Math.Min(sv.ScrollableHeight, top + e.ActualHeight - sv.ViewportHeight + 12));
            if (top < sv.VerticalOffset) want = top;
            double from = sv.VerticalOffset; if (Math.Abs(want - from) < 1) return;
            if (!SystemParameters.ClientAreaAnimation) { sv.ScrollToVerticalOffset(want); return; }
            var start = DateTime.Now; var tm = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            tm.Tick += delegate { double k = Math.Min(1, (DateTime.Now - start).TotalMilliseconds / 520); double ease = 1 - Math.Pow(1 - k, 3); sv.ScrollToVerticalOffset(from + (want - from) * ease); if (k >= 1) tm.Stop(); };
            tm.Start();
        }

        // ---------- adding a sound (from files only) ----------
        void MixFromFile()
        {
            if (mixBusy) return;
            int room = MixMax - MixLaneCount; if (room <= 0) { ShowToast(string.Format(L.T("يمكنك دمج {0} أصوات كحد أقصى."), MixMax)); return; }
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("اختر ملف صوت"), Filter = L.T("ملفات صوتية") + "|" + AudioExt, Multiselect = room > 1 };
            if (dlg.ShowDialog(w) != true) return;
            MixFromPaths(dlg.FileNames);
        }
        // Adds sounds from files (the file window, or the files used lately); each one that opens goes into the files used lately
        void MixFromPaths(IEnumerable<string> paths)
        {
            int room = MixMax - MixLaneCount; if (room <= 0) { ShowToast(string.Format(L.T("يمكنك دمج {0} أصوات كحد أقصى."), MixMax)); return; }
            var all = paths.ToList(); var files = all.Take(room).ToList();
            if (all.Count > files.Count) ShowToast(string.Format(L.T("يمكنك دمج {0} أصوات كحد أقصى."), MixMax));
            foreach (var p in files) { string path = p; MixLoad(System.IO.Path.GetFileNameWithoutExtension(path), path, delegate
            {
                var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if (ext == "" || !AudioExt.Split(';').Any(x => x.EndsWith(ext))) throw new InvalidDataException(L.T("هذه الصيغة غير مدعومة. استخدم MP3 أو WAV أو M4A أو FLAC أو OGG."));
                return Decoder.Load(path, 0); // One Sound takes the whole file, however long
            }); }
        }
        // The words of a button that needs Pro, with the lock while it is locked
        static string WithLock(string text) { return L.T(text) + (Pro.On ? "" : " " + GLock); }
        // Opens the sound away from the window, then checks it and puts it in a circle; every failure says why
        void MixLoad(string name, string path, Func<float[]> load) { MixLoad(name, path, load, null, true); }
        void MixLoad(string name, string path, Func<float[]> load, Action<MixTrack> setup, bool recent)
        {
            mixBusy = true;
            Task.Factory.StartNew(delegate
            {
                float[] d = null; string bad = null;
                try { d = load(); if (d == null || d.Length < 2) bad = L.T("هذا الملف فارغ أو تالف.");  }
                catch (InvalidDataException e) { bad = e.Message; }
                catch (OutOfMemoryException) { bad = L.T("الملف كبير جدًا."); }
                catch (FileNotFoundException) { bad = L.T("الملف غير موجود."); }
                catch (Exception e) { Program.Log(e); bad = L.T("تعذّر فتح هذا الملف. قد يكون تالفًا أو بصيغة غير مدعومة."); }
                MixTrack t = null; if (bad == null) t = new MixTrack { Name = name.Length > 40 ? name.Substring(0, 40) : name, Data = d, Src = d, SrcPath = path, Peaks = MixTrack.PeaksOf(d) };
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    mixBusy = false;
                    if (bad != null) { ShowToast(name + ": " + bad); return; }
                    if (MixLaneCount >= MixMax) { ShowToast(string.Format(L.T("يمكنك دمج {0} أصوات كحد أقصى."), MixMax)); return; }
                    if (setup != null) setup(t); mixTracks.Add(t); mixNew = t; MixDraw(); if (path != null && recent) RecentAdd(path);
                }));
            });
        }

        // The side bar holds one more button now: on a short window its buttons move a little closer, so the account button never covers them
        double navStep = 58; // height of one side button with its margins
        void FitNav()
        {
            var first = F<RadioButton>("NavMixer"); var dock = first.Parent as DockPanel; if (dock == null) return;
            var tops = dock.Children.OfType<FrameworkElement>().Where(e => DockPanel.GetDock(e) == Dock.Top && e.Visibility == Visibility.Visible).ToList();
            int buttons = tops.Count(e => e is RadioButton || e is Button); double other = tops.Where(e => !(e is RadioButton || e is Button)).Sum(e => e.ActualHeight + e.Margin.Top + e.Margin.Bottom);
            double bottom = dock.Children.OfType<FrameworkElement>().Where(e => DockPanel.GetDock(e) == Dock.Bottom && e.Visibility == Visibility.Visible).Sum(e => e.ActualHeight + e.Margin.Top + e.Margin.Bottom);
            double room = dock.ActualHeight - other - bottom - 8; if (room <= 0 || buttons == 0) return;
            double gap = Math.Max(0, Math.Min(5, Math.Floor((room / buttons - 48) / 2)));
            foreach (var e in tops) if (e is RadioButton || e is Button) e.Margin = new Thickness(0, gap, 0, gap);
            navStep = 48 + gap * 2;
            var mark = F<Grid>("NavMarkBox"); double top = 16 + other + gap; // where the first button starts
            foreach (FrameworkElement e in mark.Children) e.Margin = new Thickness(e.Margin.Left, top, 0, 0);
            Fx.Slide(F<TranslateTransform>("NavMark"), Pages.Take(Array.IndexOf(Pages, page)).Count(q => F<FrameworkElement>("Nav" + q).Visibility == Visibility.Visible) * navStep);
        }
    }


    // One lane: the waveform of one sound (or of its voice or music) on the time of the whole mix, with the playhead (drag it, or the arrow keys).
    // The volume of its sound scales the bars; a muted lane is drawn faint. In trim mode the two edges show and move instead.
}
