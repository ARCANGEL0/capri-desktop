using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed class BubbleChat : PassiveWindow
    {
        private const double Art = 0.75, TextSize = 14, LineHigh = 20, PadTop = 10, PadSide = 12, PadBottom = 12, YouGap = 4;
        private const double Lift = NativeEditorArt.Crown - 10 - NativeEditorArt.Top;
        private const double BodyLength = NativeEditorArt.SheetFoot - NativeEditorArt.Crown;
        private const double ScrambleSeconds = 0.35, CatchUp = 64;
        private const string Glyphs = "!<>-_\\/[]{}=+*^?#$%&@01";
        private static readonly Color Pink = Color.FromRgb(248, 0, 80);
        private static readonly Color Dark = Color.FromRgb(30, 8, 42);
        private static readonly Color Green = Color.FromRgb(0, 248, 104);
        private static readonly Color Ink = Color.FromRgb(255, 120, 168);
        private static readonly Color Name = Color.FromRgb(255, 40, 110);
        private static readonly Color Faint = Color.FromArgb(235, 0, 248, 104);
        private static double PageWidth => (NativeEditorArt.SheetWaist - NativeEditorArt.SheetLeft - 14) * Art;
        private static IBrush grain;
        internal static IBrush Grain => grain ??= MakeGrain();
        internal static IBrush Sheen => sheen ??= new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.3, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(34, 255, 255, 255), 0), new GradientStop(Color.FromArgb(10, 255, 200, 230), 0.4), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) }
        };
        private static IBrush sheen;

        internal readonly Sheet Sheet = new Sheet();
        internal event Action Dismissed;
        private readonly FrameArt shadow = new FrameArt { Shadow = true, IsHitTestVisible = false, Opacity = .6, Effect = new BlurEffect { Radius = 5 } };
        private readonly FrameArt art = new FrameArt { IsHitTestVisible = false };
        private readonly PageArt page = new PageArt { IsHitTestVisible = false, ClipToBounds = true };
        private readonly Canvas root = new Canvas { Background = Brushes.Transparent };
        private readonly DispatcherTimer ticks = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.0 / 60) };
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly List<double> revealAt = new List<double>();
        private List<(int Start, int Length)> lines = new List<(int Start, int Length)> { (0, 0) };
        private NativeEditorMotion motion = new NativeEditorMotion();
        private List<string> heardRows = new List<string> { "" };
        private string text = "";
        private double display, goal, body, target, previous, placedAt;
        private int firstLine;
        private bool shown;
        private PixelRect panelOnScreen;
        private PixelSize sized;
        internal Rect GifBox, PageBox;

        internal BubbleChat()
        {
            Look.Overlay(this, "Capri says");
            page.Draw = DrawPage;
            root.Children.Add(shadow);
            root.Children.Add(art);
            root.Children.Add(page);
            Content = root;
            Width = Math.Ceiling(NativeEditorArt.Wide * Art);
            body = target = BodyFor(1, 1);
            PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left) Dismissed?.Invoke(); };
            Look.HideOnClose(this, delegate { if (Dismissed != null) Dismissed(); else Hide(); });
            ticks.Tick += (_, _) => Tick();
        }

        internal PixelRect PanelOnScreen { get { return panelOnScreen; } }
        internal bool Leaving { get { return shown && motion.Leaving; } }

        public override void Hide()
        {
            if (!shown || !IsVisible) { Finish(); return; }
            if (motion.Leaving) return;
            motion.Close();
            StartTicks();
        }

        internal void Place(PixelPoint head, PixelPoint feet, PixelRect area, double scale)
        {
            int roomAbove = head.Y - area.Y, roomBelow = area.Bottom - feet.Y;
            Arrange(Math.Max(roomAbove, roomBelow) / scale - 8, area, scale, (wide, tall) =>
            {
                bool up = tall <= roomAbove || roomAbove >= roomBelow;
                int left = Math.Max(area.X, Math.Min(area.Right - wide, head.X - (int)(wide * 0.6)));
                return (new PixelPoint(left, up ? head.Y - tall + (int)(2 * scale) : feet.Y + (int)((Pill.Tall + 6) * scale)), up);
            });
        }

        internal bool Beside(PixelRect call, PixelRect area, double scale)
        {
            if (call.Width <= 0) return false;
            int top = call.Y + (int)(call.Height * 0.09), gap = (int)(10 * scale);
            Arrange((area.Bottom - top) / scale - 8, area, scale, (wide, tall) =>
            {
                int left = call.Right + gap;
                if (left + wide > area.Right) left = call.X - gap - wide;
                return (new PixelPoint(Math.Max(area.X, Math.Min(area.Right - wide, left)), top), false);
            });
            return true;
        }

        private void Arrange(double room, PixelRect area, double scale, Func<int, int, (PixelPoint At, bool Up)> spot)
        {
            double now = clock.Elapsed.TotalSeconds;
            double dt = shown ? Math.Clamp(now - placedAt, 0, 0.1) : 0;
            placedAt = now;
            if (!shown)
            {
                shown = true;
                motion = new NativeEditorMotion();
                revealAt.Clear();
                display = 0;
                text = "";
                firstLine = 0;
                body = target = BodyFor(1, 1);
                StartTicks();
            }
            else if (motion.Leaving)
            {
                motion.Open();
                StartTicks();
            }
            Read(now, dt, room, area, scale);
            body += (target - body) * (1 - Math.Exp(-dt * 16));
            if (Math.Abs(target - body) < 0.05) body = target;
            Layout(spot, area, scale);
            if (!IsVisible) { Show(); Look.OnTopAgain(this); }
            Paint();
        }

        private void StartTicks()
        {
            previous = clock.Elapsed.TotalSeconds;
            if (!ticks.IsEnabled) ticks.Start();
        }

        private void Tick()
        {
            double now = clock.Elapsed.TotalSeconds, dt = Math.Clamp(now - previous, 0, 0.1);
            previous = now;
            if (!IsVisible)
            {
                if (!shown || motion.Leaving) Finish();
                return;
            }
            motion.Advance(dt);
            Paint();
            if (motion.Stage == NativeEditorMotion.Phase.Open) ticks.Stop();
            else if (motion.Stage == NativeEditorMotion.Phase.Gone) Finish();
        }

        private void Finish()
        {
            ticks.Stop();
            shown = false;
            base.Hide();
        }

        private void Paint()
        {
            shadow.Frame = art.Frame = motion.Frame;
            bool untyping = motion.Stage == NativeEditorMotion.Phase.Untyping;
            bool closing = motion.Stage == NativeEditorMotion.Phase.Closing || motion.Stage == NativeEditorMotion.Phase.Gone;
            page.Opacity = untyping ? motion.Words : closing ? 0 : NativeEditorArt.Grown(motion.Frame, 35, 42);
            shadow.InvalidateVisual();
            art.InvalidateVisual();
            page.InvalidateVisual();
        }

        private static double BodyFor(int you, int count) => (PadTop + you * LineHigh + YouGap + count * LineHigh + PadBottom) / Art + 14;

        private static double FrameHeight(double bodyArt) => (NativeEditorArt.Crown - NativeEditorArt.Top - Lift + bodyArt + 24.5) * Art;

        private int LineOf(int index)
        {
            int found = 0;
            for (int i = 1; i < lines.Count; i++) if (lines[i].Start <= index) found = i;
            return found;
        }

        private void Read(double now, double dt, double space, PixelRect area, double scale)
        {
            string speaker = CapriDesktop.Sheet.Speaker;
            string reply = Sheet.Reply ?? "";
            string full = speaker + reply;
            goal = speaker.Length + (Sheet.Thinking ? 0 : Math.Clamp(Sheet.Revealed, 0, reply.Length));
            int columns = Math.Max(8, (int)Math.Floor((PageWidth - PadSide * 2) / Look.CharWidth(TextSize)));
            string said = (Sheet.Heard ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            string heard = OwnLine(said) ? "// " + said.Trim('(', ')') : "> you: " + said;
            var rows = new List<string>();
            foreach (var (start, length) in Wrap(heard, columns)) rows.Add(heard.Substring(start, length));
            if (full != text)
            {
                int same = 0;
                while (same < full.Length && same < text.Length && full[same] == text[same]) same++;
                if (display > same) display = same;
                if (revealAt.Count > same) revealAt.RemoveRange(same, revealAt.Count - same);
                text = full;
                lines = Wrap(text, columns);
            }
            double room = Math.Min(area.Height / scale * 0.6, space) - FrameHeight(14) - (PadTop + YouGap + PadBottom);
            int you = Math.Max(1, Math.Min(rows.Count, (int)Math.Floor(room / LineHigh) - 1));
            heardRows = rows.GetRange(rows.Count - you, you);
            room -= you * LineHigh + Sheet.GifSpace;
            int fits = Math.Max(1, (int)Math.Floor(room / LineHigh));
            int want = Math.Min((int)goal, (int)display + 1);
            int visible = want <= 0 ? 1 : LineOf(want - 1) + 1;
            int shownLines = Math.Min(visible, fits);
            firstLine = visible - shownLines;
            target = BodyFor(you, shownLines) + Sheet.GifSpace / Art;
            GifFrames gif = Sheet.Gif;
            GifBox = gif == null || Sheet.GifFrame < 0 ? new Rect() : new Rect(PadSide, Math.Round(PadTop + you * LineHigh + YouGap + shownLines * LineHigh + 6), gif.Shown.Width, gif.Shown.Height);
            PageBox = new Rect(0, 0, PageWidth, (target - 14) * Art);
            int capacity = Math.Max(1, (int)Math.Floor(((body - 14) * Art - PadTop - you * LineHigh - YouGap - PadBottom - Sheet.GifSpace) / LineHigh + 0.02));
            int lastLine = firstLine + capacity;
            double limit = lastLine < lines.Count ? lines[lastLine].Start : text.Length;
            bool ready = motion.Stage == NativeEditorMotion.Phase.Open || (motion.Stage == NativeEditorMotion.Phase.Opening && motion.Frame >= 40);
            if (ready && display < goal) display = Math.Min(Math.Min(goal, limit), display + dt * Math.Max(CatchUp, (goal - display) * 2.5));
            if (display > goal) display = goal;
            while (revealAt.Count < (int)display) revealAt.Add(now);
        }

        private void Layout(Func<int, int, (PixelPoint At, bool Up)> spot, PixelRect area, double scale)
        {
            double drawn = FrameHeight(body), tall = Math.Ceiling(FrameHeight(Math.Max(body, target)));
            if (Height != tall) Height = tall;
            int widePx = (int)Math.Ceiling(Width * scale), tallPx = (int)Math.Ceiling(tall * scale);
            var (spotAt, up) = spot(widePx, tallPx);
            double offset = up ? tall - drawn : 0;
            shadow.Width = art.Width = Width;
            shadow.Height = art.Height = drawn;
            shadow.Reach = art.Reach = body / BodyLength;
            Canvas.SetTop(shadow, offset);
            Canvas.SetTop(art, offset);
            page.Width = PageWidth;
            page.Height = Math.Max(0, (body - 14) * Art);
            Canvas.SetLeft(page, (NativeEditorArt.SheetLeft + 7 - NativeEditorArt.Left) * Art);
            Canvas.SetTop(page, offset + (NativeEditorArt.Crown + 7 - NativeEditorArt.Top - Lift) * Art);
            int left = spotAt.X;
            int top = Math.Max(area.Y, Math.Min(area.Bottom - tallPx, spotAt.Y));
            PixelPoint at = new PixelPoint(left, top);
            PixelSize size = new PixelSize(widePx, tallPx);
            if (Position != at || size != sized)
            {
                sized = size;
                Look.Position(this, at, replySize: size);
            }
            panelOnScreen = new PixelRect(left + (int)(18 * scale), top + (int)((offset + 4) * scale), Math.Max(1, widePx - (int)(36 * scale)), Math.Max(1, (int)((drawn - 20) * scale)));
        }

        private void DrawPage(DrawingContext c)
        {
            double now = clock.Elapsed.TotalSeconds, cw = Look.CharWidth(TextSize);
            bool untyping = motion.Stage == NativeEditorMotion.Phase.Untyping;
            int speaker = CapriDesktop.Sheet.Speaker.Length, count = Math.Min((int)display, text.Length), bucket = (int)(now * 24);
            double y = PadTop;
            foreach (string row in heardRows)
            {
                c.DrawText(Look.Text(row, Look.Italic, TextSize, Faint), new Point(PadSide, y));
                y += LineHigh;
            }
            y += YouGap;
            double cursorX = PadSide, cursorY = y;
            var run = new StringBuilder();
            for (int line = firstLine; line < lines.Count; line++)
            {
                var (start, length) = lines[line];
                if (line > firstLine && start >= count) break;
                double rowY = y + (line - firstLine) * LineHigh;
                int col = 0, runCol = 0;
                Color runColour = default;
                Typeface runFace = Look.Regular;
                for (int i = start; i < start + length && i < count; i++)
                {
                    char ch = text[i];
                    if (ch == '\r' || ch == '\t') ch = ' ';
                    int cells = Math.Max(1, Look.Cells(ch));
                    bool scrambled = ch != ' ' && (untyping ? Mix(i) % 14 < motion.Untyped : i < revealAt.Count && now - revealAt[i] < ScrambleSeconds);
                    Color colour = scrambled ? Green : i < speaker ? Name : Ink;
                    Typeface face = i < speaker ? Look.Bold : Look.Regular;
                    if (run.Length > 0 && (colour != runColour || !face.Equals(runFace))) Flush(c, run, runCol, rowY, runFace, runColour, cw);
                    if (run.Length == 0) { runCol = col; runColour = colour; runFace = face; }
                    if (scrambled)
                    {
                        run.Append(Glyphs[Mix(i * 31 + bucket) % Glyphs.Length]);
                        if (cells == 2) run.Append(' ');
                    }
                    else run.Append(ch);
                    col += cells;
                }
                Flush(c, run, runCol, rowY, runFace, runColour, cw);
                cursorX = PadSide + col * cw;
                cursorY = rowY;
            }
            if (!untyping && (display + 0.5 < goal || Sheet.CursorOn))
                c.FillRectangle(new SolidColorBrush(Green), new Rect(cursorX + 1, cursorY + 3, cw * 0.85, LineHigh - 6));
            if (GifBox.Width > 0 && Sheet.Gif != null && Sheet.GifFrame >= 0) c.DrawImage(Sheet.Gif.Frame(Sheet.GifFrame), GifBox);
        }

        private static void Flush(DrawingContext c, StringBuilder run, int col, double y, Typeface face, Color colour, double cw)
        {
            if (run.Length == 0) return;
            c.DrawText(Look.Text(run.ToString(), face, TextSize, colour), new Point(PadSide + col * cw, y));
            run.Clear();
        }

        private static bool OwnLine(string said) => said.Length == 0 || said[0] == '(' && said[said.Length - 1] == ')' || said == "startup" || said == "pets you";

        private static int Mix(int value)
        {
            unchecked
            {
                uint x = (uint)value * 2654435761u;
                x ^= x >> 15;
                x *= 2246822519u;
                x ^= x >> 13;
                return (int)(x & 0x7fffffff);
            }
        }

        private static List<(int Start, int Length)> Wrap(string text, int columns)
        {
            var result = new List<(int Start, int Length)>();
            int i = 0;
            while (i < text.Length)
            {
                int start = i, cells = 0, gap = -1, j = i;
                while (j < text.Length && text[j] != '\n')
                {
                    int width = Math.Max(1, Look.Cells(text[j]));
                    if (cells + width > columns) break;
                    if (text[j] == ' ') gap = j;
                    cells += width;
                    j++;
                }
                if (j >= text.Length || text[j] == '\n') { result.Add((start, j - start)); i = j + 1; }
                else if (gap > start) { result.Add((start, gap - start)); i = gap + 1; }
                else { int take = Math.Max(1, j - start); result.Add((start, take)); i = start + take; }
            }
            if (result.Count == 0) result.Add((0, 0));
            return result;
        }

        private static IBrush MakeGrain()
        {
            var tile = new WriteableBitmap(new PixelSize(96, 96), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var frame = tile.Lock())
            {
                byte[] pixels = new byte[frame.RowBytes * 96];
                var noise = new Random(865);
                for (int y = 0; y < 96; y++)
                    for (int x = 0; x < 96; x++)
                    {
                        double speck = noise.NextDouble() + noise.NextDouble() - 1;
                        int alpha = (int)(Math.Abs(speck) * 34), at = y * frame.RowBytes + x * 4;
                        if (speck >= 0)
                        {
                            pixels[at] = (byte)(Pink.B * alpha / 255);
                            pixels[at + 1] = (byte)(Pink.G * alpha / 255);
                            pixels[at + 2] = (byte)(Pink.R * alpha / 255);
                        }
                        pixels[at + 3] = (byte)alpha;
                    }
                Marshal.Copy(pixels, 0, frame.Address, pixels.Length);
            }
            return new ImageBrush(tile) { TileMode = TileMode.Tile, Stretch = Stretch.None, DestinationRect = new RelativeRect(0, 0, 96, 96, RelativeUnit.Absolute), AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
        }

        private static Color SheetFill(double frame)
        {
            double alpha = NativeEditorArt.Glassy(frame), t = Math.Clamp((1 - alpha) / (1 - NativeEditorArt.GlassAlpha), 0, 1);
            return Color.FromArgb((byte)(alpha * 0.7 * 255), (byte)(Pink.R + t * (Dark.R - Pink.R)), (byte)(Pink.G + t * (Dark.G - Pink.G)), (byte)(Pink.B + t * (Dark.B - Pink.B)));
        }

        private sealed class PageArt : Control
        {
            internal Action<DrawingContext> Draw;
            public override void Render(DrawingContext context) { Draw?.Invoke(context); }
        }

        private sealed class FrameArt : Control
        {
            internal double Frame = 1, Reach = 1;
            internal bool Shadow;

            private double Y(double y) => y <= NativeEditorArt.Crown ? y : NativeEditorArt.Crown + (y - NativeEditorArt.Crown) * Reach;

            public override void Render(DrawingContext c)
            {
                double f = Frame, a = Art;
                if (f <= 0) return;
                using (c.PushTransform(Matrix.CreateTranslation(0, -Lift * a)))
                {
                    double end = Y(Math.Min(f, 1) * (NativeEditorArt.Along(NativeEditorArt.SpineEnds, 1, f) - NativeEditorArt.Crown) + NativeEditorArt.Crown);
                    var spine = NativeEditorArt.Shape(SpinePoints(f, end), a);
                    c.DrawGeometry(Shadow ? Brushes.Black : new SolidColorBrush(Color.FromArgb(243, Pink.R, Pink.G, Pink.B)), null, spine);
                    if (!Shadow) c.DrawGeometry(Grain, null, spine);
                    if (NativeEditorArt.Along(NativeEditorArt.SheetEnds, 14, f) > NativeEditorArt.SheetLeft)
                    {
                        var sheet = NativeEditorArt.Shape(SheetPoints(f, 0), a);
                        if (!Shadow) c.DrawGeometry(new SolidColorBrush(SheetFill(f)), null, sheet);
                        if (!Shadow) c.DrawGeometry(Sheen, null, sheet);
                        c.DrawGeometry(null, new Pen(Shadow ? Brushes.Black : new SolidColorBrush(Color.FromArgb(220, Pink.R, Pink.G, Pink.B)), 2.4 * a), NativeEditorArt.Shape(SheetPoints(f, 1.2), a));
                    }
                    double tick = Y(NativeEditorArt.TickY);
                    if (!Shadow && end > tick + 2)
                        c.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(170 * NativeEditorArt.Grown(f, 6, 14)), 0, 0, 0)), null,
                            new Rect((141 - NativeEditorArt.Left) * a, (tick - NativeEditorArt.Top) * a, 7 * a, 1 * a));
                }
            }

            private Point[] SpinePoints(double f, double end)
            {
                double crown = NativeEditorArt.Crown, left = NativeEditorArt.SpineLeft, right = NativeEditorArt.SpineRight;
                double step = crown + 4.5 * NativeEditorArt.Grown(f, 3, 8), slit = 2.5 * NativeEditorArt.Grown(f, 11, 14), cut = NativeEditorArt.Grown(f, 4, 12);
                double open = Y(247), shut = Y(470);
                var p = new List<Point> { new Point(left, step), new Point(144.5, step), new Point(150.5, crown), new Point(right, crown) };
                if (end > open)
                {
                    p.Add(new Point(right, open));
                    p.Add(new Point(right - slit, open + 4));
                    if (end > shut) { p.Add(new Point(right - slit, shut)); p.Add(new Point(right, shut + 4)); }
                    else p.Add(new Point(right - slit, end));
                }
                p.Add(new Point(end > shut || end <= open ? right : right - slit, end));
                p.Add(new Point(left + 3 * cut, end));
                p.Add(new Point(left + 3 * cut, end - 5 * cut));
                p.Add(new Point(left, end - 8 * cut));
                return p.ToArray();
            }

            private Point[] SheetPoints(double f, double inset)
            {
                double right = NativeEditorArt.Along(NativeEditorArt.SheetEnds, 14, f), depth = NativeEditorArt.Along(NativeEditorArt.StepDepths, 16, f);
                double chamfer = 4.5 + depth * 9 / NativeEditorArt.StepIn, near = right - depth, left = NativeEditorArt.SheetLeft, crown = NativeEditorArt.Crown;
                double step = Y(NativeEditorArt.StepTop), foot = Y(NativeEditorArt.SheetFoot);
                return new[]
                {
                    new Point(left + inset, crown + inset),
                    new Point(Math.Max(left + inset, right - chamfer - inset / 2), crown + inset),
                    new Point(Math.Max(left + inset, right - inset), crown + chamfer + inset / 2),
                    new Point(Math.Max(left + inset, right - inset), step - inset / 2),
                    new Point(Math.Max(left + inset, near - inset), step + depth - inset / 2),
                    new Point(Math.Max(left + inset, near - inset), foot - inset),
                    new Point(left + inset, foot - inset)
                };
            }
        }
    }
}
