using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed class ChatWindow : Window
    {
        internal const double IconW = 64, Wide = 400, Header = 48, RowGap = 6, Top = 34, Left = 20;
        internal const double FooterY = Header + 7 * 56 + 6, InputY = FooterY - 38, InputTall = 28, Tall = Header + 7 * 56 + 32;
        private const double VisibleTall = InputY - 8 - Header;
        private static readonly Color Cyan = Color.FromRgb(108, 230, 246), Dock = Color.FromRgb(94, 244, 248), Green = Color.FromRgb(80, 240, 150), Amber = Color.FromRgb(255, 178, 36);
        private static readonly Color Red = Color.FromRgb(255, 42, 58), Close = Color.FromRgb(255, 74, 68), Panel = Color.FromArgb(64, 22, 30, 45);
        private const string Fallback = ", avares://Capri/Assets#Share Tech Mono";
        private static readonly Typeface HeadFace = new Typeface(new FontFamily("Rajdhani" + Fallback), FontStyle.Normal, FontWeight.Bold);
        private static readonly Typeface BodyFace = new Typeface(new FontFamily("Play" + Fallback));
        private static readonly Typeface LabelFace = new Typeface(new FontFamily("Roboto" + Fallback), FontStyle.Normal, FontWeight.Bold);
        private static readonly Typeface KeyFace = new Typeface(new FontFamily("Quantico" + Fallback), FontStyle.Normal, FontWeight.Bold);

        private sealed class Line
        {
            internal bool Mine, Pending;
            internal string Text = "";
        }

        private readonly Pet pet;
        private readonly TextBox input = new TextBox();
        private readonly Art art;
        private readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        private readonly List<Line> lines = new List<Line>();
        private ComposerInput session;
        private double scroll;
        private bool waiting, seen, stick = true;
        private long quietSince = -1;
        private string before;

        internal bool Waiting => waiting;
        internal int Count => lines.Count;

        internal ChatWindow(Pet pet)
        {
            this.pet = pet;
            Look.Overlay(this, "Capri chat");
            ShowActivated = true;
            Look.HideOnClose(this, Hide);
            Width = Left + IconW + Wide + 40;
            Height = Top + Tall + 30;
            art = new Art(this);
            input.FontFamily = BodyFace.FontFamily;
            input.FontSize = 14;
            input.MaxLength = 2000;
            input.BorderThickness = new Thickness(0);
            input.Padding = new Thickness(0);
            input.MinHeight = 0;
            input.Width = Wide - 46 - 120 - 24;
            input.Height = 20;
            input.HorizontalAlignment = HorizontalAlignment.Left;
            input.VerticalAlignment = VerticalAlignment.Top;
            input.VerticalContentAlignment = VerticalAlignment.Center;
            input.Margin = new Thickness(Left + IconW + 130, Top + InputY + 4, 0, 0);
            IBrush clear = Brushes.Transparent;
            foreach (string key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" }) input.Resources[key] = clear;
            foreach (string key in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" }) input.Resources[key] = new SolidColorBrush(Color.FromRgb(225, 232, 242));
            input.CaretBrush = new SolidColorBrush(Amber);
            input.Watermark = "Type a message...";
            input.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; Send(); }
                else if (e.Key == Key.Escape) { e.Handled = true; Hide(); }
                else if (e.Key == Key.PageUp) { e.Handled = true; Scroll(-VisibleTall * 0.8); }
                else if (e.Key == Key.PageDown) { e.Handled = true; Scroll(VisibleTall * 0.8); }
            };
            Grid root = new Grid { RenderTransform = new Rotate3DTransform(4, 16, 1, 0, 0, 0, 1600) };
            root.Children.Add(art);
            root.Children.Add(input);
            Content = root;
            PointerWheelChanged += (_, e) => Scroll(-e.Delta.Y * 40);
            tick.Tick += delegate { Program.Guard(Step); };
            PropertyChanged += (_, e) =>
            {
                if (e.Property != IsVisibleProperty) return;
                session?.Dispose(); session = null;
                if (!IsVisible) tick.Stop();
            };
            Opened += (_, _) =>
            {
                if (HyprlandDesktop.Current == null) return;
                try { session?.Dispose(); session = new ComposerInput(this); }
                catch (Exception error) { Hide(); Program.Crashed(error); }
            };
            Closed += (_, _) => { session?.Dispose(); session = null; };
        }

        internal void Open()
        {
            if (!waiting) Load();
            stick = true;
            PixelRect area = pet.Area;
            double scale = pet.DesktopScaling > 0 ? pet.DesktopScaling : 1;
            Look.Position(this, new PixelPoint(area.X + (int)(18 * scale), area.Y + (int)(110 * scale)));
            Show();
            Look.OnTopAgain(this);
            Activate();
            input.Focus();
            tick.Start();
            art.InvalidateVisual();
        }

        private void Load()
        {
            lines.Clear();
            try
            {
                string config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                if (string.IsNullOrEmpty(config)) config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
                string file = Program.Smoke != null ? Path.Combine(Program.Smoke, "chat.json") : Path.Combine(config, "Capri", "chat.json");
                if (!File.Exists(file)) return;
                using JsonDocument chat = JsonDocument.Parse(File.ReadAllText(file));
                if (!chat.RootElement.TryGetProperty("messages", out JsonElement list) || list.ValueKind != JsonValueKind.Array) return;
                foreach (JsonElement message in list.EnumerateArray())
                {
                    string role = message.TryGetProperty("role", out JsonElement r) ? r.GetString() : null;
                    string text = message.TryGetProperty("content", out JsonElement c) && c.ValueKind == JsonValueKind.String ? c.GetString().Trim() : "";
                    if (text.Length == 0 || role != "assistant" && role != "user") continue;
                    if (role == "user" && text.StartsWith("(", StringComparison.Ordinal) && text.EndsWith(")", StringComparison.Ordinal)) continue;
                    lines.Add(new Line { Mine = role == "user", Text = string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)) });
                }
                if (lines.Count > 80) lines.RemoveRange(0, lines.Count - 80);
            }
            catch (Exception) { lines.Clear(); }
        }

        internal void Send(string text = null)
        {
            text = (text ?? input.Text ?? "").Trim();
            if (text.Length == 0 || waiting) return;
            input.Text = "";
            lines.Add(new Line { Mine = true, Text = text });
            lines.Add(new Line { Pending = true });
            waiting = true;
            seen = false;
            quietSince = -1;
            before = pet.Talk.Reply;
            stick = true;
            pet.Talk.ChatTurn();
            pet.Hear(text);
            tick.Start();
            art.InvalidateVisual();
        }

        internal void Stop()
        {
            waiting = false;
            lines.Clear();
        }

        private void Step()
        {
            if (waiting)
            {
                Talk talk = pet.Talk;
                if (talk.Thinks) { seen = true; quietSince = -1; }
                Line last = lines.Count > 0 ? lines[lines.Count - 1] : null;
                if (last != null && last.Pending && talk.Reply != null && (seen || talk.Reply != before))
                {
                    last.Text = string.Join(" ", talk.Reply.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
                    Finish();
                }
                else if (seen && !talk.Thinks && talk.Reply == null)
                {
                    if (quietSince < 0) quietSince = Environment.TickCount64;
                    else if (Environment.TickCount64 - quietSince > 2000) Finish();
                }
            }
            if (IsVisible) art.InvalidateVisual();
        }

        private void Finish()
        {
            waiting = false;
            Line last = lines.Count > 0 ? lines[lines.Count - 1] : null;
            if (last != null && last.Pending) { if (last.Text.Length == 0) lines.RemoveAt(lines.Count - 1); else last.Pending = false; }
        }

        private double ContentTall()
        {
            double total = 0;
            foreach (Line line in lines) total += Layout(line).Tall + RowGap;
            return total;
        }

        private void Scroll(double by)
        {
            double most = Math.Max(0, ContentTall() - VisibleTall);
            scroll = Math.Max(0, Math.Min(scroll + by, most));
            stick = scroll >= most - 1;
            art.InvalidateVisual();
        }

        private static (double Wide, double Tall, List<string> Rows) Layout(Line line)
        {
            string body = line.Text.Length > 0 ? line.Text : "//";
            double ideal = 100 + Math.Min(body.Length * 4, 286);
            double wide = Math.Min(Wide - 70, Math.Max(117, ideal - 3));
            int per = Math.Max(4, (int)Math.Floor((wide - 12) / 8));
            List<string> rows = line.Pending && line.Text.Length == 0 ? new List<string> { "" } : Wrap(body, per);
            return (wide, Math.Max(36, 18 + rows.Count * 22 + 10), rows);
        }

        internal static List<string> Wrap(string text, int per)
        {
            List<string> rows = new List<string>();
            string row = "";
            foreach (string word in (text ?? "").Split(' '))
            {
                string rest = word;
                while (rest.Length > per)
                {
                    if (row.Length > 0) { rows.Add(row); row = ""; }
                    rows.Add(rest.Substring(0, per));
                    rest = rest.Substring(per);
                }
                if (row.Length == 0) row = rest;
                else if (row.Length + 1 + rest.Length <= per) row += " " + rest;
                else { rows.Add(row); row = rest; }
            }
            if (row.Length > 0 || rows.Count == 0) rows.Add(row);
            return rows;
        }

        private sealed class Art : Control
        {
            private static Bitmap icon;
            private readonly ChatWindow owner;

            internal Art(ChatWindow owner) { this.owner = owner; IsHitTestVisible = false; }

            private static Geometry Shape(params Point[] points)
            {
                StreamGeometry geometry = new StreamGeometry();
                using (StreamGeometryContext path = geometry.Open())
                {
                    path.BeginFigure(points[0], true);
                    for (int i = 1; i < points.Length; i++) path.LineTo(points[i]);
                    path.EndFigure(true);
                }
                return geometry;
            }

            private static FormattedText Text(string text, Typeface face, double size, Color colour) => Look.Text(text, face, size, colour);

            private static void Write(DrawingContext c, string text, double x, double baseline, Typeface face, double size, Color colour, bool right = false)
            {
                FormattedText formatted = Text(text, face, size, colour);
                double y = baseline - formatted.Baseline;
                if (right) x -= formatted.Width;
                c.DrawText(Text(text, face, size, Fade(colour, 0.25)), new Point(x + 0.8, y));
                c.DrawText(Text(text, face, size, Fade(colour, 0.25)), new Point(x - 0.8, y));
                c.DrawText(formatted, new Point(x, y));
            }

            private static double WidthOf(string text, Typeface face, double size) => Text(text, face, size, Colors.White).Width;

            private static double Fit(string text, Typeface face, double size, double max)
            {
                double wide = WidthOf(text, face, size);
                return wide > max ? Math.Max(8, size * max / wide) : size;
            }

            private static Color Fade(Color colour, double alpha) => Color.FromArgb((byte)Math.Clamp(alpha * 255, 0, 255), colour.R, colour.G, colour.B);

            private static double Key(DrawingContext c, double x, double y, string label)
            {
                double wide = label.Length > 1 ? Math.Max(24, WidthOf(label, KeyFace, 13) + 12) : 24;
                Rect box = new Rect(x, y, wide, 24);
                c.DrawRectangle(new SolidColorBrush(Color.FromArgb(140, 5, 15, 18)), new Pen(new SolidColorBrush(Fade(Cyan, 0.95)), 1), box);
                if (label.Length > 0) Write(c, label, x + (wide - WidthOf(label, KeyFace, 13)) / 2, y + 16, KeyFace, 13, Cyan);
                return wide;
            }

            public override void Render(DrawingContext c)
            {
                using (c.PushTransform(Matrix.CreateTranslation(Left, Top)))
                {
                    if (icon == null)
                    {
                        try { using Stream stream = typeof(ChatWindow).Assembly.GetManifestResourceStream("Capri.Chat.file_capri.png"); if (stream != null) icon = new Bitmap(stream); }
                        catch (Exception) { icon = null; }
                    }
                    if (icon != null) c.DrawImage(icon, new Rect(42 - 33.5, -24, 67, 90));
                    c.FillRectangle(new SolidColorBrush(Panel), new Rect(IconW + 10, Header - 19, Wide - 14, FooterY - Header + 21));

                    Pen envelope = new Pen(new SolidColorBrush(Cyan), 1.4);
                    c.DrawGeometry(null, envelope, Shape(new Point(IconW + 22, 7), new Point(IconW + 35, 7), new Point(IconW + 35, 16), new Point(IconW + 22, 16)));
                    c.DrawLine(envelope, new Point(IconW + 22, 7), new Point(IconW + 28.5, 12));
                    c.DrawLine(envelope, new Point(IconW + 28.5, 12), new Point(IconW + 35, 7));
                    double messagesSize = Fit("MESSAGES", HeadFace, 18, 94);
                    Write(c, "MESSAGES", IconW + 42, 16, HeadFace, messagesSize, Cyan);
                    double end = IconW + 42 + WidthOf("MESSAGES", HeadFace, messagesSize);
                    Write(c, ">", end + 8, 16, LabelFace, 11, Cyan);
                    double capriSize = Fit("CAPRI", HeadFace, 23, IconW + Wide - end - 40);
                    Write(c, "CAPRI", end + 20, 17, HeadFace, capriSize, Cyan);
                    double titleEnd = Math.Min(IconW + Wide - 20, end + 20 + WidthOf("CAPRI", HeadFace, capriSize) + 4);
                    c.FillRectangle(new SolidColorBrush(Fade(Cyan, 0.75)), new Rect(IconW + 12, 26, end + 3 - IconW - 12, 2));
                    c.FillRectangle(new SolidColorBrush(Fade(Cyan, 0.75)), new Rect(end + 17, 26, titleEnd - end - 17, 2));
                    c.DrawLine(new Pen(new SolidColorBrush(Fade(Red, 0.4)), 1.2), new Point(titleEnd + 4, 26.5), new Point(IconW + Wide - 8, 26.5));

                    double contentTall = owner.ContentTall();
                    double most = Math.Max(0, contentTall - VisibleTall);
                    if (owner.stick) owner.scroll = most;
                    using (c.PushClip(new Rect(IconW + 12, Header - 2, Wide - 14, InputY - 6 - Header + 2)))
                    {
                        double acc = 0;
                        foreach (Line line in owner.lines)
                        {
                            var (wide, tall, rows) = Layout(line);
                            double my = Header + acc - owner.scroll;
                            acc += tall + RowGap;
                            if (my + tall < Header || my > InputY) continue;
                            double x0 = line.Mine ? IconW + Wide - 20 - wide : IconW + 24, x1 = x0 + wide, y0 = my + 1, y1 = my + tall - 3, bv = 7;
                            Color colour = line.Mine ? Green : Dock;
                            Geometry bubble = line.Mine
                                ? Shape(new Point(x0, y0), new Point(x1 - bv, y0), new Point(x1, y0 + bv), new Point(x1, y1 + 3), new Point(x1 - 5, y1 + 3), new Point(x1 - 10, y1), new Point(x0 + bv, y1), new Point(x0, y1 - bv))
                                : Shape(new Point(x0 + bv, y0), new Point(x1, y0), new Point(x1, y1 - bv), new Point(x1 - bv, y1), new Point(x0 + 10, y1), new Point(x0 + 5, y1 + 3), new Point(x0, y1 + 3), new Point(x0, y0 + bv));
                            c.DrawGeometry(new SolidColorBrush(Fade(colour, 0.2)), new Pen(new SolidColorBrush(Fade(colour, 0.7)), 0.8), bubble);
                            if (line.Pending && line.Text.Length == 0)
                            {
                                double phase = Environment.TickCount64 / 220.0;
                                for (int i = 0; i < 3; i++) c.FillRectangle(new SolidColorBrush(Fade(colour, 0.25 + 0.75 * Math.Clamp(Math.Sin(phase - i * 0.9) * 0.5 + 0.5, 0, 1))), new Rect(x0 + 10 + i * 10, my + 21, 5, 5));
                                continue;
                            }
                            double ty = my + 24;
                            foreach (string row in rows) { Write(c, row, x0 + 6, ty, BodyFace, Fit(row, BodyFace, 14, wide - 14), Fade(colour, 0.85)); ty += 22; }
                        }
                    }
                    if (contentTall > VisibleTall)
                    {
                        double sx = IconW + Wide - 6, st = Header + 4, sh = VisibleTall - 8;
                        double thumb = Math.Max(8, sh * (VisibleTall / contentTall));
                        double tt = st + (owner.scroll / (contentTall - VisibleTall)) * (sh - thumb);
                        c.FillRectangle(new SolidColorBrush(Color.FromArgb(77, 80, 15, 15)), new Rect(sx, st, 2, sh));
                        c.FillRectangle(new SolidColorBrush(Fade(Red, 0.9)), new Rect(sx, tt, 2, thumb));
                    }

                    double ix0 = IconW + 120, ix1 = IconW + Wide - 46, iy0 = InputY, iy1 = InputY + InputTall, ib = 8;
                    c.DrawGeometry(new SolidColorBrush(Fade(Amber, 0.08)), new Pen(new SolidColorBrush(Fade(Amber, 0.85)), 1),
                        Shape(new Point(ix0, iy0), new Point(ix1 - ib, iy0), new Point(ix1, iy0 + ib), new Point(ix1, iy1), new Point(ix0 + ib, iy1), new Point(ix0, iy1 - ib)));
                    double kx = IconW + Wide - 38;
                    Key(c, kx, iy0 + 2, "");
                    Pen arrow = new Pen(new SolidColorBrush(Cyan), 1.4);
                    c.DrawLine(arrow, new Point(kx + 17, iy0 + 8), new Point(kx + 17, iy0 + 15));
                    c.DrawLine(arrow, new Point(kx + 17, iy0 + 15), new Point(kx + 7, iy0 + 15));
                    c.DrawLine(arrow, new Point(kx + 10, iy0 + 12), new Point(kx + 7, iy0 + 15));
                    c.DrawLine(arrow, new Point(kx + 7, iy0 + 15), new Point(kx + 10, iy0 + 18));

                    c.DrawLine(new Pen(new SolidColorBrush(Fade(Red, 0.6)), 1.5), new Point(IconW + 12, FooterY), new Point(IconW + Wide - 2, FooterY));
                    double closeSize = Fit("CLOSE", LabelFace, 10, 44);
                    double closeWide = WidthOf("CLOSE", LabelFace, closeSize);
                    Write(c, "CLOSE", IconW + Wide - 14, FooterY + 22, LabelFace, closeSize, Close, true);
                    double capWide = Math.Max(24, WidthOf("ESC", KeyFace, 13) + 12);
                    Key(c, IconW + Wide - 14 - closeWide - 6 - capWide, FooterY + 7, "ESC");
                }
            }
        }

        internal static void Checks(Pet pet, List<string> checks)
        {
            if (Wrap("a b c", 3).Count != 2 || Wrap("abcdefgh", 3).Count != 3 || string.Join("|", Wrap("hello there you", 11)) != "hello there|you")
                throw new Exception("Her chat wrapped words badly.");
            ChatLauncher.Toggle(pet);
            ChatWindow chat = ChatLauncher.Native;
            if (chat == null || !chat.IsVisible) throw new Exception("TYPE didn't open her chat window.");
            chat.Send("(smoke) hi capri");
            if (!chat.Waiting || chat.Count < 2 || !pet.Talk.Hidden) throw new Exception("Her chat didn't send the message as a hidden chat turn.");
            if (pet.Talk.Bubble.IsVisible && !pet.Talk.Bubble.Leaving) throw new Exception("Her speech bubble opened for a chat turn.");
            ChatLauncher.Toggle(pet);
            bool closed = !chat.IsVisible;
            chat.Stop();
            pet.Talk.Dismiss();
            if (!closed) throw new Exception("TYPE didn't close her chat window again.");
            checks.Add("PASS her chat: TYPE opens her Messages-style chat window, a message goes in as a hidden turn without her speech bubble, and TYPE closes it");
        }
    }
}
