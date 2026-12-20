using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace JesseMode
{
    // A One Sound project on disk: its sounds (copied into the project's folder, so moving the original file does not break it),
    // their voice and music parts once split, and every setting and tool of every sound.
    [DataContract] class MixProjFile
    {
        [DataMember] public string Name; [DataMember] public DateTime Created, Saved; [DataMember] public double A, B = 1;
        [DataMember] public List<MixProjTrack> Tracks = new List<MixProjTrack>();
    }
    [DataContract] class MixProjTrack
    {
        [DataMember] public string Name, File, VoiceFile, MusicFile, Effect, Lane; [DataMember] public double[] EffectP;
        [DataMember] public double Vol = 1, Pitch, Speed = 1, Bass, Treble, Echo, Reverb, FadeIn, FadeOut, Offset;
        [DataMember] public bool Mute, MuteVoice, MuteMusic, Separated, Reverse, Normalize;
    }

    // The side panel of One Sound: projects (new, open, rename, delete) and the sound files used lately.
    // The open project saves itself a moment after every change.
    partial class MainUi
    {
        static string ProjDir { get { return Path.Combine(Settings.Dir, "projects"); } }
        static string RecentPath { get { return Path.Combine(ProjDir, "recent.json"); } }
        const int RecentMax = 15;
        string projId, projName, projSig; DateTime projCreated; bool projLoading;
        readonly System.Windows.Threading.DispatcherTimer projSave = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        StackPanel projList, recentList;

        // ---------- the panel ----------
        FrameworkElement MixSide()
        {
            projSave.Tick += delegate { projSave.Stop(); ProjSaveNow(); };
            var body = new StackPanel();
            var head = new Grid(); head.ColumnDefinitions.Add(new ColumnDefinition()); head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock { Text = L.T("المشاريع"), FontSize = 16, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            var add = MixRound("", L.T("مشروع جديد"), 36, 13); Grid.SetColumn(add, 1); add.Click += delegate { ProjNew(); }; head.Children.Add(add);
            body.Children.Add(head);
            projList = new StackPanel { Margin = new Thickness(0, 8, 0, 0) }; body.Children.Add(projList);
            body.Children.Add(new Border { Height = 1, Background = B("Line"), Margin = new Thickness(-16, 14, -16, 12) });
            body.Children.Add(new TextBlock { Text = L.T("الملفات الأخيرة"), FontSize = 16, FontWeight = FontWeights.Bold });
            recentList = new StackPanel { Margin = new Thickness(0, 8, 0, 0) }; body.Children.Add(recentList);
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body, Padding = new Thickness(0, 0, 4, 0) };
            var box = new Border { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 14, 12, 14), Child = sv,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = 0.14 } };
            // under the files: the tools
            var side = new Grid(); side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 160 }); side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            side.Children.Add(box); var tools = MixToolsBar(); tools.Margin = new Thickness(0, 14, 0, 0); Grid.SetRow(tools, 1); side.Children.Add(tools);
            projName = ProjNextName(); ProjFill(); RecentFill(); return side;
        }

        // One row of the list: a name and a line under it; the whole row is a button, with small buttons at its end
        Button SideRow(string title, string sub, bool on, string tip, Action click, params Button[] tools)
        {
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = on ? B("RedHi") : B("Text") });
            if (!string.IsNullOrEmpty(sub)) words.Children.Add(new TextBlock { Text = sub, Style = S("Sub"), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis });
            g.Children.Add(words);
            var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 }; Grid.SetColumn(acts, 1); g.Children.Add(acts);
            foreach (var t in tools) { t.Margin = new Thickness(2, 0, 0, 0); acts.Children.Add(t); }
            var face = new Border { Background = on ? B("RedDark") : Brushes.Transparent, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 7, 6, 7), Child = g };
            var b = new Button { Style = S("Bare"), Content = face, Cursor = Cursors.Hand, ToolTip = tip, Margin = new Thickness(0, 0, 0, 2), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            System.Windows.Automation.AutomationProperties.SetName(b, title);
            b.MouseEnter += delegate { if (!on) face.Background = B("Card"); acts.Opacity = 1; }; b.MouseLeave += delegate { if (!on) face.Background = Brushes.Transparent; acts.Opacity = 0; };
            b.GotKeyboardFocus += delegate { acts.Opacity = 1; };
            b.Click += delegate(object o, RoutedEventArgs e) { if (e.OriginalSource is Button && e.OriginalSource != b) return; click(); };
            return b;
        }
        Button SideTool(string glyph, string tip, Action a)
        {
            var t = MixRound(glyph, tip, 28, 11); t.Click += delegate(object o, RoutedEventArgs e) { e.Handled = true; a(); }; return t;
        }

        // ---------- projects ----------
        static List<KeyValuePair<string, MixProjFile>> ProjAll()
        {
            var l = new List<KeyValuePair<string, MixProjFile>>();
            try
            {
                if (!Directory.Exists(ProjDir)) return l;
                foreach (var d in Directory.GetDirectories(ProjDir))
                {
                    var f = ProjRead(Path.Combine(d, "project.json")); if (f != null) l.Add(new KeyValuePair<string, MixProjFile>(Path.GetFileName(d), f));
                }
            }
            catch (Exception e) { Program.Log(e); }
            return l.OrderByDescending(x => x.Value.Saved).ToList();
        }
        static MixProjFile ProjRead(string path)
        {
            try { if (!File.Exists(path)) return null; using (var s = File.OpenRead(path)) return (MixProjFile)new DataContractJsonSerializer(typeof(MixProjFile)).ReadObject(s); }
            catch (Exception e) { Program.Log(e); return null; }
        }
        void ProjFill()
        {
            if (projList == null) return; projList.Children.Clear();
            var all = ProjAll();
            if (projId == null) projList.Children.Add(SideRow(projName ?? L.T("مشروع جديد"), L.T("يُحفظ عندما تضيف صوتًا"), true, L.T("المشروع المفتوح الآن"), delegate { }));
            foreach (var kv in all)
            {
                string id = kv.Key; var f = kv.Value; bool on = id == projId;
                string sub = string.Format(L.T("{0} أصوات"), f.Tracks.Count) + " · " + f.Saved.ToLocalTime().ToString("yyyy/MM/dd  HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                projList.Children.Add(SideRow(f.Name, sub, on, on ? L.T("المشروع المفتوح الآن") : L.T("افتح هذا المشروع"), delegate { ProjOpen(id); },
                    SideTool("", L.T("إعادة التسمية"), delegate { ProjRename(id, f.Name); }),
                    SideTool("", L.T("حذف"), delegate { ProjDelete(id, f.Name); })));
            }
        }
        // Something changed: the open project saves itself a moment later (an empty new project is not saved)
        void ProjDirty() { if (projLoading) return; projSave.Stop(); projSave.Start(); MixUndoSoon(); }
        void ProjSaveNow()
        {
            if (projLoading || mixTracks.Count == 0 && projId == null) return;
            string sig = MixSig(); if (projId != null && sig == projSig) return; // nothing changed: its saved time stays
            try
            {
                if (projId == null)
                {
                    projId = "p" + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + Guid.NewGuid().ToString("N").Substring(0, 4); projCreated = DateTime.UtcNow;
                    if (string.IsNullOrEmpty(projName)) projName = ProjNextName();
                }
                string dir = Path.Combine(ProjDir, projId); Directory.CreateDirectory(dir);
                var f = new MixProjFile { Name = projName, Created = projCreated, Saved = DateTime.UtcNow, A = mixA, B = mixB };
                var laneIds = new Dictionary<object, string>();
                foreach (var t in mixTracks)
                {
                    string lane; if (!laneIds.TryGetValue(t.LaneKey, out lane)) laneIds[t.LaneKey] = lane = "l" + laneIds.Count;
                    // a piece cut from a sound has no file of its own: it is kept as a WAV, its voice and music too
                    if (t.File == null && t.SrcPath == null && t.Src != null) { t.File = "c" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".wav"; MixWav(Path.Combine(dir, t.File), t.Src, 24); }
                    if (t.VoiceRaw == null && t.VoiceFile == null && t.SrcVoice != null && t.SrcMusic != null)
                    {
                        t.VoiceFile = "v" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".wav"; MixWav(Path.Combine(dir, t.VoiceFile), t.SrcVoice, 24);
                        t.MusicFile = "m" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".wav"; MixWav(Path.Combine(dir, t.MusicFile), t.SrcMusic, 24);
                    }
                    // the sound itself, once, into the project's folder
                    if (t.File == null && t.SrcPath != null && File.Exists(t.SrcPath)) { t.File = "s" + Guid.NewGuid().ToString("N").Substring(0, 8) + Path.GetExtension(t.SrcPath).ToLowerInvariant(); File.Copy(t.SrcPath, Path.Combine(dir, t.File), true); }
                    if (t.File == null) continue; // nothing on disk to keep it from
                    if (t.VoiceRaw != null && t.VoiceFile == null) { t.VoiceFile = "v" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mp3"; File.WriteAllBytes(Path.Combine(dir, t.VoiceFile), t.VoiceRaw); }
                    if (t.MusicRaw != null && t.MusicFile == null) { t.MusicFile = "m" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mp3"; File.WriteAllBytes(Path.Combine(dir, t.MusicFile), t.MusicRaw); }
                    var e = t.Edit;
                    f.Tracks.Add(new MixProjTrack { Name = t.Name, Lane = lane, File = t.File, VoiceFile = t.VoiceFile, MusicFile = t.MusicFile, Vol = t.Vol, Mute = t.Mute, MuteVoice = t.MuteVoice, MuteMusic = t.MuteMusic, Separated = t.Separated,
                        Effect = e.Effect, EffectP = e.EffectP, Pitch = e.Pitch, Speed = e.Speed, Bass = e.Bass, Treble = e.Treble, Echo = e.Echo, Reverb = e.Reverb, FadeIn = e.FadeIn, FadeOut = e.FadeOut, Offset = e.Offset, Reverse = e.Reverse, Normalize = e.Normalize });
                }
                string tmp = Path.Combine(dir, "project.json.tmp"), to = Path.Combine(dir, "project.json");
                using (var s = File.Create(tmp)) new DataContractJsonSerializer(typeof(MixProjFile)).WriteObject(s, f);
                if (File.Exists(to)) File.Delete(to); File.Move(tmp, to);
                // a file the project no longer uses goes
                var used = new HashSet<string>(f.Tracks.SelectMany(x => new[] { x.File, x.VoiceFile, x.MusicFile }).Where(x => x != null), StringComparer.OrdinalIgnoreCase);
                foreach (var p in Directory.GetFiles(dir)) { string n = Path.GetFileName(p); if (n != "project.json" && !used.Contains(n)) try { File.Delete(p); } catch (IOException) { } }
            }
            catch (Exception e) { Program.Log(e); ShowToast(L.T("تعذّر حفظ المشروع.")); sig = null; }
            projSig = sig; ProjFill();
        }
        // "Save project": it saves itself too, the button is for being sure
        void ProjSaveClick()
        {
            if (mixTracks.Count == 0) { ShowToast(L.T("لا يوجد صوت لحفظه. أضف صوتًا أولًا.")); return; }
            projSave.Stop(); ProjSaveNow(); if (projSig != null) ShowToast(L.T("حُفظ المشروع: ") + projName);
        }
        string ProjNextName()
        {
            var names = new HashSet<string>(ProjAll().Select(x => x.Value.Name)); int n = 1;
            while (names.Contains(L.T("مشروع") + " " + n)) n++; return L.T("مشروع") + " " + n;
        }
        // Empties the page for a new project; the open one is saved first
        void ProjNew()
        {
            if (projLoading) return; projSave.Stop(); ProjSaveNow(); MixStop();
            projId = null; projName = ProjNextName(); mixTracks.Clear(); mixDiscs.Clear(); mixSlots = MixStart; mixA = 0; mixB = 1; mixLen = 0; MixHead(0); MixTrimMode(false);
            MixDraw(); ProjFill(); MixUndoReset();
        }
        void ProjOpen(string id)
        {
            if (projLoading || id == projId) return; projSave.Stop(); ProjSaveNow(); MixStop();
            string dir = Path.Combine(ProjDir, id); var f = ProjRead(Path.Combine(dir, "project.json"));
            if (f == null) { ShowToast(L.T("تعذّر فتح هذا المشروع.")); ProjFill(); return; }
            projLoading = true; ShowToast(L.T("جارٍ فتح المشروع…"));
            Task.Factory.StartNew(delegate
            {
                var list = new List<MixTrack>(); int lost = 0; var lanes = new Dictionary<string, object>();
                foreach (var p in f.Tracks)
                {
                    try
                    {
                        var d = Decoder.Load(Path.Combine(dir, p.File), 0); if (d == null || d.Length < 2) { lost++; continue; }
                        var e = new MixEdit { Effect = p.Effect, EffectP = p.EffectP == null ? null : Prm.Sanitize(p.EffectP), Pitch = p.Pitch, Speed = p.Speed <= 0 ? 1 : p.Speed, Bass = p.Bass, Treble = p.Treble, Echo = p.Echo, Reverb = p.Reverb, FadeIn = p.FadeIn, FadeOut = p.FadeOut, Offset = p.Offset, Reverse = p.Reverse, Normalize = p.Normalize };
                        var t = new MixTrack { Name = p.Name, Src = d, File = p.File, Vol = p.Vol, Mute = p.Mute, MuteVoice = p.MuteVoice, MuteMusic = p.MuteMusic, Edit = e };
                        if (p.VoiceFile != null && p.MusicFile != null && File.Exists(Path.Combine(dir, p.VoiceFile)) && File.Exists(Path.Combine(dir, p.MusicFile)))
                        {
                            t.VoiceFile = p.VoiceFile; t.MusicFile = p.MusicFile; t.Separated = p.Separated;
                            if (p.VoiceFile.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) { t.SrcVoice = MixFit(Decoder.Load(Path.Combine(dir, p.VoiceFile)), d.Length); t.SrcMusic = MixFit(Decoder.Load(Path.Combine(dir, p.MusicFile)), d.Length); }
                            else { t.VoiceRaw = File.ReadAllBytes(Path.Combine(dir, p.VoiceFile)); t.MusicRaw = File.ReadAllBytes(Path.Combine(dir, p.MusicFile)); t.SrcVoice = MixPart(t.VoiceRaw, d.Length); t.SrcMusic = MixPart(t.MusicRaw, d.Length); }
                        }
                        t.Data = MixFx.Apply(d, e, true); t.Peaks = MixTrack.PeaksOf(t.Data);
                        if (t.SrcVoice != null) { t.Voice = MixFx.Apply(t.SrcVoice, e, true); t.Music = MixFx.Apply(t.SrcMusic, e, false); t.VoicePeaks = MixTrack.PeaksOf(t.Voice); t.MusicPeaks = MixTrack.PeaksOf(t.Music); }
                        if (p.Lane != null) { object k; if (lanes.TryGetValue(p.Lane, out k)) t.Lane = k; else lanes[p.Lane] = t; } // the first piece is the lane's key
                        list.Add(t);
                    }
                    catch (Exception x) { Program.Log(x); lost++; }
                }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    projId = id; projName = f.Name; projCreated = f.Created; // still loading: drawing it is not a change
                    mixTracks.Clear(); mixDiscs.Clear(); mixTracks.AddRange(list); mixSlots = Math.Max(MixStart, MixLaneCount);
                    mixLen = MixSeconds; mixA = f.A; mixB = f.B <= f.A ? 1 : f.B; MixHead(mixA); MixTrimMode(false);
                    MixDraw(); foreach (var mw in mixWaves) { mw.A = mixA; mw.B = mixB; } MixTimeText(); ProjFill();
                    projLoading = false; projSave.Stop(); MixUndoReset(); projSig = MixSig();
                    ShowToast(lost > 0 ? string.Format(L.T("فُتح المشروع، لكن تعذّر فتح {0} من أصواته."), lost) : L.T("تم فتح المشروع: ") + f.Name);
                }));
            });
        }
        void ProjRename(string id, string old)
        {
            Ask(L.T("إعادة التسمية"), L.T("اسم المشروع"), old, delegate(string n)
            {
                n = (n ?? "").Trim(); if (n == "") return; if (n.Length > 60) n = n.Substring(0, 60);
                if (id == projId) { projName = n; ProjSaveNow(); return; }
                string path = Path.Combine(ProjDir, id, "project.json"); var f = ProjRead(path); if (f == null) return;
                f.Name = n; try { using (var s = File.Create(path)) new DataContractJsonSerializer(typeof(MixProjFile)).WriteObject(s, f); } catch (Exception e) { Program.Log(e); }
                ProjFill();
            });
        }
        // Deleting a project moves its folder to the Recycle Bin, so it can still be brought back from there
        void ProjDelete(string id, string name)
        {
            Confirm(L.T("حذف المشروع «") + name + L.T("»؟ يذهب إلى سلة المحذوفات."), delegate
            {
                if (id == projId) { projSave.Stop(); projId = null; ProjNew(); }
                try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(Path.Combine(ProjDir, id), Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); }
                catch (Exception e) { Program.Log(e); ShowToast(L.T("تعذّر حذف المشروع.")); }
                ProjFill();
            });
        }
        // A part back from the server, made the same length as its sound
        // A part read back the same length as its sound
        static float[] MixFit(float[] d, int len) { if (d == null) throw new InvalidDataException("empty part"); if (d.Length == len) return d; var o = new float[len]; Array.Copy(d, o, Math.Min(len, d.Length)); return o; }
        static float[] MixPart(byte[] mp3, int len)
        {
            string p = Path.Combine(Path.GetTempPath(), "jesse-part-" + Guid.NewGuid().ToString("N") + ".mp3");
            try
            {
                File.WriteAllBytes(p, mp3); var d = Decoder.Load(p);
                if (d == null || d.Length < 2) throw new InvalidDataException("empty part");
                var o = new float[len]; Array.Copy(d, o, Math.Min(len, d.Length)); return o;
            }
            finally { try { File.Delete(p); } catch { } }
        }

        // ---------- the files used lately ----------
        List<string> RecentRead()
        {
            try { if (File.Exists(RecentPath)) using (var s = File.OpenRead(RecentPath)) return ((List<string>)new DataContractJsonSerializer(typeof(List<string>)).ReadObject(s)) ?? new List<string>(); }
            catch (Exception e) { Program.Log(e); }
            return new List<string>();
        }
        void RecentAdd(string path)
        {
            var l = RecentRead(); l.RemoveAll(x => string.Equals(x, path, StringComparison.OrdinalIgnoreCase)); l.Insert(0, path); if (l.Count > RecentMax) l.RemoveRange(RecentMax, l.Count - RecentMax);
            RecentWrite(l); RecentFill();
        }
        void RecentWrite(List<string> l)
        {
            try { Directory.CreateDirectory(ProjDir); using (var s = File.Create(RecentPath)) new DataContractJsonSerializer(typeof(List<string>)).WriteObject(s, l); } catch (Exception e) { Program.Log(e); }
        }
        void RecentFill()
        {
            if (recentList == null) return; recentList.Children.Clear(); var l = RecentRead();
            if (l.Count == 0) { recentList.Children.Add(new TextBlock { Style = S("Sub"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Text = L.T("تظهر هنا ملفات الصوت التي تضيفها، لتضيفها مرة أخرى بضغطة.") }); return; }
            foreach (var p in l)
            {
                string path = p; bool there = File.Exists(path);
                var row = SideRow(Path.GetFileNameWithoutExtension(path), there ? Path.GetFileName(Path.GetDirectoryName(path)) : L.T("الملف غير موجود"), false, there ? L.T("أضفه إلى المشروع") + "\n" + path : path,
                    delegate { if (!File.Exists(path)) { ShowToast(L.T("الملف غير موجود.")); RecentFill(); return; } MixFromPaths(new[] { path }); },
                    SideTool("", L.T("إزالة من القائمة"), delegate { var x = RecentRead(); x.RemoveAll(y => string.Equals(y, path, StringComparison.OrdinalIgnoreCase)); RecentWrite(x); RecentFill(); }));
                if (!there) row.Opacity = 0.5;
                recentList.Children.Add(row);
            }
        }
    }
}
