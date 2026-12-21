using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Input;

namespace CapriDesktop
{
    internal sealed partial class MainframeSheet
    {
        private static readonly (string Id, string Label, string Hint, string Summary)[] DecisionProviders =
        {
            ("", "Automatic", "Auto", "Her on-device Gemma with eyes when it's installed, otherwise her main brain."),
            ("main", "Same as Main", "Main", "Her main brain also makes every screen decision and tool pick."),
            ("local", "On this PC", "Free", "Gemma 4 on her own engine, with its eyes. Nothing leaves your computer."),
            ("ollama", "Ollama", "Free", "A seeing model you pulled in Ollama, like qwen2.5vl:3b or gemma3:4b."),
            ("litellm", "LiteLLM", "Gateway", "Your LiteLLM proxy. She reads its models and picks the ones that see, fastest and cheapest first."),
            ("nvidia", "NVIDIA", "Free", "NVIDIA's small seeing models, like Nemotron Bolt. Free key from build.nvidia.com."),
            ("google", "Google AI Studio", "Free / Paid", "Gemini Flash-Lite and Flash. Free tier with an AI Studio key."),
            ("openrouter", "OpenRouter", "Free / Paid", "Small seeing models on OpenRouter, the :free ones first."),
            ("openai", "OpenAI", "Paid", "GPT nano and mini models with paid credits."),
            ("anthropic", "Anthropic", "Paid", "Claude Haiku with paid credits."),
            ("xai", "xAI", "Paid", "Grok's fast seeing models with paid credits."),
            ("opencode", "OpenCode Go", "Paid", "Small seeing models on an OpenCode Go key.")
        };

