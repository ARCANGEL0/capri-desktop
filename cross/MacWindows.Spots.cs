using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;

namespace CapriDesktop
{
    internal static partial class MacWindows
    {
        internal sealed class Display
        {
            internal PixelRect Bounds, Work;
            internal bool Primary, Pointed;
        }

        internal sealed class Saved
        {
            internal PixelRect Before, Last;
        }

        private static readonly string[] Spots = { "center", "top_left", "top_right", "bottom_left", "bottom_right" };

        internal static string Target(PixelRect before, List<Display> screens, ToolArguments args, Saved remembered, out PixelRect to)
        {
            to = before;
            string action = args.Action;
            if (action == "restore")
            {
                if (remembered != null) to = remembered.Before;
                return null;
            }
            int on = Under(before, screens), at = on;
            if (!string.IsNullOrWhiteSpace(args.Screen) || action == "move_to_screen") at = Pick(screens, on, args.Screen);
            if (at < 0) return "I couldn't find that screen.";
            if (action == "move_to_screen" && screens.Count < 2) return "There's only one screen.";
            PixelRect work = screens[at].Work;
            PixelRect from = at == on ? before : Carried(before, screens[on].Work, work);
            if (action == "maximize") to = work;
            else if (action.StartsWith("snap_", StringComparison.Ordinal))
            {
                int halfWide = work.Width / 2, halfHigh = work.Height / 2;
                string side = action.Substring(5);
                to = side == "left" ? new PixelRect(work.X, work.Y, halfWide, work.Height) : side == "right" ? new PixelRect(work.X + halfWide, work.Y, work.Width - halfWide, work.Height) :
                    side == "top" ? new PixelRect(work.X, work.Y, work.Width, halfHigh) : new PixelRect(work.X, work.Y + halfHigh, work.Width, work.Height - halfHigh);
            }
            else if (action == "move_to_screen") to = from;
            else if (action == "move")
            {
                int width = Math.Min(from.Width, work.Width), height = Math.Min(from.Height, work.Height);
                string spot = (args.Position ?? "").Trim().ToLowerInvariant().Replace(' ', '_').Replace("centre", "center");
                int x = from.X, y = from.Y;
                if (Array.IndexOf(Spots, spot) >= 0)
                {
                    x = spot.EndsWith("left", StringComparison.Ordinal) ? work.X : spot.EndsWith("right", StringComparison.Ordinal) ? work.Right - width : work.X + (work.Width - width) / 2;
                    y = spot.StartsWith("top", StringComparison.Ordinal) ? work.Y : spot.StartsWith("bottom", StringComparison.Ordinal) ? work.Bottom - height : work.Y + (work.Height - height) / 2;
                }
                else if (!string.IsNullOrWhiteSpace(args.Left) || !string.IsNullOrWhiteSpace(args.Top))
                {
                    int? left = Measure(args.Left, from.X - work.X, work.Width, true), top = Measure(args.Top, from.Y - work.Y, work.Height, true);
                    if (!left.HasValue || !top.HasValue) return "Use pixels, a percent, or a change like +100 for left and top.";
                    x = work.X + left.Value; y = work.Y + top.Value;
                }
                else if (at == on) return "Give a spot like center, a screen, or left and top.";
                to = Inside(new PixelRect(x, y, width, height), work);
            }
            else if (action == "resize")
            {
                int? w = Measure(args.Width, from.Width, work.Width, false), h = Measure(args.Height, from.Height, work.Height, false);
                if (!w.HasValue || !h.HasValue) return "Use pixels, a percent, or a change like +20% for width and height.";
                int width = Math.Min(work.Width, Math.Max(160, w.Value)), height = Math.Min(work.Height, Math.Max(160, h.Value));
                to = Inside(new PixelRect(from.X + from.Width / 2 - width / 2, from.Y + from.Height / 2 - height / 2, width, height), work);
            }
            return null;
        }

        private static int? Measure(string said, int now, int whole, bool place)
        {
            string text = Regex.Replace((said ?? "").Trim().ToLowerInvariant(), @"\s+|px$|pixels?$", "");
            if (text.Length == 0) return now;
            Match found = Regex.Match(text, @"^(?<sign>[+-])?(?<n>\d{1,5}(?:\.\d+)?)(?<percent>%)?$");
            if (!found.Success) return null;
            double n = double.Parse(found.Groups["n"].Value, CultureInfo.InvariantCulture);
            string sign = found.Groups["sign"].Value;
            double amount = found.Groups["percent"].Success ? (sign.Length > 0 && !place ? now : whole) * n / 100 : n;
            return (int)Math.Round(sign == "+" ? now + amount : sign == "-" ? now - amount : amount);
        }

