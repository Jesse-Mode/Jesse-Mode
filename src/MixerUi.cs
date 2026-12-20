using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace JesseMode
{
    // The mixer page: Master, four app channels, the microphone, and ChatMix under GAME and CHAT
    partial class MainUi
    {
        class Col { public string Id, Sig; public Slider Fader; public Level Meter; public TextBlock Pct; public Button Mute; public WrapPanel Apps; public ComboBox Dev; public bool Down, Known, Moving; }
        readonly Mixer mixer = new Mixer(); readonly Dictionary<string, Col> cols = new Dictionary<string, Col>(); readonly Dictionary<string, ImageSource> appIcons = new Dictionary<string, ImageSource>();
        bool mixLoading, routeWarned; TextBlock chatMixText;
        static readonly string[,] Columns = { { "master", "MASTER", "" }, { "game", "GAME", "" }, { "chat", "CHAT", "" }, { "media", "MEDIA", "" }, { "aux", "AUX", "" }, { "mic", "MIC", "" } };

        static FlowDirection Dir { get { return L.En ? FlowDirection.LeftToRight : FlowDirection.RightToLeft; } }
        Channel Chan(string id) { var c = st.Channels.FirstOrDefault(x => x.Id == id); if (c == null) st.Channels.Add(c = new Channel { Id = id }); return c; }
        static TextBlock Glyph(string g, double size) { return new TextBlock { Text = g, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight }; }

        // MASTER is the volume of Windows itself (of the default speakers): it moves with the volume keys and the taskbar, and moves them.
        // Moving it, from here or from Windows, moves every app channel (not the mic) by the same amount (see FollowMaster).
        double Shown(Channel ch) { return Math.Max(0, Math.Min(100, ch.Vol)); }
        double Own(double v) { return Math.Max(0, Math.Min(100, v)); }
        double MicLevel { get { return mixer.MicWin < 0 ? st.MicVol : Math.Round(mixer.MicWin * 100); } }
        double MasterLevel { get { return Math.Round(mixer.MasterVol * 100); } }

        void BuildMixer()
        {
            var host = F<Grid>("MixCols"); host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); host.RowDefinitions.Add(new RowDefinition());
            for (int i = 0; i < 6; i++)
            {
                host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                string id = Columns[i, 0]; var top = ColumnTop(id); Grid.SetRow(top, 0); Grid.SetColumn(top, i); host.Children.Add(top);
                var el = BuildColumn(id, Columns[i, 1], Columns[i, 2]); Grid.SetRow(el, 1); Grid.SetColumn(el, i); host.Children.Add(el);
            }
            // ChatMix sits under the GAME and CHAT columns it balances
            var foot = F<Grid>("MixFoot"); for (int i = 0; i < 6; i++) foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var pill = Pill(ChatMixBox()); pill.LayoutTransform = new ScaleTransform(1.1, 1.1); /* 10% larger */ pill.Margin = new Thickness(0);
            var cm = new Viewbox { Child = pill, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(3, 4, 3, 0) }; // shrinks in a small window instead of losing its name
            Grid.SetColumn(cm, 1); Grid.SetColumnSpan(cm, 2); foot.Children.Add(cm);
            BuildMixTabs(); MixText(); SeedPrio(); PushMix(); PushAssign();
        }

        // Above each column: its settings
        FrameworkElement ColumnTop(string id)
        {
            var g = new OpenGrid { Margin = new Thickness(5, 8, 5, 10), MinHeight = 44 }; // room on every side for the hovered button's glow
            if (id != "master")
            {
                string tip = id == "mic" ? L.T("إعداد المايك") : L.T("إعداد") + " " + ChanName(id);
                var set = new Button { Content = Row(Glyph("", 16), new TextBlock { Text = L.T("إعداد"), Margin = new Thickness(6, 0, 0, 0), FontSize = 17, FontWeight = FontWeights.SemiBold }), MinHeight = 44, Padding = new Thickness(10, 0, 12, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(0), ToolTip = tip }; // as wide as its column
                System.Windows.Automation.AutomationProperties.SetName(set, tip); set.Click += delegate { ShowMixTab(id); };
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center }; row.Children.Add(set); row.Children.Add(LinkButton(id)); g.Children.Add(row); if (id == "mic") tourMarks["mic:set"] = set;
                // a clear hover: the column header's colour fills the button, not only a red edge
                set.MouseEnter += delegate { set.Background = B("RedDark"); }; set.MouseLeave += delegate { set.ClearValue(Control.BackgroundProperty); };
            }
            return g;
        }

        // Beside «إعداد»: whether this channel moves with MASTER
        Button LinkButton(string id)
        {
            var b = new Button { MinHeight = 44, Width = 44, Padding = new Thickness(0), Margin = new Thickness(6, 0, 0, 0), Content = Glyph("\uE71B", 17) };
            Func<bool> linked = delegate { return id == "mic" ? st.MicLinked : !Chan(id).Free; };
            Action face = delegate
            {
                bool on = linked(); Lit(b, on); ((TextBlock)b.Content).Opacity = on ? 1 : 0.4;
                string tip = on ? L.T("مربوط بـ MASTER: اضغط لفكه") : L.T("غير مربوط بـ MASTER: اضغط لربطه"); b.ToolTip = tip; System.Windows.Automation.AutomationProperties.SetName(b, ChanName(id) + ": " + tip);
            };
            b.Click += delegate { if (id == "mic") st.MicLinked = !st.MicLinked; else { var ch = Chan(id); ch.Free = !ch.Free; } face(); Dirty(); };
            face(); return b;
        }

        FrameworkElement BuildColumn(string id, string name, string glyph)
        {
            var c = new Col { Id = id }; cols[id] = c; var ch = Mixer.Ch.Contains(id) ? Chan(id) : null;
            var g = new Grid(); foreach (var h in new[] { 48.0, 38, 46, 0, 46, 0, 0 }) g.RowDefinitions.Add(new RowDefinition { Height = h > 0 ? new GridLength(h) : GridLength.Auto }); g.RowDefinitions[3].Height = new GridLength(1, GridUnitType.Star);
            Action<UIElement, int> put = delegate(UIElement e, int r) { Grid.SetRow(e, r); g.Children.Add(e); };

            var head = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight };
            var ic = Glyph(glyph, 18); if (id == "mic") ic.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"); /* the same mic as the voice changer in the side bar */ ic.Foreground = B("RedHi"); ic.Margin = new Thickness(0, 0, 9, 0); head.Children.Add(ic); head.Children.Add(new TextBlock { Text = name, FontSize = 18, FontWeight = FontWeights.Bold });
            put(new Cut { CornerRadius = new CornerRadius(16, 16, 0, 0), Background = B("RedDark"), Child = head }, 0);

            c.Pct = new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight };
            put(c.Pct, 1);

            // Every column: a button that opens, right under it, its devices in the order the user prefers
            put(PrioButton(id, name), 2);

            c.Fader = new Slider { Style = S("Fader"), Foreground = B("RedHi"), Value = id == "master" ? MasterLevel : (id == "mic" ? MicLevel : Shown(ch)), ToolTip = L.T("نقرتان للرجوع إلى 100%") };
            System.Windows.Automation.AutomationProperties.SetName(c.Fader, name);
            c.Meter = new Level { Width = 7, Fill = B("Red"), Margin = new Thickness(10, 4, 0, 4) };
            var mid = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 10, 0, 4) }; mid.Children.Add(c.Fader); mid.Children.Add(c.Meter);
            put(mid, 3);
            c.Fader.ValueChanged += delegate
            {
                if (c.Moving || c.Down) { c.Pct.Text = Level(c).ToString("0") + "%"; return; } // mute sliding it down or back up: only a picture
                c.Pct.Text = c.Fader.Value.ToString("0") + "%"; if (mixLoading || rising) return; // while rising the value is only shown, the sound keeps its level
                if (id == "master") { mixer.SetMaster((float)(c.Fader.Value / 100)); FollowMaster(); }
                else if (id == "mic") { mixer.MicDevice = st.MicId; mixer.SetMicWin((float)(c.Fader.Value / 100)); } // the mic fader is the Windows volume of the mic
                else { ch.Vol = Own(c.Fader.Value); PushMix(); Dirty(); if (id == "aux" && np != null) np.VolChanged(Shown(ch)); }
            };
            c.Fader.MouseDoubleClick += delegate { if (!c.Down) c.Fader.Value = 100; };
            c.Fader.PreviewMouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e)
            {
                if (rising) EndRise(); // a hand on a fader stops the show at once
                if (c.Down) { e.Handled = true; ToggleMute(id != "mic" && mixer.MasterMute && (id == "master" || !Chan(id).Mute) ? "master" : id); } // a muted fader lies at the bottom: taking it brings the sound back (down only because MASTER is muted: MASTER is unmuted)
            };
            c.Pct.Text = c.Fader.Value.ToString("0") + "%";

            c.Mute = new Button { Style = S("MixMute"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ToolTip = L.T("كتم الصوت") };
            c.Mute.Click += delegate { ToggleMute(id); };
            put(c.Mute, 4);

            put(new TextBlock { Style = S("Sub"), FontSize = 16, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 2, 8, 4), Text = id == "master" ? L.T("برامج بلا قناة") : (id == "mic" ? L.T("برامج تستخدم المايك") : L.T("البرامج")) }, 5);
            c.Apps = new WrapPanel { Margin = new Thickness(6, 6, 2, 2) };
            var drop = new Cut { Background = B("Bg"), CornerRadius = new CornerRadius(12), Height = 92, Margin = new Thickness(8, 0, 8, 9), Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = c.Apps } };
            put(drop, 6);

            var card = new Cut { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Margin = new Thickness(3, 0, 3, 0), Child = g };
            if (id != "mic")
            {
                card.AllowDrop = true;
                card.DragOver += delegate(object o, DragEventArgs e) { if (!e.Data.GetDataPresent("jvapp")) return; e.Effects = DragDropEffects.Move; e.Handled = true; card.BorderBrush = B("RedHi"); };
                card.DragLeave += delegate { card.BorderBrush = B("Line"); };
                card.Drop += delegate(object o, DragEventArgs e) { if (!e.Data.GetDataPresent("jvapp")) return; e.Handled = true; card.BorderBrush = B("Line"); Move((string)e.Data.GetData("jvapp"), id == "master" ? "" : id); };
            }
            return card;
        }
        static double Base(Slider s) { return (double)s.GetAnimationBaseValue(RangeBase.ValueProperty); }
        void ToggleMute(string id)
        {
            if (id == "master") mixer.MuteMaster(!mixer.MasterMute);
            else if (id == "mic") Act("act:mute");
            else { var ch = Chan(id); ch.Mute = !ch.Mute; PushMix(); Dirty(); }
            MixBar();
        }
        double masterSeen; string masterFrom; // where MASTER stood when the channels last followed it
        void FollowMaster()
        {
            float v; string from; if (!mixer.ReadMaster(out v, out from)) return;
            double now = Math.Round(v * 100), was = masterSeen; bool same = from == masterFrom; masterSeen = now; masterFrom = from;
            if (!same || now == was) return; // the first reading, or other speakers: nothing to move
            foreach (var k in Mixer.Ch) { var x = Chan(k); if (!x.Free) x.Vol = Mixer.Follow(x.Vol, was, now); }
            if (st.MicLinked) { mixer.MicDevice = st.MicId; mixer.SetMicWin((float)(Mixer.Follow(MicLevel, was, now) / 100)); }
            ShowChannels(); PushMix(); Dirty(); if (np != null) np.VolChanged(Shown(Chan("aux")));
        }
        // After MASTER moves, every app channel shows its new level
        void ShowChannels()
        {
            mixLoading = true;
            try { foreach (var id in Mixer.Ch.Concat(new[] { "mic" })) { Col c; if (!cols.TryGetValue(id, out c)) continue; c.Fader.Value = id == "mic" ? MicLevel : Shown(Chan(id)); c.Pct.Text = Base(c.Fader).ToString("0") + "%"; } }
            finally { mixLoading = false; }
        }
        // The volume or mute of Windows changed elsewhere (keys, taskbar, another device): MASTER follows, unless a hand is on it
        void ShowMaster()
        {
            var c = cols["master"]; if (rising || c.Moving || c.Fader.IsMouseCaptureWithin) return;
            if (c.Down) { c.Pct.Text = MasterLevel.ToString("0") + "%"; return; } // muted: the fader stays at the bottom
            if (Math.Abs(c.Fader.Value - MasterLevel) < 0.5) return;
            mixLoading = true; try { c.Fader.Value = MasterLevel; } finally { mixLoading = false; }
        }
        // The mic changed in Windows (settings, another app): its fader follows, unless a hand is on it
        void ShowMicLevel()
        {
            mixer.MicDevice = st.MicId; Col c; if (!cols.TryGetValue("mic", out c) || rising || c.Moving || c.Down || c.Fader.IsMouseCaptureWithin) return;
            if (Math.Abs(c.Fader.Value - MicLevel) < 0.5) return;
            mixLoading = true; try { c.Fader.Value = MicLevel; } finally { mixLoading = false; }
        }
        // A muted channel's fader slides to the bottom and stays there; unmuted it climbs back to its level.
        // Already muted when the mixer is built: it is simply there, with no movement.
        // The level a column really has (its slider's own value can lag behind while an animation holds it)
        double Level(Col c) { return c.Id == "master" ? MasterLevel : c.Id == "mic" ? MicLevel : Shown(Chan(c.Id)); }
        void Hold(Col c, bool down, bool animate)
        {
            c.Down = down; var f = c.Fader; var dp = RangeBase.ValueProperty; double lv = Level(c);
            c.Moving = true; f.Value = lv; // the real level under the animation: only a picture while Moving, nothing is changed
            if (!animate || !SystemParameters.ClientAreaAnimation)
            {
                if (down) f.BeginAnimation(dp, new DoubleAnimation(f.Minimum, TimeSpan.Zero)); else f.BeginAnimation(dp, null);
                c.Moving = false; c.Pct.Text = lv.ToString("0") + "%"; return;
            }
            var a = down ? new DoubleAnimation(f.Minimum, TimeSpan.FromMilliseconds(480)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } }
                         : new DoubleAnimation(lv, TimeSpan.FromMilliseconds(520)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            a.Completed += delegate { if (c.Down != down) return; if (!down) { c.Moving = true; f.Value = Level(c); f.BeginAnimation(dp, null); } c.Moving = false; c.Pct.Text = Level(c).ToString("0") + "%"; };
            f.BeginAnimation(dp, a);
        }

        ComboBox micCombo; // the mixer has no mic list any more; Settings and the mic page still do
        void WireMixDev(Col c, Channel ch)
        {
            Action fill = delegate
            {
                mixLoading = true;
                try
                {
                    var l = new List<Dev>(); string cur = ch.Dev;
                    l.Add(new Dev { Id = "", Name = L.T("الافتراضي") });
                    foreach (var d in Devices.List(Devices.Render)) l.Add(new Dev { Id = d.Id, Name = "‎" + d.Name + "‎" });
                    if (!l.Any(x => x.Id == cur)) l.Add(new Dev { Id = cur, Name = L.T("جهاز مفصول") });
                    c.Dev.ItemsSource = l; c.Dev.SelectedItem = l.First(x => x.Id == cur);
                }
                finally { mixLoading = false; }
            };
            if (cols.ContainsKey(c.Id) && cols[c.Id] == c) devFills.Add(fill);
            fill(); c.Dev.DropDownOpened += delegate { fill(); };
            c.Dev.SelectionChanged += delegate
            {
                var d = c.Dev.SelectedItem as Dev; if (mixLoading || d == null) return;
                ch.Dev = d.Id; PrioTop(c.Id, d.Id); routeWarned = false; mixer.RouteFailed = false; PushMix(); SaveNow();
            };
        }

        void MixText() { double v = st.ChatMix; chatMixText.Text = "CHATMIX" + (v == 0 ? "" : (v < 0 ? "  GAME +" : "  CHAT +") + Math.Abs(v).ToString("0")); }
        void PushMix()
        {
            foreach (var id in Mixer.Ch)
            {
                var c = Chan(id); double f = 1; if (id == "game" && st.ChatMix > 0) f = 1 - st.ChatMix / 100; if (id == "chat" && st.ChatMix < 0) f = 1 + st.ChatMix / 100;
                mixer.Set(id, (float)(Shown(c) / 100 * f), c.Mute, c.Dev);
            }
            mixer.Set("", 1, false, ""); // programs with no channel: only the Windows volume applies to them
            MixBar();
        }
        void PushAssign() { var d = new Dictionary<string, string>(); foreach (var a in st.Apps) d[a.Exe] = a.Ch; mixer.Assign(d); }
        void Move(string exe, string ch)
        {
            st.Apps.RemoveAll(x => x.Exe == exe); st.Apps.Add(new AppChannel { Exe = exe, Ch = ch }); PushAssign();
            foreach (var a in mixer.Apps) if (a.Exe == exe) a.Ch = ch;
            Dirty();
        }

        // Mute buttons; called whenever something they show changes
        void MixBar()
        {
            if (cols.Count < 6) return;
            foreach (var c in cols.Values)
            {
                bool m = c.Id == "master" ? mixer.MasterMute : (c.Id == "mic" ? eng.Muted : Chan(c.Id).Mute);
                string g = c.Id == "mic" ? (m ? "" : "") : (m ? "" : ""); if ((string)c.Mute.Content != g) { c.Mute.Content = g; Lit(c.Mute, m); }
                if (c.Id != "mic" && c.Id != "master") m = m || mixer.MasterMute; /* MASTER muted: every app channel fader goes down too, and comes back with it */
                c.Fader.Opacity = m ? 0.45 : 1;
                if (!c.Known) { c.Known = true; if (m) Hold(c, true, false); } else if (m != c.Down) Hold(c, m, true);
            }
        }

        void MixTick()
        {
            FollowMaster(); // also while the window is hidden: the volume keys work during a game
            bool vis = w.IsVisible && w.WindowState != WindowState.Minimized && F<FrameworkElement>("PgMixer").Visibility == Visibility.Visible; mixer.Visible = vis; if (!vis) { if (eng.RawFull) micTake = eng.StopRaw(); return; }
            if ((mixCount++ & 63) == 0) ApplyAll(); // a device the user prefers was plugged in
            if (mixTab == "mic") { MicTick(); return; } if (mixTab != "mixer") { ChanTick(); return; }
            MixBar(); ShowMaster(); ShowMicLevel();
            var apps = mixer.Apps; cols["master"].Meter.Push(mixer.MasterMute ? 0 : Db(mixer.MasterPeak)); cols["mic"].Meter.Push(Db(eng.Muted ? 0 : eng.InLevel));
            foreach (var id in Mixer.Ch) { float p = 0; var ch = Chan(id); foreach (var a in apps) if (!a.Capture && a.Ch == id) p = Math.Max(p, a.Peak); cols[id].Meter.Push(ch.Mute || mixer.MasterMute ? 0 : Db(p)); }
            foreach (var c in cols.Values)
            {
                var mine = apps.Where(a => c.Id == "mic" ? a.Capture : !a.Capture && a.Ch == (c.Id == "master" ? "" : c.Id)).ToList();
                if (c.Id == "aux" && st.NoiseOn) mine.Insert(0, NoiseApp); // our own white noise plays in AUX while it is on
                string sig = string.Join("|", mine.Select(a => a.Exe));
                if ((string)c.Apps.Tag == sig) continue; c.Apps.Tag = sig; c.Apps.Children.Clear();
                foreach (var a in mine) c.Apps.Children.Add(Chip(a));
            }
            if (mixer.RouteFailed && !routeWarned) { routeWarned = true; ShowToast(L.T("تعذّر نقل أحد البرامج إلى هذه السماعة. غيّرها من إعدادات Windows.")); }
        }
        int mixCount;
        MixApp noiseApp; const string NoiseExe = "jessemode:noise";
        MixApp NoiseApp { get { return noiseApp ?? (noiseApp = new MixApp { Exe = NoiseExe, Name = L.Name + " - " + L.T("الضوضاء البيضاء"), Path = System.Reflection.Assembly.GetExecutingAssembly().Location, Ch = "aux" }); } }

        FrameworkElement Chip(MixApp a)
        {
            ImageSource img; if (!appIcons.TryGetValue(a.Exe, out img)) appIcons[a.Exe] = img = AppIcon(a.Path);
            UIElement inner = img == null ? (UIElement)Glyph("", 20) : new Image { Source = img, Width = 26, Height = 26 };
            var b = new Button { Style = S("Flat"), Content = inner, Padding = new Thickness(5), ToolTip = a.Name, Width = 38, Height = 38, FlowDirection = FlowDirection.LeftToRight }; System.Windows.Automation.AutomationProperties.SetName(b, a.Name);
            if (a.Exe == NoiseExe) { b.Click += delegate { Act("act:noise"); }; b.ToolTip = a.Name + "\n" + L.T("اضغط لإيقافها"); return b; }
            if (a.Capture) return b;
            Point start = new Point(); bool down = false;
            b.PreviewMouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { start = e.GetPosition(w); down = true; };
            b.PreviewMouseMove += delegate(object o, MouseEventArgs e)
            {
                if (!down || e.LeftButton != MouseButtonState.Pressed) return; var d = e.GetPosition(w) - start; if (Math.Abs(d.X) + Math.Abs(d.Y) < 8) return;
                down = false; b.ReleaseMouseCapture(); DragDrop.DoDragDrop(b, new DataObject("jvapp", a.Exe), DragDropEffects.Move);
            };
            b.Click += delegate
            {
                var items = new List<MenuItem> { Item(a.Name, delegate { }) }; items[0].IsEnabled = false; items[0].Opacity = 0.6;
                for (int i = 1; i < 5; i++) { string id = Columns[i, 0]; items.Add(Item((a.Ch == id ? "● " : "") + Columns[i, 1], delegate { Move(a.Exe, id); })); }
                items.Add(Item((a.Ch == "" ? "● " : "") + L.T("بلا قناة"), delegate { Move(a.Exe, ""); }));
                var mn = Menu(items.ToArray()); mn.PlacementTarget = b; mn.Placement = PlacementMode.Top; mn.IsOpen = true;
            };
            return b;
        }
        static ImageSource AppIcon(string path)
        {
            if (path == null) return null;
            try { using (var i = System.Drawing.Icon.ExtractAssociatedIcon(path)) { var s = Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); s.Freeze(); return s; } }
            catch (Exception) { return null; }
        }

        // ---------- the devices the user prefers, in order: "mic", "master" (speakers) or an app channel ----------
        // The first one that is plugged in is used. MASTER's speakers are the same ones as «السماعات» in Settings.
        // An app channel's list also holds "" (Windows' default speakers), which is always there.
        readonly List<Action> prioShows = new List<Action>(); readonly Dictionary<string, string> prioDone = new Dictionary<string, string>();
        static readonly string[] PrioKeys = { "mic", "master", "game", "chat", "media", "aux" };
        List<string> PrioList(string key)
        {
            if (key == "mic") return st.MicPrio; if (key == "master") return st.OutPrio;
            var ch = Chan(key); return ch.Prio ?? (ch.Prio = new List<string>());
        }
        int FlowOf(string key) { return key == "mic" ? Devices.Capture : Devices.Render; }
        // Our own virtual devices are never a choice for the mic or MASTER: the voice goes into them, nobody listens on them
        List<AudioDevice> PrioDevs(string key)
        {
            return Devices.List(FlowOf(key)).Where(d => !Virtual(d.Name)).ToList(); // real devices only: no virtual cables and no "Windows default"
        }
        string PrioCur(string key)
        {
            if (key == "mic") return Devices.ResolveId(st.MicId, Devices.Capture); if (key == "master") return Devices.ResolveId(st.MonId, Devices.Render);
            return Devices.ResolveId(Chan(key).Dev ?? "", Devices.Render); // "" (older settings): the Windows default
        }
        void SeedPrio()
        {
            foreach (var key in PrioKeys)
            {
                var l = PrioList(key);
                if (l.Count > 0)
                {
                    // on start the first plugged-in device of the list is used: the list is what the program opens with
                    var devs = PrioDevs(key); string top = key == "mic" || key == "master" ? l.FirstOrDefault(x => devs.Any(d => d.Id == x)) : l[0];
                    if (top != null && key == "mic") st.MicId = top; else if (top != null && key == "master") st.MonId = top;
                    prioDone[key] = top ?? l[0]; continue;
                }
                string cur = PrioCur(key); if (cur != "") l.Add(cur);
                foreach (var d in PrioDevs(key)) if (!l.Contains(d.Id)) l.Add(d.Id);
                prioDone[key] = l.Count > 0 ? l[0] : null; Dirty();
            }
        }
        void ApplyAll() { foreach (var key in PrioKeys) ApplyPrio(key); }
        // Uses the first plugged-in device of the list, if that is not already the one in use
        void ApplyPrio(string key)
        {
            var devs = PrioDevs(key); var l = PrioList(key); bool grew = false;
            foreach (var d in devs) if (!l.Contains(d.Id)) { l.Add(d.Id); grew = true; } // a new device goes to the end of the list
            if (grew) Dirty();
            string top = l.FirstOrDefault(x => devs.Any(d => d.Id == x)), done; prioDone.TryGetValue(key, out done);
            if (top == null || top == done) return;
            prioDone[key] = top;
            if (key == "mic") { if (st.MicId != top) { st.MicId = eng.MicId = top; eng.RestartMic(); } }
            else if (key == "master")
            {
                if (st.MonId != top) { st.MonId = eng.MonId = top; eng.RestartMon(); }
                if (Devices.ResolveId("", Devices.Render) != top) Devices.SetDefault(top); // programs follow MASTER's speakers too
            }
            else { var ch = Chan(key); if (ch.Dev != top) { ch.Dev = top; routeWarned = false; mixer.RouteFailed = false; PushMix(); } }
            if (key == "mic" || key == "master") { bool h = st.HearMyself; GuardEcho(); if (h != st.HearMyself) UpdateBar(); CheckLoop(); w.Dispatcher.BeginInvoke(new Action(FillDevices)); }
            Dirty(); foreach (var s in prioShows) s();
        }
        // Settings (or a channel's own page) chose a device: it becomes the first of the list
        void PrioTop(int kind, string id) { PrioTop(kind == 0 ? "mic" : "master", id); }
        void PrioTop(string key, string id)
        {
            if (id == null || id == "none" || id == "" && (key == "mic" || key == "master")) return; var l = PrioList(key); l.Remove(id); l.Insert(0, id); prioDone[key] = id;
            if (key == "master" && Devices.ResolveId("", Devices.Render) != id) Devices.SetDefault(id);
            foreach (var s in prioShows) s();
        }
        string DevName(string key, string id) { var d = PrioDevs(key).FirstOrDefault(x => x.Id == id); return d == null ? L.T("جهاز مفصول") : d.Name; }

        // The device button of a column. A click opens the list right under it: drag the names into the order you prefer.
        FrameworkElement PrioButton(string key, string name)
        {
            var text = new TextBlock { FontSize = 15.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var arrow = Glyph("", 11); arrow.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(arrow, Dock.Right);
            var dp = new DockPanel { LastChildFill = true }; dp.Children.Add(arrow); dp.Children.Add(text);
            var b = new Button { Content = dp, Height = 38, Margin = new Thickness(8, 2, 8, 4), Padding = new Thickness(12, 0, 10, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, FlowDirection = FlowDirection.LeftToRight, ToolTip = key == "mic" ? L.T("المايكات بالترتيب الذي تفضّله") : L.T("السماعات بالترتيب الذي تفضّله") };
            System.Windows.Automation.AutomationProperties.SetName(b, name + " " + L.T("الجهاز"));
            Action show = delegate { text.Text = "‎" + DevName(key, PrioCur(key)) + "‎"; }; prioShows.Add(show); show();
            var pop = new Popup { PlacementTarget = b, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.Slide, VerticalOffset = 4 };
            b.Click += delegate { if (pop.IsOpen) { pop.IsOpen = false; return; } ApplyPrio(key); pop.Child = PrioList(key, b); pop.IsOpen = true; };
            return b;
        }

        // The list of devices: drag a name up or down. The order is saved at once, and the first plugged-in device is used.
        FrameworkElement PrioList(string key, FrameworkElement owner)
        {
            var list = new StackPanel(); var devs = PrioDevs(key); var l = PrioList(key);
            Action<FrameworkElement> mark = null;
            Action save = delegate
            {
                var order = list.Children.OfType<FrameworkElement>().Select(x => (string)x.Tag).ToList();
                // plugged-in devices take the places the list kept for plugged-in devices; unplugged ones keep theirs
                var slots = new List<int>(); for (int i = 0; i < l.Count; i++) if (order.Contains(l[i])) slots.Add(i);
                for (int i = 0; i < slots.Count && i < order.Count; i++) l[slots[i]] = order[i];
                // the new order is for the next start (and for a preferred device that is plugged in later); the device in use stays
                var devsNow = PrioDevs(key); string top = l.FirstOrDefault(x => devsNow.Any(d => d.Id == x)); if (top != null) prioDone[key] = top;
                SaveNow(); foreach (FrameworkElement r in list.Children) mark(r);
            };
            // a click (no drag) uses that device now, without changing the order
            Action<string> use = delegate(string id)
            {
                if (id == PrioCur(key)) return;
                if (key == "mic") { st.MicId = eng.MicId = id; eng.RestartMic(); }
                else if (key == "master") { st.MonId = eng.MonId = id; eng.RestartMon(); if (Devices.ResolveId("", Devices.Render) != id) Devices.SetDefault(id); }
                else { var ch = Chan(key); ch.Dev = id; routeWarned = false; mixer.RouteFailed = false; PushMix(); }
                if (key == "mic" || key == "master") { bool h = st.HearMyself; GuardEcho(); if (h != st.HearMyself) UpdateBar(); CheckLoop(); FillDevices(); }
                SaveNow(); foreach (var s in prioShows) s(); foreach (FrameworkElement r in list.Children) mark(r);
            };
            mark = delegate(FrameworkElement r)
            {
                int i = list.Children.IndexOf(r); var g = (Grid)((Border)r).Child; ((TextBlock)g.Children[1]).Text = (i + 1).ToString();
                bool used = (string)r.Tag == PrioCur(key); ((TextBlock)g.Children[3]).Visibility = used ? Visibility.Visible : Visibility.Collapsed;
                ((Border)r).BorderBrush = used ? B("RedHi") : B("Line");
            };
            foreach (var id in l) { var d = devs.FirstOrDefault(x => x.Id == id); if (d == null) continue; list.Children.Add(PrioRow(d)); }
            foreach (FrameworkElement r in list.Children) mark(r);
            // dragging a row: it moves between the others as the mouse passes them
            FrameworkElement held = null; Point downAt = new Point(); bool moved = false;
            list.PreviewMouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e)
            {
                var h = HostOf(list, e.OriginalSource as DependencyObject); if (h == null) return;
                e.Handled = true; held = h; downAt = e.GetPosition(list); moved = false; list.CaptureMouse();
            };
            list.PreviewMouseMove += delegate(object o, MouseEventArgs e)
            {
                if (held == null) return;
                if (!moved) { if (Math.Abs(e.GetPosition(list).Y - downAt.Y) < 5) return; moved = true; held.Opacity = 0.8; }
                double y = e.GetPosition(list).Y; int from = list.Children.IndexOf(held), to = from;
                for (int i = 0; i < list.Children.Count; i++) { var c = (FrameworkElement)list.Children[i]; var s = LayoutInformation.GetLayoutSlot(c); if (y >= s.Top && y < s.Bottom) { to = i; break; } }
                if (to != from) { list.Children.RemoveAt(from); list.Children.Insert(to, held); foreach (FrameworkElement r in list.Children) mark(r); }
            };
            MouseButtonEventHandler up = delegate { if (held == null) return; var h = held; h.Opacity = 1; held = null; list.ReleaseMouseCapture(); if (moved) save(); else use((string)h.Tag); };
            list.PreviewMouseLeftButtonUp += up; list.LostMouseCapture += delegate { if (held != null) up(null, null); };
            var body = new StackPanel(); // the order explains itself: no text
            body.Children.Add(list.Children.Count == 0 ? (UIElement)new TextBlock { Style = S("Sub"), Text = L.T("لا توجد أجهزة متصلة.") } : list);
            // as wide as the button on screen (the mixer is drawn smaller than its real size), never narrower than 260
            double wide = Math.Max(260, owner.ActualWidth * 0.77 + 60);
            return new Cut { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10), Width = wide, Child = body, FlowDirection = Dir, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.25 }, Margin = new Thickness(0, 0, 0, 14) };
        }
        FrameworkElement PrioRow(AudioDevice d)
        {
            var g = new Grid { FlowDirection = FlowDirection.LeftToRight }; foreach (var wd in new[] { 22.0, 22, 0, 0 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = wd > 0 ? new GridLength(wd) : (g.ColumnDefinitions.Count == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto) });
            var grip = Glyph("", 13); grip.Foreground = B("Dim"); var num = new TextBlock { FontWeight = FontWeights.Bold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            var nm = new TextBlock { Text = d.Name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 6, 0) };
            var on = new TextBlock { Text = "✓", Foreground = B("RedHi"), FontSize = 13, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, ToolTip = L.T("قيد الاستخدام") };
            Grid.SetColumn(num, 1); Grid.SetColumn(nm, 2); Grid.SetColumn(on, 3); g.Children.Add(grip); g.Children.Add(num); g.Children.Add(nm); g.Children.Add(on);
            return new Border { Tag = d.Id, Child = g, Background = B("Card"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 7, 10, 7), Margin = new Thickness(0, 0, 0, 5), Cursor = Cursors.Hand, ToolTip = L.T("اضغط لاستخدامه الآن، أو اسحبه لتغيير ترتيبه. يبدأ البرنامج بأول جهاز متصل في القائمة.") };
        }
    }
}
