using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal enum HoloCallPose { Idle, Speaking, Thinking }

    internal sealed class HoloCallView
    {
        internal bool Listening, Thinking, Speaking;
        internal double Level;
        internal string Caption;
        internal TimeSpan Elapsed;
    }

    // Draws the holocall card: her face in the frame, the header, the mic bar and the footer. Advance runs
    // every frame, moves the idle animation along and decides which face to show.
    internal sealed class HoloCallCanvas : Control
    {
        internal const double Wide = 376, Tall = 446;
        private const double FaceX = 0.31, FaceY = 0.47, Zoom = 1.12, Lean = 0.035, Narrow = 0.035;
        private const int IntroFirst = 78, IntroLast = 187, IntroFps = 30, Segments = 22;
        private const double IntroFade = 0.35, Recess = 9, Border = 4.5;
        private static readonly Rect Frame = new Rect(58, 100, 300, 300);
        private static readonly Color Red = Color.FromRgb(240, 76, 68), Edge = Color.FromRgb(240, 76, 68);
        private static readonly Color Cyan = Color.FromRgb(120, 244, 255), CyanDim = Color.FromRgb(70, 170, 184);
        private static readonly Color Rose = Color.FromRgb(248, 14, 64), Green = Color.FromRgb(5, 248, 103), Chalk = Color.FromRgb(238, 241, 246);
        private static readonly Dictionary<HoloCallPose, Bitmap> faces = new Dictionary<HoloCallPose, Bitmap>();
        private static Task loading;

        internal HoloCallView View = new HoloCallView();
        internal double Time, OpenedAt;
        internal event Action HangUp;
        private readonly Bitmap[] intro = new Bitmap[IntroLast - IntroFirst + 1];
        private readonly string[] readout = new string[4];
        private double peak, nextReadout = -1;
        private readonly Random chance = new Random();
        private readonly Geometry outline, clip;
        private HoloCallPose shown;
        private bool introDone, hover;
        private int glitchLeft, glitchSeed;
        private HoloCallPose fadeFrom;
        private double fadeAt = -1, think;
        private double nextFlicker = -1, flickerUntil = -1, nextGlitch = -1, nextTear = -1, tearUntil = -1, tearY, level, look, lookTo, nextLook = -1;

        internal HoloCallCanvas()
        {
            Width = Wide;
            Height = Tall;
            outline = Outline(Border / 2);
            clip = Outline(Border);
            RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Absolute);
            RenderTransform = new MatrixTransform(Perspective(Wide, Tall,
                new Point(0, 0), new Point(Wide * (1 - Narrow), Tall * Lean), new Point(Wide * (1 - Narrow), Tall * (1 - Lean)), new Point(0, Tall)));
            for (int i = 0; i < readout.Length; i++) readout[i] = Digits();
        }

        // Maps the card onto four corners. With the right edge a little shorter the card leans back like
        // the holocalls in Cyberpunk 2077, without a 3D transform pushing it out of its window.
        private static Matrix Perspective(double width, double height, Point p0, Point p1, Point p2, Point p3)
        {
            double dx1 = p1.X - p2.X, dx2 = p3.X - p2.X, dx3 = p0.X - p1.X + p2.X - p3.X;
            double dy1 = p1.Y - p2.Y, dy2 = p3.Y - p2.Y, dy3 = p0.Y - p1.Y + p2.Y - p3.Y;
            double det = dx1 * dy2 - dx2 * dy1;
            double g = (dx3 * dy2 - dx2 * dy3) / det, h = (dx1 * dy3 - dx3 * dy1) / det;
            double a = p1.X - p0.X + g * p1.X, b = p3.X - p0.X + h * p3.X, d = p1.Y - p0.Y + g * p1.Y, e = p3.Y - p0.Y + h * p3.Y;
            return new Matrix(a / width, d / width, g / width, b / height, e / height, h / height, p0.X, p0.Y, 1);
        }

        private string Digits() => chance.Next(0, 10_000_000).ToString("0000000");

        private static Rect EndBox => new Rect(Frame.Right - 84, Frame.Bottom + 14, 84, 22);

        private static Geometry Outline(double inset)
        {
            double l = Frame.Left + inset, t = Frame.Top + inset, r = Frame.Right - inset, b = Frame.Bottom - inset;
            double upper = Frame.Top + Frame.Height * 0.2, lower = Frame.Top + Frame.Height * 0.76;
            var geometry = new StreamGeometry();
            using (StreamGeometryContext path = geometry.Open())
            {
                path.BeginFigure(new Point(l, b), true);
                path.LineTo(new Point(l, t));
                path.LineTo(new Point(r, t));
                path.LineTo(new Point(r, upper));
                path.LineTo(new Point(r - Recess, upper + Recess));
                path.LineTo(new Point(r - Recess, lower));
                path.LineTo(new Point(r, lower + Recess));
                path.LineTo(new Point(r, b));
                path.EndFigure(inset > 0);
            }
            return geometry;
        }

        internal static void Load()
        {
            if (loading != null) return;
            loading = Task.Run(() =>
            {
                var decoded = new Dictionary<HoloCallPose, Bitmap>();
                foreach (HoloCallPose pose in Enum.GetValues<HoloCallPose>())
                {
                    using Stream stream = typeof(HoloCallCanvas).Assembly.GetManifestResourceStream("Capri.Holocall." + pose.ToString().ToLowerInvariant() + ".png");
                    if (stream != null) decoded[pose] = Bitmap.DecodeToWidth(stream, 1000, BitmapInterpolationMode.HighQuality);
                }
                Dispatcher.UIThread.Post(() => { foreach (var face in decoded) faces[face.Key] = face.Value; });
            });
        }

        // The intro frames are decoded one by one in the background and freed as soon as the intro is over.
        internal void LoadIntro()
        {
            Bitmap[] frames = intro;
            Task.Run(() =>
            {
                using Stream stream = typeof(HoloCallCanvas).Assembly.GetManifestResourceStream("Capri.Holocall.intro.zip");
                if (stream == null) return;
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
                for (int i = IntroFirst; i <= IntroLast && !introDone; i++)
                {
                    ZipArchiveEntry entry = zip.GetEntry(i.ToString("000") + ".jpg");
                    if (entry == null) continue;
                    using var copy = new MemoryStream();
                    using (Stream part = entry.Open()) part.CopyTo(copy);
                    copy.Position = 0;
                    Bitmap frame = Bitmap.DecodeToWidth(copy, 560, BitmapInterpolationMode.MediumQuality);
                    Dispatcher.UIThread.Post(() => { if (introDone) frame.Dispose(); else frames[i - IntroFirst] = frame; });
                }
            });
        }

        private double IntroSeconds => (IntroLast - IntroFirst + 1) / (double)IntroFps;

        private void FinishIntro()
        {
            if (introDone) return;
            introDone = true;
            for (int i = 0; i < intro.Length; i++) { intro[i]?.Dispose(); intro[i] = null; }
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            FinishIntro();
        }

        internal static bool Flap(double time)
        {
            int beat = (int)Math.Floor(time * 7.5);
            return beat % 5 != 3 && beat % 2 == 0 || beat % 7 == 1;
        }

        internal static string StatusOf(HoloCallView view)
        {
            if (view.Speaking) return "SPEAKING";
            if (view.Thinking) return "THINKING";
            if (view.Listening) return "LISTENING";
            return "ON CALL";
        }

        private double Between(double low, double high) => low + chance.NextDouble() * (high - low);

        internal void Advance(double now)
        {
            Time = now;
            if (!introDone && now - OpenedAt >= IntroSeconds + IntroFade) FinishIntro();
            level += ((View.Listening ? Math.Min(1, View.Level / 0.25) : 0) - level) * 0.45;
            peak = Math.Max(level, peak - 0.012);
            if (now >= nextReadout) { readout[chance.Next(readout.Length)] = Digits(); nextReadout = now + Between(0.08, 0.5); }
            if (nextFlicker < 0) { nextFlicker = now + Between(2, 6); nextGlitch = now + Between(3, 7); nextTear = now + Between(4, 9); nextLook = now + Between(2, 5); }
            if (now >= nextFlicker) { flickerUntil = now + Between(0.06, 0.18); nextFlicker = now + Between(2.5, 7); }
            if (now >= nextGlitch && glitchLeft <= 0) { glitchLeft = 3; glitchSeed = Environment.TickCount; nextGlitch = now + Between(3, 8); }
            if (now >= nextTear) { tearUntil = now + Between(0.12, 0.3); tearY = Between(0.25, 0.7); nextTear = now + Between(5, 11); }
            if (now >= nextLook) { lookTo = Between(-1, 1); nextLook = now + Between(2.5, 6); }
            look += (lookTo - look) * 0.04;
            HoloCallPose next = View.Speaking ? (Flap(now) ? HoloCallPose.Speaking : HoloCallPose.Idle) : View.Thinking ? HoloCallPose.Thinking : HoloCallPose.Idle;
            bool talking = View.Speaking && (next == HoloCallPose.Speaking || shown == HoloCallPose.Speaking);
            bool pondering = next == HoloCallPose.Thinking || shown == HoloCallPose.Thinking;
            if (next != shown && pondering) { fadeFrom = shown; fadeAt = now; }
            else if (next != shown && !talking) { glitchLeft = 4; glitchSeed = Environment.TickCount; tearUntil = now + 0.16; tearY = Between(0.3, 0.6); }
            else if (glitchLeft > 0) glitchLeft--;
            think += ((View.Thinking ? 1 : 0) - think) * 0.06;
            if (View.Thinking) { tearUntil = -1; glitchLeft = 0; }
            if (!introDone) glitchLeft = 0;
            shown = next;
            InvalidateVisual();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            bool over = EndBox.Contains(e.GetPosition(this));
            if (over == hover) return;
            hover = over;
            Cursor = new Cursor(over ? StandardCursorType.Hand : StandardCursorType.Arrow);
            InvalidateVisual();
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            if (!hover) return;
            hover = false;
            InvalidateVisual();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (EndBox.Contains(e.GetPosition(this))) { e.Handled = true; HangUp?.Invoke(); }
        }

        private static Rect Cover(Size source, Rect box, double focusX, double focusY, double zoom)
        {
            double scale = Math.Max(box.Width / source.Width, box.Height / source.Height) * zoom;
            double w = source.Width * scale, h = source.Height * scale;
            double x = Math.Clamp(box.Center.X - focusX * w, box.Right - w, box.Left);
            double y = Math.Clamp(box.Center.Y - focusY * h, box.Bottom - h, box.Top);
            return new Rect(x, y, w, h);
        }

        private static double Ease(double t) { t = Math.Clamp(t, 0, 1); return 1 - (1 - t) * (1 - t) * (1 - t); }

        private static FormattedText Text(string text, FontFamily family, double size, Color ink, FontWeight weight = FontWeight.Normal)
        {
            return new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(family, FontStyle.Normal, weight), size, new SolidColorBrush(ink));
        }

        private static double Tracked(DrawingContext context, string text, FontFamily family, double size, Color ink, Point at, double tracking, FontWeight weight = FontWeight.Normal)
        {
            double x = at.X;
            foreach (char letter in text)
            {
                FormattedText glyph = Text(letter.ToString(), family, size, ink, weight);
                context.DrawText(glyph, new Point(x, at.Y));
                x += glyph.WidthIncludingTrailingWhitespace + tracking;
            }
            return x - at.X;
        }

        private static SolidColorBrush Ink(Color colour, double alpha) => new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(alpha * 255, 0, 255), colour.R, colour.G, colour.B));

        public override void Render(DrawingContext context)
        {
            double opened = Time - OpenedAt, reveal = Ease(opened / 0.5);
            using (context.PushOpacity(Math.Clamp(opened / 0.18, 0, 1)))
            {
                DrawHeader(context, reveal);
                using (context.PushGeometryClip(clip))
                {
                    context.DrawRectangle(Ink(Color.FromRgb(4, 5, 9), 0.94), null, Frame);
                    DrawFace(context);
                    Scanlines(context);
                    if (!string.IsNullOrWhiteSpace(View.Caption)) DrawCaption(context, View.Caption);
                }
                DrawFrame(context, reveal);
                DrawMicBar(context);
                DrawFooter(context);
            }
        }

        private string Label()
        {
            if (Time - OpenedAt < 1.6) return Time - OpenedAt < 0.8 ? "ESTABLISHING LINK" : "CONNECTION SECURED";
            if (View.Speaking) return "TRANSMITTING";
            if (View.Thinking) return "PROCESSING" + new string('.', (int)(Time * 3) % 4);
            if (View.Listening) return "LISTENING";
            return "CONNECTION SECURED";
        }

        private void DrawHeader(DrawingContext context, double reveal)
        {
            for (int i = 0; i < readout.Length; i++)
                context.DrawText(Text(readout[i], Look.Mono, 9.5, Red), new Point(4, 4 + i * 11));
            FormattedText label = Text(Label(), MainframeTheme.Display, 15, Red, FontWeight.Bold);
            context.DrawText(label, new Point(Frame.Left, 6));

            Point badge = new Point(28, 74);
            for (int row = 0; row < 2; row++)
                for (int column = 0; column < 3; column++)
                {
                    var dot = new Point(badge.X - 9 + column * 7, badge.Y - 8 + row * 7);
                    if ((row + column) % 2 == 0) context.DrawEllipse(Ink(Red, 1), null, dot, 2.6, 2.6);
                    else context.DrawEllipse(null, new Pen(Ink(Red, 1), 1.2), dot, 2.4, 2.4);
                }
            FormattedText cyber = Text("CAPRI", Look.Mono, 6.5, Red);
            context.DrawText(cyber, new Point(badge.X - cyber.Width / 2, badge.Y + 5));

            string name = "CAPRI".Substring(0, (int)Math.Round(5 * Math.Clamp(reveal * 1.4, 0, 1)));
            FormattedText glow = Text(name, MainframeTheme.Display, 38, Color.FromArgb(70, Cyan.R, Cyan.G, Cyan.B), FontWeight.Bold);
            FormattedText title = Text(name, MainframeTheme.Display, 38, Cyan, FontWeight.Bold);
            double y = Frame.Top - title.Height - 2;
            foreach (var offset in new[] { new Vector(-1, 0), new Vector(1, 0), new Vector(0, -1), new Vector(0, 1) }) context.DrawText(glow, new Point(Frame.Left - 2, y) + offset);
            context.DrawText(title, new Point(Frame.Left - 2, y));
        }

        private void DrawFrame(DrawingContext context, double reveal)
        {
            using (context.PushOpacity(0.2 + 0.8 * reveal))
            {
                context.DrawGeometry(null, new Pen(Ink(Edge, 0.22), Border + 4), outline);
                context.DrawGeometry(null, new Pen(Ink(Edge, 1), Border, lineJoin: PenLineJoin.Miter), outline);
            }
            double sweep = Frame.Width * reveal;
            var bar = new Rect(Frame.Left, Frame.Bottom - Border - 1.5, sweep, Border + 1.5);
            using (context.PushClip(new Rect(Frame.Left, Frame.Top, Frame.Width, Frame.Height + 12)))
                context.DrawRectangle(Ink(Red, 0.2), null, bar.Inflate(new Thickness(0, 3)));
            context.DrawRectangle(Ink(Red, 1), null, bar);
            context.DrawRectangle(Ink(Color.FromRgb(255, 226, 222), 0.9), null, new Rect(Frame.Left + 14, bar.Bottom + 3, Math.Max(0, Math.Min(sweep - 14, Frame.Width * 0.6)), 2));
        }

        private void DrawMicBar(DrawingContext context)
        {
            double left = Frame.Left - 15, width = 7, top = Frame.Top + 8, bottom = Frame.Bottom - 8;
            double gap = 2.5, cell = (bottom - top - gap * (Segments - 1)) / Segments;
            int lit = (int)Math.Round(level * Segments), held = (int)Math.Round(peak * Segments);
            bool live = View.Listening;
            for (int i = 0; i < Segments; i++)
            {
                double y = bottom - (i + 1) * cell - i * gap;
                var box = new Rect(left, y, width, cell);
                bool on = live && i < lit, cap = live && i == held - 1 && held > lit;
                Color ink = i >= Segments * 0.8 ? Red : Cyan;
                if (on || cap) context.DrawRectangle(Ink(ink, cap ? 0.7 : 0.55 + 0.45 * i / Segments), null, box);
                else context.DrawRectangle(null, new Pen(Ink(live ? CyanDim : Red, live ? 0.45 : 0.3), 1), box.Deflate(0.5));
            }
            var spine = new Pen(Ink(live ? Cyan : Red, 0.6), 1.2);
            context.DrawLine(spine, new Point(left + width + 3, top - 4), new Point(left + width + 3, bottom + 4));
            context.DrawLine(spine, new Point(left - 2, top - 4), new Point(left + width + 3, top - 4));
            context.DrawLine(spine, new Point(left - 2, bottom + 4), new Point(left + width + 3, bottom + 4));
        }

        private void DrawFooter(DrawingContext context)
        {
            TimeSpan elapsed = View.Elapsed;
            string clock = ((int)elapsed.TotalHours).ToString("00") + ":" + elapsed.Minutes.ToString("00") + ":" + elapsed.Seconds.ToString("00");
            context.DrawText(Text(clock, Look.Mono, 11, Red), new Point(Frame.Left, Frame.Bottom + 17));
            Rect end = EndBox;
            context.DrawRectangle(Ink(Red, hover ? 0.35 : 0.08), new Pen(Ink(Red, hover ? 1 : 0.75), 1), end);
            FormattedText hang = Text("END CALL", Look.Mono, 11, hover ? Chalk : Red);
            context.DrawText(hang, new Point(end.X + (end.Width - hang.Width) / 2, end.Y + (end.Height - hang.Height) / 2));
        }

        // Where her face is drawn this frame: slow breathing, sway, glances to the side, a lean while she thinks
        // and a bob while she talks. Clamped so the frame never shows an edge of the picture.
        private Rect Alive(Size source)
        {
            Rect at = Cover(source, Frame, FaceX, FaceY, Zoom);
            double t = Time, breathe = 1 + 0.014 * Math.Sin(t * Math.PI * 2 / 4.2) + 0.006 * Math.Sin(t * 1.7) + 0.035 * level;
            double dx = 2.2 * Math.Sin(t * Math.PI * 2 / 7.3) + 5 * look, dy = 1.6 * Math.Sin(t * Math.PI * 2 / 4.2 + 0.6) + 0.6 * Math.Sin(t * 2.9);
            if (View.Speaking) { dy += 1.4 * Math.Sin(t * 9.5); dx += 0.8 * Math.Sin(t * 6.1); }
            double ease = think * think * (3 - 2 * think);
            dx += ease * (-6 + 1.8 * Math.Sin(t * 0.8));
            dy += ease * (-3.5 + 1.2 * Math.Sin(t * 1.05 + 1));
            breathe += ease * 0.018;
            Point centre = at.Center;
            double w = at.Width * breathe, h = at.Height * breathe;
            var rect = new Rect(centre.X - w / 2 + dx, centre.Y - h / 2 + dy, w, h);
            double x = Math.Clamp(rect.X, Frame.Right - rect.Width, Frame.Left), y = Math.Clamp(rect.Y, Frame.Bottom - rect.Height, Frame.Top);
            return new Rect(x, y, rect.Width, rect.Height);
        }

        private void DrawFace(DrawingContext context)
        {
            double opening = Time - OpenedAt, share = introDone ? 0 : Math.Clamp((IntroSeconds - opening) / IntroFade, 0, 1);
            if (share < 1) DrawLiveFace(context, 1 - share);
            if (share <= 0) return;
            int index = Math.Clamp((int)(opening * IntroFps), 0, intro.Length - 1);
            Bitmap frame = null;
            for (int i = index; i >= 0 && frame == null; i--) frame = intro[i];
            if (frame != null)
                using (context.PushOpacity(share)) context.DrawImage(frame, new Rect(frame.Size), Cover(frame.Size, Frame, FaceX, FaceY, Zoom));
        }

        private void DrawLiveFace(DrawingContext context, double alpha)
        {
            if (!faces.TryGetValue(shown, out Bitmap face) && !faces.TryGetValue(HoloCallPose.Idle, out face)) return;
            Rect at = Alive(face.Size);
            bool flicker = Time < flickerUntil;
            double fade = fadeAt < 0 ? 1 : Math.Clamp((Time - fadeAt) / 0.45, 0, 1);
            using (context.PushOpacity(alpha * (flicker ? 0.78 : 0.96 + 0.04 * Math.Sin(Time * 23))))
            {
                if (fade < 1 && faces.TryGetValue(fadeFrom, out Bitmap previous)) context.DrawImage(previous, new Rect(previous.Size), at);
                using (context.PushOpacity(fade)) context.DrawImage(face, new Rect(face.Size), at);
                if (flicker)
                {
                    using (context.PushOpacity(0.3)) context.DrawImage(face, new Rect(face.Size), at.Translate(new Vector(3, 0)));
                    using (context.PushOpacity(0.22)) context.DrawImage(face, new Rect(face.Size), at.Translate(new Vector(-3, 1)));
                    context.DrawRectangle(Ink(Cyan, 0.06), null, Frame);
                }
            }
            double sx = face.Size.Width / at.Width, sy = face.Size.Height / at.Height;
            if (Time < tearUntil) Tear(context, face, at, sx, sy);
            if (glitchLeft <= 0) return;
            var random = new Random(glitchSeed + glitchLeft);
            for (int i = 0; i < 3; i++)
            {
                double y = Frame.Top + random.NextDouble() * Frame.Height * 0.9, h = 3 + random.NextDouble() * 12, shift = (random.NextDouble() * 2 - 1) * 14;
                context.DrawImage(face, new Rect((Frame.Left - at.Left) * sx, (y - at.Top) * sy, Frame.Width * sx, h * sy), new Rect(Frame.Left + shift, y, Frame.Width, h));
            }
            double line = Frame.Top + random.NextDouble() * Frame.Height;
            context.DrawRectangle(Ink(random.Next(2) == 0 ? Green : Rose, 0.6), null, new Rect(Frame.Left, line, Frame.Width, 1));
        }

        private void Tear(DrawingContext context, Bitmap face, Rect at, double sx, double sy)
        {
            var random = new Random((int)(Time * 30));
            double centre = Frame.Top + Frame.Height * tearY, band = 26;
            for (double y = centre - band / 2; y < centre + band / 2; y += 3)
            {
                double shift = (random.NextDouble() * 2 - 1) * 22;
                context.DrawImage(face, new Rect((Frame.Left - at.Left) * sx, (y - at.Top) * sy, Frame.Width * sx, 3 * sy), new Rect(Frame.Left + shift, y, Frame.Width, 3));
            }
            for (int i = 0; i < 40; i++)
            {
                double x = Frame.Left + Frame.Width * (0.15 + random.NextDouble() * 0.7), y = centre + (random.NextDouble() * 2 - 1) * band * 0.45;
                double w = 2 + random.NextDouble() * 9;
                context.DrawRectangle(Ink(i % 3 == 0 ? Chalk : Cyan, 0.35 + random.NextDouble() * 0.5), null, new Rect(x, y, w, 2));
            }
        }

        private void Scanlines(DrawingContext context)
        {
            var line = Ink(Colors.Black, 0.22);
            for (double y = Frame.Top; y < Frame.Bottom; y += 3) context.DrawRectangle(line, null, new Rect(Frame.Left, y, Frame.Width, 1));
            double band = 34, travel = Frame.Height + band * 2;
            double y0 = Frame.Top - band + Time * 42 % travel;
            var sweep = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, y0, RelativeUnit.Absolute),
                EndPoint = new RelativePoint(0, y0 + band, RelativeUnit.Absolute),
                GradientStops = { new GradientStop(Color.FromArgb(0, Cyan.R, Cyan.G, Cyan.B), 0), new GradientStop(Color.FromArgb(24, Cyan.R, Cyan.G, Cyan.B), 1) },
            };
            context.DrawRectangle(sweep, null, new Rect(Frame.Left, y0, Frame.Width, band));
            if (think > 0.02)
            {
                double scan = Frame.Top + (Time * 0.45 % 1) * (Frame.Height + 60) - 30;
                var processing = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, scan - 30, RelativeUnit.Absolute),
                    EndPoint = new RelativePoint(0, scan + 30, RelativeUnit.Absolute),
                    GradientStops = { new GradientStop(Color.FromArgb(0, Cyan.R, Cyan.G, Cyan.B), 0), new GradientStop(Color.FromArgb((byte)(46 * think), Cyan.R, Cyan.G, Cyan.B), 0.5), new GradientStop(Color.FromArgb(0, Cyan.R, Cyan.G, Cyan.B), 1) },
                };
                context.DrawRectangle(processing, null, new Rect(Frame.Left, scan - 30, Frame.Width, 60));
                context.DrawRectangle(Ink(Cyan, 0.35 * think), null, new Rect(Frame.Left, scan, Frame.Width, 1));
            }
            var vignette = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, Frame.Top, RelativeUnit.Absolute),
                EndPoint = new RelativePoint(0, Frame.Bottom, RelativeUnit.Absolute),
                GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.6), new GradientStop(Color.FromArgb(120, 0, 0, 0), 1) },
            };
            context.DrawRectangle(vignette, null, Frame);
        }

        private static void DrawCaption(DrawingContext context, string caption)
        {
            double limit = Frame.Width - 30;
            var words = new List<string>(caption.Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries));
            FormattedText text = null;
            string said = null;
            bool cut = false;
            while (words.Count > 0)
            {
                said = (cut ? "… " : "") + string.Join(" ", words);
                text = Text(said, MainframeTheme.Text, 15, Chalk, FontWeight.SemiBold);
                text.MaxTextWidth = limit;
                text.TextAlignment = TextAlignment.Center;
                if (text.Height <= 44 || words.Count == 1) break;
                words.RemoveAt(0);
                cut = true;
            }
            if (text == null) return;
            double left = Frame.Left + (Frame.Width - limit) / 2, top = Frame.Bottom - text.Height - 16;
            double width = Math.Min(limit, text.WidthIncludingTrailingWhitespace);
            context.DrawRectangle(Ink(Colors.Black, 0.55), null, new Rect(Frame.Left + (Frame.Width - width) / 2 - 8, top - 3, width + 16, text.Height + 6));
            FormattedText shade = Text(said, MainframeTheme.Text, 15, Color.FromArgb(220, 0, 0, 0), FontWeight.SemiBold);
            shade.MaxTextWidth = limit;
            shade.TextAlignment = TextAlignment.Center;
            context.DrawText(shade, new Point(left + 1, top + 1));
            context.DrawText(text, new Point(left, top));
        }
    }

    // The window holding the card. It never takes focus and sits top left of her screen, where holocalls
    // show up in Cyberpunk 2077.
    internal sealed class HoloCallWindow : PassiveWindow
    {
        internal readonly HoloCallCanvas Canvas = new HoloCallCanvas();

        internal HoloCallWindow()
        {
            Look.Overlay(this, "Capri Holocall");
            Width = HoloCallCanvas.Wide;
            Height = HoloCallCanvas.Tall;
            Content = Canvas;
        }

        internal void Place(PixelRect work, double scaling)
        {
            Look.Position(this, new PixelPoint(work.X + (int)Math.Round(work.Width * 0.03), work.Y + (int)Math.Round(work.Height * 0.08)));
        }
    }
}
