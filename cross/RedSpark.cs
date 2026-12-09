using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;

namespace CapriDesktop
{
    internal static class RedSpark
    {
        internal static readonly Color Crimson = Color.FromRgb(255, 0, 0);

        internal static List<Point> Zag(Point from, Point to, double swing, double salt, int flick, int count)
        {
            List<Point> points = new List<Point>();
            double dx = to.X - from.X, dy = to.Y - from.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1) { points.Add(from); points.Add(to); return points; }
            double nx = -dy / length, ny = dx / length;
            count = Math.Max(2, count);
            double[] steps = new double[count];
            double total = 0;
            for (int i = 0; i < count; i++)
            {
                steps[i] = Hash(i, salt + 3) < 0.35 ? 0.3 + Hash(i, salt + 5) * 0.25 : 0.9 + Hash(i, salt + 7) * 0.9;
                total += steps[i];
            }
            double run = 0;
            points.Add(from);
            for (int i = 0; i < count - 1; i++)
            {
                run += steps[i];
                double t = run / total;
                double side = i % 2 == 0 ? 1 : -1;
                double offset = side * swing * (0.35 + Hash(i, salt + 11) * 0.65) + (Hash(i, flick + salt) - 0.5) * swing * 0.3;
                points.Add(new Point(from.X + dx * t + nx * offset, from.Y + dy * t + ny * offset));
            }
            points.Add(to);
            return points;
        }

        internal static void Stroke(DrawingContext context, IList<Point> path, double thick, double lead, double alpha)
        {
            if (path.Count < 2 || alpha <= 0 || thick <= 0) return;
            double[] along = new double[path.Count];
            for (int i = 1; i < path.Count; i++)
            {
                double dx = path[i].X - path[i - 1].X, dy = path[i].Y - path[i - 1].Y;
                along[i] = along[i - 1] + Math.Sqrt(dx * dx + dy * dy);
            }
            double total = along[path.Count - 1];
            if (total < 0.5) return;
            Point[] left = new Point[path.Count], right = new Point[path.Count];
            for (int i = 0; i < path.Count; i++)
            {
                Point a = path[Math.Max(0, i - 1)], b = path[i], c = path[Math.Min(path.Count - 1, i + 1)];
                Point n1 = Normal(a, b), n2 = Normal(b, c);
                if (i == 0) n1 = n2;
                if (i == path.Count - 1) n2 = n1;
                double mx = n1.X + n2.X, my = n1.Y + n2.Y;
                double ml = Math.Sqrt(mx * mx + my * my);
                if (ml < 0.001) { mx = n1.X; my = n1.Y; ml = 1; }
                mx /= ml; my /= ml;
                double cos = mx * n2.X + my * n2.Y;
                double miter = cos > 0.5 ? 1 / cos : 2;
                double half = Width(along[i] / total, lead) * thick / 2 * miter;
                left[i] = new Point(b.X + mx * half, b.Y + my * half);
                right[i] = new Point(b.X - mx * half, b.Y - my * half);
            }
            Point[] outline = new Point[path.Count * 2];
            for (int i = 0; i < path.Count; i++)
            {
                outline[i] = left[i];
                outline[path.Count * 2 - 1 - i] = right[i];
            }
            using (context.PushOpacity(Math.Min(1, alpha)))
                context.DrawGeometry(new SolidColorBrush(Crimson), null, Polygon(outline));
        }

