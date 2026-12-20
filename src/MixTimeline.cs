using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace JesseMode
{
    // One Sound as a timeline: every sound has a lane (and a record), and a lane can hold several pieces (clips) once it is cut.
    // A piece is a MixTrack of its own: chosen by a click, edited with the tools on its own, copied, pasted and deleted.
    // The scissors cut the chosen lane where the playhead is. Fades and the start are set by dragging on the lane, then OK.
    partial class MainUi
    {
        MixRuler mixRuler; string mixMode, mixSlideName, mixBarFor; double mixPend; TextBlock mixModeVal; List<MixTrack> mixClips = new List<MixTrack>(), mixSel = new List<MixTrack>(); FrameworkElement mixSlideUi; Action mixSlideOk;

        // ---------- lanes ----------
        List<List<MixTrack>> MixLaneList()
        {
            var keys = new List<object>(); var map = new Dictionary<object, List<MixTrack>>();
            foreach (var t in mixTracks) { var k = t.LaneKey; List<MixTrack> l; if (!map.TryGetValue(k, out l)) { l = new List<MixTrack>(); map[k] = l; keys.Add(k); } l.Add(t); }
            return keys.Select(k => map[k]).ToList();
        }
        List<MixTrack> MixLaneOf(MixTrack t) { var k = t.LaneKey; return mixTracks.Where(x => x.LaneKey == k).ToList(); }
        int MixLaneCount { get { return MixLaneList().Count; } }

        // A record for every lane: it turns while any of its pieces is heard
        FrameworkElement MixCircle(MixTrack t, List<MixTrack> lane)
        {
            var disc = new Vinyl(true) { Width = MixSize, Height = MixSize, Opacity = lane.Any(c => MixHeard(c, true)) ? 1 : 0.45, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            disc.ToolTip = t.Name + Environment.NewLine + L.T("اضغط لتعمل عليه الأدوات");
            mixDiscs[t] = disc;
            disc.MouseLeftButtonUp += delegate { double now = mixAt * MixSeconds; MixPick(lane.FirstOrDefault(c => now >= c.Edit.Offset && now < c.End) ?? lane[0]); };
            var name = new TextBlock { Text = t.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, MaxWidth = MixSize, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), ToolTip = t.Name };
            bool working = lane.Any(c => c.Working), splitting = lane.Any(c => c.Splitting), split = lane.Count == 1 && t.Split;
            string note = splitting ? L.T("جارٍ فصل الكلام عن الموسيقى…") : working ? L.T("جارٍ تطبيق التعديلات…") : split ? L.T("كلام + موسيقى") : lane.Count > 1 ? string.Format(L.T("{0} قطع"), lane.Count) : "";
            var status = new TextBlock { Text = note, Foreground = B("RedHi"), FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = MixSize, Margin = new Thickness(0, 3, 0, 0), Visibility = note == "" ? Visibility.Collapsed : Visibility.Visible };
            if ((working || splitting) && SystemParameters.ClientAreaAnimation) status.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(700)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            double start = lane.Min(c => c.Edit.Offset), end = lane.Max(c => c.End);
            string len = MixLen(end - start) + (start > 0.05 ? "   ⟶ " + MixLen(start) : "") + (lane.All(c => c.Edit.Plain) ? "" : "   · " + L.T("معدّل"));
            var length = new TextBlock { Style = S("Sub"), Text = len, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0), FlowDirection = FlowDirection.LeftToRight };

            var vol = new Slider { Minimum = 0, Maximum = 150, Value = t.Vol * 100, Width = 130, VerticalAlignment = VerticalAlignment.Center, ToolTip = L.T("مستوى الصوت") };
            System.Windows.Automation.AutomationProperties.SetName(vol, L.T("مستوى الصوت") + " " + t.Name);
            var pct = new TextBlock { Style = S("Sub"), FontSize = 12, Width = 40, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, FlowDirection = FlowDirection.LeftToRight, Text = Math.Round(t.Vol * 100) + "%" };
            vol.ValueChanged += delegate { foreach (var c in lane) c.Vol = vol.Value / 100; ProjDirty(); pct.Text = Math.Round(vol.Value) + "%"; foreach (var mw in mixWaves) mw.InvalidateVisual(); MixSpin(); if (mixPlaying) { mixSoon.Stop(); mixSoon.Start(); } };
            var vrow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            vrow.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, Foreground = B("Dim"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            vrow.Children.Add(vol); vrow.Children.Add(pct);

            var acts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            if (lane.Count == 1) { var sp2 = MixRound("", t.Splitting ? L.T("جارٍ الفصل…") : L.T("فصل الكلام عن الموسيقى"), 36, 13); sp2.Click += delegate { MixSplitClick(sp2, t); }; acts.Children.Add(sp2); }
            var del = MixRound("", L.T("حذف"), 36, 13);
            del.Click += delegate { MixModeEnd(false); foreach (var c in lane) { mixTracks.Remove(c); if (mixToolOn == c) mixToolOn = null; } mixDiscs.Remove(t); mixSlots = Math.Max(MixStart, MixLaneCount); MixDraw(); };
            acts.Children.Add(del);

            var sp = new StackPanel { Margin = new Thickness(18, 10, 18, 10), Tag = t }; sp.Children.Add(disc); sp.Children.Add(name); sp.Children.Add(status); sp.Children.Add(length); sp.Children.Add(vrow); sp.Children.Add(acts); return sp;
        }
        void MixSpin()
        {
            double now = mixAt * MixSeconds;
            foreach (var lane in MixLaneList())
            {
                Vinyl d; if (!mixDiscs.TryGetValue(lane[0], out d)) continue;
                d.Spinning = mixPlaying && lane.Any(c => now >= c.Edit.Offset && now < c.End && c.Vol > 0 && MixHeard(c, true));
                d.Opacity = lane.Any(c => MixHeard(c, true)) ? 1 : 0.45;
            }
        }

        // One row for every lane; a sound split into voice and music (and not cut) has two
        void MixLanesDraw()
        {
            mixLanes.Children.Clear(); mixWaves.Clear(); mixLaneFaces.Clear();
            if (mixTracks.Count == 0) { mixLanes.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("أضف صوتًا للبدء. يظهر هنا مسار لكل صوت."), Margin = new Thickness(4, 2, 4, 2) }); MixRulerFace(); return; }
            double len = MixSeconds;
            foreach (var lane in MixLaneList())
            {
                var l = lane; var h = l[0];
                if (l.Count == 1 && h.Split)
                {
                    MixLane(h.Name, L.T("الكلام"), l, c => c.VoicePeaks, len, () => h.MuteVoice, m => h.MuteVoice = m, () => h.SoloVoice, m => h.SoloVoice = m);
                    MixLane(h.Name, L.T("الموسيقى"), l, c => c.MusicPeaks, len, () => h.MuteMusic, m => h.MuteMusic = m, () => h.SoloMusic, m => h.SoloMusic = m);
                }
                else MixLane(h.Name, l.Count > 1 ? string.Format(L.T("{0} قطع"), l.Count) : L.T("الصوت كاملًا"), l, c => c.Peaks, len,
                    () => h.Mute, m => { foreach (var c in l) c.Mute = m; }, () => h.Solo, m => { foreach (var c in l) c.Solo = m; });
            }
            MixRulerFace();
        }
        readonly List<Action> mixLaneFaces = new List<Action>();
        void MixLane(string name, string part, List<MixTrack> clips, Func<MixTrack, float[]> peaks, double len, Func<bool> muted, Action<bool> setMute, Func<bool> soloed, Action<bool> setSolo)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) }); row.ColumnDefinitions.Add(new ColumnDefinition());
            var mute = MixRound("", "", 36, 13);
            var solo = MixRound("", "", 36, 13); solo.Margin = new Thickness(0, 0, 4, 0);
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 10, 0) };
            label.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name });
            label.Children.Add(new TextBlock { Style = S("Sub"), Text = part, FontSize = 11.5 });
            label.Background = Brushes.Transparent; label.Cursor = Cursors.Hand; label.ToolTip = L.T("اضغط لتحدد هذا المسار");
            label.MouseLeftButtonUp += delegate { double now = mixAt * MixSeconds; MixPick(clips.FirstOrDefault(c => now >= c.Edit.Offset && now < c.End) ?? clips[0]); };
            bool chosen = clips.Any(x => MixPicked().Contains(x)); if (chosen) ((TextBlock)label.Children[0]).Foreground = B("RedHi");
            var wave = new MixWave { Height = 46, FlowDirection = FlowDirection.LeftToRight, Accent = B("RedHi"), Dim = B("Dim"), Bg = B("Card"), Head = B("Text"), SelBg = B("RedDark"),
                Clips = clips, PeaksOf = peaks, Total = len, At = mixAt, A = mixA, B = mixB, Sel = mixToolOn, Picked = MixPicked(), Mode = mixMode, Pend = mixPend };
            wave.Pick += delegate(MixTrack c, bool add) { MixPick(c, add); };
            wave.Pending += delegate(double v) { mixPend = v; MixWavesMode(); MixModeText(); };
            wave.Seek += delegate(double f) { MixHead(f); if (mixPlaying) { mixSoon.Stop(); mixSoon.Start(); } };
            Action face = delegate
            {
                bool m = muted(), s = soloed(), heard = MixAnySolo ? s : !m;
                ((TextBlock)mute.Content).Text = m ? "" : ""; wave.Muted = !heard; wave.InvalidateVisual(); label.Opacity = heard ? 1 : 0.5;
                string tip = (m ? L.T("أعد صوت هذا المسار") : L.T("اكتم هذا المسار")) + ": " + name + " · " + part; mute.ToolTip = tip; System.Windows.Automation.AutomationProperties.SetName(mute, tip);
                var ico = (TextBlock)solo.Content;
                if (s) { solo.Background = B("CardHi"); solo.BorderBrush = B("RedHi"); solo.BorderThickness = new Thickness(1.5); ico.Foreground = B("RedHi"); }
                else { solo.ClearValue(Control.BackgroundProperty); solo.ClearValue(Control.BorderBrushProperty); solo.ClearValue(Control.BorderThicknessProperty); ico.ClearValue(TextBlock.ForegroundProperty); }
                string st2 = (s ? L.T("أوقف الاستماع المنفرد") : L.T("استمع لهذا المسار وحده")) + ": " + name + " · " + part; solo.ToolTip = st2; System.Windows.Automation.AutomationProperties.SetName(solo, st2);
            };
            Action changed = delegate { foreach (var f in mixLaneFaces) f(); MixSpin(); if (mixPlaying) { if (MixAudible(true)) MixPlayNow(); else MixStop(); } };
            mute.Click += delegate { setMute(!muted()); changed(); ProjDirty(); };
            solo.Click += delegate { setSolo(!soloed()); changed(); };
            mixLaneFaces.Add(face); face(); mixWaves.Add(wave);
            Grid.SetColumn(solo, 1); Grid.SetColumn(label, 2); Grid.SetColumn(wave, 3); row.Children.Add(mute); row.Children.Add(solo); row.Children.Add(label); row.Children.Add(wave);
            mixLanes.Children.Add(row);
        }

        // ---------- the time ruler above the lanes ----------
        FrameworkElement MixRulerRow(ScrollViewer lanes)
        {
            var g = new Grid { Margin = new Thickness(0, 10, 6, 2) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(214) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            mixRuler = new MixRuler { Height = 30, FlowDirection = FlowDirection.LeftToRight, Ink = B("Dim"), Tick = B("Line"), Head = B("RedHi") }; Grid.SetColumn(mixRuler, 1); g.Children.Add(mixRuler);
            g.Children.Add(new TextBlock { Text = L.T("الوقت"), Style = S("Sub"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
            mixRuler.Seek += delegate(double f) { MixHead(f); if (mixPlaying) { mixSoon.Stop(); mixSoon.Start(); } };
            // the lanes may show a scroll bar: the ruler keeps its columns over them
            lanes.ScrollChanged += delegate { g.Margin = new Thickness(0, 10, 6 + (lanes.ComputedVerticalScrollBarVisibility == Visibility.Visible ? SystemParameters.VerticalScrollBarWidth : 0), 2); };
            return g;
        }
        void MixRulerFace() { if (mixRuler == null) return; mixRuler.Total = MixSeconds; mixRuler.At = mixAt; mixRuler.InvalidateVisual(); }

        // ---------- choosing a piece, and the tools that are set by dragging ----------
        void MixPick(MixTrack c) { MixPick(c, false); }
        void MixPick(MixTrack c, bool add)
        {
            if (c == null || !mixTracks.Contains(c)) return;
            if (mixMode != null) MixModeEnd(false);
            if (!add) { mixSel = new List<MixTrack> { c }; mixToolOn = c; }
            else
            {
                mixSel = MixPicked();
                if (mixSel.Contains(c)) { mixSel.Remove(c); if (mixToolOn == c) mixToolOn = mixSel.LastOrDefault(); }
                else { mixSel.Add(c); mixToolOn = c; }
            }
            MixToolsFace(); MixWavesMode();
        }
        // The pieces the tools work on: the chosen one, and any added with Ctrl or Ctrl+A
        List<MixTrack> MixPicked()
        {
            if (mixToolOn == null || !mixTracks.Contains(mixToolOn)) return new List<MixTrack>();
            var l = mixSel.Where(x => mixTracks.Contains(x)).Distinct().ToList();
            return l.Contains(mixToolOn) ? l : new List<MixTrack> { mixToolOn };
        }
        void MixPickAll()
        {
            if (mixTracks.Count == 0) return; if (mixMode != null) MixModeEnd(false);
            mixSel = mixTracks.ToList(); if (mixToolOn == null || !mixTracks.Contains(mixToolOn)) mixToolOn = mixTracks[0];
            MixToolsFace(); MixWavesMode(); ShowToast(string.Format(L.T("تم تحديد الكل: {0} قطع"), mixSel.Count));
        }
        void MixWavesMode() { var pk = MixPicked(); foreach (var mw in mixWaves) { mw.Sel = mixToolOn; mw.Picked = pk; mw.Mode = mixMode; mw.Pend = mixPend; mw.InvalidateVisual(); } MixLabelsFace(); }
        void MixLabelsFace()
        {
            foreach (Grid row in mixLanes.Children.OfType<Grid>())
            {
                var wave = row.Children.OfType<MixWave>().FirstOrDefault(); var label = row.Children.OfType<StackPanel>().FirstOrDefault(); if (wave == null || label == null) continue;
                var nm = (TextBlock)label.Children[0]; if (wave.Clips.Any(x => wave.Picked != null && wave.Picked.Contains(x))) nm.Foreground = B("RedHi"); else nm.ClearValue(TextBlock.ForegroundProperty);
            }
        }
        // fade in / fade out: a handle on the chosen piece; move: the piece itself slides on its lane
        void MixModeStart(string mode)
        {
            var t = mixToolOn; if (t == null) { ShowToast(L.T("حدد مسارًا في لوحة التحكم أولًا.")); return; }
            if (t.Working || t.Splitting) return;
            if (mixMode == mode) { MixModeEnd(false); return; }
            MixModeEnd(false); mixMode = mode;
            mixPend = mode == "fadein" ? t.Edit.FadeIn : mode == "fadeout" ? t.Edit.FadeOut : t.Edit.Offset;
            if (mode != "move" && mixPend < 0.05) mixPend = Math.Min(1, t.Seconds / 4); // a handle to start from
            MixWavesMode(); MixToolsFace();
        }
        void MixModeEnd(bool ok)
        {
            if (mixMode == null) return; string m = mixMode; double v = mixPend; var slid = mixSlideOk; mixMode = null; mixSlideName = null; mixSlideUi = null; mixSlideOk = null; MixWavesMode(); MixToolsFace();
            if (m == "slide") { if (ok && slid != null) slid(); return; }
            double d = mixToolOn == null ? 0 : v - mixToolOn.Edit.Offset;
            if (ok) MixToolSet(x => { if (m == "fadein") x.FadeIn = Math.Min(v, 10); else if (m == "fadeout") x.FadeOut = Math.Min(v, 10); else x.Offset = Math.Max(0, x.Offset + d); });
        }
        void MixModeText()
        {
            if (mixModeVal == null) return;
            mixModeVal.Text = mixMode == "move" ? L.T("يبدأ عند") + " " + mixPend.ToString("0.0") + " " + L.T("ث") : mixPend.ToString("0.0") + " " + L.T("ث");
        }
        // The bar of a dragging tool, at the top of the tools: what to do, the value, OK and Cancel
        void MixSlideStart(string name, FrameworkElement ui, Action ok)
        {
            MixModeEnd(false); mixMode = "slide"; mixSlideName = name; mixSlideUi = ui; mixSlideOk = ok; MixWavesMode(); MixToolsFace();
        }
        void MixModeHostFace()
        {
            if (mixModeHost == null) return;
            string key = mixMode == null || mixToolOn == null ? null : mixMode + "|" + mixSlideName + "|" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(mixToolOn);
            if (key == mixBarFor) return; mixBarFor = key;
            mixModeHost.Child = key == null ? null : MixModeBar();
        }
        FrameworkElement MixModeBar()
        {
            var row0 = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var ok0 = new Button { Style = S("Primary"), Content = "OK", MinWidth = 72, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; ok0.Click += delegate { MixModeEnd(true); };
            var no0 = new Button { Content = L.T("إلغاء"), MinWidth = 72, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; no0.Click += delegate { MixModeEnd(false); };
            if (mixMode == "slide") row0.Children.Add(mixSlideUi);
            else
            {
                string say0 = mixMode == "fadein" ? L.T("اسحب المقبض لتحدد طول الظهور التدريجي") : mixMode == "fadeout" ? L.T("اسحب المقبض لتحدد طول الاختفاء التدريجي") : L.T("اسحب القطعة لتحدد أين تبدأ");
                row0.Children.Add(new TextBlock { Text = say0, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 230 });
                mixModeVal = new TextBlock { FontWeight = FontWeights.Bold, Foreground = B("RedHi"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; MixModeText(); row0.Children.Add(mixModeVal);
            }
            row0.Children.Add(ok0); row0.Children.Add(no0);
            return new Border { Background = B("RedDark"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 6, 8, 6), Child = row0 };
        }
        FrameworkElement MixModeBarOld()
        {
            string say = mixMode == "fadein" ? L.T("اسحب المقبض على مسار القطعة المحددة لتحدد طول الظهور التدريجي.")
                : mixMode == "fadeout" ? L.T("اسحب المقبض على مسار القطعة المحددة لتحدد طول الاختفاء التدريجي.")
                : L.T("اسحب القطعة المحددة على مسارها لتحدد أين تبدأ.");
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = say, TextWrapping = TextWrapping.Wrap, FontSize = 12.5 });
            mixModeVal = new TextBlock { FontWeight = FontWeights.Bold, Foreground = B("RedHi"), Margin = new Thickness(0, 6, 0, 8), FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = L.En ? HorizontalAlignment.Left : HorizontalAlignment.Right }; MixModeText(); sp.Children.Add(mixModeVal);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var ok = new Button { Style = S("Primary"), Content = "OK", MinWidth = 80 }; ok.Click += delegate { MixModeEnd(true); };
            var no = new Button { Content = L.T("إلغاء"), MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) }; no.Click += delegate { MixModeEnd(false); };
            row.Children.Add(ok); row.Children.Add(no); sp.Children.Add(row);
            return new Border { Background = B("RedDark"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 4, 10), Child = sp };
        }

        // ---------- scissors: the chosen lane is cut in two where the playhead is ----------
        void MixCutHere()
        {
            var t = mixToolOn; if (t == null) { ShowToast(L.T("اختر صوتًا أولًا: اضغط على مساره أو على قرصه.")); return; }
            double at = mixAt * MixSeconds;
            var hits = MixPicked().Select(x => x.LaneKey).Distinct().Select(k => mixTracks.FirstOrDefault(x => x.LaneKey == k && at > x.Edit.Offset + 0.05 && at < x.End - 0.05)).Where(x => x != null && !x.Working && !x.Splitting).ToList();
            if (hits.Count == 0) { ShowToast(L.T("ضع المؤشر على الصوت في مساره، ثم اضغط المقص.")); return; }
            MixModeEnd(false); MixStop(); var right = new List<MixTrack>();
            foreach (var c in hits)
            {
                int cut = (int)Math.Round((at - c.Edit.Offset) * AudioStream.Rate) * 2;
                var a = MixPiece(c, 0, cut, c.Edit.Offset); var b = MixPiece(c, cut, int.MaxValue, at);
                int i = mixTracks.IndexOf(c); mixTracks[i] = a; mixTracks.Insert(i + 1, b); mixDiscs.Remove(c); right.Add(b);
            }
            mixSel = right; mixToolOn = right[0]; MixDraw(); ShowToast(L.T("تم القص. كل قطعة تُختار وتُعدَّل وحدها."));
        }
        // A part of a piece as it sounds now (its tools are kept in it), on the same lane
        static MixTrack MixPiece(MixTrack c, int from, int to, double offset)
        {
            Func<float[], float[]> part = delegate(float[] d)
            {
                if (d == null) return null; int f = Math.Min(from, d.Length), e = Math.Min(to, d.Length); f -= f % 2; e -= e % 2;
                var o = new float[Math.Max(2, e - f)]; if (e > f) Array.Copy(d, f, o, 0, e - f); return o;
            };
            var p = new MixTrack { Name = c.Name, Lane = c.LaneKey, Vol = c.Vol, Mute = c.Mute, MuteVoice = c.MuteVoice, MuteMusic = c.MuteMusic, Solo = c.Solo, SoloVoice = c.SoloVoice, SoloMusic = c.SoloMusic, Separated = c.Separated, Edit = new MixEdit { Offset = offset } };
            p.Data = p.Src = part(c.Data); p.Peaks = MixTrack.PeaksOf(p.Data);
            if (c.Voice != null && c.Music != null) { p.Voice = p.SrcVoice = part(c.Voice); p.Music = p.SrcMusic = part(c.Music); p.VoicePeaks = MixTrack.PeaksOf(p.Voice); p.MusicPeaks = MixTrack.PeaksOf(p.Music); }
            return p;
        }
        static MixTrack MixClone(MixTrack c)
        {
            return new MixTrack { Name = c.Name, Lane = c.Lane, Data = c.Data, Voice = c.Voice, Music = c.Music, Src = c.Src, SrcVoice = c.SrcVoice, SrcMusic = c.SrcMusic, Vol = c.Vol, Mute = c.Mute, MuteVoice = c.MuteVoice, MuteMusic = c.MuteMusic,
                Separated = c.Separated, Edit = c.Edit.Copy(), SrcPath = c.SrcPath, File = c.File, VoiceFile = c.VoiceFile, MusicFile = c.MusicFile, VoiceRaw = c.VoiceRaw, MusicRaw = c.MusicRaw, Peaks = c.Peaks, VoicePeaks = c.VoicePeaks, MusicPeaks = c.MusicPeaks };
        }

        // ---------- copy, cut, paste, delete (Ctrl+C, Ctrl+X, Ctrl+V, Delete) ----------
        void MixCopy(bool take)
        {
            var all = MixPicked(); if (all.Count == 0) { ShowToast(L.T("اختر صوتًا أولًا: اضغط على مساره أو على قرصه.")); return; }
            if (all.Any(x => x.Working || x.Splitting)) return;
            mixClips = all.Select(x => { var k = MixClone(x); k.Lane = x.LaneKey; return k; }).ToList(); // Lane holds where it came from
            if (take) { MixDelete(all); ShowToast(L.T("قُصّت القطعة. الصقها بـ Ctrl+V عند المؤشر.")); } else ShowToast(L.T("نُسخت القطعة. الصقها بـ Ctrl+V عند المؤشر."));
        }
        void MixPaste()
        {
            if (mixClips.Count == 0) { ShowToast(L.T("انسخ قطعة أولًا (Ctrl+C).")); return; }
            double at = mixAt * MixSeconds, first = mixClips.Min(x => x.Edit.Offset);
            var into = new Dictionary<object, object>(); var made = new List<MixTrack>();
            bool one = mixClips.Select(x => x.Lane).Distinct().Count() == 1;
            foreach (var k in mixClips)
            {
                var p = MixClone(k); p.Edit.Offset = at + (k.Edit.Offset - first); object to;
                if (!into.TryGetValue(k.Lane, out to))
                {
                    if (one && mixToolOn != null && mixTracks.Contains(mixToolOn)) to = mixToolOn.LaneKey; // one lane copied: into the chosen lane
                    else if (mixTracks.Any(x => x.LaneKey == k.Lane)) to = k.Lane; // back into the lane it came from
                    else { if (MixLaneCount + into.Values.Count(v => v == null) >= MixMax) { ShowToast(string.Format(L.T("يمكنك دمج {0} أصوات كحد أقصى."), MixMax)); break; } to = p; }
                    into[k.Lane] = to;
                }
                p.Lane = to == (object)p ? null : to; made.Add(p);
            }
            if (made.Count == 0) return;
            MixModeEnd(false); mixTracks.AddRange(made); mixSel = made; mixToolOn = made[0]; MixDraw(); ShowToast(L.T("أُلصقت عند المؤشر"));
        }
        void MixDelete(MixTrack t) { if (t != null) MixDelete(new List<MixTrack> { t }); }
        void MixDelete(List<MixTrack> list)
        {
            list = list.Where(t => mixTracks.Contains(t) && !t.Working && !t.Splitting).ToList(); if (list.Count == 0) return;
            MixModeEnd(false);
            // a lane keyed to a piece that goes keeps its other pieces together
            foreach (var t in list) { var rest = mixTracks.Where(x => x != t && x.Lane == t).ToList(); if (t.Lane == null && rest.Count > 0) { var head = rest[0]; head.Lane = null; foreach (var r in rest.Skip(1)) r.Lane = head; } }
            foreach (var t in list) { mixTracks.Remove(t); mixDiscs.Remove(t); }
            if (mixToolOn != null && !mixTracks.Contains(mixToolOn)) mixToolOn = null; mixSel.RemoveAll(x => !mixTracks.Contains(x));
            mixSlots = Math.Max(MixStart, MixLaneCount); MixDraw();
        }

        // ---------- a reaction, added on a new lane where the playhead is ----------
        void MixReaction(Button at)
        {
            if (MixLaneCount >= MixMax) { ShowToast(string.Format(L.T("يمكنك دمج {0} أصوات كحد أقصى."), MixMax)); return; }
            if (sounds.Count == 0) { ShowToast(L.T("لا توجد رياكشنات.")); return; }
            var list = new ListBox { MaxHeight = 300, Width = 240, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
            System.Windows.Automation.AutomationProperties.SetName(list, L.T("رياكشن"));
            foreach (var s in sounds) list.Items.Add(s.Name);
            var body = new StackPanel(); body.Children.Add(new TextBlock { Text = L.T("أضف رياكشن عند المؤشر"), FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) }); body.Children.Add(list);
            var pop = MixToolPopup(at, body); pop.Opened += delegate { list.Focus(); };
            double when = mixAt * MixSeconds;
            Action pick = delegate
            {
                int i = list.SelectedIndex; pop.IsOpen = false; if (i < 0 || i >= sounds.Count) return;
                var s = sounds[i]; string path = null;
                try { path = s.File == null ? BuiltInFile(s.Id) : System.IO.Path.Combine(Settings.SoundDir, System.IO.Path.GetFileName(s.File)); } catch (Exception e) { Program.Log(e); }
                MixLoad(s.Name, path, delegate { return LoadSound(s); }, delegate(MixTrack t) { t.Edit.Offset = when; }, false);
            };
            list.PreviewMouseLeftButtonUp += delegate { if (list.SelectedIndex >= 0) pick(); };
            list.KeyDown += delegate(object o, KeyEventArgs k) { if (k.Key == Key.Enter) { pick(); k.Handled = true; } };
            pop.IsOpen = true;
        }
    }

    // The lanes' clock: seconds along the top, with small ticks between, and the playhead as a red mark. A click moves the playhead.
    class MixRuler : FrameworkElement
    {
        public double Total, At; public Brush Ink, Tick, Head; public event Action<double> Seek;
        bool held;
        const double Pad = 8;
        public MixRuler() { Cursor = Cursors.Hand; ClipToBounds = true; }
        protected override void OnRender(DrawingContext dc)
        {
            double W = ActualWidth, H = ActualHeight, span = W - 2 * Pad; if (W < 30) return;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, W, H));
            var pen = new Pen(Tick, 1); var strong = new Pen(Ink, 1);
            dc.DrawLine(pen, new Point(Pad, H - 0.5), new Point(W - Pad, H - 0.5));
            if (Total <= 0) return;
            double[] steps = { 0.5, 1, 2, 5, 10, 15, 30, 60, 120 }; double step = steps.FirstOrDefault(s => s / Total * span >= 58); if (step <= 0) step = 120;
            int subs = step == 2 ? 4 : step == 15 ? 3 : step == 0.5 ? 5 : 5; double minor = step / subs;
            var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            for (int i = 0; ; i++)
            {
                double t = i * minor; if (t > Total + 1e-6) break; double x = Pad + t / Total * span;
                bool major = i % subs == 0;
                dc.DrawLine(major ? strong : pen, new Point(x, major ? H - 12 : H - 6), new Point(x, H));
                if (major)
                {
                    int s = (int)Math.Round(t * 10); string lab = (s / 600) + ":" + (s / 10 % 60).ToString("00") + (step < 1 ? "." + (s % 10) : "");
                    var ft = new FormattedText(lab, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 11, Ink, dpi);
                    double lx = Math.Min(W - Pad - ft.Width, x + 3); dc.DrawText(ft, new Point(lx, H - 14 - ft.Height));
                }
            }
            // the playhead: a small red flag over a line
            double hx = Pad + At * span;
            var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new Point(hx - 6, H - 13), true, true); c.LineTo(new Point(hx + 6, H - 13), true, false); c.LineTo(new Point(hx, H - 5), true, false); }
            dc.DrawGeometry(Head, null, g); dc.DrawRectangle(Head, null, new Rect(hx - 1, H - 6, 2, 6));
        }
        void Go(MouseEventArgs e) { double f = Math.Max(0, Math.Min(1, (e.GetPosition(this).X - Pad) / Math.Max(1, ActualWidth - 2 * Pad))); At = f; InvalidateVisual(); if (Seek != null) Seek(f); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (Total <= 0) return; held = true; CaptureMouse(); Go(e); e.Handled = true; }
        protected override void OnMouseMove(MouseEventArgs e) { if (held && IsMouseCaptured) Go(e); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { held = false; ReleaseMouseCapture(); }
    }

    // One lane on the time of the mix: the pieces on it as bars, the chosen piece outlined in red, the playhead,
    // and while a dragging tool is on: a fade handle on the chosen piece, or the piece itself moving.
    class MixWave : FrameworkElement
    {
        public double At, A, B = 1, Total, Pend; public bool Trimming, Muted; public List<MixTrack> Clips; public Func<MixTrack, float[]> PeaksOf;
        public MixTrack Sel; public List<MixTrack> Picked; public string Mode;
        public Brush Accent, Dim, Bg, Head, SelBg; public event Action<double> Seek; public event Action<MixTrack, bool> Pick; public event Action<double> Pending;
        int held = -1; double grab;
        const double Pad = 8;
        public MixWave() { Cursor = Cursors.Hand; ClipToBounds = true; Focusable = true; }
        double Span { get { return Math.Max(1, ActualWidth - 2 * Pad); } }
        double X(double t) { return Pad + t / Total * Span; }
        double T(double x) { return (x - Pad) / Span * Total; }
        double Off(MixTrack c) { return Mode == "move" && c == Sel ? Pend : c.Edit.Offset; }
        bool Mine { get { return Sel != null && Clips != null && Clips.Contains(Sel); } }
        protected override void OnRender(DrawingContext dc)
        {
            double W = ActualWidth, H = ActualHeight; if (W < 30) return;
            dc.DrawRoundedRectangle(Bg, null, new Rect(0, 0, W, H), 10, 10);
            if (Clips == null || Total <= 0) return;
            var box = Dim.Clone(); box.Opacity = 0.07; var edge = new Pen(Dim.Clone(), 1); edge.Brush.Opacity = 0.35;
            if (Picked != null) foreach (var c in Clips) { if (c == Sel || !Picked.Contains(c)) continue; double x0 = X(Off(c)), x1 = X(Off(c) + c.Seconds); dc.DrawRoundedRectangle(SelBg, new Pen(Accent, 1.2), new Rect(x0, 1, Math.Max(2, x1 - x0), H - 2), 6, 6); }
            if (Clips.Count > 1) foreach (var c in Clips) { if (c == Sel && Mine || Picked != null && Picked.Contains(c)) continue; double x0 = X(Off(c)) + 1, x1 = X(Off(c) + c.Seconds) - 1; dc.DrawRoundedRectangle(box, edge, new Rect(x0, 2, Math.Max(2, x1 - x0), H - 4), 6, 6); }
            if (Mine) // the chosen piece
            {
                double x0 = X(Off(Sel)), x1 = X(Off(Sel) + Sel.Seconds);
                dc.DrawRoundedRectangle(SelBg, new Pen(Accent, Mode == "move" ? 2 : 1.2), new Rect(x0, 1, Math.Max(2, x1 - x0), H - 2), 6, 6);
            }
            var dim = Dim.Clone(); dim.Opacity = Muted ? 0.18 : 0.4; var faint = Dim.Clone(); faint.Opacity = 0.12; var lit = Accent.Clone(); lit.Opacity = Muted ? 0.25 : 1;
            int bars = (int)(Span / 3); double per = Total / bars;
            for (int i = 0; i < bars; i++)
            {
                double t0 = i * per, t1 = t0 + per; float m = 0;
                foreach (var c in Clips)
                {
                    var p = PeaksOf(c); if (p == null) continue; double o = Off(c);
                    int a = (int)((t0 - o) * 100), b = Math.Max(a + 1, (int)((t1 - o) * 100)); if (b <= 0 || a >= p.Length) continue; if (a < 0) a = 0;
                    for (int j = a; j < b && j < p.Length; j++) { float v = (float)(p[j] * c.Vol); if (v > m) m = v; }
                }
                if (m <= 0) continue;
                double x = Pad + i * 3, h = Math.Max(2, Math.Pow(Math.Min(1, m), 0.75) * (H - 12)), f = (t0 + per / 2) / Total;
                dc.DrawRoundedRectangle(f < A || f > B ? faint : f <= At ? lit : dim, null, new Rect(x, (H - h) / 2, 2, h), 1, 1);
            }
            if (Mine && (Mode == "fadein" || Mode == "fadeout"))
            {
                double o = Off(Sel), s0 = X(o), s1 = X(o + Sel.Seconds), hx = Mode == "fadein" ? X(o + Pend) : X(o + Sel.Seconds - Pend);
                var shade = Accent.Clone(); shade.Opacity = 0.16;
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    if (Mode == "fadein") { c.BeginFigure(new Point(s0, 2), true, true); c.LineTo(new Point(hx, 2), false, false); c.LineTo(new Point(s0, H - 2), false, false); }
                    else { c.BeginFigure(new Point(hx, 2), true, true); c.LineTo(new Point(s1, 2), false, false); c.LineTo(new Point(s1, H - 2), false, false); }
                }
                dc.DrawGeometry(shade, null, g);
                dc.DrawLine(new Pen(Accent, 1.6), Mode == "fadein" ? new Point(s0, H - 2) : new Point(hx, 2), Mode == "fadein" ? new Point(hx, 2) : new Point(s1, H - 2));
                dc.DrawRectangle(Accent, null, new Rect(hx - 1, 0, 2, H));
                dc.DrawRoundedRectangle(Brushes.White, new Pen(Accent, 2), new Rect(hx - 5, H / 2 - 11, 10, 22), 5, 5);
            }
            if (Mine && Mode == "move") { double cx = (X(Off(Sel)) + X(Off(Sel) + Sel.Seconds)) / 2; dc.DrawRoundedRectangle(Brushes.White, new Pen(Accent, 2), new Rect(cx - 14, H / 2 - 7, 28, 14), 7, 7); dc.DrawLine(new Pen(Accent, 1.6), new Point(cx - 7, H / 2), new Point(cx + 7, H / 2)); }
            double px = Pad + At * Span; dc.DrawRectangle(Head, null, new Rect(px - 1, 2, 2, H - 4));
        }
        MixTrack Under(double t) { MixTrack hit = null; if (Clips != null) foreach (var c in Clips) { double o = Off(c); if (t >= o && t < o + c.Seconds) hit = c; } return hit; }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (Clips == null || Total <= 0) return; Focus();
            double x = e.GetPosition(this).X, t = T(x); held = 2;
            if (Mine && Mode != null)
            {
                double o = Off(Sel);
                if (Mode == "fadein" && Math.Abs(x - X(o + Pend)) <= 12) held = 1;
                else if (Mode == "fadeout" && Math.Abs(x - X(o + Sel.Seconds - Pend)) <= 12) held = 1;
                else if (Mode == "move" && t >= o && t <= o + Sel.Seconds) { held = 1; grab = t - o; }
            }
            bool add = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (held == 2) { var c = Under(t); if (c != null && Pick != null) Pick(c, add); if (add) { held = -1; e.Handled = true; return; } } // Ctrl only chooses, the playhead stays
            CaptureMouse(); Drag(x); e.Handled = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (held >= 0 && IsMouseCaptured) Drag(e.GetPosition(this).X);
            else if (Mine && Mode != null) { double o = Off(Sel), x = e.GetPosition(this).X; bool near = Mode == "fadein" ? Math.Abs(x - X(o + Pend)) <= 12 : Mode == "fadeout" ? Math.Abs(x - X(o + Sel.Seconds - Pend)) <= 12 : T(x) >= o && T(x) <= o + Sel.Seconds; Cursor = near ? Cursors.SizeWE : Cursors.Hand; }
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { held = -1; ReleaseMouseCapture(); }
        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            if (Clips == null || Total <= 0 || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            var c = Under(T(e.GetPosition(this).X)); if (c != null && Pick != null) Pick(c, true); e.Handled = true;
        }
        protected override void OnLostMouseCapture(MouseEventArgs e) { held = -1; }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Clips == null || Total <= 0 || (e.Key != Key.Left && e.Key != Key.Right)) return;
            At = Math.Max(0, Math.Min(1, At + (e.Key == Key.Right ? 1 : -1) / Total)); if (Seek != null) Seek(At); InvalidateVisual(); e.Handled = true;
        }
        void Drag(double x)
        {
            double t = T(x);
            if (held == 2) { At = Math.Max(0, Math.Min(1, (x - Pad) / Span)); if (Seek != null) Seek(At); }
            else if (held == 1 && Sel != null)
            {
                double o = Off(Sel), most = Math.Min(10, Sel.Seconds / 2), v;
                if (Mode == "fadein") v = Math.Max(0, Math.Min(most, t - o));
                else if (Mode == "fadeout") v = Math.Max(0, Math.Min(most, o + Sel.Seconds - t));
                else v = Math.Max(0, t - grab);
                v = Math.Round(v * 10) / 10; Pend = v; if (Pending != null) Pending(v);
            }
            InvalidateVisual();
        }
    }
}
