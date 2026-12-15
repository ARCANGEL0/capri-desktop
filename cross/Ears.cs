using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using System.Net.Http;

namespace CapriDesktop
{
    internal sealed class Ears
    {
        internal const int Rate = 16000, Chunk = Rate / 10;
        private const int Frame = Rate / 50;
        private const uint CloseOnExec = 1;
        private const string Recorder = "parec";
        private const string Recognizer = "sherpa-onnx-offline";
        private const string MacRecorder = "capri-mic";
        private const string English = "parakeet-tdt-0.6b-v2-int8";
        private static readonly string[] European = { "bg", "hr", "cs", "da", "nl", "en", "et", "fi", "fr", "de", "el", "hu", "it", "lv", "lt", "mt", "pl", "pt", "ro", "sk", "sl", "es", "sv", "ru", "uk" };
        private static readonly string[] SenseVoice = { "zh", "en", "ja", "ko", "yue" };
        private readonly string folder;
        private readonly Func<string> chosen, spoken, sttProvider, sttApiKey, sttModel, sttLanguage;

        internal Ears(string data, Func<string> chosen, Func<string> spoken = null, Func<string> sttProvider = null, Func<string> sttApiKey = null, Func<string> sttModel = null, Func<string> sttLanguage = null) { folder = Path.Combine(data, "ears"); this.chosen = chosen; this.spoken = spoken; this.sttProvider = sttProvider; this.sttApiKey = sttApiKey; this.sttModel = sttModel; this.sttLanguage = sttLanguage; }

        internal static string Device;
        internal static double Patience = 4;
        internal static string[] RecorderArguments()
        {
            var args = new List<string> { "--raw", "--format=s16le", "--rate=16000", "--channels=1", "--latency-msec=50", "--client-name=Capri" };
            string device = Device;
            if (!string.IsNullOrWhiteSpace(device)) args.Add("--device=" + device);
            return args.ToArray();
        }

        internal async Task<string> Listen(Action decoding, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            string provider = sttProvider == null ? null : ProviderId(sttProvider());
            string text = string.IsNullOrEmpty(provider) || provider == "parakeet"
                ? await LocalListen(decoding, stop) : await CloudListen(decoding, stop, provider);
            return Hallucinated(text, voicedSeconds) ? "" : text;
        }

        private static double voicedSeconds;

        private static readonly HashSet<string> SilencePhrases = new HashSet<string>(StringComparer.Ordinal)
        {
            "thank you", "thank you so much", "thank you very much", "thanks", "thanks for watching", "thank you for watching",
            "you", "bye", "bye bye", "so", "hmm", "uh", "um", "oh", "please subscribe", "like and subscribe",
            "subtitles by the amaraorg community", "thanks for listening", "thank you for listening",
        };

        internal static bool Hallucinated(string text, double voiced)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            string bare = Regex.Replace(text.ToLowerInvariant(), @"[^\p{L}\p{N} ]+", "").Trim();
            bare = Regex.Replace(bare, @"\s+", " ");
            return bare.Length == 0 || voiced < 1.2 && SilencePhrases.Contains(bare);
        }

        private static string ProviderId(string value)
        {
            string text = (value ?? "").Trim();
            switch (text.ToLowerInvariant())
            {
                case "auto": case "parakeet": case "local parakeet": return "parakeet";
                case "deepgraph": case "deepgram": return "deepgram";
                case "together ai": return "together";
                case "hugging face": return "huggingface";
                case "arc.xapi": return "arcxapi";
                default: return text.ToLowerInvariant();
            }
        }