        private double DecisionSheet()
        {
            Put(Page, new NeonHead { Text = "PROVIDERS" }, 14, 52, 332, 24, "Decision providers");
            Put(Page, new NeonHead { Text = "DETAILS" }, 382, 52, 350, 24, "Decision details");
            var title = Put(Page, new NeonCaption { Ink = MainframeTheme.White, Size = 15, Bold = true, Ellipsis = true }, 396, 84, 232, 22, "Decision title");
            var badge = Put(Page, new NeonCaption { Ink = MainframeTheme.Cyan, Size = 34.0 / 3, Bold = true, Align = Avalonia.Media.TextAlignment.Right, Ellipsis = true }, 636, 86, 96, 18, "Decision badge");
            var summary = Put(Page, new NeonCaption { Ink = MainframeTheme.Faint, Wrap = true, Top = true }, 396, 110, 336, 36, "Decision summary");
            var note = Put(Page, new NeonCaption { Ink = MainframeTheme.Faint, Ellipsis = true }, 396, 384, 336, 20, "Decision note"); Rows["Decision note"] = note;
            string viewing = pet.DecisionKind, said = "";
            string[] choices = Array.Empty<string>();
            bool loading = false;
            Func<string, bool> cloud = Pet.ValidCloudKind;

            var modelLabel = Put(Page, new NeonCaption { Text = "Model", Ink = MainframeTheme.Rose }, 396, 284, 336, 18);
            var picker = Put(Page, new NeonPicker { Ellipsis = true }, 396, 304, 248, 28, "Decision model"); Rows["Decision model"] = picker;
            var use = Button("Use this", 396, 154, 164, 28, () =>
            {
                if (viewing == "local" && pet.DecisionLocalPick == null) { said = "Install her eyes first."; return; }
                if (cloud(viewing) || viewing == "ollama" || viewing == "litellm")
                {
                    if (choices.Length == 0) { said = "Load the models first."; return; }
                    pet.SetDecision(viewing, choices[Math.Max(0, Math.Min(choices.Length - 1, picker.Selected))]);
                    return;
                }
                pet.SetDecision(viewing, null);
            }); use.Accent = MainframeTheme.Cyan;
            var eyes = Button("Install eyes", 568, 154, 164, 28, () => pet.InstallDecisionEyes()); eyes.Accent = MainframeTheme.Cyan;
            var getKey = Button("Get key", 568, 154, 164, 28, () =>
            {
                string url = Pet.CloudSignupUrl(viewing);
                if (url != null && Program.Smoke == null) Pet.Browse(url);
            });
            var liteLabel = Put(Page, new NeonCaption { Text = "Proxy address and key", Ink = MainframeTheme.Rose }, 396, 190, 336, 18);
            var liteAddr = Put(Page, new NeonEntry(Pet.LiteLlmDefault), 396, 210, 164, 28, "LiteLLM address"); Rows["LiteLLM address"] = liteAddr;
            var liteKey = Put(Page, new NeonEntry("Proxy key (sk-...)", true), 568, 210, 164, 28, "LiteLLM key"); Rows["LiteLLM key"] = liteKey;
            var keyLabel = Put(Page, new NeonCaption { Text = "API key", Ink = MainframeTheme.Rose }, 396, 190, 336, 18);
            var keyBox = Put(Page, new NeonEntry("Paste a key, or use the one her main brain has", true), 396, 210, 336, 28, "Decision API key"); Rows["Decision API key"] = keyBox;

            Action load = () =>
            {
                if (!cloud(viewing) && viewing != "ollama" && viewing != "litellm") return;
                loading = true;
                said = "Loading " + (viewing == "ollama" ? "Ollama" : viewing == "litellm" ? "LiteLLM" : Cloud.CompanyOf(viewing)) + "'s seeing models…";
                string asked = viewing;
                pet.DecisionChoices(asked, (found, problem) =>
                {
                    if (closed || asked != viewing) return;
                    loading = false;
                    choices = found.ToArray();
                    picker.Options(choices.Length == 0 ? new[] { "None" } : choices);
                    int at = Array.IndexOf(choices, pet.Saved.DecisionModel ?? "");
                    picker.Selected = at < 0 ? 0 : at;
                    said = problem ?? choices.Length + " small seeing model" + (choices.Length == 1 ? "" : "s") + ", fastest first.";
                    Sync();
                });
            };
            var saveKey = Button("Save key", 396, 246, 108, 28, () =>
            {
                if (viewing == "litellm")
                {
                    string address = liteAddr.Box.Text, secret = liteKey.Box.Text;
                    liteKey.Box.Text = "";
                    said = "Saving your LiteLLM proxy…";
                    pet.SaveLiteLlm(address, secret, problem => { if (closed) return; said = problem ?? "LiteLLM saved."; if (problem == null) load(); Sync(); });
                    return;
                }
                string typed = keyBox.Box.Text ?? "";
                keyBox.Box.Text = "";
                said = pet.StoreDecisionKey(viewing, typed);
                if (pet.ReadProviderKey(viewing) != null) load();
            }); saveKey.Accent = MainframeTheme.Cyan;
            keyBox.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Program.Guard(() => { said = pet.StoreDecisionKey(viewing, keyBox.Box.Text); keyBox.Box.Text = ""; if (pet.ReadProviderKey(viewing) != null) load(); Sync(); }); } };
            var refresh = Button("Refresh", 652, 304, 80, 28, () => load());
            var test = Button("Test eyes", 510, 246, 108, 28, () => pet.TestDecision());
            picker.Changed += i =>
            {
                if (syncing || loading || i < 0 || i >= choices.Length) return;
                said = "Picked " + choices[i] + ". Press Use this to make it her Decision model, or Set as fallback.";
            };
            var games = Button("", 396, 344, 336, 28, () => pet.SetGamesDecide(!pet.Saved.GamesDecide)); Rows["Games use the Decision model"] = games;
            var setFallback = Button("Set as fallback", 396, 416, 112, 28, () =>
            {
                if (viewing == "" || viewing == "main") { pet.SetDecisionFallback(null, null); said = "No fallback: after her Decision model she uses her main brain."; return; }
                if (viewing == "local") { var pick = pet.DecisionLocalPick; if (pick == null) { said = "Install her eyes first."; return; } pet.SetDecisionFallback("local", pick.Name); said = "Fallback set."; return; }
                if (choices.Length == 0) { said = "Load the models first."; return; }
                int at = Math.Max(0, Math.Min(choices.Length - 1, picker.Selected));
                pet.SetDecisionFallback(viewing, choices[at]);
                said = "Fallback set to " + choices[at] + ".";
            }); Rows["Set as fallback"] = setFallback;
            var clearFallback = Button("No fallback", 514, 416, 108, 28, () => { pet.SetDecisionFallback(null, null); said = "No fallback: after her Decision model she uses her main brain."; });
            var close = Button("Close", 628, 416, 104, 28, Close);

