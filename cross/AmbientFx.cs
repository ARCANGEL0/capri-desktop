using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace CapriDesktop
{
    // One click-through window over her whole room for the small ambient effects: shards where she stands,
    // zaps toward the mouse, a satellite crossing the screen, glyphs and rings. Only so many can be alive
    // at once (Limit), so it never piles up.
    internal sealed class AmbientFx : Window
    {
        private const int Limit = 160;
        private const int ShardFx = 1;
        private const int ZapFx = 2;
        private const int SatelliteFx = 3;
        private const int GlyphFx = 4;
        private const int RingFx = 5;

        private readonly PixelRect room;
        private readonly double scale;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly DispatcherTimer frames = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000.0 / 24.0) };
        private readonly List<Particle> effects = new List<Particle>();
        private readonly Random random = new Random(941);
        private bool finished;

        private static readonly Color Red = Color.FromRgb(255, 33, 82);
        private static readonly Color Green = Color.FromRgb(54, 255, 122);
        private static readonly Color Ink = Color.FromRgb(20, 16, 28);
        private static readonly Color Violet = Color.FromRgb(123, 61, 255);
        private static readonly Color Paper = Color.FromRgb(255, 244, 246);
        private static readonly Color Cyan = Color.FromRgb(53, 246, 255);

        private AmbientFx(PixelRect room, double scale)
        {
            this.room = room;
            this.scale = scale > 0 && !double.IsNaN(scale) && !double.IsInfinity(scale) ? scale : 1;
            Look.Overlay(this, "Capri ambient", false);
            Background = Brushes.Transparent;
            Focusable = false;
            IsHitTestVisible = false;
            Width = Math.Max(0, Finite(room.Width / this.scale, 0));
            Height = Math.Max(0, Finite(room.Height / this.scale, 0));
            Position = room.Position;
            Content = new Paint(this);
            frames.Tick += delegate { Program.Guard(Step); };
            Opened += delegate { Position = room.Position; HerCursor.ClicksThrough(this); if (!finished) frames.Start(); };
            Closed += delegate { Finish(); };
        }

        internal static AmbientFx Start(PixelRect room, double scale)
        {
            AmbientFx window = new AmbientFx(room, scale);
            window.Show();
            if (window.IsVisible) return window;
            window.Hide();
            return null;
        }

        private Point Local(PixelPoint point)
        {
            return new Point((point.X - room.X) / scale, (point.Y - room.Y) / scale);
        }

        private void Invalidate()
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                if (Content is Control control) control.InvalidateVisual();
                return;
            }
            Dispatcher.UIThread.Post(delegate { if (!finished && Content is Control control) control.InvalidateVisual(); });
        }

        private void Step()
        {
            if (finished) return;
            long now = clock.ElapsedMilliseconds;
            List<Particle> expired = null;
            for (int i = effects.Count - 1; i >= 0; i--)
            {
                Particle effect = effects[i];
                if (now - effect.born < effect.life) continue;
                if (expired == null) expired = new List<Particle>();
                expired.Add(effect);
                effects.RemoveAt(i);
            }
            if (expired != null)
                foreach (Particle effect in expired) effect.FireDone();
            if (Content is Control control) control.InvalidateVisual();
        }

        internal void Stop()
        {
            if (finished) return;
            finished = true;
            frames.Stop();
            foreach (Particle effect in effects) effect.FireDone();
            effects.Clear();
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(delegate { if (IsVisible) Close(); });
                return;
            }
            if (IsVisible) Close();
        }

        private void Finish()
        {
            if (finished) return;
            Stop();
        }

        private void Add(Particle effect)
        {
            if (finished) return;
            while (effects.Count >= Limit)
            {
                Particle old = effects[0];
                effects.RemoveAt(0);
                old.FireDone();
                if (finished) return;
            }
            effects.Add(effect);
            Invalidate();
        }

        internal void Shard(PixelPoint at)
        {
            if (finished) return;
            Add(new Particle
            {
                kind = ShardFx,
                born = clock.ElapsedMilliseconds,
                life = 1900 + random.Next(0, 1001),
                a = Local(at),
                seed = random.NextDouble() * 1000,
                dx = (random.NextDouble() * 2 - 1) * 26,
                dy = -28 - random.NextDouble() * 34,
                size = 3.5 + random.NextDouble() * 5.5,
                spin = (random.NextDouble() * 2 - 1) * 1.8
            });
        }

        internal void Zap(PixelPoint from, PixelPoint to)
        {
            if (finished) return;
            Add(new Particle
            {
                kind = ZapFx,
                born = clock.ElapsedMilliseconds,
                life = 140 + random.Next(0, 81),
                a = Local(from),
                b = Local(to),
                seed = random.NextDouble() * 1000,
                size = Math.Max(1.4, Math.Min(4.2, Distance(Local(from), Local(to)) / 40.0))
            });
        }

        internal void Satellite(PixelPoint from, PixelPoint to, Action done)
        {
            if (finished) return;
            Add(new Particle
            {
                kind = SatelliteFx,
                born = clock.ElapsedMilliseconds,
                life = 9500,
                a = Local(from),
                b = Local(to),
                seed = random.NextDouble() * 1000,
                done = done
            });
        }

        internal void Glyph(PixelPoint at, string text)
        {
            if (finished) return;
            if (string.IsNullOrEmpty(text)) return;
            string shown = text.Length > 24 ? text.Substring(0, 24) : text;
            Add(new Particle
            {
                kind = GlyphFx,
                born = clock.ElapsedMilliseconds,
                life = 900 + random.Next(0, 250),
                a = Local(at),
                seed = random.NextDouble() * 1000,
                text = shown,
                size = 9 + random.NextDouble() * 3
            });
        }

        internal void Ring(PixelPoint at, double size)
        {
            if (finished) return;
            double radius = Finite(size, 40);
            Add(new Particle
            {
                kind = RingFx,
                born = clock.ElapsedMilliseconds,
                life = 380 + random.Next(0, 180),
                a = Local(at),
                seed = random.NextDouble() * 1000,
                size = Clamp(radius, 1, 600)
            });
        }

        private void PaintFrame(DrawingContext context)
        {
            if (finished) return;
            long now = clock.ElapsedMilliseconds;
            int frame = (int)(now / (1000.0 / 24.0));
            for (int i = 0; i < effects.Count; i++)
            {
                Particle effect = effects[i];
                long age = now - effect.born;
                if (age < 0 || age > effect.life) continue;
                if (effect.kind == ShardFx) DrawShard(context, effect, age);
                else if (effect.kind == ZapFx) DrawZap(context, effect, age, frame);
                else if (effect.kind == SatelliteFx) DrawSatellite(context, effect, age, frame);
                else if (effect.kind == GlyphFx) DrawGlyph(context, effect, age);
                else if (effect.kind == RingFx) DrawRing(context, effect, age);
            }
        }

        private static void DrawShard(DrawingContext context, Particle effect, long age)
        {
            double t = Clamp(age / (double)effect.life, 0, 1);
            double alpha = t < 0.12 ? t / 0.12 : 1 - t;
            if (alpha <= 0) return;
            double seconds = age / 1000.0;
            Point at = new Point(effect.a.X + effect.dx * seconds + Math.Sin(seconds * 3 + effect.seed) * 2.5,
                effect.a.Y + effect.dy * seconds);
            double angle = effect.seed * 0.1 + effect.spin * seconds + Math.Sin(seconds * 11 + effect.seed) * 0.42;
            double size = effect.size * (1.1 - 0.35 * t);
            Point tip = Turn(new Point(at.X, at.Y - size * 1.9), at, angle);
            Point left = Turn(new Point(at.X - size * 0.62, at.Y + size * 0.85), at, angle);
            Point right = Turn(new Point(at.X + size * 0.45, at.Y + size * 0.7), at, angle);
            using (context.PushOpacity(alpha))
            {
                context.DrawGeometry(new SolidColorBrush(Red), null, Polygon(new[] { tip, left, right }));
                context.DrawGeometry(new SolidColorBrush(Ink), null, Polygon(new[] { tip, Turn(new Point(at.X - size * 0.12, at.Y + size * 0.2), at, angle), right }));
                Pen edge = new Pen(new SolidColorBrush(Paper), 0.9);
                context.DrawLine(edge, tip, left);
                context.DrawLine(edge, left, right);
            }
        }

        private static void DrawZap(DrawingContext context, Particle effect, long age, int frame)
        {
            double t = Clamp(age / (double)effect.life, 0, 1);
            double alpha = 1 - t * 0.85;
            if (alpha <= 0) return;
            double dx = effect.b.X - effect.a.X, dy = effect.b.Y - effect.a.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1) length = 1;
            double nx = -dy / length, ny = dx / length;
            for (int k = 0; k < 2; k++)
            {
                double shift = k == 0 ? -2.5 : 2.5;
                Point from = new Point(effect.a.X + nx * shift, effect.a.Y + ny * shift);
                Point to = new Point(effect.b.X + nx * shift, effect.b.Y + ny * shift);
                Bolt(context, from, to, effect.seed + k * 37, frame, Math.Max(4, Math.Min(16, length * 0.13)),
                    alpha * (k == 0 ? 1 : 0.82), effect.size * (k == 0 ? 1 : 0.72));
            }
        }

        private static void DrawSatellite(DrawingContext context, Particle effect, long age, int frame)
        {
            double total = effect.life;
            double align = Ease(Clamp((age - 800) / 1700.0, 0, 1));
            double flight = Ease(Clamp((age - 2300) / 5900.0, 0, 1));
            double home = Ease(Clamp((age - 8200) / 1300.0, 0, 1));
            Point star = Along(Along(effect.a, effect.b, flight), effect.b, home * 0.4);
            double fade = age > 8600 ? 1 - Clamp((age - 8600) / 900.0, 0, 1) : 1;

            List<Point> path = new List<Point>();
            for (int i = 0; i < 12; i++) path.Add(Along(effect.a, effect.b, i / 11.0));
            if (align > 0.2)
            {
                using (context.PushOpacity(align * 0.45))
                {
                    Pen line = new Pen(new SolidColorBrush(Violet), 1);
                    for (int i = 1; i < path.Count; i++) context.DrawLine(line, path[i - 1], path[i]);
                }
            }
            using (context.PushOpacity(0.35 + 0.55 * align))
            {
                for (int i = 0; i < path.Count; i++)
                {
                    double seed = effect.seed + i * 13;
                    double lift = Clamp((age - i * 45) / 1300.0, 0, 1);
                    Point origin = new Point(effect.a.X + (Hash(i, seed) - 0.5) * 30,
                        effect.a.Y + (Hash(i, seed + 7) - 0.5) * 22);
                    Point target = path[i];
                    Point mote = new Point(origin.X + (target.X - origin.X) * Ease(lift),
                        origin.Y + (target.Y - origin.Y) * Ease(lift) - Math.Sin(Math.PI * lift) * (12 + Hash(i, seed + 19) * 16));
                    IBrush colour = new SolidColorBrush(i % 4 == 0 ? Red : i % 4 == 1 ? Green : i % 4 == 2 ? Cyan : Paper);
                    double radius = 1 + Hash(i, seed + 31) * 2.2;
                    context.DrawEllipse(colour, null, mote, radius, radius);
                }
            }

            if (age < 2500)
            {
                double charge = age < 400 ? age / 400.0 : 1 - Clamp((age - 1900) / 600.0, 0, 1);
                Charge(context, effect.a, effect.seed, frame, charge * 0.8);
            }
            if (age > 1600 && age < 3500)
            {
                double surge = Math.Sin(Math.PI * Clamp((age - 1600) / 1900.0, 0, 1));
                Bolt(context, effect.a, star, effect.seed + 91, frame, 11, surge * 0.9, 2.2);
            }

            if (fade <= 0) return;
            double pulse = 1 + Math.Sin(age / 95.0 + effect.seed) * 0.12;
            double radiusStar = (12 + 3 * Math.Sin(age / 240.0 + effect.seed)) * pulse * (1 - home * 0.5);
            DrawStar(context, star, Math.Max(1, radiusStar), effect.seed * 0.02 + age / 2600.0, fade);
            if (age > 6500)
            {
                double twinkle = (1 - Math.Abs(Math.Sin(age / 260.0))) * fade;
                using (context.PushOpacity(twinkle))
                {
                    Pen glint = new Pen(new SolidColorBrush(Cyan), 1.2);
                    context.DrawLine(glint, new Point(star.X - radiusStar * 1.9, star.Y), new Point(star.X - radiusStar * 1.25, star.Y));
                    context.DrawLine(glint, new Point(star.X + radiusStar * 1.25, star.Y), new Point(star.X + radiusStar * 1.9, star.Y));
                    context.DrawLine(glint, new Point(star.X, star.Y - radiusStar * 1.9), new Point(star.X, star.Y - radiusStar * 1.25));
                    context.DrawLine(glint, new Point(star.X, star.Y + radiusStar * 1.25), new Point(star.X, star.Y + radiusStar * 1.9));
                }
            }
        }

        private static void DrawGlyph(DrawingContext context, Particle effect, long age)
        {
            double t = Clamp(age / (double)effect.life, 0, 1);
            double alpha = t < 0.15 ? t / 0.15 : 1 - t;
            if (alpha <= 0) return;
            Point at = new Point(effect.a.X + Math.Sin(t * 6 + effect.seed) * 3, effect.a.Y - t * 34);
            Color colour = (int)(effect.seed) % 3 == 0 ? Violet : Cyan;
            using (context.PushOpacity(alpha))
            {
                context.DrawText(Look.Text(effect.text, Look.Regular, effect.size, colour), at);
                Pen underscore = new Pen(new SolidColorBrush(colour), 1);
                context.DrawLine(underscore, new Point(at.X, at.Y + effect.size + 3), new Point(at.X + 10 + (effect.seed % 12), at.Y + effect.size + 3));
                context.DrawEllipse(new SolidColorBrush(Paper), null, new Point(at.X - 4, at.Y + effect.size * 0.45), 1.2, 1.2);
            }
        }

        private static void DrawRing(DrawingContext context, Particle effect, long age)
        {
            double t = Clamp(age / (double)effect.life, 0, 1);
            double alpha = (1 - t) * (1 - t);
            if (alpha <= 0) return;
            double radius = Math.Max(1, effect.size) * (0.35 + 1.25 * Ease(t));
            using (context.PushOpacity(alpha))
            {
                context.DrawEllipse(null, new Pen(new SolidColorBrush(Red), Math.Max(1, 4 * (1 - t))), effect.a, radius, radius);
                context.DrawEllipse(null, new Pen(new SolidColorBrush(Violet), Math.Max(0.8, 2 * (1 - t))), effect.a, radius * 0.72, radius * 0.72);
                context.DrawEllipse(new SolidColorBrush(Paper), null, effect.a, Math.Max(0.5, 2 * (1 - t)), Math.Max(0.5, 2 * (1 - t)));
            }
        }

        private static void Bolt(DrawingContext context, Point from, Point to, double seed, int frame, double amplitude, double alpha, double width)
        {
            if (alpha <= 0) return;
            List<Point> points = Jagged(from, to, seed, frame, 6, amplitude);
            using (context.PushOpacity(alpha))
            {
                Pen glow = new Pen(new SolidColorBrush(Violet), width * 2);
                Pen red = new Pen(new SolidColorBrush(Red), width);
                Pen paper = new Pen(new SolidColorBrush(Paper), Math.Max(0.6, width * 0.35));
                Trace(context, points, glow);
                Trace(context, points, red);
                Trace(context, points, paper);
                Forks(context, points, seed, frame, red, amplitude * 1.3);
                Forks(context, points, seed + 17, frame, paper, amplitude * 0.8);
            }
        }

        private static void Charge(DrawingContext context, Point at, double seed, int frame, double alpha)
        {
            if (alpha <= 0) return;
            using (context.PushOpacity(alpha))
            {
                Pen red = new Pen(new SolidColorBrush(Red), 1.6);
                Pen paper = new Pen(new SolidColorBrush(Paper), 0.7);
                for (int i = 0; i < 8; i++)
                {
                    double angle = Hash(i, seed) * Math.PI * 2 + frame * 0.03;
                    double inner = 7 + Hash(i, seed + 11) * 12;
                    double outer = inner + 4 + Hash(i, seed + 23) * 10;
                    Point start = new Point(at.X + Math.Cos(angle) * inner, at.Y + Math.Sin(angle) * inner);
                    Point end = new Point(at.X + Math.Cos(angle + 0.4) * outer, at.Y + Math.Sin(angle + 0.4) * outer);
                    context.DrawLine(red, start, end);
                    context.DrawLine(paper, start, end);
                }
            }
        }

        private static void DrawStar(DrawingContext context, Point centre, double radius, double spin, double alpha)
        {
            if (radius <= 0 || alpha <= 0) return;
            using (context.PushOpacity(alpha))
            {
                context.DrawGeometry(new SolidColorBrush(Violet), null, Star(centre, radius, spin));
                context.DrawGeometry(new SolidColorBrush(Red), null, Star(centre, radius * 0.62, spin + Math.PI / 8));
                context.DrawEllipse(new SolidColorBrush(Paper), null, centre, radius * 0.12, radius * 0.12);
                Pen spike = new Pen(new SolidColorBrush(Paper), 1.1);
                for (int i = 0; i < 4; i++)
                {
                    double angle = spin + i * Math.PI / 2;
                    Point inner = new Point(centre.X + Math.Cos(angle) * radius * 0.45, centre.Y + Math.Sin(angle) * radius * 0.45);
                    Point outer = new Point(centre.X + Math.Cos(angle) * radius * 1.45, centre.Y + Math.Sin(angle) * radius * 1.45);
                    context.DrawLine(spike, inner, outer);
                }
            }
        }

        private static Geometry Star(Point centre, double radius, double spin)
        {
            Point[] points = new Point[8];
            for (int i = 0; i < points.Length; i++)
            {
                double angle = spin + i * Math.PI / 4;
                double reach = i % 2 == 0 ? radius : radius * 0.22;
                points[i] = new Point(centre.X + Math.Cos(angle) * reach, centre.Y + Math.Sin(angle) * reach);
            }
            return Polygon(points);
        }

        private static List<Point> Jagged(Point from, Point to, double seed, int frame, int steps, double amplitude)
        {
            List<Point> points = new List<Point>();
            double dx = to.X - from.X, dy = to.Y - from.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1) length = 1;
            double nx = -dy / length, ny = dx / length;
            for (int i = 0; i <= steps; i++)
            {
                double t = i / (double)steps;
                double offset = i == 0 || i == steps ? 0 : (Hash(i * 17 + seed, frame * 0.37 + seed) - 0.5) * 2 * amplitude;
                points.Add(new Point(from.X + dx * t + nx * offset, from.Y + dy * t + ny * offset));
            }
            return points;
        }

        private static void Trace(DrawingContext context, List<Point> points, Pen pen)
        {
            for (int i = 1; i < points.Count; i++) context.DrawLine(pen, points[i - 1], points[i]);
        }

        private static void Forks(DrawingContext context, List<Point> points, double seed, int frame, Pen pen, double length)
        {
            for (int i = 2; i < points.Count - 1; i += 3)
            {
                double angle = Hash(i, seed + frame * 0.05) * Math.PI * 2;
                Point from = points[i];
                Point to = new Point(from.X + Math.Cos(angle) * length, from.Y + Math.Sin(angle) * length);
                context.DrawLine(pen, from, to);
            }
        }

        private static Geometry Polygon(Point[] points)
        {
            if (points == null || points.Length == 0) return null;
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext shape = geometry.Open())
            {
                shape.BeginFigure(points[0], true);
                for (int i = 1; i < points.Length; i++) shape.LineTo(points[i]);
                shape.EndFigure(true);
            }
            return geometry;
        }

        private static Point Turn(Point point, Point centre, double angle)
        {
            double cosine = Math.Cos(angle), sine = Math.Sin(angle);
            double dx = point.X - centre.X, dy = point.Y - centre.Y;
            return new Point(centre.X + dx * cosine - dy * sine, centre.Y + dx * sine + dy * cosine);
        }

        private static Point Along(Point from, Point to, double t)
        {
            return new Point(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t);
        }

        private static double Distance(Point from, Point to)
        {
            double dx = to.X - from.X, dy = to.Y - from.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double Hash(double i, double seed)
        {
            double value = Math.Sin(i * 127.1 + seed * 311.7) * 43758.5453;
            return value - Math.Floor(value);
        }

        private static double Ease(double t)
        {
            t = Clamp(t, 0, 1);
            return t * t * (3 - 2 * t);
        }

        private static double Clamp(double value, double low, double high)
        {
            if (double.IsNaN(value)) return low;
            if (value < low) return low;
            if (value > high) return high;
            return value;
        }

        private static double Finite(double value, double fallback)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return fallback;
            return value;
        }

        private sealed class Particle
        {
            internal int kind;
            internal long born;
            internal long life;
            internal Point a;
            internal Point b;
            internal string text;
            internal double size;
            internal double seed;
            internal double dx;
            internal double dy;
            internal double spin;
            internal Action done;
            internal bool fired;

            internal void FireDone()
            {
                if (fired) return;
                fired = true;
                done?.Invoke();
            }
        }

        private sealed class Paint : Control
        {
            private readonly AmbientFx owner;

            internal Paint(AmbientFx owner) { this.owner = owner; }

            public override void Render(DrawingContext context)
            {
                owner.PaintFrame(context);
            }
        }
    }
}
