using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.Json;
using System.Threading;

namespace CapriDesktop
{
    internal static class SkydiveChecks
    {
        private sealed class FakeHands : ISkydiveHands
        {
            internal readonly List<string> Log = new List<string>();
            internal bool Released, Disposed;
            public double X { get; private set; }
            public double Y { get; private set; }
            internal FakeHands(double x, double y) { X = x; Y = y; }
            public void Sync(double x, double y) { X = x; Y = y; }
            public void Glide(double x, double y, CancellationToken token, Action<double, double> guard = null) { guard?.Invoke(X, Y); X = x; Y = y; Log.Add("glide " + x + " " + y); }
            public void Relative(double dx, double dy) { Log.Add("rel " + dx + " " + dy); }
            public void Click(string button = "left") { Log.Add("click " + button); }
            public void Down(string button = "left") { Log.Add("down " + button); }
            public void Up(string button = "left") { Log.Add("up " + button); }
            public void Wheel(int vertical, int horizontal = 0) { Log.Add("wheel " + vertical); }
            public void KeyDown(string key) { Log.Add("kdown " + key); }
            public void KeyUp(string key) { Log.Add("kup " + key); }
            public void Tap(string key) { Log.Add("tap " + key); }
            public void Chord(string chord) { Log.Add("chord " + chord); }
            public void Type(string text) { Log.Add("type " + text); }
            public void Release() { Released = true; }
            public void Dispose() { Disposed = true; }
        }

        private sealed class FakeDesk : IComputerDesktop
        {
            internal string App = "org.gnome.Nautilus";
            internal FakeHands Hands;
            internal ComputerFrame Last;
            private static readonly ComputerOutput Output = new ComputerOutput("DP-1", new ComputerRect(0, 0, 1920, 1080), 1, 0, 1920, 1080);
            public ComputerSnapshot Snapshot(string output = null, bool focus = false)
            {
                ComputerTarget target = new ComputerTarget("0x1", 42, "birth", App, new ComputerRect(0, 0, 1920, 1080), 0, 1, false);
                return new ComputerSnapshot("session", "layout", target, Output, Hands?.X ?? 500, Hands?.Y ?? 500, true);
            }
            public ComputerFrame Capture(ComputerSnapshot source, bool crop, CancellationToken token)
            {
                if (crop) throw new Exception("A Skydive frame was cropped to one window.");
                Last = new ComputerFrame { Source = source, Area = source.Output.Area, Jpeg = new byte[] { 1 }, Width = 960, Height = 540 };
                return Last;
            }
            public void Move(int x, int y, CancellationToken token) { throw new Exception("Skydive warped the pointer instead of gliding."); }
        }

        private static string Act(FakeDesk desk, string action, string label, object extra = null)
        {
            Dictionary<string, object> fields = new Dictionary<string, object> { ["action"] = action, ["frame"] = desk.Last.Id, ["previous_effect"] = "verified", ["label"] = label, ["risk"] = "none", ["secret"] = false, ["target"] = 0, ["steps"] = new object[0] };
            if (extra != null)
                foreach (var property in JsonSerializer.SerializeToElement(extra).EnumerateObject()) fields[property.Name] = property.Value;
            return JsonSerializer.Serialize(fields);
        }

        private static SkydiveRunner Runner(FakeDesk desk, List<Func<string, string, string>> turns, List<string> shell = null, Func<Action, IDisposable> watch = null)
        {
            int turn = 0;
            return new SkydiveRunner
            {
                Desktop = desk,
                Account = delegate { return "account"; },
                Hands = source => desk.Hands = new FakeHands(source.PointerX, source.PointerY),
                Elements = delegate { return new List<ScanTag> { new ScanTag { Name = "Wi-Fi", Kind = "button", Box = new Rectangle(100, 200, 40, 20), Score = 5 } }; },
                Surfaces = delegate { return new List<string> { "modal_wifi" }; },
                Shell = request => { shell?.Add(request); return true; },
                Handbook = delegate { return "Super+Shift+N opens Networks."; },
                Settle = delegate { },
                Announce = delegate { shell?.Add("capri-takeover"); },
                WatchTakeover = watch ?? (delegate { return null; }),
                Think = (jpeg, system, instruction) =>
                {
                    if (turn >= turns.Count) throw new Exception("Skydive asked for more turns than the check scripted.");
                    return turns[turn++](system, instruction);
                },
            };
        }

