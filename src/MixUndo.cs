using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace JesseMode
{
    // One Sound remembers how the page was before each change, so Ctrl+Z (fixed, not changeable) steps back:
    // sounds added or deleted, the tools, volume, mute, voice and music apart, and the trim.
    // A slider being dragged counts as one change: the page is written down a moment after it stops changing.
    class MixSnap
    {
        public class Item { public MixTrack T; public object Lane; public MixEdit Edit; public double Vol; public bool Mute, MuteVoice, MuteMusic, Separated; }
        public List<Item> Items = new List<Item>(); public double A, B; public string Sig;
    }

    partial class MainUi
    {
        readonly List<MixSnap> mixUndo = new List<MixSnap>(), mixRedo = new List<MixSnap>(); MixSnap mixNow; bool mixExitOk;
        readonly System.Windows.Threading.DispatcherTimer mixUndoT = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        const int MixUndoMax = 60;

        void MixUndoHook()
        {
            mixUndoT.Tick += delegate { mixUndoT.Stop(); MixRecord(); };
            mixNow = MixTake(); mixSavedSig = mixNow.Sig;
            // the main shortcuts of an editor, fixed: undo, redo, cut, copy, paste, and Delete for the chosen piece
            w.PreviewKeyDown += delegate(object o, KeyEventArgs k)
            {
                if (!F<Grid>("PgMix").IsVisible || Keyboard.FocusedElement is TextBox || F<Grid>("Overlay").Visibility == Visibility.Visible) return; // a text box keeps its own
                var mods = Keyboard.Modifiers; Key key = k.Key == Key.System ? k.SystemKey : k.Key;
                if (mods == ModifierKeys.Control && key == Key.Z) MixUndoNow();
                else if (mods == ModifierKeys.Control && key == Key.Y || mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z) MixRedoNow();
                else if (mods == ModifierKeys.Control && key == Key.X) MixCopy(true);
                else if (mods == ModifierKeys.Control && key == Key.C) MixCopy(false);
                else if (mods == ModifierKeys.Control && key == Key.V) MixPaste();
                else if (mods == ModifierKeys.Control && key == Key.A) MixPickAll();
                else if (mods == ModifierKeys.None && key == Key.Delete && mixToolOn != null) MixDelete(mixToolOn);
                else if (mods == ModifierKeys.None && key == Key.Escape && mixMode != null) MixModeEnd(false);
                else return;
                k.Handled = true;
            };
        }
        // after every change (ProjDirty): write the page down once it is quiet
        void MixUndoSoon() { mixUndoT.Stop(); mixUndoT.Start(); }
        void MixRecord()
        {
            if (mixTracks.Any(t => t.Working || t.Splitting)) { MixUndoSoon(); return; } // a sound is being made again: wait for it
            var now = MixTake(); if (mixNow != null && now.Sig == mixNow.Sig) return;
            if (mixNow != null) { mixUndo.Add(mixNow); if (mixUndo.Count > MixUndoMax) mixUndo.RemoveAt(0); }
            mixNow = now; mixRedo.Clear(); MixUndoFace();
        }
        // a project opened or a new one: nothing to step back to, and nothing unsaved
        void MixUndoReset() { mixUndoT.Stop(); mixUndo.Clear(); mixRedo.Clear(); mixNow = MixTake(); mixSavedSig = mixNow.Sig; MixUndoFace(); }
        void MixUndoFace() { if (mixUndoBtn == null) return; mixUndoBtn.IsEnabled = mixUndo.Count > 0; mixRedoBtn.IsEnabled = mixRedo.Count > 0; }

        MixSnap MixTake()
        {
            var s = new MixSnap { A = mixA, B = mixB };
            foreach (var t in mixTracks) s.Items.Add(new MixSnap.Item { T = t, Lane = t.Lane, Edit = t.Edit.Copy(), Vol = t.Vol, Mute = t.Mute, MuteVoice = t.MuteVoice, MuteMusic = t.MuteMusic, Separated = t.Separated });
            s.Sig = MixSig(s); return s;
        }
        string MixSig() { return MixTake().Sig; }
        static string MixSig(MixSnap s)
        {
            var b = new StringBuilder(); var c = CultureInfo.InvariantCulture;
            b.Append(s.A.ToString("R", c)).Append('|').Append(s.B.ToString("R", c));
            foreach (var i in s.Items)
            {
                var e = i.Edit;
                b.Append(';').Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(i.T)).Append('/').Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(i.Lane ?? i.T)).Append(',').Append(i.Vol.ToString("R", c)).Append(i.Mute ? 'm' : '-').Append(i.MuteVoice ? 'v' : '-').Append(i.MuteMusic ? 'u' : '-').Append(i.Separated ? 's' : '-')
                 .Append(e.Effect ?? "").Append(',').Append(string.Join(",", new[] { e.Pitch, e.Speed, e.Bass, e.Treble, e.Echo, e.Reverb, e.FadeIn, e.FadeOut, e.Offset }.Select(x => x.ToString("R", c))))
                 .Append(e.Reverse ? 'r' : '-').Append(e.Normalize ? 'n' : '-');
            }
            return b.ToString();
        }

        void MixUndoNow()
        {
            if (mixTracks.Any(t => t.Working || t.Splitting)) { ShowToast(L.T("انتظر حتى ينتهي تطبيق التعديلات.")); return; }
            mixUndoT.Stop(); MixRecord(); // a change still waiting to be written down counts too
            if (mixUndo.Count == 0) { ShowToast(L.T("لا يوجد ما تتراجع عنه.")); return; }
            var s = mixUndo[mixUndo.Count - 1]; mixUndo.RemoveAt(mixUndo.Count - 1); if (mixNow != null) mixRedo.Add(mixNow);
            MixRestore(s); ShowToast(L.T("تم التراجع"));
        }
        void MixRedoNow()
        {
            if (mixTracks.Any(t => t.Working || t.Splitting)) { ShowToast(L.T("انتظر حتى ينتهي تطبيق التعديلات.")); return; }
            mixUndoT.Stop(); if (mixRedo.Count == 0) { ShowToast(L.T("لا يوجد ما تعيده.")); return; }
            var s = mixRedo[mixRedo.Count - 1]; mixRedo.RemoveAt(mixRedo.Count - 1); if (mixNow != null) mixUndo.Add(mixNow);
            MixRestore(s); ShowToast(L.T("تمت الإعادة"));
        }
        void MixRestore(MixSnap s)
        {
            MixModeEnd(false); MixStop(); mixTracks.Clear();
            foreach (var i in s.Items)
            {
                var t = i.T; mixTracks.Add(t); t.Lane = i.Lane;
                t.Vol = i.Vol; t.Mute = i.Mute; t.MuteVoice = i.MuteVoice; t.MuteMusic = i.MuteMusic; t.Separated = i.Separated && t.SrcVoice != null;
            }
            foreach (var k in mixDiscs.Keys.Where(x => !mixTracks.Contains(x)).ToList()) mixDiscs.Remove(k);
            if (mixToolOn != null && !mixTracks.Contains(mixToolOn)) mixToolOn = null; mixSlots = Math.Max(MixStart, MixLaneCount); mixA = s.A; mixB = s.B; mixNow = s;
            MixDraw(); foreach (var mw in mixWaves) { mw.A = mixA; mw.B = mixB; mw.InvalidateVisual(); } MixHead(mixAt < mixA || mixAt > mixB ? mixA : mixAt); MixTrimFace();
            // a sound whose tools changed is made again from its original (only its start moved: nothing to make)
            foreach (var i in s.Items) { var t = i.T; if (MixSameExceptOffset(t.Edit, i.Edit)) { if (t.Edit.Offset != i.Edit.Offset) { t.Edit = i.Edit.Copy(); MixDraw(); } } else MixApply(t, i.Edit.Copy(), null); }
            MixUndoFace();
        }

        // ---------- leaving with a sound that was not saved ----------
        bool MixUnsaved() { return mixTracks.Count > 0 && MixSig() != mixSavedSig; }
        // Before the app really closes (not when it goes to the tray): Cancel stays, Save saves then closes, Don't save closes
        bool MixAskExit()
        {
            if (mixExitOk || !Pro.On || !MixUnsaved()) return false; // without Pro there is no file to make: the project is kept (see Shutdown)
            ShowWindow(); F<RadioButton>("NavMix").IsChecked = true;
            var p = OpenOverlay(L.T("هل أنت متأكد من الخروج دون الحفظ؟")); p.Width = 470;
            p.Children.Add(Note(L.T("لم تحفظ الصوت الذي عملته في «صوت واحد». إذا خرجت الآن لن يُحفظ في ملف، ويبقى المشروع في قائمة المشاريع."), S("Sub")));
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var save = new Button { Style = S("Primary"), Content = L.T("حفظ"), MinWidth = 100 }; save.Click += delegate { CloseOverlay(); MixSave(delegate { mixExitOk = true; Shutdown(); }); };
            var no = new Button { Content = L.T("عدم الحفظ"), MinWidth = 100, Margin = new Thickness(10, 0, 0, 0) }; no.Click += delegate { CloseOverlay(); mixExitOk = true; Shutdown(); };
            var cancel = new Button { Content = L.T("إلغاء"), MinWidth = 90, Margin = new Thickness(10, 0, 0, 0) }; cancel.Click += delegate { CloseOverlay(); };
            row.Children.Add(save); row.Children.Add(no); row.Children.Add(cancel); p.Children.Add(row);
            overlayLoose = true; save.Focus(); return true;
        }
    }
}