        private static PixelRect Inside(PixelRect bounds, PixelRect work)
        {
            return new PixelRect(Math.Max(work.X, Math.Min(bounds.X, work.Right - bounds.Width)), Math.Max(work.Y, Math.Min(bounds.Y, work.Bottom - bounds.Height)), bounds.Width, bounds.Height);
        }

        private static PixelRect Carried(PixelRect bounds, PixelRect a, PixelRect b)
        {
            bool filling = (Math.Abs(bounds.Width - a.Width) <= 8 || Math.Abs(bounds.Width - a.Width / 2) <= 8) && (Math.Abs(bounds.Height - a.Height) <= 8 || Math.Abs(bounds.Height - a.Height / 2) <= 8) &&
                (Math.Abs(bounds.X - a.X) <= 8 || Math.Abs(bounds.Right - a.Right) <= 8) && (Math.Abs(bounds.Y - a.Y) <= 8 || Math.Abs(bounds.Bottom - a.Bottom) <= 8);
            if (filling)
            {
                int x = b.X + (int)Math.Round((bounds.X - a.X) * (double)b.Width / a.Width), y = b.Y + (int)Math.Round((bounds.Y - a.Y) * (double)b.Height / a.Height);
                int right = b.X + (int)Math.Round((bounds.Right - a.X) * (double)b.Width / a.Width), bottom = b.Y + (int)Math.Round((bounds.Bottom - a.Y) * (double)b.Height / a.Height);
                return new PixelRect(x, y, right - x, bottom - y);
            }
            int width = Math.Min(bounds.Width, b.Width), height = Math.Min(bounds.Height, b.Height);
            double across = a.Width > bounds.Width ? (bounds.X - a.X) / (double)(a.Width - bounds.Width) : 0.5, down = a.Height > bounds.Height ? (bounds.Y - a.Y) / (double)(a.Height - bounds.Height) : 0.5;
            return new PixelRect(b.X + (int)Math.Round((b.Width - width) * Math.Clamp(across, 0, 1)), b.Y + (int)Math.Round((b.Height - height) * Math.Clamp(down, 0, 1)), width, height);
        }

        private static int Under(PixelRect bounds, List<Display> screens)
        {
            int best = 0;
            long most = -1;
            double nearest = double.MaxValue;
            for (int i = 0; i < screens.Count; i++)
            {
                PixelRect screen = screens[i].Bounds;
                long area = (long)Math.Max(0, Math.Min(bounds.Right, screen.Right) - Math.Max(bounds.X, screen.X)) * Math.Max(0, Math.Min(bounds.Bottom, screen.Bottom) - Math.Max(bounds.Y, screen.Y));
                double dx = bounds.X + bounds.Width / 2.0 - (screen.X + screen.Width / 2.0), dy = bounds.Y + bounds.Height / 2.0 - (screen.Y + screen.Height / 2.0);
                double distance = dx * dx + dy * dy;
                if (area > most || area == most && distance < nearest) { best = i; most = area; nearest = distance; }
            }
            return best;
        }

        private static int Pick(List<Display> screens, int current, string which)
        {
            string said = Regex.Replace(Regex.Replace((which ?? "").Trim().ToLowerInvariant(), @"\b(?:the|my|your|ur|monitor|screen|display)\b", " "), @"\s+", " ").Trim();
            if (Regex.IsMatch(said, @"^(portrait|vertical|tall|upright|rotated|landscape|horizontal|wide|widescreen)(?: one)?$"))
            {
                bool tall = Regex.IsMatch(said, @"^(portrait|vertical|tall|upright|rotated)");
                int found = -1;
                for (int i = 0; i < screens.Count; i++) if ((screens[i].Bounds.Height > screens[i].Bounds.Width) == tall && (found < 0 || found == current)) found = i;
                return found;
            }
            if (said.Length > 0 && !Regex.IsMatch(said, @"^(next|other|another|previous|back|last|here|this|mouse|cursor|pointer|main|primary|left|right|top|upper|up|above|bottom|lower|down|below|first|1st|one|second|2nd|two|third|3rd|three|fourth|4th|four|[1-9])$")) return -1;
            int[] x = new int[screens.Count], y = new int[screens.Count];
            int primary = 0, pointed = current;
            for (int i = 0; i < screens.Count; i++)
            {
                PixelRect bounds = screens[i].Bounds;
                x[i] = bounds.X + bounds.Width / 2; y[i] = bounds.Y + bounds.Height / 2;
                if (screens[i].Primary) primary = i;
                if (screens[i].Pointed) pointed = i;
            }
            return Hands.PickScreen(x, y, null, primary, current, pointed, said);
        }
    }
}
