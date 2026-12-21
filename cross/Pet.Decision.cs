using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using Avalonia.Threading;
using SkiaSharp;

namespace CapriDesktop
{
    internal sealed partial class Settings
    {
        [DataMember] internal string DecisionProvider, DecisionModel, DecisionFallbackProvider, DecisionFallbackModel;
        [DataMember] internal bool GamesDecide;
    }

    internal sealed partial class Pet
    {
        internal static readonly string[] DecisionKinds = { "litellm", "nvidia", "google", "openrouter", "openai", "anthropic", "xai", "opencode" };
        internal const string LiteLlmName = "LiteLLM", LiteLlmDefault = "http://localhost:4000";
        private static readonly Regex NameSees = new Regex(@"(?i)(vision|-vl\b|-vl-|vl-|omni|vila|gemini|claude|gpt-4o|gpt-4\.1|gpt-[5-9]|llava|gemma-?[34]|gemma4|pixtral|scout|maverick|qwen.*vl|moondream|minicpm-v|grok.*(vision|fast)|bolt)");

        internal ProviderEndpoint LiteLlmEndpoint
        {
            get
            {
                if (Saved.ProviderEndpoints == null) return null;
                foreach (ProviderEndpoint endpoint in Saved.ProviderEndpoints)
                    if (endpoint != null && string.Equals(endpoint.Name, LiteLlmName, StringComparison.OrdinalIgnoreCase)) return endpoint;
                return null;
            }
        }

        internal void SaveLiteLlm(string address, string key, Action<string> report)
        {
            ProviderEndpoint lite = LiteLlmEndpoint;
            SaveNamedProvider(lite?.Id, LiteLlmName, string.IsNullOrWhiteSpace(address) ? lite?.Address ?? LiteLlmDefault : address.Trim(), key, false, report);
        }

        internal static List<string> LiteLlmDecisionModels(string modelInfo, string models)
        {
            List<(string Name, int Rank, double Cost)> found = new List<(string, int, double)>();
            Action<string, bool?, double?> add = (name, sees, cost) =>
            {
                if (string.IsNullOrWhiteSpace(name) || found.Exists(item => item.Name == name)) return;
                if (sees == false || sees == null && !NameSees.IsMatch(name)) return;
                found.Add((name, Brain.DecisionRank(name), cost ?? 1e-6));
            };
            if (!string.IsNullOrWhiteSpace(modelInfo))
            {
                using JsonDocument info = JsonDocument.Parse(modelInfo);
                if (info.RootElement.TryGetProperty("data", out JsonElement data) && data.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement model in data.EnumerateArray())
                    {
                        string name = model.TryGetProperty("model_name", out JsonElement n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                        JsonElement details = model.TryGetProperty("model_info", out JsonElement d) && d.ValueKind == JsonValueKind.Object ? d : default;
                        bool? sees = null;
                        double? cost = null;
                        string mode = null;
                        if (details.ValueKind == JsonValueKind.Object)
                        {
                            if (details.TryGetProperty("supports_vision", out JsonElement v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)) sees = v.GetBoolean();
                            if (details.TryGetProperty("mode", out JsonElement m) && m.ValueKind == JsonValueKind.String) mode = m.GetString();
                            double input = details.TryGetProperty("input_cost_per_token", out JsonElement i) && i.ValueKind == JsonValueKind.Number ? i.GetDouble() : -1;
                            double output = details.TryGetProperty("output_cost_per_token", out JsonElement o) && o.ValueKind == JsonValueKind.Number ? o.GetDouble() : -1;
                            if (input >= 0 || output >= 0) cost = Math.Max(0, input) + Math.Max(0, output);
                        }
                        if (mode != null && mode != "chat" && mode != "responses") continue;
                        add(name, sees, cost);
                    }
            }
            if (found.Count == 0 && !string.IsNullOrWhiteSpace(models))
            {
                using JsonDocument list = JsonDocument.Parse(models);
                if (list.RootElement.TryGetProperty("data", out JsonElement data) && data.ValueKind == JsonValueKind.Array)
                    foreach (JsonElement model in data.EnumerateArray())
                        if (model.TryGetProperty("id", out JsonElement id) && id.ValueKind == JsonValueKind.String) add(id.GetString(), null, null);
            }
            found.Sort((a, b) => a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank) : a.Cost != b.Cost ? a.Cost.CompareTo(b.Cost) : string.CompareOrdinal(a.Name, b.Name));
            return found.ConvertAll(item => item.Name);
        }

