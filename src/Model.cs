using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;

namespace JesseMode
{
    public class Voice { public string Id, Name, Icon, Cat, Img; public bool Custom; public double[] P; }
    public class Sound
    {
        public string Id, Name, Icon, File, Img; public double Vol = 100; public bool Hidden;
        public string From; // the community library sound it was added from
        public double TrimA, TrimB; // the part that plays, in seconds; TrimB 0 = to the end
        // The trimmed part of a decoded sound (48 kHz stereo), with short fades so the cut does not click
        public static float[] Clip(float[] d, double a, double b)
        {
            int frames = d.Length / 2, ia = (int)Math.Max(0, Math.Min(frames, a * 48000)), ib = b <= 0 ? frames : (int)Math.Max(0, Math.Min(frames, b * 48000));
            if (ib - ia < 480) { ia = 0; ib = frames; } // nothing sensible left: the whole sound
            if (ia == 0 && ib == frames) return d;
            var o = new float[(ib - ia) * 2]; Array.Copy(d, ia * 2, o, 0, o.Length); int n = o.Length / 2, f = Math.Min(240, n / 4);
            for (int i = 0; i < f; i++) { float g = i / (float)f; if (ia > 0) { o[2 * i] *= g; o[2 * i + 1] *= g; } if (ib < frames) { o[2 * (n - 1 - i)] *= g; o[2 * (n - 1 - i) + 1] *= g; } }
            return o;
        }
    }
    public class Hotkey { public string Action; public int Mods, Vk; } // Vk = 0: the modifiers alone (Ctrl + Alt)

    // Ctrl + Alt with no other key: Windows cannot register it, so the keys are watched.
    // Step says true once, when the shortcut should run: on release, or for a held one (the wheel) after a short hold.
    sealed class Chord
    {
        long since = -1; bool spoiled, done;
        public bool Step(bool held, bool other, bool holdKind, long ms)
        {
            if (!held) { bool fire = !holdKind && since >= 0 && !spoiled; since = -1; spoiled = done = false; return fire; }
            if (since < 0) since = ms;
            if (other) spoiled = true; // Ctrl + Alt + something is another shortcut
            if (!holdKind || spoiled || done || ms - since < 200) return false;
            done = true; return true;
        }
    }

    public class AppChannel { public string Exe, Ch; }
    public class Channel { public string Id, Dev = ""; public double Vol = 100; public bool Mute, Free; public List<string> Prio; } // Free: unlinked, MASTER leaves it where it is. Prio: its speakers in the order the user prefers ("" = Windows default)

    // The aiming mark
    // one of the four lines of the + and T shapes, when it was changed on its own
    public class CrossArm { public bool Off; public double Length, Thick, Gap; }

