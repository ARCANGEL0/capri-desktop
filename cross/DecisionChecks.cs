using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace CapriDesktop
{
    internal static class DecisionChecks
    {
        private static int FreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        internal static void Run(Pet pet, List<string> checks)
        {
            foreach ((string kind, string id, bool sees) in new[]
            {
                ("nvidia", "openai/gpt-oss-20b", false), ("nvidia", "nvidia/nemotron-3.5-bolt-e4b", true), ("nvidia", "nvidia/nemotron-3.5-super-vl-120b-a12b", true),
                ("anthropic", "claude-haiku-5-5", true), ("openai", "gpt-5.5-nano", true), ("openai", "gpt-realtime-2", false),
                ("google", "gemini-3-flash-lite", true), ("google", "gemini-embedding-2", false), ("deepseek", "deepseek-flash", false),
            })
                if (Brain.SeesModel(kind, id) != sees) throw new Exception("The Decision picker read " + kind + " " + id + " as " + (sees ? "blind" : "seeing") + ".");
            checks.Add("PASS the Decision picker knows which models of each provider can see");

            Func<string, string[], string> listed = (kind, ids) => string.Join(",", Brain.DecisionModels(kind, ids).ToArray());
            string nvidia = listed("nvidia", new[] { "nvidia/nemotron-3.5-super-vl-120b-a12b", "openai/gpt-oss-20b", "nvidia/nemotron-3-nano-omni-30b-a3b-reasoning", "nvidia/nemotron-3.5-bolt-e4b" });
            string google = listed("google", new[] { "gemini-3-pro", "gemini-3-flash", "gemini-3-flash-lite", "gemini-embedding-2" });
            string claude = listed("anthropic", new[] { "claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5" });
            string openai = listed("openai", new[] { "gpt-5.5", "gpt-5.5-mini", "gpt-5.5-nano" });
            if (nvidia != "nvidia/nemotron-3.5-bolt-e4b,nvidia/nemotron-3-nano-omni-30b-a3b-reasoning" || google != "gemini-3-flash-lite,gemini-3-flash" || claude != "claude-haiku-5-5" || openai != "gpt-5.5-nano,gpt-5.5-mini")
                throw new Exception("The Decision picker listed the wrong small models: " + nvidia + " | " + google + " | " + claude + " | " + openai);
            Brain.MarkGone("nvidia", "nvidia/check-gone-omni");
            if (listed("nvidia", new[] { "nvidia/check-gone-omni", "nvidia/check-live-omni" }) != "nvidia/check-live-omni") throw new Exception("A model that answered Gone stayed on the Decision list.");
            checks.Add("PASS the Decision picker only lists each provider's small seeing models, fastest first, never flagships or models that answered Gone");

            string info = "{\"data\":[" +
                "{\"model_name\":\"gpt-4o-mini\",\"model_info\":{\"mode\":\"chat\",\"supports_vision\":true,\"input_cost_per_token\":1.5e-7,\"output_cost_per_token\":6e-7}}," +
                "{\"model_name\":\"claude-haiku\",\"model_info\":{\"mode\":\"chat\",\"supports_vision\":true,\"input_cost_per_token\":1e-6,\"output_cost_per_token\":5e-6}}," +
                "{\"model_name\":\"gpt-oss\",\"model_info\":{\"mode\":\"chat\",\"supports_vision\":false}}," +
                "{\"model_name\":\"embed-vision\",\"model_info\":{\"mode\":\"embedding\",\"supports_vision\":true}}," +
                "{\"model_name\":\"llava-local\",\"model_info\":{}}," +
                "{\"model_name\":\"gemini-flash-lite\",\"model_info\":{\"mode\":\"chat\",\"supports_vision\":true,\"input_cost_per_token\":1e-7,\"output_cost_per_token\":4e-7}}]}";
            string ranked = string.Join(",", Pet.LiteLlmDecisionModels(info, null).ToArray());
            string bare = string.Join(",", Pet.LiteLlmDecisionModels(null, "{\"data\":[{\"id\":\"gpt-oss-20b\"},{\"id\":\"qwen2.5-vl-7b\"}]}").ToArray());
            if (ranked != "gemini-flash-lite,claude-haiku,gpt-4o-mini,llava-local" || bare != "qwen2.5-vl-7b") throw new Exception("LiteLLM's seeing models were ranked wrong: " + ranked + " | " + bare);
            checks.Add("PASS LiteLLM's models are read from its model info: only chat models that see, fastest names first, then cheapest");

            int port = FreePort();
            HttpListener server = new HttpListener();
            server.Prefixes.Add("http://127.0.0.1:" + port + "/");
            server.Start();
            List<string> asked = new List<string>();
            Thread serving = new Thread(delegate()
            {
                while (server.IsListening)
                {
                    HttpListenerContext context;
                    try { context = server.GetContext(); }
                    catch (Exception) { return; }
                    string body;
                    using (StreamReader reader = new StreamReader(context.Request.InputStream, Encoding.UTF8)) body = reader.ReadToEnd();
                    string model = body.Contains("check-down") ? "down" : body.Contains("check-also-down") ? "also" : body.Contains("check-busy") ? "busy" : body.Contains("check-up") ? "up" : "main";
                    bool busyNow;
                    lock (asked) { asked.Add(model); busyNow = model == "busy" && asked.Count(one => one == "busy") == 1; }
                    bool down = model == "down" || model == "also" || busyNow;
                    string said = model == "main" ? "main" : "red";
                    string reply = down ? "{\"error\":{\"message\":\"content safety screening is temporarily unavailable\"}}"
                        : body.Contains("\"stream\":true") ? "data: {\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":\"" + said + "\"},\"finish_reason\":null}]}\n\ndata: {\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n"
                        : "{\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":\"" + said + "\"},\"finish_reason\":\"stop\"}]}";
                    byte[] bytes = Encoding.UTF8.GetBytes(reply);
                    context.Response.StatusCode = busyNow ? 429 : down ? 503 : 200;
                    if (busyNow) context.Response.AddHeader("Retry-After", "1");
                    context.Response.ContentType = !down && body.Contains("\"stream\":true") ? "text/event-stream" : "application/json";
                    try { context.Response.OutputStream.Write(bytes, 0, bytes.Length); context.Response.Close(); }
                    catch (Exception) { }
                }
            }) { IsBackground = true };
            serving.Start();
            string nvidiaWas = Brain.Nvidia;
            try
            {
                Brain.Nvidia = "http://127.0.0.1:" + port + "/v1";
                Func<string, Brain> cloud = model => new Brain { Remote = new Cloud("nvapi-decision-check", model), Model = model };
                DecisionSight sight = new DecisionSight(cloud("nvidia/check-main-vl"), cloud("nvidia/check-down-omni"), cloud("nvidia/check-up-omni"));
                string first = sight.See(Pet.DecisionProbe(), "Look.", "What colour?", 40);
                if (first != "red" || sight.OnMain || sight.Current.Model != "nvidia/check-up-omni") throw new Exception("A Decision model that answered 503 didn't go to the fallback they set: " + first + " / " + sight.Current.Model);
                sight = new DecisionSight(cloud("nvidia/check-main-vl"), cloud("nvidia/check-down-omni"));
                string second = sight.See(Pet.DecisionProbe(), "Look.", "What colour?", 40);
                if (second != "main" || !sight.OnMain) throw new Exception("A Decision model with no fallback didn't go straight to her main brain: " + second);
                sight = new DecisionSight(cloud("nvidia/check-main-vl"), cloud("nvidia/check-down-omni"), cloud("nvidia/check-also-down-omni"));
                string third = sight.See(Pet.DecisionProbe(), "Look.", "What colour?", 40);
                if (third != "main" || !sight.OnMain) throw new Exception("A failed fallback didn't end at her main brain: " + third);
                lock (asked) if (asked.Exists(model => model != "down" && model != "up" && model != "also" && model != "main")) throw new Exception("A Decision job asked a model nobody picked.");
                var naps = new List<int>();
                sight = new DecisionSight(cloud("nvidia/check-main-vl"), cloud("nvidia/check-busy-omni")) { Nap = ms => { naps.Add(ms); Thread.Sleep(ms); } };
                string waited = sight.See(Pet.DecisionProbe(), "Look.", "What colour?", 40);
                if (waited != "red" || sight.OnMain || naps.Count != 1) throw new Exception("A busy Decision model wasn't waited out before falling back: " + waited + " naps " + naps.Count);
                checks.Add("PASS a Decision model that says it's busy (429) gets waited out before any fallback");
                checks.Add("PASS a Decision model that stops answering only goes to the fallback they set, then to her main brain, never to a model nobody picked");
                Brain gateway = new Brain { Model = "check-up-litellm" };
                gateway.SetServer("http://127.0.0.1:" + port, "sk-litellm-check");
                if (gateway.See(Pet.DecisionProbe(), "Look.", "What colour?", 40, true, true) != "red") throw new Exception("A LiteLLM Decision model couldn't see through the proxy.");
                checks.Add("PASS a LiteLLM model sees through the proxy's OpenAI-compatible address");
            }
            finally
            {
                Brain.Nvidia = nvidiaWas;
                server.Stop();
                server.Close();
            }

            CodeLane(checks);

            string kindWas = pet.Saved.DecisionProvider, modelWas = pet.Saved.DecisionModel, fallbackKindWas = pet.Saved.DecisionFallbackProvider, fallbackModelWas = pet.Saved.DecisionFallbackModel;
            bool gamesWas = pet.Saved.GamesDecide;
            try
            {
                pet.SetDecision("main", null);
                if (pet.DecisionBrain() != null || pet.DecisionKindLabel != "SAME AS MAIN" || Brain.Decider == null || Brain.Decider() != null) throw new Exception("Same as Main still built a Decision brain.");
                pet.SetDecision("nvidia", "nvidia/nemotron-3.5-bolt-e4b");
                if (pet.Saved.DecisionProvider != "nvidia" || pet.Saved.DecisionModel != "nvidia/nemotron-3.5-bolt-e4b") throw new Exception("The Decision model wasn't kept.");
                Brain built = pet.DecisionBrain();
                if (pet.ReadProviderKey("nvidia") == null ? built != null : built?.Remote?.Model != "nvidia/nemotron-3.5-bolt-e4b") throw new Exception("The Decision brain didn't follow its saved provider and key.");
                pet.SetDecisionFallback("ollama", "qwen2.5vl:3b");
                if (pet.Saved.DecisionFallbackProvider != "ollama" || pet.DecisionFallbackBrain()?.Model != "qwen2.5vl:3b") throw new Exception("The Decision fallback wasn't kept.");
                pet.SetDecisionFallback(null, null);
                if (pet.DecisionFallbackBrain() != null) throw new Exception("Clearing the Decision fallback left one.");
                pet.SetGamesDecide(!gamesWas);
                if (pet.Saved.GamesDecide == gamesWas || ComputerJobs.GamesDecide() == gamesWas) throw new Exception("Games use the Decision model didn't flip.");
            }
            finally { pet.Saved.DecisionProvider = kindWas; pet.Saved.DecisionModel = modelWas; pet.Saved.DecisionFallbackProvider = fallbackKindWas; pet.Saved.DecisionFallbackModel = fallbackModelWas; pet.Saved.GamesDecide = gamesWas; pet.Save(); }
            checks.Add("PASS the Decision model setting keeps its provider, model and games switch, and Same as Main builds none");
        }
        private static void CodeLane(List<string> checks)
        {
            int port = FreePort(), now = 0, peak = 0, hits = 0;
            HttpListener server = new HttpListener();
            server.Prefixes.Add("http://127.0.0.1:" + port + "/");
            server.Start();
            Thread serving = new Thread(delegate()
            {
                while (server.IsListening)
                {
                    HttpListenerContext context;
                    try { context = server.GetContext(); }
                    catch (Exception) { return; }
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        using (StreamReader reader = new StreamReader(context.Request.InputStream, Encoding.UTF8)) reader.ReadToEnd();
                        int inFlight = Interlocked.Increment(ref now), hit = Interlocked.Increment(ref hits);
                        int seen;
                        while ((seen = peak) < inFlight && Interlocked.CompareExchange(ref peak, inFlight, seen) != seen) { }
                        Thread.Sleep(250);
                        bool busy = hit <= 2;
                        string reply = busy ? "{\"type\":\"error\",\"error\":{\"type\":\"rate_limit_error\",\"message\":\"That Capri code is busy. Try again in a moment.\"}}"
                            : "{\"id\":\"m\",\"type\":\"message\",\"role\":\"assistant\",\"model\":\"claude-haiku-5-5\",\"content\":[{\"type\":\"text\",\"text\":\"ok\"}],\"stop_reason\":\"end_turn\"}";
                        Interlocked.Decrement(ref now);
                        byte[] bytes = Encoding.UTF8.GetBytes(reply);
                        context.Response.StatusCode = busy ? 429 : 200;
                        if (busy) context.Response.AddHeader("retry-after", "1");
                        context.Response.ContentType = "application/json";
                        try { context.Response.OutputStream.Write(bytes, 0, bytes.Length); context.Response.Close(); }
                        catch (Exception) { }
                    });
                }
            }) { IsBackground = true };
            serving.Start();
            string codesWas = Brain.Codes;
            try
            {
                Brain.Codes = "http://127.0.0.1:" + port + "/brain";
                string[] said = new string[7];
                Exception[] broke = new Exception[7];
                Thread[] calls = Enumerable.Range(0, said.Length).Select(i => new Thread(delegate()
                {
                    try { said[i] = new Brain { Remote = new Cloud("CAPRI-AAAA-BBBB-CCCC-DDDD", "claude-haiku-5-5"), Model = "claude-haiku-5-5" }.Aside("Plan.", "step " + i, 60, true); }
                    catch (Exception e) { broke[i] = e; }
                }) { IsBackground = true }).ToArray();
                foreach (Thread t in calls) t.Start();
                foreach (Thread t in calls) t.Join(60000);
                Exception first = broke.FirstOrDefault(e => e != null);
                if (first != null) throw new Exception("A busy Capri code call wasn't retried: " + first.Message);
                if (said.Any(one => one != "ok") || peak > 4) throw new Exception("Capri code calls went out " + peak + " at once or came back wrong: " + string.Join(",", said));
            }
            finally
            {
                Brain.Codes = codesWas;
                server.Stop();
                server.Close();
            }
            checks.Add("PASS Capri code and Max pass calls queue in a small lane and retry \"code is busy\" instead of failing");
        }
    }
}
