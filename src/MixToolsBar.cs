using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace JesseMode
{
    // The tools library at the bottom of the One Sound panel: every editing tool as a tile, working on the sound chosen beside its title.
    // A tile with a value opens a small slider above it; the change is made when that closes. A tile that is in use is red.
    partial class MainUi
    {
        MixTrack mixToolOn; WrapPanel mixToolTiles; ComboBox mixToolPick; TextBlock mixToolHint, mixToolOnWord; Border mixToolBar; bool mixToolFilling;

        FrameworkElement MixToolsBar()
        {
            var box = new StackPanel();
            box.Children.Add(new TextBlock { Text = L.T("أدوات"), FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) });
            var head = new Grid { Margin = new Thickness(0, 0, 0, 4) }; head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); head.ColumnDefinitions.Add(new ColumnDefinition());
            mixToolOnWord = new TextBlock { Text = L.T("على"), Style = S("Sub"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }; head.Children.Add(mixToolOnWord);
            mixToolPick = new ComboBox { VerticalAlignment = VerticalAlignment.Center, ToolTip = L.T("الصوت الذي تعمل عليه الأدوات") }; Grid.SetColumn(mixToolPick, 1);
            System.Windows.Automation.AutomationProperties.SetName(mixToolPick, L.T("الصوت الذي تعمل عليه الأدوات"));
            mixToolPick.SelectionChanged += delegate { if (mixToolFilling) return; int i = mixToolPick.SelectedIndex; if (i >= 0 && i < mixTracks.Count) { mixToolOn = mixTracks[i]; MixToolsFace(); } };
            head.Children.Add(mixToolPick);
            head.Visibility = Visibility.Collapsed; box.Children.Add(head); // the sound is chosen in the panel, on its lane
            mixToolHint = new TextBlock { Style = S("Sub"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) }; box.Children.Add(mixToolHint);
            mixToolBar = new Border(); box.Children.Add(mixToolBar);
            mixToolTiles = new WrapPanel { Margin = new Thickness(0, 4, -4, 0) }; box.Children.Add(mixToolTiles);
            MixToolsFace();
            return new Border { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 14, 12, 12), Child = box,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = 0.14 } };
        }

        // One tile: an icon over its name
        Button MixTile(string glyph, string name, string tip, bool on, bool enabled, Action click)
        {
            var words = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var ico = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, Foreground = on ? B("RedHi") : B("Text") };
            var lb = new TextBlock { Text = name, FontSize = 11, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Foreground = on ? B("RedHi") : B("Text"), FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal };
            words.Children.Add(ico); words.Children.Add(lb);
            var face = new Border { Width = 60, MinHeight = 54, CornerRadius = new CornerRadius(11), Padding = new Thickness(2, 8, 2, 6), Background = on ? B("RedDark") : B("Card"), BorderBrush = on ? B("RedHi") : Brushes.Transparent, BorderThickness = new Thickness(1), Child = words };
            var b = new Button { Style = S("Bare"), Content = face, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 4, 4), ToolTip = tip, IsEnabled = enabled, Opacity = enabled ? 1 : 0.45, Focusable = true };
            System.Windows.Automation.AutomationProperties.SetName(b, name + (on ? " (" + L.T("مستخدَم") + ")" : ""));
            b.MouseEnter += delegate { if (!on) face.Background = B("CardHi"); }; b.MouseLeave += delegate { if (!on) face.Background = B("Card"); };
            b.Click += delegate { click(); };
            return b;
        }

        // Draws the tiles again for the chosen sound (after any change)
        void MixToolsFace()
        {
            if (mixToolTiles == null) return;
            if (mixToolOn != null && !mixTracks.Contains(mixToolOn)) mixToolOn = null; // nothing is chosen for the user
            mixToolFilling = true; mixToolPick.Items.Clear();
            foreach (var x in mixTracks) { var ln = MixLaneOf(x); mixToolPick.Items.Add(ln.Count > 1 ? x.Name + " · " + (ln.IndexOf(x) + 1) : x.Name); }
            mixToolPick.SelectedIndex = mixToolOn == null ? -1 : mixTracks.IndexOf(mixToolOn); mixToolPick.IsEnabled = mixTracks.Count > 1;
            mixToolPick.Visibility = mixToolOnWord.Visibility = mixTracks.Count == 0 ? Visibility.Collapsed : Visibility.Visible; mixToolFilling = false;
            var t = mixToolOn; bool ok = t != null && !t.Working && !t.Splitting;

            mixToolHint.Text = mixTracks.Count == 0 ? L.T("أضف صوتًا لتستخدم الأدوات.") : t == null ? L.T("حدد مسارًا في لوحة التحكم لتستخدم الأدوات.") : t.Working ? L.T("جارٍ تطبيق التعديلات…") : t.Splitting ? L.T("جارٍ الفصل…") : MixPicked().Count > 1 ? string.Format(L.T("على: {0} قطع محددة"), MixPicked().Count) : MixLaneOf(t).Count > 1 ? string.Format(L.T("على: {0} · القطعة {1}"), t.Name, MixLaneOf(t).IndexOf(t) + 1) : L.T("على:") + " " + t.Name; mixToolHint.Visibility = mixToolHint.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            mixToolTiles.Children.Clear(); MixModeHostFace();
            var e = t == null ? new MixEdit() : t.Edit;
            Func<double, string> sgn = delegate(double v) { return (v > 0 ? "+" : "") + v.ToString("0"); };
            Func<double, string> dbs = delegate(double v) { return sgn(v) + " dB"; };
            Func<double, string> secs = delegate(double v) { return v.ToString("0.0") + " " + L.T("ث"); };
            Func<double, string> pcts = delegate(double v) { return v.ToString("0") + "%"; };

            MixSlideTile("", L.T("الحدّة"), -12, 12, 1, 0, e.Pitch, sgn, ok, delegate(MixEdit x, double v) { x.Pitch = v; });
            MixSlideTile("", L.T("السرعة"), 50, 200, 5, 100, Math.Round(e.Speed * 100), pcts, ok, delegate(MixEdit x, double v) { x.Speed = v / 100; });
            MixSlideTile("", L.T("الجهير"), -12, 12, 1, 0, e.Bass, dbs, ok, delegate(MixEdit x, double v) { x.Bass = v; });
            MixSlideTile("", L.T("الحاد"), -12, 12, 1, 0, e.Treble, dbs, ok, delegate(MixEdit x, double v) { x.Treble = v; });
            MixSlideTile("", L.T("الصدى"), 0, 100, 5, 0, e.Echo, pcts, ok, delegate(MixEdit x, double v) { x.Echo = v; });
            MixSlideTile("", L.T("اتساع المكان"), 0, 100, 5, 0, e.Reverb, pcts, ok, delegate(MixEdit x, double v) { x.Reverb = v; });
            mixToolTiles.Children.Add(MixTile("", L.T("ظهور تدريجي"), L.T("ظهور تدريجي") + (e.FadeIn > 0 ? ": " + secs(e.FadeIn) : "") + Environment.NewLine + L.T("اسحب المقبض على المسار"), e.FadeIn > 0 || mixMode == "fadein", ok, delegate { MixModeStart("fadein"); }));
            mixToolTiles.Children.Add(MixTile("", L.T("اختفاء تدريجي"), L.T("اختفاء تدريجي") + (e.FadeOut > 0 ? ": " + secs(e.FadeOut) : "") + Environment.NewLine + L.T("اسحب المقبض على المسار"), e.FadeOut > 0 || mixMode == "fadeout", ok, delegate { MixModeStart("fadeout"); }));
            mixToolTiles.Children.Add(MixTile("", L.T("تحريك"), L.T("اسحب القطعة على مسارها لتحدد أين تبدأ"), mixMode == "move", ok, delegate { MixModeStart("move"); }));
            mixToolTiles.Children.Add(MixTile("", L.T("عكس"), L.T("عكس الصوت (من النهاية إلى البداية)"), e.Reverse, ok, delegate { bool v = !e.Reverse; MixToolSet(x => x.Reverse = v); }));
            mixToolTiles.Children.Add(MixTile("", L.T("أعلى مستوى"), L.T("رفع الصوت لأعلى مستوى بدون تشويه"), e.Normalize, ok, delegate { bool v = !e.Normalize; MixToolSet(x => x.Normalize = v); }));
            Button split = null; split = MixTile("", WithLock("فصل الكلام"), L.T("فصل الكلام عن الموسيقى"), t != null && t.Split, ok, delegate { MixSplitClick(split, t); });
            mixToolTiles.Children.Add(split);
            mixToolTiles.Children.Add(MixTile("", L.T("قص"), L.T("يقص مسار الصوت المحدد عند المؤشر إلى قطعتين"), false, ok, delegate { MixCutHere(); }));
            Button react = null; react = MixTile("", L.T("رياكشن"), L.T("أضف رياكشن عند المؤشر"), false, MixLaneCount < MixMax, delegate { MixReaction(react); });
            mixToolTiles.Children.Add(react);
            mixToolTiles.Children.Add(MixTile("", L.T("الأصل"), L.T("إرجاع الصوت الأصلي"), false, ok && !t.Edit.Plain, delegate { MixToolSet(x => { var o = x.Offset; var n = new MixEdit(); x.Effect = null; x.EffectP = null; x.Pitch = n.Pitch; x.Speed = n.Speed; x.Bass = n.Bass; x.Treble = n.Treble; x.Echo = n.Echo; x.Reverb = n.Reverb; x.FadeIn = n.FadeIn; x.FadeOut = n.FadeOut; x.Reverse = false; x.Normalize = false; }); }));
        }

        // A tile with a value: a small slider opens above it; what was chosen is applied when it closes
        void MixSlideTile(string glyph, string name, double min, double max, double step, double plain, double val, Func<double, string> show, bool ok, Action<MixEdit, double> set)
        {
            bool on = Math.Abs(val - plain) > 1e-9;
            Button tile = null; tile = MixTile(glyph, name, name + (on ? ": " + show(val) : ""), on || mixMode == "slide" && mixSlideName == name, ok, delegate
            {
                var t = mixToolOn; if (t == null) return;
                if (mixMode == "slide" && mixSlideName == name) { MixModeEnd(false); return; }
                var s2 = new Slider { Minimum = min, Maximum = max, Value = val, SmallChange = step, LargeChange = step * 5, IsSnapToTickEnabled = true, TickFrequency = step, Width = 180, VerticalAlignment = VerticalAlignment.Center };
                System.Windows.Automation.AutomationProperties.SetName(s2, name);
                var n2 = new TextBlock { Text = show(val), MinWidth = 54, TextAlignment = TextAlignment.Center, FontWeight = FontWeights.Bold, Foreground = B("RedHi"), FlowDirection = FlowDirection.LeftToRight, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
                s2.ValueChanged += delegate { n2.Text = show(s2.Value); };
                var b2 = new Button { Style = S("Flat"), Content = L.T("إعادة"), VerticalAlignment = VerticalAlignment.Center }; b2.Click += delegate { s2.Value = plain; };
                var ui = new StackPanel { Orientation = Orientation.Horizontal };
                ui.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }); ui.Children.Add(s2); ui.Children.Add(n2); ui.Children.Add(b2);
                MixSlideStart(name, ui, delegate { double v = s2.Value; if (Math.Abs(v - val) > 1e-9 && mixTracks.Contains(t) && t == mixToolOn) MixToolSet(x => set(x, v)); });
            });
            mixToolTiles.Children.Add(tile);
        }

        // The voices of the voice changer, in a list above the tile; choosing one applies it
        void MixToolEffect(Button at)
        {
            var t = mixToolOn; if (t == null) return;
            var list = new ListBox { MaxHeight = 280, Width = 260, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
            System.Windows.Automation.AutomationProperties.SetName(list, L.T("تأثير صوت"));
            list.Items.Add(L.T("بدون تأثير")); foreach (var v in voices) list.Items.Add(v.Name);
            int cur = t.Edit.Effect == null ? 0 : voices.FindIndex(v => v.Id == t.Edit.Effect) + 1; list.SelectedIndex = Math.Max(0, cur);
            var body = new StackPanel(); body.Children.Add(new TextBlock { Text = L.T("تأثير صوت") + " · " + t.Name, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) }); body.Children.Add(list);
            if (t.SrcVoice != null) body.Children.Add(new TextBlock { Style = S("Sub"), FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 260, Margin = new Thickness(0, 6, 0, 0), Text = L.T("بعد الفصل، التأثير يغيّر الكلام فقط وتبقى الموسيقى كما هي.") });
            var pop = MixToolPopup(at, body);
            pop.Opened += delegate { list.ScrollIntoView(list.SelectedItem); list.Focus(); };
            Action pick = delegate
            {
                int i = list.SelectedIndex; pop.IsOpen = false; if (i < 0 || i == Math.Max(0, cur)) return;
                MixToolSet(x => { if (i == 0) { x.Effect = null; x.EffectP = null; } else { var v = voices[i - 1]; x.Effect = v.Id; x.EffectP = Prm.Sanitize(v.P); } });
            };
            list.PreviewMouseLeftButtonUp += delegate { pick(); };
            list.KeyDown += delegate(object o, KeyEventArgs k) { if (k.Key == Key.Enter) { pick(); k.Handled = true; } };
            pop.IsOpen = true;
        }

        Popup MixToolPopup(UIElement at, UIElement body)
        {
            var card = new Border { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(12), Child = body,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 20, ShadowDepth = 3, Direction = 270, Opacity = 0.18 } };
            var pop = new Popup { PlacementTarget = at, Placement = PlacementMode.Top, StaysOpen = false, AllowsTransparency = true, Child = card, FlowDirection = Dir, PopupAnimation = PopupAnimation.Fade };
            card.PreviewKeyDown += delegate(object o, KeyEventArgs k) { if (k.Key == Key.Escape) { pop.IsOpen = false; k.Handled = true; } };
            pop.Closed += delegate { if (at.IsVisible) at.Focus(); };
            return pop;
        }

        // Changes the chosen sound's tools: only its start moving redraws at once; anything else makes the sound again
        // A tool goes on every chosen piece
        void MixToolSet(Action<MixEdit> change)
        {
            bool moved = false;
            foreach (var t in MixPicked())
            {
                if (t.Working || t.Splitting) continue;
                var e = t.Edit.Copy(); change(e);
                if (MixSameExceptOffset(t.Edit, e)) { if (t.Edit.Offset != e.Offset) { t.Edit = e; moved = true; } continue; }
                MixApply(t, e, null);
            }
            if (moved) MixDraw();
        }
    }
}
