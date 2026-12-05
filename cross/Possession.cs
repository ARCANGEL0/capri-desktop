using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace CapriDesktop
{
    // The takeover she plays over a window: about two seconds of cracks and glitch marks spreading over its
    // bounds. Windows stacked above it are passed in as covers, so the effect doesn't draw over them.
    internal sealed class Possession : Window
    {
        private readonly PixelRect room;
        private readonly double scale;
        private readonly PixelRect target;
        private readonly List<PixelRect> covers;
        private readonly double entry;
        private readonly Func<PixelPoint?> pointer;
        private readonly Action done;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly DispatcherTimer frames = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000.0 / 24.0) };
        private readonly double[] extraU = { 0.18, 0.82, 0.28, 0.72, 0.42, 0.58, 0.14 };
        private readonly double[] extraV = { 0.24, 0.26, 0.68, 0.7, 0.12, 0.84, 0.5 };
        private readonly double[] extraSize = { 0.44, 0.5, 0.38, 0.42, 0.34, 0.4, 0.36 };
        private readonly int[] extraAt = { 650, 760, 880, 980, 1100, 1240, 1380 };
        private bool finished;

        private static readonly Color Red = Color.FromRgb(255, 33, 82);
        private static readonly Color Violet = Color.FromRgb(123, 61, 255);
        private static readonly Color Paper = Color.FromRgb(255, 244, 246);
        private static readonly Color Ink = Color.FromRgb(20, 16, 28);
        private static readonly Color Green = Color.FromRgb(58, 214, 235);

        private Possession(PixelRect room, double scale, PixelRect target, List<PixelRect> covers, double entry, Func<PixelPoint?> pointer, Action done)
        {
            this.room = room;
            this.scale = scale > 0 ? scale : 1;
            this.target = target;
            this.covers = covers;
            this.entry = entry;
            this.pointer = pointer;
            this.done = done;
            Look.Overlay(this, "Capri possession");
            Background = Brushes.Transparent;
            Focusable = false;
            IsHitTestVisible = false;
            Width = room.Width / this.scale;
            Height = room.Height / this.scale;
            Position = room.Position;
            Content = new Paint(this);
            frames.Tick += delegate { Program.Guard(Step); };
            Opened += delegate { Position = room.Position; frames.Start(); };
            Closed += delegate { Finish(); };
        }

        internal static Possession Start(PixelRect room, double scale, PixelRect target, List<PixelRect> covers, double entry, Func<PixelPoint?> pointer, Action done)
        {
            Possession window = new Possession(room, scale, target, covers, entry, pointer, done);
            window.Show();
            if (window.IsVisible) return window;
            window.Hide();
            return null;
        }

        private void Step()
        {
            if (finished) return;
            if (clock.ElapsedMilliseconds < 2000)
            {
                if (Content is Control control) control.InvalidateVisual();
                return;
            }
            Finish();
        }

        internal void Stop() { Finish(); }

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

        private List<Rect> LocalCovers()
        {
            List<Rect> found = new List<Rect>();
            foreach (PixelRect cover in covers) found.Add(Local(cover));
            return found;
        }

        private static bool Covered(Rect at, List<Rect> covers)
        {
            foreach (Rect cover in covers) if (at.Intersects(cover)) return true;
            return false;
        }

        private static double Hash(double i, double seed)
        {
            double v = Math.Sin(i * 127.1 + seed * 311.7) * 43758.5453;
            return v - Math.Floor(v);
        }

        private static double Clamp(double v, double a, double b) { return v < a ? a : v > b ? b : v; }

        private static List<Rect> Subtract(Rect at, Rect cut)
        {
            List<Rect> parts = new List<Rect>();
            if (!at.Intersects(cut) || cut.Width <= 0 || cut.Height <= 0) { parts.Add(at); return parts; }
            double left = Math.Max(at.X, cut.X), top = Math.Max(at.Y, cut.Y);
            double right = Math.Min(at.Right, cut.Right), bottom = Math.Min(at.Bottom, cut.Bottom);
            if (at.X < left) parts.Add(new Rect(at.X, at.Y, left - at.X, at.Height));
            if (right < at.Right) parts.Add(new Rect(right, at.Y, at.Right - right, at.Height));
            if (at.Y < top) parts.Add(new Rect(left, at.Y, right - left, top - at.Y));
            if (bottom < at.Bottom) parts.Add(new Rect(left, bottom, right - left, at.Bottom - bottom));
            return parts;
        }

        private static void Fill(DrawingContext context, Rect at, List<Rect> covers, IBrush brush, double alpha)
        {
            List<Rect> parts = new List<Rect> { at };
            foreach (Rect cover in covers)
            {
                List<Rect> next = new List<Rect>();
                foreach (Rect part in parts) next.AddRange(Subtract(part, cover));
                parts = next;
            }
            using (context.PushOpacity(alpha))
                foreach (Rect part in parts)
                    if (part.Width > 0 && part.Height > 0) context.DrawRectangle(brush, null, part);
        }

        private static void Line(DrawingContext context, Point from, Point to, List<Rect> covers, Pen pen)
        {
            Point middle = new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2);
            if (Covered(new Rect(middle, new Size(1, 1)), covers)) return;
            context.DrawLine(pen, from, to);
        }

        private static Point Edge(Rect at, double distance)
        {
            double perimeter = 2 * (at.Width + at.Height);
            distance = ((distance % perimeter) + perimeter) % perimeter;
            if (distance < at.Width) return new Point(at.X + distance, at.Y);
            if (distance < at.Width + at.Height) return new Point(at.Right, at.Y + distance - at.Width);
            if (distance < 2 * at.Width + at.Height) return new Point(at.Right - (distance - at.Width - at.Height), at.Bottom);
            return new Point(at.X, at.Bottom - (distance - 2 * at.Width - at.Height));
        }

        private void Lightning(DrawingContext context, Rect at, List<Rect> covers, int frame)
        {
            double perimeter = 2 * (at.Width + at.Height);
            double grow = Math.Min(1, (frame + 1) / 8.0);
            if (clock.ElapsedMilliseconds > 1750) grow = Math.Max(0, (2000 - clock.ElapsedMilliseconds) / 250.0);
            double half = grow * perimeter / 2;
            double start = Clamp(entry / scale, 0, at.Width);
            Pen violet = new Pen(new SolidColorBrush(Violet), 5);
            Pen red = new Pen(new SolidColorBrush(Red), 3.5);
            Pen paper = new Pen(new SolidColorBrush(Paper), 1.2);
            foreach (int way in new[] { 1, -1 })
            {
                int steps = Math.Max(2, (int)Math.Ceiling(half / 26));
                Point previous = Edge(at, start);
                for (int i = 1; i <= steps; i++)
                {
                    double distance = start + way * half * i / steps;
                    Point end = Edge(at, distance);
                    double offset = i == steps ? 0 : (i % 2 == 0 ? -1 : 1) * (2 + Hash(i, frame) * 6);
                    end = new Point(end.X + offset, end.Y + offset);
                    Line(context, previous, end, covers, violet);
                    Line(context, previous, end, covers, red);
                    Line(context, previous, end, covers, paper);
                    previous = end;
                }
            }
        }

        private void Eye(DrawingContext context, Point at, double radius, double open, Point look)
        {
            if (open <= 0) return;
            IBrush ink = new SolidColorBrush(Ink);
            IBrush blue = new SolidColorBrush(Green);
            IBrush paper = new SolidColorBrush(Paper);
            context.DrawEllipse(ink, null, at, radius, radius * open);
            if (open < 0.5) return;
            Point iris = new Point(at.X + look.X, at.Y + look.Y);
            context.DrawEllipse(blue, null, iris, radius * 0.62, radius * 0.62 * open);
            context.DrawEllipse(paper, null, iris, radius * 0.24, radius * 0.24 * open);
        }

        private sealed class Paint : Control
        {
            private readonly Possession owner;

            internal Paint(Possession owner) { this.owner = owner; }

            public override void Render(DrawingContext context)
            {
                owner.PaintFrame(context);
            }
        }

        private void PaintFrame(DrawingContext context)
        {
            Rect at = Local(target);
            if (at.Width <= 0 || at.Height <= 0) return;
            List<Rect> covers = LocalCovers();
            long age = clock.ElapsedMilliseconds;
            int frame = (int)(age / (1000.0 / 24.0));

            if (frame == 0) Fill(context, at, covers, new SolidColorBrush(Ink), 0.72);

            int slices = age > 1750 ? 2 : 6;
            for (int i = 0; i < slices; i++)
            {
                double y = at.Y + Hash(i, frame >> 1) * at.Height;
                double width = at.Width * (0.2 + Hash(i, frame + 17) * 0.5);
                double x = at.X + Hash(i, frame + 31) * Math.Max(0, at.Width - width);
                double height = 2 + Hash(i, frame + 47) * 9;
                Color colour = i % 5 == 0 ? Paper : i % 5 == 1 ? Red : i % 5 == 2 ? Green : Violet;
                Fill(context, new Rect(x, y, width, height), covers, new SolidColorBrush(colour), 0.9);
            }

            Lightning(context, at, covers, frame);

            double open = age < 250 ? 0 : age < 500 ? 0.45 : 1;
            if (age > 1050 && age < 1220) open = 0.12;
            if (age > 1750) open = Math.Max(0, (2000 - age) / 250.0);
            if (open <= 0) return;

            double radius = Math.Max(6, Math.Min(30, Math.Min(at.Width, at.Height) * 0.085));
            Point centre = new Point(at.X + at.Width / 2 + (Hash(frame, 3) - 0.5) * 2, at.Y + at.Height * 0.46 + (Hash(frame, 4) - 0.5) * 2);
            PixelPoint? located = pointer?.Invoke();
            Point look = new Point();
            if (located.HasValue)
            {
                Point seen = new Point((located.Value.X - room.X) / scale, (located.Value.Y - room.Y) / scale);
                Point direction = new Point(seen.X - centre.X, seen.Y - centre.Y);
                double length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
                if (length > 0.01) look = new Point(Clamp(direction.X / length, -1, 1) * radius * 0.3, Clamp(direction.Y / length, -1, 1) * radius * 0.25);
            }
            for (int i = 0; i < extraU.Length; i++)
            {
                if (age < extraAt[i]) continue;
                Point extra = new Point(at.X + extraU[i] * at.Width, at.Y + extraV[i] * at.Height);
                if (Covered(new Rect(extra.X - radius, extra.Y - radius, radius * 2, radius * 2), covers)) continue;
                double k = Math.Min(1, (age - extraAt[i]) / 150.0);
                Eye(context, extra, radius * extraSize[i], open * k, look);
            }
            Eye(context, new Point(centre.X - radius * 1.55, centre.Y - radius * 0.3), radius, open, look);
            Eye(context, new Point(centre.X + radius * 1.55, centre.Y - radius * 0.3), radius, open, look);

            if (open > 0.6 && !Covered(new Rect(centre.X - radius * 2.5, centre.Y, radius * 5, radius * 2), covers))
            {
                Pen violet = new Pen(new SolidColorBrush(Violet), Math.Max(3, radius * 0.42));
                Pen ink = new Pen(new SolidColorBrush(Ink), Math.Max(3, radius * 0.42));
                Pen paper = new Pen(new SolidColorBrush(Paper), Math.Max(1, radius * 0.2));
                Point previous = new Point(centre.X - radius * 2.4, centre.Y + radius * 1.3);
                for (int i = 1; i <= 6; i++)
                {
                    Point next = new Point(centre.X - radius * 2.4 + i * radius * 0.8, centre.Y + radius * (i % 2 == 0 ? -0.1 : 0.6));
                    context.DrawLine(violet, previous, next);
                    context.DrawLine(ink, previous, next);
                    context.DrawLine(paper, previous, next);
                    previous = next;
                }
            }
        }
    }
}