        internal static void Run(Pet pet, List<string> checks)
        {
            foreach (string chord in new[] { "SUPER+ESCAPE", "super+esc", "CTRL+ALT+F2", "CTRL+ALT+BACKSPACE" })
            {
                try { SkydiveRunner.Chord(chord); throw new Exception("Skydive allowed " + chord + "."); }
                catch (UnauthorizedAccessException) { }
            }
            if (SkydiveRunner.Chord("super+shift+BackSpace") != "SUPER+SHIFT+BACKSPACE" || SkydiveRunner.Chord("F5") != "F5") throw new Exception("Skydive refused a plain chord.");
            try { SkydiveRunner.Chord("CTRL+A+B"); throw new Exception("Skydive allowed a chord with two main keys."); }
            catch (InvalidOperationException) { }
            checks.Add("PASS Skydive presses any chord but SUPER+ESCAPE and the session-ending ones");

            ComputerFrame plain = new ComputerFrame { Area = new ComputerRect(0, 0, 100, 100), Width = 100, Height = 100 };
            foreach (string json in new[]
            {
                JsonSerializer.Serialize(new { action = "move", frame = plain.Id, previous_effect = "none", label = "Hover", risk = "none", secret = false, x = 5, y = 5 }),
                JsonSerializer.Serialize(new { action = "click", frame = plain.Id, previous_effect = "none", label = "Click", risk = "none", secret = false, x = 5, y = 5, button = "left", target = 2 }),
            })
            {
                try { ComputerAction.Parse(json, plain); throw new Exception("A window job took a Skydive-only action."); }
                catch (InvalidOperationException) { }
            }
            ComputerAction.Parse(JsonSerializer.Serialize(new { action = "click", frame = plain.Id, previous_effect = "none", label = "Click", risk = "none", secret = false, x = 5, y = 5, button = "left", target = 0, steps = new object[0] }), plain);
            checks.Add("PASS a window job still refuses Skydive's actions, targets and sequences");

            {
                FakeDesk desk = new FakeDesk();
                List<string> shell = new List<string>();
                SkydiveRunner runner = Runner(desk, new List<Func<string, string, string>>
                {
                    (system, instruction) =>
                    {
                        if (!system.Contains("CyberArch handbook") || !system.Contains("Super+Shift+N opens Networks.")) throw new Exception("Skydive wasn't given the CyberArch handbook.");
                        using JsonDocument state = JsonDocument.Parse(instruction);
                        if (state.RootElement.GetProperty("elements")[0].GetString() != "1 button \"Wi-Fi\" at 50,100 20x10" || state.RootElement.GetProperty("shell_surfaces")[0].GetString() != "modal_wifi") throw new Exception("Skydive's elements or shell surfaces were wrong: " + instruction);
                        return Act(desk, "press", "Open Networks with its key", new { keys = "SUPER+SHIFT+N", previous_effect = "none" });
                    },
                    (system, instruction) => Act(desk, "click", "Click Wi-Fi", new { target = 1, button = "left" }),
                    (system, instruction) => Act(desk, "sequence", "Scroll the list, then walk forward", new { steps = new object[]
                    {
                        new { action = "scroll", x = 480, y = 270, keys = "", button = "", amount = 3, duration = 0, text = "" },
                        new { action = "key_down", x = 0, y = 0, keys = "W", button = "", amount = 0, duration = 0, text = "" },
                        new { action = "wait", x = 0, y = 0, keys = "", button = "", amount = 0, duration = 20, text = "" },
                        new { action = "key_up", x = 0, y = 0, keys = "W", button = "", amount = 0, duration = 0, text = "" },
                    } }),
                    (system, instruction) => Act(desk, "shell", "Open the volume modal", new { name = "modal vol" }),
                    (system, instruction) => Act(desk, "done", "Networks is open with Wi-Fi picked."),
                }, shell);
                ComputerJob job = new ComputerJob { Task = "abre o modal de redes", Asked = "abre o modal de redes" };
                string result = runner.Run(job, CancellationToken.None);
                string log = string.Join(" | ", desk.Hands.Log);
                if (result != "Screen assessment: Networks is open with Wi-Fi picked." || log != "chord SUPER+SHIFT+N | glide 120 210 | click left | glide 960 540 | wheel 45 | kdown W | kup W" || job.TotalSteps != 4 || shell.Count != 2 || shell[0] != "capri-takeover" || shell[1] != "modal vol" || !desk.Hands.Released || !desk.Hands.Disposed)
                    throw new Exception("Skydive drove the desktop wrong: " + result + " / " + log);
                checks.Add("PASS Skydive glides to element targets, presses chords, runs sequences and shell requests, shows the takeover toast first, then lets go");

                desk = new FakeDesk { App = "kitty" };
                runner = Runner(desk, new List<Func<string, string, string>>
                {
                    (system, instruction) => Act(desk, "type", "Type ls", new { text = "ls", previous_effect = "none" }),
                });
                job = new ComputerJob { Task = "list my files", Asked = "list my files" };
                result = runner.Run(job, CancellationToken.None);
                if (result != "Should I type \"ls\" into the terminal?" + Security.Yes || job.Waiting == null || desk.Hands.Log.Count != 0) throw new Exception("Skydive typed into a terminal without asking: " + result);
                job.Approved = job.Waiting.ConsentKey;
                job.Waiting = null;
                runner = Runner(desk, new List<Func<string, string, string>>
                {
                    (system, instruction) => Act(desk, "type", "Type ls", new { text = "ls", previous_effect = "none" }),
                    (system, instruction) => Act(desk, "done", "ls ran."),
                });
                result = runner.Run(job, CancellationToken.None);
                if (result != "Screen assessment: ls ran." || string.Join(" | ", desk.Hands.Log) != "type ls") throw new Exception("An approved terminal step didn't go through: " + result);
                checks.Add("PASS Skydive asks before typing into a terminal and types once approved");

                desk = new FakeDesk();
                runner = Runner(desk, new List<Func<string, string, string>> { (system, instruction) => Act(desk, "click", "Click Shut down", new { x = 10, y = 10, button = "left", previous_effect = "none" }) });
                result = runner.Run(new ComputerJob { Task = "open settings", Asked = "open settings" }, CancellationToken.None);
                if (!result.StartsWith("Should I Click Shut down?", StringComparison.Ordinal) || desk.Hands.Log.Count != 0) throw new Exception("Skydive shut down without asking: " + result);
                checks.Add("PASS Skydive asks before power steps nobody asked for");

                desk = new FakeDesk();
                Action touched = null;
                runner = Runner(desk, new List<Func<string, string, string>>
                {
                    (system, instruction) => Act(desk, "key_down", "Hold W", new { keys = "W", previous_effect = "none" }),
                    (system, instruction) => { touched(); return Act(desk, "key_up", "Let go of W", new { keys = "W" }); },
                }, null, took => { touched = took; return null; });
                result = runner.Run(new ComputerJob { Task = "walk", Asked = "walk" }, CancellationToken.None);
                if (!result.StartsWith("You took over", StringComparison.Ordinal) || string.Join(" | ", desk.Hands.Log) != "kdown W" || !desk.Hands.Released) throw new Exception("Touching the desktop didn't stop Skydive and let go: " + result);
                checks.Add("PASS touching the desktop stops Skydive and releases held keys");

                desk = new FakeDesk();
                runner = Runner(desk, new List<Func<string, string, string>> { (system, instruction) => Act(desk, "shell", "Run something", new { name = "rm -rf /", previous_effect = "none" }) });
                try { runner.Run(new ComputerJob { Task = "x", Asked = "x" }, CancellationToken.None); throw new Exception("Skydive sent a shell request outside the list."); }
                catch (InvalidOperationException error) when (error.Message.Contains("CyberArch shell request")) { }
                checks.Add("PASS Skydive only sends listed CyberArch shell requests");
            }

            byte[] a = new byte[] { 10, 20, 30, 255, 10, 20, 30, 255 }, b = new byte[] { 13, 20, 30, 255, 10, 20, 30, 255 };
            if (SkydiveRunner.Difference(a, a) != 0 || Math.Abs(SkydiveRunner.Difference(a, b) - 0.5) > 1e-9) throw new Exception("Skydive's settle difference is wrong.");
            checks.Add("PASS Skydive settles on frame differences");

            Dictionary<string, object> stopped = pet.HandleCompanion(new Dictionary<string, object> { ["kind"] = "stop" });
            if (!(stopped.TryGetValue("ok", out object ok) && ok is bool yes && yes) || !(stopped.TryGetValue("stopped", out object any) && any is bool was && !was)) throw new Exception("The stop bridge kind answered wrong.");
            checks.Add("PASS the stop bridge kind stops her screen jobs");
        }
    }
}
