using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace CapriDesktop
{
    // The pointer she uses to show you something: it slams onto the target with a label, follows the
    // target if it moves, and pulls back when she's done.
    internal sealed class GuideFx : Window
    {
        private readonly PixelRect room;
        private readonly double scale;
        private readonly PixelPoint origin;
        private readonly PixelRect target;
        private readonly string tag;
        private readonly Action done;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Stopwatch reel = new Stopwatch();
        private readonly DispatcherTimer frames = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000.0 / 24.0) };
        private readonly int[] slam = { 64, 36, 16, 4, 11, 7 };
        private bool retracting;
        private bool finished;
        private long tapped = -10000;

        private static readonly Color Red = Color.FromRgb(255, 33, 82);
        private static readonly Color Violet = Color.FromRgb(123, 61, 255);
        private static readonly Color Paper = Color.FromRgb(255, 244, 246);
        private static readonly Color Ink = Color.FromRgb(20, 16, 28);

        internal Func<PixelPoint?> Follow { get; set; }

        private GuideFx(PixelRect room, double scale, PixelPoint from, PixelRect target, string label, Action done)
        {
            this.room = room;
            this.scale = scale > 0 ? scale : 1;
            this.origin = from;
            this.target = target;
            this.tag = label ?? "";
            this.done = done;
            Look.Overlay(this, "Capri guide", false);
            Background = Brushes.Transparent;
            Focusable = false;
            IsHitTestVisible = false;
            Width = room.Width / this.scale;
            Height = room.Height / this.scale;
            Position = room.Position;
            Content = new Paint(this);
            frames.Tick += delegate { Program.Guard(Step); };
            Opened += delegate { Position = room.Position; HerCursor.ClicksThrough(this); frames.Start(); };
            Closed += delegate { Finish(); };
        }

        internal static GuideFx Start(PixelRect room, double scale, PixelPoint from, PixelRect target, string label, Action done)
        {
            GuideFx window = new GuideFx(room, scale, from, target, label, done);
            window.Show();
            if (window.IsVisible) return window;
            window.Hide();
            return null;
        }

        internal void Tap()
        {
            if (finished) return;
            tapped = clock.ElapsedMilliseconds;
            if (Content is Control control) control.InvalidateVisual();
        }

        internal void Retract()
        {
            if (finished || retracting) return;
            retracting = true;
            reel.Restart();
        }

        internal void Stop() { Finish(); }

        private void Step()
        {
            if (finished) return;
            if (retracting && reel.ElapsedMilliseconds >= 250) { Finish(); return; }
            if (Content is Control control) control.InvalidateVisual();
        }

        private void Finish()
        {
            if (finished) return;
            finished = true;
            frames.Stop();
            if (IsVisible) Close();
            done?.Invoke();
        }

        private Rect Local(PixelRect rect)
        {
            return new Rect((rect.X - room.X) / scale, (rect.Y - room.Y) / scale, rect.Width / scale, rect.Height / scale);
        }

        private Point Local(PixelPoint point)
        {
            return new Point((point.X - room.X) / scale, (point.Y - room.Y) / scale);
        }

        private static double Clamp(double v, double a, double b) { return v < a ? a : v > b ? b : v; }

        private static double Hash(double i, double seed)
        {
            double v = Math.Sin(i * 127.1 + seed * 311.7) * 43758.5453;
            return v - Math.Floor(v);
        }

        private static Point Along(Point a, Point b, double u)
        {
            return new Point(a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u);
        }

        private Point Aim()
        {
            double wide = Math.Max(12, room.Width / scale);
            double tall = Math.Max(12, room.Height / scale);
            Rect box = Local(target);
            Point p = Local(origin);
            if (box.Width <= 0 || box.Height <= 0)
                return new Point(Clamp(p.X, 6, wide - 6), Clamp(p.Y, 6, tall - 6));
            double inset = Math.Min(24, Math.Min(box.Width / 3, box.Height / 3));
            double x = Clamp(Clamp(p.X, box.X + inset, box.Right - inset), 6, wide - 6);
            double y = Clamp(Clamp(p.Y, box.Y + inset, box.Bottom - inset), 6, tall - 6);
            return new Point(x, y);
        }

        private void Bolt(DrawingContext context, Point from, Point to, int frame)
        {
            double dx = to.X - from.X, dy = to.Y - from.Y;
            double nx = -dy, ny = dx;
            double length = Math.Sqrt(nx * nx + ny * ny);
            if (length < 1) length = 1;
            double jitter = Math.Min(40 / scale, length * 0.12);
            List<Point> points = new List<Point>();
            for (int i = 0; i <= 8; i++)
            {
                double u = i / 8.0;
                double offset = i == 0 || i == 8 ? 0 : (Hash(i, frame + 1) * 2 - 1) * jitter;
                points.Add(new Point(from.X + dx * u + nx / length * offset, from.Y + dy * u + ny / length * offset));
            }
            Pen violet = new Pen(new SolidColorBrush(Violet), 5);
            Pen red = new Pen(new SolidColorBrush(Red), 3.5);
            Pen paper = new Pen(new SolidColorBrush(Paper), 1.2);
            for (int i = 1; i < points.Count; i++)
            {
                context.DrawLine(violet, new Point(points[i - 1].X - 3, points[i - 1].Y + 3), new Point(points[i].X - 3, points[i].Y + 3));
                context.DrawLine(red, points[i - 1], points[i]);
                context.DrawLine(paper, points[i - 1], points[i]);
            }
        }

        private static Geometry Arrow(Point tip, Point from, double ox, double oy)
        {
            double angle = Math.Atan2(tip.Y - from.Y, tip.X - from.X);
            StreamGeometry shape = new StreamGeometry();
            using (StreamGeometryContext context = shape.Open())
            {
                context.BeginFigure(new Point(tip.X + ox, tip.Y + oy), true);
                context.LineTo(new Point(tip.X - Math.Cos(angle - 0.45) * 16 + ox, tip.Y - Math.Sin(angle - 0.45) * 16 + oy));
                context.LineTo(new Point(tip.X - Math.Cos(angle + 0.45) * 16 + ox, tip.Y - Math.Sin(angle + 0.45) * 16 + oy));
                context.EndFigure(true);
            }
            return shape;
        }

        private void Wire(DrawingContext context, Point a, Point b, int frame, double back)
        {
            double grow = Math.Min(1, (frame + 1) / 2.0) * (1 - back);
            if (grow <= 0) return;
            Point end = Along(a, b, grow);
            double dx = end.X - a.X, dy = end.Y - a.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1) return;
            Pen violet = new Pen(new SolidColorBrush(Violet), 4);
            Pen paper = new Pen(new SolidColorBrush(Paper), 2);
            double shift = Math.Floor(frame / 2.0) * 5 % 15;
            for (double d = -shift; d < length; d += 15)
            {
                double s = Clamp(d, 0, length);
                double e = Clamp(d + 9, 0, length);
                if (e <= s) continue;
                Point p = new Point(a.X + dx * s / length, a.Y + dy * s / length);
                Point q = new Point(a.X + dx * e / length, a.Y + dy * e / length);
                context.DrawLine(violet, new Point(p.X - 2, p.Y + 2), new Point(q.X - 2, q.Y + 2));
                context.DrawLine(paper, p, q);
            }
            if (back > 0) return;
            IBrush violetFill = new SolidColorBrush(Violet);
            IBrush paperFill = new SolidColorBrush(Paper);
            IBrush inkFill = new SolidColorBrush(Ink);
            for (int i = 0; i < 3; i++)
            {
                double u = (Math.Floor(frame / 2.0) * 0.06 + i / 3.0) % 1;
                if (u > grow) continue;
                Point p = Along(a, b, u);
                double px = Math.Round(p.X), py = Math.Round(p.Y);
                context.DrawRectangle(violetFill, null, new Rect(px - 3, py - 1, 5, 5));
                context.DrawRectangle(paperFill, null, new Rect(px - 2, py - 2, 5, 5));
                if (i > 0) context.DrawRectangle(inkFill, null, new Rect(px - 1, py - 1, 2, 2));
            }
            if (grow >= 1)
            {
                context.DrawGeometry(violetFill, null, Arrow(b, a, -2, 2));
                context.DrawGeometry(new SolidColorBrush(Red), null, Arrow(b, a, 0, 0));
            }
        }

        private static void Eye(DrawingContext context, Point at, double radius, double open, Point look)
        {
            if (open <= 0) return;
            context.DrawEllipse(new SolidColorBrush(Ink), null, at, radius, radius * open);
            if (open < 0.5) return;
            double dx = look.X - at.X, dy = look.Y - at.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 0.01) return;
            Point iris = new Point(at.X + dx / length * radius * 0.3, at.Y + dy / length * radius * 0.25);
            context.DrawEllipse(new SolidColorBrush(Violet), null, iris, radius * 0.62, radius * 0.62 * open);
            context.DrawEllipse(new SolidColorBrush(Paper), null, iris, radius * 0.24, radius * 0.24 * open);
        }

        private Rect Reticle(DrawingContext context, Rect box, int frame, double back, long tapAge)
        {
            double wide = Math.Max(4, room.Width / scale);
            double tall = Math.Max(4, room.Height / scale);
            double pad = frame < slam.Length ? slam[frame] : 7;
            if (tapAge < 84) pad += 6;
            pad += back * 60;
            double x0 = Clamp(box.X - pad, 4, wide - 4);
            double y0 = Clamp(box.Y - pad, 4, tall - 4);
            double x1 = Clamp(box.Right + pad, 4, wide - 4);
            double y1 = Clamp(box.Bottom + pad, 4, tall - 4);
            Rect frameBox = new Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
            if ((frame < 8 || frame % 8 != 7) && frameBox.Width > 0 && frameBox.Height > 0)
            {
                double arm = Math.Min(28, Math.Min(frameBox.Width / 3, frameBox.Height / 3));
                bool flash = frame < 5 || tapAge < 84;
                Pen violet = new Pen(new SolidColorBrush(Violet), 5);
                Pen body = new Pen(new SolidColorBrush(flash ? Paper : Red), 4);
                Point[] corners = { new Point(x0, y0), new Point(x1, y0), new Point(x0, y1), new Point(x1, y1) };
                int[] horizontal = { 1, -1, 1, -1 };
                int[] vertical = { 1, 1, -1, -1 };
                for (int i = 0; i < corners.Length; i++)
                {
                    Point corner = corners[i];
                    double sx = horizontal[i], sy = vertical[i];
                    foreach (Pen pen in new[] { violet, body })
                    {
                        double ox = pen == violet ? -2 : 0;
                        double oy = pen == violet ? 2 : 0;
                        context.DrawLine(pen, new Point(corner.X + ox, corner.Y + sy * arm + oy), new Point(corner.X + ox, corner.Y + oy));
                        context.DrawLine(pen, new Point(corner.X + ox, corner.Y + oy), new Point(corner.X + sx * arm + ox, corner.Y + oy));
                    }
                }
                if (back <= 0 && frame >= 6 && frameBox.Width > 90 && frameBox.Height > 60)
                {
                    double open = Math.Min(1, (frame - 6) / 3.0) * (frame % 70 > 66 ? 0.15 : 1);
                    double radius = Math.Min(8, Math.Max(3, arm * 0.35));
                    Point centre = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
                    Eye(context, new Point(x0 + 4, y0 + 4), radius, open, centre);
                    Eye(context, new Point(x1 - 4, y1 - 4), radius, open, centre);
                }
            }
            return frameBox;
        }

        private void Label(DrawingContext context, Rect frameBox, int frame, double back)
        {
            if (tag.Length == 0 || back > 0 || frame < 4) return;
            FormattedText words = Look.Text(tag.ToUpperInvariant(), Look.Bold, 11, Paper);
            double tw = words.WidthIncludingTrailingWhitespace + 14;
            double wide = Math.Max(4, room.Width / scale);
            double tall = Math.Max(4, room.Height / scale);
            double tx = Clamp(frameBox.X, 4, Math.Max(4, wide - tw - 4));
            double ty = frameBox.Y > 30 ? frameBox.Y - 24 : frameBox.Bottom + 6;
            ty = Clamp(ty, 4, Math.Max(4, tall - 23)) - (frame < 6 ? (6 - frame) * 4 : 0);
            Rect at = new Rect(tx, ty, tw, 19);
            context.DrawRectangle(new SolidColorBrush(Violet), null, new Rect(at.X - 2, at.Y + 2, at.Width, at.Height));
            context.DrawRectangle(new SolidColorBrush(Red), null, at);
            context.DrawText(words, new Point(tx + 7, ty + 13.5));
        }

        private void PaintFrame(DrawingContext context)
        {
            long age = clock.ElapsedMilliseconds;
            int frame = (int)(age / (1000.0 / 24.0));
            PixelPoint? live = Follow != null ? Follow() : null;
            Point start = Local(live.HasValue ? live.Value : origin);
            Point aim = Aim();
            double back = retracting ? Math.Min(1, reel.ElapsedMilliseconds / 250.0) : 0;
            long tapAge = age - tapped;
            using (context.PushOpacity(1 - back * 0.7))
            {
                if (age < 260)
                {
                    using (context.PushOpacity(1 - age / 260.0 * 0.75)) Bolt(context, start, aim, frame);
                }
                Wire(context, start, aim, frame, back);
                if (tapAge >= 0 && tapAge < 120)
                {
                    using (context.PushOpacity(1 - tapAge / 120.0))
                    {
                        Bolt(context, start, aim, frame + 13);
                        double radius = 10 + tapAge / 120.0 * 24;
                        Rect outer = new Rect(aim.X - radius - 2, aim.Y - radius + 2, radius * 2, radius * 2);
                        Rect inner = new Rect(aim.X - radius, aim.Y - radius, radius * 2, radius * 2);
                        context.DrawRectangle(null, new Pen(new SolidColorBrush(Violet), 4), outer);
                        context.DrawRectangle(null, new Pen(new SolidColorBrush(Red), 3), inner);
                    }
                }
                Rect frameBox = Reticle(context, Local(target), frame, back, tapAge);
                Label(context, frameBox, frame, back);
            }
        }

        private sealed class Paint : Control
        {
            private readonly GuideFx owner;

            internal Paint(GuideFx owner) { this.owner = owner; }

            public override void Render(DrawingContext context)
            {
                owner.PaintFrame(context);
            }
        }
    }
}
