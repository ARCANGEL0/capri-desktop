using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Platform;

namespace CapriDesktop
{
    internal static partial class MacWindows
    {
        private sealed class Window
        {
            internal int Pid, Index;
            internal string Title;
            internal PixelRect Bounds;
            internal bool Minimized;
            internal string Key { get { return Pid + "\t" + (Title.Length == 0 ? "index:" + Index : "title:" + Title); } }
        }

        private static readonly string[] Actions = { "maximize", "restore", "snap_left", "snap_right", "snap_top", "snap_bottom", "move_to_screen", "move", "resize" };
        private static readonly object gate = new object();
        private static readonly Dictionary<string, Saved> saved = new Dictionary<string, Saved>();
        private static string permission;
        private const int Milliseconds = 10000;
        internal static Func<ProcessStartInfo, int, string> Run = Command;
        internal static Func<List<Display>> Displays = () => new List<Display>();
        private const string Accessibility = "Turn Capri on in System Settings > Privacy & Security > Accessibility.";
        private const string Automation = "Allow Capri to control System Events in System Settings > Privacy & Security > Automation.";
        internal const string Timeout = "System Events didn't answer. If the Mac is waiting on a permission prompt, answer it and ask again.";
        private const string Title = "set titleText to name of w\nif titleText is missing value then set titleText to \"\"\nset titleText to titleText as text\n";
        private const string Reply = "set pt to position of w\nset sz to size of w\nset minimized to false\nif exists attribute \"AXMinimized\" of w then set minimized to value of attribute \"AXMinimized\" of w\n" + Title + "return (unix id of p as text) & tab & (item 1 of pt as text) & tab & (item 2 of pt as text) & tab & (item 1 of sz as text) & tab & (item 2 of sz as text) & tab & (minimized as text) & tab & (wi as text) & tab & titleText\n";

        private static ProcessStartInfo Start(string script)
        {
            var start = new ProcessStartInfo("/usr/bin/osascript") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("-e");
            start.ArgumentList.Add(script);
            return start;
        }

        private static string Command(ProcessStartInfo start, int milliseconds)
        {
            try
            {
                using (Process process = Process.Start(start))
                {
                    if (process == null) return null;
                    Task<string> output = process.StandardOutput.ReadToEndAsync(), error = process.StandardError.ReadToEndAsync();
                    var clock = Stopwatch.StartNew();
                    if (!process.WaitForExit(milliseconds)) { process.Kill(); return "timeout"; }
                    int remaining = Math.Max(0, milliseconds - (int)clock.ElapsedMilliseconds);
                    if (!Task.WaitAll(new Task[] { output, error }, remaining)) return "timeout";
                    return process.ExitCode == 0 ? output.Result : error.Result;
                }
            }
            catch (Exception) { return null; }
        }

        internal static List<Display> ReadDisplays(IReadOnlyList<Screen> screens, PixelPoint? mouse)
        {
            List<Display> found = new List<Display>();
            foreach (Screen screen in screens)
                found.Add(ReadDisplay(screen.Bounds, screen.WorkingArea, screen.Scaling, screen.IsPrimary, mouse));
            return found;
        }

        private static Display ReadDisplay(PixelRect bounds, PixelRect work, double scaling, bool primary, PixelPoint? mouse)
        {
            return new Display { Bounds = Points(bounds, scaling), Work = Points(work, scaling), Primary = primary, Pointed = mouse.HasValue && bounds.Contains(mouse.Value) };
        }

        private static PixelRect Points(PixelRect rect, double scaling)
        {
            return new PixelRect((int)Math.Round(rect.X / scaling), (int)Math.Round(rect.Y / scaling), (int)Math.Round(rect.Width / scaling), (int)Math.Round(rect.Height / scaling));
        }

        private static string Wrapped(string body)
        {
            return "try\ntell application \"System Events\"\nif not UI elements enabled then return \"accessibility\"\n" + body +
                "end tell\non error msg number n\nif n is -1743 then return \"automation\"\nif n is -25211 or n is -1719 or msg contains \"assistive access\" then return \"accessibility\"\nreturn \"error:\" & n\nend try";
        }