        private async Task<string> LocalListen(Action decoding, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            bool mac = OperatingSystem.IsMacOS();
            string mic = mac ? Beside(MacRecorder) : Find(Recorder), engine = Find(Recognizer, folder);
            if (mic == null) throw new IOException(mac ? "My mic helper is missing from this build. Reinstall Capri so I can hear you." : "Install parec (PulseAudio tools) so I can hear your mic.");
            string place = mac ? folder : "Capri/ears under your config folder";
            if (engine == null) throw new IOException("Extract sherpa-onnx into " + place + ", or put sherpa-onnx-offline on PATH, so I can hear your words.");
            string speaks = (spoken == null ? Brain.Language : spoken()) ?? "English";
            string language = Brain.LanguageCode(speaks);
            Hearing model = Pick(Models(folder), language, chosen == null ? null : chosen());
            if (model == null)
                throw new IOException("Put my English Parakeet model in " + (mac ? Path.Combine(folder, English) : "Capri/ears/" + English + " under your config folder")
                    + (language == "en" ? "." : ", or a sherpa-onnx model that hears " + speaks + ", like SenseVoice for Chinese, Japanese and Korean."));

            short[] samples = await Record(mic, mac, stop).ConfigureAwait(false);
            if (samples.Length == 0) return "";
            stop.ThrowIfCancellationRequested();
            decoding();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(120));
            string spare = null;
            try
            {
                FileStream wave;
                string audio;
                if (mac)
                {
                    spare = audio = Path.Combine(Path.GetTempPath(), "capri-voice-" + Guid.NewGuid().ToString("N") + ".wav");
                    wave = new FileStream(spare, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite });
                }
                else
                {
                    int fd = memfd_create("capri-voice", CloseOnExec);
                    if (fd < 0) throw new IOException();
                    wave = new FileStream(new SafeFileHandle(new IntPtr(fd), true), FileAccess.Write);
                    audio = "/proc/" + Environment.ProcessId + "/fd/" + fd;
                }
                using var held = wave;
                wave.Write(Voice.Wave(samples, Rate));
                wave.Flush();
                using Process run = Start(engine, Arguments(model, Brain.Matching ? "auto" : language, audio));
                using var kill = limit.Token.Register(() => Stop(run));
                Task<string> reply = run.StandardOutput.ReadToEndAsync(limit.Token);
                Task errors = run.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
                try
                {
                    await run.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                    await errors.ConfigureAwait(false);
                    string json = await reply.ConfigureAwait(false);
                    if (run.ExitCode != 0) throw new IOException();
                    using JsonDocument result = JsonDocument.Parse(json);
                    return result.RootElement.GetProperty("text").GetString();
                }
                finally { Stop(run); }
            }
            catch (Exception error) when (error is IOException || error is InvalidOperationException || error is Win32Exception
                || error is JsonException || error is System.Collections.Generic.KeyNotFoundException || error is OperationCanceledException)
            {
                stop.ThrowIfCancellationRequested();
                throw new IOException(limit.IsCancellationRequested ? "My offline ears took too long to answer." : "My offline ears couldn't read that. Check the sherpa-onnx and Parakeet setup.");
            }
            finally
            {
                if (spare != null)
                    try { File.Delete(spare); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
            }
        }

        private async Task<string> CloudListen(Action decoding, CancellationToken stop, string provider)
        {
            stop.ThrowIfCancellationRequested();
            bool mac = OperatingSystem.IsMacOS();
            string mic = mac ? Beside(MacRecorder) : Find(Recorder);
            if (mic == null) throw new IOException(mac ? "My mic helper is missing from this build. Reinstall Capri so I can hear you." : "Install parec (PulseAudio tools) so I can hear your mic.");

            short[] samples = await Record(mic, mac, stop).ConfigureAwait(false);
            if (samples.Length == 0) return "";
            stop.ThrowIfCancellationRequested();
            decoding();

            byte[] wav = Voice.Wave(samples, Rate);
            string language = sttLanguage == null ? null : sttLanguage();
            if (string.IsNullOrWhiteSpace(language))
            {
                string speaks = (spoken == null ? Brain.Language : spoken()) ?? "English";
                language = Brain.LanguageCode(speaks);
            }

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
            string apiKey = sttApiKey == null ? null : sttApiKey();
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                switch (provider)
                {
                    case "openai": client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim()); break;
                    case "groq": client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim()); break;
                    case "mistral": client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim()); break;
                    case "together": client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim()); break;
                    case "lemonfox": client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim()); break;
                    case "arcxapi": client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim()); break;
                    case "deepgram": client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Token", apiKey.Trim()); break;
                    case "elevenlabs": client.DefaultRequestHeaders.Add("xi-api-key", apiKey.Trim()); break;
                    case "huggingface": client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim()); break;
                    case "assemblyai": client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim()); break;
                    case "gladia": client.DefaultRequestHeaders.Add("x-gladia-key", apiKey.Trim()); break;
                    case "speechmatics": client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim()); break;
                }
            }

            string model = sttModel == null ? null : sttModel();
            model = string.IsNullOrWhiteSpace(model) ? DefaultModel(provider) : model;
            string text;
            switch (provider)
            {
                case "openai": text = await OpenAiStyle(client, "https://api.openai.com/v1/audio/transcriptions", wav, language, model); break;
                case "groq": text = await OpenAiStyle(client, "https://api.groq.com/openai/v1/audio/transcriptions", wav, language, model); break;
                case "mistral": text = await OpenAiStyle(client, "https://api.mistral.ai/v1/audio/transcriptions", wav, language, model); break;
                case "together": text = await OpenAiStyle(client, "https://api.together.xyz/v1/audio/transcriptions", wav, language, model); break;
                case "lemonfox": text = await OpenAiStyle(client, "https://api.lemonfox.ai/v1/audio/transcriptions", wav, language, model); break;
                case "arcxapi": text = await OpenAiStyle(client, "https://api.arcangelo.net/stt", wav, language, model); break;
                case "deepgram": text = await Deepgram(client, wav, language, model); break;
                case "elevenlabs": text = await ElevenLabs(client, wav, language, model); break;
                case "huggingface": text = await HuggingFace(client, wav, model); break;
                case "assemblyai": text = await AssemblyAi(client, wav, language, model); break;
                case "gladia": text = await Gladia(client, wav, language); break;
                case "speechmatics": text = await Speechmatics(client, wav, language, model); break;
                default: throw new IOException("Unknown speech-to-text provider: " + provider);
            }
            return Regex.Replace(text, @"\s+", " ").Trim();
        }

        private async Task<string> OpenAiStyle(HttpClient client, string url, byte[] wav, string language, string model)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(wav, 0, wav.Length), "file", "voice.wav");
            form.Add(new StringContent(model), "model");
            form.Add(new StringContent(language), "language");
            form.Add(new StringContent("json"), "response_format");
            using var res = await client.PostAsync(url, form);
            string body = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode) throw new IOException(res.StatusCode + " " + body);
            using JsonDocument doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("text", out var t) ? t.GetString() : "";
        }

        private async Task<string> Deepgram(HttpClient client, byte[] wav, string language, string model)
        {
            var q = new System.Collections.Generic.Dictionary<string, string> { { "model", model }, { "smart_format", "true" } };
            if (!string.IsNullOrWhiteSpace(language)) q["language"] = language; else q["detect_language"] = "true";
            var qs = new FormUrlEncodedContent(q);
            string url = "https://api.deepgram.com/v1/listen?" + qs;
            using var content = new ByteArrayContent(wav);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
            using var res = await client.PostAsync(url, content);
            string body = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode) throw new IOException(res.StatusCode + " " + body);
            using JsonDocument doc = JsonDocument.Parse(body);
            return doc.RootElement.GetProperty("results").GetProperty("channels")[0].GetProperty("alternatives")[0].GetProperty("transcript").GetString();
        }

        private async Task<string> ElevenLabs(HttpClient client, byte[] wav, string language, string model)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(wav, 0, wav.Length), "file", "voice.wav");
            form.Add(new StringContent(model), "model_id");
            form.Add(new StringContent(language), "language_code");
            using var res = await client.PostAsync("https://api.elevenlabs.io/v1/speech-to-text", form);
            string body = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode) throw new IOException(res.StatusCode + " " + body);
            using JsonDocument doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("text", out var t) ? t.GetString() : "";
        }

        private async Task<string> HuggingFace(HttpClient client, byte[] wav, string model)
        {
            using var content = new ByteArrayContent(wav);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
            using var res = await client.PostAsync("https://router.huggingface.co/hf-inference/models/" + model, content);
            string body = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode) throw new IOException(res.StatusCode + " " + body);
            using JsonDocument doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("text", out var t) ? t.GetString() : "";
        }

        private async Task<string> AssemblyAi(HttpClient client, byte[] wav, string language, string model)
        {
            using var content = new ByteArrayContent(wav);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
            using var up = await client.PostAsync("https://api.assemblyai.com/v2/upload", content);
            string upBody = await up.Content.ReadAsStringAsync();
            if (!up.IsSuccessStatusCode) throw new IOException(up.StatusCode + " " + upBody);
            using JsonDocument upDoc = JsonDocument.Parse(upBody);
            string uploadUrl = upDoc.RootElement.GetProperty("upload_url").GetString();

            var jobBody = new StringContent("{\"audio_url\":\"" + uploadUrl + "\"" + (string.IsNullOrWhiteSpace(model) ? "" : ",\"speech_model\":\"" + model + "\"") + (string.IsNullOrWhiteSpace(language) ? ",\"language_detection\":true" : ",\"language_code\":\"" + language + "\"") + "}", Encoding.UTF8, "application/json");
            using var jobRes = await client.PostAsync("https://api.assemblyai.com/v2/transcript", jobBody);
            string jobBodyText = await jobRes.Content.ReadAsStringAsync();
            if (!jobRes.IsSuccessStatusCode) throw new IOException(jobRes.StatusCode + " " + jobBodyText);
            using JsonDocument jobDoc = JsonDocument.Parse(jobBodyText);
            string jobId = jobDoc.RootElement.GetProperty("id").GetString();

            for (int i = 0; i < 120; i++)
            {
                await Task.Delay(1000);
                using var poll = await client.GetAsync("https://api.assemblyai.com/v2/transcript/" + jobId);
                string pollBody = await poll.Content.ReadAsStringAsync();
                if (!poll.IsSuccessStatusCode) throw new IOException(poll.StatusCode + " " + pollBody);
                using JsonDocument pollDoc = JsonDocument.Parse(pollBody);
                string status = pollDoc.RootElement.GetProperty("status").GetString();
                if (status == "error") throw new IOException("AssemblyAI: " + pollDoc.RootElement.GetProperty("error").GetString());
                if (status == "completed") return pollDoc.RootElement.TryGetProperty("text", out var t) ? t.GetString() : "";
            }
            throw new IOException("AssemblyAI: transcription took too long.");
        }

        private async Task<string> Gladia(HttpClient client, byte[] wav, string language)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(wav, 0, wav.Length), "audio", "voice.wav");
            using var up = await client.PostAsync("https://api.gladia.io/v2/upload", form);
            string upBody = await up.Content.ReadAsStringAsync();
            if (!up.IsSuccessStatusCode) throw new IOException(up.StatusCode + " " + upBody);
            using JsonDocument upDoc = JsonDocument.Parse(upBody);
            string audioUrl = upDoc.RootElement.GetProperty("audio_url").GetString();

            var cfg = new StringContent("{\"audio_url\":\"" + audioUrl + "\"" + (string.IsNullOrWhiteSpace(language) ? "" : ",\"language_config\":{\"languages\":[\"" + language + "\"],\"code_switching\":false}") + "}", Encoding.UTF8, "application/json");
            using var jobRes = await client.PostAsync("https://api.gladia.io/v2/pre-recorded", cfg);
            string jobBody = await jobRes.Content.ReadAsStringAsync();
            if (!jobRes.IsSuccessStatusCode) throw new IOException(jobRes.StatusCode + " " + jobBody);
            using JsonDocument jobDoc = JsonDocument.Parse(jobBody);
            string jobId = jobDoc.RootElement.GetProperty("id").GetString();

            for (int i = 0; i < 120; i++)
            {
                await Task.Delay(1000);
                using var poll = await client.GetAsync("https://api.gladia.io/v2/pre-recorded/" + jobId);
                string pollBody = await poll.Content.ReadAsStringAsync();
                if (!poll.IsSuccessStatusCode) throw new IOException(poll.StatusCode + " " + pollBody);
                using JsonDocument pollDoc = JsonDocument.Parse(pollBody);
                string status = pollDoc.RootElement.GetProperty("status").GetString();
                if (status == "error") throw new IOException("Gladia: " + pollDoc.RootElement.GetProperty("error_code").GetString());
                if (status == "done") return pollDoc.RootElement.GetProperty("result").GetProperty("transcription").GetProperty("full_transcript").GetString();
            }
            throw new IOException("Gladia: transcription took too long.");
        }

        private async Task<string> Speechmatics(HttpClient client, byte[] wav, string language, string model)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(wav, 0, wav.Length), "data_file", "voice.wav");
            string config = "{\"type\":\"transcription\",\"transcription_config\":{\"language\":\"" + (string.IsNullOrWhiteSpace(language) ? "en" : language) + "\",\"operating_point\":\"" + model + "\"}}";
            form.Add(new StringContent(config), "config");
            using var jobRes = await client.PostAsync("https://asr.api.speechmatics.com/v2/jobs", form);
            string jobBody = await jobRes.Content.ReadAsStringAsync();
            if (!jobRes.IsSuccessStatusCode) throw new IOException(jobRes.StatusCode + " " + jobBody);
            using JsonDocument jobDoc = JsonDocument.Parse(jobBody);
            string jobId = jobDoc.RootElement.GetProperty("id").GetString();

            for (int i = 0; i < 120; i++)
            {
                await Task.Delay(1000);
                using var poll = await client.GetAsync("https://asr.api.speechmatics.com/v2/jobs/" + jobId);
                string pollBody = await poll.Content.ReadAsStringAsync();
                if (!poll.IsSuccessStatusCode) throw new IOException(poll.StatusCode + " " + pollBody);
                using JsonDocument pollDoc = JsonDocument.Parse(pollBody);
                string status = pollDoc.RootElement.GetProperty("job").GetProperty("status").GetString();
                if (status == "rejected" || status == "deleted") throw new IOException("Speechmatics: job " + status);
                if (status == "done") break;
            }
            using var tr = await client.GetAsync("https://asr.api.speechmatics.com/v2/jobs/" + jobId + "/transcript?format=txt");
            return await tr.Content.ReadAsStringAsync();
        }

        private static string DefaultModel(string provider)
        {
            switch (provider)
            {
                case "openai": return "gpt-4o-mini-transcribe";
                case "groq": return "whisper-large-v3-turbo";
                case "deepgram": return "nova-3";
                case "elevenlabs": return "scribe_v1";
                case "mistral": return "voxtral-mini-latest";
                case "together": return "openai/whisper-large-v3";
                case "huggingface": return "openai/whisper-large-v3-turbo";
                case "lemonfox": return "whisper-1";
                case "assemblyai": return "universal";
                case "gladia": return "";
                case "speechmatics": return "enhanced";
                case "arcxapi": return "g2-stt";
                default: return "";
            }
        }

        internal async Task<string> Text(short[] samples, CancellationToken stop)
        {
            if (samples == null || samples.Length == 0) return "";
            bool mac = OperatingSystem.IsMacOS();
            string engine = Find(Recognizer, folder);
            if (engine == null) throw new IOException("Extract sherpa-onnx into Capri/ears under your config folder, or put sherpa-onnx-offline on PATH, so I can hear words.");
            string speaks = (spoken == null ? Brain.Language : spoken()) ?? "English";
            string language = Brain.LanguageCode(speaks);
            Hearing model = Pick(Models(folder), language, chosen == null ? null : chosen());
            if (model == null) throw new IOException("Put my English Parakeet model in Capri/ears/" + English + " under your config folder.");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            string spare = null;
            try
            {
                FileStream wave;
                string audio;
                if (mac)
                {
                    spare = audio = Path.Combine(Path.GetTempPath(), "capri-voice-" + Guid.NewGuid().ToString("N") + ".wav");
                    wave = new FileStream(spare, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite });
                }
                else
                {
                    int fd = memfd_create("capri-voice", CloseOnExec);
                    if (fd < 0) throw new IOException();
                    wave = new FileStream(new SafeFileHandle(new IntPtr(fd), true), FileAccess.Write);
                    audio = "/proc/" + Environment.ProcessId + "/fd/" + fd;
                }
                using var held = wave;
                wave.Write(Voice.Wave(samples, Rate));
                wave.Flush();
                using Process run = Start(engine, Arguments(model, Brain.Matching ? "auto" : language, audio));
                using var kill = limit.Token.Register(() => Stop(run));
                Task<string> reply = run.StandardOutput.ReadToEndAsync(limit.Token);
                Task errors = run.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
                try
                {
                    await run.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                    await errors.ConfigureAwait(false);
                    string json = await reply.ConfigureAwait(false);
                    if (run.ExitCode != 0) throw new IOException();
                    using JsonDocument result = JsonDocument.Parse(json);
                    return result.RootElement.GetProperty("text").GetString();
                }
                finally { Stop(run); }
            }
            catch (Exception error) when (error is IOException || error is InvalidOperationException || error is Win32Exception
                || error is JsonException || error is System.Collections.Generic.KeyNotFoundException || error is OperationCanceledException)
            {
                stop.ThrowIfCancellationRequested();
                throw new IOException(limit.IsCancellationRequested ? "My offline ears took too long to answer." : "My offline ears couldn't read that.");
            }
            finally
            {
                if (spare != null)
                    try { File.Delete(spare); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
            }
        }

        // Her 15 seconds start at the first audio, so a slow click on Allow in the Mac mic prompt doesn't cut the line short. Until
        // then she waits up to two minutes for the prompt, or for parec to connect, and if that runs out she says she was still
        // waiting instead of blaming your mic settings.
        private static async Task<short[]> Record(string mic, bool mac, CancellationToken stop)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromMinutes(2));
            bool started = false;
            try
            {
                using Process run = mac ? Start(mic) : Start(mic, RecorderArguments());
                using var kill = limit.Token.Register(() => Stop(run));
                Task errors = run.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
                try { return await Words(run.StandardOutput.BaseStream, limit.Token, () => { started = true; limit.CancelAfter(TimeSpan.FromSeconds(Patience + 15)); }).ConfigureAwait(false); }
                finally
                {
                    Stop(run);
                    await errors.ConfigureAwait(false);
                }
            }
            catch (Exception error) when (error is IOException || error is Win32Exception || error is OperationCanceledException)
            {
                stop.ThrowIfCancellationRequested();
                throw new IOException(Lost(mac, !started && limit.IsCancellationRequested));
            }
        }

        internal static string Lost(bool mac, bool waited)
        {
            if (waited) return mac ? "I was still waiting for you to let me use the mic. Once you've allowed it, click TALK again."
                : "I waited two minutes and your mic never sent me any sound. Check your sound settings and try TALK again.";
            return mac ? "I couldn't hear your default mic. Let me use it in System Settings > Privacy & Security > Microphone, then try TALK again."
                : "I couldn't hear your default mic. Check your sound settings and try TALK again.";
        }

        internal sealed class Hearing
        {
            internal string Name;
            internal string Tokens, Encoder, Decoder, Joiner, Voice;
            internal string[] Hears;
        }

        internal static List<Hearing> Models(string ears)
        {
            var found = new List<Hearing>();
            string[] folders;
            try { folders = Directory.GetDirectories(ears); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { return found; }
            Array.Sort(folders, StringComparer.Ordinal);
            foreach (string place in folders)
            {
                string tokens = Part(place, "tokens", ".txt");
                if (tokens == null) continue;
                string name = Path.GetFileName(place), lower = name.ToLowerInvariant();
                var model = new Hearing { Name = name, Tokens = tokens };
                if (lower.Contains("sense-voice") || lower.Contains("sensevoice"))
                {
                    model.Voice = Part(place, "model", ".onnx");
                    model.Hears = SenseVoice;
                    if (model.Voice == null) continue;
                }
                else
                {
                    model.Encoder = Part(place, "encoder", ".onnx");
                    model.Decoder = Part(place, "decoder", ".onnx");
                    model.Joiner = Part(place, "joiner", ".onnx");
                    if (model.Encoder == null || model.Decoder == null || model.Joiner == null) continue;
                    if (lower.Contains("parakeet") && lower.Contains("v2")) model.Hears = new[] { "en" };
                    else if (lower.Contains("parakeet") && (lower.Contains("v3") || lower.Contains("ultra"))) model.Hears = European;
                }
                found.Add(model);
            }
            return found;
        }

        internal static Hearing Pick(List<Hearing> models, string language, string chosen = null)
        {
            if (chosen != null) foreach (Hearing model in models) if (model.Name == chosen) return model;
            Hearing best = null, unknown = null, widest = null;
            foreach (Hearing model in models)
            {
                if (model.Hears == null) { if (unknown == null) unknown = model; continue; }
                if (widest == null || model.Hears.Length > widest.Hears.Length) widest = model;
                if (Array.IndexOf(model.Hears, language) < 0) continue;
                if (best == null || model.Hears.Length < best.Hears.Length) best = model;
            }
            return best ?? unknown ?? widest;
        }

        internal static string[] Arguments(Hearing model, string language, string audio)
        {
            if (model.Voice != null)
                return new[] { "--num-threads=2", "--tokens=" + model.Tokens, "--sense-voice-model=" + model.Voice,
                    "--sense-voice-language=" + (Array.IndexOf(SenseVoice, language) >= 0 ? language : "auto"), "--sense-voice-use-itn=1", audio };
            return new[] { "--num-threads=2", "--tokens=" + model.Tokens, "--encoder=" + model.Encoder, "--decoder=" + model.Decoder, "--joiner=" + model.Joiner, audio };
        }

        private static string Part(string place, string start, string end)
        {
            string plain = null;
            try
            {
                foreach (string file in Directory.GetFiles(place))
                {
                    string name = Path.GetFileName(file);
                    if (!name.StartsWith(start, StringComparison.OrdinalIgnoreCase) && !name.Contains("-" + start, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!name.EndsWith(end, StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains(".int8.", StringComparison.OrdinalIgnoreCase)) return file;
                    if (plain == null || name.Length < Path.GetFileName(plain).Length) plain = file;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
            return plain;
        }

        internal static async Task<short[]> Words(Stream mic, CancellationToken stop, Action started = null)
        {
            double patience = Patience;
            short[] samples = new short[(int)((patience + 8) * Rate)];
            byte[] frame = new byte[Frame * 2];
            int used = 0, quiet = 0, first = -1, run = 0, voicedFrames = 0;
            double w = 2 * Math.PI * 280 / Rate, a = Math.Sin(w) / Math.Sqrt(2), c = Math.Cos(w), a0 = 1 + a;
            double b0 = (1 + c) / 2 / a0, b1 = -(1 + c) / a0, a1 = -2 * c / a0, a2 = (1 - a) / a0;
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            bool heard = false;
            double floor = -1;
            while (used < samples.Length)
            {
                await mic.ReadExactlyAsync(frame, stop).ConfigureAwait(false);
                if (used == 0) started?.Invoke();
                long energy = 0;
                for (int i = 0; i < Frame; i++)
                {
                    double input = BinaryPrimitives.ReadInt16LittleEndian(frame.AsSpan(i * 2, 2));
                    double output = b0 * input + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2;
                    x2 = x1; x1 = input; y2 = y1; y1 = output;
                    short sample = (short)Math.Clamp(Math.Round(output), short.MinValue, short.MaxValue);
                    samples[used++] = sample;
                    energy += sample * sample;
                }
                double level = Math.Sqrt((double)energy / Frame);
                if (floor < 0) floor = level;
                bool sound = level >= Math.Max(150, floor * 2.2);
                run = sound ? run + 1 : 0;
                bool voiced = run >= 3;
                floor = level < floor ? floor * 0.7 + level * 0.3 : voiced ? floor * 0.998 + level * 0.002 : floor * 0.95 + level * 0.05;
                if (voiced) voicedFrames += run == 3 ? 3 : 1;
                quiet = voiced ? 0 : quiet + 1;
                if (voiced && first < 0) first = used - Frame * run;
                if (!heard) heard = run >= 6;
                if (!heard && used >= patience * Rate) break;
                if (heard && quiet >= 40) break;
            }
            int from = Math.Max(0, first - Rate / 2);
            voicedSeconds = voicedFrames * (double)Frame / Rate;
            if (voicedSeconds < 0.3) heard = false;
            return heard ? samples.AsSpan(from, used - from).ToArray() : Array.Empty<short>();
        }

        private static string Find(string name, string ears = null)
        {
            var places = new List<string>((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
            try { if (ears != null && Directory.Exists(ears)) foreach (string build in Directory.GetDirectories(ears)) places.Add(Path.Combine(build, "bin")); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { }
            places.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));
            if (OperatingSystem.IsMacOS()) places.Add("/opt/homebrew/bin");
            places.Add("/usr/local/bin");
            places.Add("/usr/bin");
            foreach (string path in places)
            {
                if (!Path.IsPathFullyQualified(path)) continue;
                string file = Path.Combine(path, name);
                if (File.Exists(file)) return file;
            }
            return null;
        }

        private static string Beside(string name)
        {
            string file = Path.Combine(AppContext.BaseDirectory, name);
            return File.Exists(file) ? file : null;
        }

        private static Process Start(string file, params string[] args)
        {
            var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in args) start.ArgumentList.Add(arg);
            return Process.Start(start);
        }

        private static void Stop(Process run)
        {
            try { if (!run.HasExited) run.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }

        [DllImport("libc")] private static extern int memfd_create(string name, uint flags);
    }
}
