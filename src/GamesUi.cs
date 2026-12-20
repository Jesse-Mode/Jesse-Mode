using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace JesseMode
{
    // The games on the Moments page: the ones this person plays most, then every game the app knows. Each can be switched off.
    partial class MainUi
    {
        void BuildGamesPanels(Panel p)
        {
            var mine = new StackPanel(); var all = new StackPanel(); p.Children.Add(mine); p.Children.Add(all);
            gamesRefresh = delegate { FillGames(mine, all); }; FillGames(mine, all);
        }
        static string PlayTime(double s)
        {
            if (s >= 3600) return (s / 3600).ToString("0.0", CultureInfo.InvariantCulture) + " " + L.T("ساعة");
            return Math.Max(1, (int)(s / 60)) + " " + L.T("دقيقة");
        }
        // A game was switched on or off: save, and let the recording start or stop a moment later
        void GameSwitched() { Dirty(); repT.Stop(); repT.Start(); }
        TextBlock Note(string s) { return new TextBlock { Style = S("Sub"), Text = L.T(s), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) }; }
        // The per-game signal options are built and working but hidden for now, until the feature is developed further. Set to true to bring them back.
        static readonly bool ShowSignals = false;
        readonly System.Collections.Generic.HashSet<string> gameOpen = new System.Collections.Generic.HashSet<string>();
        static readonly string[] TileColors = { "#E80028", "#2D7FF9", "#7A4DFF", "#00A67E", "#F08C00", "#D6336C", "#0B7285", "#5C7CFA" };
        static readonly System.Collections.Generic.Dictionary<string, System.Windows.Media.ImageSource> covers = new System.Collections.Generic.Dictionary<string, System.Windows.Media.ImageSource>();
        // The picture of a known game (our own drawing, embedded in the app; see tools/game-cards.js), or null
        static System.Windows.Media.ImageSource Cover(string name)
        {
            string slug = GameBook.Slug(name); System.Windows.Media.ImageSource o;
            if (covers.TryGetValue(slug, out o)) return o;
            try
            {
                using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("games/" + slug + ".png"))
                {
                    if (s != null) { var b = new System.Windows.Media.Imaging.BitmapImage(); b.BeginInit(); b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; b.StreamSource = s; b.EndInit(); b.Freeze(); o = b; }
                }
            }
            catch (Exception) { o = null; }
            covers[slug] = o; return o;
        }
        // Our picture of the game when the app has one, else its own icon (seen when it ran), else its first letters on a colour
        FrameworkElement GameTile(GameRec g)
        {
            var art = Cover(g.Name);
            if (art != null) return new Border { Width = 88, Height = 88, CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = B("Panel"), Child = new System.Windows.Controls.Image { Source = art, Stretch = System.Windows.Media.Stretch.UniformToFill } };
            var icon = string.IsNullOrEmpty(g.Where) ? null : AppIcon(g.Where);
            if (icon != null) return new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(10), Background = B("Panel"), ClipToBounds = true, Child = new System.Windows.Controls.Image { Source = icon, Width = 40, Height = 40, Stretch = System.Windows.Media.Stretch.Uniform } };
            int h = 0; foreach (char c in g.Name) h = h * 31 + c; var col = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(TileColors[(h & 0x7fffffff) % TileColors.Length]);
            var words = g.Name.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries); string ini = words.Length == 0 ? "?" : words.Length == 1 ? words[0].Substring(0, Math.Min(2, words[0].Length)) : words[0].Substring(0, 1) + words[1].Substring(0, 1);
            return new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(10), Background = new System.Windows.Media.SolidColorBrush(col), Child = new TextBlock { Text = ini.ToUpperInvariant(), Foreground = System.Windows.Media.Brushes.White, FontSize = 20, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight } };
        }
        // A card for one game: its picture, name and what it records, a switch, and an arrow that shows the signals it listens to
        FrameworkElement GameBanner(GameRec g)
        {
            var gg = g; bool on = GameBook.IsOn(st, gg); var box = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var card = new Cut { Background = B("Bg"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12), Child = box };
            var head = new DockPanel { LastChildFill = true };
            var tile = GameTile(gg); DockPanel.SetDock(tile, Dock.Left); tile.Margin = new Thickness(0, 0, 12, 0); head.Children.Add(tile);
            bool open = ShowSignals && gameOpen.Contains(gg.Name);
            var arrow = new Button { Content = open ? "\u25B4" : "\u25BE", Width = 40, Height = 40, FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            arrow.Click += delegate { if (!gameOpen.Add(gg.Name)) gameOpen.Remove(gg.Name); gamesRefresh(); };
            System.Windows.Automation.AutomationProperties.SetName(arrow, L.T("إشارات الكشف"));
            DockPanel.SetDock(arrow, Dock.Right); if (ShowSignals) head.Children.Add(arrow);
            if (GameBook.Find(gg.Exe) == null) // a program the app found on its own (not one of the known games): it can be deleted for good
            {
                var del = new Button { Content = "\u2715", Width = 40, Height = 40, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), ToolTip = L.T("حذف نهائي") };
                del.Click += delegate { GameBook.Remove(st, gg); gameOpen.Remove(gg.Name); GameSwitched(); gamesRefresh(); };
                System.Windows.Automation.AutomationProperties.SetName(del, L.T("حذف نهائي"));
                DockPanel.SetDock(del, Dock.Right); head.Children.Add(del);
            }
            var sw = Tick(L.T("تفعيل"), on, delegate(bool b) { GameBook.Set(st, gg, b); GameSwitched(); gamesRefresh(); }); sw.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(sw, Dock.Right); head.Children.Add(sw);
            var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            txt.Children.Add(new TextBlock { Text = gg.Name, FontSize = 18, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left }); // Left is the side next to the picture in both directions. Game names are Latin: "Dota 2" must not turn into "2 Dota"
            string sub = !on ? L.T("متوقفة") : L.T("كشف عام") + "  ·  " + gg.Signals() + "/4 " + L.T("إشارات"); if (gg.Secs >= 60) sub += "  ·  " + PlayTime(gg.Secs);
            txt.Children.Add(new TextBlock { Style = S("Sub"), Text = sub, TextTrimming = TextTrimming.CharacterEllipsis });
            head.Children.Add(txt); box.Children.Add(head);
            // the whole bar opens and closes the options, except the switch and the arrow, which do their own thing
            if (ShowSignals) { head.Background = System.Windows.Media.Brushes.Transparent; head.Cursor = System.Windows.Input.Cursors.Hand; }
            if (ShowSignals) head.MouseLeftButtonUp += delegate(object o, System.Windows.Input.MouseButtonEventArgs e)
            {
                for (var x = e.OriginalSource as DependencyObject; x != null && x != head; x = (x is System.Windows.Media.Visual || x is System.Windows.Media.Media3D.Visual3D) ? System.Windows.Media.VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
                    if (x is System.Windows.Controls.Primitives.ButtonBase) return;
                if (!gameOpen.Add(gg.Name)) gameOpen.Remove(gg.Name); gamesRefresh();
            };
            if (open)
            {
                var d = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
                d.Children.Add(Note("يخمّن البرنامج اللقطة المثيرة من هذه الإشارات في هذه اللعبة. أوقف ما لا يناسبها."));
                Action<string, int, bool> sig = delegate(string name, int bit, bool isOn)
                {
                    var t = Tick(L.T(name), isOn, delegate(bool b) { GameBook.SetSignal(st, gg, bit, b); Dirty(); if (rep != null && curGame != "") rep.Judge.Off = GameBook.OffOf(st, curGame); gamesRefresh(); }); t.Margin = new Thickness(0, 0, 0, 6); d.Children.Add(t);
                };
                sig("صوت اللعبة (انفجارات وإطلاق نار وهتاف)", 1, !gg.NoGame); sig("صوتك (صراخ وحماس)", 2, !gg.NoMic); sig("ضغطات الفأرة السريعة", 4, !gg.NoClicks); sig("حركة الشاشة المفاجئة", 8, !gg.NoMotion);
                box.Children.Add(d);
            }
            return card;
        }
        void FillGames(StackPanel mine, StackPanel all)
        {
            mine.Children.Clear(); all.Children.Clear();
            var top = GameBook.Mine(st, 6);
            if (top.Count > 0)
            {
                var c = Card(mine, L.T("ألعابي")); c.Children.Add(Note("الألعاب التي تلعبها أكثر. يركّز البرنامج عليها، ولا يصوّر إلا الألعاب المفعّلة."));
                var wrap = new WrapPanel();
                foreach (var g in top)
                {
                    var gg = g; var t = Tick(gg.Name + "  ·  " + PlayTime(gg.Secs), GameBook.IsOn(st, gg), delegate(bool b) { GameBook.Set(st, gg, b); GameSwitched(); gamesRefresh(); });
                    t.Margin = new Thickness(0, 0, 18, 6); wrap.Children.Add(t);
                }
                c.Children.Add(wrap);
            }
            var a = Card(all, L.T("كل الألعاب")); a.Children.Add(Note("تصوير اللقطات التلقائي يعمل فقط داخل الألعاب المفعّلة هنا. أي برنامج آخر يملأ الشاشة يُضاف تلقائيًا."));
            foreach (var g in GameBook.All(st)) a.Children.Add(GameBanner(g));
            var any = Tick(L.T("سجّل اللقطات خارج الألعاب أيضًا"), st.MomAnyGame, delegate(bool b) { st.MomAnyGame = b; GameSwitched(); }); any.Margin = new Thickness(0, 10, 0, 2); a.Children.Add(any);
        }
    }
}
