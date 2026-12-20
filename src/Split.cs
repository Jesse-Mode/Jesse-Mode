using System;

namespace JesseMode
{
    // One Sound: a long sound is split into its voice and its music piece by piece, because one request to the server can carry only about
    // 5 MB. The pieces overlap a little and are joined with a soft change from one to the next, so no seam is heard.
    static class SplitPieces
    {
        public const int Rate = 48000, Most = 120, Overlap = 2, Longest = 5 * 60; // seconds. Longest: the server refuses more too (splitSeconds in sites/pay/config.js)
        // Where every piece starts and how long it is, in frames. A sound that fits in one request stays whole.
        public static int[][] Plan(int frames)
        {
            int ov = Overlap * Rate, most = Most * Rate;
            if (frames <= most + ov) return new[] { new[] { 0, frames } };
            int n = (int)Math.Ceiling((frames - ov) / (double)most); var a = new int[n][];
            for (int i = 0; i < n; i++) { int from = (int)((long)(frames - ov) * i / n), to = (int)((long)(frames - ov) * (i + 1) / n) + ov; a[i] = new[] { from, to - from }; }
            return a;
        }
        // Replicate gives a part as a link, or, when it is small, as the file itself inside the answer (a data: address). Null: it is a link.
        public static byte[] Inside(string url)
        {
            int at = url == null || !url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? -1 : url.IndexOf(','); if (at < 0) return null;
            return url.Substring(0, at).EndsWith(";base64", StringComparison.OrdinalIgnoreCase) ? Convert.FromBase64String(url.Substring(at + 1)) : null;
        }
        // What the program's log says of an address: never the whole of it
        public static string Kind(string url) { Uri u; return string.IsNullOrEmpty(url) ? "none" : url.StartsWith("data:") ? "data, " + url.Length : Uri.TryCreate(url, UriKind.Absolute, out u) ? u.Scheme + "://" + u.Host : "other"; }
        public static float[] Cut(float[] d, int[] piece) { var o = new float[piece[1] * 2]; Array.Copy(d, piece[0] * 2, o, 0, o.Length); return o; }
        // Puts a part that came back into its place; over the overlap the piece before fades out while this one fades in
        public static void Put(float[] all, float[] part, int[] piece)
        {
            int ov = piece[0] == 0 ? 0 : Overlap * Rate, n = Math.Min(piece[1], part.Length / 2);
            for (int i = 0; i < n; i++)
            {
                float k = i < ov ? (i + 0.5f) / ov : 1; int at = (piece[0] + i) * 2;
                all[at] = all[at] * (1 - k) + part[i * 2] * k; all[at + 1] = all[at + 1] * (1 - k) + part[i * 2 + 1] * k;
            }
        }
    }
}
