using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace JesseMode
{
    // Dialogs over the window
    partial class MainUi
    {
        // ---------- overlays ----------
        StackPanel OpenOverlay(string title)
        {
            var p = F<StackPanel>("OverlayBody"); p.Children.Clear();
            p.Children.Add(new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
            overlayLoose = false; overlayOutside = null;
            if (!overlayWired) { overlayWired = true; F<UIElement>("OverlayDim").MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { if (overlayOutside != null) { e.Handled = true; overlayOutside(); } else if (overlayLoose) { e.Handled = true; CloseOverlay(); } }; } // a click outside the window closes it, like «إلغاء»
            bool open = F<Grid>("Overlay").Visibility == Visibility.Visible; F<Grid>("Overlay").Visibility = Visibility.Visible;
            // a dialog appears at once: its words do not grow into place
            return p;
        }
        void CloseOverlay() { if (recPickHost != null) { recPickHost.Content = null; recPickHost = null; } F<Grid>("Overlay").Visibility = Visibility.Collapsed; F<StackPanel>("OverlayBody").Children.Clear(); F<StackPanel>("OverlayBody").Width = 430; if (tourPending) { tourPending = false; StartTour(); } } // the record picker is kept for the next time
        bool overlayWired, overlayLoose;
        void Buttons(Panel p, string yes, Action ay, string no, Action an)
        {
            Func<Action, bool> shuts = delegate(Action x) { return x != null && x.Target == this && x.Method.Name == "CloseOverlay"; };
            overlayLoose = shuts(an) || shuts(ay); // only where a button just closes it, an outside click does the same
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var b = new Button { Style = S("Primary"), Content = yes, MinWidth = 110 }; b.Click += delegate { ay(); }; sp.Children.Add(b);
            if (no != null) { var c = new Button { Content = no, MinWidth = 100, Margin = new Thickness(10, 0, 0, 0) }; c.Click += delegate { an(); }; sp.Children.Add(c); }
            p.Children.Add(sp);
        }
        void Confirm(string q, Action yes) { var p = OpenOverlay(q); Buttons(p, L.T("حذف"), delegate { CloseOverlay(); yes(); }, L.T("إلغاء"), CloseOverlay); }
        void Ask(string title, string label, string def, Action<string> ok)
        {
            var p = OpenOverlay(title); p.Children.Add(new TextBlock { Text = label, Style = S("Sub"), Margin = new Thickness(0, 0, 0, 6) });
            var t = new TextBox { Text = def, MaxLength = 40, Margin = new Thickness(0, 0, 0, 18) }; p.Children.Add(t);
            Action go = delegate { string v = t.Text.Trim(); if (v == "") return; CloseOverlay(); ok(v); };
            t.KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; go(); } };
            Buttons(p, L.T("حفظ"), go, L.T("إلغاء"), CloseOverlay);
            w.Dispatcher.BeginInvoke(new Action(delegate { t.Focus(); t.SelectAll(); }), DispatcherPriority.Input);
        }
        // The first start, step by step: your devices, then JesseMode's own mic is set up by itself, then the one Discord setting that matters
        void FirstRun()
        {
            var p = OpenOverlay(L.T("أهلًا بك في JesseMode"));
            p.Children.Add(new TextBlock { Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Text = L.T("اختر أجهزتك للبدء. يمكنك تغييرها لاحقًا من الإعدادات.") });
            string[] t = { L.T("المايك"), L.T("المخرج (لمن يسمعونك)"), L.T("سماعاتك") };
            // the output is not asked: it is always JesseMode's own mic, and choosing your headphones there made you hear yourself all the time
            for (int i = 0; i < 3; i += 2) { p.Children.Add(new TextBlock { Style = S("H2"), Text = t[i] }); var c = new ComboBox(); WireDev(c, i); p.Children.Add(c); FillOne(c, i); }
            p.Children.Add(new TextBlock { Text = "", Margin = new Thickness(0, 0, 0, 18) });
            Buttons(p, L.T("التالي"), delegate { FillDevices(); SaveNow(); MicStep(); }, null, null);
        }
        // Step 2: JesseMode's own mic. Windows asks once; nothing else is installed.
        void MicStep()
        {
            if (VoiceFx.Installed) { DiscordStep(); return; }
            var p = OpenOverlay(L.T("نجهّز مايك JesseMode"));
            var say = new TextBlock { Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18), Text = L.T("حتى يسمعك أصحابك في Discord والألعاب بصوتك المعدّل. سيطلب Windows موافقتك مرة واحدة، وقد ينقطع الصوت لثانية.") };
            p.Children.Add(say);
            SetupMic(delegate(bool ok, string err)
            {
                if (ok) { DiscordStep(); return; }
                var q = OpenOverlay(L.T("لم يُجهَّز مايك JesseMode"));
                q.Children.Add(new TextBlock { Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18), Text = (err != "" ? L.T("تعذّر تجهيز مايك JesseMode: ") + err + "\n" : "") + L.T("بدونه لن يسمعك أصحابك بصوتك المعدّل. يمكنك تجهيزه لاحقًا من الإعدادات.") });
                Buttons(q, L.T("حاول مرة أخرى"), MicStep, L.T("تخطَّ"), DiscordStep);
            });
        }
        // Step 3: Discord's own sound processing would change the voice again, or cut it: Studio leaves it alone
        void DiscordStep()
        {
            var p = OpenOverlay(L.T("خطوة أخيرة في Discord")); p.Width = 540;
            p.Children.Add(new TextBlock { Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Text = L.T("في Discord افتح الإعدادات ← الصوت والفيديو، واختر مايكك المعتاد، ثم اجعل «Input Profile» على «Studio» حتى لا يغيّر Discord صوتك المعدّل.") });
            var img = new Image { Source = Splash.Img("discord-studio.png"), Stretch = Stretch.Uniform, Margin = new Thickness(0, 14, 0, 18) }; RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Fant);
            p.Children.Add(new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = img });
            Buttons(p, L.T("ابدأ"), delegate { CloseOverlay(); FillDevices(); SaveNow(); }, null, null);
        }
        // Once for those who had JesseMode before the mic set itself up: the same two steps
        void OfferMic()
        {
            if (st.MicOffered) return;
            st.MicOffered = true; SaveNow();
            if (!VoiceFx.Installed) MicStep();
        }
    }
}
