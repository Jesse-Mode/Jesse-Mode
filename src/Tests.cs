using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace JesseMode
{
    static class Tests
    {
        static int fails;
        // Someone coming from the last version gets only the new shortcut, and cleared ones stay cleared
        static bool Upgraded() { var o = new Settings { KeysVer = 1 }; o.Hotkeys.Clear(); o.FixCapture(); return o.Hotkeys.Count == 5 && o.Hotkeys[3].Action == "act:wheel" && o.Hotkeys[4].Action == "act:moments" && o.Hotkeys[0].Action == "act:bubble" && o.Hotkeys[1].Action == "act:hear-save" && o.Hotkeys[2].Action == "act:hear-play"; }
        // The name people see, and no older name left in any translation
        static void NameTest()
        {
            Ok(L.Name == "Jesse Mode" && L.Show("JesseMode Pro") == "Jesse Mode Pro", "name: the name people see");
            var me = System.Reflection.Assembly.GetExecutingAssembly();
            foreach (var f in me.GetManifestResourceNames().Where(x => x.StartsWith("lang/")))
                using (var r = new StreamReader(me.GetManifestResourceStream(f))) { string s = r.ReadToEnd(); Ok(s.IndexOf("رقم Pro") < 0 && s.IndexOf("Pro ID") < 0 && (f.Contains("pt-PT") || f.Contains("zh-HK") || s.Contains("رقم المستخدم:\t")), "name: the id is the user's, not Pro's: " + f); Ok(s.IndexOf("jeff", StringComparison.OrdinalIgnoreCase) < 0 && s.IndexOf("studio pro", StringComparison.OrdinalIgnoreCase) < 0 && s.IndexOf("jessestudio", StringComparison.OrdinalIgnoreCase) < 0 && s.IndexOf("jesse studio", StringComparison.OrdinalIgnoreCase) < 0, "name: no older name in " + f); }
        }
        static void BackupTest()
        {
            string was = Settings.Dir, root = Path.Combine(Path.GetTempPath(), "jmb" + Guid.NewGuid().ToString("N")), one = root + "\\one", two = root + "\\two", file = root + "\\a.jessemode";
            try
            {
                Settings.Dir = one; Directory.CreateDirectory(one + "\\sounds"); File.WriteAllText(one + "\\sounds\\r.mp3", "boom");
                var s = Settings.Load(); s.MicGain = 77; s.UserSounds.Add(new Sound { Id = "u1", Name = "x", File = "r.mp3" }); Backup.Make(file, s); Backup.Make(file, s);
                Settings.Dir = two; var n = Backup.Read(file); n.TakeLocal(new Settings()); n.Save(); var l = Settings.Load();
                Ok(l.MicGain == 77 && l.UserSounds.Count == 1 && File.ReadAllText(two + "\\sounds\\r.mp3") == "boom", "backup moves to another computer");
                File.WriteAllText(file, "not a backup"); bool bad = false; try { Backup.Read(file); } catch (InvalidDataException) { bad = true; } Ok(bad && Settings.Load().MicGain == 77, "bad backup changes nothing");
            }
            finally { Settings.Dir = was; Directory.Delete(root, true); }
        }
        // A microphone that gives its sound in uneven bursts: the queue deepens by itself, nothing clicks, and it gives the depth back when calm
        static void RingChecks()
        {
            var ring = new SyncRing(); var rnd = new Random(5); var outv = new List<float>(); var buf = new float[480]; var blk = new float[480]; double ph = 0; long t = 0; int dry0 = SyncRing.Underruns; double top = 0;
            Action<int> step = delegate(int ms) { for (int k = 0; k < ms / 10; k++) { for (int i = 0; i < 480; i++) { blk[i] = (float)(0.5 * Math.Sin(ph)); ph += 2 * Math.PI * 200 / 48000; } ring.Write(blk, 480); } };
            // 6 seconds of smooth supply, then five stalls: 150 ms with nothing, then everything at once
            for (int sec = 0; sec < 6; sec++) for (int k = 0; k < 100; k++, t++) { step(10); ring.Read(buf, 480); outv.AddRange(buf); }
            for (int s = 0; s < 5; s++)
            {
                for (int k = 0; k < 15; k++) { ring.Read(buf, 480); outv.AddRange(buf); } // nothing arrives
                step(150); // the backlog
                for (int k = 0; k < 200; k++) { step(10); ring.Read(buf, 480); outv.AddRange(buf); }
                top = Math.Max(top, ring.Target);
            }
            float jump = 0; for (int i = 1; i < outv.Count; i++) jump = Math.Max(jump, Math.Abs(outv[i] - outv[i - 1]));
            Ok(SyncRing.Underruns > dry0 && top > SyncRing.MinTarget, "ring: the queue deepens after the microphone stalls (" + (top / 48).ToString("0") + " ms)");
            Ok(jump < 0.06, "ring: no click when sound stops and starts (largest step " + jump.ToString("0.000") + ")");
            for (int k = 0; k < 6000; k++) { step(10); ring.Read(buf, 480); } // a minute of calm
            Ok(ring.Target == SyncRing.MinTarget, "ring: the queue goes back to 25 ms when calm");
        }
        // Breath between words: a quiet headset microphone (voice at about 0.04, breath 26 dB lower)
        static double[] BreathRun(bool narrow, bool expander)
        {
            var e = new Engine { AutoGain = true, NarrowMic = narrow, Expander = expander }; e.Fx.Set(null); var rnd = new Random(11); var m = new float[48000 * 8];
            for (int i = 0; i < m.Length; i++)
            {
                int pos = i % 28800; bool word = pos < 19200; double ph = 2 * Math.PI * 140 * i / 48000, env = word ? Math.Min(1, Math.Min(pos, 19200 - pos) / 960.0) : 0;
                double v = 0; for (int h = 1; h <= 8; h++) v += Math.Sin(ph * h) / h; v *= 0.025 * env;
                if (!word) v += (rnd.NextDouble() * 2 - 1) * 0.0018; // breath
                m[i] = (float)v;
            }
            VoiceChain c = null; bool on = false, fade = true; float ge = 0, gg = 1; var b = new float[480]; double sp = 0, br = 0; long sn = 0, bn = 0;
            for (int i = 0; i < m.Length; i += 480)
            {
                Array.Copy(m, i, b, 0, 480); e.ProcessMic(b, 480, ref c, ref on, ref fade, ref ge, ref gg);
                if (i < 48000 * 4) continue; // after it has learned the voice
                for (int k = 0; k < 480; k++) { int pos = (i + k) % 28800; if (pos > 4800 && pos < 14400) { sp += b[k] * b[k]; sn++; } else if (pos > 24000) { br += b[k] * b[k]; bn++; } }
            }
            return new[] { 10 * Math.Log10(sp / sn + 1e-12), 10 * Math.Log10(br / bn + 1e-12) };
        }
        static void BreathChecks()
        {
            var off = BreathRun(true, false); var on = BreathRun(true, true); var nm = BreathRun(false, false); var nmOn = BreathRun(false, true);
            Ok(off[0] - off[1] < 40, "breath: test signal is realistic (voice over breath " + (off[0] - off[1]).ToString("0.0") + " dB)");
            Ok(Math.Abs(on[0] - off[0]) < 1.5, "breath: the voice keeps its level (" + (on[0] - off[0]).ToString("0.0") + " dB)");
            Ok(off[1] - on[1] > 8, "breath: headset breath goes down by " + (off[1] - on[1]).ToString("0.0") + " dB");
            Ok(Math.Abs(nmOn[0] - nm[0]) < 1.5, "breath: a normal microphone's voice is not touched (" + (nmOn[0] - nm[0]).ToString("0.0") + " dB)");
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        static ulong GT64() { return GetTickCount64(); }
        // A 16 kHz hands-free mic: the effect's copy of the real mic must come out at 48 kHz in the same pitch and level
        static void TapChecks()
        {
            using (var map = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew("JesseTapTest" + Guid.NewGuid().ToString("N"), 262400))
            using (var v = map.CreateViewAccessor())
            {
                foreach (int rate in new[] { 16000, 24000, 32000, 44100 })
                {
                    var e = new Engine(); e.SetVoiceView(v); long wr = 0; int blk = rate / 100; var mono = new float[480]; var all = new List<float>(); bool good = true;
                    v.Write(131128, rate);
                    for (int k = 0; k < 60; k++)
                    {
                        var s = new float[blk]; for (int i = 0; i < blk; i++) s[i] = (float)(0.5 * Math.Sin(2 * Math.PI * 1000 * (wr + i) / rate));
                        for (int i = 0; i < blk; i++) v.Write(131280 + (int)(((wr + i) & 32767) * 4), s[i]);
                        wr += blk; v.Write(131136, wr); v.Write(131144, (long)GT64());
                        good &= e.TapMicTest(mono, 480); if (k >= 10) all.AddRange(mono);
                    }
                    double sum = 0; int cross = 0; float jump = 0; for (int i = 0; i < all.Count; i++) { sum += all[i] * all[i]; if (i > 0) { if ((all[i - 1] < 0) != (all[i] < 0)) cross++; jump = Math.Max(jump, Math.Abs(all[i] - all[i - 1])); } }
                    double rms = Math.Sqrt(sum / all.Count), hz = cross / 2.0 / (all.Count / 48000.0);
                    Ok(good && Math.Abs(hz / 1000 - 1) < 0.03 && Math.Abs(rms - 0.3535) < 0.03 && jump < 0.2, "tap at " + rate + " Hz comes out at 48 kHz: " + hz.ToString("0") + " Hz, level " + rms.ToString("0.000") + ", step " + jump.ToString("0.00"));
                }
            }
        }
        // Moments follow the games that are switched on
        static void GameChecks()
        {
            var s = new Settings(); s.Games = new List<GameRec>();
            Ok(GameBook.Find("VALORANT-Win64-Shipping.exe") != null && GameBook.NameOf("cs2.exe") == "Counter-Strike 2" && GameBook.NameOf("Some Game.EXE") == "some game", "games: names are found whatever the case or .exe");
            long now = 1000;
            Ok(!GameBook.Open(s, "", -1, now) && GameBook.Open(s, "cs2", now, now), "games: outside a game nothing is recorded, inside one it is");
            Ok(GameBook.Open(s, "", now - 60, now) && !GameBook.Open(s, "", now - 91, now), "games: kept for 90 s after leaving a game (a short alt-tab), then stopped");
            GameBook.Set(s, GameBook.All(s).First(g => g.Name == "Call of Duty"), false);
            Ok(!GameBook.Allowed(s, "cod") && !GameBook.Allowed(s, "modernwarfare") && GameBook.Allowed(s, "cs2"), "games: switching one off covers all its program names, others stay on");
            Ok(!GameBook.Open(s, "cod", -1, now) && GameBook.Open(s, "never-seen-game", now, now), "games: a game switched off is not recorded, one never seen before is");
            s.MomAnyGame = true; Ok(GameBook.Open(s, "", -1, now), "games: 'also outside games' records everywhere");
            GameBook.Played(s, "rocketleague", 3000); GameBook.Played(s, "cs2", 600); GameBook.Played(s, "brawlhalla", 30);
            var mine = GameBook.Mine(s, 6); Ok(mine.Count == 2 && mine[0].Name == "Rocket League" && mine[1].Name == "Counter-Strike 2", "games: 'my games' lists the most played first, and not a game seen for seconds");
            Ok(GameBook.All(s).Count(g => g.Name == "Call of Duty") == 1 && GameBook.All(s).Count >= 10, "games: the full list shows each game once");
            // a signal switched off for a game does not count: a burst on all four signals gives a clip; with all off, or with only motion left, it does not
            Func<int, int> burst = delegate(int off)
            {
                var e = new Excite { Off = off }; var r = new Random(5); int hits = 0;
                for (int i = 0; i < 400; i++) e.Feed(0.05 + r.NextDouble() * 0.005, 0.002 + r.NextDouble() * 0.0004, 0, 0.04);
                for (int i = 0; i < 30; i++) if (e.Feed(0.4, 0.15, 3, 0.15)) hits++; return hits;
            };
            Ok(burst(0) == 1 && burst(15) == 0 && burst(1 | 2 | 4) == 0, "games: a signal switched off for a game is not counted (all on: a clip; all off or only motion left: none)");
            var gr = new GameRec { Name = "x" }; gr.NoMic = true; gr.NoMotion = true; Ok(gr.Off() == 10 && gr.Signals() == 2, "games: the switched-off signals are counted");
            var missing = GameBook.List.Select(k => k.Name).Distinct().Where(n => System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("games/" + GameBook.Slug(n) + ".png") == null).ToList();
            Ok(missing.Count == 0 && GameBook.Slug("Street Fighter 6") == "street-fighter-6" && GameBook.Slug("Counter-Strike 2") == "counter-strike-2", "games: every known game has its cover picture (" + string.Join(",", missing.ToArray()) + ")");
            var tg = new Settings(); GameBook.Played(tg, "SnippingTool.exe", 3); GameBook.Played(tg, "mygame.exe", 3);
            Ok(tg.Games.Count == 1 && !GameBook.Allowed(tg, "snippingtool"), "games: Windows' own tools are never counted as games");
            GameBook.Remove(tg, tg.Games[0]); GameBook.Played(tg, "mygame", 3);
            Ok(tg.Games.Count == 0 && tg.NotGames.Contains("mygame") && !GameBook.Allowed(tg, "mygame"), "games: a deleted program stays deleted");
            var back = Settings.Parse(s.Portable()); var l = Settings.Parse(((Func<byte[]>)(delegate { var q = new Settings(); q.Games = s.Games; q.MomAnyGame = true; return q.Portable(); }))());
            Ok(back.Games.Count == 0 && back.Games != null, "games: play history stays on this computer (not sent with the account)");
        }
        // Phase A: the voice changer rests when nobody listens, and starts clean; the sound cache stays under its cap
        static void EcoChecks()
        {
            var p = Prm.Defaults(); p[Prm.Pitch] = 5; var sine = new float[480];
            Func<Engine, double[]> run = delegate(Engine e)
            {
                e.SetVoice(p); e.VoiceOn = true; e.Fx.Set(null); VoiceChain c = null; bool on = false, fade = true; float ge = 0, gg = 1; var o = new List<float>(); double ph = 0;
                for (int k = 0; k < 300; k++)
                {
                    for (int i = 0; i < 480; i++) { sine[i] = (float)(0.3 * Math.Sin(ph)); ph += 2 * Math.PI * 160 / 48000; }
                    e.ProcessMic(sine, 480, ref c, ref on, ref fade, ref ge, ref gg); o.AddRange(sine);
                }
                double s = 0; for (int i = 48000; i < o.Count; i++) s += o[i] * o[i]; float jump = 0; for (int i = 1; i < o.Count; i++) jump = Math.Max(jump, Math.Abs(o[i] - o[i - 1]));
                int zc = 0; for (int i = 48001; i < o.Count; i++) if ((o[i - 1] < 0) != (o[i] < 0)) zc++; return new[] { Math.Sqrt(s / (o.Count - 48000)), jump, zc / 2.0 / ((o.Count - 48000) / 48000.0) };
            };
            long b0 = Engine.SkippedBlocks;
            var quiet = new Engine { OutId = Engine.Voice, Eco = true }; var rq = run(quiet);   // nobody listens
            Ok(Engine.SkippedBlocks - b0 > 250, "eco: with no listener the voice changer is skipped (" + (Engine.SkippedBlocks - b0) + " blocks)");
            var heard = new Engine { OutId = Engine.Voice, Eco = true, VoiceHeard = true }; var rh = run(heard);
            var always = new Engine { OutId = Engine.Voice, Eco = false }; var ra = run(always);
            Ok(Math.Abs(rq[2] - 160) < 8 && Math.Abs(rh[2] / 160 - Math.Pow(2, 5 / 12.0)) < 0.05 && Math.Abs(ra[2] - rh[2]) < 6, "eco: pitch is 160 Hz when skipped and " + rh[2].ToString("0") + " Hz when someone listens (same as always on: " + ra[2].ToString("0") + ")");
            // a listener appears halfway: no click, and the changed voice follows
            var mid = new Engine { OutId = Engine.Voice, Eco = true }; mid.SetVoice(p); mid.VoiceOn = true; mid.Fx.Set(null); VoiceChain c2 = null; bool on2 = false, fade2 = true; float ge2 = 0, gg2 = 1; double ph2 = 0; float last = 0, jmp = 0; var tail = new List<float>();
            for (int k = 0; k < 300; k++)
            {
                if (k == 100) mid.VoiceHeard = true;
                for (int i = 0; i < 480; i++) { sine[i] = (float)(0.3 * Math.Sin(ph2)); ph2 += 2 * Math.PI * 160 / 48000; }
                mid.ProcessMic(sine, 480, ref c2, ref on2, ref fade2, ref ge2, ref gg2);
                for (int i = 0; i < 480; i++) { if (k > 10) jmp = Math.Max(jmp, Math.Abs(sine[i] - last)); last = sine[i]; if (k > 200) tail.Add(sine[i]); }
            }
            Ok(jmp < 0.25 && tail.Count > 0, "eco: no click when a listener appears (largest step " + jmp.ToString("0.00") + ")");
            // 4 s of silence: the changer is not run, and the sound is the same as if it always ran (the echo tail included)
            var cat = Library.Voices().First(v => v.Id == "cathedral").P; var rnd = new Random(3);
            Func<bool, List<float>> speak = delegate(bool eco)
            {
                var e = new Engine { OutId = Engine.Voice, Eco = eco, VoiceHeard = true }; e.SetVoice(cat); e.VoiceOn = true; e.Fx.Set(null); VoiceChain c = null; bool on = false, fade = true; float ge = 0, gg = 1; var o = new List<float>(); double ph = 0; var blk = new float[480];
                for (int k = 0; k < 1500; k++) // 15 s: 3 s of voice, 12 s of nothing
                {
                    for (int i = 0; i < 480; i++) { blk[i] = k < 300 ? (float)(0.3 * Math.Sin(ph) * (0.6 + 0.4 * Math.Sin(ph / 90))) : 0; ph += 2 * Math.PI * 160 / 48000; }
                    e.ProcessMic(blk, 480, ref c, ref on, ref fade, ref ge, ref gg); o.AddRange(blk);
                }
                return o;
            };
            long s0 = Engine.SilentSkipped; var withEco = speak(true); long skipped = Engine.SilentSkipped - s0; var without = speak(false);
            double worst = 0, tailMax = 0; for (int i = 0; i < withEco.Count; i++) { worst = Math.Max(worst, Math.Abs(withEco[i] - without[i])); if (i > 48000 * 3 && i < 48000 * 4) tailMax = Math.Max(tailMax, Math.Abs(without[i])); }
            Ok(skipped > 300 && worst < 2e-4, "eco: silence is skipped (" + skipped + " blocks) and the sound is the same as always running (largest difference " + worst.ToString("0.00000") + ", echo tail " + tailMax.ToString("0.0000") + ")");
            var cache = new SoundCache(); for (int i = 0; i < 10; i++) cache["s" + i] = new float[4000000]; float[] got;
            Ok(cache.Floats <= SoundCache.MaxFloats && !cache.TryGetValue("s0", out got) && cache.TryGetValue("s9", out got), "cache: stays under its cap and drops the oldest first (" + (cache.Floats / 250000) + " MB)");
        }
        static void Ok(bool c, string n) { Console.WriteLine((c ? "PASS " : "FAIL ") + n); if (!c) fails++; }
        // JesseMode Pro: only a licence the server signed, for this computer, that has not run out, opens Pro; and the free plan's limits
        static void SignInPageChecks()
        {
            bool en = L.En; L.En = true; string g = Account.Page(true, false), dc = Account.Page(false, true); L.En = false; string ar = Account.Page(true, true); L.En = en;
            Ok(g.Contains("lang='en'") && g.Contains("with Google") && dc.Contains("Sign-in cancelled") && ar.Contains("dir='rtl'") && ar.Contains("Discord") && !ar.Contains("Google"), "sign-in page names the account and speaks the program's language");
        }
        static void ProChecks()
        {
            var ms = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            using (var key = new System.Security.Cryptography.RSACryptoServiceProvider(3072, new System.Security.Cryptography.CspParameters(24)))
            using (var other = new System.Security.Cryptography.RSACryptoServiceProvider(3072, new System.Security.Cryptography.CspParameters(24)))
            {
                key.PersistKeyInCsp = false; other.PersistKeyInCsp = false;
                string pub = key.ToXmlString(false), dev = "abc123";
                Func<byte[], string> u = b => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                Func<string, System.Security.Cryptography.RSACryptoServiceProvider, string> make = (json, k) => { var body = System.Text.Encoding.UTF8.GetBytes(json); return u(body) + "." + u(k.SignData(body, System.Security.Cryptography.CryptoConfig.MapNameToOID("SHA256"))); };
                string good = "{\"v\":1,\"u\":\"g_1\",\"id\":\"JM-ABCD-EFGH-JKMN\",\"pro\":true,\"p\":\"monthly\",\"s\":\"active\",\"src\":\"paddle\",\"end\":" + (ms + 86400000L * 30) + ",\"rn\":true,\"ref\":" + (ms + 86400000L * 7) + ",\"tr\":0,\"d\":\"" + dev + "\",\"iat\":" + ms + ",\"exp\":" + (ms + 86400000L * 5) + "}";
                var l = Pro.Check(make(good, key), dev, ms, pub);
                Ok(l != null && l.Pro && l.Plan == "monthly" && l.Id == "JM-ABCD-EFGH-JKMN" && l.Renews, "pro licence opens Pro");
                Ok(Pro.Check(make(good, key), "someone-else", ms, pub) == null, "pro licence works only on its own computer");
                Ok(Pro.Check(make(good, key), dev, ms + 86400000L * 6, pub) == null, "pro licence runs out without the server");
                Ok(Pro.Check(make(good, key), dev, ms - 86400000L, pub) == null, "pro licence refuses a clock turned back before it was made");
                Ok(Pro.Check(make(good, other), dev, ms, pub) == null, "pro licence signed by another key is refused");
                var t = make(good, key).Split('.'); var forged = u(System.Text.Encoding.UTF8.GetBytes(good.Replace("\"p\":\"monthly\"", "\"p\":\"lifetime\""))) + "." + t[1];
                Ok(Pro.Check(forged, dev, ms, pub) == null, "pro licence changed by hand is refused");
                Ok(Pro.Check("rubbish", dev, ms, pub) == null && Pro.Check("a.b", dev, ms, pub) == null && Pro.Check(null, dev, ms, pub) == null, "pro licence rubbish is refused");
                using (var small = new System.Security.Cryptography.RSACryptoServiceProvider(1024, new System.Security.Cryptography.CspParameters(24))) { small.PersistKeyInCsp = false; Ok(Pro.Check(make(good, small), dev, ms, small.ToXmlString(false)) == null, "pro licence needs a strong key"); }
            }
            var big = new VideoSet { Size = "2160", Fps = VideoSet.FpsList.Max() };
            var cap = Pro.Cap(big, false); Ok(cap.Size == "720" && cap.Fps <= 60 && big.Size == "2160", "free plan records at most 720p 60 FPS");
            var asScreen = new VideoSet { Size = "0" }; asScreen.Fix(); Ok(!VideoSet.Sizes.Contains("0") && VideoSet.Sizes.Contains(asScreen.Size) && VideoSet.Sizes.Contains(new VideoSet().Size) && asScreen.Size == new VideoSet().Size, "no same-as-screen: an old choice becomes a real size, " + asScreen.Size);
            Ok(VideoSet.Best(1600) == "1440" && VideoSet.Best(1080) == "1080" && VideoSet.Best(768) == "720" && VideoSet.Best(300) == "480" && VideoSet.Best(4320) == "2160", "the size a screen can fill");
            Ok(Pro.Cap(big, true).Size == "2160" && Pro.Cap(big, true).Fps == big.Fps, "pro records as set");
            Ok(Pro.LockedSize("2160") && Pro.LockedSize("1440") && Pro.LockedSize("1080") && !Pro.LockedSize("720") && !Pro.LockedSize("480") && !Pro.LockedSize("0"), "sizes above 720p are Pro");
            Ok(Pro.FreeFpsAt() >= 0 && VideoSet.FpsList[Pro.FreeFpsAt()] <= Pro.FreeFps && Array.IndexOf(VideoSet.Sizes, Pro.FreeHeight.ToString()) >= 0, "free fallbacks exist (720p and at most 60 FPS)");
            Ok(Pro.WheelCountFor(8, false) == 4 && Pro.WheelCountFor(8, true) == 8 && Pro.WheelCountFor(20, true) == 12 && Pro.WheelCountFor(3, false) == 3, "the free wheel holds 4 sounds");
            Ok(new Settings().Lang == "en", "a new install starts in English");
            Ok(string.Join(",", Library.SoundsFor(new Settings()).Select(x => x.Name)) == "Rizz,Bruh,Get Out,SpongeBob,Faaah", "a new install starts with five reactions");
            Ok(Library.SoundsFor(new Settings { StarterSounds = false }).Count == Library.Sounds().Count, "an older install keeps all its reactions");
            Ok(Pro.LibRoom(29, false) && !Pro.LibRoom(30, false) && Pro.LibRoom(50, true), "free: thirty reactions from the library");
            {
                var cs = Captions.Split(new[] { new Pro.CaptionSeg { s = 0, e = 4, t = "  one two three four five six seven eight nine ten  " }, new Pro.CaptionSeg { s = 4, e = 4.05, t = "too short" }, new Pro.CaptionSeg { s = 5, e = 9, t = "Hello there. How are you doing today my friend" }, new Pro.CaptionSeg { s = 10, e = 99, t = "last one" }, new Pro.CaptionSeg { s = 3, e = 3, t = "none" }, new Pro.CaptionSeg { s = 1, e = 2, t = "   " } }, 12);
                Ok(cs.Count == 5 && cs[0].T == "one two three four five six" && cs[1].T == "seven eight nine ten" && cs[2].T == "Hello there. How are you doing" && cs[3].T == "today my friend" && cs[4].T == "last one", "captions: long phrases are cut into short lines (" + string.Join("|", cs.ConvertAll(x => x.T)) + ")");
                bool inOrder = true; for (int i = 0; i + 1 < cs.Count; i++) if (cs[i].E > cs[i + 1].S + 1e-9 || cs[i].S >= cs[i].E) inOrder = false;
                Ok(inOrder && Math.Abs(cs[0].S) < 1e-9 && Math.Abs(cs[1].E - 4) < 0.4 && cs[cs.Count - 1].E <= 12.0001, "captions: lines follow each other without overlap, and stay inside the clip");
                var one = Captions.Split(new[] { new Pro.CaptionSeg { s = 10, e = 99, t = "last one" } }, 12); Ok(one.Count == 1 && one[0].E == 12, "captions: the last line stops where the clip stops");
                var cjk = Captions.Split(new[] { new Pro.CaptionSeg { s = 0, e = 6, t = "今天我们来看看这个游戏里最厉害的一个操作，你一定想不到。" } }, 10); Ok(cjk.Count >= 2 && cjk.TrueForAll(x => x.T.Length <= 14), "captions: a language without spaces is cut by letters (" + cjk.Count + ")");
                RectI cpA = Captions.Place(0), cpB = Captions.Place(1), cpC = Captions.Place(Captions.DefaultY), cpD = Captions.Place(5);
                Ok(cpA.T == 0 && cpB.B == Vertical.H && cpC.B == Vertical.H - Captions.Bottom && cpD.B == Vertical.H && cpC.B - cpC.T == Captions.H, "captions: the place stays inside the clip, the default is where it was (" + cpA.T + ", " + cpB.B + ", " + cpC.B + ")");
                Ok(Captions.IsRtl("مرحبا بكم") && Captions.IsRtl("123 שלום") && !Captions.IsRtl("Hello مرحبا") && !Captions.IsRtl("") && !Captions.IsRtl("你好"), "captions: Arabic and Hebrew are written right to left");
                var cr = Vertical.Crop(1280, 720, 0); var cm = Vertical.Crop(1280, 720, 0.5); var cl = Vertical.Crop(1280, 720, 1); var cn = Vertical.Crop(1080, 1920, 0.2);
                Ok(cr.L == 0 && cr.R == 405 && cm.L == 438 && cm.R == 843 && cl.L == 875 && cl.R == 1280 && cr.T == 0 && cr.B == 720, "zoom: the part that stays at the left, middle and right edge (" + cr.L + "-" + cr.R + ", " + cm.L + "-" + cm.R + ", " + cl.L + "-" + cl.R + ")");
                Ok(cn.L == 0 && cn.R == 1080 && cn.T == 0 && cn.B == 1920 && Vertical.Crop(1000, 1000, 5).R == 1000 && Vertical.Crop(1280, 720, double.NaN).L == 438, "zoom: a picture already 9:16 is not cut, and a wrong position is held in range");
                Ok(Pro.FreeLibSounds == 30 && Pro.FreeWheel == 4, "free: 30 library reactions, the wheel stays at 4");
            }
        }
        static double Dominant(float[] b, int from)
        {
            const int N = 16384; var re = new double[N]; var im = new double[N];
            for (int i = 0; i < N; i++) re[i] = b[from + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N));
            new Fft(N).Run(re, im, false); int best = 1;
            for (int k = 2; k < N / 2; k++) if (re[k] * re[k] + im[k] * im[k] > re[best] * re[best] + im[best] * im[best]) best = k;
            return best * 48000.0 / N;
        }
        static float[] VoiceLike(double f0, int n)
        {
            var x = new float[n]; double[] fs = { 600, 1100, 2500 };
            for (int h = 1; h * f0 < 6000; h++)
            {
                double a = 0.02; foreach (var f in fs) a += Math.Exp(-Math.Pow((h * f0 - f) / 180, 2));
                for (int i = 0; i < n; i++) x[i] += (float)(0.12 * a * Math.Sin(2 * Math.PI * h * f0 * i / 48000));
            }
            return x;
        }
        static void Run(VoiceChain c, float[] x) { var b = new float[480]; for (int i = 0; i + 480 <= x.Length; i += 480) { Array.Copy(x, i, b, 0, 480); c.Process(b, 480); Array.Copy(b, 0, x, i, 480); } }
        static double Rms(float[] x, int from) { double s = 0; for (int i = from; i < x.Length; i++) s += x[i] * x[i]; return Math.Sqrt(s / (x.Length - from)); }
        // fundamental by autocorrelation
        static double F0(float[] x, int from)
        {
            int best = 0; double bv = 0;
            for (int lag = 90; lag < 900; lag++) { double s = 0; for (int i = 0; i < 6000; i++) s += x[from + i] * x[from + i + lag]; s *= 1 - lag * 0.0002; if (s > bv) { bv = s; best = lag; } }
            return 48000.0 / best;
        }

        public static int Main(string[] args)
        {
            if (Environment.GetCommandLineArgs().Contains("--child")) { var ce = new Engine { OutId = "", Muted = true }; ce.StartAll(); Thread.Sleep(12000); return 0; }
            if (Environment.GetCommandLineArgs().Contains("--mixer")) { MixerLive(); return fails; }
            if (args.Contains("denoise")) { Denoise(args[1]); return fails; }
            if (args.Contains("cap")) { CapTests.Live(args[1]); return 0; }
            CapTests.Logic(Ok);
            CapTests.Clip(Ok);
            if (args.Contains("loop")) { Loopback(); return 0; }
            foreach (var semi in new[] { -12.0, -5, 4, 7, 12 })
            {
                var p = Prm.Defaults(); p[Prm.Pitch] = semi; var x = VoiceLike(160, 48000 * 2); double r0 = Rms(x, 20000); Run(new VoiceChain(p), x);
                double want = 160 * Math.Pow(2, semi / 12), got = F0(x, 40000);
                Ok(Math.Abs(got / want - 1) < 0.03, "pitch " + semi + " want " + want.ToString("0") + " got " + got.ToString("0"));
                double lv = Rms(x, 20000) / r0; Ok(lv > 0.45 && lv < 2, "level " + lv.ToString("0.00"));
            }
            // splitting a long sound: pieces small enough to send, covering all of it, and joined without a seam
            foreach (int sec in new[] { 1, 122, 123, 240, 271, SplitPieces.Longest, 600 })
            {
                int frames = sec * 48000 + 7; var plan = SplitPieces.Plan(frames); bool ok = plan[0][0] == 0 && plan[plan.Length - 1][0] + plan[plan.Length - 1][1] == frames;
                for (int i = 0; i < plan.Length; i++) { if (plan[i][1] > 123 * 48000) ok = false; if (i > 0 && plan[i][0] + 2 * 48000 != plan[i - 1][0] + plan[i - 1][1]) ok = false; }
                if (sec <= SplitPieces.Longest && plan.Length > 4) ok = false; // the server takes at most 4 pieces of one sound
                Ok(ok, "split " + sec + " s in " + plan.Length + " pieces");
            }
            { var src = VoiceLike(160, 48000 * 250); var whole = new float[src.Length]; foreach (var pc in SplitPieces.Plan(src.Length / 2)) SplitPieces.Put(whole, SplitPieces.Cut(src, pc), pc); double far = 0; for (int i = 0; i < src.Length; i++) far = Math.Max(far, Math.Abs(src[i] - whole[i])); Ok(far < 1e-5, "the pieces join into the same sound"); }
            Ok(SplitPieces.Inside("data:audio/mpeg;base64,AQID").SequenceEqual(new byte[] { 1, 2, 3 }) && SplitPieces.Inside("https://a.example/x.mp3") == null && SplitPieces.Inside(null) == null && SplitPieces.Inside("data:,x") == null, "a part inside the answer is read, a link is left a link");
            // the reactions wheel: the cancel place is at the bottom, the first reaction is the place nearest the top, and they go clockwise
            for (int wn = 3; wn <= 12; wn++)
            {
                var wa = WheelMath.Angles(wn); double wstep = 2 * Math.PI / (wn + 1); Func<double, double> norm = x => ((x % (2 * Math.PI)) + 2 * Math.PI) % (2 * Math.PI);
                Ok(Math.Abs(norm(wa[wn]) - Math.PI / 2) < 1e-9, "wheel " + wn + ": cancel at the bottom");
                Ok(Math.Abs(Math.IEEERemainder(wa[0] + Math.PI / 2, 2 * Math.PI)) <= wstep / 2 + 1e-9, "wheel " + wn + ": first reaction at the top");
                Ok(wa.Select(norm).Select(x => Math.Round(norm(x - Math.PI / 2) / wstep) % (wn + 1)).Distinct().Count() == wn + 1, "wheel " + wn + ": every place used once");
                bool cw = true; for (int i = 1; i < wn; i++) { double d = norm(wa[i] - wa[i - 1]); if (Math.Abs(d - wstep) > 1e-9 && Math.Abs(d - 2 * wstep) > 1e-9) cw = false; }
                Ok(cw, "wheel " + wn + ": clockwise in order");
            }
            var allV = Library.Voices(); Ok(!allV.Any(v => v.Id.StartsWith("ag_")), "no game character voices");
            Ok(allV.Select(v => v.Id).Distinct().Count() == allV.Count && allV.All(v => Library.Cats.Contains(v.Cat)), "voice ids unique, every voice in a category");
            ProChecks(); SignInPageChecks(); RingChecks(); BreathChecks(); TapChecks(); EcoChecks(); GameChecks();
            { var pst = new Perf.Stat(); pst.Add(1); pst.Add(3); pst.Add(30); var ptt = new Perf.Stat(); pst.Take(ptt); Ok(ptt.Count == 3 && ptt.Over2 == 2 && ptt.Over20 == 1 && ptt.Max == 30 && pst.Count == 0, "perf: statistics add up and reset"); }
            foreach (var v in Library.Voices())
            {
                var x = VoiceLike(140, 48000 * 3); double r0 = Rms(x, 0); var sw = System.Diagnostics.Stopwatch.StartNew(); Run(new VoiceChain(v.P), x);
                bool bad = x.Any(s => float.IsNaN(s) || float.IsInfinity(s)); double r = Rms(x, 48000) / r0, pk = x.Max(s => Math.Abs(s));
                Ok(!bad && r > 0.12 && r < 4, "voice " + v.Id + " rms x" + r.ToString("0.00") + " peak " + pk.ToString("0.00") + " cpu " + (sw.ElapsedMilliseconds / 30.0).ToString("0.0") + "%");
            }
            foreach (var d in Prm.Defs.Select((q, i) => i))
                foreach (var val in new[] { Prm.Defs[d].Min, Prm.Defs[d].Max })
                {
                    var p = Prm.Defaults(); p[Prm.RingMix] = 50; p[Prm.EchoMix] = 50; p[Prm.VibDepth] = 100; p[Prm.TremDepth] = 50; p[d] = val; var x = VoiceLike(200, 24000); Run(new VoiceChain(p), x);
                    if (x.Any(s => float.IsNaN(s) || Math.Abs(s) > 60)) Ok(false, "extreme param " + d + "=" + val);
                }
            string rdir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "assets", "reactions"); var ids = Library.Sounds().Select(s => s.Id).ToList();
            var cd = new float[96000]; for (int i = 0; i < cd.Length; i++) cd[i] = 0.5f; var cl = Sound.Clip(cd, 0.25, 0.75); Ok(cl.Length == 48000 && cl[24000] == 0.5f && cl[0] == 0 && Sound.Clip(cd, 0, 0) == cd && Sound.Clip(cd, 0.5, 0.5).Length == 96000, "trim clip");
            Ok(ids.Count == 36 && ids.Distinct().Count() == 36 && Directory.GetFiles(rdir, "*.mp3").Length == 36, "36 built-in reactions");
            foreach (var s in Library.Sounds()) { var a = Decoder.Load(Path.Combine(rdir, s.Id + ".mp3")); Ok(a.Length > 4800 && !a.Any(float.IsNaN) && a.Max() > 0.05, "sound " + s.Id + " " + (a.Length / 96000.0).ToString("0.0") + "s"); }

            Settings.Dir = Path.Combine(Path.GetTempPath(), "JesseModeTest" + Guid.NewGuid().ToString("N"));
            var st = new Settings(); st.CustomVoices.Add(new Voice { Id = "u1", Name = "تجربة", Icon = "🎙", Cat = "أصواتي", Custom = true, P = Prm.Defaults() }); st.MicGain = 133; st.Save(); st.Save();
            var l = Settings.Load(); Ok(l.MicGain == 133 && l.CustomVoices.Count == 1 && l.CustomVoices[0].Name == "تجربة" && l.Hotkeys.Count == 9 && l.Hotkeys.Any(h => h.Action == "act:wheel" && h.Mods == 1 && h.Vk == 0x58) && !l.Hotkeys.Any(h => h.Action == "act:moments") && l.Notices && Upgraded() && l.Rec.Fps == 60 && l.Cross.Color == "#00FF66", "settings roundtrip");
            Ok(Mixer.Follow(50, 60, 50) == 40 && Mixer.Follow(50, 40, 55) == 65 && Mixer.Follow(5, 80, 60) == 0 && Mixer.Follow(95, 60, 80) == 100, "MASTER moves a channel by the same amount");
            Ok(Mixer.Follow(80, 50, 0) == 0 && Mixer.Follow(0, 99, 100) == 100 && Mixer.Follow(0, 0, 100) == 100, "MASTER at 0 silences all, at 100 fills all");
            { // one line of the + changed on its own leaves the other three alone
                var x = new CrossSet { Outline = 0 }; Func<int, int, bool> lit = delegate(int dx, int dy) { using (var b = CrossArt.Draw(x)) return Math.Abs(dx) < b.Width / 2 && Math.Abs(dy) < b.Height / 2 && b.GetPixel(b.Width / 2 + dx, b.Height / 2 + dy).A > 0; };
                Ok(lit(0, -6) && lit(0, 6) && !lit(0, 20), "crosshair: four equal lines");
                x.Arm(1, true).Length = 20; Ok(lit(0, -20) && !lit(0, 20) && !lit(20, 0) && !lit(-20, 0), "crosshair: one line longer");
                x.Up.Off = true; Ok(!lit(0, -6) && lit(0, 6) && lit(6, 0) && lit(-7, 0), "crosshair: one line hidden");
                var y = new CrossSet(); y.Take(x); y.Up.Off = false; Ok(x.Up.Off && y.Up.Length == 20 && y.Down == null, "crosshair: a copy has its own lines");
                y.Take(new CrossSet()); Ok(y.Up == null, "crosshair: a ready shape resets the lines");
            }
            File.WriteAllText(Path.Combine(Settings.Dir, "settings.json"), "{broken"); Ok(Settings.Load().MicGain == 133, "broken settings: previous save used"); File.WriteAllText(Path.Combine(Settings.Dir, "settings.json.bak"), "{broken"); Ok(Settings.Load().MicGain == 100, "both broken: clean start");
            string wav = Path.Combine(Settings.Dir, "t.wav"); WriteWav(wav, 44100, 1);
            var dec = Decoder.Load(wav); Ok(Math.Abs(dec.Length / 96000.0 - 1) < 0.02, "decode wav 44.1k mono " + dec.Length); Ok(Math.Abs(Dominant(Left(dec), 8000) - 440) < 5, "decoded pitch");
            foreach (var mp in new[] { @"C:\Windows\Media\Alarm01.wav" }) if (File.Exists(mp)) Ok(Decoder.Load(mp).Length > 96000, "decode " + mp);
            // convert to MP3 (One Sound's button): the sound comes back the same length, from a WAV and from a video when one is on this PC
            string recs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "JesseMode", "Recordings");
            foreach (var cv in new[] { wav, Directory.Exists(recs) ? Directory.GetFiles(recs, "*.mp4").FirstOrDefault() : null })
            {
                if (cv == null) continue; string mo = Path.Combine(Settings.Dir, "conv-test.mp3"); double last = 0;
                Decoder.ToMp3(cv, mo, 192, delegate(double p) { last = p; }, delegate { return false; });
                var mback = Decoder.Load(mo, 0); var morig = Decoder.Load(cv, 0); File.Delete(mo);
                Ok(Math.Abs(mback.Length - morig.Length) < 48000 * 2 / 5 && !mback.Any(float.IsNaN), "mp3 convert " + Path.GetFileName(cv) + " " + morig.Length / 96000.0 + "s -> " + mback.Length / 96000.0 + "s, progress " + last);
            }
            // white noise: made fresh with the recording's colour; the recording's level in each ear, the ears independent, no two blocks alike
            {
                var t0 = DateTime.UtcNow; var n1 = Engine.NoiseBlock(1); double ms = (DateTime.UtcNow - t0).TotalMilliseconds; var n2 = Engine.NoiseBlock(2);
                double ql = 0, qr = 0, lr = 0, same = 0; int fr = n1.Length / 2;
                for (int i = 0; i < fr; i++) { ql += n1[2 * i] * n1[2 * i]; qr += n1[2 * i + 1] * n1[2 * i + 1]; lr += n1[2 * i] * n1[2 * i + 1]; same += n1[2 * i] * n2[2 * i]; }
                double rl = Math.Sqrt(ql / fr), rr = Math.Sqrt(qr / fr), corr = lr / fr / (rl * rr), cross = same / fr / (rl * rl);
                Ok(Math.Abs(rl - 0.189) < 0.01 && Math.Abs(rr - 0.186) < 0.01 && Math.Abs(corr) < 0.1 && Math.Abs(cross) < 0.1 && !n1.Any(float.IsNaN) && ms < 3000,
                    "noise block rms " + rl.ToString("0.000") + "/" + rr.ToString("0.000") + " L-R corr " + corr.ToString("0.000") + " vs other block " + cross.ToString("0.000") + " made in " + ms.ToString("0") + " ms");
                var raw = new byte[n1.Length * 4]; Buffer.BlockCopy(n1, 0, raw, 0, raw.Length); File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "jesse-noise-test.f32"), raw);
            }
            // the shortcuts a new install starts with
            Ok(string.Join(" ", Settings.DefaultHotkeys().Select(h => h.Action.Substring(4) + ":" + h.Mods + "-" + h.Vk)) == "rec:3-82 pause:3-80 mute:1-77 wheel:1-88 hear-save:1-67 hear-play:1-86 clip:1-90 bubble:2-9 shot:2-20", "default shortcuts");
            // Ctrl + Alt alone: runs when let go with nothing else pressed; the wheel runs while it is held
            {
                var c = new Chord();
                Ok(!c.Step(true, false, false, 0) && !c.Step(true, false, false, 500) && c.Step(false, false, false, 600) && !c.Step(false, false, false, 700), "Ctrl+Alt runs once, on release");
                Ok(!c.Step(true, false, false, 0) && !c.Step(true, true, false, 30) && !c.Step(true, false, false, 60) && !c.Step(false, false, false, 90), "Ctrl+Alt+key is not Ctrl+Alt");
                Ok(!c.Step(true, false, true, 0) && !c.Step(true, false, true, 100) && c.Step(true, false, true, 220) && !c.Step(true, false, true, 400) && !c.Step(false, false, true, 500), "held Ctrl+Alt runs once while held");
                Ok(!c.Step(true, false, true, 0) && !c.Step(true, true, true, 100) && !c.Step(true, false, true, 400) && !c.Step(false, false, true, 500), "a quick Ctrl+Alt+key never opens the wheel");
            }
            // the first-run tour: its steps, and where the bubble goes next to what it points at
            {
                var ts = Tour.Steps;
                Ok(ts.Length == 17 && ts[9].Target == "NavSounds" && ts[10].Target == "tip:wheel" && ts[10].Text.Contains("{0}") && ts[0].Target == "NavVoices" && ts[1].Target == "voice:giant" && ts[3].Target == "BarPower" && ts[5].Target == "mic:set" && ts[6].Target == "mic:test" && ts[8].Target == "mic:after" && ts[11].Target == "NavPlayers" && ts[14].Target == "NavMix" && ts[16].Target == "NavSettings" && ts.All(x => x.Text.Length > 0), "tour has the 17 steps in order, the wheel tip after Reactions");
                Tour.Side sd;
                var b1 = Tour.Place(new Tour.Box { X = 1100, Y = 100, W = 44, H = 44 }, 300, 120, 1200, 800, out sd); // a side-bar icon at the right edge
                Ok(sd == Tour.Side.Left && b1.X + b1.W <= 1100 - 14 + 0.01 && b1.Y >= 8, "tour bubble goes left of a right-edge icon");
                var b2 = Tour.Place(new Tour.Box { X = 8, Y = 740, W = 1184, H = 52 }, 300, 120, 1200, 800, out sd); // the full-width bottom bar
                Ok(sd == Tour.Side.Above && b2.Y + b2.H <= 740 - 14 + 0.01, "tour bubble goes above the bottom bar");
                var b3 = Tour.Place(new Tour.Box(), 300, 120, 1200, 800, out sd);
                Ok(sd == Tour.Side.None && Math.Abs(b3.X - 450) < 0.01 && Math.Abs(b3.Y - 340) < 0.01, "tour bubble centred when the target is missing");
                var b4 = Tour.Place(new Tour.Box { X = 20, Y = 5, W = 40, H = 20 }, 300, 120, 400, 300, out sd); // small window, target near a corner
                Ok(b4.X >= 8 && b4.Y >= 8 && b4.X + b4.W <= 392 && b4.Y + b4.H <= 292, "tour bubble stays inside the window");
            }
            // 9:16 clip: the rules
            {
                double va, vb;
                Vertical.Range(70, true, out va, out vb); Ok(va == 40 && vb == 70, "9x16: moment range");
                Vertical.Range(20, true, out va, out vb); Ok(va == 0 && vb == 20, "9x16: short moment range");
                Vertical.Range(100, false, out va, out vb); Ok(va == 70 && vb == 100, "9x16: recording range");
                Vertical.Range(2, false, out va, out vb); Ok(va == 0 && vb == 2, "9x16: tiny file range");
                Ok(Vertical.IsMoment(@"C:\x\Moment 2026-12-10 21-04-33.mp4") && !Vertical.IsMoment(@"C:\x\JesseMode 1.mp4"), "9x16: moment name");
                Ok(Vertical.IsVertical(@"C:\x\Moment 1 9x16.mp4") && Vertical.IsVertical(@"C:\x\Moment 1 9x16 (3).mp4") && !Vertical.IsVertical(@"C:\x\Moment 1.mp4"), "9x16: vertical name");
                var vd = Path.Combine(Path.GetTempPath(), "jv9x16"); Directory.CreateDirectory(vd); var vsrc = Path.Combine(vd, "Moment 1.mp4");
                foreach (var f in Directory.GetFiles(vd)) File.Delete(f);
                Ok(Vertical.OutName(vsrc) == Path.Combine(vd, "Moment 1 9x16.mp4"), "9x16: out name");
                File.WriteAllText(Path.Combine(vd, "Moment 1 9x16.mp4"), "x"); Ok(Vertical.OutName(vsrc) == Path.Combine(vd, "Moment 1 9x16 (2).mp4") && File.ReadAllText(Path.Combine(vd, "Moment 1 9x16.mp4")) == "x", "9x16: name taken");
                Ok(Vertical.Bitrate(30) == 10000000 && Vertical.Bitrate(60) == 14000000, "9x16: bit rate");
                Ok(Vertical.OutFps(120) == 60 && Vertical.OutFps(144) == 60 && Vertical.OutFps(60) == 60 && Vertical.OutFps(59.94) == 60 && Vertical.OutFps(30) == 30 && Vertical.OutFps(24) == 24, "9x16: at most 60 frames a second");
                { long slot = -1; int kept = 0; for (int f = 0; f < 120; f++) if (Vertical.Due(f * 10000000L / 120, 60, ref slot)) kept++; Ok(kept == 60, "9x16: 120 fps keeps every other frame (" + kept + ")"); }
                { long slot = -1; int kept = 0; for (int f = 0; f < 144; f++) if (Vertical.Due(f * 10000000L / 144, 60, ref slot)) kept++; Ok(kept == 60, "9x16: 144 fps keeps 60 a second (" + kept + ")"); }
                { long slot = -1; int kept = 0; for (int f = 0; f < 60; f++) if (Vertical.Due(f * 10000000L / 60, 60, ref slot)) kept++; Ok(kept == 60, "9x16: 60 fps keeps every frame (" + kept + ")"); }
            }
            // video edit: the rules
            {
                Func<double[], List<VideoEdit.Span>> sp = delegate(double[] x) { var sl = new List<VideoEdit.Span>(); for (int i = 0; i + 1 < x.Length; i += 2) sl.Add(new VideoEdit.Span { A = x[i], B = x[i + 1] }); return sl; };
                Func<List<VideoEdit.Span>, string> show = delegate(List<VideoEdit.Span> sl) { return string.Join(",", sl.Select(s => s.A + "-" + s.B)); };
                Ok(show(VideoEdit.Keep(10, sp(new double[] { 2, 5 }))) == "0-2,5-10", "keep: one middle cut (" + show(VideoEdit.Keep(10, sp(new double[] { 2, 5 }))) + ")");
                Ok(show(VideoEdit.Keep(10, sp(new double[] { 2, 5, 4, 7, 7, 8 }))) == "0-2,8-10", "keep: overlapping cuts merge (" + show(VideoEdit.Keep(10, sp(new double[] { 2, 5, 4, 7, 7, 8 }))) + ")");
                Ok(show(VideoEdit.Keep(10, sp(new double[] { 0, 1, 9, 10 }))) == "1-9" && show(VideoEdit.Keep(10, sp(new double[] { -3, 1, 9, 14 }))) == "1-9", "keep: trims at the edges");
                var none = VideoEdit.Keep(10, sp(new double[] { 0, 10 })); Ok(none.Count == 0 && VideoEdit.Total(none) == 0 && VideoEdit.Total(VideoEdit.Keep(10, sp(new double[] { 2, 5 }))) == 7, "keep: everything deleted");
                Ok(VideoEdit.OutName(@"C:\nowhere-jv\a.mp4", true) == @"C:\nowhere-jv\a معدل.mp4" && VideoEdit.OutName(@"C:\nowhere-jv\a.mp4", false) == @"C:\nowhere-jv\a edits.mp4", "edit: names");
                string ed = Path.Combine(Path.GetTempPath(), "jvedit"); Directory.CreateDirectory(ed); File.WriteAllText(Path.Combine(ed, "a edits.mp4"), "x");
                Ok(VideoEdit.OutName(Path.Combine(ed, "a.mp4"), false) == Path.Combine(ed, "a edits (2).mp4"), "edit: name taken");
                Ok(VideoEdit.Bitrate(100000000, 10) == 50000000 && VideoEdit.Bitrate(5000000, 10) == 4000000 && VideoEdit.Bitrate(25000000, 10) == 20000000 && VideoEdit.Bitrate(1000, 0) == 4000000, "edit: bit rate");
                Func<RectI, bool> even = delegate(RectI r) { return r.L % 2 == 0 && r.T % 2 == 0 && r.R % 2 == 0 && r.B % 2 == 0 && r.L >= 0 && r.T >= 0 && r.R <= 1080 && r.B <= 1920; };
                var f1 = Vertical.Fit(1920, 1080); Ok(f1.L == 0 && f1.R == 1080 && f1.B - f1.T == 608 && f1.T == 656, "9x16: 16:9 fits the width");
                var f2 = Vertical.Fit(1366, 768); var f3 = Vertical.Fit(2560, 1080); var f4 = Vertical.Fit(1080, 1920); var f5 = Vertical.Fit(1000, 1000);
                Ok(even(f1) && even(f2) && even(f3) && even(f4) && even(f5) && f4.L == 0 && f4.T == 0 && f4.R == 1080 && f4.B == 1920 && f5.R - f5.L == 1080 && f5.B - f5.T == 1080, "9x16: odd sizes fit whole and even");
                var c1 = Vertical.Cover(96, 54); Ok(c1.T == 0 && c1.B == 54 && Math.Abs((c1.R - c1.L) - 30) <= 1 && Math.Abs(c1.L + c1.R - 96) <= 1, "9x16: cover crops the middle");
                var m1 = Vertical.Mark(300, 40); Ok(m1.L == 390 && m1.R == 690 && m1.B == 1800 && m1.T == 1760, "9x16: watermark place");
            }
            // problem reports and the start announcement: the parts that need no server
            {
                var rb = Support.ReportBody("dev1", "قال \"مرحبا\"\nسطر", "", "4.3.5", "Windows 11");
                Ok(rb.Contains("\"text\":\"قال \\\"مرحبا\\\"\\u000aسطر\"") && rb.Contains("\"device\":\"dev1\"") && rb.Contains("\"version\":\"4.3.5\"") && !rb.Contains("\"log\""), "report body is JSON");
                var px = new System.Windows.Media.Imaging.WriteableBitmap(1, 1, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null);
                var enc = new System.Windows.Media.Imaging.JpegBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(px)); var ms = new MemoryStream(); enc.Save(ms);
                var good = Support.Image("data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray()));
                Ok(Support.Image("data:junk") == null && Support.Image(null) == null && Support.Image("data:image/jpeg;base64,AAAA") == null && good != null && good.PixelWidth == 1, "announcement image: a good one shows, a broken one is ignored");
            }
            // white noise as it really plays (the engine's own Mix, 40 s, about real time): it starts, and no second of it ever comes back
            {
                var ne = new Engine { NoiseOn = true, NoiseVol = 0.5f }; int nch = 4800; var mic = new float[nch]; var buf = new float[nch * 2]; var outL = new List<float>();
                var clock = System.Diagnostics.Stopwatch.StartNew(); double heardMs = -1;
                for (int k = 0; k < 400; k++) { ne.Mix(mic, buf, nch, false); for (int i = 0; i < nch; i++) outL.Add(buf[2 * i]); if (heardMs < 0 && buf[0] != 0) heardMs = clock.Elapsed.TotalMilliseconds; Thread.Sleep(5); }
                int start = outL.FindIndex(v => v != 0); var x = outL.ToArray(); double worst = 0; string at = "";
                foreach (int lag in new[] { 524288, 500288, 476288, 1048576, 1000576 }) // a block's length, a block less the blend, and twice each
                    for (int a = start + 96000; a + lag + 48000 <= x.Length; a += 48000)
                    {
                        double sxy = 0, sxx = 0, syy = 0; for (int i = 0; i < 48000; i++) { sxy += x[a + i] * x[a + lag + i]; sxx += x[a + i] * x[a + i]; syy += x[a + lag + i] * x[a + lag + i]; }
                        double c = Math.Abs(sxy / Math.Sqrt(sxx * syy + 1e-30)); if (c > worst) { worst = c; at = (a / 48000.0).ToString("0") + "s+" + (lag / 48000.0).ToString("0.0") + "s"; }
                    }
                Ok(start >= 0 && heardMs >= 0 && heardMs < 1500 && worst < 0.3, "noise heard after " + heardMs.ToString("0") + " ms and never repeats: most alike 1 s pair " + worst.ToString("0.00") + " at " + at);
            }
            // Last word: 3 s of silence, 1 s of tone, 2 s of silence → trimmed to the tone with 0.2 s each side, saved and read back
            var heard = new float[6 * 96000]; for (int i = 3 * 48000; i < 4 * 48000; i++) heard[2 * i] = heard[2 * i + 1] = 0.3f * (float)Math.Sin(i * 2 * Math.PI * 440 / 48000);
            var cut = HeardFiles.Trim(heard); Ok(cut != null && Math.Abs(cut.Length / 96000.0 - 1.4) < 0.01, "heard trim " + (cut == null ? 0 : cut.Length / 96000.0));
            Ok(HeardFiles.Trim(new float[96000]) == null, "heard silence is not saved");
            string hw = Path.Combine(Settings.Dir, "heard-test.wav"); HeardFiles.Save(hw, cut); var heardBack = Decoder.Load(hw); File.Delete(hw);
            Ok(Math.Abs(heardBack.Length - cut.Length) < 100 && Math.Abs(Dominant(Left(heardBack), 8000) - 440) < 5, "heard wav round trip");
            var shp = HeardFiles.Shape(cut, 14); Ok(shp.Length == 14 && shp.Max() == 1 && shp[0] < 0.1, "heard shape");
            string junk = Path.Combine(Settings.Dir, "j.mp3"); File.WriteAllText(junk, "not audio"); bool threw = false; try { Decoder.Load(junk); } catch (InvalidOperationException) { threw = true; } Ok(threw, "junk file rejected");
            var lo = new Settings { MicId = "m1", FirstRunDone = true, MicVol = 40, Lang = "en" }; lo.Channels.Add(new Channel { Id = "game", Vol = 30, Dev = "d1" }); lo.UserSounds.Add(new Sound { Id = "s1", Name = "x", File = "s1.mp3", Img = "i1.png" });
            byte[] port = lo.Portable(); var back = Settings.Parse(port); Ok(back.MicId == "" && back.Channels[0].Dev == "" && back.Channels[0].Vol == 30 && back.MicVol == 40 && back.Lang == "en" && back.Files().Count == 2 && lo.MicId == "m1" && lo.Channels[0].Dev == "d1", "account copy has no device ids"); Ok(Account.Md5(port) == Account.Md5(back.Portable()), "account copy is stable");
            back.TakeLocal(lo); Ok(back.MicId == "m1" && back.Channels[0].Dev == "d1", "restore keeps this pc's devices");
            BackupTest(); NameTest();
            var chimes = new[] { "mic-on", "mic-off", "rec", "stop", "pause", "play", "clip", "saved", "shot" }.Select(x => Chime.Wav(x, 100)).ToList();
            Ok(chimes.All(x => { int pk = 0; for (int i = 44; i < x.Length; i += 2) pk = Math.Max(pk, Math.Abs((int)BitConverter.ToInt16(x, i))); return pk > 6000 && pk < 32000 && x.Length < 44100 * 2; }) && chimes.Select(Convert.ToBase64String).Distinct().Count() == 9 && Chime.Wav("?", 100) == null, "alert sounds differ and are loud enough");
            Ok(Account.MayPay(null) && Account.MayPay("microsoft") && !Account.MayPay("discord") && !Account.MayPay("other") && !new Account().CanPay, "only Google and Microsoft accounts can buy Pro");
            Ok(Account.ValidDiscord("123456789012345678") && !Account.ValidDiscord("12") && !Account.ValidDiscord("1234567890123456x8") && Account.Picture("12", "a_b1") == "https://cdn.discordapp.com/avatars/12/a_b1.png?size=128" && Account.Picture("12", "../x") == null && Account.Picture("12", null) == null, "discord checks");
            Ok(Account.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk") == "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", "PKCE example from RFC 7636");
            Ok(Account.Q("GET /?state=a1&code=4%2Fx HTTP/1.1", "code") == "4/x" && Account.Q("GET /favicon.ico HTTP/1.1", "code") == null, "sign-in reply"); Ok(!Account.ValidClient(new byte[] { 1 }) && Account.ValidClient(System.Text.Encoding.UTF8.GetBytes("{\"installed\":{\"client_id\":\"a\"}}")), "client file check");
            var mx = new Mixer { Visible = true }; mx.Start(); Thread.Sleep(2500); Console.WriteLine("   master " + mx.MasterVol + " apps: " + string.Join(", ", mx.Apps.Select(q => q.Exe + (q.Capture ? "(mic)" : "") + "=" + q.Ch))); Ok(mx.MasterVol >= 0 && mx.Apps != null, "mixer scan"); mx.Dispose();
            Directory.Delete(Settings.Dir, true);

            // ring: two clocks 0.1% apart for 60 s, no dropouts
            var ring = new SyncRing(); var inb = new float[480]; var ob = new float[480]; for (int i = 0; i < 480; i++) inb[i] = 1; double phase = 0; int zeros = 0;
            for (int k = 0; k < 6000; k++) { ring.Write(inb, 480); phase += 1.001; while (phase >= 1) { phase -= 1; ring.Read(ob, 480); if (k > 20) zeros += ob.Count(z => z == 0); } }
            Ok(zeros == 0, "clock drift dropouts " + zeros);

            // engine processing: toggling & NaN mic
            var e = new Engine(); VoiceChain ch = null; bool on = false, fi = false; float ge = 0, gg = 1; bool okp = true;
            for (int k = 0; k < 300; k++) { var b = VoiceLike(150, 480); if (k == 50) b[5] = float.NaN; e.VoiceOn = k % 7 > 3; if (k % 5 == 0) e.SetVoice(Library.Voices()[k % 30].P); e.ProcessMic(b, 480, ref ch, ref on, ref fi, ref ge, ref gg); if (b.Any(float.IsNaN)) okp = false; }
            Ok(okp, "voice switching");
            e.Play("a", Synth.Make("b_boom"), 3); var mix = new float[960]; e.Mix(new float[480], mix, 480, true); Ok(mix.Max() > 0 && mix.Max() <= 1, "mix limiter"); e.StopSounds();

            // real devices: silent output path, live 2.5 s
            Console.WriteLine("-- devices"); foreach (var d in Devices.List(0)) Console.WriteLine("   out: " + d.Name); foreach (var d in Devices.List(1)) Console.WriteLine("   mic: " + d.Name);
            // One Sound's editing tools
            {
                var tone = new float[48000 * 2]; for (int i = 0; i < 48000; i++) tone[2 * i] = tone[2 * i + 1] = (float)(0.5 * Math.Sin(2 * Math.PI * 440 * i / 48000.0));
                Ok(MixFx.Apply(tone, new MixEdit(), true) == tone, "mix: no tools gives the sound back as it is");
                Ok(MixFx.Apply(tone, new MixEdit { Speed = 2 }, true).Length == tone.Length / 2, "mix: double speed halves the length");
                var up = MixFx.Apply(tone, new MixEdit { Pitch = 12 }, true); float pk = 0; for (int i = 20000; i < 40000; i++) pk = Math.Max(pk, Math.Abs(up[2 * i]));
                Ok(up.Length == tone.Length && pk > 0.2f, "mix: pitch keeps the length and the sound");
                var rv = new float[] { 1, 2, 3, 4, 5, 6 }; MixFx.Flip(rv); Ok(rv[0] == 5 && rv[1] == 6 && rv[4] == 1, "mix: reverse");
                var nq = new float[] { 0.1f, -0.2f }; MixFx.Loudest(nq); Ok(Math.Abs(nq[1] + 0.98f) < 1e-4, "mix: normalize to the top");
                var fd = (float[])tone.Clone(); MixFx.Fade(fd, 0.5, 0); Ok(fd[0] == 0 && Math.Abs(fd[2 * 47999] - tone[2 * 47999]) < 1e-6, "mix: fade in");
                var ec = MixFx.Apply(tone, new MixEdit { Echo = 50 }, true); Ok(ec.Length > tone.Length, "mix: echo gets room to die away");
            }
            foreach (var d in Devices.List(0))
            {
                var en = new Engine { OutId = d.Id, Muted = true }; en.StartAll(); Thread.Sleep(2500);
                Ok(en.OutStatus == null && en.RenderedFrames > 90000 && en.RenderedFrames < 150000, "live out " + d.Name + " frames " + en.RenderedFrames + " " + en.OutStatus);
                Console.WriteLine("   mic frames " + en.CapturedFrames + " " + en.MicStatus); en.Dispose();
            }
            foreach (var d in Devices.List(1)) { var en = new Engine { MicId = d.Id, OutId = "none", Muted = true }; en.StartAll(); for (int w = 0; w < 50 && en.CapturedFrames == 0; w++) Thread.Sleep(100); /* a Bluetooth microphone needs a moment to switch to hands-free */ long f0 = en.CapturedFrames; Thread.Sleep(2000); long got = en.CapturedFrames - f0; Ok(en.MicStatus == null && got > 60000, "live mic " + d.Name + " frames " + got + " at " + en.DevRate + " Hz " + en.MicStatus); en.Dispose(); }
            var bogus = new Engine { MicId = "{0.0.1.00000000}.{00000000-0000-0000-0000-000000000000}", OutId = "none" }; bogus.StartAll(); Thread.Sleep(500); Ok(bogus.MicStatus != null, "missing device reported: " + bogus.MicStatus); bogus.Dispose();
            Console.WriteLine(fails == 0 ? "ALL OK" : fails + " FAILED"); return fails;
        }
        // Speech (a wav file) plus a fan, hum and key clicks through the microphone chain
        static void Denoise(string wav)
        {
            var sp = Left(Decoder.Load(wav)); var rnd = new Random(3); int lead = 96000, n = sp.Length + lead + 144000; var noise = new float[n]; float br = 0;
            for (int i = 0; i < n; i++) { float wn = (float)(rnd.NextDouble() * 2 - 1); br += (wn - br) * .1f; noise[i] = br * .06f + wn * .008f; }
            var keys = new float[n]; for (int k = 20000; k + 2000 < n; k += 9000) for (int i = 0; i < 1200; i++) keys[k + i] = (float)((rnd.NextDouble() * 2 - 1) * .25 * Math.Exp(-i / 150.0));
            var speech = new float[n]; Array.Copy(sp, 0, speech, lead, sp.Length);
            foreach (var kind in new[] { "clean", "fan", "hum", "keys" })
            {
                var m = new float[n]; for (int i = 0; i < n; i++) m[i] = speech[i] + (kind == "fan" ? noise[i] : kind == "hum" ? .006f * (float)Math.Sin(2 * Math.PI * 100 * i / 48000) + (float)rnd.NextDouble() * .001f : kind == "keys" ? keys[i] : 0);
                foreach (var mode in new[] { "ai60", "ai100", "bg", "impact" })
                {
                    var s = new MicSet { AiOn = mode[0] == 'a', Ai = mode == "ai100" ? 100 : 60, BgOn = mode == "bg", ImpactOn = mode == "impact", Impact = 100, Bg = 60 };
                    var sw = System.Diagnostics.Stopwatch.StartNew(); var o = Engine.Render(m, s, false); double cpu = sw.ElapsedMilliseconds / (n / 48.0) * 100;
                    double before = Rms(Cut(m, n - 96000, n), 0), after = Rms(Cut(o, n - 96000, n), 0), b0 = Rms(Cut(m, 24000, lead), 0), a0 = Rms(Cut(o, 24000, lead), 0), best = 0; int lag = 0;
                    for (int d = 0; d <= 1500; d += 10) { double c = 0, a = 0, b = 0; for (int i = lead + 1500; i < n; i += 3) { c += o[i] * speech[i - d]; a += o[i] * o[i]; b += speech[i - d] * speech[i - d]; } c /= Math.Sqrt(a * b + 1e-12); if (c > best) { best = c; lag = d; } }
                    double gain = Rms(Cut(o, lead, n), 0) / Rms(Cut(speech, lead, n), 0); bool bad = o.Any(q => float.IsNaN(q));
                    Console.WriteLine(kind + " " + mode + ": noise " + (kind == "clean" ? "-" : (20 * Math.Log10((after + 1e-9) / before)).ToString("0.0") + " dB (start " + (20 * Math.Log10((a0 + 1e-9) / b0)).ToString("0.0") + ")") + "  speech match " + best.ToString("0.000") + " level x" + gain.ToString("0.00") + " delay " + (lag / 48.0).ToString("0.0") + " ms cpu " + cpu.ToString("0.0") + "%" + (bad ? " NaN" : "")); if (bad) fails++;
                }
            }
            // odd block sizes must lose nothing, gate, compressor, equalizer curve
            Func<int, float> tone0 = delegate(int i) { return speech[i] + .05f * (float)Math.Sin(i * .03); }; foreach (int bs in new[] { 441, 160, 1000, 480 }) { var fx = new MicFx(); fx.Set(new MicSet { BgOn = true, Bg = 0, EqOn = false }); var ms = fx.Begin(); var b = new float[bs]; int zero = 0; for (int i = lead; i + bs < n; i += bs) { for (int z = 0; z < bs; z++) b[z] = tone0(i + z); fx.Clean(ms, b, bs); if (i > lead + 20000) { int run = 0; foreach (var q in b) { run = q == 0 ? run + 1 : 0; if (run > 20) { zero++; break; } } } } Ok(zero < 3, "block " + bs + " gaps " + zero); }
            var pk = new Peak(); pk.Set(1000, 6, 1.2); Ok(Math.Abs(pk.Db(1000) - 6) < .01 && Math.Abs(pk.Db(50)) < .2, "equalizer curve");
            var tone = new float[48000]; for (int i = 0; i < tone.Length; i++) tone[i] = .1f * (float)Math.Sin(2 * Math.PI * 1000 * i / 48000); var es = new MicSet(); es.G[5] = 6; double up = Rms(Engine.Render(tone, es, false), 24000) / Rms(tone, 24000); Ok(Math.Abs(up - 1.995) < .03, "equalizer gain x" + up.ToString("0.00"));
            double q1 = Rms(Engine.Render(tone, new MicSet { GateOn = true, GateAuto = false, GateDb = -15 }, false), 24000), q2 = Rms(Engine.Render(tone, new MicSet { GateOn = true, GateAuto = false, GateDb = -30 }, false), 24000); Ok(q1 < .001 && q2 > .06, "gate threshold");
            double c1 = Rms(Engine.Render(tone, new MicSet { CompOn = true, CompThr = -40, CompRatio = 4, CompGain = 0 }, false), 24000) / Rms(tone, 24000); Ok(c1 > .1 && c1 < .45, "compressor x" + c1.ToString("0.00"));
            // the last step keeps everything under -1 dBFS, however loud the voice and the gain
            var loud = new float[48000]; for (int i = 0; i < loud.Length; i++) loud[i] = .9f * (float)Math.Sin(2 * Math.PI * 300 * i / 48000); var lo2 = Engine.Render(loud, new MicSet { CompOn = true, CompGain = 24, GateOn = false }, true); Ok(lo2.Skip(4800).Max(x => Math.Abs(x)) <= .8915f, "limiter keeps -1 dBFS, peak " + lo2.Skip(4800).Max(x => Math.Abs(x)).ToString("0.000"));
            // the live numbers come from the signal: speech over a fan, cleaned by the network, must read as cleaner afterwards
            { var fx = new MicFx(); var ms = new MicSet { AiOn = true, Ai = 80, BgOn = true }; var nm = new float[n]; for (int i = 0; i < n; i++) nm[i] = speech[i] + .35f * noise[i]; var blk = new float[480];
              for (int i = 0; i + 480 <= n; i += 480) { Array.Copy(nm, i, blk, 0, 480); fx.Clean(ms, blk, 480); }
              var mt = fx.Meter; Console.WriteLine("   meter room " + mt.RoomDb.ToString("0") + " dB, removed " + mt.CutDb.ToString("0") + " dB, clarity " + mt.SnrIn.ToString("0") + " -> " + mt.SnrOut.ToString("0") + " dB");
              Ok(mt.Ready && mt.CutDb > 6 && mt.SnrOut > mt.SnrIn + 3, "live meter measures the cleaning"); }
            foreach (var p in MicLib.All()) { var o = Engine.Render(speech, p.Set, true); Ok(!o.Any(q => float.IsNaN(q) || Math.Abs(q) > 8), "preset " + p.Id + " rms " + Rms(o, lead).ToString("0.000")); }
        }
        static float[] Cut(float[] a, int from, int to) { var o = new float[to - from]; Array.Copy(a, from, o, 0, o.Length); return o; }
        // Which playback devices feed a recording device (a ready-made virtual mic)? Speakers are skipped so nothing is audible.
        static void Loopback()
        {
            foreach (var o in Devices.List(0)) { if (!o.Name.Contains("Microphone") && !o.Name.Contains("Dummy") && !o.Name.ToUpper().Contains("CABLE")) continue;
                foreach (var m in Devices.List(1)) { var pl = new Engine { OutId = o.Id, Muted = true, HearSounds = false }; var cp = new Engine { MicId = m.Id, OutId = "none", Gate = 0 }; pl.StartAll(); cp.StartAll(); Thread.Sleep(1500); float q = 0, mx = 0; for (int i = 0; i < 20; i++) { Thread.Sleep(40); q = Math.Max(q, cp.InLevel); } pl.Play("x", Synth.Make("b_siren"), 1); for (int i = 0; i < 30; i++) { Thread.Sleep(50); mx = Math.Max(mx, cp.InLevel); } Console.WriteLine(o.Name + " -> " + m.Name + " quiet " + q.ToString("0.000") + " tone " + mx.ToString("0.000")); pl.Dispose(); cp.Dispose(); } }
        }
        // A second copy of this program is a channel app: check that faders, mute and device really reach it
        static void MixerLive()
        {
            var ch = System.Diagnostics.Process.Start(System.Reflection.Assembly.GetExecutingAssembly().Location, "--child"); Thread.Sleep(1500);
            var m = new Mixer { Visible = true }; m.Assign(new Dictionary<string, string> { { "tests", "game" } }); m.Start(); m.Set("game", 0.3f, true, ""); Thread.Sleep(3000);
            Func<string> read = delegate
            {
                var live = (System.Collections.IDictionary)typeof(Mixer).GetField("live", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(m); string r = "";
                foreach (System.Collections.DictionaryEntry e in live) { var t = e.Value.GetType(); var v = t.GetField("Vol").GetValue(e.Value) as ISimpleAudioVolume; if (v == null || (string)t.GetField("Exe").GetValue(e.Value) != "tests") continue; float f; bool b; v.GetMasterVolume(out f); v.GetMute(out b); r += f.ToString("0.00") + " " + b + " " + ((string)e.Key).Split('|')[0] + "; "; }
                return r;
            };
            string a1 = read(); Console.WriteLine(a1); Ok(a1.Contains("0.30 True"), "fader and mute reach the app");
            m.Set("game", 1, false, ""); Thread.Sleep(1500); string a2 = read(); Console.WriteLine(a2); Ok(a2.Contains("1.00 False"), "fader back up");
            var other = Devices.List(0).First(d => d.Id != Devices.ResolveId("", 0) && d.Name.Contains("CABLE")); m.Set("game", 1, false, other.Id); Thread.Sleep(3000); string a3 = read(); Console.WriteLine(other.Id + " -> " + a3); Ok(!m.RouteFailed, "route accepted");
            m.Set("game", 1, false, ""); Thread.Sleep(1500); m.Dispose(); try { ch.Kill(); } catch (InvalidOperationException) { }
        }
        static float[] Left(float[] s) { var o = new float[s.Length / 2]; for (int i = 0; i < o.Length; i++) o[i] = s[2 * i]; return o; }
        static void WriteWav(string p, int sr, int sec)
        {
            using (var w = new BinaryWriter(File.Create(p)))
            {
                int n = sr * sec * 2; w.Write("RIFF".ToCharArray()); w.Write(36 + n); w.Write("WAVEfmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(sr); w.Write(sr * 2); w.Write((short)2); w.Write((short)16); w.Write("data".ToCharArray()); w.Write(n);
                for (int i = 0; i < sr * sec; i++) w.Write((short)(12000 * Math.Sin(2 * Math.PI * 440 * i / sr)));
            }
        }
    }
}
