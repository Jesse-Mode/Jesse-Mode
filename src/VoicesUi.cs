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
    // The voices page and its editor
    partial class MainUi
    {
        // ---------- voices page ----------
        void WireVoices()
        {
            foreach (var c in Library.Cats)
            {
                string name = c; var r = new RadioButton { Style = S("Chip"), Content = L.T(c), IsChecked = c == cat, GroupName = "cat" };
                r.Checked += delegate { cat = st.VoiceCat = name; RefreshVoices(); Dirty(); }; F<WrapPanel>("Cats").Children.Add(r);
            }
            F<TextBox>("VoiceSearch").TextChanged += delegate { F<TextBlock>("VoiceHint").Visibility = F<TextBox>("VoiceSearch").Text == "" ? Visibility.Visible : Visibility.Collapsed; RefreshVoices(); };
            F<Button>("EdSave").Click += delegate
            {
                Ask(L.T("احفظ كصوت جديد"), L.T("اسم الصوت"), Cur.Name + L.T(" (خاص بي)"), delegate(string n)
                {
                    var v = new Voice { Id = "u" + Guid.NewGuid().ToString("N"), Name = n, Icon = Cur.Icon, Img = Cur.Img, Cat = Library.Mine, Custom = true, P = (double[])Cur.P.Clone() };
                    st.CustomVoices.Add(v); voices.Add(v); st.CurrentVoice = v.Id; st.VoiceOn = true; RefreshVoices(); ApplyVoice(); Dirty(); ShowToast(L.T("تم حفظ الصوت في «أصواتي»"));
                });
        };
            F<Button>("EdReset").Click += delegate
            {
                var v = Cur; if (v.Custom) return;
                st.Tweaks.RemoveAll(x => x.Id == v.Id); v.P = Library.Voices().First(x => x.Id == v.Id).P; ApplyVoice(); Dirty();
        };
            F<Button>("EdDelete").Click += delegate
            {
                var v = Cur; if (!v.Custom) return;
                Confirm(L.T("حذف الصوت «") + v.Name + L.T("»؟"), delegate
                {
                    st.CustomVoices.Remove(v); voices.Remove(v); st.Hotkeys.RemoveAll(h => h.Action == "voice:" + v.Id);
                    st.CurrentVoice = "deep"; st.VoiceOn = false; RegisterHotkeys(); RefreshVoices(); ApplyVoice(); Dirty();
                });
        };
        }

        const double CardSmall = 0.77; // the voice and reaction bubbles: 77% of the full size
        Button Card(ImageSource img, string name, string key, double width) { return Card(img, name, key, width, 1); }
        Button Card(ImageSource img, string name, string key, double width, double k)
        {
            var sp = new StackPanel();
            sp.Children.Add(new Disc { Width = 78 * k, Height = 78 * k, Source = img, HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = name, FontSize = k < 1 ? 11.5 : 13, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 9 * k, 0, 0) });
            sp.Children.Add(new TextBlock { Text = key, FontSize = k < 1 ? 10 : 11, Foreground = B("Dim"), TextAlignment = TextAlignment.Center, FlowDirection = FlowDirection.LeftToRight, Height = 16 * Math.Max(k, 0.85) });
            return new Button { Style = S("Round"), Content = sp, Width = width * k, Margin = new Thickness(0, 0, 8 * k, 10 * k), Padding = new Thickness(4 * k, 10 * k, 4 * k, 2), ToolTip = name };
        }

        void RefreshVoices()
        {
            var g = F<WrapPanel>("VoiceGrid"); g.Children.Clear(); voiceCards.Clear();
            string q = F<TextBox>("VoiceSearch").Text.Trim();
            if (q == "" && cat == Library.Cats[0])
            {
                var n = Card(Pics.BuiltIn("natural"), L.T("صوتي"), KeyText("act:toggle"), 112, CardSmall);
                n.Click += delegate { st.VoiceOn = false; ApplyVoice(); Dirty(); }; voiceCards[""] = n; g.Children.Add(n);
            }
            foreach (var v in voices)
            {
                if (cat != Library.Cats[0] && v.Cat != cat) continue;
                if (q != "" && v.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string id = v.Id; var c = Card(Pics.BuiltIn(v.Img), v.Name, KeyText("voice:" + id), 112, CardSmall);
                c.Click += delegate { Select(id); };
                
                voiceCards[id] = c; g.Children.Add(c);
            }
            if (g.Children.Count == 0) g.Children.Add(new TextBlock { Style = S("Sub"), FontSize = 14, Margin = new Thickness(4, 20, 0, 0), Text = cat == Library.Mine && q == "" ? L.T("لا توجد أصوات خاصة بك بعد. عدّل أي صوت ثم اضغط «احفظ كصوت جديد».") : L.T("لا توجد نتائج.") });
            MarkVoices();
        }
        void MarkVoices() { foreach (var kv in voiceCards) LitCard(kv.Value, st.VoiceOn ? kv.Key == st.CurrentVoice : kv.Key == ""); }

        static string Fmt(int i, double v)
        {
            var d = Prm.Defs[i];
            if (d.Unit == "mode") return v < 0.5 ? L.T("عادي") : (v < 1.5 ? L.T("روبوت") : L.T("همس"));
            if (i == Prm.HighCut && v >= 19500 || i == Prm.LowCut && v <= 20) return L.T("متوقف");
            if (i <= Prm.Formant) return "‎" + (v > 0.04 ? "+" : "") + v.ToString("0.0");
            return "‎" + v.ToString(d.Max <= 24 ? "0.0" : "0") + " " + d.Unit;
        }
        string edId; bool edSettling;
        // Each slider grows from its empty end up to its value, one after another. Only the picture moves: the voice does not change.
        void SettleSliders()
        {
            if (!SystemParameters.ClientAreaAnimation) return; int i = 0, end = 0;
            foreach (var sl in F<StackPanel>("EdSliders").Children.OfType<Slider>())
            {
                double b = sl.Value, lo = sl.Minimum; int d = i * 40; var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
                var k = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop };
                k.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(lo, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.Zero)));
                k.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(lo, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(d))));
                k.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(b, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(d + 650)), ease));
                edSettling = true; sl.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, k); end = d + 650; i++;
            }
            if (i == 0) return; var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(end + 200) }; t.Tick += delegate { t.Stop(); edSettling = false; }; t.Start();
        }
        void BuildEditor()
        {
            var v = Cur;
            F<TextBlock>("EdName").Text = v.Name;
            
            F<Button>("EdReset").IsEnabled = !v.Custom; F<Button>("EdDelete").IsEnabled = v.Custom;
            var host = F<StackPanel>("EdSliders"); string sig = v.Id + string.Join(",", v.P);
            if (edId == sig) return; edId = sig;
            host.Children.Clear(); string grp = null;
            for (int i = 0; i < Prm.Count; i++)
            {
                int k = i; var d = Prm.Defs[i];
                if (d.Group != grp) { grp = d.Group; host.Children.Add(new TextBlock { Style = S("H2"), Text = L.T(grp) }); }
                var row = new Grid(); var val = new TextBlock { Text = Fmt(i, v.P[i]), HorizontalAlignment = HorizontalAlignment.Right, Foreground = B("Dim"), FontSize = 12.5 };
                row.Children.Add(new TextBlock { Text = L.T(d.Name), FontSize = 12.5 }); row.Children.Add(val); host.Children.Add(row);
                var sl = new Slider { Minimum = d.Min, Maximum = d.Max, Value = v.P[i], SmallChange = d.Unit == "mode" ? 1 : (d.Max - d.Min) / 100, LargeChange = (d.Max - d.Min) / 10 };
                if (d.Unit == "mode") { sl.TickFrequency = 1; sl.IsSnapToTickEnabled = true; }
                sl.ValueChanged += delegate(object o, RoutedPropertyChangedEventArgs<double> e)
                {
                    if (edSettling) { val.Text = Fmt(k, e.NewValue); return; } // the swing on arrival only moves the picture
                    v.P[k] = e.NewValue; val.Text = Fmt(k, e.NewValue); edId = v.Id + string.Join(",", v.P);
                    if (!v.Custom) { st.Tweaks.RemoveAll(x => x.Id == v.Id); st.Tweaks.Add(new Voice { Id = v.Id, P = (double[])v.P.Clone() }); }
                    QueueVoice(); Dirty();
            };
                host.Children.Add(sl);
            }
        }
        bool voiceQueued;
        void QueueVoice() // many slider events, one rebuild
        {
            if (voiceQueued) return; voiceQueued = true;
            w.Dispatcher.BeginInvoke(new Action(delegate { voiceQueued = false; SendVoice(); }), DispatcherPriority.Background);
        }
    }
}
