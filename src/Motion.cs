using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Documents;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace JesseMode
{
    // How pages change: the old page leaves one way and the new one arrives from the other, the way the side bar was travelled
    partial class MainUi
    {
        static readonly string[] Pages = { "Mixer", "Voices", "Sounds", "Players", "Cross", "Moments", "Record", "Mix", "Library", "Settings" };
        string page = "Mixer"; DateTime pageAt;
        bool PageSettled { get { return (DateTime.UtcNow - pageAt).TotalMilliseconds > 450; } } // a tab opened together with its page does not move on its own

        void ShowPage(string name)
        {
            if (name == page) return;
            int to = Array.IndexOf(Pages, name); double way = to > Array.IndexOf(Pages, page) ? 1 : -1; pageAt = DateTime.UtcNow;
            foreach (var q in Pages)
            {
                var e = F<FrameworkElement>("Pg" + q);
                if (q == name) Fx.Come(e, 0, 48 * way, 70); else if (q == page) Fx.Go(e, 0, -24 * way); else Fx.Gone(e);
            }
            page = name; PageHelpFace(); Fx.Slide(F<TranslateTransform>("NavMark"), Pages.Take(to).Count(q => F<FrameworkElement>("Nav" + q).Visibility == Visibility.Visible) * navStep); // a hidden button takes no place
            // a page always opens at its start: Settings on General, the mixer on its levels, every list scrolled to the top
            if (name == "Mixer" && mixTab != "mixer") ShowMixTab("mixer");
            ScrollHome(F<FrameworkElement>("Pg" + name));
            if (name == "Settings")
            {
                ShowTab("General");
                w.Dispatcher.BeginInvoke(new Action(FillDevices), DispatcherPriority.Background); // reading the devices must not delay the movement
            }
            if (name == "Library") LoadLibrary(false);
            ShowDock(name == "Mixer" || name == "Voices" || name == "Sounds");
            Arrive();
            w.Dispatcher.BeginInvoke(new Action(TitleIcons), DispatcherPriority.Loaded);
        }
        // Every page's title has its page's icon beside it, in a round red badge (the same icon as in the side bar)
        void TitleIcons()
        {
            foreach (var q in Pages)
            {
                var pg = F<FrameworkElement>("Pg" + q); var nav = F<FrameworkElement>("Nav" + q); if (pg == null) continue;
                var tb = TitleOf(pg); if (tb == null) continue;
                if (tb.Inlines.FirstInline is InlineUIContainer) continue; // has it already
                string text = tb.Text;
                // the very same icon as in the side bar: a drawn one is shown live (it moves with it), a font one is copied
                FrameworkElement ico;
                var art = nav == null ? null : (nav as ContentControl).Content as FrameworkElement; string glyph = nav == null ? null : nav.Tag as string;
                if (art != null) ico = new System.Windows.Shapes.Rectangle { Width = 20, Height = 20, Fill = new VisualBrush(art) { Stretch = Stretch.Uniform } };
                else
                {
                    if (string.IsNullOrEmpty(glyph) && !TitleGlyphs.TryGetValue(q, out glyph)) glyph = "";
                    ico = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 16, FontWeight = FontWeights.Normal, Foreground = B("RedHi") };
                }
                ico.HorizontalAlignment = HorizontalAlignment.Center; ico.VerticalAlignment = VerticalAlignment.Center;
                var badge = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = B("RedDark"), BorderBrush = B("RedHi"), BorderThickness = new Thickness(1.2), Margin = new Thickness(0, 0, 10, 0), Child = ico };
                System.Windows.Automation.AutomationProperties.SetName(badge, "");
                tb.Inlines.Clear(); tb.Inlines.Add(new InlineUIContainer(badge) { BaselineAlignment = BaselineAlignment.Center }); tb.Inlines.Add(new Run(text) { BaselineAlignment = BaselineAlignment.Center });
                System.Windows.Automation.AutomationProperties.SetName(tb, text);
            }
        }
        static readonly Dictionary<string, string> TitleGlyphs = new Dictionary<string, string> {
            { "Mixer", "" }, { "Voices", "" }, { "Players", "" }, { "Sounds", "" }, { "Mix", "" },
            { "Cross", "" }, { "Moments", "" }, { "Record", "" }, { "Library", "" }, { "Settings", "" } };
        TextBlock TitleOf(DependencyObject root)
        {
            var h1 = S("H1"); var todo = new Queue<object>(); todo.Enqueue(root);
            while (todo.Count > 0)
            {
                var o = todo.Dequeue(); var t = o as TextBlock; if (t != null && t.Style == h1) return t;
                var d = o as DependencyObject; if (d == null) continue;
                foreach (var c in LogicalTreeHelper.GetChildren(d)) todo.Enqueue(c);
            }
            return null;
        }
        static void ScrollHome(DependencyObject e)
        {
            if (e == null) return; var sv = e as ScrollViewer; if (sv != null) sv.ScrollToHome();
            int n = VisualTreeHelper.GetChildrenCount(e); for (int i = 0; i < n; i++) ScrollHome(VisualTreeHelper.GetChild(e, i));
        }
        // The bar at the bottom belongs to the voice pages: it sinks out of the window elsewhere and rises back when it is needed
        // Moving between two of those pages it does not leave: it dips a little and springs back, so the change of page is felt there too.
        bool dockShown = true;
        void ShowDock(bool show)
        {
            if (show && dockShown) { NudgeDock(); return; }
            if (show == dockShown) return; dockShown = show;
            var d = F<FrameworkElement>("Dock"); var t = F<TranslateTransform>("DockMove"); double away = d.ActualHeight + d.Margin.Bottom + 12;
            if (show) d.Visibility = Visibility.Visible;
            if (!SystemParameters.ClientAreaAnimation) { t.BeginAnimation(TranslateTransform.YProperty, null); t.Y = 0; if (!show) d.Visibility = Visibility.Collapsed; return; }
            System.Windows.Media.Animation.DoubleAnimation a;
            if (show) a = new System.Windows.Media.Animation.DoubleAnimation(away, 0, TimeSpan.FromMilliseconds(620)) { EasingFunction = new System.Windows.Media.Animation.BackEase { Amplitude = 0.3, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } };
            else
            {
                a = new System.Windows.Media.Animation.DoubleAnimation(away, TimeSpan.FromMilliseconds(380)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn } };
                a.Completed += delegate { if (!dockShown) { d.Visibility = Visibility.Collapsed; t.BeginAnimation(TranslateTransform.YProperty, null); } }; // the page then takes its place
            }
            t.BeginAnimation(TranslateTransform.YProperty, a);
        }
        void NudgeDock()
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            var t = F<TranslateTransform>("DockMove"); var k = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames();
            k.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(0, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.Zero)));
            k.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(14, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180)), new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }));
            k.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(0, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(640)), new System.Windows.Media.Animation.BackEase { Amplitude = 0.5, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }));
            t.BeginAnimation(TranslateTransform.YProperty, k);
        }
        // The faders climb from the bottom to their saved level, one column after another
        bool rising; int riseTurn;
        void RiseFaders()
        {
            if (!SystemParameters.ClientAreaAnimation || cols.Count == 0) return;
            EndRise(); rising = true; int turn = ++riseTurn, i = 0, last = 0;
            foreach (var c in cols.Values.Where(x => !x.Down)) // a muted fader stays down: it does not climb
            {
                int delay = 120 + i++ * 55; last = Math.Max(last, delay + 750);
                var k = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames();
                k.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(c.Fader.Minimum, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.Zero)));
                k.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(c.Fader.Minimum, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay))));
                k.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(c.Fader.Value, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay + 750)), new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }));
                c.Fader.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, k);
            }
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(last + 30) }; t.Tick += delegate { t.Stop(); if (turn == riseTurn) EndRise(); }; t.Start();
        }
        void EndRise()
        {
            if (!rising) return; riseTurn++;
            foreach (var c in cols.Values) if (!c.Down && !c.Moving) c.Fader.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null); // back to the real level (a muted one stays down)
            rising = false;
        }
        // Lays out every page once while hidden, soon after the window first opens, so a first visit does not stall the movement (up to 200 ms each)
        bool warmed;
        void Warm()
        {
            if (warmed) return; warmed = true; var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            t.Tick += delegate
            {
                t.Stop(); if (exiting || !Seen) { warmed = false; return; }
                foreach (var q in Pages) if (q != page) F<FrameworkElement>("Pg" + q).Visibility = Visibility.Hidden; // measured but not drawn
                w.UpdateLayout();
                foreach (var q in Pages) if (q != page) F<FrameworkElement>("Pg" + q).Visibility = Visibility.Collapsed;
            };
            t.Start();
        }
        // First time the window opens, or opens again from the tray
        void ArriveOnPage() { Arrive(); Warm(); }

        void Arrive()
        {
            Shelves();
            if (page == "Mixer" && mixTab == "mixer") RiseFaders(); else if (page == "Voices") SettleSliders();
        }
    }
}