        private static string ReadScript(string name)
        {
            return Wrapped("set wanted to " + MacNative.AppleString(name) + "\nset stalled to false\nrepeat with rank from 1 to 3\nrepeat with p in (every application process whose background only is false)\ntry\n" +
                "if unix id of p is not " + Environment.ProcessId + " then\nwith timeout of 2 seconds\nrepeat with wi from 1 to (count of windows of p)\ntry\nset w to window wi of p\nset appName to name of p as text\n" + Title + "ignoring case\n" +
                "set fits to (rank is 1 and appName is wanted) or (rank is 2 and titleText is wanted) or (rank is 3 and (appName contains wanted or titleText contains wanted))\nend ignoring\n" +
                "if fits then\n" + Reply + "end if\non error msg number n\nif n is -1743 or n is -25211 then error msg number n\nif n is -1712 then set stalled to true\nend try\nend repeat\nend timeout\nend if\non error msg number n\nif n is -1743 or n is -25211 then error msg number n\nif n is -1712 then set stalled to true\nend try\nend repeat\nend repeat\nif stalled then return \"timeout\"\nreturn \"missing\"\n");
        }

        private static string PlaceScript(Window window, PixelRect to)
        {
            PixelRect before = window.Bounds;
            bool size = before.Width != to.Width || before.Height != to.Height;
            string find = window.Title.Length == 0 ? "if not (exists window wi of p) then return \"changed\"\nset w to window wi of p\n" + Title + "if titleText is not \"\" then return \"changed\"\n" :
                "set hits to every window of p whose name is " + MacNative.AppleString(window.Title) + "\nif (count of hits) is not 1 then return \"ambiguous\"\nset w to item 1 of hits\n";
            return Wrapped("set p to first application process whose unix id is " + window.Pid + "\nset wi to " + window.Index + "\n" + find +
                "if (position of w is not {" + before.X + ", " + before.Y + "}) or (size of w is not {" + before.Width + ", " + before.Height + "}) then return \"changed\"\n" +
                "if exists attribute \"AXFullScreen\" of w then\nif value of attribute \"AXFullScreen\" of w then return \"fullscreen\"\nend if\n" +
                (size ? "if not (settable of attribute \"AXSize\" of w) then return \"fixed\"\n" : "") +
                "set visible of p to true\nif exists attribute \"AXMinimized\" of w then\nif value of attribute \"AXMinimized\" of w then set value of attribute \"AXMinimized\" of w to false\nend if\n" +
                (size && (before.X != to.X || before.Y != to.Y) ? "set position of w to {" + to.X + ", " + to.Y + "}\n" : "") +
                (size ? "set size of w to {" + to.Width + ", " + to.Height + "}\n" : "") +
                "set position of w to {" + to.X + ", " + to.Y + "}\ndelay 0.15\n" + Reply);
        }

