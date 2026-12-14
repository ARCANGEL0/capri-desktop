using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;

namespace CapriDesktop
{
    internal enum GlassQuickState { Closed, Open, Closing, Toast }

    internal sealed class GlassQuickTool
    {
        internal string Id, Name, Icon, What;
        internal GlassHue Hue;
        internal bool Slow;
        internal Func<string> Tag = delegate { return "READY"; };
        internal Func<string> Done = delegate { return ""; };
        internal Func<string> Why = delegate { return null; };
        internal Func<string> Run;
    }

    internal sealed class GlassQuickPrefs
    {
        internal string KeyName = "Super+Q";
        internal bool LetGoUses = true;
    }

    internal sealed class GlassQuickView : IGlassScene
    {
        internal const float Wide = 1280, High = 720;
        private const float RowW = 470, RowH = 46, Step = 60, Curve = 46, InfoW = 420, InfoH = 300, Turn = -22, InfoTurn = 16, Depth = 1250;
        private const float StickyMs = 260, ToastHoldMs = 2400, ToastFadeMs = 200, OpenMs = 240, CloseMs = 200, TypeMs = 320, ScrambleMs = 180;
        private const string Glyphs = "0123456789ABCDEFGHJKLMNPRSTUVWXYZ#%@/<>*";

        private static readonly Color Fg = Color.FromArgb(94, 244, 248);
        private static readonly Color Bg = Color.FromArgb(15, 39, 40);
        private static readonly Color Alarm = Color.FromArgb(255, 42, 58);
        private static readonly Color Core = Color.FromArgb(214, 254, 255);
        private static readonly Color Shade = Color.FromArgb(2, 1, 4);
        private static readonly Color Ember = Color.FromArgb(240, 70, 62);
        private static readonly Color Gold = Color.FromArgb(255, 196, 70);
        private static readonly Color Card = Color.FromArgb(205, 34, 8, 13);

        private static readonly GlassFont nameFont = GlassType.Named("Quantico", 700, 15, .02f, 18, false);
        private static readonly GlassFont numFont = GlassType.Named("Quantico", 700, 25, 0, 28, false);
        private static readonly GlassFont titleFont = GlassType.Named("Quantico", 700, 22, .02f, 26, false);
        private static readonly GlassFont infoName = GlassType.Named("Quantico", 700, 26, .03f, 30, true);
        private static readonly GlassFont tagFont = GlassType.Named("Tektur", 700, 8, .06f, 10, true);
        private static readonly GlassFont subFont = GlassType.Named("Tektur", 700, 11, .04f, 13, false);
        private static readonly GlassFont footFont = GlassType.Named("Tektur", 700, 10, .03f, 12, false);
        private static readonly GlassFont whatFont = GlassType.Named("Tektur", 400, 13, 0, 18, false);
        private static readonly GlassFont goFont = GlassType.Named("Tektur", 700, 11, .08f, 13, true);
        private static readonly GlassFont tabFont = GlassType.Named("Quantico", 700, 15, .04f, 16, true);
        private static readonly GlassFont badgeFont = GlassType.Named("Tektur", 700, 9, 0, 10, false);
        private static readonly GlassFont labelFont = GlassType.Named("Tektur", 700, 10, .08f, 12, true);
        private static readonly GlassFont statusFont = GlassType.Named("Quantico", 700, 20, .03f, 24, true);
        private static readonly GlassFont brandFont = GlassType.Named("Orbitron", 700, 15, .12f, 18, true);
        private static readonly GlassFont markFont = GlassType.Named("Orbitron", 700, 15, 0, 18, true);
        private static readonly GlassFont toastName = GlassType.Named("Quantico", 700, 18, .03f, 20, true);
        private static readonly GlassFont toastLineFont = GlassType.Named("Tektur", 400, 12, 0, 14, false);

        internal GlassQuickState State;
        internal int Sel, Used = -1;
        internal bool Sticky;
        internal GlassQuickPrefs Prefs = new GlassQuickPrefs();
        internal GlassQuickTool[] Tools;
        internal Action Changed, Dismissed;
        internal Func<string, bool> Announce;