        internal static void Bolt(DrawingContext context, Point from, Point to, double thick, double swing, double salt, int flick, double alpha, double reach = 1, Func<Point, Point, bool> covered = null)
        {
            if (alpha <= 0 || reach <= 0) return;
            double dx = to.X - from.X, dy = to.Y - from.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 2) return;
            int count = Math.Max(3, Math.Min(18, (int)(length / Math.Max(10, swing * 2.2))));
            List<Point> path = Zag(from, to, swing, salt, flick, count);
            if (reach < 1) path = Cut(path, reach);
            Runs(context, path, thick, 0.28, alpha, covered);
            double heading = Math.Atan2(dy, dx);
            for (int i = 1; i < path.Count - 1; i++)
            {
                if (Hash(i, salt + 19) > 0.45) continue;
                if (Hash(i, flick + salt + 23) < 0.25) continue;
                double side = Hash(i, salt + 29) < 0.5 ? -1 : 1;
                double angle = heading + side * (0.45 + Hash(i, salt + 31) * 0.6);
                double far = swing * (1.4 + Hash(i, salt + 37) * 2.2);
                Point end = new Point(path[i].X + Math.Cos(angle) * far, path[i].Y + Math.Sin(angle) * far);
                List<Point> twig = Zag(path[i], end, swing * 0.3, salt + i * 41, flick, 3);
                Runs(context, twig, Math.Max(1.2, thick * 0.3), 0.05, alpha, covered);
                if (Hash(i, salt + 43) < 0.5) Dot(context, new Point(end.X + Math.Cos(angle) * swing * 0.5, end.Y + Math.Sin(angle) * swing * 0.5), Math.Max(1, thick * (0.12 + Hash(i, salt + 47) * 0.18)), alpha, covered);
            }
            Point tip = path[path.Count - 1];
            for (int k = 0; k < 3; k++)
            {
                if (Hash(k, flick + salt + 53) < 0.35) continue;
                double angle = Hash(k, salt + 59) * Math.PI * 2;
                double far = swing * (0.4 + Hash(k, salt + 61) * 1.2);
                Dot(context, new Point(tip.X + Math.Cos(angle) * far, tip.Y + Math.Sin(angle) * far), Math.Max(1, thick * (0.1 + Hash(k, salt + 67) * 0.25)), alpha, covered);
            }
        }

        internal static void Runs(DrawingContext context, List<Point> path, double thick, double lead, double alpha, Func<Point, Point, bool> covered)
        {
            if (covered == null) { Stroke(context, path, thick, lead, alpha); return; }
            List<Point> run = new List<Point> { path[0] };
            for (int i = 1; i < path.Count; i++)
            {
                if (covered(path[i - 1], path[i]))
                {
                    if (run.Count > 1) Stroke(context, run, thick, lead, alpha);
                    run = new List<Point> { path[i] };
                    continue;
                }
                run.Add(path[i]);
            }
            if (run.Count > 1) Stroke(context, run, thick, lead, alpha);
        }

        private static void Dot(DrawingContext context, Point at, double radius, double alpha, Func<Point, Point, bool> covered)
        {
            if (covered != null && covered(at, at)) return;
            using (context.PushOpacity(Math.Min(1, alpha)))
                context.DrawEllipse(new SolidColorBrush(Crimson), null, at, radius, radius * 0.8);
        }

        private static List<Point> Cut(List<Point> path, double reach)
        {
            double total = 0;
            for (int i = 1; i < path.Count; i++) total += Distance(path[i - 1], path[i]);
            double keep = total * reach, run = 0;
            List<Point> cut = new List<Point> { path[0] };
            for (int i = 1; i < path.Count; i++)
            {
                double step = Distance(path[i - 1], path[i]);
                if (run + step >= keep)
                {
                    double t = step < 0.001 ? 0 : (keep - run) / step;
                    cut.Add(new Point(path[i - 1].X + (path[i].X - path[i - 1].X) * t, path[i - 1].Y + (path[i].Y - path[i - 1].Y) * t));
                    return cut;
                }
                run += step;
                cut.Add(path[i]);
            }
            return cut;
        }

        private static double Width(double t, double lead)
        {
            double edge = 0.04;
            if (lead > 0 && t < lead) return edge + (1 - edge) * Math.Pow(t / lead, 0.5);
            double rest = lead >= 1 ? 1 : (1 - t) / (1 - lead);
            return edge + (1 - edge) * Math.Pow(Math.Max(0, rest), 0.9);
        }

        private static Point Normal(Point a, Point b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            return length < 0.001 ? new Point(0, 0) : new Point(-dy / length, dx / length);
        }

        private static double Distance(Point a, Point b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static Geometry Polygon(Point[] points)
        {
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext shape = geometry.Open())
            {
                shape.SetFillRule(FillRule.NonZero);
                shape.BeginFigure(points[0], true);
                for (int i = 1; i < points.Length; i++) shape.LineTo(points[i]);
                shape.EndFigure(true);
            }
            return geometry;
        }

        private static double Hash(double i, double salt)
        {
            double v = Math.Sin(i * 127.1 + salt * 311.7) * 43758.5453;
            return v - Math.Floor(v);
        }
    }
}
