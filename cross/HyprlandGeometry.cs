using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;

namespace CapriDesktop
{
    internal sealed record HyprlandOutput(int Id, string Name, Rect Logical, int PixelWidth, int PixelHeight,
        double Scale, int Transform, int Workspace, int SpecialWorkspace, bool Focused, Rect WorkingArea);

    internal sealed record HyprlandWindow(long Address, int Pid, string AppId, string Title, Rect Logical,
        int Monitor, int Workspace, string WorkspaceName, bool Hidden, bool Pinned, bool Floating,
        int Fullscreen, int FocusOrder, int GroupSize, bool? XWayland = null)
    {
        internal string Selector => "address:0x" + Address.ToString("x", CultureInfo.InvariantCulture);
    }

    internal sealed record HyprlandSnapshot(string SessionId, string LayoutId, HyprlandOutput[] Outputs,
        HyprlandWindow[] Windows, Point Pointer, long ActiveAddress, bool Locked, long CapturedAt, long ObservationEpoch = 0)
    {
        internal bool Visible(HyprlandWindow window)
        {
            HyprlandOutput output = Array.Find(Outputs, m => m.Id == window.Monitor);
            return !Locked && output != null && !window.Hidden && (window.Pinned ||
                (output.SpecialWorkspace != 0 ? window.Workspace == output.SpecialWorkspace : window.Workspace == output.Workspace));
        }
    }

    internal static class HyprlandJson
    {
        internal static long Address(string address)
        {
            if (address == "0x0" || address == "0") return 0;
            if (address == null || !address.StartsWith("0x", StringComparison.Ordinal) || address.Length > 18 ||
                !long.TryParse(address.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long value) || value <= 0)
                throw new FormatException("Hyprland returned an invalid window address.");
            return value;
        }

