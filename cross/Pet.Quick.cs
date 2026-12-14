using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Platform;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        private static readonly string[] QuickActions = { "open", "use", "pick", "next", "prev", "cancel", "shot" };
        private GlassQuickView quickView;
        private GlassQuickWindow quickWindow;
        private volatile bool quickMusic = true, quickGame = true, quickHands = true, quickShell;
        private int quickProbing;

        internal Dictionary<string, object> ToolsCompanion(Dictionary<string, object> request)
        {
            string run = HuskJson.Text(request, "run");
            if (run.Length == 0)
            {
                Task.WaitAll(new[]
                {
                    Task.Run(delegate { try { quickMusic = Music.Playing(); } catch (Exception) { } }),
                    Task.Run(delegate { try { quickHands = ComputerJobs.Supported; } catch (Exception) { } }),
                    Task.Run(delegate { try { quickGame = Hands.GameOpen != null && Hands.GameOpen() != null; } catch (Exception) { } })
                }, 400);
            }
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

        internal Dictionary<string, object> QuickCompanion(Dictionary<string, object> request)
        {
            string action = HuskJson.Text(request, "action");
            if (Array.IndexOf(QuickActions, action) < 0) return HuskJson.Map("ok", false, "error", "bad_action");
            object raw = HuskJson.Get(request, "index");
            string text = raw is HuskNumber ? ((HuskNumber)raw).Text : raw as string ?? "";
            int index = -1;
            if (text.Length > 0 && (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out index) || index < 1 || index > 9))
                return HuskJson.Map("ok", false, "error", "bad_index");
            Dispatcher.UIThread.Post(delegate { Quick(action, text.Length > 0 ? index - 1 : -1); });
            return HuskJson.Map("ok", true);
        }

        private void Quick(string action, int index)
        {
            if (Program.Smoke != null || quitting) return;
            double now = GlassClock.Now;
            if (action == "open") { QuickOpen(now); return; }
            if (action == "shot") { QuickShot(); return; }
            if (quickView == null) return;
            if (action == "cancel") { if (quickView.State == GlassQuickState.Open) quickView.Close(now); else if (quickView.State != GlassQuickState.Closed) quickWindow.Cancel(); }
            else if (action == "use") { if (index >= 0) quickView.Use(index, now); else quickView.Release(now); }
            else if (action == "pick" && index >= 0) quickView.Walk(index, now);
            else if (action == "next") quickView.Scroll(1);
            else if (action == "prev") quickView.Scroll(-1);
            quickWindow.Kick();
        }

        private async void QuickOpen(double now)
        {
            try
            {
                if (quickView == null)
                {
                    quickView = new GlassQuickView { Tools = QuickTools(), Announce = ShellToast };
                    quickWindow = new GlassQuickWindow(quickView);
                }
                if (quickView.State == GlassQuickState.Open && quickWindow.IsVisible) { quickView.Again(now); quickWindow.Kick(); return; }
                QuickProbe();
                quickView.Open(now);
                string previous = null, output = null;
                HyprlandDesktop desktop = HyprlandDesktop.Current;
                if (desktop != null)
                {
                    try
                    {
                        Task<string> active = desktop.QueryAsync("j/activewindow", CancellationToken.None), monitors = desktop.QueryAsync("j/monitors", CancellationToken.None);
                        await Task.WhenAny(Task.WhenAll(active, monitors), Task.Delay(400));
                        if (active.IsCompletedSuccessfully)
                            using (JsonDocument found = JsonDocument.Parse(active.Result))
                                if (found.RootElement.ValueKind == JsonValueKind.Object && found.RootElement.TryGetProperty("address", out JsonElement address) && address.ValueKind == JsonValueKind.String)
                                    previous = "address:" + address.GetString();
                        if (monitors.IsCompletedSuccessfully)
                            using (JsonDocument found = JsonDocument.Parse(monitors.Result))
                                foreach (JsonElement row in found.RootElement.EnumerateArray())
                                    if (row.TryGetProperty("focused", out JsonElement focused) && focused.ValueKind == JsonValueKind.True && row.TryGetProperty("name", out JsonElement name)) output = name.GetString();
                    }
                    catch (Exception) { }
                }
                if (quickView.State != GlassQuickState.Open) return;
                Screen screen = null;
                if (Screens != null && output != null) foreach (Screen each in Screens.All) if (each.DisplayName == output) screen = each;
                if (screen == null && Screens != null) screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
                if (screen == null) { quickWindow.Cancel(); return; }
                quickWindow.Present(screen.Bounds, screen.Scaling, previous);
            }
            catch (Exception error)
            {
                Brain.Log("glass", -1, "Quick tools: " + error.Message);
                if (quickWindow != null) quickWindow.Cancel();
            }
        }

        private void QuickProbe()
        {
            if (Interlocked.Exchange(ref quickProbing, 1) == 1) return;
            Task.Run(delegate
            {
                try
                {
                    try { quickMusic = Music.Playing(); } catch (Exception) { }
                    try { quickHands = ComputerJobs.Supported; } catch (Exception) { }
                    try { quickGame = Hands.GameOpen != null && Hands.GameOpen() != null; } catch (Exception) { }
                    try { quickShell = Shell("-l").Split('\n').Contains("cyberpunk"); } catch (Exception) { quickShell = false; }
                }
                finally
                {
                    Interlocked.Exchange(ref quickProbing, 0);
                    Dispatcher.UIThread.Post(delegate { if (quickWindow != null) quickWindow.Kick(); });
                }
            });
        }

        private bool ShellToast(string line)
        {
            if (!quickShell) return false;
            string text = line.Replace('\r', ' ').Replace('\n', ' ').ToUpperInvariant();
            Task.Run(delegate { try { Shell("-i", "cyberpunk", "toast " + text); } catch (Exception) { } });
            return true;
        }

        private static string Shell(params string[] args)
        {
            System.Diagnostics.ProcessStartInfo start = new System.Diagnostics.ProcessStartInfo("astal") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string arg in args) start.ArgumentList.Add(arg);
            using (System.Diagnostics.Process run = System.Diagnostics.Process.Start(start))
            {
                string output = run.StandardOutput.ReadToEnd();
                if (!run.WaitForExit(3000)) { try { run.Kill(true); } catch (Exception) { } }
                return output.Trim();
            }
        }

        private GlassQuickTool[] QuickTools()
        {
            return new[]
            {
                new GlassQuickTool
                {
                    Id = "clip", Name = "CLIP THAT", Icon = "clips", Hue = GlassHue.Cyan, Slow = true,
                    What = "Saves the last two minutes of your game.",
                    Done = delegate { return "SAVED TO VIDEOS › CAPRI CLIPS"; },
                    Why = delegate { return "NOT ON LINUX YET"; },
                    Run = delegate { return "NOT ON LINUX YET"; }
                },
                new GlassQuickTool
                {
                    Id = "play", Name = "PLAY FOR ME", Icon = "games", Hue = GlassHue.Pink,
                    What = "She takes your mouse and keyboard. Press Esc to take them back.",
                    Done = delegate { return "SHE'S PLAYING · ESC TO TAKE BACK"; },
                    Why = delegate { return !quickHands ? "NO SCREEN HANDS" : !quickGame ? "NO GAME OPEN" : null; },
                    Run = delegate { Hear("play the game for me", false); return null; }
                },
                new GlassQuickTool
                {
                    Id = "song", Name = "SKIP SONG", Icon = "music", Hue = GlassHue.Gold, Slow = true,
                    What = "Skips to the next song.",
                    Done = delegate { return "NEXT SONG"; },
                    Why = delegate { return quickMusic ? null : "NOTHING PLAYING"; },
                    Run = QuickSkip
                },
                new GlassQuickTool
                {
                    Id = "call", Name = "JOIN MY CALL", Icon = "call", Hue = GlassHue.Blue,
                    What = "Her Discord bot joins the voice channel you're in.",
                    Done = delegate { return "JOINING YOUR VOICE CHANNEL"; },
                    Why = delegate { return "NOT ON LINUX YET"; },
                    Run = delegate { return "NOT ON LINUX YET"; }
                },
                new GlassQuickTool
                {
                    Id = "holo", Name = "HOLOCALL", Icon = "holo", Hue = GlassHue.Cyan,
                    What = "Her small hologram call window.",
                    Done = delegate { return InHoloCall ? "HOLOCALL OPEN" : "HOLOCALL CLOSED"; },
                    Why = delegate { return away ? "SHE'S HIDDEN" : null; },
                    Run = QuickHolo
                },
                new GlassQuickTool
                {
                    Id = "scan", Name = "SCAN", Icon = "holo", Hue = GlassHue.Cyan,
                    What = "She looks at the window you have focused and tells you what she sees.",
                    Done = delegate { return "SCANNING"; },
                    Why = delegate { return Brain.Model == null ? "BRAIN OFFLINE" : Unseeing() != null ? "BRAIN CAN'T SEE" : away ? "SHE'S HIDDEN" : null; },
                    Run = null
                },
                new GlassQuickTool
                {
                    Id = "translate", Name = "TRANSLATE", Icon = "holo", Hue = GlassHue.Cyan,
                    What = "She translates the text in the window you have focused.",
                    Done = delegate { return "TRANSLATING"; },
                    Why = delegate { return Brain.Model == null ? "BRAIN OFFLINE" : Unseeing() != null ? "BRAIN CAN'T SEE" : away ? "SHE'S HIDDEN" : null; },
                    Run = null
                },
                new GlassQuickTool
                {
                    Id = "quiet", Name = "QUIET", Icon = "quiet", Hue = GlassHue.Rose,
                    What = "Stops her comments, glances and check-ins until you turn them back on.",
                    Tag = delegate { return shushed ? "COMMENTS OFF" : "COMMENTS ON"; },
                    Done = delegate { return shushed ? "COMMENTS OFF" : "COMMENTS BACK ON"; },
                    Run = delegate { ToggleShush(false); return null; }
                },
                new GlassQuickTool
                {
                    Id = "hide", Name = "HIDE", Icon = "hide", Hue = GlassHue.Rose,
                    What = "Hides her from your screen.",
                    Done = delegate { return away ? "HIDDEN" : "SHE'S BACK"; },
                    Run = delegate { MainframeToggleHidden(); return null; }
                }
            };
        }

        private static string QuickSkip()
        {
            MiniPlayer.Song song = MiniPlayer.ReadSong(false);
            if (song == null || !song.Playing) return "NOTHING PLAYING";
            return MiniPlayer.SendKey(song, 0xB0, false) ? null : "COULDN'T SKIP";
        }

        private string QuickHolo()
        {
            if (InHoloCall || Listening || conversing)
            {
                StopListening();
                EndConversation();
                return "HOLOCALL CLOSED";
            }
            VoiceTurn();
            return "HOLOCALL OPEN";
        }

        private void QuickShot()
        {
            bool off = GlassSound.Off;
            GlassSound.Off = true;
            int[][] sizes = { new[] { 1280, 850 }, new[] { 1920, 1080 } };
            foreach (int[] size in sizes)
            {
                string tag = size[0] + "x" + size[1];
                GlassQuickView v = new GlassQuickView { Tools = QuickTools() };
                v.Fit(size[0], size[1]);
                v.Open(0);
                foreach (int ms in new[] { 40, 90, 160, 260, 2000 }) QuickShoot(v, size, "/tmp/capri-quick-" + tag + "-open-" + ms.ToString("0000") + ".png", ms);
                v.Walk(2, 3000);
                foreach (int ms in new[] { 3060, 3150, 5000 }) QuickShoot(v, size, "/tmp/capri-quick-" + tag + "-pick-" + ms.ToString("0000") + ".png", ms);
                GlassQuickView c = new GlassQuickView { Tools = new[] { new GlassQuickTool { Id = "x", Name = "SKIP SONG", Icon = "music", Hue = GlassHue.Gold, What = "Skips to the next song.", Done = delegate { return "NEXT SONG"; }, Run = delegate { return null; } } } };
                c.Tools = QuickTools();
                c.Tools[1] = new GlassQuickTool { Id = "song", Name = "SKIP SONG", Icon = "music", Hue = GlassHue.Gold, What = "Skips to the next song.", Done = delegate { return "NEXT SONG"; }, Run = delegate { return null; } };
                c.Fit(size[0], size[1]);
                c.Open(0);
                QuickShoot(c, size, "/tmp/capri-quick-" + tag + "-x.png", 1000);
                c.Use(1, 1000);
                foreach (int ms in new[] { 1060, 1120, 1180 }) QuickShoot(c, size, "/tmp/capri-quick-" + tag + "-use-" + ms.ToString("0000") + ".png", ms);
                foreach (int ms in new[] { 1400, 1700, 2500 }) QuickShoot(c, size, "/tmp/capri-quick-" + tag + "-toast-" + ms.ToString("0000") + ".png", ms);
            }
            GlassSound.Off = off;
        }

        private static void QuickShoot(GlassQuickView v, int[] size, string path, double now)
        {
            SkiaSharp.SKImageInfo info = new SkiaSharp.SKImageInfo(size[0], size[1], SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Premul);
            using (SkiaSharp.SKSurface surface = SkiaSharp.SKSurface.Create(info))
            {
                surface.Canvas.Clear(new SkiaSharp.SKColor(10, 12, 16));
                using (GlassSkia g = new GlassSkia(surface.Canvas, size[0], size[1], 1, 1))
                {
                    System.Drawing.RectangleF all = new System.Drawing.RectangleF(0, 0, size[0], size[1]);
                    g.Fill(all, GlassGradient.Linear(180, new GlassStop(0, System.Drawing.Color.FromArgb(255, 12, 23, 25)), new GlassStop(.52f, System.Drawing.Color.FromArgb(255, 10, 19, 20)), new GlassStop(1, System.Drawing.Color.FromArgb(255, 16, 26, 19))), all);
                    g.Fill(all, GlassGradient.Ellipse(new GlassStop(0, System.Drawing.Color.FromArgb(82, 40, 140, 130)), new GlassStop(.7f, System.Drawing.Color.FromArgb(0, 40, 140, 130))), new System.Drawing.RectangleF(size[0] * .12f, -size[1] * .1f, size[0] * 1.2f, size[1] * .9f));
                    g.Fill(all, GlassGradient.Stripes(0, System.Drawing.Color.FromArgb(6, 255, 255, 255), 1, 3), all);
                    v.Draw(g, now);
                }
                using (SkiaSharp.SKImage image = surface.Snapshot())
                using (SkiaSharp.SKData png = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100))
                using (System.IO.FileStream file = System.IO.File.Create(path))
                    png.SaveTo(file);
            }
        }
    }
}