        private static string LiteLlmGet(string server, string key, string path)
        {
            HttpWebRequest request = NetGate.Open(server.TrimEnd('/') + path);
            request.Timeout = 15000;
            if (!string.IsNullOrEmpty(key)) request.Headers["Authorization"] = "Bearer " + key;
            try
            {
                using HttpWebResponse response = NetGate.Response(request, redirects: false);
                using StreamReader body = new StreamReader(response.GetResponseStream());
                return body.ReadToEnd();
            }
            catch (WebException error) when (error.Response is HttpWebResponse failed && (int)failed.StatusCode == 404) { return null; }
        }
        private static readonly Regex OllamaSees = new Regex(@"(?i)(vision|llava|-vl|vl:|moondream|minicpm-v|gemma3|gemma4|qwen2\.5vl|qwen3-vl|granite.*vision|bakllava)");
        private string decisionNote = "";
        private bool decisionBusy;
        private int decisionPercent = -1;

        private void SetUpDecision()
        {
            Brain.Decider = DecisionBrain;
            Brain.DecisionFallback = DecisionFallbackBrain;
            ComputerJobs.GamesDecide = delegate { return Saved.GamesDecide; };
        }

        internal string DecisionKind { get { return Saved.DecisionProvider ?? ""; } }

        internal Pick DecisionLocalPick
        {
            get
            {
                if (Engine.ThisAsset() == null) return null;
                Engine engine = OwnEngine;
                Pick pick = engine.Installed();
                return pick != null && pick.EyesFile != null && engine.HasEyes(pick) ? pick : null;
            }
        }

        internal Brain DecisionBrain() { return BuildDecision(DecisionKind, Saved.DecisionModel, true); }

        internal Brain DecisionFallbackBrain() { return string.IsNullOrEmpty(Saved.DecisionFallbackProvider) ? null : BuildDecision(Saved.DecisionFallbackProvider, Saved.DecisionFallbackModel, false); }

        internal string DecisionFallbackName
        {
            get
            {
                Brain brain = DecisionFallbackBrain();
                return brain == null ? "none, then her main brain" : brain.Local != null ? brain.Model + " · eyes" : DecisionSight.Name(brain);
            }
        }

        internal void SetDecisionFallback(string kind, string model)
        {
            Saved.DecisionFallbackProvider = string.IsNullOrEmpty(kind) || kind == "main" ? null : kind;
            Saved.DecisionFallbackModel = string.IsNullOrWhiteSpace(model) ? null : model.Trim();
            Save();
            NotifySettings();
        }

        private Brain BuildDecision(string kind, string model, bool automatic)
        {
            if (Saved.NoAi) return null;
            kind ??= "";
            if (kind == "main" || kind == "" && !automatic) return null;
            if (kind == "" || kind == "local")
            {
                Pick pick = DecisionLocalPick;
                return pick == null ? null : new Brain { Local = OwnEngine, LocalPick = pick, Model = pick.Name };
            }
            if (kind == "ollama") return string.IsNullOrEmpty(model) ? null : new Brain { Model = model };
            if (kind == "litellm")
            {
                ProviderEndpoint lite = LiteLlmEndpoint;
                string server = lite == null ? null : Brain.ServerAddress(lite.Address);
                if (server == null || string.IsNullOrEmpty(model)) return null;
                Brain gateway = new Brain { Model = model };
                gateway.SetServer(server, ReadEndpointKey(lite.Id));
                return gateway;
            }
            if (!ValidCloudKind(kind) || string.IsNullOrEmpty(model)) return null;
            string key = ReadProviderKey(kind);
            return key == null ? null : new Brain { Remote = new Cloud(key, model), Model = model };
        }

        internal string DecisionKindLabel
        {
            get
            {
                string kind = DecisionKind;
                if (kind == "") return DecisionBrain() == null ? "AUTO · MAIN" : "AUTO · LOCAL";
                if (kind == "main") return "SAME AS MAIN";
                if (kind == "local") return "LOCAL";
                if (kind == "ollama") return "OLLAMA";
                if (kind == "litellm") return "LITELLM";
                return Cloud.CompanyOf(kind).ToUpperInvariant();
            }
        }

        internal string DecisionName
        {
            get
            {
                Brain brain = DecisionBrain();
                if (brain == null) return "Her main brain decides too";
                return brain.Local != null ? brain.Model + " · eyes" : DecisionSight.Name(brain);
            }
        }

        internal string DecisionNote
        {
            get
            {
                if (decisionBusy) return decisionPercent >= 0 ? "Downloading her decision eyes… " + decisionPercent + "%" : "Checking…";
                return decisionNote;
            }
        }

        internal bool DecisionBusy { get { return decisionBusy; } }

        private void DecisionSaid(string note)
        {
            Dispatcher.UIThread.Post(delegate
            {
                decisionBusy = false;
                decisionPercent = -1;
                decisionNote = note ?? "";
                NotifySettings();
            });
        }

        internal void SetDecision(string kind, string model)
        {
            Saved.DecisionProvider = kind ?? "";
            Saved.DecisionModel = string.IsNullOrWhiteSpace(model) ? null : model.Trim();
            Save();
            decisionNote = "";
            NotifySettings();
            if (Program.Smoke == null) TestDecision();
        }

        internal void SetGamesDecide(bool on)
        {
            Saved.GamesDecide = on;
            Save();
            NotifySettings();
        }