        private readonly GlassAnim anim = new GlassAnim();
        private readonly List<int> pressed = new List<int>();
        private GlassQuickTool[] slots = new GlassQuickTool[0];
        private string[] reasons = new string[0];
        private double reasonsAt;
        private double openAt, toastAt;
        private int wheel;
        private bool armed;
        private float screenW = Wide, screenH = High;
        private string toastLine = "";
        private int toastTicket;
        private GlassQuickTool toastTool;
        private readonly object gate = new object();

        public SizeF Size { get { return new SizeF(screenW, screenH); } }

        internal void Fit(float width, float height)
        {
            screenW = Math.Max(Wide, width);
            screenH = Math.Max(High, height);
        }

        internal int Count { get { return slots == null ? (Tools == null ? 0 : Tools.Length) : slots.Length; } }

        public bool Moving(double now) { return Wait(now) == 0; }

        internal int Wait(double now)
        {
            if (State == GlassQuickState.Closed) return -1;
            if (State == GlassQuickState.Closing || anim.Moving(now)) return 0;
            if (State == GlassQuickState.Toast)
            {
                double left = toastAt + ToastHoldMs - now;
                return left > 0 ? (int)Math.Ceiling(left) : 0;
            }
            lock (gate) if (pressed.Count > 0 || wheel != 0) return 0;
            return 500;
        }

        internal void Press(int vk)
        {
            lock (gate) pressed.Add(vk);
        }

        internal void Scroll(int by)
        {
            lock (gate) wheel += by;
        }

        internal int HitSlot(PointF point)
        {
            if (State != GlassQuickState.Open) return -1;
            PointF flat;
            if (!Flat(point, out flat)) return -1;
            for (int i = 0; i < slots.Length; i++)
                if (Within(RowShape(i), flat)) return i;
            return -1;
        }

        internal void Click(int slot, double now)
        {
            if (slot >= 0) Use(slot, now);
        }

        internal void Open(double now)
        {
            anim.ForgetAll("q.");
            slots = Tools ?? new GlassQuickTool[0];
            Ask(now);
            State = GlassQuickState.Open;
            Sel = 0;
            Used = -1;
            Sticky = false;
            armed = false;
            openAt = now;
            lock (gate) { toastTicket++; pressed.Clear(); wheel = 0; }
            anim.Play("q.open", now);
            anim.Play("q.type", now);
            GlassSound.Play("page-open");
        }

        internal void Again(double now)
        {
            if (State == GlassQuickState.Open && Sticky && now - openAt >= 180) Close(now);
        }

        internal void Release(double now)
        {
            if (State != GlassQuickState.Open || Sticky) return;
            if (now - openAt < StickyMs) Sticky = true;
            else LetGo(now);
        }

        private void PickTo(int to, double now)
        {
            to = Math.Max(0, Math.Min(slots.Length - 1, to));
            if (to == Sel) return;
            Sel = to;
            armed = true;
            anim.Play("q.type", now);
        }

        internal void Walk(int to, double now)
        {
            if (State != GlassQuickState.Open || slots.Length == 0) return;
            int before = Sel;
            PickTo(to, now);
            if (Sel != before) GlassSound.Play("ui-tab");
        }

        internal string Why(GlassQuickTool tool)
        {
            try { return tool.Why(); }
            catch (Exception) { return null; }
        }

        private void Ask(double now)
        {
            reasons = new string[slots.Length];
            for (int i = 0; i < slots.Length; i++) reasons[i] = Why(slots[i]);
            reasonsAt = now;
        }