    public class CrossSet
    {
        public bool On, DotOn, InGame = true; public string Style = "cross", Color = "#00FF66"; public double Length = 8, Thick = 2, Gap = 4, Dot = 2, Opacity = 100, X, Y, Turn; public int Outline = 1;
        public CrossArm Up, Down, Right, Left; // null: that line follows Length, Thick and Gap
        // side: 1 up, 2 down, 3 right, 4 left. make: give the line its own sizes, starting from the shared ones
        public CrossArm Arm(int side, bool make)
        {
            var a = side == 1 ? Up : side == 2 ? Down : side == 3 ? Right : side == 4 ? Left : null;
            if (a == null && make && side >= 1 && side <= 4) { a = new CrossArm { Length = Length, Thick = Thick, Gap = Gap }; SetArm(side, a); }
            return a;
        }
        public void SetArm(int side, CrossArm a) { if (side == 1) Up = a; else if (side == 2) Down = a; else if (side == 3) Right = a; else if (side == 4) Left = a; }
        static double C(double v, double a, double b, double d) { return double.IsNaN(v) ? d : Math.Max(a, Math.Min(b, v)); }
        public void Fix()
        {
            if (!new[] { "cross", "dot", "t", "x", "circle" }.Contains(Style)) Style = "cross"; if (Color == null || !System.Text.RegularExpressions.Regex.IsMatch(Color, "^#[0-9a-fA-F]{6}$")) Color = "#00FF66";
            Length = C(Length, 0, 80, 8); Thick = C(Thick, 1, 20, 2); Gap = C(Gap, 0, 50, 4); Dot = C(Dot, 1, 40, 2); Opacity = C(Opacity, 10, 100, 100); X = C(X, -200, 200, 0); Y = C(Y, -200, 200, 0); Outline = Math.Max(0, Math.Min(6, Outline)); Turn = C(Turn, 0, 360, 0);
            for (int i = 1; i <= 4; i++) { var a = Arm(i, false); if (a != null) { a.Length = C(a.Length, 0, 80, Length); a.Thick = C(a.Thick, 1, 20, Thick); a.Gap = C(a.Gap, 0, 50, Gap); } }
        }
        public void Take(CrossSet o) { On = o.On; DotOn = o.DotOn; InGame = o.InGame; Style = o.Style; Color = o.Color; Length = o.Length; Thick = o.Thick; Gap = o.Gap; Dot = o.Dot; Opacity = o.Opacity; X = o.X; Y = o.Y; Outline = o.Outline; Turn = o.Turn; for (int i = 1; i <= 4; i++) { var a = o.Arm(i, false); SetArm(i, a == null ? null : new CrossArm { Off = a.Off, Length = a.Length, Thick = a.Thick, Gap = a.Gap }); } }
    }

    public class Settings
    {
        public bool WantVirtualMic, FirstRunDone, MicOffered, HearMyself, HearSounds = true, SendSounds = true, StartWithWindows, CloseToTray = true, VoiceOn = true, SoftDraw; public int DelaySec = 3; // a right click on a reaction plays it after this many seconds
        public string Agreed = ""; // the version of the policies agreed to on this computer (Policy.Version)
        public string MicId = "", OutId = "", MonId = "", CurrentVoice = "deep";
        public bool AutoGain = true, WinMicFx, Eco = true; /* Eco: spend nothing on a voice nobody hears */ public string HeadphoneId = ""; // HeadphoneId: device the user said is a headset. WinMicFx: let Windows process the mic (off = raw sound, also for older settings)
        public double Strength = 100, MicGain = 100, MonVol = 100, SoundVol = 80, Gate = 15;
        public List<Voice> CustomVoices = new List<Voice>();
        public List<GameRec> Games = new List<GameRec>(); public List<string> NotGames = new List<string>(); public bool MomAnyGame; // NotGames: programs the user removed from the list, never counted as games again // MomAnyGame: record moments outside games too (off by default: moments follow the games that are switched on)
        public List<Voice> Tweaks = new List<Voice>();   // edits to built-in voices
        public List<Sound> UserSounds = new List<Sound>();
        public List<Sound> SoundTweaks = new List<Sound>(); // volume and name of built-in sounds
        public List<string> SoundOrder; // the order of the reactions the user chose (null = default)
        public List<Hotkey> Hotkeys = DefaultHotkeys();
        public string Nick; // the name the user chose for himself; empty = the name from the account
        public string Theme; // "light" (also when missing), "dark" or "system"
        public bool RecApp; public string RecExe, RecTitle; // record one program instead of the whole screen
        public bool CamOn, CamAlone; public string CamId; public double CamX, CamY, CamS; // the webcam: alone, or a small picture at CamX, CamY (fractions), CamS wide
        public bool NoNowPlaying; // the song window at the top of the screen; false = on
        public bool NoiseOn; public double NoiseVol = 30; public List<string> MixOrder; // white noise in the headphones; the order of the mixer columns (no longer changeable)
        public List<string> OutPrio = new List<string>(), MicPrio = new List<string>(); // the speakers and microphones the user prefers, first = best
        public bool StarterSounds = true; // a new install has only the starter reactions of the built-in ones (older settings files lack this: they keep all)
        public bool SoundSolo; public List<string> HiddenSounds = new List<string>(); // one reaction at a time; built-in reactions the user deleted
        public string NpPos = "center"; // where the song (AUX) window appears: right, center or left
        public string Lang = "en", VoiceCat = "الكل", SettingsTab = "General"; public bool ClickSound = true, Muted, Maximized, MicLinked; /* the mic follows MASTER only when the user links it */ public double ClickVol = 60, MicVol = 100, ChatMix, WinW, WinH, WinX = -99999, WinY = -99999;
        public List<Channel> Channels = new List<Channel>(); public List<AppChannel> Apps = new List<AppChannel>();

