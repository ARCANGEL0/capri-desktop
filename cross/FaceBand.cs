using System;
using Avalonia;
using Avalonia.Media;

namespace CapriDesktop
{
    internal static class FaceBand
    {
        internal const double Wide = 420;
        internal const double High = 190;

        private static readonly Color Lime = Color.FromRgb(0, 248, 104);
        private static readonly Color Shade = Color.FromRgb(6, 170, 76);
        private static readonly Color Coal = Color.FromRgb(8, 8, 12);
        private static readonly Color Iris = Color.FromRgb(34, 96, 186);
        private static readonly Color White = Color.FromRgb(250, 252, 255);
        private static readonly Color Pink = Color.FromRgb(248, 0, 80);
        private static readonly Color Purple = Color.FromRgb(120, 56, 248);

        private static readonly Point[] Band =
        {
            new Point(2, 12), new Point(120, 9), new Point(203, 4), new Point(213, 4), new Point(240, 8), new Point(330, 8),
            new Point(400, 7), new Point(408, 1), new Point(417, 0), new Point(414, 12), new Point(392, 100), new Point(375, 164),
            new Point(371, 180), new Point(370, 190), new Point(353, 190), new Point(299, 182), new Point(277, 174), new Point(266, 166),
            new Point(264, 160), new Point(208, 163), new Point(152, 160), new Point(150, 166), new Point(112, 170), new Point(74, 173),
            new Point(58, 171), new Point(43, 174), new Point(41, 164), new Point(22, 90)
        };

        private static readonly Point[] Fold = { new Point(2, 12), new Point(40, 10), new Point(44, 70), new Point(30, 86), new Point(20, 80) };

        private static readonly Point[] LeftLid =
        {
            new Point(33, 53), new Point(112, 53), new Point(128, 57), new Point(146, 51), new Point(169, 36), new Point(160, 56),
            new Point(149, 74), new Point(154, 92), new Point(160, 112), new Point(166, 141), new Point(114, 141), new Point(90, 134),
            new Point(78, 124), new Point(62, 124), new Point(46, 140), new Point(50, 126), new Point(56, 114), new Point(46, 100),
            new Point(40, 84), new Point(35, 68)
        };

        private static readonly Point[] RightLid =
        {
            new Point(249, 67), new Point(258, 70), new Point(280, 78), new Point(300, 76), new Point(312, 73), new Point(384, 72),
            new Point(380, 86), new Point(376, 98), new Point(368, 112), new Point(362, 122), new Point(369, 136), new Point(330, 138),
            new Point(308, 141), new Point(251, 141), new Point(254, 128), new Point(256, 118), new Point(260, 106), new Point(266, 98),
            new Point(270, 92), new Point(262, 84), new Point(254, 76)
        };

        private static readonly Point LeftEye = new Point(106, 97);
        private static readonly Point RightEye = new Point(310, 108);

        internal static void Draw(DrawingContext context, Point centre, double width, double tilt, double squash, double glitch, double alpha, double openLeft, double openRight, Point look, int frame)
        {
            if (alpha <= 0 || width <= 1) return;
            double k = width / Wide;
            Matrix place = Matrix.CreateTranslation(-Wide / 2, -High / 2) * Matrix.CreateScale(k * (1 + squash), k * (1 - squash))
                * Matrix.CreateRotation(tilt * Math.PI / 180) * Matrix.CreateTranslation(centre.X, centre.Y);
            using (context.PushOpacity(Math.Min(1, alpha)))
            using (context.PushTransform(place))
            {
                if (glitch <= 0.01) { Face(context, openLeft, openRight, look); return; }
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
                        Face(context, openLeft, openRight, look);
                }
            }
        }

        private static void Face(DrawingContext context, double openLeft, double openRight, Point look)
        {
            context.DrawGeometry(new SolidColorBrush(Lime), null, Polygon(Band));
            context.DrawGeometry(new SolidColorBrush(Shade), null, Polygon(Fold));
            Eye(context, LeftLid, LeftEye, 33, 19, 10, openLeft, look);
            Eye(context, RightLid, RightEye, 29, 18, 9, openRight, look);
        }

        private static void Eye(DrawingContext context, Point[] lid, Point centre, double ring, double iris, double pupil, double open, Point look)
        {
            double squeeze = Math.Max(0.07, Math.Min(1, open));
            using (context.PushTransform(Matrix.CreateTranslation(0, -centre.Y) * Matrix.CreateScale(1, squeeze) * Matrix.CreateTranslation(0, centre.Y)))
            {
                context.DrawGeometry(new SolidColorBrush(Coal), null, Polygon(lid));
                if (open < 0.3) return;
                context.DrawEllipse(null, new Pen(new SolidColorBrush(Lime), 6), centre, ring, ring);
                Point at = new Point(centre.X + look.X * (ring - iris - 3), centre.Y + look.Y * (ring - iris - 3));
                context.DrawEllipse(new SolidColorBrush(Iris), null, at, iris, iris);
                context.DrawEllipse(new SolidColorBrush(White), null, new Point(at.X - iris * 0.1, at.Y - iris * 0.12), pupil, pupil);
            }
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

        private static double Hash(double i, double salt)
        {
            double v = Math.Sin(i * 127.1 + salt * 311.7) * 43758.5453;
            return v - Math.Floor(v);
        }
    }
}
