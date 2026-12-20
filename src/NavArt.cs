using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace JesseMode
{
    // Side-bar icons drawn in parts, so each can do its own small thing when the mouse arrives:
    // the mixer's two knobs slide apart, the mic fills up like a wave, the horn sends out sound, lightning strikes, the arrow rises in the screen.
    partial class MainUi
    {
        void NavArt()
        {
            ArtMixer(F<RadioButton>("NavMixer")); ArtMic(F<RadioButton>("NavVoices")); ArtHorn(F<RadioButton>("NavSounds")); ArtReplay(F<RadioButton>("NavPlayers")); ArtBolt(F<RadioButton>("NavMoments")); ArtScreen(F<RadioButton>("NavRecord")); ArtCross(F<RadioButton>("NavCross")); ArtShuffle(F<RadioButton>("NavMix")); ArtBooks(F<RadioButton>("NavLibrary")); StopArt();
        }
        // Voices: a mic on its stand. The stand stays still; the mic itself appears from the bottom up behind the edge of a running wave,
        // full of sound at first, and only its outline is left when the wave has passed.
        void ArtMic(RadioButton rb)
        {
            const string head = "M7.6,5.4 A3.4,3.4 0 0 1 14.4,5.4 L14.4,9.6 A3.4,3.4 0 0 1 7.6,9.6 Z";
            var c = ArtBox(); c.Children.Add(ArtLine(rb, "M4.4,9.6 A6.6,6.6 0 0 0 17.6,9.6 M11,16.2 L11,19.6 M7.6,19.6 L14.4,19.6"));
            var wave = new StreamGeometry(); // everything under a wavy edge; it repeats every 7, so it can run sideways without a seam
            using (var g = wave.Open())
            {
                g.BeginFigure(new Point(-21, 30), true, true);
                for (double x = -21; x <= 43; x += 0.5) g.LineTo(new Point(x, -1.5 * Math.Sin(x * 2 * Math.PI / 7)), false, false);
                g.LineTo(new Point(43, 30), false, false);
            }
            var run = new TranslateTransform(0, -3); wave.Transform = run; // at rest the edge is above the mic: all of it shows
            var mic = new Canvas { Width = 22, Height = 22, Clip = wave }; c.Children.Add(mic);
            var full = new Path { Data = Geometry.Parse(head), Opacity = 0 }; full.SetBinding(Shape.FillProperty, new Binding("Foreground") { Source = rb }); mic.Children.Add(full);
            mic.Children.Add(ArtLine(rb, head));
            rb.Tag = ""; rb.Content = c;
            Hover.Set(rb, delegate
            {
                run.BeginAnimation(TranslateTransform.YProperty, ArtKeys(0, 15, 180, 10.5, 330, 11.5, 560, 5, 690, 6, 900, -3));
                run.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, 21, TimeSpan.FromMilliseconds(900)) { FillBehavior = FillBehavior.Stop });
                full.BeginAnimation(UIElement.OpacityProperty, ArtKeys(0, 0.75, 850, 0.75, 1150, 0));
            });
        }
        // Last word: a mic inside a round replay arrow. The arrow turns once around it and the mic bobs.
        void ArtReplay(RadioButton rb)
        {
            var c = ArtBox();
            var ring = new Canvas { Width = 22, Height = 22 }; var spin = new RotateTransform(0, 11, 11); ring.RenderTransform = spin;
            ring.Children.Add(ArtLine(rb, "M19.16,7.2 A9,9 0 1 1 14.8,2.84")); ring.Children.Add(ArtLine(rb, "M13.2,0.2 L14.8,2.84 L11.7,3.4")); c.Children.Add(ring);
            var mic = ArtLine(rb, "M9.4,6.7 L9.4,10.2 A1.6,1.6 0 0 0 12.6,10.2 L12.6,6.7 A1.6,1.6 0 0 0 9.4,6.7 Z M7.7,10 A3.3,3.3 0 0 0 14.3,10 M11,13.3 L11,15.3"); c.Children.Add(mic); var tm = ArtMoves(mic);
            rb.Tag = ""; rb.Content = c;
            Hover.Set(rb, delegate
            {
                spin.BeginAnimation(RotateTransform.AngleProperty, ArtKeys(0, 0, 620, 360));
                tm.BeginAnimation(TranslateTransform.YProperty, ArtKeys(0, 0, 160, -1.6, 330, 0, 470, -0.8, 620, 0));
            });
        }
        // One Sound: two crossing arrows (shuffle). On hover the sound runs through both strands (they draw themselves again),
        // and at the same time the top arrowhead glides forward and down and the bottom one forward and up; at the far side
        // they fade, and reappear at rest sliding in, so there is no jump. Forward is to the right in English and to the left in Arabic.
        void ArtShuffle(RadioButton rb)
        {
            var c = ArtBox(); if (!L.En) c.RenderTransform = new ScaleTransform(-1, 1, 11, 11);
            var a = ArtLine(rb, "M2.5,6.5 L5.8,6.5 C10.2,6.5 10.6,15.5 15,15.5 L19,15.5"); var b = ArtLine(rb, "M2.5,15.5 L5.8,15.5 C10.2,15.5 10.6,6.5 15,6.5 L19,6.5");
            double len = 22 / a.StrokeThickness + 1; foreach (var p in new[] { a, b }) { p.StrokeDashArray = new DoubleCollection { len, len }; c.Children.Add(p); }
            var top = ArtLine(rb, "M16.4,3.9 L19,6.5 L16.4,9.1"); var tt = ArtMoves(top); c.Children.Add(top);
            var low = ArtLine(rb, "M16.4,12.9 L19,15.5 L16.4,18.1"); var tl = ArtMoves(low); c.Children.Add(low);
            rb.Tag = ""; rb.Content = c;
            Hover.Set(rb, delegate
            {
                a.BeginAnimation(Shape.StrokeDashOffsetProperty, ArtKeys(0, len, 420, 0)); b.BeginAnimation(Shape.StrokeDashOffsetProperty, ArtKeys(0, len, 420, 0));
                // forward and across together, a quick fade at the far side, then back in from behind
                var x = ArtKeys(0, 0, 360, 2.8, 420, 2.8, 421, -2.4, 640, 0);
                tt.BeginAnimation(TranslateTransform.XProperty, x); tl.BeginAnimation(TranslateTransform.XProperty, x.Clone());
                tt.BeginAnimation(TranslateTransform.YProperty, ArtKeys(0, 0, 90, 0, 360, 9, 420, 9, 421, 0, 640, 0));
                tl.BeginAnimation(TranslateTransform.YProperty, ArtKeys(0, 0, 90, 0, 360, -9, 420, -9, 421, 0, 640, 0));
                var o = ArtKeys(0, 1, 330, 1, 420, 0, 470, 0, 640, 1);
                top.BeginAnimation(UIElement.OpacityProperty, o); low.BeginAnimation(UIElement.OpacityProperty, o.Clone());
            });
        }
        // Books on a shelf: one after another the books rise a little, the leaning one stands up straight,
        // tips a bit past upright, and leans back; the shelf gives a little under them
        void ArtBooks(RadioButton rb)
        {
            var c = ArtBox(); var shelf = ArtLine(rb, "M2.5,20 L19.5,20"); c.Children.Add(shelf); var ts = ArtMoves(shelf);
            var left = ArtLine(rb, "M3.5,4.5 L7,4.5 L7,18.5 L3.5,18.5 Z M3.5,7.5 L7,7.5"); c.Children.Add(left); var tf = ArtMoves(left);
            var mid = ArtLine(rb, "M8.6,7 L12,7 L12,18.5 L8.6,18.5 Z M8.6,15.5 L12,15.5"); c.Children.Add(mid); var tm = ArtMoves(mid);
            var lean = ArtLine(rb, "M13.4,6.4 L16.8,6.4 L16.8,18.5 L13.4,18.5 Z"); var rot = new RotateTransform(18, 16.8, 18.5); lean.RenderTransform = rot; c.Children.Add(lean);
            rb.Tag = ""; rb.Content = c;
            Hover.Set(rb, delegate
            {
                tf.BeginAnimation(TranslateTransform.YProperty, ArtKeys(0, 0, 160, -2.2, 340, 0));
                tm.BeginAnimation(TranslateTransform.YProperty, ArtKeys(0, 0, 110, 0, 290, -3.4, 480, 0));
                rot.BeginAnimation(RotateTransform.AngleProperty, ArtKeys(0, 18, 220, 18, 420, -5, 540, 0, 700, 0, 900, 18));
                ts.BeginAnimation(TranslateTransform.YProperty, ArtKeys(0, 0, 340, 0, 400, 0.8, 480, 0, 540, 0.6, 620, 0));
            });
        }
        static Canvas ArtBox() { return new Canvas { Width = 22, Height = 22, FlowDirection = FlowDirection.LeftToRight }; }
        static Path ArtLine(RadioButton rb, string data)
        {
            var p = new Path { Data = Geometry.Parse(data), StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
            p.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { Source = rb }); return p;
        }
        static Ellipse ArtKnob(RadioButton rb, double x, double y)
        {
            var e = new Ellipse { Width = 6.4, Height = 6.4 }; e.SetBinding(Shape.FillProperty, new Binding("Foreground") { Source = rb });
            Canvas.SetLeft(e, x - 3.2); Canvas.SetTop(e, y - 3.2); return e;
        }
        static DoubleAnimationUsingKeyFrames ArtKeys(params double[] tv) // pairs: milliseconds, value
        {
            var k = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            for (int i = 0; i < tv.Length; i += 2) k.KeyFrames.Add(new EasingDoubleKeyFrame(tv[i + 1], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(tv[i])), new SineEase { EasingMode = EasingMode.EaseInOut }));
            return k;
        }
        static TranslateTransform ArtMoves(UIElement e) { var t = new TranslateTransform(); e.RenderTransform = t; return t; }

        void ArtMixer(RadioButton rb)
        {
            var c = ArtBox(); c.Children.Add(ArtLine(rb, "M3,7 L19,7 M3,15 L19,15"));
            var a = ArtKnob(rb, 14, 7); var b = ArtKnob(rb, 8, 15); c.Children.Add(a); c.Children.Add(b); var ta = ArtMoves(a); var tb = ArtMoves(b);
            rb.Tag = ""; rb.Content = c;
            Hover.Set(rb, delegate { ta.BeginAnimation(TranslateTransform.XProperty, ArtKeys(0, 0, 260, -6, 620, 0)); tb.BeginAnimation(TranslateTransform.XProperty, ArtKeys(0, 0, 260, 6, 620, 0)); });
        }
        void ArtHorn(RadioButton rb)
        {
            var c = ArtBox(); c.RenderTransform = new RotateTransform(-28, 11, 10);
            var body = ArtLine(rb, "M5,8.2 L8,8.2 L15,4.6 L15,15.4 L8,11.8 L5,11.8 Z M7.6,11.8 L8.6,15.6 L10.4,15.6 L9.9,12.8"); c.Children.Add(body);
            var rays = ArtLine(rb, "M17.4,6.9 L19.1,5.7 M17.7,10 L19.8,10 M17.4,13.1 L19.1,14.3"); c.Children.Add(rays); var tr = ArtMoves(rays);
            rb.Tag = ""; rb.Content = c;
            Hover.Set(rb, delegate
            {
                // the sound leaves the horn twice, then the rays come back to rest
                tr.BeginAnimation(TranslateTransform.XProperty, ArtKeys(0, -3, 260, 3, 261, -3, 520, 3, 521, -3, 760, 0));
                rays.BeginAnimation(UIElement.OpacityProperty, ArtKeys(0, 0, 120, 1, 260, 0, 380, 1, 520, 0, 760, 1));
                var s = new ScaleTransform(1, 1, 8, 10); body.RenderTransform = s; var k = ArtKeys(0, 1, 90, 1.12, 260, 1, 350, 1.12, 520, 1);
                s.BeginAnimation(ScaleTransform.ScaleXProperty, k); s.BeginAnimation(ScaleTransform.ScaleYProperty, k);
            });
        }
        void ArtBolt(RadioButton rb)
        {
            var t = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            t.SetBinding(TextBlock.ForegroundProperty, new Binding("Foreground") { Source = rb });
            var g = new Grid { Width = 22, Height = 22, ClipToBounds = false }; g.Children.Add(t); var m = ArtMoves(t);
            rb.Tag = ""; rb.Content = g;
            Hover.Set(rb, delegate
            {
                // drops from above, hits, shakes, and flickers like a flash
                m.BeginAnimation(TranslateTransform.YProperty, ArtKeys(0, -9, 130, 1.5, 200, 0));
                m.BeginAnimation(TranslateTransform.XProperty, ArtKeys(0, 0, 140, 0, 180, 1.6, 230, -1.6, 280, 1, 330, 0));
                t.BeginAnimation(UIElement.OpacityProperty, ArtKeys(0, 0.2, 130, 1, 180, 0.35, 230, 1, 280, 0.5, 340, 1));
            });
        }
        void ArtCross(RadioButton rb)
        {
            var c = ArtBox(); string[] parts = { "M11,2 L11,8", "M11,14 L11,20", "M2,11 L8,11", "M14,11 L20,11" }; double[,] from = { { 0, -6 }, { 0, 6 }, { -6, 0 }, { 6, 0 } };
            var moves = new TranslateTransform[4]; var lines = new Path[4];
            for (int i = 0; i < 4; i++) { lines[i] = ArtLine(rb, parts[i]); moves[i] = ArtMoves(lines[i]); c.Children.Add(lines[i]); }
            rb.Tag = ""; rb.Content = c;
            Hover.Set(rb, delegate
            {
                for (int i = 0; i < 4; i++)
                {
                    moves[i].BeginAnimation(TranslateTransform.XProperty, ArtKeys(0, from[i, 0], 380, 0)); moves[i].BeginAnimation(TranslateTransform.YProperty, ArtKeys(0, from[i, 1], 380, 0));
                    lines[i].BeginAnimation(UIElement.OpacityProperty, ArtKeys(0, 0, 260, 1));
                }
            });
        }
        // The bottom bar's «stop reactions»: the line falls across the horn, top to bottom
        void StopArt()
        {
            var slash = (Path)w.FindName("BarStopSlash"); double len = 17 * Math.Sqrt(2) / slash.StrokeThickness + 1; slash.StrokeDashArray = new DoubleCollection { len, len };
            Hover.Set(F<Button>("BarStop"), delegate { slash.BeginAnimation(Shape.StrokeDashOffsetProperty, ArtKeys(0, len, 340, 0)); });
        }
        void ArtScreen(RadioButton rb)
        {
            var c = ArtBox(); c.Children.Add(ArtLine(rb, "M4,3.5 L18,3.5 Q19.5,3.5 19.5,5 L19.5,13.5 Q19.5,15 18,15 L4,15 Q2.5,15 2.5,13.5 L2.5,5 Q2.5,3.5 4,3.5 Z M11,15 L11,18.5 M7.5,18.8 L14.5,18.8"));
            var inside = new Canvas { Width = 22, Height = 22, Clip = new RectangleGeometry(new Rect(3.4, 4.4, 15.2, 9.7)) }; // the arrow stays within the screen
            var arrow = ArtLine(rb, "M7.2,12.2 C7.2,9.2 9.2,7.6 13.6,7.6 M11.6,5.7 L13.8,7.6 L11.6,9.5"); inside.Children.Add(arrow); c.Children.Add(inside); var ta = ArtMoves(arrow);
            rb.Tag = ""; rb.Content = c;
            Hover.Set(rb, delegate { ta.BeginAnimation(TranslateTransform.YProperty, ArtKeys(0, 0, 160, -9, 161, 9, 520, 0)); });
        }
    }
}
