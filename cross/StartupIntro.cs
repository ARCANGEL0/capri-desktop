using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace CapriDesktop
{
    // The reel she plays when she starts: hand-drawn cels from assets/startup at 24 fps. She grabs the edge
    // of the screen, says hi, waves and drops down to where she'll stand. The constants below are frame
    // numbers in that reel.
    internal static class StartupIntro
    {
        private const double W = 1672;
        private const double H = 941;
        private const double FaceX = 830;
        private const double FaceY = 330;
        private const double Top = -48;
        private const double FrameMs = 1000.0 / 24.0;
        private const int Hands = 6;
        private const int Right = 8;
        private const int Reach = 10;
        private const int Grab = 16;
        private const int Hold = 21;
        private const int Hi = 34;
        private const int Wave = 46;
        private const int Regrab = 63;
        private const int Happy = 65;
        private const int Glance = 75;
        private const int Slip = 80;
        private const int Antic = 86;
        private const int Shrink = 88;
        private const int Land = 98;
        private const int End = 102;

        private static readonly string[] Names = { "grab", "mouth1", "mouth2", "mouth3", "wave1", "wave2", "wave3", "smear", "happy" };
        private static readonly string[] SayHi = { "mouth1", "mouth1", "mouth3", "mouth3", "mouth3", "mouth3", "mouth2", "mouth2", "mouth1", "mouth1" };
        private static readonly string[] Waving = { "wave1", "wave3", "wave2", "wave3", "wave1" };
        private static readonly Point[] Eyes = { new Point(719.5, 382.5), new Point(935, 297.5) };
        private static readonly Point[] Mane =
        {
            new Point(531, 480), new Point(322, 472), new Point(240, 444), new Point(192, 440), new Point(62, 415),
            new Point(337, 371), new Point(339, 299), new Point(245, 245), new Point(222, 229), new Point(132, 170),
            new Point(381, 214), new Point(380, 137), new Point(326, 62), new Point(311, 39), new Point(249, -47),
            new Point(471, 81), new Point(344, -142), new Point(331, -256), new Point(302, -321), new Point(297, -435),
            new Point(516, -153), new Point(609, -203), new Point(647, -286), new Point(653, -328), new Point(682, -459),
            new Point(757, -155), new Point(857, -288), new Point(934, -360), new Point(959, -396), new Point(1049, -510),
            new Point(989, -203), new Point(1124, -240), new Point(1226, -280), new Point(1282, -330), new Point(1403, -388),
            new Point(1214, -121), new Point(1208, 15), new Point(1318, -8), new Point(1382, -34), new Point(1491, -47),
            new Point(1247, 108), new Point(1277, 174), new Point(1350, 196), new Point(1382, 200), new Point(1493, 215),
            new Point(1256, 268), new Point(1278, 331), new Point(1329, 372), new Point(1380, 387), new Point(1468, 435),
            new Point(1243, 410), new Point(1129, 480), new Point(1030, 590), new Point(630, 590)
        };
        private static readonly Geometry ManeShape = Polygon(Mane);
        private static readonly Color Red = Color.FromRgb(255, 33, 82);
        private static readonly Color Violet = Color.FromRgb(123, 61, 255);
        private static readonly Color Paper = Color.FromRgb(255, 244, 246);
        private static readonly Color Dark = Color.FromRgb(20, 16, 28);
        private static readonly Color Blue = Color.FromRgb(2, 111, 254);

        internal static bool Start(PixelRect room, double scale, Point to, double toSize, Action done)
        {
            Dictionary<string, Bitmap> cels = new Dictionary<string, Bitmap>();
            try
            {
                foreach (string name in Names)
                {
                    using (Stream stream = typeof(StartupIntro).Assembly.GetManifestResourceStream("Capri.Startup." + name + ".png"))
                    {
                        if (stream == null) return false;
                        cels.Add(name, new Bitmap(stream));
                    }
                }
            }
            catch (Exception)
            {
                foreach (Bitmap cel in cels.Values) cel.Dispose();
                return false;
            }
            IntroWindow window = new IntroWindow(room, scale, to, toSize, cels, done);
            window.Show();
            if (window.IsVisible) return true;
            window.Hide();
            foreach (Bitmap cel in cels.Values) cel.Dispose();
            return false;
        }

        private static Geometry Polygon(Point[] points)
        {
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(points[0], true);
                for (int i = 1; i < points.Length; i++) context.LineTo(points[i]);
                context.EndFigure(true);
            }
            return geometry;
        }

        private static double Hash(double i, double seed)
        {
            double v = Math.Sin(i * 127.1 + seed * 311.7) * 43758.5453;
            return v - Math.Floor(v);
        }

        private static double Clamp(double v, double a, double b) { return v < a ? a : v > b ? b : v; }
        private static double Lerp(double a, double b, double t) { return a + (b - a) * t; }

        private static Geometry SideClip(double left, double right, int seed)
        {
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                Side(context, left * W * 0.5, true, seed);
                Side(context, right * W * 0.5, false, seed + 50);
            }
            return geometry;
        }

        private static void Side(StreamGeometryContext context, double reach, bool left, double seed)
        {
            if (reach <= 0) return;
            double amp = 46 * Math.Min(1, reach / (W * 0.125));
            context.BeginFigure(new Point(left ? -80 : W + 80, -80), true);
            int i = 0;
            for (double y = -80; y <= H + 120; y += 70, i++)
            {
                double x = reach + (Hash(i, seed) - 0.5) * 2 * amp;
                context.LineTo(new Point(left ? x : W - x, y));
            }
            context.LineTo(new Point(left ? -80 : W + 80, H + 120));
            context.EndFigure(true);
        }

        private static Geometry BandClip(double half, int seed)
        {
            List<Point> left = new List<Point>();
            List<Point> right = new List<Point>();
            int i = 0;
            for (double y = -80; y <= H + 120; y += 70, i++)
            {
                left.Add(new Point(FaceX - half - (Hash(i, seed) - 0.5) * 92, y));
                right.Add(new Point(FaceX + half + (Hash(i, seed + 50) - 0.5) * 92, y));
            }
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                context.BeginFigure(left[0], true);
                for (int j = 1; j < left.Count; j++) context.LineTo(left[j]);
                for (int j = right.Count - 1; j >= 0; j--) context.LineTo(right[j]);
                context.EndFigure(true);
            }
            return geometry;
        }

        private static Geometry HeadClip(int seed)
        {
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext context = geometry.Open())
            {
                for (int i = 0; i < 36; i++)
                {
                    double a = i * Math.PI * 2.0 / 36.0;
                    double r = 370 * (i % 2 == 0 ? 1 : 0.78) + (Hash(i, seed) - 0.5) * 60;
                    Point p = new Point(FaceX + Math.Cos(a) * r, FaceY + Math.Sin(a) * r);
                    if (i == 0) context.BeginFigure(p, true);
                    else context.LineTo(p);
                }
                context.EndFigure(true);
            }
            return geometry;
        }

        private static string CelAt(int frame)
        {
            if (frame >= Hi && frame < Hi + SayHi.Length) return SayHi[frame - Hi];
            if (frame == Wave || frame == Wave + 1 || (frame >= Regrab && frame < Happy)) return "smear";
            if (frame >= Wave + 2 && frame < Regrab) return Waving[Math.Min(Waving.Length - 1, (frame - Wave - 2) / 3)];
            if (frame >= Happy && frame < Glance) return "happy";
            return "grab";
        }

        private static void DrawMane(DrawingContext context, IBrush brush)
        {
            context.DrawGeometry(brush, null, ManeShape);
        }

        private static void DrawEyes(DrawingContext context, Point look, double open)
        {
            IBrush ink = new SolidColorBrush(Dark);
            IBrush blue = new SolidColorBrush(Blue);
            IBrush paper = new SolidColorBrush(Paper);
            foreach (Point eye in Eyes)
            {
                context.DrawEllipse(ink, null, eye, 48, 48);
                if (open > 0)
                {
                    Point iris = new Point(eye.X + look.X, eye.Y + look.Y);
                    context.DrawEllipse(blue, null, iris, 34, 34);
                    context.DrawEllipse(paper, null, iris, 13.5, 13.5);
                }
                if (open < 1)
                {
                    double height = 96 * (1 - open) + 6;
                    context.DrawRectangle(ink, null, new Rect(eye.X - 48, eye.Y - 48, 96, height));
                }
            }
        }

        private static void Paint(DrawingContext context, Bitmap cel, string celName, Color? flat, double split, Point look, double open)
        {
            if (flat.HasValue)
            {
                IBrush fill = new SolidColorBrush(flat.Value);
                DrawMane(context, fill);
                context.DrawRectangle(fill, null, new Rect(480, 60, 720, 760));
                return;
            }
            if (split > 0)
            {
                DrawMane(context, new SolidColorBrush(Color.FromRgb(250, 0, 0)));
                using (context.PushOpacity(0.4))
                {
                    context.DrawImage(cel, new Rect(0, 0, W, H), new Rect(-split, split * 0.3, W, H));
                    context.DrawImage(cel, new Rect(0, 0, W, H), new Rect(0, 0, W, H));
                    context.DrawImage(cel, new Rect(0, 0, W, H), new Rect(split, -split * 0.3, W, H));
                }
                return;
            }
            DrawMane(context, new SolidColorBrush(Red));
            context.DrawImage(cel, new Rect(0, 0, W, H), new Rect(0, 0, W, H));
            if (celName != "happy") DrawEyes(context, look, open);
        }

        private static void PaintGrab(DrawingContext context, Bitmap cel, Point at, double s, double k, Geometry clip, string celName, Color? flat, double split, Point look, double open, double alpha = 1)
        {
            using (context.PushOpacity(alpha))
            using (context.PushTransform(new Matrix(s * k, 0, 0, s * k, at.X - FaceX * s * k, at.Y - FaceY * s * k)))
            {
                if (clip != null)
                {
                    IBrush brush = flat.HasValue ? (IBrush)new SolidColorBrush(flat.Value) : new ImageBrush(cel)
                    {
                        Stretch = Stretch.None,
                        AlignmentX = AlignmentX.Left,
                        AlignmentY = AlignmentY.Top,
                        DestinationRect = new RelativeRect(0, 0, W, H, RelativeUnit.Absolute)
                    };
                    context.DrawGeometry(brush, null, clip);
                }
                else Paint(context, cel, celName, flat, split, look, open);
            }
        }

        private static void Edges(DrawingContext context, double w, double h, int seed)
        {
            for (int i = 0; i < 18; i++)
            {
                double x = Hash(i, seed) * w;
                double y = Hash(i, seed + 13) * h;
                double length = 50 + Hash(i, seed + 29) * 140;
                context.DrawRectangle(new SolidColorBrush(Violet), null, new Rect(x + 3, 3, length, 7));
                context.DrawRectangle(new SolidColorBrush(Red), null, new Rect(x, 0, length, 7));
                context.DrawRectangle(new SolidColorBrush(Violet), null, new Rect(x + 3, h - 8, length, 7));
                context.DrawRectangle(new SolidColorBrush(Red), null, new Rect(x, h - 10, length, 7));
                context.DrawRectangle(new SolidColorBrush(Violet), null, new Rect(3, y + 3, 7, length));
                context.DrawRectangle(new SolidColorBrush(Red), null, new Rect(0, y, 7, length));
                context.DrawRectangle(new SolidColorBrush(Violet), null, new Rect(w - 8, y + 3, 7, length));
                context.DrawRectangle(new SolidColorBrush(Red), null, new Rect(w - 10, y, 7, length));
            }
        }

        private static void Burst(DrawingContext context, Point at, int frame)
        {
            Pen pen = new Pen(new SolidColorBrush(Paper), 2);
            for (int i = 0; i < 6; i++)
            {
                double a = Hash(i, frame) * Math.PI * 2;
                double r = 20 + Hash(i, frame + 7) * 70;
                context.DrawLine(pen, at, new Point(at.X + Math.Cos(a) * r, at.Y + Math.Sin(a) * r));
            }
        }

        private static void Tag(DrawingContext context, Point at, double fs, string text, double k, string caption, int frame)
        {
            using (context.PushTransform(new Matrix(k, 0, 0, k, at.X, at.Y)))
            {
                double skew = fs * 0.32;
                double wide = fs * (text.Length * 0.72 + 1.4) + skew;
                double tall = fs * 1.18;
                StreamGeometry geometry = new StreamGeometry();
                using (StreamGeometryContext shape = geometry.Open())
                {
                    shape.BeginFigure(new Point(skew, -tall / 2), true);
                    shape.LineTo(new Point(wide, -tall / 2));
                    shape.LineTo(new Point(wide - skew, tall / 2));
                    shape.LineTo(new Point(0, tall / 2));
                    shape.EndFigure(true);
                }
                context.DrawGeometry(new SolidColorBrush(Violet), null, geometry);
                using (context.PushTransform(new Matrix(1, 0, 0, 1, 7, 7))) context.DrawGeometry(new SolidColorBrush(Violet), null, geometry);
                context.DrawGeometry(new SolidColorBrush(Red), null, geometry);
                context.DrawText(Look.Text(text, Look.Bold, fs, Paper), new Point(wide * 0.28, -fs * 0.52));
                if (!string.IsNullOrEmpty(caption) && frame >= Hi + 6)
                {
                    string shown = caption.Substring(0, Math.Min(caption.Length, Math.Max(0, (frame - Hi - 6) * 2)));
                    FormattedText line = Look.Text(shown, Look.Regular, 12, Paper);
                    context.DrawRectangle(new SolidColorBrush(Dark), null, new Rect(0, tall * 0.6, line.Width + 28, 22));
                    context.DrawText(line, new Point(9, tall * 0.6 + 3));
                    if (shown.Length < caption.Length || (frame >> 2) % 2 == 0) context.DrawRectangle(new SolidColorBrush(Red), null, new Rect(10 + line.Width, tall * 0.6 + 5, 8, 13));
                }
            }
        }

        private static void Slit(DrawingContext context, Point at, double size)
        {
            double w = size * 0.4;
            double h = size * 1.5;
            context.DrawRectangle(new SolidColorBrush(Violet), null, new Rect(at.X - w / 2 - 3, at.Y - h / 2, w + 6, h));
            context.DrawRectangle(new SolidColorBrush(Dark), null, new Rect(at.X - w / 2, at.Y - h / 2, w, h));
            context.DrawRectangle(new SolidColorBrush(Red), null, new Rect(at.X - 1, at.Y - h * 0.42, 2, h * 0.84));
        }

        private sealed class IntroWindow : Window
        {
            private readonly PixelRect room;
            private readonly double scale;
            private readonly Point to;
            private readonly double toSize;
            private readonly Dictionary<string, Bitmap> cels;
            private readonly Action done;
            private readonly DispatcherTimer frames;
            private readonly Canvas face;
            private int frame;
            private bool finished;

            internal IntroWindow(PixelRect room, double scale, Point to, double toSize, Dictionary<string, Bitmap> cels, Action done)
            {
                this.room = room;
                this.scale = scale;
                this.to = to;
                this.toSize = toSize;
                this.cels = cels;
                this.done = done;
                Look.Overlay(this, "Capri");
                Background = Brushes.Transparent;
                Focusable = false;
                IsHitTestVisible = false;
                Width = room.Width / scale;
                Height = room.Height / scale;
                Position = room.Position;
                face = new Canvas(cels, to, toSize);
                Content = face;
                frames = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(FrameMs) };
                frames.Tick += delegate { Program.Guard(Step); };
                Opened += delegate { Position = room.Position; frames.Start(); };
                Closed += delegate { Finish(); };
            }

            private void Step()
            {
                if (finished) return;
                ++frame;
                if (frame >= End) { Finish(); return; }
                face.At = frame;
                face.InvalidateVisual();
            }

            private void Finish()
            {
                if (finished) return;
                finished = true;
                frames.Stop();
                if (IsVisible) Close();
                done?.Invoke();
            }
        }

        private sealed class Canvas : Control
        {
            private readonly Dictionary<string, Bitmap> cels;
            private readonly Point to;
            private readonly double toSize;

            internal int At { get; set; }

            internal Canvas(Dictionary<string, Bitmap> cels, Point to, double toSize)
            {
                this.cels = cels;
                this.to = to;
                this.toSize = toSize;
            }

            public override void Render(DrawingContext context)
            {
                int f = At;
                double w = Bounds.Width;
                double h = Bounds.Height;
                double s = Math.Max(w / W, h / H);
                double k = 1.07;
                double low = Math.Min((FaceY - Top) * s * k + 8, h - 40 - (610 - FaceY) * s * k);
                Point at = new Point((w - W * s) / 2 + FaceX * s, Math.Max((h - H * s) / 2 + FaceY * s, low));
                Point tagAt = new Point(at.X + (1110 - FaceX) * s, at.Y + (175 - FaceY) * s);
                double fs = Clamp(h * 0.06, 40, 76);
                Point look = f >= Glance ? new Point(Math.Sign(to.X - at.X) * 10, 7) : f >= Hold + 11 ? new Point(0, 3) : f >= Hold + 7 ? new Point(10, -4) : f >= Hold + 3 ? new Point(-10, -3) : new Point(0, 0);
                int blink = f - 29;
                double open = blink == 0 || blink == 3 ? 0.5 : blink == 1 || blink == 2 ? 0 : 1;

                if (f < Hands) { Edges(context, w, h, f); return; }

                if (f < Reach)
                {
                    double right = f >= Right ? 0.16 : 0;
                    double jolt = f == Right ? 7 : f == Hands ? -7 : 0;
                    PaintGrab(context, cels["grab"], new Point(at.X + jolt, at.Y + 70 * s), s, 1.04, SideClip(0.16, right, f), "grab", null, 0, look, open);
                    Burst(context, new Point(jolt < 0 ? 20 : w - 20, at.Y), f);
                    return;
                }

                if (f < Grab)
                {
                    double u = Clamp((f - Reach + 1.0) / (Grab - Reach), 0, 1);
                    double r = Lerp(0.16, 1.2, u * u);
                    PaintGrab(context, cels["grab"], new Point(at.X, at.Y + 70 * s * (1 - u * u)), s, Lerp(1.04, 1.02, u), SideClip(r, r, f), "grab", null, 0, look, open);
                    return;
                }

                if (f < Hold)
                {
                    int g = f - Grab;
                    double[] shake = { 24, -17, 11, -6, 3 };
                    Point hit = new Point(at.X + shake[Math.Min(g, 4)], at.Y - shake[Math.Min(g, 4)] * 0.4);
                    if (g == 0) PaintGrab(context, cels["grab"], hit, s, 1.22, null, "grab", Paper, 0, look, open);
                    else if (g == 1)
                    {
                        PaintGrab(context, cels["grab"], new Point(hit.X + 10, hit.Y + 10), s, 1.1, null, "grab", Violet, 0, look, open);
                        PaintGrab(context, cels["grab"], hit, s, 1.1, null, "grab", Dark, 0, look, open, 0.8);
                    }
                    else
                    {
                        double[] split = { 16, 7, 2 };
                        PaintGrab(context, cels["grab"], hit, s, new[] { 1.05, 1.02, 1.03 }[Math.Min(g - 2, 2)], null, "grab", null, split[Math.Min(g - 2, 2)], look, open);
                    }
                    Burst(context, at, f);
                    return;
                }

                if (f < Slip)
                {
                    string cel = CelAt(f);
                    double creep = 0.03 * Clamp((f - Hold) / (double)(Slip - Hold), 0, 1);
                    double bob = 0;
                    if (f >= Hi && f < Hi + 8) bob = new[] { 0.024, 0.024, -0.017, -0.017, 0.009, 0.009, 0, 0 }[f - Hi];
                    double pop = f == Hi + 2 || f == Hi + 3 ? (f == Hi + 2 ? 0.025 : 0.012) : 0;
                    double kk = 1.025 + pop + creep + 0.006 * Math.Sin(f / 7.0) + bob;
                    double jitter = (Hash(f, 3) - 0.5) * 3;
                    PaintGrab(context, cels[cel], new Point(at.X + jitter, at.Y + (Hash(f, 4) - 0.5) * 3), s, kk, null, cel, null, f % 24 == 19 && cel == "grab" ? 6 : 0, look, open);
                    if (f >= Hi + 2)
                    {
                        double scaleTag = f == Hi + 2 ? 0.35 : f == Hi + 3 ? 1.22 : f == Hi + 4 ? 0.94 : 1;
                        if (f < Hi + 5) scaleTag = 1;
                        Tag(context, tagAt, fs, "hi", scaleTag, "PROJECT CAPRICORN", f);
                    }
                    if (f == Wave || f == Happy) Burst(context, new Point(w - 20, at.Y), f);
                    return;
                }

                if (f < Antic)
                {
                    double u = Clamp((f - Slip + 1.0) / (Antic - Slip), 0, 1);
                    double half = Lerp(W * 0.5 + 60, 330, 1 - (1 - u) * (1 - u));
                    Point shifted = new Point(at.X, at.Y + 56 * s * u * u);
                    PaintGrab(context, cels["grab"], shifted, s, 1.055, BandClip(half, f), "grab", null, 0, look, open);
                    Burst(context, new Point(shifted.X - half * s, shifted.Y + 40 * s), f);
                    Burst(context, new Point(shifted.X + half * s, shifted.Y + 40 * s), f);
                    return;
                }

                Point start = new Point(at.X, at.Y + 56 * s);
                if (f < Shrink)
                {
                    double[] dy = { 24, -30 };
                    double[] sx = { 1.08, 0.94 };
                    double[] sy = { 0.88, 1.12 };
                    int g = Math.Min(f - Antic, 1);
                    PaintGrab(context, cels["grab"], new Point(start.X, start.Y + dy[g] * s), s, 0.95, HeadClip(f), "grab", null, 0, look, open);
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(Red), 2), new Rect(start.X - 370 * s * sx[g] / 2, start.Y - 370 * s * sy[g] / 2, 370 * s * sx[g], 370 * s * sy[g]));
                    return;
                }

                if (f < Land)
                {
                    double u = Clamp((f - Shrink + 1.0) / (Land - Shrink), 0, 1);
                    Point ctrl = new Point(Lerp(start.X, to.X, 0.25) - (to.X - start.X) * 0.2, Lerp(start.Y, to.Y, 0.15));
                    double e = u * u;
                    double a = (1 - e) * (1 - e);
                    double c2 = 2 * e * (1 - e);
                    double c3 = e * e;
                    Point q = new Point(a * start.X + c2 * ctrl.X + c3 * to.X, a * start.Y + c2 * ctrl.Y + c3 * to.Y);
                    double endK = Math.Max(0.05, toSize * 1.5 / (430 * s));
                    double kk = Lerp(0.95, endK, 1 - (1 - u) * (1 - u));
                    for (int j = 2; j >= 1; j--)
                    {
                        double v = u - j * 0.12;
                        if (v <= 0) continue;
                        double ev = v * v;
                        double av = (1 - ev) * (1 - ev);
                        double bv = 2 * ev * (1 - ev);
                        double cv = ev * ev;
                        Point trail = new Point(av * start.X + bv * ctrl.X + cv * to.X, av * start.Y + bv * ctrl.Y + cv * to.Y);
                        PaintGrab(context, cels["grab"], trail, s, Lerp(0.95, endK, v), HeadClip(f), "grab", Violet, 0, look, open, j == 2 ? 0.14 : 0.3);
                    }
                    PaintGrab(context, cels["grab"], q, s, kk, HeadClip(f), "grab", null, 0, look, open);
                    return;
                }

                Slit(context, to, toSize * (f == Land ? 0.4 : 0.1));
            }
        }
    }
}
