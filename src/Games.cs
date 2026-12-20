using System;
using System.Collections.Generic;
using System.Linq;

namespace JesseMode
{
    // One game the user plays. Seconds counts the time it was in front, so the app can tell which games matter to this person.
    public class GameRec
    {
        public string Exe = "", Name = "", Where = ""; public bool On = true; public double Secs; public long Last; // Where: the program's file, for its icon
        public bool NoGame, NoMic, NoClicks, NoMotion; // signals the user switched off for this game (all on by default)
        public int Off() { return (NoGame ? 1 : 0) | (NoMic ? 2 : 0) | (NoClicks ? 4 : 0) | (NoMotion ? 8 : 0); }
        public int Signals() { return 4 - ((NoGame ? 1 : 0) + (NoMic ? 1 : 0) + (NoClicks ? 1 : 0) + (NoMotion ? 1 : 0)); }
    }

    // The games the app knows by name, and what the user did with each one
    static class GameBook
    {
        public class Known { public string Exe, Name; }
        // Process names (lower case, no .exe). A wrong name is harmless: it never matches. Any other program that fills the screen is added by itself.
        public static readonly Known[] List =
        {
            new Known { Exe = "valorant-win64-shipping", Name = "Valorant" },
            new Known { Exe = "rocketleague", Name = "Rocket League" },
            new Known { Exe = "fortniteclient-win64-shipping", Name = "Fortnite" },
            new Known { Exe = "overwatch", Name = "Overwatch 2" },
            new Known { Exe = "cod", Name = "Call of Duty" },
            new Known { Exe = "modernwarfare", Name = "Call of Duty" },
            new Known { Exe = "brawlhalla", Name = "Brawlhalla" },
            new Known { Exe = "cs2", Name = "Counter-Strike 2" },
            new Known { Exe = "league of legends", Name = "League of Legends" },
            new Known { Exe = "r5apex", Name = "Apex Legends" },
            new Known { Exe = "marvel-win64-shipping", Name = "Marvel Rivals" },
            new Known { Exe = "sf6", Name = "Street Fighter 6" },
            new Known { Exe = "helldivers2", Name = "Helldivers 2" },
            new Known { Exe = "fallguys_client_game", Name = "Fall Guys" },
            new Known { Exe = "diablo iv", Name = "Diablo IV" },
            new Known { Exe = "destiny2", Name = "Destiny 2" },
            new Known { Exe = "bf6", Name = "Battlefield 6" },
        };
        public const int GraceSeconds = 90; // after leaving a game, keep the last minutes for this long (alt-tab to a chat should not lose them)

        // The picture file name of a game: "Street Fighter 6" -> "street-fighter-6"
        public static string Slug(string name) { var o = new System.Text.StringBuilder(); foreach (char c in (name ?? "").ToLowerInvariant()) { if (char.IsLetterOrDigit(c)) o.Append(c); else if (c == ' ' || c == '-') o.Append('-'); } return o.ToString(); }
        public static string Norm(string exe) { exe = (exe ?? "").Trim().ToLowerInvariant(); return exe.EndsWith(".exe") ? exe.Substring(0, exe.Length - 4) : exe; }
        public static Known Find(string exe) { exe = Norm(exe); return List.FirstOrDefault(k => k.Exe == exe); }
        public static string NameOf(string exe) { var k = Find(exe); return k != null ? k.Name : Norm(exe); }
        // Windows' own tools that fill the screen for a moment (the screenshot overlay) are never games
        static readonly string[] SystemTools = { "snippingtool", "screenclippinghost", "explorer", "searchhost", "searchapp", "shellexperiencehost", "startmenuexperiencehost", "lockapp", "applicationframehost", "taskmgr", "systemsettings", "dota2" }; // dota2: removed from the list on purpose
        public static bool Ignored(Settings st, string exe) { exe = Norm(exe); return exe == "" || Array.IndexOf(SystemTools, exe) >= 0 || (st.NotGames != null && st.NotGames.Contains(exe)); }
        // "Delete" from the list: gone, and never added again by itself. A known game just goes back to its idle state.
        public static void Remove(Settings st, GameRec g) { string e = g.Exe; st.Games.RemoveAll(x => x.Exe == e || x.Name == g.Name); if (Find(e) == null && !st.NotGames.Contains(e)) st.NotGames.Add(e); }
        public static GameRec Rec(Settings st, string exe, bool create)
        {
            exe = Norm(exe); if (exe == "" || (create && Ignored(st, exe))) return null; var r = st.Games.FirstOrDefault(g => g.Exe == exe);
            if (r == null && create) { r = new GameRec { Exe = exe, Name = NameOf(exe) }; st.Games.Add(r); }
            return r;
        }
        // A game the user switched off is not recorded. One never seen before is recorded (it was found because it fills the screen).
        public static bool Allowed(Settings st, string exe) { if (Ignored(st, exe)) return false; var r = Rec(st, exe, false); return r == null || r.On; }
        public static void Played(Settings st, string exe, double secs) { var r = Rec(st, exe, true); if (r == null) return; r.Secs += secs; r.Last = DateTime.UtcNow.Ticks; }
        // The games played most, for the short list at the top. Only those with real play time.
        public static List<GameRec> Mine(Settings st, int n) { return st.Games.Where(g => g.Secs >= 60).OrderByDescending(g => g.Secs).Take(n).ToList(); }
        // The full list: the known games first (in the order above, once per name), then the others the user plays
        public static List<GameRec> All(Settings st)
        {
            var o = new List<GameRec>(); var names = new HashSet<string>();
            foreach (var k in List) { if (!names.Add(k.Name)) continue; var r = Rec(st, k.Exe, false) ?? st.Games.FirstOrDefault(g => g.Name == k.Name); o.Add(r ?? new GameRec { Exe = k.Exe, Name = k.Name }); }
            foreach (var g in st.Games) if (!names.Contains(g.Name)) { names.Add(g.Name); o.Add(g); }
            return o;
        }
        // Switch a game from the full list on or off. Games with several program names (Call of Duty) switch together.
        public static void Set(Settings st, GameRec g, bool on)
        {
            foreach (var k in List.Where(x => x.Name == g.Name)) Rec(st, k.Exe, true).On = on;
            var r = Rec(st, g.Exe, true); r.On = on;
        }
        // The signals switched off for the game in front, for the judge (bit 1 game sound, 2 your voice, 4 clicks, 8 motion)
        public static int OffOf(Settings st, string exe) { var r = Rec(st, exe, false); return r == null ? 0 : r.Off(); }
        // One signal of a game on or off. Every program name of the game follows.
        public static void SetSignal(Settings st, GameRec g, int bit, bool on)
        {
            foreach (var r in st.Games.Where(x => x.Name == g.Name).Concat(new[] { Rec(st, g.Exe, true) }).Distinct())
            { if (bit == 1) r.NoGame = !on; else if (bit == 2) r.NoMic = !on; else if (bit == 4) r.NoClicks = !on; else r.NoMotion = !on; }
        }
        public static bool IsOn(Settings st, GameRec g) { return st.Games.Where(x => x.Name == g.Name).All(x => x.On); }
        // True when the recording should be running: always, if the user wants it everywhere, else only in a game that is switched on (or just after leaving one)
        public static bool Open(Settings st, string game, long sinceGame, long now)
        {
            if (st.MomAnyGame) return true;
            if (game != "" && Allowed(st, game)) return true;
            return sinceGame >= 0 && now - sinceGame < GraceSeconds;
        }
    }
}
