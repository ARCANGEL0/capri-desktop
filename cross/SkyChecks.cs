using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CapriDesktop
{
    // smoke for skydive v2 - a fake cyberarch that reacts to her keys/wheel/clicks like the real one
    internal static class SkyChecks
    {
        const string Book = "{\"keys\":[{\"keys\":\"SUPER + SHIFT + BACKSPACE\",\"id\":\"cfg.keyhelp.theme_settings\"},{\"keys\":\"SUPER + SHIFT + N\",\"id\":\"cfg.keyhelp.networks\"}]," +
            "\"labels\":{\"cfg.lang.label\":\"IDIOMA\",\"cfg.tab.configuration\":\"CONFIGURAÇÃO\"},\"languages\":[{\"code\":\"en\",\"label\":\"ENGLISH\"},{\"code\":\"pt\",\"label\":\"PORTUGUÊS\"}]}";

        sealed class Shell
        {
            public readonly HashSet<string> Open = new HashSet<string>();
            public int Scroll, Ws = 1;
            public bool Picker, PickCloses;
            public string Lang = "pt";
            public readonly List<string> Log = new List<string>();
            static readonly ComputerRect Screen = new ComputerRect(0, 0, 1920, 1080);

            public SkyView view()
            {
                var v = new SkyView { Lang = Lang, App = "desktop", Ws = Ws, Screen = Screen };
                foreach (string m in Open) { v.Layers.Add("modal_" + m); v.Boxes["modal_" + m] = Screen; }
                if (Open.Contains("themesettings"))
                {
                    v.Nodes.Add(node("tab", "CONFIGURAÇÃO", "", "", 632, 52, true));
                    if (Picker)
                        for (int i = 0; i < 2; i++) v.Nodes.Add(node("btn", i == 0 ? "ENGLISH" : "PORTUGUÊS", "", i == 0 ? "en" : "pt", 400, 300 + i * 40, (i == 0 ? "en" : "pt") == Lang));
                    else
                    {
                        for (int i = 0; i < 6; i++) v.Nodes.Add(node("btn", "ON", "ROW " + (i + Scroll), "", 1620, 300 + i * 40, true));
                        if (Scroll >= 4) v.Nodes.Add(node("btn", Lang == "pt" ? "PORTUGUÊS" : "ENGLISH", "IDIOMA", "", 1372, 900, false));
                    }
                }
                if (Open.Contains("wifi")) v.Nodes.Add(node("row", "HomeNet", "", "", 800, 400, false));
                foreach (SkyNode n in v.Nodes) n.Surface = n.Label == "HomeNet" ? "wifi" : "themesettings";
                SkyTree.number(v);
                return v;
            }

            static SkyNode node(string kind, string label, string row, string code, int x, int y, bool on) =>
                new SkyNode { Src = "shell", Kind = kind, Label = label, Row = row, Code = code, Key = kind == "tab" ? "tab:config" : "k", Selected = on, Box = new ComputerRect(x, y, 200, 26) };

            public void click(double x, double y)
            {
                SkyNode hit = view().Nodes.FirstOrDefault(n => x >= n.Box.X && x < n.Box.X + n.Box.Width && y >= n.Box.Y && y < n.Box.Y + n.Box.Height);
                Log.Add("click " + (hit?.Label ?? "nothing"));
                if (hit == null) return;
                if (hit.Label == "HomeNet" && PickCloses) Open.Remove("wifi");
                if (hit.Row == "IDIOMA") Picker = true;
                else if (hit.Code.Length > 0) { Lang = hit.Code; Picker = false; }
            }
        }

        sealed class Hands : ISkydiveHands
        {
            readonly Shell shell;
            public Hands(Shell s) { shell = s; }
            public double X { get; private set; } = 10;
            public double Y { get; private set; } = 10;
            public void Sync(double x, double y) { X = x; Y = y; }
            public void Glide(double x, double y, CancellationToken token, Action<double, double> guard = null) { X = x; Y = y; }
            public void Relative(double dx, double dy) { }
            public void Click(string button = "left") => shell.click(X, Y);
            public void Down(string button = "left") { }
            public void Up(string button = "left") { }
            public void Wheel(int vertical, int horizontal = 0) { if (shell.Open.Contains("themesettings") && !shell.Picker) shell.Scroll = Math.Clamp(shell.Scroll + Math.Sign(vertical), 0, 6); shell.Log.Add("wheel"); }
            public void KeyDown(string key) { }
            public void KeyUp(string key) { }
            public void Tap(string key) { shell.Log.Add("tap " + key); if (key == "Escape") { if (shell.Picker) shell.Picker = false; else shell.Open.Clear(); } }
            public void Chord(string chord)
            {
                shell.Log.Add("chord " + chord);
                if (chord == "SUPER+SHIFT+BACKSPACE") shell.Open.Add("themesettings");
                if (chord == "SUPER+SHIFT+N") shell.Open.Add("wifi");
                if (chord.StartsWith("SUPER+", StringComparison.Ordinal) && int.TryParse(chord.Substring(6), out int n)) shell.Ws = n == 0 ? 10 : n;
            }
            public void Type(string text) => shell.Log.Add("type " + text);
            public void Release() { }
            public void Dispose() { }
        }

        sealed class Desk : IComputerDesktop
        {
            static readonly ComputerOutput Out = new ComputerOutput("DP-1", new ComputerRect(0, 0, 1920, 1080), 1, 0, 1920, 1080);
            public ComputerSnapshot Snapshot(string output = null, bool focus = false) =>
                new ComputerSnapshot("s", "l", new ComputerTarget("desktop", 1, "b", "desktop", Out.Area, 0, 1, null), Out, 10, 10, false);
            public ComputerFrame Capture(ComputerSnapshot source, bool crop, CancellationToken token) => throw new Exception("v2 took a screenshot it didn't need.");
            public void Move(int x, int y, CancellationToken token) { }
        }

        static SkydiveRunner runner(Shell shell, Func<string, string> ask, List<string> asked)
        {
            return new SkydiveRunner
            {
                Desktop = new Desk(), Account = delegate { return "a"; }, Hands = _ => new Hands(shell),
                ReadView = shell.view, BookJson = () => Book, Nap = _ => { },
                Ask = (system, user, limit) => { asked.Add(user); return ask(user); },
                Peek = delegate { throw new Exception("v2 asked for eyes it didn't need."); },
                Think = delegate { throw new Exception("v2 used the old per-step loop."); },
                OpenApp = app => { shell.Log.Add("open " + app); return "Opened " + app + "."; },
            };
        }

        internal static void Run(List<string> checks)
        {
            var layers = SkyTree.layerBoxes("{\"DP-1\":{\"levels\":{\"2\":[{\"namespace\":\"modal_vol\",\"x\":100,\"y\":50,\"w\":960,\"h\":540}]}}}");
            var nodes = new List<SkyNode>();
            string lang = SkyTree.readShell("{\"lang\":\"pt\",\"modals\":[{\"name\":\"vol\",\"open\":true,\"w\":1920,\"h\":1080,\"regions\":[{\"kind\":\"btn\",\"label\":\"MUTE ▾\",\"row\":\"SAÍDA\",\"x\":200,\"y\":100,\"w\":80,\"h\":20}]}]}", layers, nodes);
            if (lang != "pt" || nodes.Count != 1 || nodes[0].Box != new ComputerRect(200, 100, 40, 10) || nodes[0].Label != "MUTE") throw new Exception("The shell tree landed in the wrong place on screen: " + (nodes.Count > 0 ? nodes[0].Box.ToString() : "none"));
            checks.Add("PASS skydive v2 maps the shell's own clickable boxes onto the screen through its layer");

            SkyPlanOut plan = SkyPlan.parse("sure!\n```json\n{\"steps\":[{\"do\":\"click\",\"id\":2,\"expect\":\"seen:IDIOMA\"},{\"do\":\"done\",\"say\":\"ok\"}]}\n```");
            if (plan.Steps.Count != 2 || plan.Steps[0].Id != 2 || plan.Steps[0].Expect != "seen:IDIOMA") throw new Exception("A plan wrapped in chatter didn't parse.");
            try { SkyPlan.parse("{\"steps\":[{\"do\":\"press\",\"keys\":\"SUPER+ESCAPE\"}]}"); throw new Exception("A plan pressing SUPER+ESCAPE parsed."); }
            catch (UnauthorizedAccessException) { }
            checks.Add("PASS skydive v2 reads a plan out of a chatty reply and refuses session-ending keys");

            SkyBook book = SkyBook.read(Book);
            var a = SkyMoves.tryFast("capri muda meu idioma para inglês", book);
            var b = SkyMoves.tryFast("open firefox on workspace 3", book);
            var c = SkyMoves.tryFast("what language is this text in english", book);
            if (a.Count != 1 || a[0] != ("cyberLang", "en") || b.Count != 2 || b[0] != ("goWs", "3") || b[1] != ("openApp", "firefox") || c.Count != 0)
                throw new Exception("The quick grammar misread an ask.");
            var th = SkyMoves.tryFast("capri, o tema ainda tá netwatch, muda pra synthwave por favor", book);
            var th2 = SkyMoves.tryFast("change my cyberarch theme to 'Blade'", book);
            var th3 = SkyMoves.tryFast("what theme are you on", book);
            if (th.Count != 1 || th[0] != ("cyberTheme", "synthwave") || th2.Count != 1 || th2[0] != ("cyberTheme", "Blade") || th3.Count != 0)
                throw new Exception("The quick grammar misread a theme ask: " + string.Join(",", th) + " | " + string.Join(",", th2) + " | " + string.Join(",", th3));
            checks.Add("PASS skydive v2 knows quick asks (language, theme, app on a workspace) and leaves questions alone");

            var shell = new Shell();
            var asked = new List<string>();
            var job = new ComputerJob { Task = "change the cyberarch language", Asked = "muda o idioma do cyberarch para inglês" };
            string result = runner(shell, user => throw new Exception("The quick language change asked a model: " + user.Substring(0, Math.Min(400, user.Length)) + " / log " + string.Join(", ", shell.Log)), asked).Run(job, CancellationToken.None);
            if (shell.Lang != "en" || shell.Open.Count != 0 || asked.Count != 0 || !result.StartsWith("Done", StringComparison.Ordinal) || !shell.Log.Contains("chord SUPER+SHIFT+BACKSPACE") || !shell.Log.Contains("click ENGLISH") || !shell.Log.Contains("wheel"))
                throw new Exception("The CyberArch language change didn't drive the shell: " + result + " / " + string.Join(", ", shell.Log));
            checks.Add("PASS skydive v2 changes the CyberArch language with her own keys, wheel and clicks, and no model call or screenshot");

            shell = new Shell();
            asked.Clear();
            int calls = 0;
            job = new ComputerJob { Task = "open my networks and pick HomeNet", Asked = "abre as redes e escolhe a HomeNet" };
            result = runner(shell, user =>
            {
                calls++;
                if (calls == 1) return "{\"steps\":[{\"do\":\"skill\",\"skill\":\"openModal\",\"arg\":\"wifi\",\"expect\":\"open:wifi\"},{\"do\":\"click\",\"label\":\"HomeNet\"},{\"do\":\"done\",\"say\":\"Not proven.\"}]}";
                if (calls == 2 && user.Contains("without an expect that proves the goal")) return "{\"steps\":[{\"do\":\"done\",\"say\":\"HomeNet picked.\"}]}";
                throw new Exception("The planner was asked again mid-chunk, or an unproven done wasn't held: " + user.Substring(0, Math.Min(300, user.Length)));
            }, asked).Run(job, CancellationToken.None);
            if (result != "HomeNet picked." || calls != 2 || !shell.Log.Contains("chord SUPER+SHIFT+N") || !shell.Log.Contains("click HomeNet") || !asked[0].Contains("open shell modals: none"))
                throw new Exception("A planned chunk didn't play out from one text call: " + result + " / " + string.Join(", ", shell.Log));
            checks.Add("PASS skydive v2 plays a whole planned chunk from one text-only call, opening modals by keybind and clicking by label, and holds a done nothing proved");

            shell = new Shell();
            calls = 0;
            job = new ComputerJob { Task = "open settings and turn something on", Asked = "open settings and switch the idioma row" };
            result = runner(shell, user =>
            {
                calls++;
                if (calls == 1) return "{\"steps\":[{\"do\":\"click\",\"label\":\"NOT THERE\",\"expect\":\"open:themesettings\"}]}";
                if (!user.Contains("didn't land")) throw new Exception("The re-plan didn't say what missed.");
                return "{\"steps\":[{\"do\":\"done\",\"say\":\"Gave up nicely.\"}]}";
            }, asked).Run(job, CancellationToken.None);
            if (result != "Gave up nicely." || calls != 2) throw new Exception("A missed step didn't come back as a re-plan with a note: " + result);
            checks.Add("PASS a step that can't land comes back to the planner with what went wrong instead of killing the job");

            if (SkyPlan.parse("{\"steps\":[],\"say\":\"Already closed.\"}").Steps[0].Do != "done") throw new Exception("An empty plan with a closing line wasn't read as done.");
            shell = new Shell();
            calls = 0;
            SkydiveRunner blind = runner(shell, user => { calls++; return "{\"steps\":[],\"say\":\"Nothing to do.\"}"; }, asked);
            blind.ReadView = () => { SkyView v = shell.view(); v.App = "firefox"; return v; };
            result = blind.Run(new ComputerJob { Task = "open the wifi menu", Asked = "open the wifi menu" }, CancellationToken.None);
            if (result != "Nothing to do." || calls != 1) throw new Exception("An app with no tree didn't get a text-only first plan: " + result + " / calls " + calls);
            checks.Add("PASS an app with no tree still gets a text-only first plan, and an empty plan that says it's finished counts as done");

            shell = new Shell { PickCloses = true };
            calls = 0;
            var said = new List<string>();
            SkydiveRunner talker = runner(shell, user =>
            {
                calls++;
                return "{\"steps\":[{\"do\":\"skill\",\"skill\":\"openModal\",\"arg\":\"wifi\",\"expect\":\"open:wifi\"},{\"do\":\"click\",\"label\":\"HomeNet\",\"expect\":\"on:HomeNet\"},{\"do\":\"done\",\"say\":\"HomeNet it is.\"}],\"say\":\"conectando na HomeNet\"}";
            }, asked);
            talker.Say = said.Add;
            result = talker.Run(new ComputerJob { Task = "join HomeNet", Asked = "me conecta na HomeNet" }, CancellationToken.None);
            if (result != "HomeNet it is." || calls != 1 || said.Count != 1 || said[0] != "conectando na HomeNet")
                throw new Exception("A pick that closes its modal wasn't counted as applied, or her plan line wasn't said live: " + result + " / calls " + calls + " / said " + string.Join("|", said));
            checks.Add("PASS a pick that closes its own modal counts as applied without a re-plan, and her plan line is said live while she works");

            shell = new Shell();
            calls = 0;
            result = runner(shell, user => ++calls == 1 ? "{\"steps\":[{\"do\":\"skill\",\"skill\":\"openModal\",\"arg\":\"wifi\",\"expect\":\"open:wifi\"},{\"do\":\"scroll\",\"id\":999,\"amount\":5},{\"do\":\"click\",\"label\":\"HomeNet\"}],\"say\":\"ok\"}" : "{\"steps\":[{\"do\":\"done\",\"say\":\"Picked.\"}]}", asked)
                .Run(new ComputerJob { Task = "pick HomeNet", Asked = "pick HomeNet in the networks" }, CancellationToken.None);
            if (result != "Picked." || calls != 2 || shell.Open.Count != 0 || !shell.Log.Contains("click HomeNet"))
                throw new Exception("A scroll over a made-up id stopped the chunk, or the modal she opened was left open: " + result + " / " + string.Join(", ", shell.Log));
            checks.Add("PASS a scroll over a made-up id still scrolls, and modals she opened get closed when the job is done");
        }
    }
}
