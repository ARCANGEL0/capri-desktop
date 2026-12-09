using System;
using Avalonia;
using Avalonia.Media;

namespace CapriDesktop
{
    internal static class FaceBand
    {
        internal const double Wide = 420;
        internal const double High = 200;
        private const double Top = 88;

        private static readonly Color Deep = Color.FromRgb(16, 142, 66);
        private static readonly Color Leaf = Color.FromRgb(25, 185, 84);
        private static readonly Color Bright = Color.FromRgb(31, 204, 94);
        private static readonly Color Coal = Color.FromRgb(6, 8, 8);
        private static readonly Color Navy = Color.FromRgb(26, 66, 110);
        private static readonly Color White = Color.FromRgb(250, 252, 255);
        private static readonly Color Pink = Color.FromRgb(248, 0, 80);
        private static readonly Color Purple = Color.FromRgb(120, 56, 248);

        private static readonly Point[] Band = Shift(new[]
        {
            new Point(3, 110), new Point(12, 104), new Point(48, 104), new Point(96, 101), new Point(156, 99), new Point(204, 98),
            new Point(252, 99), new Point(300, 101), new Point(348, 103), new Point(390, 105), new Point(398, 101), new Point(403, 94),
            new Point(408, 90), new Point(411, 97), new Point(416, 93), new Point(417, 102), new Point(413, 110), new Point(405, 140),
            new Point(395, 180), new Point(385, 220), new Point(375, 262), new Point(370, 280), new Point(362, 286), new Point(348, 281),
            new Point(324, 278), new Point(300, 275), new Point(288, 272), new Point(276, 263), new Point(264, 257), new Point(228, 255),
            new Point(192, 255), new Point(156, 257), new Point(120, 260), new Point(84, 264), new Point(60, 269), new Point(48, 273),
            new Point(44, 274), new Point(41, 262), new Point(36, 241), new Point(24, 194), new Point(12, 147)
        });

        private static readonly Point[] LeftLid = Shift(new[]
        {
            new Point(34, 145), new Point(90, 145), new Point(110, 148), new Point(122, 153), new Point(130, 158), new Point(136, 152),
            new Point(150, 142), new Point(170, 129), new Point(166, 141), new Point(158, 157), new Point(158, 172), new Point(162, 190),
            new Point(164, 208), new Point(166, 236), new Point(122, 236), new Point(100, 231), new Point(82, 225), new Point(60, 221),
            new Point(52, 224), new Point(41, 236), new Point(46, 220), new Point(52, 210), new Point(48, 196), new Point(42, 182),
            new Point(36, 166)
        });

        private static readonly Point[] RightLid = Shift(new[]
        {
            new Point(246, 157), new Point(262, 164), new Point(278, 172), new Point(292, 174), new Point(304, 169), new Point(314, 166),
            new Point(383, 166), new Point(380, 180), new Point(376, 192), new Point(370, 204), new Point(362, 214), new Point(364, 222),
            new Point(370, 230), new Point(373, 236), new Point(364, 228), new Point(352, 224), new Point(336, 227), new Point(322, 233),
            new Point(296, 236), new Point(252, 236), new Point(254, 222), new Point(258, 208), new Point(262, 198), new Point(268, 190),
            new Point(260, 180), new Point(252, 170)
        });

        private static readonly Point LeftEye = new Point(106, 190.7 - Top);
        private static readonly Point RightEye = new Point(310, 202.3 - Top);

        private static Point[] Shift(Point[] points)
        {
            Point[] moved = new Point[points.Length];
            for (int i = 0; i < points.Length; i++) moved[i] = new Point(points[i].X, points[i].Y - Top);
            return moved;
        }

        internal static void Draw(DrawingContext context, Point centre, double width, double glitch, double alpha, double open, int frame)
        {
            if (alpha <= 0 || width <= 1) return;
            double k = width / Wide;
            Matrix place = Matrix.CreateTranslation(-Wide / 2, -High / 2) * Matrix.CreateScale(k, k) * Matrix.CreateTranslation(centre.X, centre.Y);
            using (context.PushOpacity(Math.Min(1, alpha)))
            using (context.PushTransform(place))
            {
                if (glitch <= 0.01) { Face(context, open); return; }
                using (context.PushOpacity(0.55))
                {
                    using (context.PushTransform(Matrix.CreateTranslation(-6 - 26 * glitch, 0))) context.DrawGeometry(new SolidColorBrush(Pink), null, Polygon(Band));
                    using (context.PushTransform(Matrix.CreateTranslation(6 + 26 * glitch, 0))) context.DrawGeometry(new SolidColorBrush(Purple), null, Polygon(Band));
                }
                const int slices = 7;
                for (int i = 0; i < slices; i++)
                {
                    if (Hash(i, frame * 0.7) < glitch * 0.4) continue;
                    double top = High * i / slices, bottom = High * (i + 1) / slices;
                    double dx = (Hash(i, frame + 3) - 0.5) * 2 * glitch * 110;
                    using (context.PushClip(new Rect(-200, top, Wide + 400, bottom - top)))
                    using (context.PushTransform(Matrix.CreateTranslation(dx, 0)))
                        Face(context, open);
                }
            }
        }

        private static void Face(DrawingContext context, double open)
        {
            LinearGradientBrush skin = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Deep, 0), new GradientStop(Leaf, 0.4), new GradientStop(Bright, 1) }
            };
            context.DrawGeometry(skin, null, Polygon(Band));
            Eye(context, LeftLid, LeftEye, 33.8, 33.8, 19, 9.7, open);
            Eye(context, RightLid, RightEye, 32, 26.3, 17, 9.6, open);
        }

        private static void Eye(DrawingContext context, Point[] lid, Point centre, double ringX, double ringY, double iris, double pupil, double open)
        {
            Geometry shape = Polygon(lid);
            context.DrawGeometry(new SolidColorBrush(Coal), null, shape);
            if (open <= 0.02) return;
            context.DrawEllipse(null, new Pen(new SolidColorBrush(Leaf), 5), centre, ringX, ringY);
            context.DrawEllipse(new SolidColorBrush(Navy), null, centre, iris, iris);
            context.DrawEllipse(new SolidColorBrush(White), null, centre, pupil, pupil);
            if (open >= 1) return;
            Rect bounds = shape.Bounds;
            using (context.PushGeometryClip(shape))
                context.FillRectangle(new SolidColorBrush(Coal), new Rect(bounds.X - 2, bounds.Y - 2, bounds.Width + 4, (bounds.Height + 4) * (1 - open)));
        }

        private static Geometry Polygon(Point[] points)
        {
            StreamGeometry geometry = new StreamGeometry();
            using (StreamGeometryContext shape = geometry.Open())
            {
                shape.SetFillRule(FillRule.NonZero);
                shape.BeginFigure(points[0], true);
                for (int i = 1; i < points.Length; i++) shape.LineTo(points[i]);
                shape.EndFigure(true);
            }
            return geometry;
        }

        private static double Hash(double i, double salt)
        {
            double v = Math.Sin(i * 127.1 + salt * 311.7) * 43758.5453;
            return v - Math.Floor(v);
        }
    }
}
