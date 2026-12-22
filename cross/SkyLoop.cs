using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CapriDesktop
{
    // a step that couldn't land (target gone, never showed up after scrolling...). not fatal, she re-plans
    internal sealed class SkyMiss : Exception { internal SkyMiss(string why) : base(why) { } }

    // skydive v2 loop.
    // fix #1: v1 shot the screen + asked a seeing model for EVERY click -> rate limits, 503s, "my screen is blind".
    // fix #2: now tree first. she reads the shell/app as text, plans a chunk, plays it, checks it locally.
    //         model calls are per chunk not per click, and screenshots only when there's no tree.
    // fix #3: smooth - no screenshot/think between steps, just a tree read (ms) + a tiny human pause
    internal sealed partial class SkydiveRunner
    {
        internal Func<SkyView> ReadView, ReadQuick;
        internal Func<string, string, int, string> Ask;
        internal Func<byte[], string, string, string> Peek;
        internal Func<string> BookJson = delegate { return ""; };
        internal Func<string, string> OpenApp = delegate { return "Apps can't be opened here."; };
        internal Func<string, string> OpenSite = delegate { return "Sites can't be opened here."; };
        internal Action<int> Nap;
        internal Action<string> Say;
        internal bool Classic;
        internal const int MostPlans = 6, MostMoves = 40;
        readonly Random rnd = new Random();

        bool diveReady => !Classic && ReadView != null && Ask != null;

        string diveLoop(ComputerJob job, ISkydiveHands hands, CancellationToken token)
        {
            SkyBook book = SkyBook.read(safe(BookJson));
            saidLast = null;
            var startModals = new HashSet<string>(glance(token).modals());
            var done = new List<string>();
            string note = null;
            bool wantEyes = false;
            int plans = 0, moves = 0;

            // fast path, no model at all
            var fast = SkyMoves.tryFast(job.Asked ?? job.Task, book);
            if (fast.Count > 0)
            {
                try
                {
                    foreach (var (skill, arg) in fast)
                    {
                        log("quick move " + skill + "(" + arg + ")");
                        runSkill(job, skill, arg, look(token), hands, book, token);
                        done.Add("skill " + skill + "(" + arg + ")");
                        moves++;
                    }
                    string fastGoal = fastCheck(fast, glance(token));
                    if (fastGoal == null) { tidy(job, startModals, hands, token); job.SliceEnd = "done"; return "Done: " + string.Join(", then ", fast.Select(f => saidLike(f.Skill, f.Arg, book))) + "."; }
                    note = fastGoal;
                }
                catch (SkyMiss miss) { note = "my quick move missed: " + miss.Message; log("quick move missed: " + miss.Message); }
            }

            while (plans < MostPlans && moves < MostMoves)
            {
                token.ThrowIfCancellationRequested();
                CheckAccount(job);
                SkyView v = look(token);
                // fix #14: no tree for the focused app used to mean a screenshot on plan 1, even for "open the wifi menu".
                // images are the slow + rate limited part (max pass counts 5k per pic), so text first, pic only when she asks or a step missed blind
                bool blindMiss = v.Nodes.Count == 0 && v.App != "desktop" && note != null && note.StartsWith("step ", StringComparison.Ordinal);
                string user = SkyPlan.askText(job, v, done, note);
                note = null;
                string reply;
                if (wantEyes || blindMiss)
                {
                    // the only place she still takes a picture
                    ComputerSnapshot snap = v.Snap ?? Look(token);
                    ComputerFrame frame = Capture(ref snap, token);
                    reply = thinking(() => (Peek ?? Think)(frame.Jpeg, SkyPlan.Rules + "\nA screenshot of the whole monitor is attached; x,y are in its pixels (" + frame.Width + "x" + frame.Height + ").", user), hands, token);
                    lastFrame = frame;
                }
                else { reply = thinking(() => Ask(SkyPlan.Rules, user, 900), hands, token); lastFrame = null; }
                wantEyes = false;
                plans++;
                log("plan " + plans + ": " + (reply.Length > 300 ? reply.Substring(0, 300) + "…" : reply).Replace("\n", " "));
                SkyPlanOut plan;
                try { plan = SkyPlan.parse(reply); }
                catch (InvalidOperationException bad) { note = "your last reply wasn't a usable plan (" + bad.Message + "), send just the JSON"; continue; }
                if (plan.Steps[0].Do != "done" && plan.Steps[0].Do != "ask") tell(plan.Say);

                SkyView planView = v;
                int ran = 0;
                string proof = null;
                foreach (SkyStep step in plan.Steps)
                {
                    token.ThrowIfCancellationRequested();
                    if (step.Do == "done" && ran > 0 && !proves(proof))
                    {
                        note = "you put done right after acting, without an expect that proves the goal; the list is fresh now - say done only if it shows the goal is met, else do the rest";
                        log("held a done that nothing proved yet");
                        break;
                    }
                    if (step.Do == "done") { tidy(job, startModals, hands, token); job.SliceEnd = "done"; return string.IsNullOrWhiteSpace(step.Say) ? "Done." : step.Say; }
                    if (step.Do == "ask") { job.SliceEnd = "ask"; return string.IsNullOrWhiteSpace(step.Say) ? "What should I do next?" : step.Say; }
                    if (step.Do == "look") { wantEyes = true; break; }
                    SkyView now = look(token);
                    string held = Gate(job, asAction(step), now.Snap ?? job.Binding);
                    if (held != null) { job.SliceEnd = "permission"; if (held.EndsWith(Security.Yes, StringComparison.Ordinal)) job.Waiting = asAction(step); return held; }
                    job.Approved = null;
                    try
                    {
                        ComputerJobs.Observe(job, asAction(step), () => { doStep(job, step, planView, now, hands, book, token); return ""; });
                    }
                    catch (SkyMiss miss) { note = "step \"" + step.what() + "\" didn't land: " + miss.Message; log("miss: " + note); break; }
                    moves++;
                    ran++;
                    proof = step.Expect;
                    job.TotalSteps++;
                    done.Add(step.what());
                    job.Steps.Add(step.what());
                    if (!string.IsNullOrWhiteSpace(step.Expect))
                    {
                        string off = expectHolds(step.Expect, token);
                        if (off != null && (step.Do == "click" || step.Do == "dbl") && Regex.IsMatch(step.Expect, @"^\s*(on|seen)\s*:", RegexOptions.IgnoreCase))
                        {
                            SkyView after = glance(token);
                            string shut = now.modals().FirstOrDefault(m => !after.modalOpen(m));
                            if (shut != null)
                            {
                                log("the " + shut + " modal closed itself after " + step.what() + ", counting it as applied");
                                done.Add("(the " + shut + " modal closed by itself right after that click - the shell applied the pick)");
                                off = null;
                            }
                        }
                        if (off != null) { note = "after \"" + step.what() + "\" I expected " + step.Expect + " but " + off; break; }
                    }
                    breath(token);
                }
                if (note == null && !wantEyes) note = "that chunk is done - check the list, say done if the goal is met, else plan the rest";
            }
            job.SliceEnd = "budget";
            return "I stopped after " + plans + " plans and " + moves + " moves without seeing the goal finished. Last: " + (done.Count == 0 ? "nothing" : done[^1]) + ".";
        }

        ComputerFrame lastFrame;

        // so i can read what she did in errors.txt instead of guessing
        static void log(string what) => Brain.Log("skydive", -1, what);

        string saidLast;

        static bool proves(string expect) => !string.IsNullOrWhiteSpace(expect) && Regex.IsMatch(expect, @"^\s*(on|lang|open|closed|app)\s*:", RegexOptions.IgnoreCase);

        void tell(string line)
        {
            line = (line ?? "").Trim();
            if (line.Length == 0 || line == saidLast) return;
            saidLast = line;
            try { Say?.Invoke(line); } catch (Exception) { }
        }

        static readonly Regex KeepOpen = new Regex(@"(?i)\b(open|show|leave|keep|abr[aei]r?|abre|mostr[ae]r?|deix[ae]r?|mant[eé]m)\b");

        void tidy(ComputerJob job, HashSet<string> startModals, ISkydiveHands hands, CancellationToken token)
        {
            if (KeepOpen.IsMatch(job.Asked ?? job.Task ?? "")) return;
            foreach (string m in glance(token).modals().Where(m => !startModals.Contains(m)).ToList())
            {
                try { closeModal(m, hands, token); log("closed " + m + " on the way out"); }
                catch (SkyMiss miss) { log("couldn't tidy " + m + ": " + miss.Message); }
            }
        }

        static string safe(Func<string> f) { try { return f?.Invoke() ?? ""; } catch (Exception) { return ""; } }

        SkyView look(CancellationToken token) => read(ReadView, token);

        SkyView glance(CancellationToken token) => read(ReadQuick ?? ReadView, token);

        SkyView read(Func<SkyView> reader, CancellationToken token)
        {
            for (int i = 0; ; i++)
            {
                token.ThrowIfCancellationRequested();
                try { return reader(); }
                catch (Exception e) when (i < 6 && Churn(e)) { if (token.WaitHandle.WaitOne(60)) token.ThrowIfCancellationRequested(); }
            }
        }

        // while the model thinks her cursor kinda breathes near where she's working so she doesn't look frozen
        string thinking(Func<string> call, ISkydiveHands hands, CancellationToken token)
        {
            Task<string> t = Task.Run(call);
            double ox = hands.X, oy = hands.Y;
            while (!t.Wait(350))
            {
                token.ThrowIfCancellationRequested();
                try { hands.Glide(ox + rnd.Next(-6, 7), oy + rnd.Next(-4, 5), token); } catch (InvalidOperationException) { }
            }
            return t.GetAwaiter().GetResult();
        }

        void breath(CancellationToken token) => pause(80 + rnd.Next(70), token);

        void pause(int ms, CancellationToken token)
        {
            if (Nap != null) { Nap(ms); return; }
            if (token.WaitHandle.WaitOne(ms)) token.ThrowIfCancellationRequested();
        }

        static ComputerAction asAction(SkyStep s)
        {
            string act = s.Do == "dbl" ? "double_click" : s.Do == "skill" ? "skill" : s.Do;
            return new ComputerAction { Action = act, Label = s.what(), Risk = string.IsNullOrEmpty(s.Risk) ? "none" : s.Risk, Text = s.Text, Keys = s.Keys, Name = s.Skill, Target = s.Id };
        }

        // ids come from the view the plan was made on; things move, so re-find by label in the fresh view
        SkyNode resolve(SkyStep step, SkyView planView, SkyView now)
        {
            SkyNode was = step.Id > 0 ? SkyTree.byId(planView, step.Id) : null;
            string want = !string.IsNullOrEmpty(step.Label) ? step.Label : was?.Label;
            if (was != null)
            {
                SkyNode same = now.Nodes.FirstOrDefault(n => n.Surface == was.Surface && n.Label == was.Label && n.Row == was.Row && n.Code == was.Code);
                if (same != null) return same;
            }
            SkyNode found = string.IsNullOrEmpty(want) ? null : SkyTree.find(now, want, was?.Surface);
            return found ?? (now == planView ? was : null);
        }

        (int X, int Y) aim(SkyStep step, SkyView planView, SkyView now, CancellationToken token)
        {
            if (step.X != null && step.Y != null)
            {
                if (lastFrame != null) return lastFrame.ToLogical(step.X.Value, step.Y.Value);
                return ((int)step.X.Value, (int)step.Y.Value);
            }
            SkyNode n = resolve(step, planView, now);
            if (n == null && (step.Id > 0 || !string.IsNullOrEmpty(step.Label)))
            {
                string want = step.Label ?? SkyTree.byId(planView, step.Id)?.Label;
                n = scrollTo(v => SkyTree.find(v, want), SkyTree.byId(planView, step.Id)?.Surface, token);
            }
            if (n == null) throw new SkyMiss("I couldn't find " + (step.Label ?? "#" + step.Id) + " on screen");
            return n.mid();
        }

        void doStep(ComputerJob job, SkyStep step, SkyView planView, SkyView now, ISkydiveHands hands, SkyBook book, CancellationToken token)
        {
            Action<double, double> touch = delegate { token.ThrowIfCancellationRequested(); };
            switch (step.Do)
            {
                case "click": case "dbl":
                {
                    var at = aim(step, planView, now, token);
                    hands.Glide(at.X, at.Y, token, touch);
                    hands.Click("left");
                    if (step.Do == "dbl") { pause(70, token); hands.Click("left"); }
                    return;
                }
                case "move": { var at = aim(step, planView, now, token); hands.Glide(at.X, at.Y, token, touch); return; }
                case "type":
                {
                    if (step.Id > 0 || !string.IsNullOrEmpty(step.Label)) { var at = aim(step, planView, now, token); hands.Glide(at.X, at.Y, token, touch); hands.Click("left"); pause(120, token); }
                    if (now.Snap?.Target.XWayland == true) throw new SkyMiss("typing into XWayland windows comes out wrong, they have to type there");
                    typeLikeAPerson(step.Text, hands, token);
                    return;
                }
                case "press": Press(hands, step.Keys); return;
                case "scroll":
                {
                    (int X, int Y) at;
                    try { at = step.Id > 0 || !string.IsNullOrEmpty(step.Label) ? aim(step, planView, now, token) : scrollSpot(now, now.modals().FirstOrDefault()); }
                    catch (SkyMiss) { at = scrollSpot(now, now.modals().FirstOrDefault()); }
                    hands.Glide(at.X, at.Y, token, touch);
                    hands.Wheel(step.Amount * 15);
                    return;
                }
                case "wait": pause(step.Ms, token); return;
                case "skill": runSkill(job, step.Skill, step.Arg, now, hands, book, token); return;
            }
            throw new SkyMiss("I don't know how to " + step.Do);
        }

        // short bursts so u can watch it type. the keymap trick types a chunk in one go
        void typeLikeAPerson(string text, ISkydiveHands hands, CancellationToken token)
        {
            for (int i = 0; i < text.Length;)
            {
                token.ThrowIfCancellationRequested();
                int n = Math.Min(text.Length - i, 3 + rnd.Next(3));
                if (char.IsHighSurrogate(text[i + n - 1]) && i + n < text.Length) n++;
                hands.Type(text.Substring(i, n));
                i += n;
                pause(25 + rnd.Next(30), token);
            }
        }

        // checks the step's promise on the tree. returns null when it holds, else what we saw. waits a bit for animations
        string expectHolds(string expect, CancellationToken token)
        {
            string kind = expect, arg = "";
            int colon = expect.IndexOf(':');
            if (colon > 0) { kind = expect.Substring(0, colon).Trim().ToLowerInvariant(); arg = expect.Substring(colon + 1).Trim(); }
            SkyView v = null;
            var clock = Stopwatch.StartNew();
            bool shellOnly = kind is "open" or "closed" or "lang" or "app";
            for (int i = 0; i < 2 || clock.ElapsedMilliseconds < 2500; i++)
            {
                v = shellOnly ? glance(token) : look(token);
                bool ok = kind switch
                {
                    "open" => v.modalOpen(arg),
                    "closed" => !v.modalOpen(arg),
                    "seen" => SkyTree.find(v, arg) != null,
                    "on" => SkyTree.find(v, arg)?.Selected == true,
                    "lang" => string.Equals(v.Lang, arg, StringComparison.OrdinalIgnoreCase),
                    "app" => v.App.IndexOf(arg, StringComparison.OrdinalIgnoreCase) >= 0,
                    _ => true,
                };
                if (ok) return null;
                pause(150, token);
            }
            return kind switch
            {
                "open" or "closed" => "open modals are " + (v.modals().Any() ? string.Join(", ", v.modals()) : "none"),
                "lang" => "the shell language is " + v.Lang,
                "app" => "the focused app is " + v.App,
                _ => "I don't see it",
            };
        }

        // wheel over a surface until the thing shows up. down first, then back up. no model calls
        SkyNode scrollTo(Func<SkyView, SkyNode> want, string surface, CancellationToken token)
        {
            SkyView v = look(token);
            SkyNode hit = want(v);
            if (hit != null) return hit;
            foreach (int dir in new[] { 1, -1 })
            {
                string lastSig = null;
                int stuck = 0;
                for (int i = 0; i < 24; i++)
                {
                    var sw = Stopwatch.StartNew();
                    var (x, y) = scrollSpot(v, surface);
                    handsNow.Glide(x, y, token);
                    long glided = sw.ElapsedMilliseconds;
                    handsNow.Wheel(dir * 45);
                    pause(110, token);
                    v = look(token);
                    if (sw.ElapsedMilliseconds > 3000) log("slow scroll step: glide " + glided + "ms, total " + sw.ElapsedMilliseconds + "ms");
                    hit = want(v);
                    if (hit != null) return hit;
                    string sig = v.sig();
                    stuck = sig == lastSig ? stuck + 1 : 0;
                    if (stuck >= 2) break;
                    lastSig = sig;
                }
            }
            return null;
        }

        (int, int) scrollSpot(SkyView v, string surface)
        {
            if (surface != null && v.Boxes.TryGetValue("modal_" + surface, out ComputerRect r) && r.Width > 0)
            {
                // middle-ish of the body, away from tabs up top
                var body = v.Nodes.Where(n => n.Surface == surface && n.Kind != "tab").ToList();
                if (body.Count > 0) return ((int)body.Average(n => n.mid().X), (int)body.Average(n => n.mid().Y));
                return (r.X + r.Width / 2, r.Y + r.Height * 2 / 3);
            }
            return (v.Screen.X + v.Screen.Width / 2, v.Screen.Y + v.Screen.Height / 2);
        }

        ISkydiveHands handsNow;

        SkyView waitFor(Func<SkyView, bool> ok, int ms, CancellationToken token)
        {
            var sw = Stopwatch.StartNew();
            SkyView v;
            do
            {
                v = glance(token);
                if (ok(v)) return v;
                pause(120, token);
            } while (sw.ElapsedMilliseconds < ms);
            return null;
        }

        void runSkill(ComputerJob job, string skill, string arg, SkyView v, ISkydiveHands hands, SkyBook book, CancellationToken token)
        {
            handsNow = hands;
            string name = (skill ?? "").Trim();
            switch (name)
            {
                case "openModal": openModal((arg ?? "").Trim().ToLowerInvariant(), hands, book, token); return;
                case "closeModal": closeModal((arg ?? "").Trim().ToLowerInvariant(), hands, token); return;
                case "goWs": goWs(arg, hands, token); return;
                case "openApp":
                {
                    string before = look(token).App;
                    string said = OpenApp(arg ?? "") ?? "";
                    // dont trust the wording, trust the focus. only call it a miss if nothing came up AND it sounded like a no
                    if (waitFor(x => x.App != before && x.App != "desktop", 6000, token) == null && System.Text.RegularExpressions.Regex.IsMatch(said, @"(?i)\b(couldn'?t|can'?t|isn'?t|not installed|no app|nothing (matches|called))\b")) throw new SkyMiss(said);
                    return;
                }
                case "openUrl":
                {
                    string said = OpenSite(arg ?? "");
                    if (said != null && said.StartsWith("Couldn't", StringComparison.OrdinalIgnoreCase)) throw new SkyMiss(said);
                    pause(1500, token);
                    return;
                }
                case "scrollTo":
                    if (scrollTo(x => SkyTree.find(x, arg), v.modals().FirstOrDefault(), token) == null) throw new SkyMiss("scrolled but never saw " + arg);
                    return;
                case "cyberLang": cyberLang(arg, hands, book, token); return;
                case "cyberTheme": cyberTheme(arg, hands, book, token); return;
            }
            throw new SkyMiss("I don't have a move called " + name);
        }

        void openModal(string name, ISkydiveHands hands, SkyBook book, CancellationToken token)
        {
            if (look(token).modalOpen(name)) return;
            // real keybind first, like a person. socket only if the bind didn't open it
            string chord = book.chordFor(name);
            if (chord != null)
            {
                try { Press(hands, chord); } catch (UnauthorizedAccessException) { chord = null; }
                // fix #9: under load the bind opens it but slow (>1.4s), and then the socket "modal x" TOGGLED it shut again lol. wait longer + recheck
                if (chord != null && waitFor(x => x.modalOpen(name), 4000, token) != null) return;
                if (look(token).modalOpen(name)) return;
            }
            Shell("modal " + name);
            if (waitFor(x => x.modalOpen(name), 4000, token) == null) throw new SkyMiss(name + " never opened");
        }

        void closeModal(string name, ISkydiveHands hands, CancellationToken token)
        {
            if (!glance(token).modalOpen(name)) return;
            hands.Tap("Escape");
            if (waitFor(x => !x.modalOpen(name), 2500, token) != null) return;
            if (!glance(token).modalOpen(name)) return;
            Shell("modal " + name);
            if (waitFor(x => !x.modalOpen(name), 2500, token) == null) throw new SkyMiss(name + " wouldn't close");
        }

        void goWs(string arg, ISkydiveHands hands, CancellationToken token)
        {
            if (!int.TryParse((arg ?? "").Trim(), out int n) || n < 1 || n > 10) throw new SkyMiss("workspaces are 1 to 10");
            if (look(token).Ws == n) return;
            Press(hands, "SUPER+" + (n == 10 ? "0" : n.ToString()));
            waitFor(x => x.Ws == n, 1500, token);
        }

        // "muda meu idioma": open settings, scroll to the language row, open the picker, pick, close. all by tree
        static string themeName(SkyNode n) => SkyBook.flat(SkyTree.clean(n.Label).Replace("★", "").Trim());

        void cyberTheme(string name, ISkydiveHands hands, SkyBook book, CancellationToken token)
        {
            string want = SkyBook.flat((name ?? "").Replace("★", "").Trim());
            if (want.Length == 0) throw new SkyMiss("which theme?");
            Action<double, double> touch = delegate { token.ThrowIfCancellationRequested(); };
            Func<SkyView, SkyNode> pick = x =>
            {
                var btns = x.Nodes.Where(n => n.Surface == "themesettings" && n.Kind == "btn" && n.Row.Length == 0 && n.Code.Length == 0).ToList();
                return btns.FirstOrDefault(n => themeName(n) == want)
                    ?? btns.FirstOrDefault(n => themeName(n).Length >= 4 && (want.StartsWith(themeName(n), StringComparison.Ordinal) || themeName(n).StartsWith(want.Split(' ')[0], StringComparison.Ordinal) && want.Split(' ')[0].Length >= 4));
            };
            openModal("themesettings", hands, book, token);
            SkyView v = look(token);
            SkyNode hit = pick(v);
            if (hit == null)
            {
                book.Labels.TryGetValue("cfg.tab.colors", out string colorsTab);
                SkyNode tab = v.Nodes.FirstOrDefault(n => n.Surface == "themesettings" && n.Kind == "tab" && (colorsTab == null ? n.Key.IndexOf("color", StringComparison.OrdinalIgnoreCase) >= 0 : SkyBook.flat(n.Label) == SkyBook.flat(colorsTab)));
                if (tab == null) throw new SkyMiss("I couldn't find the colors tab");
                var t = tab.mid();
                hands.Glide(t.X, t.Y, token, touch);
                hands.Click("left");
                hit = pick(waitFor(x => pick(x) != null, 5000, token) ?? look(token)) ?? scrollTo(pick, "themesettings", token);
                if (hit == null) throw new SkyMiss("there's no theme called " + name);
            }
            log("theme button: " + hit.Label + (hit.Selected == true ? " (already on)" : ""));
            if (hit.Selected == true) { closeModal("themesettings", hands, token); return; }
            if (!clickSure(pick, hands, token)) throw new SkyMiss("the " + name + " button kept moving under me");
            SkyView after = waitFor(x => !x.modalOpen("themesettings") || pick(x)?.Selected == true, 6000, token);
            if (after == null) throw new SkyMiss("I clicked " + name + " but the shell didn't take it");
            if (after.modalOpen("themesettings")) closeModal("themesettings", hands, token);
            log("theme is " + name + " now");
        }

        void cyberLang(string code, ISkydiveHands hands, SkyBook book, CancellationToken token)
        {
            code = (code ?? "").Trim().ToLowerInvariant();
            if (code.Length == 0) throw new SkyMiss("which language?");
            if (string.Equals(look(token).Lang, code, StringComparison.OrdinalIgnoreCase)) return;
            Action<double, double> touch = delegate { token.ThrowIfCancellationRequested(); };
            openModal("themesettings", hands, book, token);
            SkyView v = look(token);
            book.Labels.TryGetValue("cfg.tab.configuration", out string cfgTab);
            SkyNode tab = v.Nodes.FirstOrDefault(n => n.Surface == "themesettings" && n.Kind == "tab" && (cfgTab == null ? n.Key.EndsWith("config", StringComparison.Ordinal) : SkyBook.flat(n.Label) == SkyBook.flat(cfgTab)));
            if (tab != null && tab.Selected != true) { var t = tab.mid(); hands.Glide(t.X, t.Y, token, touch); hands.Click("left"); pause(250, token); }
            // fix #11: handbook timed out under load -> empty book -> she hunted for a row called "" forever.
            // the language row is the one whose button SHOWS a language name (ENGLISH / PORTUGUÊS / РУССКИЙ) - works in any shell language
            if (book.Langs.Count == 0) book = SkyBook.read(safe(BookJson));
            if (book.Langs.Count == 0) throw new SkyMiss("the shell didn't tell me its languages");
            var langNames = new HashSet<string>(book.Langs.Select(l => SkyBook.flat(l.Label)));
            book.Labels.TryGetValue("cfg.lang.label", out string rowName);
            log("looking for the language row (" + (rowName ?? "?") + ")");
            SkyNode row = scrollTo(x => x.Nodes.FirstOrDefault(n => n.Surface == "themesettings" && n.Kind == "btn" && n.Code.Length == 0 &&
                (langNames.Contains(SkyBook.flat(n.Label)) || !string.IsNullOrEmpty(rowName) && SkyBook.flat(n.Row) == SkyBook.flat(rowName))), "themesettings", token);
            if (row == null) throw new SkyMiss("I scrolled settings but never found the language row");
            log("found the language row: " + row.Label);
            string rowKey = rowName;
            if (!clickSure(x => x.Nodes.FirstOrDefault(n => n.Surface == "themesettings" && n.Kind == "btn" && SkyBook.flat(n.Row) == SkyBook.flat(row.Row)), hands, token)) throw new SkyMiss("the language row kept moving under me");
            if (waitFor(x => x.Nodes.Any(n => n.Code.Length > 0), 4000, token) == null) throw new SkyMiss("the language list didn't open");
            // fix #10: clicked ENGLISH, got RUSSIAN. the list was still settling after the read, so aim, re-read, then click.
            // and check what actually got set - if it's wrong, open the list again and fix it (2 tries)
            for (int tries = 0; tries < 2; tries++)
            {
                Func<SkyView, SkyNode> want = x => x.Nodes.FirstOrDefault(n => n.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
                if (scrollTo(want, "themesettings", token) == null) throw new SkyMiss("the list has no " + code);
                if (!clickSure(want, hands, token)) throw new SkyMiss("the " + code + " row kept moving under me");
                SkyView after = waitFor(x => x.Lang.Length > 0 && !x.Nodes.Any(n => n.Code.Length > 0), 6000, token) ?? look(token);
                if (string.Equals(after.Lang, code, StringComparison.OrdinalIgnoreCase)) break;
                log("picked the wrong language (" + after.Lang + "), fixing it");
                if (tries == 1) throw new SkyMiss("I clicked " + code + " but the shell is on " + after.Lang);
                SkyNode again = scrollTo(x => x.Nodes.FirstOrDefault(n => n.Surface == "themesettings" && n.Kind == "btn" && n.Code.Length == 0 && n.Row.Length > 0 && x.Nodes.Count(m => m.Row == n.Row) == 1 && SkyBook.flat(n.Label) == SkyBook.flat(book.Langs.FirstOrDefault(l => l.Code == after.Lang).Label ?? "")), "themesettings", token);
                if (again == null || !clickSure(x => x.Nodes.FirstOrDefault(n => n.Row == again.Row && n.Kind == "btn"), hands, token)) throw new SkyMiss("I picked " + after.Lang + " by mistake and couldn't reopen the list");
                if (waitFor(x => x.Nodes.Any(n => n.Code.Length > 0), 4000, token) == null) throw new SkyMiss("the language list didn't reopen");
            }
            log("language is " + code + " now");
            pause(250, token);
            closeModal("themesettings", hands, token);
        }

        // aim, breathe, re-read, make sure the thing is still under the cursor, then click. re-aims up to 3x if it moved
        bool clickSure(Func<SkyView, SkyNode> want, ISkydiveHands hands, CancellationToken token)
        {
            Action<double, double> touch = delegate { token.ThrowIfCancellationRequested(); };
            for (int i = 0; i < 3; i++)
            {
                SkyNode n = want(look(token)) ?? want(look(token));
                if (n == null) return false;
                var m = n.mid();
                hands.Glide(m.X, m.Y, token, touch);
                pause(180, token);
                SkyNode still = want(look(token)) ?? want(look(token));
                if (still == null) return false;
                if (hands.X >= still.Box.X + 2 && hands.X <= still.Box.X + still.Box.Width - 2 && hands.Y >= still.Box.Y + 2 && hands.Y <= still.Box.Y + still.Box.Height - 2)
                {
                    hands.Click("left");
                    return true;
                }
                log("target moved under the cursor, re-aiming");
            }
            return false;
        }

        // what she says back after a quick move. human words, not "skill cyberLang(en)"
        static string saidLike(string skill, string arg, SkyBook book)
        {
            switch (skill)
            {
                case "cyberLang":
                    string name = book.Langs.FirstOrDefault(l => l.Code == arg).Label;
                    return "CyberArch is in " + (string.IsNullOrEmpty(name) ? arg : name) + " now";
                case "cyberTheme": return "CyberArch's theme is " + arg.ToUpperInvariant() + " now";
                case "goWs": return "switched to workspace " + arg;
                case "openApp": return "opened " + arg;
                case "openModal": return "opened " + arg;
                case "closeModal": return "closed " + arg;
            }
            return skill + " " + arg;
        }

        // did the quick moves land? null = yes
        string fastCheck(List<(string Skill, string Arg)> fast, SkyView v)
        {
            foreach (var (skill, arg) in fast)
            {
                if (skill == "cyberLang" && !string.Equals(v.Lang, arg, StringComparison.OrdinalIgnoreCase)) return "the shell language is still " + v.Lang;
                if (skill == "goWs" && int.TryParse(arg, out int n) && v.Ws != n) return "we're on workspace " + v.Ws + " not " + n;
            }
            return null;
        }
    }
}
