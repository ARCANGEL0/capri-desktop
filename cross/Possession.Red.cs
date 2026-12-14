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
            int hold = frame / 3;
            int pieces = Math.Max(4, (int)(perimeter / 240));
            for (int k = 0; k < pieces; k++)
            {
                double salt = k * 5.3 + hold * 3.1;
                if (Hash(k, salt + 1) < 0.25) continue;
                double along = (k + Hash(k, salt + 2) * 0.6) / pieces;
                double shift = along <= 0.5 ? along * perimeter : (along - 1) * perimeter;
                if (Math.Abs(shift) > half) continue;
                double length = 110 + Hash(k, salt + 3) * 170;
                double from = start + shift, to = from + (shift >= 0 ? length : -length);
                if (Math.Abs(to - start) > half) to = start + Math.Sign(shift == 0 ? 1 : shift) * half;
                Point a = Edge(at, from), b = Edge(at, to);
                double inset = (Hash(k, salt + 4) - 0.3) * 10;
                Point centre = new Point(at.X + at.Width / 2, at.Y + at.Height / 2);
                a = Toward(a, centre, inset);
                b = Toward(b, centre, inset);
                RedSpark.Bolt(context, a, b, 5 + Hash(k, salt + 5) * 9, 9, salt, 0, 1, 1, blocked);
            }
        }

        private static Point Toward(Point from, Point to, double step)
        {
            double dx = to.X - from.X, dy = to.Y - from.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            return length < 0.001 ? from : new Point(from.X + dx / length * step, from.Y + dy / length * step);
        }

        private void Crawl(DrawingContext context, Rect at, List<Rect> covers, long age, int frame)
        {
            if (age < 100 || age > Life - 120) return;
            if (age > Life - 420 && Hash(frame / 3, 31) < (age - (Life - 420)) / 300.0) return;
            double perimeter = 2 * (at.Width + at.Height);
            double reach = Math.Min(at.Width, at.Height);
            double swing = Math.Max(6, reach * 0.06);
            Point door = new Point(at.X + Clamp(entry / scale, 0, at.Width), at.Y);
            Func<Point, Point, bool> blocked = Blocked(covers);
            for (int i = 0; i < Crawlers; i++)
            {
                int hold = (frame + i * 2) / 3;
                double salt = i * 13.7 + hold * 7.3;
                if (Hash(i, salt + 1) < 0.3) continue;
                Point from = age < 420 && i < 2 ? door : Hash(salt, 2) < 0.5 ? Edge(at, Hash(salt, 3) * perimeter) : new Point(at.X + at.Width * (0.1 + Hash(salt, 4) * 0.8), at.Y + at.Height * (0.1 + Hash(salt, 5) * 0.8));
                double angle = Hash(salt, 6) * Math.PI * 2;
                double far = reach * (0.3 + Hash(salt, 7) * 0.35);
                Point to = new Point(Clamp(from.X + Math.Cos(angle) * far, at.X + 4, at.Right - 4), Clamp(from.Y + Math.Sin(angle) * far, at.Y + 4, at.Bottom - 4));
                RedSpark.Bolt(context, from, to, 6 + Hash(salt, 8) * 10, swing, salt, 0, 1, 1, blocked);
            }
        }

        private void Band(DrawingContext context, Rect at, List<Rect> covers, long age, int frame)
        {
            if (age < 240 || age > Life - 40) return;
            double width = Math.Min(at.Width * 0.16, at.Height * 0.2 * FaceBand.Wide / FaceBand.High);
            width = Math.Min(Math.Max(width, 60), Math.Min(165, at.Width * 0.5));
            double height = width * FaceBand.High / FaceBand.Wide;
            if (width < 40 || height > at.Height) return;
            Point centre = new Point(at.X + at.Width / 2, at.Y + at.Height / 2);
            if (Covered(new Rect(centre.X - width / 2, centre.Y - height / 2, width, height), covers)) return;

            double glitch = 0, alpha = 1;
            if (age < 560) { glitch = 1 - Ease((age - 240) / 320.0); alpha = Ease((age - 240) / 120.0); }
            else if (age > Life - 440) { glitch = Ease((age - (Life - 440)) / 360.0); alpha = 1 - Ease((age - (Life - 260)) / 220.0); }
            else if (Hash(frame, 11) > 0.92) glitch = 0.22;

            double open = age < 600 ? 0.08 : Ease((age - 600) / 110.0);
            if (age > 1150 && age < 1290) open = Math.Max(0.07, Math.Abs(age - 1220) / 70.0);
            if (age > 1880 && age < 2020) open = Math.Max(0.07, Math.Abs(age - 1950) / 70.0);

            FaceBand.Draw(context, centre, width, glitch, alpha, open, frame);
        }
    }
}
