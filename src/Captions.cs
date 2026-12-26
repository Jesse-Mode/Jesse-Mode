using System;
using System.Collections.Generic;
using System.Text;

namespace JesseMode
{
    // The captions of a clip: the words said in it, in the language they are spoken in (written by the Pro server, see /caption/start).
    // The server gives phrases with their times; here they are cut into short lines that fit the screen of a phone, then drawn on the clip.
    static class Captions
    {
        // The picture of one caption: this size, the text at the bottom of it, its bottom edge Bottom px above the bottom of the clip
        public const int W = 1000, H = 200, Bottom = 360;
        public const int MaxWords = 6, MaxChars = 40, MaxCjk = 14;

        public class Phrase { public double S, E; public string T; }

        // Where the picture goes: y is the middle of it as a part of the clip's height (0 top .. 1 bottom), kept inside the clip. The user drags it up or down.
        public static readonly double DefaultY = (Vertical.H - Bottom - H / 2.0) / Vertical.H;
        public static RectI Place(double y) { int l = (Vertical.W - W) / 2, t = (int)Math.Round(Math.Max(0, Math.Min(1, y)) * Vertical.H - H / 2.0); t = Math.Max(0, Math.Min(Vertical.H - H, t)); return new RectI { L = l, T = t, R = l + W, B = t + H }; }
        public static RectI Place() { return Place(DefaultY); }

        static bool Cjk(char c) { return (c >= 0x2E80 && c <= 0xA4CF) || (c >= 0xAC00 && c <= 0xD7AF) || (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFF00 && c <= 0xFFEF); }
        // Arabic, Hebrew and the like: the first letter that has a direction decides
        public static bool IsRtl(string s)
        {
            foreach (char c in s ?? "") { if (!char.IsLetter(c)) continue; return (c >= 0x0590 && c <= 0x08FF) || (c >= 0xFB1D && c <= 0xFDFF) || (c >= 0xFE70 && c <= 0xFEFF); }
            return false;
        }

        // The phrases of the server (times from the start of the clip) as short lines, each with its own time. clipLen: the clip's length in seconds.
        public static List<Phrase> Split(Pro.CaptionSeg[] segs, double clipLen)
        {
            var all = new List<Phrase>();
            foreach (var g in segs ?? new Pro.CaptionSeg[0])
            {
                if (g == null) continue; string text = Clean(g.t); if (text.Length == 0) continue;
                double s = Math.Max(0, g.s), e = Math.Min(clipLen, g.e); if (e - s < 0.1) continue;
                var parts = Cut(text); int total = 0; foreach (var p in parts) total += Math.Max(1, p.Length);
                double at = s; foreach (var p in parts) { double d = (e - s) * Math.Max(1, p.Length) / total; all.Add(new Phrase { S = at, E = at + d, T = p }); at += d; }
            }
            all.Sort(delegate(Phrase x, Phrase y) { return x.S.CompareTo(y.S); });
            for (int i = 0; i < all.Count; i++)
            {
                if (i + 1 < all.Count) { double next = all[i + 1].S; if (all[i].E > next) all[i].E = next; else if (next - all[i].E < 0.35) all[i].E = next; } // no overlap, and no flicker between two close lines
            }
            all.RemoveAll(delegate(Phrase p) { return p.E - p.S < 0.15; });
            return all;
        }

        static string Clean(string t)
        {
            var b = new StringBuilder(); bool sp = false;
            foreach (char c in t ?? "") { if (char.IsControl(c) || char.IsWhiteSpace(c)) { sp = b.Length > 0; continue; } if (sp) b.Append(' '); sp = false; b.Append(c); }
            return b.ToString();
        }

        // One phrase into lines of at most MaxWords words and MaxChars letters (a language without spaces: MaxCjk letters)
        static List<string> Cut(string text)
        {
            var res = new List<string>(); int cjk = 0; foreach (char c in text) if (Cjk(c)) cjk++;
            if (cjk * 2 > text.Length)
            {
                var cur = new StringBuilder();
                foreach (char c in text)
                {
                    if (c == ' ' && cur.Length == 0) continue; cur.Append(c);
                    bool stop = "。，！？、,.!?；;".IndexOf(c) >= 0;
                    if (cur.Length >= MaxCjk || (stop && cur.Length >= 6)) { res.Add(cur.ToString().Trim()); cur.Length = 0; }
                }
                if (cur.ToString().Trim().Length > 0) res.Add(cur.ToString().Trim());
                return res;
            }
            var line = new StringBuilder(); int words = 0;
            foreach (string w in text.Split(' '))
            {
                if (w.Length == 0) continue;
                if (words > 0 && (words >= MaxWords || line.Length + 1 + w.Length > MaxChars)) { res.Add(line.ToString()); line.Length = 0; words = 0; }
                if (words > 0) line.Append(' '); line.Append(w); words++;
                char last = w[w.Length - 1]; if (words >= 3 && (last == '.' || last == '!' || last == '?' || last == '؟' || last == '…')) { res.Add(line.ToString()); line.Length = 0; words = 0; }
            }
            if (line.Length > 0) res.Add(line.ToString());
            return res;
        }
    }
}
