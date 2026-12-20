using System;

namespace JesseMode
{
    // The first-run tour: what each step points at and says, and where its bubble goes. No WPF here, so Tests.exe checks it.
    static class Tour
    {
        public struct Box { public double X, Y, W, H; public bool Empty { get { return W <= 0 || H <= 0; } } }
        public enum Side { None, Left, Right, Above, Below } // where the bubble sits, seen from the thing it points at

        public sealed class Step
        {
            public readonly string Target, Text;
            public Step(string target, string text) { Target = target; Text = text; }
        }

        // Every step moves on when its target is clicked (the recording step: when the recording is there).
        // Targets: a named element of Main.xaml, "voice:<id>" for a voice card, "mic:<part>" for the mic settings,
        // "tip:<name>" points at nothing: a card with pictures, closed by its button.
        public static Step[] Steps
        {
            get
            {
                return new[]
                {
                    new Step("NavVoices", L.T("اضغط هنا لتعديل صوتك")),
                    new Step("voice:giant", L.T("اختر صوت «العملاق»")),
                    new Step("BarHear", L.T("اضغط «اسمع نفسك» لتسمع صوتك الجديد (البس سماعة)")),
                    new Step("BarPower", L.T("شغّل JesseMode من هنا")),
                    new Step("NavMixer", L.T("الآن نجعل صوتك نقيًا: افتح لوحة التحكم")),
                    new Step("mic:set", L.T("اضغط «إعداد» تحت المايك")),
                    new Step("mic:test", L.T("اضغط هنا وتكلم بضع ثوانٍ ليُسجَّل صوتك")),
                    new Step("mic:preset", L.T("اختر إعدادًا جاهزًا يناسبك، مثل «وضوح» أو «غرفة مزعجة»")),
                    new Step("mic:after", L.T("اضغط «بعد» لتسمع صوتك نقيًا، و«قبل» للمقارنة")),
                    new Step("NavSounds", L.T("الرياكشنات: أصوات تشغّلها لأصحابك بزر")),
                    new Step("tip:wheel", L.T("عجلة الرياكشنات: وأنت في اللعبة اضغط {0} مع الاستمرار، حرّك الماوس على الصوت ثم أفلت.")),
                    new Step("NavPlayers", L.T("آخر كلمة: اسمع آخر ما قاله أصحابك")),
                    new Step("NavMix", L.T("صوت واحد: حرّر الصوت وادمج المقاطع")),
                    new Step("NavMoments", L.T("المقتطفات: يحفظ أجمل لقطاتك تلقائيًا")),
                    new Step("NavRecord", L.T("تسجيل الشاشة: سجّل لعبك بصوتك")),
                    new Step("NavLibrary", L.T("مكتبة المجتمع: أصوات من الناس")),
                    new Step("NavSettings", L.T("الإعدادات: كل شيء آخر. اضغطها لتنهي الجولة")),
                };
            }
        }

        const double Gap = 14, Margin = 8;

        // The first side where the bubble fits whole: left, right, below, above. Along the other axis it is centred on the target, then kept inside.
        public static Box Place(Box t, double bw, double bh, double areaW, double areaH, out Side side)
        {
            if (t.Empty) { side = Side.None; return new Box { X = (areaW - bw) / 2, Y = (areaH - bh) / 2, W = bw, H = bh }; }
            double cy = Clamp(t.Y + t.H / 2 - bh / 2, Margin, areaH - Margin - bh), cx = Clamp(t.X + t.W / 2 - bw / 2, Margin, areaW - Margin - bw);
            if (t.X - Gap - bw >= Margin) { side = Side.Left; return new Box { X = t.X - Gap - bw, Y = cy, W = bw, H = bh }; }
            if (t.X + t.W + Gap + bw <= areaW - Margin) { side = Side.Right; return new Box { X = t.X + t.W + Gap, Y = cy, W = bw, H = bh }; }
            if (t.Y + t.H + Gap + bh <= areaH - Margin) { side = Side.Below; return new Box { X = cx, Y = t.Y + t.H + Gap, W = bw, H = bh }; }
            if (t.Y - Gap - bh >= Margin) { side = Side.Above; return new Box { X = cx, Y = t.Y - Gap - bh, W = bw, H = bh }; }
            side = Side.None; return new Box { X = cx, Y = cy, W = bw, H = bh }; // nowhere fits (a tiny window): over the target, inside the window
        }
        static double Clamp(double v, double lo, double hi) { return hi < lo ? lo : Math.Max(lo, Math.Min(hi, v)); }
    }
}