        private static Window Parse(string text)
        {
            if (text == null) return null;
            string[] parts = text.TrimEnd('\r', '\n').Split(new[] { '\t' }, 8);
            if (parts.Length != 8) return null;
            int[] n = new int[5];
            for (int i = 0; i < n.Length; i++) if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out n[i])) return null;
            if (n[0] <= 0 || n[3] <= 0 || n[4] <= 0 || parts[5] != "true" && parts[5] != "false") return null;
            int index;
            if (!int.TryParse(parts[6], out index) || index < 1) return null;
            return new Window { Index = index, Pid = n[0], Bounds = new PixelRect(n[1], n[2], n[3], n[4]), Minimized = parts[5] == "true", Title = parts[7] };
        }

        private static string Problem(string text)
        {
            string code = (text ?? "").Trim();
            if (Regex.IsMatch(code, @"(?<!\d)-(?:1719|25211)(?!\d)")) code = "accessibility";
            if (code == "accessibility" || code == "automation")
            {
                bool again = permission == code;
                permission = code;
                return again ? "Window arranging still needs " + (code == "accessibility" ? "Accessibility." : "Automation.") : code == "accessibility" ? Accessibility : Automation;
            }
            permission = null;
            if (code == "timeout") return Timeout;
            if (code == "fixed") return "That app won't let me resize its window.";
            if (code == "fullscreen") return "Take that window out of full screen before arranging it.";
            if (code == "ambiguous") return "Those windows have the same title. Give one a different title first.";
            if (code == "changed") return "That window moved while I was checking it. Ask again.";
            if (code == "missing") return "I couldn't find an open window with that name.";
            return "I couldn't arrange that window. The app may have refused the change.";
        }

        internal static Spot Perch(string name, out string problem)
        {
            lock (gate)
            {
                string reply = Run(Start(ReadScript(name)), Milliseconds);
                Window window = Parse(reply);
                if (window != null) permission = null;
                problem = window == null ? Problem(reply) : window.Minimized ? "That window is minimized. Open it first." : null;
                return problem == null ? new Spot { Pid = window.Pid, Bounds = window.Bounds } : null;
            }
        }

        internal static string Request(ToolArguments args)
        {
            if (args == null || Array.IndexOf(Actions, args.Action) < 0) return null;
            string name = Regex.Replace((args.Name ?? "").Trim(), @"^the |( app| application| game| tab| window)$", "", RegexOptions.IgnoreCase);
            if (string.IsNullOrWhiteSpace(name)) return "Which app?";
            lock (gate)
            {
                string read = Run(Start(ReadScript(name)), Milliseconds);
                Window window = Parse(read);
                if (window == null) return Problem(read);
                permission = null;
                List<Display> screens = Displays();
                if (screens == null || screens.Count == 0) return "I couldn't read your screens.";
                Saved remembered;
                saved.TryGetValue(window.Key, out remembered);
                if (remembered != null && remembered.Last != window.Bounds) { saved.Remove(window.Key); remembered = null; }
                if (args.Action == "restore" && remembered == null && !window.Minimized) return "I don't have earlier bounds for that window.";
                PixelRect to;
                string error = Target(window.Bounds, screens, args, remembered, out to);
                if (error != null) return error;
                if (args.Current != null && !args.Current()) return "The window request was cancelled.";
                string placed = Run(Start(PlaceScript(window, to)), Milliseconds);
                Window after = Parse(placed);
                if (after == null) return Problem(placed);
                if (after.Key != window.Key) return "I couldn't verify which window changed.";
                if (args.Action == "maximize" || args.Action.StartsWith("snap_", StringComparison.Ordinal))
                {
                    if (remembered == null) remembered = new Saved { Before = window.Bounds };
                    remembered.Last = after.Bounds;
                    saved[window.Key] = remembered;
                }
                else if (args.Action == "restore" && after.Bounds == to && !after.Minimized) saved.Remove(window.Key);
                else if (remembered != null) remembered.Last = after.Bounds;
                if (after.Minimized) return "That window stayed minimized.";
                string actual = after.Bounds.Width + " x " + after.Bounds.Height + " at " + after.Bounds.X + ", " + after.Bounds.Y + ".";
                if (after.Bounds != to) return "That app wouldn't take the requested bounds. Its window is " + actual;
                return (args.Action == "restore" ? "Restored" : args.Action == "maximize" ? "Maximized" : args.Action.StartsWith("snap_", StringComparison.Ordinal) ? "Snapped" : args.Action == "resize" ? "Resized" : "Moved") + " the window: " + actual;
            }
        }

        internal static void Checks(List<string> checks)
        {
            var run = Run;
            Func<List<Display>> displays = Displays;
            Func<ToolArguments, string> native = Hands.NativeWindow;
            Func<bool> terminal = Hands.TerminalAvailable;
            bool mac = Hands.OnMac;
            string notice = permission;
            Dictionary<string, Saved> beforeSaved = new Dictionary<string, Saved>(saved);
            try
            {
                saved.Clear();
                permission = null;
                List<Display> screens = new List<Display>
                {
                    ReadDisplay(new PixelRect(0, 0, 2880, 1800), new PixelRect(0, 50, 2880, 1650), 2, true, new PixelPoint(2000, 1200)),
                    ReadDisplay(new PixelRect(-1200, -100, 1200, 1000), new PixelRect(-1200, -75, 1200, 975), 1, false, new PixelPoint(2000, 1200))
                };
                if (screens[0].Bounds != new PixelRect(0, 0, 1440, 900) || screens[0].Work != new PixelRect(0, 25, 1440, 825) || !screens[0].Pointed || screens[1].Bounds != new PixelRect(-1200, -100, 1200, 1000) || screens[1].Pointed) throw new Exception("Mac arranging did not convert each display to points or kept the pointer in points.");
                Displays = () => screens;
                Window window = new Window { Pid = 123, Index = 1, Title = "Notes \"tonight\"", Bounds = new PixelRect(100, 125, 600, 400) };
                PixelRect original = window.Bounds;
                string emitted = null, failure = null;
                bool refuse = false, timeOutPlace = false;
                int writes = 0, calls = 0;
                Run = (start, milliseconds) =>
                {
                    calls++;
                    if (start.FileName != "/usr/bin/osascript" || start.ArgumentList.Count != 2 || start.ArgumentList[0] != "-e" || milliseconds != 10000) throw new Exception("Mac arranging lost its command or ten second timeout.");
                    string script = start.ArgumentList[1];
                    if (!script.Contains("UI elements enabled") || !script.Contains("n is -1743")) throw new Exception("Mac arranging lost its permission checks.");
                    if (failure != null) return failure;
                    if (script.Contains("set p to first application process"))
                    {
                        writes++;
                        emitted = script;
                        if (window.Title.Length > 0 && (!script.Contains("unix id is 123") || !script.Contains("whose name is \"Notes \\\"tonight\\\"\"") || !script.Contains("count of hits") || !script.Contains("position of w is not"))) throw new Exception("Mac arranging did not bind its quoted window.");
                        Match size = Regex.Match(script, @"set size of w to \{(-?\d+), (-?\d+)\}");
                        Match position = Regex.Match(script, @"set position of w to \{(-?\d+), (-?\d+)\}");
                        if (!position.Success) throw new Exception("Mac arranging did not set a position.");
                        if (!refuse) window.Bounds = new PixelRect(int.Parse(position.Groups[1].Value), int.Parse(position.Groups[2].Value), size.Success ? int.Parse(size.Groups[1].Value) : window.Bounds.Width, size.Success ? int.Parse(size.Groups[2].Value) : window.Bounds.Height);
                        window.Minimized = false;
                        if (timeOutPlace) return "timeout";
                    }
                    return window.Pid + "\t" + window.Bounds.X + "\t" + window.Bounds.Y + "\t" + window.Bounds.Width + "\t" + window.Bounds.Height + "\t" + (window.Minimized ? "true" : "false") + "\t" + window.Index + "\t" + window.Title;
                };
                Hands.OnMac = true;
                Hands.TerminalAvailable = () => false;
                Hands.NativeWindow = Request;
                foreach (string action in Actions)
                {
                    if (!Hands.KitFor().Has("app_window:" + action) || Hands.Unable("app_window", new ToolArguments { Action = action }) != null) throw new Exception("Mac arranging stayed missing: " + action);
                }
                foreach (string action in new[] { "pin_on_top", "unpin" })
                    if (Hands.KitFor().Has("app_window:" + action) || Hands.Unable("app_window", new ToolArguments { Action = action }) != "macOS doesn't let me pin another app's window on top.") throw new Exception("Mac pinning lost its gap.");
                int noPinCalls = calls;
                if (Request(new ToolArguments { Action = "pin_on_top" }) != null || Request(new ToolArguments { Action = "unpin" }) != null || calls != noPinCalls) throw new Exception("Mac pinning tried a command.");
                foreach (bool left in new[] { false, true })
                {
                    PixelRect area = screens[left ? 1 : 0].Work;
                    foreach (string action in new[] { "maximize", "snap_left", "snap_right", "snap_top", "snap_bottom", "move", "resize", "move_to_screen" })
                    {
                        window.Bounds = original;
                        saved.Clear();
                        ToolArguments args = new ToolArguments { Name = "Notes", Action = action, Screen = left ? "left" : "main", Position = "bottom_right", Width = "50%", Height = "+20%" };
                        PixelRect expected;
                        if (action == "maximize") expected = area;
                        else if (action == "snap_left") expected = new PixelRect(area.X, area.Y, area.Width / 2, area.Height);
                        else if (action == "snap_right") expected = new PixelRect(area.X + area.Width / 2, area.Y, area.Width - area.Width / 2, area.Height);
                        else if (action == "snap_top") expected = new PixelRect(area.X, area.Y, area.Width, area.Height / 2);
                        else if (action == "snap_bottom") expected = new PixelRect(area.X, area.Y + area.Height / 2, area.Width, area.Height - area.Height / 2);
                        else if (action == "move") expected = new PixelRect(area.Right - 600, area.Bottom - 400, 600, 400);
                        else if (action == "move_to_screen") expected = left ? new PixelRect(-1129, 60, 600, 400) : original;
                        else expected = left ? new PixelRect(-1129, 20, 600, 480) : new PixelRect(40, 85, 720, 480);
                        string result = Hands.Do("app_window", args);
                        if (window.Bounds != expected || result == null || !emitted.Contains("set position of w to {" + expected.X + ", " + expected.Y + "}")) throw new Exception("Mac " + action + " missed its work area: " + window.Bounds + " expected " + expected);
                        if (action == "maximize" && !left && !emitted.Contains("set size of w to {1440, 825}")) throw new Exception("Mac Retina maximize did not set its point size.");
                        if (action == "maximize" || action.StartsWith("snap_", StringComparison.Ordinal))
                        {
                            Request(new ToolArguments { Name = "Notes", Action = "restore" });
                            if (window.Bounds != original || saved.Count != 0) throw new Exception("Mac restore lost the bounds before " + action);
                        }
                    }
                }
                checks.Add("PASS Mac arranging: scripts for maximize, all four halves, move, resize and screen transfers respect the menu bar, Dock and a screen to the left; restore remembers bounds");
                window.Bounds = original;
                saved.Clear();
                int beforeRestore = writes;
                if (Request(new ToolArguments { Name = "Notes", Action = "restore" }) != "I don't have earlier bounds for that window." || writes != beforeRestore) throw new Exception("Mac restore claimed bounds it did not remember.");
                window.Minimized = true;
                Request(new ToolArguments { Name = "Notes", Action = "restore" });
                if (window.Minimized || window.Bounds != original) throw new Exception("Mac restore did not bring a minimized window back up.");
                Request(new ToolArguments { Name = "Notes", Action = "maximize" });
                Request(new ToolArguments { Name = "Notes", Action = "snap_right" });
                Request(new ToolArguments { Name = "Notes", Action = "restore" });
                if (window.Bounds != original) throw new Exception("Mac snapping overwrote the original restore bounds.");
                Request(new ToolArguments { Name = "Notes", Action = "move", Left = "+100", Top = "25%" });
                if (window.Bounds != new PixelRect(200, 231, 600, 400)) throw new Exception("Mac move did not read relative pixels and percentages.");
                if (Measure("-20%", 500, 1440, false) != 400 || Measure("200px", 0, 1440, true) != 200 || Measure("nonsense", 0, 1440, true) != null) throw new Exception("Mac measures differ from Windows.");
                int stopped = writes;
                Request(new ToolArguments { Name = "Notes", Action = "move", Screen = "missing" });
                Request(new ToolArguments { Name = "Notes", Action = "resize", Width = "oops" });
                Request(new ToolArguments { Name = "Notes", Action = "maximize", Current = () => false });
                if (writes != stopped) throw new Exception("Invalid or cancelled Mac arranging changed a window.");
                window.Bounds = original;
                refuse = true;
                if (!Request(new ToolArguments { Name = "Notes", Action = "resize", Width = "800" }).Contains("wouldn't take")) throw new Exception("A Mac resize refusal was reported as success.");
                refuse = false;
                failure = "accessibility";
                if (Request(new ToolArguments { Name = "Notes", Action = "maximize" }) != Accessibility || Request(new ToolArguments { Name = "Notes", Action = "maximize" }) == Accessibility) throw new Exception("Mac Accessibility guidance was missing or repeated.");
                failure = "automation";
                if (Request(new ToolArguments { Name = "Notes", Action = "maximize" }) != Automation) throw new Exception("Mac Automation guidance was missing.");
                failure = null;
                if (Problem("fixed") != "That app won't let me resize its window." || Parse("123\t0\t0\tbad") != null) throw new Exception("Mac arranging accepted an unreadable reply or hid a fixed window.");
                Window quoted = Parse("123\t-100\t25\t600\t400\tfalse\t1\tA \"quote\"\tand a tab\n");
                if (quoted == null || quoted.Title != "A \"quote\"\tand a tab" || !ReadScript("A \"quote\"").Contains("set wanted to \"A \\\"quote\\\"\"")) throw new Exception("Mac arranging lost quotes in a title.");
                permission = null;
                if (Problem("error:-1719") != Accessibility || !Wrapped("").Contains("n is -1719")) throw new Exception("Mac arranging missed Accessibility error -1719.");
                failure = "timeout";
                if (!Request(new ToolArguments { Name = "Notes", Action = "maximize" }).Contains("ask again")) throw new Exception("Mac arranging hid a timeout.");
                failure = null;
                timeOutPlace = true;
                window.Bounds = original;
                if (!Request(new ToolArguments { Name = "Notes", Action = "maximize" }).Contains("System Events didn't answer") || window.Bounds != screens[0].Work) throw new Exception("A timeout after moving a window became an app refusal.");
                timeOutPlace = false;
                window.Title = "";
                window.Index = 2;
                window.Bounds = original;
                string untitled = Request(new ToolArguments { Name = "Notes", Action = "maximize" });
                if (!untitled.StartsWith("Maximized") || !emitted.Contains("set wi to 2") || !emitted.Contains("set w to window wi of p") || emitted.Contains("ambiguous") || !emitted.Contains("if exists attribute \"AXMinimized\" of w then\nif value")) throw new Exception("Mac arranging lost an untitled or non-minimizable window.");
                string readScript = ReadScript("Notes");
                if (!readScript.Contains("repeat with wi from 1 to (count of windows of p)\ntry\nset w to window wi of p") || !readScript.Contains("end try\nend repeat\nend timeout") || readScript.Contains("n is -1719 then error") || !readScript.Contains("if n is -1743 or n is -25211 then error msg number n")) throw new Exception("Mac window search treated a closed window as a permission failure.");
                checks.Add("PASS Mac arranging: per-screen Retina points, pixel pointer selection and maximize size; vanished window indices are skipped inside the walk");
                if (!readScript.Contains("false)\ntry\n") || !readScript.Contains("end try\nend repeat") || !readScript.Contains("if titleText is missing value") || !readScript.Contains("if exists attribute \"AXMinimized\" of w then")) throw new Exception("Mac window search lost its process guard or optional attributes.");
                if (Parse("123\t0\t25\t600\t400\tfalse\t2\t\n").Title != "" || Milliseconds != 10000) throw new Exception("Mac arranging lost untitled replies or its timeout.");
                checks.Add("PASS Mac arranging: ten second runner, timeout guidance, process guards, Accessibility -1719, optional minimization and untitled window indices");
                checks.Add("PASS Mac arranging: quoted titles, relative measures, cancellation, refused bounds and permission guidance use fake commands");
                Hands.OnMac = false;
                foreach (string action in Actions)
                    if (!Hands.ArrangeReady() && (Hands.KitFor().Has("app_window:" + action) || Hands.Unable("app_window", new ToolArguments { Action = action }) != Hands.ArrangeLine)) throw new Exception("Linux lost its arranging gap: " + action);
                foreach (string action in new[] { "pin_on_top", "unpin" })
                    if (!Hands.ArrangeReady() && (Hands.KitFor().Has("app_window:" + action) || Hands.Unable("app_window", new ToolArguments { Action = action }) != Hands.ArrangeLine)) throw new Exception("Linux lost its pinning gap.");
                checks.Add("PASS Mac arranging: native dispatch is wired, pinning stays missing on Mac, and Linux keeps its existing gaps");
            }
            finally
            {
                Run = run;
                Displays = displays;
                Hands.NativeWindow = native;
                Hands.TerminalAvailable = terminal;
                Hands.OnMac = mac;
                permission = notice;
                saved.Clear();
                foreach (KeyValuePair<string, Saved> item in beforeSaved) saved.Add(item.Key, item.Value);
            }
        }
    }
}
