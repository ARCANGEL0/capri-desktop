using System;
using Avalonia;
using Avalonia.Media;

namespace CapriDesktop
{
    internal sealed partial class LightningTrail
    {
        private void PaintSpark(DrawingContext context)
        {
            if (points.Count < 2) return;
            long age = clock.ElapsedMilliseconds;
            Point from = points[0], to = points[points.Count - 1];
            double dx = to.X - from.X, dy = to.Y - from.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            Func<Point, Point, bool> blocked = null;
            if (covers.Count > 0) blocked = delegate(Point a, Point b) { return Covered(new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), covers); };
            RedSpark.Bolt(context, from, to, Math.Max(3, Math.Min(7, length / 60)), Math.Max(6, Math.Min(26, length * 0.05)), points[1].X * 0.37 + points[1].Y, (int)(age / 125), 1, 1, blocked);
        }
    }
}