        internal static string String(JsonElement row, string key, string fallback = "") => row.TryGetProperty(key, out JsonElement v) ? v.GetString() ?? fallback : fallback;
        internal static int Int(JsonElement row, string key, int fallback = 0) => row.TryGetProperty(key, out JsonElement v) ? v.GetInt32() : fallback;
        internal static bool Bool(JsonElement row, string key, bool fallback = false) => row.TryGetProperty(key, out JsonElement v) ? v.GetBoolean() : fallback;
        private static int Workspace(JsonElement row, string key) => row.TryGetProperty(key, out JsonElement v) ? Int(v, "id") : 0;
        private static double Number(JsonElement row, string key)
        {
            double value = row.GetProperty(key).GetDouble();
            if (!double.IsFinite(value) || Math.Abs(value) > 1000000) throw new FormatException("Invalid desktop coordinate.");
            return value;
        }
        private static Point Pair(JsonElement row, string key)
        {
            JsonElement array = row.GetProperty(key);
            if (array.GetArrayLength() != 2) throw new FormatException("Invalid desktop coordinate pair.");
            double x = array[0].GetDouble(), y = array[1].GetDouble();
            if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x) > 1000000 || Math.Abs(y) > 1000000)
                throw new FormatException("Invalid desktop coordinate.");
            return new Point(x, y);
        }

        internal static HyprlandOutput[] Outputs(string json)
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.GetArrayLength() > 64) throw new FormatException("Too many desktop outputs.");
            List<HyprlandOutput> outputs = new List<HyprlandOutput>();
            foreach (JsonElement row in doc.RootElement.EnumerateArray())
            {
                if (Bool(row, "disabled") || !Bool(row, "dpmsStatus", true) || String(row, "mirrorOf", "none") != "none") continue;
                int width = Int(row, "width"), height = Int(row, "height"), transform = Int(row, "transform");
                double scale = Number(row, "scale");
                if (width <= 0 || height <= 0 || width > 65536 || height > 65536 || scale < 0.25 || scale > 8 || transform < 0 || transform > 7)
                    throw new FormatException("Invalid output size, scale or transform.");
                // IPC x/y and client at/size are already oriented logical coordinates.
                // Rotation changes the native pixel extent; do not rotate these coordinates again.
                Rect logical = new Rect(Number(row, "x"), Number(row, "y"), (transform % 2 == 0 ? width : height) / scale, (transform % 2 == 0 ? height : width) / scale);
                Rect working = logical;
                if (row.TryGetProperty("reserved", out JsonElement reserved) && reserved.GetArrayLength() == 4)
                {
                    double left = reserved[0].GetDouble(), top = reserved[1].GetDouble(), right = reserved[2].GetDouble(), bottom = reserved[3].GetDouble();
                    if (!double.IsFinite(left + top + right + bottom) || Math.Min(Math.Min(left, top), Math.Min(right, bottom)) < 0 || left + right >= logical.Width || top + bottom >= logical.Height)
                        throw new FormatException("Invalid output reserved area.");
                    working = new Rect(logical.X + left, logical.Y + top, logical.Width - left - right, logical.Height - top - bottom);
                }
                outputs.Add(new HyprlandOutput(Int(row, "id", -1), String(row, "name"), logical, width, height, scale, transform,
                    Workspace(row, "activeWorkspace"), Workspace(row, "specialWorkspace"), Bool(row, "focused"), working));
            }
            if (outputs.Any(m => m.Id < 0 || string.IsNullOrEmpty(m.Name)) || outputs.Select(m => m.Id).Distinct().Count() != outputs.Count || outputs.Select(m => m.Name).Distinct().Count() != outputs.Count)
                throw new FormatException("Ambiguous output identity.");
            return outputs.ToArray();
        }

        internal static HyprlandWindow[] Windows(string json)
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.GetArrayLength() > 2048) throw new FormatException("Too many desktop windows.");
            List<HyprlandWindow> windows = new List<HyprlandWindow>();
            foreach (JsonElement row in doc.RootElement.EnumerateArray())
            {
                if (!Bool(row, "mapped")) continue;
                Point at = Pair(row, "at"), size = Pair(row, "size");
                if (size.X <= 0 || size.Y <= 0) continue;
                JsonElement workspace = row.GetProperty("workspace");
                windows.Add(new HyprlandWindow(Address(String(row, "address")), Int(row, "pid"), String(row, "class"), String(row, "title"),
                    new Rect(at.X, at.Y, size.X, size.Y), Int(row, "monitor", -1), Int(workspace, "id"), String(workspace, "name"),
                    Bool(row, "hidden"), Bool(row, "pinned"), Bool(row, "floating"), Int(row, "fullscreen"), Int(row, "focusHistoryID", int.MaxValue),
                    row.TryGetProperty("grouped", out JsonElement grouped) ? grouped.GetArrayLength() : 0,
                    row.TryGetProperty("xwayland", out JsonElement xwayland) && (xwayland.ValueKind == JsonValueKind.True || xwayland.ValueKind == JsonValueKind.False) ? xwayland.GetBoolean() : (bool?)null));
            }
            if (windows.Any(w => w.Address == 0 || w.Pid <= 0) || windows.Select(w => w.Address).Distinct().Count() != windows.Count)
                throw new FormatException("Ambiguous window identity.");
            return windows.ToArray();
        }

        internal static Point Pointer(string json)
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            return new Point(Number(doc.RootElement, "x"), Number(doc.RootElement, "y"));
        }
        internal static long Active(string json)
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            string address = String(doc.RootElement, "address");
            return address.Length == 0 ? 0 : Address(address);
        }
        internal static bool Locked(string json)
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.True || doc.RootElement.ValueKind == JsonValueKind.False) return doc.RootElement.GetBoolean();
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("locked", out JsonElement locked)) return locked.GetBoolean();
            throw new FormatException("Hyprland lock state is unavailable.");
        }
        internal static string LayoutId(IEnumerable<HyprlandOutput> outputs)
        {
            // Includes workspaces and reserved areas: a handle cannot cross a workspace/layout transition.
            string canonical = JsonSerializer.Serialize(outputs.OrderBy(m => m.Id).Select(m => new { m.Id, m.Name, X = m.Logical.X, Y = m.Logical.Y,
                W = m.Logical.Width, H = m.Logical.Height, m.Scale, m.Transform, m.Workspace, m.SpecialWorkspace,
                WorkX = m.WorkingArea.X, WorkY = m.WorkingArea.Y, WorkW = m.WorkingArea.Width, WorkH = m.WorkingArea.Height }));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        }
    }

    // Works out where a window should go for each app_window action, in compositor coordinates.
    // Nothing here talks to Hyprland. HyprlandDesktop sends the result and checks that it landed.
    internal static class HyprlandArrange
    {
        internal static readonly string[] Actions = { "maximize", "restore", "snap_left", "snap_right", "snap_top", "snap_bottom", "move_to_screen", "move", "resize" };
        private static readonly string[] Spots = { "center", "top_left", "top_right", "bottom_left", "bottom_right" };

        internal static bool Near(Rect a, Rect b, double tolerance)
        {
            return Math.Abs(a.X - b.X) <= tolerance && Math.Abs(a.Y - b.Y) <= tolerance &&
                Math.Abs(a.Width - b.Width) <= tolerance && Math.Abs(a.Height - b.Height) <= tolerance;
        }

        internal static string Target(HyprlandSnapshot state, HyprlandWindow window, ToolArguments args, out Rect wanted, out HyprlandOutput output)
        {
            wanted = window.Logical;
            output = Array.Find(state.Outputs, m => m.Id == window.Monitor) ?? state.Outputs[0];
            string action = args.Action;
            int on = Under(window.Logical, state.Outputs);
            if (on < 0) on = Array.IndexOf(state.Outputs, output);
            int to = on;
            if (!string.IsNullOrWhiteSpace(args.Screen) || action == "move_to_screen")
            {
                to = Pick(state, on, args.Screen);
                if (to < 0 || to >= state.Outputs.Length) return "I couldn't find that screen.";
            }
            output = state.Outputs[to];
            Rect work = output.WorkingArea;
            Rect from = to == on ? window.Logical : Carried(window.Logical, state.Outputs[on].WorkingArea, work);
            if (action == "move_to_screen") { wanted = from; return null; }
            if (action == "maximize") { wanted = work; return null; }
            if (action.StartsWith("snap_", StringComparison.Ordinal))
            {
                string side = action.Substring(5);
                double halfWidth = work.Width / 2, halfHeight = work.Height / 2;
                wanted = side == "left" ? new Rect(work.X, work.Y, halfWidth, work.Height) :
                    side == "right" ? new Rect(work.X + halfWidth, work.Y, work.Width - halfWidth, work.Height) :
                    side == "top" ? new Rect(work.X, work.Y, work.Width, halfHeight) :
                    new Rect(work.X, work.Y + halfHeight, work.Width, work.Height - halfHeight);
                return null;
            }
            if (action == "move")
            {
                double width = Math.Min(from.Width, work.Width), height = Math.Min(from.Height, work.Height);
                string spot = (args.Position ?? "").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_').Replace("centre", "center");
                double x = from.X, y = from.Y;
                if (Array.IndexOf(Spots, spot) >= 0)
                {
                    x = spot.EndsWith("left", StringComparison.Ordinal) ? work.X : spot.EndsWith("right", StringComparison.Ordinal) ? work.Right - width : work.X + (work.Width - width) / 2;
                    y = spot.StartsWith("top", StringComparison.Ordinal) ? work.Y : spot.StartsWith("bottom", StringComparison.Ordinal) ? work.Bottom - height : work.Y + (work.Height - height) / 2;
                }
                else if (!string.IsNullOrWhiteSpace(args.Left) || !string.IsNullOrWhiteSpace(args.Top))
                {
                    double? left = Measure(args.Left, from.X - work.X, work.Width, true), top = Measure(args.Top, from.Y - work.Y, work.Height, true);
                    if (!left.HasValue || !top.HasValue) return "Give a place in pixels, a percent, or a change like +100 for left and top.";
                    x = work.X + left.Value; y = work.Y + top.Value;
                }
                else if (to == on) return "Give a spot like center, a screen, or left and top.";
                wanted = Inside(new Rect(x, y, width, height), work);
                return null;
            }
            if (action == "resize")
            {
                double? width = Measure(args.Width, from.Width, work.Width, false), height = Measure(args.Height, from.Height, work.Height, false);
                if (!width.HasValue || !height.HasValue) return "Give a size in pixels, a percent, or a change like +20% for width and height.";
                double w = Math.Min(work.Width, Math.Max(Math.Min(120, work.Width), width.Value));
                double h = Math.Min(work.Height, Math.Max(Math.Min(120, work.Height), height.Value));
                wanted = Inside(new Rect(from.Center.X - w / 2, from.Center.Y - h / 2, w, h), work);
                return null;
            }
            return "That window action isn't available here.";
        }

        private static int Pick(HyprlandSnapshot state, int current, string which)
        {
            string said = Regex.Replace((which ?? "").Trim().ToLowerInvariant(), @"\b(?:the|my|your|ur|to|on|onto|(?:monitor|screen|display)s?|number|no)\b|[#.]", " ");
            said = Regex.Replace(Regex.Replace(said, @"\s+", " ").Trim(), @"(?<=\w) one$", "");
            HyprlandOutput[] outputs = state.Outputs;
            for (int i = 0; i < outputs.Length; i++)
            {
                if (string.Equals(outputs[i].Name, said, StringComparison.OrdinalIgnoreCase) || said == (i + 1).ToString(CultureInfo.InvariantCulture) ||
                    said == "screen " + (i + 1).ToString(CultureInfo.InvariantCulture) || said == outputs[i].Id.ToString(CultureInfo.InvariantCulture)) return i;
            }
            int[] x = new int[outputs.Length], y = new int[outputs.Length];
            int primary = 0, pointed = current;
            for (int i = 0; i < outputs.Length; i++)
            {
                x[i] = (int)Math.Round(outputs[i].Logical.Center.X);
                y[i] = (int)Math.Round(outputs[i].Logical.Center.Y);
                if (outputs[i].Focused) primary = i;
                if (outputs[i].Logical.Contains(state.Pointer)) pointed = i;
            }
            List<int> order = new List<int>();
            for (int i = 0; i < outputs.Length; i++) order.Add(i);
            order.Sort(delegate(int a, int b) { return x[a] != x[b] ? x[a].CompareTo(x[b]) : y[a].CompareTo(y[b]); });
            if (Regex.IsMatch(said, @"^(here|this|mouse|cursor|pointer)$")) return pointed;
            if (Regex.IsMatch(said, @"^(main|primary)$")) return primary;
            if (said == "last") return order[order.Count - 1];
            string[] words = { "first|1st|one", "second|2nd|two", "third|3rd|three", "fourth|4th|four" };
            int number = Regex.IsMatch(said, @"^\d$") ? said[0] - '0' : 0;
            for (int i = 0; i < words.Length; i++) if (Regex.IsMatch(said, "^(" + words[i] + ")$")) number = i + 1;
            if (number > 0) return number <= order.Count ? order[number - 1] : -1;
            if (order.Count < 2 || current < 0 || current >= order.Count) return -1;
            int place = order.IndexOf(current);
            if (Regex.IsMatch(said, @"^(previous|back)$")) return order[(place + order.Count - 1) % order.Count];
            Match way = Regex.Match(said, @"^(?:(left)|(right)|(top|upper|up|above)|(bottom|lower|down|below))$");
            if (!way.Success) return order[(place + 1) % order.Count];
            int best = -1;
            double nearest = double.MaxValue;
            for (int i = 0; i < order.Count; i++)
            {
                int index = order[i];
                long dx = x[index] - x[current], dy = y[index] - y[current];
                bool fits = way.Groups[1].Success ? dx < 0 : way.Groups[2].Success ? dx > 0 : way.Groups[3].Success ? dy < 0 : dy > 0;
                if (index == current || !fits || dx * dx + dy * dy >= nearest) continue;
                nearest = dx * dx + dy * dy;
                best = index;
            }
            return best;
        }

        private static int Under(Rect bounds, HyprlandOutput[] outputs)
        {
            int best = 0;
            long most = -1;
            double nearest = double.MaxValue;
            for (int i = 0; i < outputs.Length; i++)
            {
                Rect screen = outputs[i].Logical;
                long area = (long)(Math.Max(0, Math.Min(bounds.Right, screen.Right) - Math.Max(bounds.X, screen.X)) *
                    Math.Max(0, Math.Min(bounds.Bottom, screen.Bottom) - Math.Max(bounds.Y, screen.Y)));
                double dx = bounds.Center.X - screen.Center.X, dy = bounds.Center.Y - screen.Center.Y;
                if (area > most || area == most && dx * dx + dy * dy < nearest) { best = i; most = area; nearest = dx * dx + dy * dy; }
            }
            return best;
        }

        private static Rect Carried(Rect bounds, Rect a, Rect b)
        {
            bool filling = (Math.Abs(bounds.Width - a.Width) <= 8 || Math.Abs(bounds.Width - a.Width / 2) <= 8) &&
                (Math.Abs(bounds.Height - a.Height) <= 8 || Math.Abs(bounds.Height - a.Height / 2) <= 8) &&
                (Math.Abs(bounds.X - a.X) <= 8 || Math.Abs(bounds.Right - a.Right) <= 8) &&
                (Math.Abs(bounds.Y - a.Y) <= 8 || Math.Abs(bounds.Bottom - a.Bottom) <= 8);
            if (filling && a.Width > 0 && a.Height > 0)
            {
                double x = b.X + (bounds.X - a.X) * b.Width / a.Width, y = b.Y + (bounds.Y - a.Y) * b.Height / a.Height;
                double right = b.X + (bounds.Right - a.X) * b.Width / a.Width, bottom = b.Y + (bounds.Bottom - a.Y) * b.Height / a.Height;
                return new Rect(x, y, right - x, bottom - y);
            }
            double width = Math.Min(bounds.Width, b.Width), height = Math.Min(bounds.Height, b.Height);
            double across = a.Width > bounds.Width ? (bounds.X - a.X) / (a.Width - bounds.Width) : 0.5;
            double down = a.Height > bounds.Height ? (bounds.Y - a.Y) / (a.Height - bounds.Height) : 0.5;
            return new Rect(b.X + (b.Width - width) * Math.Clamp(across, 0, 1), b.Y + (b.Height - height) * Math.Clamp(down, 0, 1), width, height);
        }

        private static double? Measure(string said, double now, double whole, bool place)
        {
            string text = Regex.Replace((said ?? "").Trim().ToLowerInvariant(), @"\s+|px$|pixels?$", "");
            if (text.Length == 0) return now;
            Match found = Regex.Match(text, @"^(?<sign>[+-])?(?<n>\d{1,5}(?:\.\d+)?)(?<percent>%)?$");
            if (!found.Success) return null;
            double n = double.Parse(found.Groups["n"].Value, CultureInfo.InvariantCulture);
            string sign = found.Groups["sign"].Value;
            double amount = found.Groups["percent"].Success ? (sign.Length > 0 && !place ? now : whole) * n / 100 : n;
            return sign == "+" ? now + amount : sign == "-" ? now - amount : amount;
        }

        private static Rect Inside(Rect bounds, Rect work)
        {
            return new Rect(Math.Max(work.X, Math.Min(bounds.X, work.Right - bounds.Width)),
                Math.Max(work.Y, Math.Min(bounds.Y, work.Bottom - bounds.Height)), bounds.Width, bounds.Height);
        }
    }

    // An output-specific affine map to Avalonia/XRandR pixels. No global DPI multiplier:
    // XWayland may have forced zero scaling and a different arrangement from Wayland.
    internal sealed record HyprlandDisplayMap(HyprlandOutput Output, PixelRect AvaloniaBounds)
    {
        internal Point ToAvaloniaPoint(Point point) => new Point(
            AvaloniaBounds.X + (point.X - Output.Logical.X) * AvaloniaBounds.Width / Output.Logical.Width,
            AvaloniaBounds.Y + (point.Y - Output.Logical.Y) * AvaloniaBounds.Height / Output.Logical.Height);
        internal Point ToLogical(Point point) => new Point(
            Output.Logical.X + (point.X - AvaloniaBounds.X) * Output.Logical.Width / AvaloniaBounds.Width,
            Output.Logical.Y + (point.Y - AvaloniaBounds.Y) * Output.Logical.Height / AvaloniaBounds.Height);
        internal PixelPoint ToAvalonia(Point point) => new PixelPoint(
            (int)Math.Round(AvaloniaBounds.X + (point.X - Output.Logical.X) * AvaloniaBounds.Width / Output.Logical.Width),
            (int)Math.Round(AvaloniaBounds.Y + (point.Y - Output.Logical.Y) * AvaloniaBounds.Height / Output.Logical.Height));
        internal Point ToLogical(PixelPoint point) => new Point(
            Output.Logical.X + (point.X - AvaloniaBounds.X) * Output.Logical.Width / AvaloniaBounds.Width,
            Output.Logical.Y + (point.Y - AvaloniaBounds.Y) * Output.Logical.Height / AvaloniaBounds.Height);
        internal PixelRect ToAvalonia(Rect rect)
        {
            PixelPoint a = ToAvalonia(rect.TopLeft), b = ToAvalonia(rect.BottomRight);
            return new PixelRect(a.X, a.Y, Math.Max(0, b.X - a.X), Math.Max(0, b.Y - a.Y));
        }
    }
}