        // Last word: listen to what the user hears (HearApp: one program's exe, "" = everything except Jesse Mode) and the pieces saved from it
        public bool HearOn = true, HeardNoMic; public string HearApp = ""; public double HearSec = 10; public List<Heard> HeardClips = new List<Heard>();
        // The reactions wheel (Alt+J). NoWheel: false = on. WheelDelay: seconds before the chosen reaction plays (WheelNoWait = at once)
        public bool NoOffer; /* turned off from the dashboard: the Pro window at start */ public bool NoWheel, WheelNoWait; public int WheelCount = 8, WheelDelay = 3; public double WheelSens = 50, WheelSize = 100;
        public MicSet Mic; public string MicPre = "m_natural", MixTab = "mixer"; public List<MicPreset> MicPresets = new List<MicPreset>(); public List<string> MicFavs = new List<string>();

        // Moments, recording, crosshair and the floating logo. Moments starts off, because it records the screen.
        public VideoSet Rec = new VideoSet(), Mom = new VideoSet(); public CrossSet Cross = new CrossSet(); public bool MomOn = true, MomWatch, Bubble = true, /* a new user starts with Moments on and auto-save off */  Notices = true, Chimes = true; public double MomSec = 120, MomSens = 50, BubbleY, BubbleSize = 100, ChimeVol = 60; public int ShotFormat, KeysVer = 6, StartVer; public string ShotDir = "", NotifyApp = "", NotifyWinOld = ""; public bool NotifyWinSet; public List<string> NotifyWinOlds = new List<string>(); // «تعيين كإشعار»: the app sound file, and Windows' original sound
        internal void FixCapture()
        {
            string[] cols = { "master", "game", "chat", "media", "aux", "mic" }; if (MixOrder == null || MixOrder.Count != cols.Length || cols.Any(x => !MixOrder.Contains(x))) MixOrder = cols.ToList();
            Rec = Rec ?? new VideoSet(); Mom = Mom ?? new VideoSet(); Cross = Cross ?? new CrossSet(); Rec.Fix(); Mom.Fix(); Cross.Fix(); MomSec = Cl(MomSec, 15, 900, 120); MomSens = Cl(MomSens, 0, 100, 50); BubbleY = Cl(BubbleY, 0, 20000, 0); BubbleSize = Cl(BubbleSize, 50, 200, 100); ChimeVol = Cl(ChimeVol, 0, 100, 60); ShotFormat = Math.Max(0, Math.Min(2, ShotFormat)); ShotDir = ShotDir ?? ""; NotifyApp = NotifyApp ?? ""; NotifyWinOld = NotifyWinOld ?? ""; NotifyWinOlds = NotifyWinOlds ?? new List<string>();
            // Settings saved by an earlier version (or restored from a backup of Jesse Studio) get the newer shortcuts, unless the keys are already in use
            if (KeysVer < 2)
            {
                int first = KeysVer < 1 ? 0 : 5; KeysVer = 2;
                string[] a = { "act:clip", "act:shot", "act:rec", "act:pause", "act:cross", "act:bubble" }; string k = "CXRPKI";
                for (int i = first; i < a.Length; i++) if (!Hotkeys.Any(x => x.Action == a[i] || (x.Mods == 3 && x.Vk == k[i]))) Hotkeys.Add(new Hotkey { Action = a[i], Mods = 3, Vk = k[i] });
            }
            if (KeysVer < 3) // Last word
            {
                KeysVer = 3; string[] a = { "act:hear-save", "act:hear-play" }; string k = "GY";
                for (int i = 0; i < a.Length; i++) if (!Hotkeys.Any(x => x.Action == a[i] || (x.Mods == 3 && x.Vk == k[i]))) Hotkeys.Add(new Hotkey { Action = a[i], Mods = 3, Vk = k[i] });
            }
            if (KeysVer < 4) // the reactions wheel on Alt+J, with its first settings (older files have none of them)
            {
                KeysVer = 4; WheelCount = 8; WheelDelay = 3; WheelSens = 50; WheelSize = 100;
                if (!Hotkeys.Any(x => x.Action == "act:wheel" || (x.Mods == 1 && x.Vk == 'J'))) Hotkeys.Add(new Hotkey { Action = "act:wheel", Mods = 1, Vk = 'J' });
            }
            if (KeysVer < 5) // Moments on and off from a shortcut
            {
                KeysVer = 5; if (!Hotkeys.Any(x => x.Action == "act:moments" || (x.Mods == 3 && x.Vk == (int)'O'))) Hotkeys.Add(new Hotkey { Action = "act:moments", Mods = 3, Vk = 'O' });
            }
            WheelCount = Math.Max(4, Math.Min(12, WheelCount)); if (WheelDelay < 1 || WheelDelay > 10) WheelDelay = 3; WheelSens = Cl(WheelSens, 0, 100, 50); WheelSize = Cl(WheelSize, 60, 160, 100);
        }