        internal void Use(int slot, double now)
        {
            if (State != GlassQuickState.Open || slots == null || slot < 0 || slot >= slots.Length) return;
            if (slot != Sel) PickTo(slot, now);
            GlassSound.Play("ui-press");
            GlassQuickTool tool = slots[slot];
            string why = Why(tool);
            Used = slot;
            Leave(now);
            toastTool = tool;
            if (why != null) toastLine = "NOT NOW. " + why;
            else if (tool.Run == null) toastLine = tool.Done();
            else if (tool.Slow)
            {
                toastLine = "WORKING ON IT";
                string wanted = tool.Done();
                int ticket;
                lock (gate) ticket = toastTicket;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string result = Safe(tool);
                    lock (gate)
                    {
                        if (ticket != toastTicket) return;
                        toastLine = result ?? wanted;
                    }
                    if (State != GlassQuickState.Toast) Told();
                    Action again = Changed;
                    if (again != null) again();
                });
            }
            else
            {
                string result = Safe(tool);
                toastLine = result ?? tool.Done();
            }
        }

        private bool Told()
        {
            Func<string, bool> announce = Announce;
            GlassQuickTool tool = toastTool;
            if (announce == null || tool == null) return false;
            string line;
            lock (gate) line = toastLine;
            try { return announce(string.IsNullOrEmpty(line) ? tool.Name : tool.Name + " :: " + line); }
            catch (Exception) { return false; }
        }

        private static string Safe(GlassQuickTool tool)
        {
            try { return Brief(tool.Run()); }
            catch (Exception error) { return Brief(error.Message); }
        }

        private static string Brief(string line)
        {
            if (line == null) return null;
            line = line.Replace('\r', ' ').Replace('\n', ' ').Trim().ToUpperInvariant();
            return line.Length > 44 ? line.Substring(0, 43) + "..." : line;
        }

        internal void Close(double now)
        {
            if (State != GlassQuickState.Open) return;
            Used = -1;
            Leave(now);
        }

        private void Leave(double now)
        {
            State = GlassQuickState.Closing;
            anim.Play("q.close", now);
            Action done = Dismissed;
            if (done != null) done();
        }

        internal void Abort()
        {
            State = GlassQuickState.Closed;
            Used = -1;
            lock (gate) { toastTicket++; pressed.Clear(); wheel = 0; }
        }

        private void LetGo(double now)
        {
            if (Prefs.LetGoUses && armed) Use(Sel, now);
            else Close(now);
        }

        internal void Update(double now)
        {
            if (State == GlassQuickState.Open && now - reasonsAt > 500) Ask(now);
            if (State == GlassQuickState.Open) Poll(now);
            if (State == GlassQuickState.Closing)
            {
                float t = anim.Run("q.close", 0, CloseMs, now);
                if (t >= 1 || t < 0)
                {
                    if (Used >= 0 && toastTool != null) StartToast(now);
                    else State = GlassQuickState.Closed;
                }
            }
            else if (State == GlassQuickState.Toast)
            {
                if (now - toastAt > ToastHoldMs + ToastFadeMs) State = GlassQuickState.Closed;
            }
        }

        internal void StartToast(double now)
        {
            if (Told()) { State = GlassQuickState.Closed; return; }
            State = GlassQuickState.Toast;
            toastAt = now;
            anim.Play("q.toast", now);
            GlassSound.Play("notify");
        }

        private void Poll(double now)
        {
            int[] keys;
            int steps;
            lock (gate)
            {
                keys = pressed.ToArray();
                pressed.Clear();
                steps = wheel;
                wheel = 0;
            }
            if (steps != 0) Walk(Sel + steps, now);
            foreach (int vk in keys)
            {
                if (State != GlassQuickState.Open) return;
                if (vk == 0x1B) Close(now);
                else if (vk == 0x26) Walk(Sel - 1, now);
                else if (vk == 0x28) Walk(Sel + 1, now);
                else if (vk == 0x0D) Use(Sel, now);
                else if (vk >= 0x31 && vk <= 0x39) Use(vk - 0x31, now);
                else if (vk >= 0x61 && vk <= 0x69) Use(vk - 0x61, now);
            }
        }

        private static Color A(Color c, float alpha) { return Color.FromArgb((int)Math.Round(Math.Max(0, Math.Min(1, alpha)) * c.A), c.R, c.G, c.B); }

        private static bool Full { get { return GlassMotion.Effective == GlassMotionMode.Full; } }

        private float Prog(string key, float delay, float ms, double now)
        {
            if (GlassMotion.Effective == GlassMotionMode.Off) return 1;
            float t = anim.Run(key, delay, ms, now);
            return t < 0 ? 1 : t;
        }

        private static float Ease(float t) { t = Math.Max(0, Math.Min(1, t)); return 1 - (1 - t) * (1 - t) * (1 - t); }

        private float ListX { get { return Math.Max(70, screenW * .12f); } }
        private float MidY { get { return screenH * .5f; } }
        private float TopY { get { return MidY - slots.Length * Step / 2; } }

        private float RowX(int i)
        {
            float half = Math.Max(1, slots.Length / 2f), t = (i + .5f - slots.Length / 2f) / half;
            return ListX + Curve * t * t;
        }

        private float RowY(int i) { return TopY + i * Step + (Step - RowH) / 2; }

        private PointF ListCentre { get { return new PointF(ListX + RowW / 2, MidY); } }

        private RectangleF InfoBox { get { return new RectangleF(screenW - Math.Max(70, screenW * .08f) - InfoW, MidY - InfoH / 2 - 20, InfoW, InfoH); } }

        private SkiaSharp.SKMatrix ListTurn { get { PointF c = ListCentre; return GlassSkia.Turn(Turn, c.X, c.Y, Depth); } }

        private PointF[] RowShape(int i)
        {
            float bx = RowX(i), by = RowY(i);
            return new[] { new PointF(bx, by), new PointF(bx + RowW - 7, by), new PointF(bx + RowW, by + 7), new PointF(bx + RowW, by + RowH), new PointF(bx + 4, by + RowH), new PointF(bx + 4, by + RowH - 20), new PointF(bx, by + RowH - 24) };
        }

        private bool Flat(PointF point, out PointF flat)
        {
            flat = point;
            SkiaSharp.SKMatrix inverse;
            if (!ListTurn.TryInvert(out inverse)) return false;
            SkiaSharp.SKPoint p = inverse.MapPoint(point.X, point.Y);
            flat = new PointF(p.X, p.Y);
            return true;
        }

        private static bool Within(PointF[] shape, PointF p)
        {
            bool hit = false;
            for (int i = 0, j = shape.Length - 1; i < shape.Length; j = i++)
                if ((shape[i].Y > p.Y) != (shape[j].Y > p.Y) && p.X < (shape[j].X - shape[i].X) * (p.Y - shape[i].Y) / (shape[j].Y - shape[i].Y) + shape[i].X) hit = !hit;
            return hit;
        }

        private static GlassPath Path(PointF[] pts)
        {
            float[] xy = new float[pts.Length * 2];
            for (int i = 0; i < pts.Length; i++) { xy[i * 2] = pts[i].X; xy[i * 2 + 1] = pts[i].Y; }
            return GlassPath.Poly(xy);
        }

        private static PointF[] FrameShape(float x, float y, float size)
        {
            float c = size * .16f, n = size * .1f;
            return new[] { new PointF(x, y), new PointF(x + size - c, y), new PointF(x + size, y + c), new PointF(x + size, y + size), new PointF(x + size * .86f, y + size), new PointF(x + size * .78f, y + size - n), new PointF(x + size * .24f, y + size - n), new PointF(x + size * .16f, y + size), new PointF(x, y + size) };
        }

        private static PointF[] SlabShape(float x, float y, float h)
        {
            return new[] { new PointF(x, y), new PointF(x + 6, y), new PointF(x + 6, y + h), new PointF(x + 2.5f, y + h), new PointF(x, y + h - 3.5f) };
        }

        private static void Glow(GlassCanvas g, GlassPath shape, Color c, float alpha)
        {
            g.PushClip(shape);
            float[] widths = { 44, 28, 16, 8 }, alphas = { .07f, .1f, .15f, .22f };
            for (int k = 0; k < widths.Length; k++) g.Stroke(shape, A(c, alphas[k] * alpha), widths[k]);
            g.Pop();
            float[] outer = { 16, 10, 6, 3.5f }, outerA = { .05f, .1f, .18f, .3f };
            for (int k = 0; k < outer.Length; k++) g.Stroke(shape, A(c, outerA[k] * alpha), outer[k]);
        }

        private float Shown(double now)
        {
            if (State == GlassQuickState.Closing) return 1 - Ease(Prog("q.close", 0, CloseMs, now));
            return Ease(Prog("q.open", 0, OpenMs, now));
        }

        public void Draw(GlassCanvas g, double now)
        {
            Update(now);
            if ((State == GlassQuickState.Open || State == GlassQuickState.Closing) && slots.Length > 0) DrawMenu(g, now);
            else if (State == GlassQuickState.Toast) DrawToast(g, now);
        }

        private void DrawMenu(GlassCanvas g, double now)
        {
            float e = Shown(now);
            RectangleF all = new RectangleF(0, 0, screenW, screenH);
            g.Fill(all, A(Shade, .5f * Math.Min(1, e * 2)));
            g.Fill(all, GlassGradient.Ellipse(new GlassStop(.55f, A(Alarm, 0)), new GlassStop(1, A(Alarm, .18f * Math.Min(1, e * 2)))), all);
            PointF c = ListCentre;
            g.Save();
            GlassSkia skia = g as GlassSkia;
            if (skia != null) skia.Perspective(ListTurn);
            if (Full && e < 1) g.ScaleAt(.72f + .28f * e, .04f + .96f * e, c.X, c.Y);
            g.PushOpacity(Math.Min(1, e * 1.6f));
            DrawTitle(g);
            for (int i = 0; i < slots.Length; i++) DrawRow(g, i, now);
            DrawHint(g);
            g.Pop();
            g.Restore();
            DrawInfo(g, now, e);
            if (Full && e < .98f) DrawStatic(g, 1 - e, now);
        }

        private void DrawStatic(GlassCanvas g, float amount, double now)
        {
            long s = (long)(now / 28);
            for (int i = 0; i < 6; i++)
            {
                float r1 = Noise(s, i * 2.3f), r2 = Noise(s, i + 5), r3 = Noise(s, i * 3 + 1);
                float y = TopY - 40 + r1 * (slots.Length * Step + 80), h = 2 + r2 * 16, shift = (r3 - .5f) * 140 * amount;
                g.Fill(new RectangleF(ListX - 90 + shift, y, RowW + 220, h), A(Color.FromArgb(Fg.R * 4 / 10, Fg.G, Fg.B), .12f * amount));
                g.Fill(new RectangleF(ListX - 90 - shift, y + 2, RowW + 220, Math.Max(1, h - 2)), A(Color.FromArgb(Alarm.R, Alarm.G / 5, Alarm.B / 5), .09f * amount));
            }
        }

        private static float Noise(long s, float k)
        {
            double x = Math.Sin(s * 1.7 + k) * 43758.5;
            return (float)(x - Math.Floor(x));
        }

        private void DrawTitle(GlassCanvas g)
        {
            float top = TopY;
            g.Text("CYBERDECK V 552.322", subFont, A(Alarm, .55f), new RectangleF(ListX, top - 56, RowW, 13), GlassAlign.Left, 1, false);
            g.Text("AVAILABLE QUICKHACKS", titleFont, A(Fg, .4f), new RectangleF(ListX + 1, top - 38, RowW, 26), GlassAlign.Left, 1, false);
            g.Text("AVAILABLE QUICKHACKS", titleFont, A(Fg, .97f), new RectangleF(ListX, top - 38, RowW, 26), GlassAlign.Left, 1, false);
            g.Line(ListX, top - 8, ListX + RowW + Curve, top - 8, A(Fg, .4f), 1);
        }

        private string Scrambled(string text, double now)
        {
            if (!Full) return text;
            float t = Prog("q.type", 0, ScrambleMs, now);
            if (t >= 1) return text;
            char[] chars = text.ToCharArray();
            Random random = new Random((int)(now / 40));
            for (int i = 0; i < chars.Length; i++)
                if (chars[i] != ' ' && random.NextDouble() > t) chars[i] = Glyphs[random.Next(Glyphs.Length)];
            return new string(chars);
        }

        private void DrawRow(GlassCanvas g, int i, double now)
        {
            GlassQuickTool tool = slots[i];
            bool on = i == Sel;
            string why = reasons[i];
            float lit = anim.Value("q.l." + i, on ? 1 : 0, 150, GlassEase.Out, GlassKind.Look, now);
            float dim = why != null ? .45f : 1;
            float gl = .72f + .28f * lit;
            float bx = RowX(i), by = RowY(i);
            GlassPath row = Path(RowShape(i));
            g.PushOpacity(dim);
            g.Fill(row, A(Bg, (.3f + .2f * lit) * .9f));
            if (lit > 0) Glow(g, row, Fg, lit);
            else g.Stroke(row, A(Fg, .22f * gl), 4);
            g.Stroke(row, A(Fg, .72f + .28f * lit), 1.6f + .6f * lit);
            if (lit > 0) g.Stroke(row, A(Core, .75f * lit), .9f);

            float fs = RowH - 8, fx = bx + RowW - fs - 7, fy = by + 4;
            GlassPath frame = Path(FrameShape(fx, fy, fs));
            g.Fill(frame, A(Bg, .4f + .15f * lit));
            g.Stroke(frame, A(Fg, .18f * gl), 3.5f);
            g.Stroke(frame, A(Fg, .7f + .25f * lit), 1.3f);
            float isz = fs - 14;
            GlassIcons.Plain(g, tool.Icon, new RectangleF(fx + (fs - isz) / 2, fy + 5, isz, isz), A(Fg, .78f + .22f * lit));

            float slabX = fx - 15, numRight = slabX - 6;
            g.Text((i + 1).ToString(CultureInfo.InvariantCulture), numFont, A(Fg, .85f + .15f * lit), new RectangleF(numRight - 60, by + RowH / 2 - 15, 60, 28), GlassAlign.Right, 1, false);
            GlassPath slab = Path(SlabShape(slabX, by + RowH / 2 - 11, 22));
            g.Fill(slab, A(Fg, .16f));
            g.Stroke(slab, A(Fg, .7f + .25f * lit), 1.2f);

            float textMax = numRight - 30 - (bx + 22);
            string name = on ? Scrambled(tool.Name, now) : tool.Name;
            g.Text(name, nameFont, A(Color.White, .9f + .1f * lit), new RectangleF(bx + 22, by + 4, textMax, 18), GlassAlign.Left, 1, true);
            string tag = why ?? tool.Tag();
            Color tagInk = why != null ? Alarm : Fg;
            float tw = Math.Min(textMax, g.Measure(tag, tagFont, 1000, 1).Width + 10);
            g.Inset(new RectangleF(bx + 22, by + RowH / 2 + 5, tw, 13), A(tagInk, .85f), .8f);
            g.Text(tag, tagFont, A(tagInk, .85f), new RectangleF(bx + 27, by + RowH / 2 + 6.5f, tw - 6, 10), GlassAlign.Left, 1, true);
            g.Pop();
        }

        private void DrawHint(GlassCanvas g)
        {
            string line = "[ HOLD " + Prefs.KeyName.ToUpperInvariant() + " ] OPEN    [ WHEEL ] PICK    [ 1-" + slots.Length.ToString(CultureInfo.InvariantCulture) + " ] USE NOW    [ LET GO ] " + (Prefs.LetGoUses ? "USE" : "CLOSE") + "    [ ESC ] CLOSE";
            g.Text(line, footFont, A(Alarm, .5f), new RectangleF(ListX, TopY + slots.Length * Step + 18, RowW + 200, 12), GlassAlign.Left, 1, false);
        }

        private void DrawInfo(GlassCanvas g, double now, float shown)
        {
            GlassQuickTool tool = slots[Sel];
            RectangleF box = InfoBox;
            float enter = Ease(Prog("q.open", 60, OpenMs, now));
            float alpha = Math.Min(enter, State == GlassQuickState.Closing ? shown : 1);
            if (alpha <= 0) return;
            float typed = Full ? Prog("q.type", 0, TypeMs, now) : 1;
            g.Save();
            GlassSkia skia = g as GlassSkia;
            if (skia != null) skia.Perspective(GlassSkia.Turn(InfoTurn, box.X + box.Width / 2, box.Y + box.Height / 2, Depth));
            g.Translate(box.X + (1 - enter) * 40, box.Y);
            g.PushOpacity(alpha);
            float w = box.Width, h = box.Height, tabH = 34, tabW = w * .52f;
            GlassPath panel = GlassPath.Poly(0, 0, tabW - 10, 0, tabW, 10, tabW, tabH, w, tabH, w, h - 12, w - 12, h, 0, h);
            g.Fill(panel, Card);
            g.Fill(new RectangleF(0, 0, w, h), GlassGradient.Stripes(0, A(Ember, .05f), 1, 3), new RectangleF(0, 0, w, h));
            g.Stroke(panel, A(Ember, .9f), 1.4f);
            GlassPath second = GlassPath.Poly(tabW + 4, 4, w - 10, 4, w, 14, w, tabH - 4, tabW + 4, tabH - 4);
            g.Fill(second, A(Card, .7f));
            g.Stroke(second, A(Ember, .75f), 1.1f);
            g.Text("DATA", tabFont, Fg, new RectangleF(16, 10, tabW - 30, 16), GlassAlign.Left, 1, false);
            g.Text("HOTKEY", tabFont, Ember, new RectangleF(tabW + 18, 10, 110, 16), GlassAlign.Left, 1, false);
            string key = (Sel + 1).ToString(CultureInfo.InvariantCulture);
            RectangleF badge = new RectangleF(tabW + 18 + g.Measure("HOTKEY", tabFont, 1000, 1).Width + 10, 11, 22, 14);
            g.Fill(GlassPath.CutBottomRight(badge, 4), Fg);
            g.Text(key, badgeFont, Shade, new RectangleF(badge.X, badge.Y + 2, badge.Width, 10), GlassAlign.Center, 1, false);
            g.Line(8, tabH + 8, 8, h - 20, A(Ember, .35f), 1);
            GlassIcons.Plain(g, tool.Icon, new RectangleF(w - 58, tabH + 26, 30, 30), Ember);
            g.PushClip(new RectangleF(20, tabH + 10, (w - 40) * typed, h - tabH - 20));
            float x = 30, y = tabH + 26;
            g.Text("SCAN RESULTS", labelFont, Ember, new RectangleF(x, y, w - 60, 12), GlassAlign.Left, 1, false);
            g.Text(tool.Name, infoName, Gold, new RectangleF(x, y + 16, w - 110, 30), GlassAlign.Left, 1, true);
            string why = reasons[Sel];
            g.Text("STATUS", labelFont, Ember, new RectangleF(x, y + 58, w - 60, 12), GlassAlign.Left, 1, false);
            g.Text(why ?? tool.Tag(), statusFont, why != null ? Ember : Fg, new RectangleF(x, y + 74, w - 60, 24), GlassAlign.Left, 1, true);
            g.Text("WHAT IT DOES", labelFont, Ember, new RectangleF(x, y + 112, w - 60, 12), GlassAlign.Left, 1, false);
            g.Text(tool.What ?? "", whatFont, Fg, new RectangleF(x, y + 128, w - 60, 54), GlassAlign.Left, 3, true);
            g.Pop();
            DrawMaker(g, w, h + 10);
            g.Pop();
            g.Restore();
        }

        private static GlassPath Bend(float cx, float cy, float r, float from, float to)
        {
            double a = from * Math.PI / 180, b = to * Math.PI / 180;
            return new GlassPath().Move(cx + r * (float)Math.Cos(a), cy + r * (float)Math.Sin(a)).Arc(r, r, 0, to - from > 180, true, cx + r * (float)Math.Cos(b), cy + r * (float)Math.Sin(b));
        }

        private void DrawMaker(GlassCanvas g, float w, float y)
        {
            Color ink = A(Ember, .8f);
            float cy = y + 11;
            g.Stroke(GlassPath.Ellipse(new RectangleF(10, cy - 10, 20, 20)), A(Ember, .55f), 1.2f);
            for (int row = -2; row <= 2; row++)
                for (int col = -2; col <= 2; col++)
                {
                    float dx = col * 3.6f + (row % 2 == 0 ? 0 : 1.8f), dy = row * 3.2f;
                    if (dx * dx + dy * dy <= 52) g.Fill(GlassPath.Ellipse(new RectangleF(20 + dx - .9f, cy + dy - .9f, 1.8f, 1.8f)), A(Ember, .55f));
                }
            g.Stroke(Bend(58, cy, 7.5f, -60, 150), ink, 3.2f);
            g.Stroke(Bend(58, cy, 7.5f, 180, 280), ink, 3.2f);
            g.Text("F", markFont, ink, new RectangleF(70, cy - 9, 20, 18), GlassAlign.Left, 1, false);
            float left = g.Measure("KIR", brandFont, 1000, 1).Width, right = g.Measure("SHI", brandFont, 1000, 1).Width, ring = 14;
            float x = w - 12 - left - ring - right - 4;
            g.Text("KIR", brandFont, ink, new RectangleF(x, cy - 9, left + 2, 18), GlassAlign.Left, 1, false);
            float ox = x + left + 2 + ring / 2;
            g.Stroke(GlassPath.Ellipse(new RectangleF(ox - 6, cy - 6, 12, 12)), ink, 2);
            g.Fill(GlassPath.Ellipse(new RectangleF(ox - 1.6f, cy - 1.6f, 3.2f, 3.2f)), ink);
            g.Text("SHI", brandFont, ink, new RectangleF(ox + ring / 2 + 2, cy - 9, right + 2, 18), GlassAlign.Left, 1, false);
            g.Line(x, cy + 10, w - 12, cy + 10, ink, 1.2f);
        }

        private void DrawToast(GlassCanvas g, double now)
        {
            GlassQuickTool tool = toastTool;
            if (tool == null) return;
            float age = (float)(now - toastAt);
            float enter = Ease(Prog("q.toast", 0, 220, now));
            float alpha = enter * (age > ToastHoldMs ? Math.Max(0, 1 - (age - ToastHoldMs) / ToastFadeMs) : 1);
            float bar = Ease(Prog("q.toast", 120, ToastHoldMs - 200, now));
            string line;
            lock (gate) line = toastLine;
            const float w = 400, h = 64;
            float x = screenW - 40 - w + (1 - enter) * 30, y = 32;
            g.Save();
            GlassSkia skia = g as GlassSkia;
            if (skia != null) skia.Perspective(GlassSkia.Turn(InfoTurn, x + w / 2, y + h / 2, Depth));
            g.Translate(x, y);
            g.PushOpacity(alpha);
            GlassPath shape = GlassPath.Poly(0, 0, w - 14, 0, w, 14, w, h, 4, h, 4, h - 20, 0, h - 24);
            g.Fill(shape, A(Bg, .6f));
            Glow(g, shape, Fg, .8f);
            g.Stroke(shape, Fg, 2);
            g.Text(tool.Name, toastName, Color.White, new RectangleF(20, 10, w - 100, 20), GlassAlign.Left, 1, true);
            g.Text(line ?? "", toastLineFont, Fg, new RectangleF(20, 33, w - 100, 14), GlassAlign.Left, 1, true);
            g.Fill(new RectangleF(20, h - 11, w - 100, 2), A(Fg, .22f));
            g.Fill(new RectangleF(20, h - 11, (w - 100) * bar, 2), Fg);
            float fs = 46, fx = w - 12 - fs, fy = (h - fs) / 2;
            GlassPath frame = Path(FrameShape(fx, fy, fs));
            g.Fill(frame, A(Bg, .55f));
            g.Stroke(frame, Fg, 1.3f);
            GlassIcons.Plain(g, tool.Icon, new RectangleF(fx + 9, fy + 6, fs - 18, fs - 18), Fg);
            g.Pop();
            g.Restore();
        }
    }
}
