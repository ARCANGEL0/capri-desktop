using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;

namespace CapriDesktop
{
    internal sealed partial class Possession
    {
        private const int Life = 2600;
        private const int Crawlers = 5;

        private static readonly Color Blood = Color.FromRgb(255, 0, 0);
        private static readonly Color Purple = Color.FromRgb(120, 56, 248);
        private static readonly Color Pink = Color.FromRgb(248, 0, 80);
        private static readonly Color Lime = Color.FromRgb(0, 248, 104);

        private static double Ease(double t) { t = Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

        private void PaintRed(DrawingContext context)
        {
            Rect at = Local(target);
            if (at.Width <= 0 || at.Height <= 0) return;
            List<Rect> covers = LocalCovers();
            long age = clock.ElapsedMilliseconds;
            int frame = (int)(age / (1000.0 / 24.0));
            using (context.PushClip(at))
            {
                if (frame == 0) Fill(context, at, covers, new SolidColorBrush(Ink), 0.6);
                else if (age < 300) Fill(context, at, covers, new SolidColorBrush(Blood), 0.08 * (1 - age / 300.0));
                RedBars(context, at, covers, age, frame);
                Crawl(context, at, covers, age, frame);
                Band(context, at, covers, age, frame);
            }
            Rim(context, at, covers, age, frame);
        }

        private static Func<Point, Point, bool> Blocked(List<Rect> covers)
        {
            if (covers.Count == 0) return null;
            return delegate(Point a, Point b) { return Covered(new Rect(new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), new Size(1, 1)), covers); };
        }

        private void RedBars(DrawingContext context, Rect at, List<Rect> covers, long age, int frame)
        {
            if (age > Life - 150) return;
            int slices = age > Life - 400 ? 2 : 5;
            Color[] tones = { Blood, Blood, Purple, Lime, Pink };
            for (int i = 0; i < slices; i++)
            {
                double y = at.Y + Hash(i, frame >> 1) * at.Height;
                double width = at.Width * (0.2 + Hash(i, frame + 17) * 0.5);
                double x = at.X + Hash(i, frame + 31) * Math.Max(0, at.Width - width);
                double height = 2 + Hash(i, frame + 47) * 7;
                Fill(context, new Rect(x, y, width, height), covers, new SolidColorBrush(tones[i % tones.Length]), 0.6);
            }
        }

        private void Rim(DrawingContext context, Rect at, List<Rect> covers, long age, int frame)
        {
            double perimeter = 2 * (at.Width + at.Height);
            double grow = Ease(age / 380.0);
            if (age > Life - 300) grow = Math.Max(0, (Life - age) / 300.0);
            double half = grow * perimeter / 2;
            if (half <= 1) return;
            double start = Clamp(entry / scale, 0, at.Width);
            Func<Point, Point, bool> blocked = Blocked(covers);
            int flick = frame / 2;
            foreach (int way in new[] { 1, -1 })
            {
                int steps = Math.Max(2, (int)Math.Ceiling(half / 22));
                List<Point> points = new List<Point> { Edge(at, start) };
                for (int i = 1; i <= steps; i++)
                {
                    Point end = Edge(at, start + way * half * i / steps);
                    double offset = i == steps ? 0 : (i % 2 == 0 ? -1 : 1) * (3 + Hash(i * way, flick) * 7);
                    points.Add(new Point(end.X + offset, end.Y + offset));
                }
                for (int chunk = 0; chunk * 4 < points.Count - 1; chunk++)
                {
                    if (Hash(chunk * way, flick + 3) < 0.18) continue;
                    List<Point> piece = points.GetRange(chunk * 4, Math.Min(5, points.Count - chunk * 4));
                    if (piece.Count < 2) continue;
                    RedSpark.Runs(context, piece, 3 + Hash(chunk * way, 9) * 3, 0.3, 1, blocked);
                }
            }
        }