        // A new user starts with these only (Alt = 1, Ctrl = 2, Ctrl+Alt = 3); more can be added in Settings › Shortcuts
        public static List<Hotkey> DefaultHotkeys()
        {
            var l = new List<Hotkey>();
            Action<string, int, char> add = delegate(string a, int m, char k) { l.Add(new Hotkey { Action = a, Mods = m, Vk = k }); };
            add("act:rec", 3, 'R'); add("act:pause", 3, 'P'); add("act:mute", 1, 'M'); add("act:wheel", 1, 'X');
            add("act:hear-save", 1, 'C'); add("act:hear-play", 1, 'V'); add("act:clip", 1, 'Z'); add("act:bubble", 2, '\t'); add("act:shot", 2, (char)20); // Ctrl+Tab, Ctrl+Caps Lock
            return l;
        }

        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JesseMode");
        public static string SoundDir { get { return Path.Combine(Dir, "sounds"); } }
        public static string ImgDir { get { return Path.Combine(Dir, "images"); } }
        static string FilePath { get { return Path.Combine(Dir, "settings.json"); } }

        public static Settings Load()
        {
            foreach (var p in new[] { FilePath, FilePath + ".bak" })
                try { if (File.Exists(p)) return Parse(File.ReadAllBytes(p)); }
                catch (Exception)
                {
                    // Keep the damaged file for recovery, then try the previous save
                    try { File.Copy(p, p + ".bad", true); } catch (Exception) { }
                }
            var n = new Settings(); n.FixMic(); n.FixCapture(); return n;
        }
        public static Settings Parse(byte[] b)
        {
            var s = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(new MemoryStream(b));
            if (s == null) throw new InvalidDataException(); s.Fix(); return s;
        }
        byte[] Bytes() { var m = new MemoryStream(); new DataContractJsonSerializer(typeof(Settings)).WriteObject(m, this); return m.ToArray(); }

