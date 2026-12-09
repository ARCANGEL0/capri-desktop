using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed class GlitchBurst : Window
    {
        private const int OutLife = 1150;
        private const int InLife = 640;
        private const int RevealAt = 240;
        private const int Strips = 18;

        private readonly PixelRect room;
        private readonly double scale;
        private readonly bool coming;
        private readonly Rect box;
        private readonly Bitmap look;
        private readonly Rect lookAt;
        private readonly Rect lookBox;
        private readonly Func<bool> keep;
        private readonly Action shown;
        private readonly Action reveal;
        private readonly Action done;
        private readonly List<Shard> shards = new List<Shard>();
        private readonly Stopwatch clock = new Stopwatch();
        private readonly DispatcherTimer frames = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000.0 / 30.0) };
        private readonly double seed;
        private bool started;
        private bool revealed;
        private bool finished;

        private static readonly Color Blood = Color.FromRgb(255, 0, 0);
        private static readonly Color Pink = Color.FromRgb(248, 0, 80);
        private static readonly Color Purple = Color.FromRgb(120, 56, 248);
        private static readonly Color Lime = Color.FromRgb(0, 248, 104);
        private static readonly Color White = Color.FromRgb(255, 255, 255);

        private GlitchBurst(PixelRect room, double scale, bool coming, PixelRect body, Bitmap look, PixelRect lookAt, Rect lookBox, List<Bit> bits, Func<bool> keep, Action shown, Action reveal, Action done)
        {
            this.room = room;
            this.scale = scale > 0 && !double.IsNaN(scale) && !double.IsInfinity(scale) ? scale : 1;
            this.coming = coming;
            this.look = look;
            this.lookBox = lookBox;
            this.keep = keep;
            this.shown = shown;
            this.reveal = reveal;
            this.done = done;
            box = Local(body);
            this.lookAt = Local(lookAt);
            Random random = new Random();
            seed = random.NextDouble() * 1000;
            if (coming) Gather(random);
            else Scatter(random, bits);
            Look.Overlay(this, "Capri glitch", false);
            Background = Brushes.Transparent;
            Focusable = false;
            IsHitTestVisible = false;
            Width = room.Width / this.scale;
            Height = room.Height / this.scale;
            Position = room.Position;
            Content = new Paint(this);
            frames.Tick += delegate { Program.Guard(Step); };
            Opened += delegate { Position = room.Position; HerCursor.ClicksThrough(this); if (!finished) frames.Start(); };
            Closed += delegate { Finish(); look?.Dispose(); };
        }

        internal static GlitchBurst Out(PixelRect room, double scale, Control body, double bodyScale, PixelRect at, Func<bool> keep, Action shown, Action done)
        {
            if (body == null || body.Bounds.Width < 1 || body.Bounds.Height < 1) return null;
            double s = bodyScale > 0 && !double.IsNaN(bodyScale) && !double.IsInfinity(bodyScale) ? bodyScale : 1;
            PixelSize size = new PixelSize(Math.Max(1, (int)Math.Ceiling(body.Bounds.Width * s)), Math.Max(1, (int)Math.Ceiling(body.Bounds.Height * s)));
            RenderTargetBitmap look = new RenderTargetBitmap(size, new Vector(96, 96));
            using (DrawingContext context = look.CreateDrawingContext())
            using (context.PushTransform(Matrix.CreateScale(s, s)))
                body.Render(context);
            List<Bit> bits = new List<Bit>();
            Rect solid = Sample(look, size, bits);
            if (bits.Count == 0) { look.Dispose(); return null; }
            double kx = at.Width / (double)size.Width, ky = at.Height / (double)size.Height;
            PixelRect her = new PixelRect(at.X + (int)(solid.X * kx), at.Y + (int)(solid.Y * ky), Math.Max(1, (int)(solid.Width * kx)), Math.Max(1, (int)(solid.Height * ky)));
            List<Bit> placed = new List<Bit>();
            foreach (Bit bit in bits) placed.Add(new Bit { at = new Point(at.X + bit.at.X * kx, at.Y + bit.at.Y * ky), colour = bit.colour });
            return Show(new GlitchBurst(room, scale, false, her, look, at, solid, placed, keep, shown, null, done));
        }

        internal static GlitchBurst In(PixelRect room, double scale, PixelRect body, Action shown, Action reveal)
        {
            if (body.Width < 1 || body.Height < 1) return null;
            return Show(new GlitchBurst(room, scale, true, body, null, body, new Rect(), null, null, shown, reveal, reveal));
        }

        private static GlitchBurst Show(GlitchBurst window)
        {
            window.Show();
            if (window.IsVisible) return window;
            window.finished = true;
            window.Hide();
            window.look?.Dispose();
            return null;
        }

        private static Rect Sample(RenderTargetBitmap look, PixelSize size, List<Bit> bits)
        {
            int[] pixels = new int[size.Width * size.Height];
            using (WriteableBitmap copy = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul))
            using (ILockedFramebuffer frame = copy.Lock())
            {
                look.CopyPixels(frame, AlphaFormat.Premul);
                for (int y = 0; y < size.Height; y++) Marshal.Copy(IntPtr.Add(frame.Address, y * frame.RowBytes), pixels, y * size.Width, size.Width);
            }
            int left = size.Width, top = size.Height, right = -1, bottom = -1;
            for (int y = 0; y < size.Height; y++)
                for (int x = 0; x < size.Width; x++)
                {
                    if ((uint)pixels[y * size.Width + x] >> 24 < 60) continue;
                    if (x < left) left = x;
                    if (x > right) right = x;
                    if (y < top) top = y;
                    if (y > bottom) bottom = y;
                }
            if (right < left || bottom < top) return new Rect();
            int step = Math.Max(3, (int)Math.Round(Math.Max(right - left, bottom - top) / 26.0));
            for (int y = top; y <= bottom; y += step)
                for (int x = left + (y / step % 2) * step / 2; x <= right; x += step)
                {
                    uint pixel = (uint)pixels[y * size.Width + x];
                    uint alpha = pixel >> 24;
                    if (alpha < 120) continue;
                    double r = ((pixel >> 16) & 255) * 255.0 / alpha, g = ((pixel >> 8) & 255) * 255.0 / alpha, b = (pixel & 255) * 255.0 / alpha;
                    bits.Add(new Bit { at = new Point(x, y), colour = Tone(r, g, b) });
                }
            return new Rect(left, top, right - left + 1, bottom - top + 1);
        }

        private static Color Tone(double r, double g, double b)
        {
            if (r > 200 && g > 200 && b > 200) return White;
            if (g > 150 && g > r + 40) return Lime;
            if (r > 150 && r > g + 60) return Pink;
            return Purple;
        }

        private Point Local(Point pixel) { return new Point((pixel.X - room.X) / scale, (pixel.Y - room.Y) / scale); }

        private Rect Local(PixelRect rect) { return new Rect((rect.X - room.X) / scale, (rect.Y - room.Y) / scale, rect.Width / scale, rect.Height / scale); }

        private double Middle { get { return box.X + box.Width / 2; } }

        private void Scatter(Random random, List<Bit> bits)
        {
            Point centre = new Point(Middle, box.Y + box.Height * 0.5);
            double reach = Math.Max(40, box.Height * 0.42);
            int count = Math.Min(90, bits.Count);
            for (int i = 0; i < count; i++)
            {
                Bit bit = bits[(int)((long)i * bits.Count / count)];
                Point from = Local(bit.at);
                double dx = from.X - centre.X, dy = from.Y - centre.Y;
                double length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1) { dx = random.NextDouble() - 0.5; dy = -0.5; length = Math.Sqrt(dx * dx + dy * dy); }
                double angle = Math.Atan2(dy / length * 0.75, dx / length) + (random.NextDouble() - 0.5) * 0.9;
                double far = reach * (0.45 + random.NextDouble() * 0.9);
                shards.Add(new Shard
                {
                    from = from,
                    to = new Point(from.X + Math.Cos(angle) * far, from.Y + Math.Sin(angle) * far),
                    size = Math.Max(2.5, box.Width * (0.025 + random.NextDouble() * 0.045)),
                    angle = random.NextDouble() * Math.PI * 2,
                    spin = (random.NextDouble() * 2 - 1) * 9,
                    colour = random.NextDouble() < 0.12 ? White : bit.colour,
                    delay = random.NextDouble() * 70
                });
            }
        }

        private void Gather(Random random)
        {
            Point centre = new Point(Middle, box.Y + box.Height * 0.5);
            double reach = Math.Max(50, box.Height * 0.55);
            Color[] tones = { Pink, Pink, Purple, Lime, White, Blood };
            for (int i = 0; i < 42; i++)
            {
                double angle = random.NextDouble() * Math.PI * 2;
                double far = reach * (0.55 + random.NextDouble() * 0.7);
                shards.Add(new Shard
                {
                    from = new Point(centre.X + Math.Cos(angle) * far, centre.Y + Math.Sin(angle) * far * 0.8),
                    to = new Point(centre.X + (random.NextDouble() - 0.5) * box.Width * 0.12, box.Y + random.NextDouble() * box.Height),
                    size = Math.Max(2.5, box.Width * (0.03 + random.NextDouble() * 0.04)),
                    angle = random.NextDouble() * Math.PI * 2,
                    spin = (random.NextDouble() * 2 - 1) * 8,
                    colour = tones[random.Next(tones.Length)],
                    delay = random.NextDouble() * 90
                });
            }
        }

        private void Step()
        {
            if (finished) return;
            if (!started)
            {
                started = true;
                clock.Start();
                shown?.Invoke();
            }
            long age = clock.ElapsedMilliseconds;
            if (keep != null && !keep()) { Finish(); return; }
            if (coming && !revealed && age >= RevealAt)
            {
                revealed = true;
                reveal?.Invoke();
            }
            if (age >= (coming ? InLife : OutLife)) { Finish(); return; }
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

        private static double Hash(double i, double salt)
        {
            double v = Math.Sin(i * 127.1 + salt * 311.7) * 43758.5453;
            return v - Math.Floor(v);
        }

        private static double Clamp(double v, double a, double b) { return v < a ? a : v > b ? b : v; }

        private static double Ease(double t) { t = Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

        private static double Fling(double t) { t = Clamp(t, 0, 1); return 1 - (1 - t) * (1 - t) * (1 - t); }

        private void PaintFrame(DrawingContext context)
        {
            if (!started) return;
            long age = clock.ElapsedMilliseconds;
            int frame = (int)(age / (1000.0 / 30.0));
            if (coming) PaintIn(context, age, frame);
            else PaintOut(context, age, frame);
        }

        private void PaintOut(DrawingContext context, long age, int frame)
        {
            if (age < 440) Slices(context, age, frame);
            if (age < 470) Bars(context, age < 170 ? 4 : 3, frame, age < 300 ? 1 : 1 - (age - 300) / 170.0, box.Width * 0.18);
            if (age >= 300 && age < 900) Shards(context, age);
            if (age >= 540)
            {
                double grow = Fling((age - 540) / 90.0);
                double fade = age > 940 ? 1 - Ease((age - 940) / 210.0) : 1;
                double flicker = 0.86 + 0.28 * Hash(frame, seed);
                double wide = Math.Max(5, box.Width * 0.16) * grow * (age > 940 ? 1 - 0.85 * Ease((age - 940) / 210.0) : flicker);
                double reach = box.Height * (0.62 + 0.4 * grow);
                Beam(context, Middle, box.Bottom - reach * 1.25, box.Bottom + box.Height * 0.04, wide, fade, frame);
            }
        }

        private void PaintIn(DrawingContext context, long age, int frame)
        {
            double top = box.Y - box.Height * 0.95;
            if (age < 150)
            {
                double alpha = age < 80 ? 1 : 1 - (age - 80) / 70.0;
                Bolt(context, new Point(Middle + (Hash(3, seed) - 0.5) * box.Width * 0.5, top), new Point(Middle, box.Bottom), frame, alpha);
            }
            if (age < 330) Gathering(context, age);
            if (age >= 30 && age < 600)
            {
                double grow = Fling((age - 30) / 110.0);
                double fade = age > 380 ? 1 - Ease((age - 380) / 220.0) : 1;
                double flicker = 0.86 + 0.28 * Hash(frame, seed);
                double wide = Math.Max(5, box.Width * 0.16) * grow * (age > 380 ? 1 - 0.85 * Ease((age - 380) / 220.0) : flicker);
                Beam(context, Middle, box.Bottom - (box.Bottom - top) * grow, box.Bottom + box.Height * 0.04, wide, fade, frame);
            }
            if (age >= RevealAt - 30 && age < 600)
            {
                double left = 1 - (age - RevealAt + 30) / (600.0 - RevealAt + 30);
                Bars(context, left > 0.5 ? 4 : 2, frame, Clamp(left * 1.6, 0, 1), box.Width * 0.12);
            }
        }

        private void Slices(DrawingContext context, long age, int frame)
        {
            if (look == null || lookBox.Height <= 0) return;
            double ky = lookAt.Height / look.PixelSize.Height;
            double tear = age < 170 ? 0 : Ease((age - 170) / 270.0);
            double alpha = age < 380 ? 1 : Clamp(1 - (age - 380) / 60.0, 0, 1);
            if (alpha <= 0) return;
            double gone = age < 290 ? 0 : (age - 290) / 150.0;
            using (context.PushOpacity(alpha))
                for (int i = 0; i < Strips; i++)
                {
                    if (Hash(i, seed + 9) < gone) continue;
                    double y0 = lookBox.Y + lookBox.Height * i / Strips, y1 = lookBox.Y + lookBox.Height * (i + 1) / Strips;
                    double dx = 0, dy = 0;
                    if (tear <= 0) { if (Hash(i, frame + seed) > 0.82) dx = (Hash(i, frame + 3 + seed) - 0.5) * box.Width * 0.12; }
                    else
                    {
                        double side = i % 2 == 0 ? 1 : -1;
                        dx = side * tear * box.Width * 0.42 * (0.35 + 0.65 * Hash(i, seed)) + (Hash(i, frame + seed) - 0.5) * box.Width * 0.05;
                        dy = (Hash(i, seed + 5) - 0.5) * tear * box.Height * 0.05;
                    }
                    Rect source = new Rect(0, y0, look.PixelSize.Width, y1 - y0);
                    Rect place = new Rect(lookAt.X + dx, lookAt.Y + y0 * ky + dy, lookAt.Width, (y1 - y0) * ky);
                    context.DrawImage(look, source, place);
                }
        }

        private void Bars(DrawingContext context, int count, int frame, double alpha, double spill)
        {
            if (alpha <= 0) return;
            using (context.PushOpacity(alpha))
                for (int i = 0; i < count; i++)
                {
                    double y = box.Y + Hash(i, frame * 1.7 + seed) * box.Height;
                    double high = Math.Max(1.5, box.Height * (0.006 + Hash(i, frame + seed + 13) * 0.02));
                    double wide = box.Width * (0.5 + Hash(i, frame + seed + 29) * 0.8) + spill;
                    double x = box.X - spill + Hash(i, frame + seed + 41) * Math.Max(0, box.Width + spill * 2 - wide);
                    double pick = Hash(i, frame + seed + 53);
                    Color colour = pick < 0.5 ? Lime : pick < 0.85 ? White : Pink;
                    context.FillRectangle(new SolidColorBrush(colour), new Rect(x, y, wide, high));
                }
        }

        private void Shards(DrawingContext context, long age)
        {
            foreach (Shard shard in shards)
            {
                double t = age - 300 - shard.delay;
                if (t < 0) continue;
                double burst = Fling(t / 320.0);
                Point at = new Point(shard.from.X + (shard.to.X - shard.from.X) * burst, shard.from.Y + (shard.to.Y - shard.from.Y) * burst);
                double pull = Ease((t - 300) / 260.0);
                if (pull > 0)
                {
                    Point home = new Point(Middle, shard.to.Y * 0.55 + (box.Y + box.Height * 0.5) * 0.45);
                    at = new Point(at.X + (home.X - at.X) * pull, at.Y + (home.Y - at.Y) * pull);
                }
                double alpha = t < 40 ? t / 40.0 : 1 - Clamp((pull - 0.6) / 0.4, 0, 1);
                double size = shard.size * (1 - 0.65 * pull);
                Piece(context, at, size, shard.angle + shard.spin * t / 1000.0, shard.colour, alpha);
            }
        }

        private void Gathering(DrawingContext context, long age)
        {
            foreach (Shard shard in shards)
            {
                double t = age - shard.delay;
                if (t < 0) continue;
                double pull = Ease(t / 230.0);
                Point at = new Point(shard.from.X + (shard.to.X - shard.from.X) * pull, shard.from.Y + (shard.to.Y - shard.from.Y) * pull);
                double alpha = t < 50 ? t / 50.0 : 1 - Clamp((pull - 0.7) / 0.3, 0, 1);
                Piece(context, at, shard.size * (1 - 0.5 * pull), shard.angle + shard.spin * t / 1000.0, shard.colour, alpha);
            }
        }

        private static void Piece(DrawingContext context, Point at, double size, double angle, Color colour, double alpha)
        {
            if (alpha <= 0 || size <= 0.3) return;
            Point tip = new Point(at.X + Math.Cos(angle) * size * 1.7, at.Y + Math.Sin(angle) * size * 1.7);
            Point left = new Point(at.X + Math.Cos(angle + 2.3) * size * 0.8, at.Y + Math.Sin(angle + 2.3) * size * 0.8);
            Point right = new Point(at.X + Math.Cos(angle + 3.9) * size, at.Y + Math.Sin(angle + 3.9) * size);
            using (context.PushOpacity(alpha))
                context.DrawGeometry(new SolidColorBrush(colour), null, Polygon(new[] { tip, left, right }));
        }

        private void Beam(DrawingContext context, double x, double top, double bottom, double wide, double alpha, int frame)
        {
            if (alpha <= 0 || wide <= 0.4 || bottom - top < 2) return;
            if (alpha < 0.95 && Hash(frame, seed + 3) < 0.3) return;
            double length = bottom - top;
            double swing = Math.Max(4, wide * 0.9);
            double thick = Math.Max(3, wide * 0.55);
            double salt = seed + (frame / 4) * 13;
            RedSpark.Bolt(context, new Point(x, top), new Point(x, bottom), thick, swing, salt, frame / 2, alpha * 0.9);
            if (Hash(frame / 3, seed + 5) < 0.6)
            {
                double side = Hash(frame / 3, seed + 7) < 0.5 ? -1 : 1;
                RedSpark.Bolt(context, new Point(x + side * swing * 1.2, top + length * 0.22), new Point(x - side * swing * 0.4, bottom - length * 0.18), thick * 0.55, swing * 0.8, salt + 71, frame / 2, alpha * 0.8);
            }
        }

        private void Bolt(DrawingContext context, Point from, Point to, int frame, double alpha)
        {
            if (alpha <= 0) return;
            RedSpark.Bolt(context, from, to, Math.Max(3, box.Width * 0.07), Math.Max(6, box.Width * 0.2), seed + 11, frame / 2, alpha);
        }

        private static Geometry Polygon(Point[] points)
        {
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext shape = geometry.Open())
            {
                shape.BeginFigure(points[0], true);
                for (int i = 1; i < points.Length; i++) shape.LineTo(points[i]);
                shape.EndFigure(true);
            }
            return geometry;
        }

        private sealed class Bit
        {
            internal Point at;
            internal Color colour;
        }

        private sealed class Shard
        {
            internal Point from;
            internal Point to;
            internal double size;
            internal double angle;
            internal double spin;
            internal Color colour;
            internal double delay;
        }

        private sealed class Paint : Control
        {
            private readonly GlitchBurst owner;

            internal Paint(GlitchBurst owner) { this.owner = owner; }

            public override void Render(DrawingContext context)
            {
                owner.PaintFrame(context);
            }
        }
    }
}