            var rungs = new List<(string Id, NeonRung Row)>();
            for (int i = 0; i < DecisionProviders.Length; i++)
            {
                var spec = DecisionProviders[i];
                string id = spec.Id;
                var row = Put(Page, new NeonRung { Text = spec.Label, Hint = spec.Hint }, 28, 82 + i * 26, 312, 24, "Decision " + spec.Label);
                row.Click += (_, _) => Program.Guard(() =>
                {
                    viewing = id;
                    if (id == "litellm") liteAddr.Box.Text = pet.LiteLlmEndpoint?.Address ?? Pet.LiteLlmDefault;
                    choices = Array.Empty<string>();
                    picker.Options(new[] { "None" });
                    said = "";
                    keyBox.Box.Text = "";
                    load();
                    Sync();
                });
                Rows["Decision " + spec.Label] = row;
                rungs.Add((id, row));
            }
            if (viewing == "litellm") liteAddr.Box.Text = pet.LiteLlmEndpoint?.Address ?? Pet.LiteLlmDefault;
            if (cloud(viewing) || viewing == "ollama" || viewing == "litellm") load();

            readers.Add(() =>
            {
                var spec = Array.Find(DecisionProviders, item => item.Id == viewing);
                title.Text = spec.Label ?? "Automatic";
                badge.Text = spec.Hint ?? "";
                summary.Text = spec.Summary ?? "";
                foreach (var rung in rungs) { rung.Row.Checked = rung.Id == pet.DecisionKind; rung.Row.InvalidateVisual(); }
                bool lite = viewing == "litellm", keyed = cloud(viewing), listed = keyed || lite || viewing == "ollama", local = viewing == "local";
                liteLabel.IsVisible = liteAddr.IsVisible = liteKey.IsVisible = lite;
                liteKey.Cue = lite && pet.LiteLlmEndpoint != null ? "Key saved, or paste a new one" : "Proxy key (sk-...)";
                eyes.IsVisible = local;
                eyes.IsEnabled = !pet.DecisionBusy;
                eyes.Text = pet.DecisionLocalPick != null ? "Eyes installed" : "Install eyes";
                getKey.IsVisible = keyed;
                keyLabel.IsVisible = keyBox.IsVisible = keyed;
                saveKey.IsVisible = keyed || lite;
                saveKey.Text = lite ? "Save proxy" : "Save key";
                keyBox.Cue = pet.ReadProviderKey(viewing) != null ? "Key saved. Paste a new one to replace it" : "Paste a " + (keyed ? Cloud.CompanyOf(viewing) : "") + " key";
                modelLabel.IsVisible = picker.IsVisible = refresh.IsVisible = listed;
                picker.IsEnabled = !loading && choices.Length > 0;
                test.IsVisible = true;
                test.IsEnabled = !pet.DecisionBusy;
                bool sameModel = !listed || choices.Length > 0 && picker.Selected >= 0 && picker.Selected < choices.Length && choices[picker.Selected] == pet.Saved.DecisionModel;
                use.Text = viewing == pet.DecisionKind && sameModel ? "In use" : "Use this";
                games.Text = pet.Saved.GamesDecide ? "Games use the Decision model: On" : "Games use the Decision model: Off";
                string status = pet.DecisionKindLabel + " · " + pet.DecisionName + " · fallback: " + pet.DecisionFallbackName + (pet.DecisionNote.Length > 0 ? " · " + pet.DecisionNote : "");
                note.Text = said.Length > 0 && (loading || viewing != pet.DecisionKind) ? said : status;
                ToolTip.SetTip(note, note.Text);
                note.InvalidateVisual();
            });
            return 470;
        }
    }
}