        // What goes to the account: everything except what belongs to this one computer
        public byte[] Portable() { var s = Parse(Bytes()); s.TakeLocal(new Settings()); return s.Bytes(); }
        public void TakeLocal(Settings o)
        {
            Games = o.Games; NotGames = o.NotGames; WantVirtualMic = o.WantVirtualMic; SoftDraw = o.SoftDraw; FirstRunDone = o.FirstRunDone; Agreed = o.Agreed; MicOffered = o.MicOffered; StartWithWindows = o.StartWithWindows; StartVer = o.StartVer; MicId = o.MicId; OutId = o.OutId; MonId = o.MonId; HeadphoneId = o.HeadphoneId; OutPrio = o.OutPrio; MicPrio = o.MicPrio;
            HearMyself = o.HearMyself; Muted = o.Muted; WinW = o.WinW; WinH = o.WinH; WinX = o.WinX; WinY = o.WinY; Maximized = o.Maximized; Rec.Dir = o.Rec.Dir; Mom.Dir = o.Mom.Dir; ShotDir = o.ShotDir; MomOn = o.MomOn; Cross.On = o.Cross.On; BubbleY = o.BubbleY; HearOn = o.HearOn; NotifyApp = o.NotifyApp; NotifyWinOld = o.NotifyWinOld; NotifyWinOlds = o.NotifyWinOlds; NotifyWinSet = o.NotifyWinSet; HeardClips = o.HeardClips; // the saved voices are files on this computer
            foreach (var c in Channels) { var q = o.Channels.FirstOrDefault(x => x.Id == c.Id); c.Dev = q == null ? "" : q.Dev; c.Prio = q == null ? null : q.Prio; }
        }
        // Sound and picture files these settings use
        public List<string> Files()
        {
            var l = new List<string>();
            foreach (var x in UserSounds) { l.Add(Path.Combine(SoundDir, Path.GetFileName(x.File))); if (!string.IsNullOrEmpty(x.Img)) l.Add(Path.Combine(ImgDir, Path.GetFileName(x.Img))); }
            return l;
        }

        static double Cl(double v, double a, double b, double d) { return double.IsNaN(v) ? d : Math.Max(a, Math.Min(b, v)); }
        // Older versions had only a noise gate: keep what the user had chosen for it
        public void FixMic()
        {
            if (Mic == null) { Mic = MicLib.Default(); Mic.GateOn = Gate > 0.5; if (Gate > 25) { Mic.GateAuto = false; Mic.GateDb = Math.Round(-70 + Gate * 0.5); } }
            Mic.Fix();
        }
        void Fix()
        {
            MicId = MicId ?? ""; HeadphoneId = HeadphoneId ?? ""; OutId = OutId ?? ""; MonId = MonId ?? ""; CurrentVoice = CurrentVoice ?? "deep";
            Games = Games ?? new List<GameRec>(); NotGames = NotGames ?? new List<string>(); Games.RemoveAll(g => g == null || string.IsNullOrEmpty(g.Exe) || GameBook.Ignored(this, g.Exe)); foreach (var g in Games) { g.Exe = GameBook.Norm(g.Exe); g.Name = string.IsNullOrEmpty(g.Name) ? GameBook.NameOf(g.Exe) : g.Name; }
            CustomVoices = CustomVoices ?? new List<Voice>(); Tweaks = Tweaks ?? new List<Voice>();
            HearApp = HearApp ?? ""; HeardClips = HeardClips ?? new List<Heard>(); HeardClips.RemoveAll(x => x == null || string.IsNullOrEmpty(x.Id) || string.IsNullOrEmpty(x.File)); foreach (var x in HeardClips) if (!(x.Vol > 0)) x.Vol = 100; HearSec = Cl(HearSec, 5, HearRing.Max, 10);
            UserSounds = UserSounds ?? new List<Sound>(); SoundTweaks = SoundTweaks ?? new List<Sound>(); Hotkeys = Hotkeys ?? DefaultHotkeys();
            Lang = L.Known(Lang) ?? "ar"; if (DelaySec < 1 || DelaySec > 30) DelaySec = 3; VoiceCat = VoiceCat ?? "الكل"; SettingsTab = SettingsTab ?? "General"; Channels = Channels ?? new List<Channel>(); Apps = Apps ?? new List<AppChannel>();
            Channels.RemoveAll(x => x == null || string.IsNullOrEmpty(x.Id)); Apps.RemoveAll(x => x == null || string.IsNullOrEmpty(x.Exe) || x.Ch == null); foreach (var c in Channels) { c.Dev = c.Dev ?? ""; c.Vol = Cl(c.Vol, 0, 100, 100); }
            OutPrio = OutPrio ?? new List<string>(); MicPrio = MicPrio ?? new List<string>(); HiddenSounds = HiddenSounds ?? new List<string>(); if (NpPos != "right" && NpPos != "left") NpPos = "center";
            MicPresets = MicPresets ?? new List<MicPreset>(); MicPresets.RemoveAll(x => x == null || string.IsNullOrEmpty(x.Id) || x.Set == null); foreach (var p in MicPresets) { p.Name = p.Name ?? ""; p.Set.Fix(); }
            MicFavs = (MicFavs ?? new List<string>()).Where(x => x != null).Distinct().Take(9).ToList(); MicPre = MicPre ?? ""; MixTab = MixTab ?? "mixer"; NoiseVol = NoiseVol <= 0 ? 30 : Cl(NoiseVol, 1, 100, 30);
            if (CamS <= 0) { CamX = 0.76; CamY = 0.7; CamS = 0.22; } CamS = Cl(CamS, 0.08, 0.6, 0.22); CamX = Cl(CamX, 0, 1, 0.76); CamY = Cl(CamY, 0, 1, 0.7);
            ClickVol = Cl(ClickVol, 0, 100, 60); MicVol = Cl(MicVol, 0, 100, 100); ChatMix = Cl(ChatMix, -100, 100, 0);
            Strength = Cl(Strength, 0, 150, 100); MicGain = Cl(MicGain, 0, 300, 100); MonVol = Cl(MonVol, 0, 150, 100); SoundVol = Cl(SoundVol, 0, 150, 80); Gate = Cl(Gate, 0, 100, 15);
            FixMic();
            CustomVoices.RemoveAll(v => v == null || string.IsNullOrEmpty(v.Id)); Tweaks.RemoveAll(v => v == null || string.IsNullOrEmpty(v.Id));
            foreach (var v in CustomVoices.Concat(Tweaks)) v.P = Prm.Sanitize(v.P);
            UserSounds.RemoveAll(x => x == null || string.IsNullOrEmpty(x.Id) || string.IsNullOrEmpty(x.File)); SoundTweaks.RemoveAll(x => x == null || x.Id == null || x.Id.StartsWith("b_")); foreach (var x in UserSounds.Concat(SoundTweaks)) { x.TrimA = Cl(x.TrimA, 0, 3600, 0); x.TrimB = Cl(x.TrimB, 0, 3600, 0); if (x.TrimB > 0 && x.TrimB <= x.TrimA) x.TrimA = x.TrimB = 0; } SoundOrder = SoundOrder == null ? null : SoundOrder.Where(x => x != null).Distinct().ToList();
            Hotkeys.RemoveAll(h => h == null || string.IsNullOrEmpty(h.Action) || h.Vk == 0 || h.Action.StartsWith("sound:b_")); FixCapture(); // sound:b_ = the old synthesized sounds, gone now
        }

