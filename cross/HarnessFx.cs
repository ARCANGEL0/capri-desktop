using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace CapriDesktop
{
    // Her reactions to a coding agent's work: a short line about what it's doing, an impact when a tool
    // call fails and a burst when the task is done.
    internal sealed class HarnessFx : Window
    {
        private readonly PixelRect room;
        private readonly double scale;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly DispatcherTimer frames = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000.0 / 24.0) };
        private string action = "";
        private Point actionAt;
        private long impactAt = -10000;
        private long victoryAt = -10000;
        private Point impact;
        private Point victory;
        private string error = "";
        private string summary = "";
        private bool finished;

        private static readonly Color Red = Color.FromRgb(255, 33, 82);
        private static readonly Color Violet = Color.FromRgb(123, 61, 255);
        private static readonly Color Paper = Color.FromRgb(255, 244, 246);
        private static readonly Color Ink = Color.FromRgb(20, 16, 28);
        private static readonly Color Green = Color.FromRgb(54, 255, 122);
        private static readonly Color Cyan = Color.FromRgb(53, 246, 255);

        private HarnessFx(PixelRect room, double scale)
        {
            this.room = room;
            this.scale = scale > 0 && !double.IsNaN(scale) && !double.IsInfinity(scale) ? scale : 1;
            Look.Overlay(this, "Capri harness", false);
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

        internal static HarnessFx Start(PixelRect room, double scale)
        {
            HarnessFx window = new HarnessFx(room, scale);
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
            if (finished) return;
            if (Dispatcher.UIThread.CheckAccess()) { if (Content is Control control) control.InvalidateVisual(); return; }
            Dispatcher.UIThread.Post(delegate { if (!finished && Content is Control control) control.InvalidateVisual(); });
        }

        private void Step()
        {
            if (finished) return;
            long now = clock.ElapsedMilliseconds;
            if (now < impactAt + 1100 || now < victoryAt + 2800 || action.Length > 0)
                if (Content is Control control) control.InvalidateVisual();
        }

        internal void Action(string text, PixelPoint at)
        {
            if (finished) return;
            action = string.IsNullOrWhiteSpace(text) ? "" : text.Length > 88 ? text.Substring(0, 87) + "\u2026" : text;
            actionAt = Local(at);
            Invalidate();
        }

        internal void Impact(PixelPoint at, string detail)
        {
            if (finished) return;
            impact = Local(at);
            impactAt = clock.ElapsedMilliseconds;
            error = string.IsNullOrWhiteSpace(detail) ? "ERROR" : detail.Length > 64 ? detail.Substring(0, 63) + "\u2026" : detail;
            Invalidate();
        }

        internal void Victory(PixelPoint at, string text)
        {
            if (finished) return;
            victory = Local(at);
            victoryAt = clock.ElapsedMilliseconds;
            summary = string.IsNullOrWhiteSpace(text) ? "" : text.Length > 180 ? text.Substring(0, 179) + "\u2026" : text;
            Invalidate();
        }

        private void PaintFrame(DrawingContext context)
        {
            if (finished) return;
            long now = clock.ElapsedMilliseconds;
            if (action.Length > 0) DrawAction(context, now);
            if (now < impactAt + 1100) DrawImpact(context, now - impactAt);
            if (now < victoryAt + 2800) DrawVictory(context, now - victoryAt);
        }

        private void DrawAction(DrawingContext context, long now)
        {
            FormattedText text = Look.Text(action, Look.Regular, 12, Paper);
            double wide = Math.Min(Math.Max(0, Width), text.WidthIncludingTrailingWhitespace + 26);
            double high = 26;
            double x = Clamp(actionAt.X - wide / 2, 4, Math.Max(4, Width - wide - 4));
            double y = Clamp(actionAt.Y - 58 + Math.Sin(now / 420.0) * 1.5, 4, Math.Max(4, Height - high - 4));
            Rect box = new Rect(x, y, wide, high);
            using (context.PushOpacity(0.92))
            {
                context.FillRectangle(new SolidColorBrush(Color.FromArgb(224, Ink.R, Ink.G, Ink.B)), box);
                context.DrawRectangle(new Pen(new SolidColorBrush(Violet), 1), box);
                context.FillRectangle(new SolidColorBrush(Cyan), new Rect(x + 6, y + high / 2 - 2, 4, 4));
                context.DrawText(text, new Point(x + 16, y + 5));
            }
        }

        private void DrawImpact(DrawingContext context, long age)
        {
            double t = Clamp(age / 1100.0, 0, 1);
            double alpha = t < 0.12 ? t / 0.12 : 1 - t;
            if (alpha <= 0) return;
            double radius = 48 + Ease(t) * 150;
            double left = Clamp(impact.X - radius, 0, Math.Max(0, Width));
            double top = Clamp(impact.Y - radius, 0, Math.Max(0, Height));
            double right = Clamp(impact.X + radius, 0, Math.Max(0, Width));
            double bottom = Clamp(impact.Y + radius, 0, Math.Max(0, Height));
            Pen red = new Pen(new SolidColorBrush(Red), Math.Max(1.4, 4 * (1 - t)));
            Pen violet = new Pen(new SolidColorBrush(Violet), 1.2);
            using (context.PushOpacity(alpha))
            {
                for (int side = 0; side < 8; side++)
                {
                    bool first = side % 4 == 0;
                    double x = side == 0 || side == 3 || side == 4 || side == 7 ? left : right;
                    double y = side < 4 ? top : bottom;
                    double sx = side == 0 || side == 4 ? 1 : -1;
                    double sy = side < 4 ? 1 : -1;
                    context.DrawLine(first ? red : violet, new Point(x, y), new Point(x + sx * 34, y));
                    context.DrawLine(first ? red : violet, new Point(x, y), new Point(x, y + sy * 34));
                }
                context.DrawEllipse(null, violet, impact, radius * 0.76, radius * 0.76);
                for (int i = 0; i < 9; i++)
                {
                    double y = impact.Y + Hash(i, age / 90) * radius * 2 - radius;
                    double shift = (Hash(i, 3) - 0.5) * 26;
                    context.DrawLine(i % 3 == 0 ? red : violet, new Point(left + shift, y), new Point(right - shift, y));
                }
                FormattedText text = Look.Text(error, Look.Bold, 11, Red);
                context.DrawText(text, new Point(Clamp(impact.X - text.WidthIncludingTrailingWhitespace / 2, 4, Math.Max(4, Width - text.WidthIncludingTrailingWhitespace - 4)), Clamp(impact.Y + radius * 0.62, 4, Math.Max(4, Height - 16))));
            }
        }

        private void DrawVictory(DrawingContext context, long age)
        {
            double t = Clamp(age / 2800.0, 0, 1);
            double alpha = 1 - t * t;
            if (alpha <= 0) return;
            double radius = 12 + Ease(t) * 190;
            using (context.PushOpacity(alpha))
            {
                context.DrawEllipse(null, new Pen(new SolidColorBrush(Green), Math.Max(1, 3 * (1 - t))), victory, radius, radius);
                context.DrawEllipse(null, new Pen(new SolidColorBrush(Cyan), Math.Max(0.8, 1.5 * (1 - t))), victory, radius * 0.68, radius * 0.68);
                for (int i = 0; i < 16; i++)
                {
                    double angle = i * Math.PI / 8 + t * 0.6;
                    double inner = radius * (0.4 + Hash(i, 9) * 0.2);
                    double outer = radius * (0.8 + Hash(i, 21) * 0.5);
                    context.DrawLine(i % 4 == 0 ? new Pen(new SolidColorBrush(Paper), 1.4) : new Pen(new SolidColorBrush(Cyan), 0.9),
                        new Point(victory.X + Math.Cos(angle) * inner, victory.Y + Math.Sin(angle) * inner),
                        new Point(victory.X + Math.Cos(angle) * outer, victory.Y + Math.Sin(angle) * outer));
                }
                if (summary.Length > 0 && t > 0.2)
                {
                    FormattedText text = Look.Text(summary, Look.Regular, 11, Paper);
                    double x = Clamp(victory.X - text.WidthIncludingTrailingWhitespace / 2, 4, Math.Max(4, Width - text.WidthIncludingTrailingWhitespace - 4));
                    double y = Clamp(victory.Y + radius * 0.55, 4, Math.Max(4, Height - 16));
                    context.DrawText(text, new Point(x, y));
                }
            }
        }

        internal void Stop()
        {
            if (finished) return;
            finished = true;
            frames.Stop();
            if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(delegate { if (IsVisible) Close(); }); return; }
            if (IsVisible) Close();
        }

        private void Finish()
        {
            if (finished) return;
            Stop();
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

        private sealed class Paint : Control
        {
            private readonly HarnessFx owner;
            internal Paint(HarnessFx owner) { this.owner = owner; }
            public override void Render(DrawingContext context) { owner.PaintFrame(context); }
        }
    }
}
