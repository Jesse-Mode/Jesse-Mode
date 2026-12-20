using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace JesseMode
{
    // A red «?» in the bottom corner of every page: resting the mouse on it lists that page's shortcuts.
    // (The shortcut boxes that used to fill the Last word and Moments pages are gone; this replaces them.)
    partial class MainUi
    {
        static readonly Dictionary<string, string[]> PageKeys = new Dictionary<string, string[]>
        {
            { "Mixer", new[] { "act:mute", "act:monitor", "act:noise" } },
            { "Voices", new[] { "act:toggle", "act:next", "act:prev", "act:mute" } },
            { "Players", new[] { "act:hear-save", "act:hear-play" } },
            { "Sounds", new[] { "act:wheel", "act:stop" } },
            { "Cross", new[] { "act:cross" } },
            { "Moments", new[] { "act:moments", "act:clip", "act:shot" } },
            { "Record", new[] { "act:rec", "act:pause", "act:shot" } },
        };
        Button pageHelp; Popup pageHelpTip; StackPanel pageHelpList; Grid pageHelpHost;
        static readonly Thickness PageHelpAt = new Thickness(0, 0, 28, 30); // above the bottom edge of the page's last panel

        void BuildPageHelp()
        {
            var host = F<FrameworkElement>("PgMixer").Parent as Grid; if (host == null) return;
            var face = new Grid { Width = 34, Height = 34 };
            face.Children.Add(new System.Windows.Shapes.Ellipse { Fill = B("Red") });
            face.Children.Add(new TextBlock { Text = "?", Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight });
            pageHelp = new Button { Style = S("Round"), Content = face, Width = 34, Height = 34, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = PageHelpAt, Cursor = System.Windows.Input.Cursors.Help };
            System.Windows.Automation.AutomationProperties.SetName(pageHelp, L.T("اختصارات هذه الصفحة"));
            Panel.SetZIndex(pageHelp, 50); host.Children.Add(pageHelp); pageHelpHost = host;

            pageHelpList = new StackPanel();
            var card = new Border { Background = B("Card"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 12), Child = pageHelpList, FlowDirection = Dir, MinWidth = 240 };
            pageHelpTip = new Popup { Child = card, PlacementTarget = pageHelp, Placement = PlacementMode.Top, AllowsTransparency = true, StaysOpen = true, VerticalOffset = -8 };
            pageHelp.MouseEnter += delegate { PageHelpFill(); pageHelpTip.IsOpen = true; };
            pageHelp.MouseLeave += delegate { pageHelpTip.IsOpen = false; };
            pageHelp.Click += delegate { PageHelpFill(); pageHelpTip.IsOpen = !pageHelpTip.IsOpen; }; // a touch screen has no hover
            PageHelpFace();
        }
        // Only the pages that have shortcuts show it
        void PageHelpFace() { if (pageHelp != null) { PageHelpPlace(); pageHelp.Visibility = PageKeys.ContainsKey(page ?? "") ? Visibility.Visible : Visibility.Collapsed; if (pageHelpTip != null) pageHelpTip.IsOpen = false; } }

        // On the reactions page the corner is full of reactions, so the «?» moves into the controls bar under them
        void PageHelpPlace()
        {
            var slot = F<Border>("SoundHelpSlot"); bool inBar = page == "Sounds";
            if (inBar && slot.Child != pageHelp) { pageHelpHost.Children.Remove(pageHelp); pageHelp.Margin = new Thickness(0); pageHelp.VerticalAlignment = VerticalAlignment.Center; slot.Child = pageHelp; }
            else if (!inBar && slot.Child == pageHelp) { slot.Child = null; pageHelp.Margin = PageHelpAt; pageHelp.VerticalAlignment = VerticalAlignment.Bottom; pageHelpHost.Children.Add(pageHelp); }
        }

        void PageHelpFill()
        {
            pageHelpList.Children.Clear(); string[] acts;
            pageHelpList.Children.Add(new TextBlock { Text = L.T("اختصارات هذه الصفحة"), FontWeight = FontWeights.Bold, FontSize = 14, Margin = new Thickness(0, 0, 0, 8) });
            if (!PageKeys.TryGetValue(page ?? "", out acts)) return;
            foreach (var act in acts)
            {
                string k = hotFailed.Contains(act) ? "" : KeyText(act);
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), LastChildFill = true };
                var keys = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(14, 0, 0, 0) };
                if (k == "") keys.Children.Add(new TextBlock { Text = L.T("بدون اختصار"), Foreground = B("Dim"), FontSize = 12.5, FlowDirection = Dir });
                else foreach (var part in k.Split(new[] { " + " }, StringSplitOptions.None))
                        keys.Children.Add(new Border { Background = B("Bg"), BorderBrush = B("Line"), BorderThickness = new Thickness(1, 1, 1, 2), CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(0, 0, 4, 0), Child = new TextBlock { Text = part, FontSize = 12, FontWeight = FontWeights.SemiBold } });
                DockPanel.SetDock(keys, Dock.Right); row.Children.Add(keys);
                row.Children.Add(new TextBlock { Text = ActionName(act) ?? act, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 260 });
                pageHelpList.Children.Add(row);
            }
            pageHelpList.Children.Add(new TextBlock { Text = L.T("تغيّرها من الإعدادات ‹ الاختصارات."), Foreground = B("Dim"), FontSize = 12, Margin = new Thickness(0, 8, 0, 0) });
        }
    }
}