        public void Save()
        {
            Directory.CreateDirectory(Dir);
            string tmp = FilePath + ".tmp";
            byte[] b = Bytes();
            using (var fs = File.Create(tmp)) { fs.Write(b, 0, b.Length); fs.Flush(true); } // on the disk before it replaces the old file, so a power cut cannot lose it
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak"); else File.Move(tmp, FilePath);
        }
    }

    static class Library
    {
        static Voice V(string id, string icon, string name, string cat, params double[] kv)
        {
            var p = Prm.Defaults();
            for (int i = 0; i + 1 < kv.Length; i += 2) p[(int)kv[i]] = kv[i + 1];
            return new Voice { Id = id, Icon = icon, Name = L.T(name), Cat = cat, Img = "v_" + id, P = p };
        }
        public const string Mine = "أصواتي";
        public static readonly string[] Cats = { "الكل", "بشري", "مخلوقات", "أجهزة", "أماكن", "مؤثرات", Mine };

        public static List<Voice> Voices()
        {
            return new List<Voice> {
                V("deep","🎙","صوت عميق","بشري", Prm.Bass,4, Prm.Pitch,-6, Prm.Formant,-3.5),
                V("narrator","📖","الراوي","بشري", Prm.Bass,5, Prm.Treble,2, Prm.Reverb,12, Prm.Pitch,-5, Prm.Formant,-2.5),
                V("female","👩","صوت نسائي","بشري", Prm.Pitch,9, Prm.Formant,3.5, Prm.Bass,-3, Prm.Treble,1, Prm.Reverb,15),
                V("male","👨","صوت رجالي","بشري", Prm.Pitch,-3, Prm.Formant,-2, Prm.Bass,4, Prm.Reverb,10),
                V("child","👶","طفل","بشري", Prm.Pitch,11, Prm.Formant,4.5, Prm.Bass,-4, Prm.Treble,4, Prm.RingHz,400, Prm.RingMix,6, Prm.Volume,110),
                V("old","👴","عجوز","بشري", Prm.Pitch,-4, Prm.Formant,-2.5, Prm.Bass,4, Prm.Mid,2, Prm.Dist,12, Prm.Volume,50),
                V("giant","🗿","العملاق","مخلوقات", Prm.Bass,6, Prm.Reverb,18, Prm.Pitch,-11, Prm.Formant,-7),
                V("chipmunk","🐿","السنجاب","مخلوقات", Prm.Pitch,14, Prm.Formant,9),
                V("demon","😈","الشيطان","مخلوقات", Prm.Volume,60, Prm.Dist,18, Prm.Chorus,35, Prm.Reverb,25, Prm.Bass,5, Prm.Pitch,-12, Prm.Formant,-6),
                V("monster","👹","الوحش","مخلوقات", Prm.RingHz,38, Prm.RingMix,45, Prm.Dist,12, Prm.Pitch,-10, Prm.Formant,-6),
                V("alien","👽","فضائي","مخلوقات", Prm.RingHz,120, Prm.RingMix,40, Prm.VibRate,5, Prm.VibDepth,35, Prm.Chorus,30, Prm.Pitch,7, Prm.Formant,-4),
                V("ghost","👻","شبح","مخلوقات", Prm.Mode,2, Prm.Formant,1, Prm.Reverb,65, Prm.EchoMs,300, Prm.EchoFb,40, Prm.EchoMix,35, Prm.Volume,130),
                V("zombie","🧟","زومبي","مخلوقات", Prm.TremRate,14, Prm.TremDepth,55, Prm.Volume,75, Prm.Dist,25, Prm.HighCut,4500, Prm.Pitch,-8, Prm.Formant,-4),
                V("robot","🤖","روبوت","أجهزة", Prm.Mode,1, Prm.Treble,3, Prm.Volume,120),
                V("radio","📻","جهاز لاسلكي","أجهزة", Prm.LowCut,450, Prm.HighCut,2900, Prm.Dist,22, Prm.Noise,30, Prm.Volume,130),
                V("phone","☎","هاتف قديم","أجهزة", Prm.LowCut,350, Prm.HighCut,3200, Prm.Dist,6, Prm.Mid,5),
                V("mega","📣","مكبر صوت","أجهزة", Prm.LowCut,550, Prm.HighCut,4200, Prm.Dist,40, Prm.Mid,6, Prm.EchoMs,110, Prm.EchoFb,10, Prm.EchoMix,18),
                V("8bit","👾","ألعاب 8-بت","أجهزة", Prm.Crush,62, Prm.Pitch,3),
                V("cathedral","⛪","قاعة ضخمة","أماكن", Prm.Reverb,80),
                V("cave","🕳","كهف","أماكن", Prm.Reverb,50, Prm.EchoMs,260, Prm.EchoFb,45, Prm.EchoMix,40),
                V("stadium","🏟","ملعب","أماكن", Prm.EchoMs,420, Prm.EchoFb,35, Prm.EchoMix,38, Prm.Reverb,28, Prm.LowCut,180),
                V("water","🌊","تحت الماء","أماكن", Prm.HighCut,1000, Prm.VibRate,3, Prm.VibDepth,55, Prm.Chorus,50, Prm.Volume,150),
                V("bathroom","🚿","حمّام","أماكن", Prm.Reverb,38, Prm.Treble,4, Prm.Bass,-2),
                V("whisper","🤫","همس","مؤثرات", Prm.Mode,2, Prm.Treble,2, Prm.Volume,130),
                V("choir","👥","جوقة","مؤثرات", Prm.Chorus,85, Prm.Reverb,28),
                V("drunk","🥴","دوخة","مؤثرات", Prm.VibRate,1.6, Prm.VibDepth,90, Prm.Chorus,25, Prm.Pitch,-4, Prm.Formant,-1.5),
                V("anon","🕶","مجهول الهوية","مؤثرات", Prm.HighCut,5500, Prm.Chorus,15, Prm.Pitch,-8, Prm.Formant,-5),
                V("studio","🎧","ستوديو","مؤثرات", Prm.LowCut,80, Prm.Bass,2, Prm.Mid,-1, Prm.Treble,4, Prm.Volume,115),
                V("rage","🔥","غضب","مؤثرات", Prm.Volume,55, Prm.Dist,70, Prm.Bass,6, Prm.Pitch,-5, Prm.Formant,-3),
            }.ToList();
        }