        private void Crawl(DrawingContext context, Rect at, List<Rect> covers, long age, int frame)
        {
            if (age < 100 || age > Life - 120) return;
            double fade = age > Life - 420 ? (Life - 120 - age) / 300.0 : 1;
            double perimeter = 2 * (at.Width + at.Height);
            double swing = Math.Max(5, Math.Min(at.Width, at.Height) * 0.05);
            Point door = new Point(at.X + Clamp(entry / scale, 0, at.Width), at.Y);
            Func<Point, Point, bool> blocked = Blocked(covers);
            int flick = frame / 2;
            for (int i = 0; i < Crawlers; i++)
            {
                double period = 560 + Hash(i, 7) * 420;
                double since = age - 100 - i * 130;
                if (since < 0) continue;
                int cycle = (int)(since / period);
                double p = (since - cycle * period) / period;
                double salt = i * 13.7 + cycle * 7.3;
                Point from = cycle == 0 && i < 2 ? door : Edge(at, Hash(salt, 1) * perimeter);
                Point via = new Point(at.X + at.Width * (0.2 + Hash(salt, 2) * 0.6), at.Y + at.Height * (0.2 + Hash(salt, 3) * 0.6));
                Point to = Edge(at, Hash(salt, 4) * perimeter);
                if (Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y) < Math.Min(at.Width, at.Height) * 0.5)
                    to = new Point(at.X + at.Width - (from.X - at.X), at.Y + at.Height - (from.Y - at.Y));
                List<Point> path = Jag(from, via, to, salt, flick, swing);
                double head = Ease(p * 1.3);
                double tail = Clamp(p * 1.3 - 0.45, 0, 1);
                int first = (int)Math.Floor(tail * (path.Count - 1)), last = (int)Math.Ceiling(head * (path.Count - 1));
                if (last <= first) continue;
                double alpha = Clamp(fade * (p > 0.85 ? (1 - p) / 0.15 : 1), 0, 1);
                if (alpha < 0.9 && Hash(i, frame + 5) < 0.3) continue;
                RedSpark.Runs(context, path.GetRange(first, last - first + 1), 3 + Hash(i, salt + 2) * 3, 0.3, alpha, blocked);
                for (int j = first + 1; j < last; j += 2)
                {
                    if (Hash(j, salt + 13) > 0.5) continue;
                    double angle = Math.Atan2(path[j + 1].Y - path[j - 1].Y, path[j + 1].X - path[j - 1].X) + (Hash(j, salt + 17) < 0.5 ? -1 : 1) * (0.5 + Hash(j, salt + 19) * 0.6);
                    double far = swing * (1.5 + Hash(j, salt + 23) * 2);
                    Point end = new Point(path[j].X + Math.Cos(angle) * far, path[j].Y + Math.Sin(angle) * far);
                    RedSpark.Bolt(context, path[j], end, 1.4, swing * 0.35, salt + j * 3, flick, alpha, 1, blocked);
                }
            }
        }

        private static List<Point> Jag(Point from, Point via, Point to, double salt, int flick, double swing)
        {
            List<Point> points = new List<Point>();
            const int steps = 16;
            for (int i = 0; i <= steps; i++)
            {
                double t = (i + (i > 0 && i < steps ? (Hash(i, salt + 9) - 0.5) * 0.7 : 0)) / steps;
                double u = 1 - t;
                Point at = new Point(u * u * from.X + 2 * u * t * via.X + t * t * to.X, u * u * from.Y + 2 * u * t * via.Y + t * t * to.Y);
                if (i > 0 && i < steps)
                {
                    double tx = 2 * u * (via.X - from.X) + 2 * t * (to.X - via.X), ty = 2 * u * (via.Y - from.Y) + 2 * t * (to.Y - via.Y);
                    double tl = Math.Sqrt(tx * tx + ty * ty);
                    if (tl > 0.001)
                    {
                        double side = i % 2 == 0 ? 1 : -1;
                        double offset = side * swing * (0.4 + Hash(i, salt) * 0.9) + (Hash(i, flick + salt) - 0.5) * swing * 0.4;
                        at = new Point(at.X - ty / tl * offset, at.Y + tx / tl * offset);
                    }
                }
                points.Add(at);
            }
            return points;
        }

        private void Band(DrawingContext context, Rect at, List<Rect> covers, long age, int frame)
        {
            if (age < 240 || age > Life - 40) return;
            double width = Math.Min(at.Width * 0.25, at.Height * 0.31 * FaceBand.Wide / FaceBand.High);
            width = Math.Min(Math.Max(width, 70), Math.Min(240, at.Width * 0.6));
            double height = width * FaceBand.High / FaceBand.Wide;
            if (width < 50 || height > at.Height) return;
            Point centre = new Point(at.X + at.Width / 2, at.Y + at.Height / 2);
            if (Covered(new Rect(centre.X - width / 2, centre.Y - height / 2, width, height), covers)) return;

            double glitch = 0, alpha = 1;
            if (age < 560) { glitch = 1 - Ease((age - 240) / 320.0); alpha = Ease((age - 240) / 120.0); }
            else if (age > Life - 440) { glitch = Ease((age - (Life - 440)) / 360.0); alpha = 1 - Ease((age - (Life - 260)) / 220.0); }
            else if (Hash(frame, 11) > 0.92) glitch = 0.22;

            double open = age < 600 ? 0.08 : Ease((age - 600) / 110.0);
            if (age > 1150 && age < 1290) open = Math.Max(0.07, Math.Abs(age - 1220) / 70.0);
            if (age > 1880 && age < 2020) open = Math.Max(0.07, Math.Abs(age - 1950) / 70.0);

            FaceBand.Draw(context, centre, width, 0, 0, glitch, alpha, open, open, new Point(), frame);
        }
    }
}
