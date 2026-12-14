using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;

namespace CapriDesktop
{
    internal static class RedSpark
    {
        internal static readonly Color Crimson = Color.FromRgb(255, 0, 40);

        internal static List<Point> Path(Point from, Point to, double swing, double salt, int count)
        {
            List<Point> points = new List<Point> { from };
            double dx = to.X - from.X, dy = to.Y - from.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1) { points.Add(to); return points; }
            double ux = dx / length, uy = dy / length, nx = -uy, ny = ux;
            count = Math.Max(2, count);
            double[] cuts = new double[count - 1];
            double run = 0, total = 0;
            double[] steps = new double[count];
            for (int i = 0; i < count; i++) { steps[i] = 0.6 + Hash(i, salt + 3) * 1.2; total += steps[i]; }
            for (int i = 0; i < count - 1; i++) { run += steps[i]; cuts[i] = run / total; }
            double side = Hash(0, salt + 5) < 0.5 ? -1 : 1;
            for (int i = 0; i < count - 1; i++)
            {
                double t = cuts[i];
                double offset = side * swing * (0.5 + Hash(i, salt + 7) * 0.9);
                if (Hash(i, salt + 9) < 0.25) offset *= -0.4;
                Point at = new Point(from.X + dx * t + nx * offset, from.Y + dy * t + ny * offset);
                if (Hash(i, salt + 11) < 0.22)
                {
                    double tight = swing * 0.45, pace = Math.Min(length / count * 0.18, swing * 0.7);
                    for (int z = 0; z < 3; z++)
                        points.Add(new Point(at.X - ux * pace * (3 - z) + nx * tight * (z % 2 == 0 ? 1 : -1), at.Y - uy * pace * (3 - z) + ny * tight * (z % 2 == 0 ? 1 : -1)));
                }
                points.Add(at);
                side = -side;
            }
            points.Add(to);
            return points;
        }

        internal static void Shape(DrawingContext context, IList<Point> path, double thick, double salt, double alpha, Func<Point, Point, bool> covered = null)
        {
            if (path.Count < 2 || alpha < 0.35 || thick <= 0) return;
            int count = path.Count - 1;
            double[] widths = new double[count];
            for (int i = 0; i < count; i++)
            {
                double pick = Hash(i, salt + 13);
                widths[i] = pick < 0.3 ? 1.4 : pick < 0.55 ? Math.Max(1.4, thick * 0.5) : thick;
            }
            IBrush flat = new SolidColorBrush(Crimson);
            IBrush halo = new SolidColorBrush(Crimson, 0.14);
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < count; i++)
                {
                    Point a = path[i], b = path[i + 1];
                    if (covered != null && covered(a, b)) continue;
                    double width = widths[i] + (pass == 0 ? 5 : 0);
                    Point[] piece = Piece(a, b, width, i == 0, i == count - 1, pass == 0 ? 2.5 : 0);
                    if (piece != null) context.DrawGeometry(pass == 0 ? halo : flat, null, Polygon(piece));
                }
            if (Hash(1, salt + 17) < 0.75 && count >= 1)
            {
                int first = (int)(Hash(2, salt + 19) * count), span = 1 + (int)(Hash(3, salt + 23) * Math.Min(3, count));
                int last = Math.Min(count, first + span);
                double side = Hash(4, salt + 29) < 0.5 ? -1 : 1;
                List<Point> wire = new List<Point>();
                for (int i = first; i <= last; i++)
                {
                    Point n = Normal(path[Math.Max(0, i - 1)], path[Math.Min(count, i + 1)]);
                    double gap = widths[Math.Min(count - 1, i)] / 2 + 3 + Hash(i, salt + 31) * 5;
                    wire.Add(new Point(path[i].X + n.X * gap * side, path[i].Y + n.Y * gap * side));
                }
                Pen hair = new Pen(flat, 1.6) { LineCap = PenLineCap.Flat };
                for (int i = 1; i < wire.Count; i++)
                    if (covered == null || !covered(wire[i - 1], wire[i])) context.DrawLine(hair, wire[i - 1], wire[i]);
            }
            for (int i = 1; i < count; i++)
            {
                if (Hash(i, salt + 37) > 0.22) continue;
                if (covered != null && covered(path[i], path[i])) continue;
                double radius = Math.Max(1.6, widths[i] * (0.6 + Hash(i, salt + 41) * 0.6));
                context.DrawEllipse(flat, null, path[i], radius, radius);
            }
            if (Hash(5, salt + 43) < 0.4)
            {
                Point end = path[count], before = path[count - 1];
                double dx = end.X - before.X, dy = end.Y - before.Y, length = Math.Sqrt(dx * dx + dy * dy);
                if (length > 0.5)
                {
                    double far = thick * (1.2 + Hash(6, salt + 47) * 2);
                    Point dot = new Point(end.X + dx / length * far, end.Y + dy / length * far);
                    double radius = Math.Max(1.4, thick * (0.25 + Hash(7, salt + 53) * 0.3));
                    if (covered == null || !covered(dot, dot)) context.DrawEllipse(flat, null, dot, radius * 1.4, radius);
                }
            }
        }

        internal static void Bolt(DrawingContext context, Point from, Point to, double thick, double swing, double salt, int flick, double alpha, double reach = 1, Func<Point, Point, bool> covered = null)
        {
            if (alpha < 0.35 || reach <= 0) return;
            double dx = to.X - from.X, dy = to.Y - from.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 2) return;
            double shape = salt + flick * 7.31;
            int count = Math.Max(2, Math.Min(7, (int)(length / Math.Max(60, swing * 3.5)) + (int)(Hash(1, shape) * 2)));
            List<Point> path = Path(from, to, swing, shape, count);
            if (reach < 1) path = Cut(path, reach);
            Shape(context, path, thick, shape, alpha, covered);
        }

        private static Point[] Piece(Point a, Point b, double width, bool tipStart, bool tipEnd, double grow)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 0.3) return null;
            double ux = dx / length, uy = dy / length, nx = -uy * width / 2, ny = ux * width / 2;
            double cap = width / 2;
            Point start = tipStart ? new Point(a.X - ux * grow, a.Y - uy * grow) : new Point(a.X - ux * cap, a.Y - uy * cap);
            Point end = tipEnd ? new Point(b.X + ux * grow, b.Y + uy * grow) : new Point(b.X + ux * cap, b.Y + uy * cap);
            if (tipStart && tipEnd)
            {
                Point mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                return new[] { start, new Point(mid.X + nx, mid.Y + ny), end, new Point(mid.X - nx, mid.Y - ny) };
            }
            if (tipStart) return new[] { start, new Point(end.X + nx, end.Y + ny), new Point(end.X - nx, end.Y - ny) };
            if (tipEnd) return new[] { new Point(start.X + nx, start.Y + ny), end, new Point(start.X - nx, start.Y - ny) };
            return new[] { new Point(start.X + nx, start.Y + ny), new Point(end.X + nx, end.Y + ny), new Point(end.X - nx, end.Y - ny), new Point(start.X - nx, start.Y - ny) };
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