        static readonly string[] Starter = { "r_rizz", "r_bruh", "r_getout", "r_spongebob", "r_faaa" };
        // The built-in reactions this user has: the starter five on a new install, without those they deleted
        public static List<Sound> SoundsFor(Settings s)
        {
            var all = Sounds();
            if (s.StarterSounds) all = Starter.Select(id => all.First(x => x.Id == id)).ToList();
            return all.Where(x => !s.HiddenSounds.Contains(x.Id)).ToList();
        }

        // The built-in reactions: mp3 files embedded as reactions/<id>.mp3, pictures as icons/<id>.png
        public static List<Sound> Sounds()
        {
            string[] t = { "serious","😐","Are You Serious?", "music","🎶","Music Clip", "clip","❓","Mystery Clip", "2000years","⏳","2000 Years Later",
                "ahh","😱","Ahhhhh!", "android","📱","Android Beep", "applepay","💳","Apple Pay", "impact","💥","Impact", "backintheday","📼","Back in the Day",
                "barkfart","🐕","Bark Fart", "bruh","😑","Bruh", "error","❌","Error", "faaa","😩","Faaah", "fail","👎","Fail", "fortnite","🕺","Fortnite Dance",
                "fbi","🚨","FBI Open Up", "getout","🚪","Get Out", "gulp","🥤","Gulp Gulp Gulp", "goofy","🤪","Goofy Laugh", "helicopter","🚁","Helicopter",
                "hogrider","🐗","Hog Rider", "indian","🪘","Indian", "johncena","🎺","John Cena", "rickroll","🎤","Rick Roll", "rizz","😏","Rizz",
                "sadviolin","🎻","Sad Violin", "sickomode","🔥","Sicko Mode", "spiderman","🕷","Spider-Man", "spongebob","🧽","SpongeBob", "uwu","🥺","UwU",
                "brb","📺","We'll Be Right Back", "wetfart","💨","Wet Fart", "dog","🐶","What Da Dog Doin", "whatthehell","😳","What the Hell",
                "running","🏃","Why Are You Running", "bully","😢","Why You Bully Me" };
            var l = new List<Sound>();
            for (int i = 0; i < t.Length; i += 3) l.Add(new Sound { Id = "r_" + t[i], Icon = t[i + 1], Img = "r_" + t[i], Name = t[i + 2] });
            return l;
        }
    }

    static class WheelMath
    {
        // n reactions and the cancel circle share n + 1 even places. The cancel is at the bottom (last in the list); the reactions
        // keep the order of the reactions page: the first is the place nearest the top, then clockwise (passing the cancel).
        public static double[] Angles(int n)
        {
            int m = n + 1; double step = 2 * Math.PI / m, bottom = Math.PI / 2; var r = new double[m]; r[n] = bottom;
            int top = (int)Math.Round(Math.PI / step); // the place nearest the top, counted clockwise from the bottom
            if (top < 1) top = 1;
            for (int i = 0; i < n; i++) { int k = (top - 1 + i) % n + 1; r[i] = bottom + k * step; }
            return r;
        }
    }
}
