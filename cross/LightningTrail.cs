using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace CapriDesktop
{
    // The bolt she flashes from one spot to another when she teleports. beat fires when it lands, which is
    // when she actually moves, and done fires once it has faded.
    internal sealed class LightningTrail : Window
    {
        private readonly PixelRect room;
        private readonly double scale;
        private readonly List<Point> points = new List<Point>();
        private readonly List<Rect> covers;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly DispatcherTimer frames = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000.0 / 24.0) };
        private readonly Action beat;
        private readonly Action done;
        private bool beaten;
        private bool finished;

        private static readonly Color Red = Color.FromRgb(255, 33, 82);
        private static readonly Color Violet = Color.FromRgb(123, 61, 255);
        private static readonly Color Paper = Color.FromRgb(255, 244, 246);

        private LightningTrail(PixelRect room, double scale, PixelPoint from, PixelPoint to, List<PixelRect> covers, Action beat, Action done)
        {
            this.room = room;
            this.scale = scale > 0 ? scale : 1;
            this.covers = new List<Rect>();
            foreach (PixelRect cover in covers) this.covers.Add(Local(cover));
            this.beat = beat;
            this.done = done;
            Point a = Local(from), b = Local(to);
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double nx = -dy, ny = dx;
            double length = Math.Sqrt(nx * nx + ny * ny);
            if (length < 1) length = 1;
            Random random = new Random();
            for (int i = 0; i <= 8; i++)
            {
                double t = i / 8.0;
                double offset = i == 0 || i == 8 ? 0 : (random.NextDouble() * 2 - 1) * Math.Min(60 / this.scale, length * 0.08);
                points.Add(new Point(a.X + dx * t + nx / length * offset, a.Y + dy * t + ny / length * offset));
            }
            Look.Overlay(this, "Capri lightning");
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

        internal static LightningTrail Start(PixelRect room, double scale, PixelPoint from, PixelPoint to, List<PixelRect> covers, Action beat, Action done)
        {
            LightningTrail window = new LightningTrail(room, scale, from, to, covers, beat, done);
            window.Show();
            if (window.IsVisible) return window;
            window.Hide();
            return null;
        }

        private Rect Local(PixelRect rect)
        {
            return new Rect((rect.X - room.X) / scale, (rect.Y - room.Y) / scale, rect.Width / scale, rect.Height / scale);
        }

        private Point Local(PixelPoint point)
        {
            return new Point((point.X - room.X) / scale, (point.Y - room.Y) / scale);
        }

        private void Step()
        {
            if (finished) return;
            long age = clock.ElapsedMilliseconds;
            if (!beaten && age >= 60)
            {
                beaten = true;
                beat?.Invoke();
            }
            if (age >= 120) { Finish(); return; }
            if (Content is Control control) control.InvalidateVisual();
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

        private static bool Covered(Point at, List<Rect> covers)
        {
            foreach (Rect cover in covers) if (cover.Contains(at)) return true;
            return false;
        }

        private static void Stroke(DrawingContext context, Point from, Point to, List<Rect> covers, Pen pen, double dx, double dy)
        {
            Point a = new Point(from.X + dx, from.Y + dy);
            Point b = new Point(to.X + dx, to.Y + dy);
            double length = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            int steps = Math.Max(1, (int)Math.Ceiling(length / 6));
            for (int i = 0; i < steps; i++)
            {
                Point start = new Point(a.X + (b.X - a.X) * i / steps, a.Y + (b.Y - a.Y) * i / steps);
                Point end = new Point(a.X + (b.X - a.X) * (i + 1) / steps, a.Y + (b.Y - a.Y) * (i + 1) / steps);
                if (Covered(new Point((start.X + end.X) / 2, (start.Y + end.Y) / 2), covers)) continue;
                context.DrawLine(pen, start, end);
            }
        }

        private void PaintFrame(DrawingContext context)
        {
            double t = Math.Min(1, clock.ElapsedMilliseconds / 120.0);
            Pen violet = new Pen(new SolidColorBrush(Violet), 5);
            Pen red = new Pen(new SolidColorBrush(Red), 4);
            Pen paper = new Pen(new SolidColorBrush(Paper), 1.2);
            using (context.PushOpacity(1 - t * 0.6))
            {
                for (int i = 1; i < points.Count; i++)
                {
                    Stroke(context, points[i - 1], points[i], covers, violet, -3, 3);
                    Stroke(context, points[i - 1], points[i], covers, red, 0, 0);
                    Stroke(context, points[i - 1], points[i], covers, paper, 0, 0);
                }
            }
        }

        private sealed class Paint : Control
        {
            private readonly LightningTrail owner;

            internal Paint(LightningTrail owner) { this.owner = owner; }

            public override void Render(DrawingContext context)
            {
                owner.PaintFrame(context);
            }
        }
    }
}
