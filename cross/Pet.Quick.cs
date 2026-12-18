using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        internal string QuickFolder { get { return folder; } }
        internal bool QuickLinked { get { return LinkedDiscord; } }
        internal bool QuickHidden { get { return Away; } }
        internal bool QuickHoloOpen { get { return InHoloCall || conversing || Listening; } }

        private void SetUpQuick()
        {
            GlassSettings.QuickRows = delegate { return ShellQuickRows(GlassQuick.Rows(this)); };
            if (Program.Smoke == null) GlassQuick.Start(this);
        }

        private static List<GlassRow> ShellQuickRows(List<GlassRow> rows)
        {
            if (!Plugins.IsOn("cybershell")) return rows;
            GlassRow open = rows.Find(row => row.Id == "quick_key");
            if (open == null) return rows;
            open.Hint = "Open CYBERSHELL SETTINGS (Super+Shift+Return) and change the keybind for quickhacks.";
            open.Value = delegate { return "CYBERSHELL SETTINGS"; };
            open.Dimmed = delegate { return true; };
            open.OptionEnabled = delegate { return false; };
            open.Pick = delegate { };
            open.Step = delegate { };
            return rows;
        }

        internal ExplorePage QuickFront() { return FrontPage(); }

        internal bool QuickOwnFront() { return OwnWindowActive(); }

        internal string QuickPlay()
        {
            Hear("play the game for me", false);
            return null;
        }

        internal string QuickSkip()
        {
            Hands.Do("media", new ToolArguments { Action = "next" });
            return null;
        }

        internal string QuickJoin()
        {
            if (!LinkedDiscord || !DiscordBot.JoinOwner(delegate(string result, bool joined)
            {
                Dispatcher.UIThread.Post(delegate { Program.Guard(delegate { if (!quitting && !joined) Talk.Answer("(Discord)", result); }); });
            })) return "DISCORD NOT LINKED";
            return null;
        }

        internal string QuickHolo()
        {
            if (QuickHoloOpen)
            {
                StopListening();
                EndConversation();
            }
            else VoiceTurn();
            return null;
        }

        internal string QuickQuiet()
        {
            ToggleShush(false);
            return null;
        }

        internal string QuickHide()
        {
            MainframeToggleHidden();
            return null;
        }

        internal string QuickHologram()
        {
            bool on = !Saved.Hologram;
            try { SetHologram(on); }
            catch (Exception error) { Brain.Log("hologram", -1, error.Message); return "FAILED"; }
            return Saved.Hologram == on ? null : "ANIMATION OFF";
        }

        internal Dictionary<string, object> ToolsCompanion(Dictionary<string, object> request)
        {
            string run = HuskJson.Text(request, "run");
            return Dispatcher.UIThread.InvokeAsync(delegate
            {
                GlassQuickTool[] tools = QuickTools();
                if (run == "scan" || run == "translate")
                {
                    GlassQuickTool scan = Array.Find(tools, t => t.Id == run);
                    string blocked = scan == null ? "UNAVAILABLE" : scan.Why();
                    if (blocked != null) return HuskJson.Map("ok", false, "line", "NOT NOW. " + blocked);
                    return HuskJson.Map("ok", true, "line", ScanWindow(HuskJson.Text(request, "image"), run == "translate"));
                }
                if (run.Length == 0)
                {
                    List<object> list = new List<object>();
                    foreach (GlassQuickTool tool in tools)
                    {
                        string why = null, tag = "READY";
                        try { why = tool.Why(); } catch (Exception) { }
                        try { tag = tool.Tag(); } catch (Exception) { }
                        list.Add(HuskJson.Map("id", tool.Id, "name", tool.Name, "icon", tool.Icon, "tag", tag, "why", why ?? "", "what", tool.What ?? ""));
                    }
                    return HuskJson.Map("ok", true, "tools", list);
                }
                foreach (GlassQuickTool tool in tools)
                {
                    if (tool.Id != run) continue;
                    string why = null;
                    try { why = tool.Why(); } catch (Exception) { }
                    if (why != null) return HuskJson.Map("ok", false, "line", "NOT NOW. " + why);
                    if (tool.Slow)
                    {
                        GlassQuickTool slow = tool;
                        System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { slow.Run(); } catch (Exception) { } });
                        return HuskJson.Map("ok", true, "line", tool.Done());
                    }
                    string line = null;
                    try { line = tool.Run == null ? null : tool.Run(); } catch (Exception error) { line = error.Message; }
                    return HuskJson.Map("ok", true, "line", line ?? tool.Done());
                }
                return HuskJson.Map("ok", false, "error", "unknown_tool");
            }).GetAwaiter().GetResult();
        }

        private string ScanWindow(string path, bool translate)
        {
            string file = System.IO.Path.GetFileName(path ?? "");
            if (!file.StartsWith("cyberarch-scan-", StringComparison.Ordinal) || !file.EndsWith(".png", StringComparison.Ordinal) || System.IO.Path.GetDirectoryName(path) != System.IO.Path.GetTempPath().TrimEnd('/')) return "NO IMAGE";
            byte[] png = null;
            try { png = System.IO.File.ReadAllBytes(path); }
            catch (Exception) { }
            finally { try { System.IO.File.Delete(path); } catch (Exception) { } }
            byte[] shot = png == null ? null : Eyes.Jpeg(png, 1600);
            if (shot == null) return "NO IMAGE";
            int ticket = ++asking;
            string label = translate ? "[translate app]" : "[scan app]";
            string ask = translate
                ? "They held up the app they have open and want its text translated. Translate all the readable text in this image into the language they talk to you in, English if unsure. Keep it close to the original, keep names, numbers and code as they are, and put one short in-character line before the translation."
                : "They held up the app they have open for you to scan. Scan this image and tell me what you see in detail. Stay in character and talk to them about it.";
            Talk.Thinking(label);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string said;
                try { said = Brain.See(shot, Brain.Persona + Brain.Speech(), ask, translate ? 900 : 500); }
                catch (Exception error) { said = Brain.Explain(error, Brain.Remote) ?? "My scan glitched out. Try again."; }
                if (string.IsNullOrWhiteSpace(said)) said = "Scan came back empty. Weird.";
                Dispatcher.UIThread.Post(delegate
                {
                    if (ticket != asking) return;
                    Brain.Remember(label + (translate ? " (They showed you a screenshot of the app they have open and asked you to translate its text.)" : " (They showed you a screenshot of the app they have open and asked you to scan it.)"), said);
                    Reply(ticket, label, said);
                });
            });
            return "SCANNING";
        }

        private GlassQuickTool[] QuickTools()
        {
            List<GlassQuickTool> tools = new List<GlassQuickTool>(GlassQuickTools.All);
            tools.Add(new GlassQuickTool
            {
                Id = "scan", Name = "SCAN", Icon = "holo", Hue = GlassHue.Cyan,
                What = "She looks at the window you have focused and tells you what she sees.",
                Done = delegate { return "SCANNING"; },
                Why = ScanBlocked
            });
            tools.Add(new GlassQuickTool
            {
                Id = "translate", Name = "TRANSLATE", Icon = "holo", Hue = GlassHue.Cyan,
                What = "She translates the text in the window you have focused.",
                Done = delegate { return "TRANSLATING"; },
                Why = ScanBlocked
            });
            tools.Add(new GlassQuickTool
            {
                Id = "hologram", Name = "HOLOGRAM", Icon = "holo", Hue = GlassHue.Cyan,
                What = "Clicks go through her until you turn it off.",
                Tag = delegate { return Saved.Hologram ? "HOLOGRAM ON" : "HOLOGRAM OFF"; },
                Done = delegate { return Saved.Hologram ? "HOLOGRAM ON" : "HOLOGRAM OFF"; },
                Why = delegate { return Saved.PngOnly ? "ANIMATION OFF" : null; },
                Run = QuickHologram
            });
            return tools.ToArray();
        }

        private string ScanBlocked() { return Brain.Model == null ? "BRAIN OFFLINE" : Unseeing() != null ? "BRAIN CAN'T SEE" : away ? "SHE'S HIDDEN" : null; }
    }
}
