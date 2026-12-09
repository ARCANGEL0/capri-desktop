using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed partial class HoloCallCanvas
    {
        private const double LiveZoom = 1.12, Rig = 281, RigScale = 2, FlirtLength = 1.9, Connect = 1.25;
        private static readonly string[] RigParts = { "base", "mouth-mid", "mouth-open", "iris-left", "iris-right" };
        private static readonly Dictionary<string, Bitmap> rig = new Dictionary<string, Bitmap>();
        private static readonly Point MouthAt = new Point(104, 131), Pivot = new Point(140, 238);
        private static readonly RigEye[] Eyes =
        {
            new RigEye(new Rect(59, 94, 45, 51), new Point(66, 97), new Rect(69, 100, 31, 37), "iris-left"),
            new RigEye(new Rect(160, 55, 54, 59), new Point(165, 63), new Rect(168, 66, 36, 37), "iris-right"),
        };
        private static readonly Color Lash = Color.FromRgb(6, 241, 104), Hollow = Color.FromRgb(7, 4, 19);
        private static Task rigLoading;

        private sealed record RigEye(Rect Socket, Point IrisAt, Rect Iris, string Sprite);

        private RenderTargetBitmap puppet;
        private readonly double[] lids = new double[2];
        private double rigLast = -1, gazeX, gazeY, gazeToX, gazeToY, nextGaze = -1, tilt, tiltTo, nextTilt = -1;
        private double liveFrom = -1, blinkAt = -1, blinkLength, nextBlink = -1, flirtAt = -1, nextFlirt = -1, nextMouth = -1, nextPause = -1;
        private int winkEye;
        private bool wasSpeaking, wasThinking, rigHooked;
        private string mouth;

        internal static void LoadLive()
        {
            if (rigLoading != null) return;
            rigLoading = Task.Run(() =>
            {
                var decoded = new Dictionary<string, Bitmap>();
                foreach (string part in RigParts)
                {
                    using Stream stream = typeof(HoloCallCanvas).Assembly.GetManifestResourceStream("Capri.Holocall.Live." + part + ".png");
                    if (stream == null) return;
                    decoded[part] = new Bitmap(stream);
                }
                Dispatcher.UIThread.Post(() => { foreach (var part in decoded) rig[part.Key] = part.Value; });
            });
        }

        private bool LiveFace(out Bitmap face, out Bitmap previous, out double fade)
        {
            face = puppet;
            previous = null;
            fade = 1;
            return puppet != null;
        }

        private static double Approach(double value, double target, double rate, double dt) => value + (target - value) * (1 - Math.Exp(-rate * dt));

        private void Live(double now)
        {
            double dt = rigLast < 0 ? 0 : Math.Clamp(now - rigLast, 0, 0.1);
            rigLast = now;
            if (rig.Count < RigParts.Length) return;
            if (!rigHooked)
            {
                rigHooked = true;
                DetachedFromVisualTree += (_, _) => { puppet?.Dispose(); puppet = null; };
            }
            bool talking = View.Speaking, pondering = View.Thinking && !talking;
            if (nextFlirt < 0) { nextFlirt = now + Between(6, 15); nextBlink = now + Between(1.2, 3); }
            if (wasSpeaking && !talking && !pondering && chance.NextDouble() < 0.55) nextFlirt = Math.Min(nextFlirt, now + Between(0.4, 1.1));
            if (pondering && !wasThinking) nextGaze = now;
            if (!pondering && wasThinking) nextGaze = now + Between(0.1, 0.4);
            wasSpeaking = talking;
            wasThinking = pondering;

            if (flirtAt < 0 && introDone && !talking && !pondering && now >= nextFlirt) { flirtAt = now; winkEye = chance.Next(2); }
            if (flirtAt >= 0 && (talking || pondering || now - flirtAt > FlirtLength)) { flirtAt = -1; nextFlirt = now + Between(6, 15); }
            double flirt = flirtAt < 0 ? -1 : now - flirtAt;

            if (now >= nextGaze)
            {
                if (pondering)
                {
                    bool up = chance.NextDouble() < 0.35;
                    gazeToX = up ? Between(-1.5, 0.5) : Between(-6, -4.5);
                    gazeToY = up ? Between(-5, -4) : Between(-4, -2.5);
                    nextGaze = now + Between(1.4, 3.2);
                }
                else
                {
                    bool settle = chance.NextDouble() < 0.6;
                    gazeToX = settle ? 0 : Between(-2, 2);
                    gazeToY = settle ? 0 : Between(-1.2, 1);
                    nextGaze = now + Between(0.7, 2.8);
                }
            }
            if (flirt >= 0) { gazeToX = 0; gazeToY = 0; }
            double saccade = pondering ? 9 : 22;
            gazeX = Approach(gazeX, gazeToX, saccade, dt);
            gazeY = Approach(gazeY, gazeToY, saccade, dt);

            if (now >= nextTilt) { tiltTo = Between(-0.7, 0.7); nextTilt = now + Between(2, 5); }
            double lean = pondering ? -1.8 : flirt >= 0 && flirt < FlirtLength - 0.45 ? 2.4 : talking ? tiltTo * 1.3 : tiltTo;
            tilt = Approach(tilt, lean, pondering || flirt >= 0 ? 4 : 2.2, dt);

            if (now >= nextBlink && blinkAt < 0 && flirt < 0)
            {
                blinkAt = now;
                blinkLength = Between(0.13, 0.19) * (pondering ? 1.7 : 1);
                nextBlink = chance.NextDouble() < 0.14 ? now + blinkLength + Between(0.08, 0.16) : now + (pondering ? Between(3.5, 7) : Between(2, 5.5));
            }
            double blink = 0;
            if (blinkAt >= 0)
            {
                double p = (now - blinkAt) / blinkLength;
                if (p >= 1) blinkAt = -1;
                else blink = p < 0.4 ? Ease(p / 0.4) : 1 - Ease((p - 0.4) / 0.6);
            }
            double wink = flirt < 0 ? 0 : flirt < 0.3 ? 0 : flirt < 0.42 ? Ease((flirt - 0.3) / 0.12) : flirt < 0.85 ? 1 : flirt < 1.05 ? 1 - Ease((flirt - 0.85) / 0.2) : 0;
            for (int i = 0; i < lids.Length; i++) lids[i] = Math.Max(blink, i == winkEye ? wink : 0);
            double since = liveFrom < 0 ? 0 : now - liveFrom;
            if (since < Connect)
            {
                double shut = since < 0.95 ? 1 : 1 - Ease((since - 0.95) / (Connect - 0.95));
                for (int i = 0; i < lids.Length; i++) lids[i] = Math.Max(lids[i], shut);
            }
            if (!introDone && since >= Connect + 0.35) FinishIntro();

            if (talking && View.Mouth >= 0) mouth = View.Mouth >= 3 ? "mouth-open" : View.Mouth >= 1 ? "mouth-mid" : null;
            else if (talking)
            {
                if (now >= nextMouth)
                {
                    if (nextPause < 0) nextPause = now + Between(0.8, 2.4);
                    if (now >= nextPause) { mouth = null; nextMouth = now + Between(0.12, 0.34); nextPause = now + Between(0.9, 2.6); }
                    else
                    {
                        double pick = chance.NextDouble();
                        string shape = pick < 0.42 ? "mouth-open" : pick < 0.8 ? "mouth-mid" : null;
                        mouth = shape == mouth ? (mouth == "mouth-open" ? "mouth-mid" : "mouth-open") : shape;
                        nextMouth = now + Between(0.07, 0.14);
                    }
                }
            }
            else
            {
                nextPause = -1;
                mouth = flirt >= 0.18 && flirt < 0.95 ? "mouth-mid" : null;
            }
            Compose();
        }

        private void DrawPuppetIntro(DrawingContext context)
        {
            if (liveFrom < 0) liveFrom = Time;
            double t = Time - liveFrom;
            if (t >= Connect) { DrawLiveFace(context, 1); return; }
            context.FillRectangle(new SolidColorBrush(Color.FromArgb(235, Hollow.R, Hollow.G, Hollow.B)), Frame);
            double wipe = Ease(t / 0.55), glitch = 1 - Math.Clamp(t / 0.9, 0, 1), edge = Frame.Top + Frame.Height * wipe;
            using (context.PushClip(new Rect(Frame.Left, Frame.Top, Frame.Width, Math.Max(0, edge - Frame.Top))))
            {
                if (glitch <= 0) DrawLiveFace(context, 1);
                else
                {
                    var slip = new Random((int)(t * 30));
                    for (double y = Frame.Top; y < Frame.Bottom;)
                    {
                        double band = 6 + slip.Next(22), shift = (slip.NextDouble() * 2 - 1) * 14 * glitch;
                        using (context.PushClip(new Rect(Frame.Left, y, Frame.Width, band)))
                        using (context.PushTransform(Matrix.CreateTranslation(shift, 0)))
                            DrawLiveFace(context, 0.55 + 0.45 * (1 - glitch));
                        y += band;
                    }
                }
            }
            if (wipe >= 1) return;
            context.FillRectangle(new SolidColorBrush(Color.FromArgb(60, Lash.R, Lash.G, Lash.B)), new Rect(Frame.Left, edge - 8, Frame.Width, 8));
            context.FillRectangle(new SolidColorBrush(Color.FromArgb(210, Lash.R, Lash.G, Lash.B)), new Rect(Frame.Left, edge - 1.5, Frame.Width, 3));
        }

        private void Compose()
        {
            int side = (int)(Rig * RigScale);
            puppet ??= new RenderTargetBitmap(new PixelSize(side, side), new Vector(96, 96));
            Bitmap face = rig["base"];
            using DrawingContext context = puppet.CreateDrawingContext();
            context.DrawRectangle(new SolidColorBrush(Hollow), null, new Rect(0, 0, side, side));
            Matrix turn = Matrix.CreateTranslation(-Pivot.X, -Pivot.Y) * Matrix.CreateRotation(tilt * Math.PI / 180) * Matrix.CreateTranslation(Pivot.X, Pivot.Y) * Matrix.CreateScale(RigScale, RigScale);
            using (context.PushTransform(turn))
            {
                context.DrawImage(face, new Rect(face.Size), new Rect(0, 0, Rig, Rig));
                if (mouth != null && rig.TryGetValue(mouth, out Bitmap lips)) context.DrawImage(lips, new Rect(lips.Size), new Rect(MouthAt, lips.Size));
                for (int i = 0; i < Eyes.Length; i++) DrawEye(context, Eyes[i], lids[i]);
            }
        }

        private void DrawEye(DrawingContext context, RigEye eye, double shut)
        {
            if (!rig.TryGetValue(eye.Sprite, out Bitmap iris)) return;
            Rect socket = eye.Socket;
            using (context.PushGeometryClip(new EllipseGeometry(socket.Deflate(1.5))))
            {
                Rect under = eye.Iris.Inflate(2);
                context.DrawEllipse(new SolidColorBrush(Hollow), null, under.Center, under.Width / 2, under.Height / 2);
                context.DrawImage(iris, new Rect(iris.Size), new Rect(new Point(eye.IrisAt.X + gazeX, eye.IrisAt.Y + gazeY), iris.Size));
                if (shut <= 0.01) return;
                double left = socket.Left, right = socket.Right, top = socket.Top, bottom = socket.Bottom, tall = socket.Height;
                double meet = top + tall * 0.62, upper = top + (meet - top) * shut, lower = bottom - (bottom - meet) * shut, arch = tall * (0.12 - 0.2 * shut * shut);
                const int Steps = 24;
                var edge = new Point[Steps + 1];
                var rim = new Point[Steps + 1];
                for (int i = 0; i <= Steps; i++)
                {
                    double x = left + (right - left) * i / Steps, u = (x - socket.Center.X) / (socket.Width / 2), bow = 1 - u * u;
                    edge[i] = new Point(x, upper - arch * bow);
                    rim[i] = new Point(x, lower - tall * 0.04 * shut * bow);
                }
                var ink = new SolidColorBrush(Hollow);
                context.DrawGeometry(ink, null, Lid(new Point(left - 4, top - 4), new Point(right + 4, top - 4), edge));
                context.DrawGeometry(ink, null, Lid(new Point(left - 4, bottom + 4), new Point(right + 4, bottom + 4), rim));
                var line = new StreamGeometry();
                using (StreamGeometryContext path = line.Open())
                {
                    path.BeginFigure(edge[0], false);
                    for (int i = 1; i <= Steps; i++) path.LineTo(edge[i]);
                    path.EndFigure(false);
                }
                context.DrawGeometry(null, new Pen(Ink(Lash, Math.Min(1, shut * 3)), 3, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
            }
        }

        private static Geometry Lid(Point start, Point turn, Point[] edge)
        {
            var geometry = new StreamGeometry();
            using (StreamGeometryContext path = geometry.Open())
            {
                path.BeginFigure(start, true);
                path.LineTo(turn);
                for (int i = edge.Length - 1; i >= 0; i--) path.LineTo(edge[i]);
                path.EndFigure(true);
            }
            return geometry;
        }
    }
}