        internal string StoreDecisionKey(string kind, string key)
        {
            key = (key ?? "").Trim();
            if (!ValidCloudKind(kind)) return "Pick a provider first.";
            if (key.Length == 0) return ReadProviderKey(kind) != null ? "Key already saved." : "Paste a key first.";
            if (Cloud.KindOf(key) != kind) return "That isn't a " + Cloud.CompanyOf(kind) + " key.";
            WriteProviderKey(kind, key);
            return "Key saved.";
        }

        internal void DecisionChoices(string kind, Action<List<string>, string> done)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<string> found = new List<string>();
                string problem = null;
                try
                {
                    if (kind == "litellm")
                    {
                        ProviderEndpoint lite = LiteLlmEndpoint;
                        string server = lite == null ? null : Brain.ServerAddress(lite.Address);
                        if (server == null) problem = "Add your LiteLLM proxy's address first.";
                        else
                        {
                            string key = ReadEndpointKey(lite.Id);
                            found = LiteLlmDecisionModels(LiteLlmGet(server, key, "/model/info"), LiteLlmGet(server, key, "/v1/models"));
                            if (found.Count == 0) problem = "Your LiteLLM proxy has no models that can see. Add one with vision to its config.";
                        }
                    }
                    else if (kind == "ollama")
                    {
                        foreach (string name in Brain.InstalledModels()) if (OllamaSees.IsMatch(name)) found.Add(name);
                        if (found.Count == 0) problem = "No seeing models in Ollama. Pull one, like qwen2.5vl:3b or gemma3:4b.";
                    }
                    else
                    {
                        string key = ReadProviderKey(kind);
                        if (key == null) problem = "Paste a " + Cloud.CompanyOf(kind) + " key first.";
                        else
                        {
                            found = Brain.DecisionModels(kind, Brain.CloudModels(key));
                            if (found.Count == 0) problem = Cloud.CompanyOf(kind) + " has no small seeing models on this key.";
                        }
                    }
                }
                catch (Exception error) { problem = Brain.Brief(error.Message) ?? Voice.Short(error.Message); }
                Dispatcher.UIThread.Post(delegate { done(found, problem); });
            });
        }

        internal void InstallDecisionEyes()
        {
            if (decisionBusy || Engine.ThisAsset() == null) return;
            Engine engine = OwnEngine;
            Pick pick = engine.Installed() ?? Engine.Picks[1];
            decisionBusy = true;
            decisionPercent = 0;
            engine.Cancel = false;
            NotifySettings();
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Action<string, long, long> progress = delegate(string label, long got, long total) { decisionPercent = (int)(got * 100 / Math.Max(1, total)); };
                    engine.InstallBinary(pick, progress);
                    decisionPercent = 0;
                    engine.InstallEyes(pick, progress);
                }
                catch (OperationCanceledException) { DecisionSaid("Cancelled. It picks up where it left off."); return; }
                catch (Exception error) { Brain.Log("decision setup", -1, Brain.Redacted(error.Message)); DecisionSaid(Brain.Brief(error.Message) ?? Voice.Short(error.Message)); return; }
                Dispatcher.UIThread.Post(delegate
                {
                    decisionBusy = false;
                    decisionPercent = -1;
                    SetDecision("local", pick.Name);
                });
            });
        }

        internal static byte[] DecisionProbe()
        {
            using SKBitmap square = new SKBitmap(64, 64);
            using (SKCanvas canvas = new SKCanvas(square)) canvas.Clear(new SKColor(220, 30, 30));
            using SKImage image = SKImage.FromBitmap(square);
            using SKData data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            return data.ToArray();
        }

        internal void TestDecision()
        {
            Brain brain = DecisionBrain();
            if (brain == null) { decisionNote = "Her main brain decides for her."; NotifySettings(); return; }
            if (decisionBusy) return;
            decisionBusy = true;
            NotifySettings();
            ThreadPool.QueueUserWorkItem(delegate
            {
                Stopwatch took = Stopwatch.StartNew();
                try
                {
                    string said = brain.See(DecisionProbe(), "Answer with one word.", "What colour is this square?", 40, true, true);
                    string time = took.ElapsedMilliseconds < 1000 ? took.ElapsedMilliseconds + " ms" : (took.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s";
                    DecisionSaid(said.IndexOf("red", StringComparison.OrdinalIgnoreCase) >= 0 ? "It sees. Answered in " + time + "." : "It answered \"" + Voice.Short(said) + "\" in " + time + ", so it may not see well.");
                }
                catch (BrainException error)
                {
                    if (brain.Remote != null && (error.Status == 404 || error.Status == 410)) Brain.MarkGone(brain.Remote.Kind, brain.Remote.Model);
                    DecisionSaid("It can't see right now: " + (Brain.Brief(error.Message) ?? Voice.Short(error.Detail ?? error.Message)));
                }
                catch (Exception error) { DecisionSaid("It can't see right now: " + Voice.Short(error.Message)); }
            });
        }
    }
}
