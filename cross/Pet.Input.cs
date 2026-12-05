using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Avalonia.Threading;

namespace CapriDesktop
{
    // One microphone she can listen with. Node is PipeWire's node name, Fingerprint recognises the device
    // across restarts, and Default marks the system's default input.
    internal sealed class MicChoice
    {
        internal string Node, Description, Fingerprint;
        internal bool Default;
    }

    internal sealed partial class Pet
    {
        private sealed class MicrophoneMoved : Exception { }

        private MicChoice[] microphones = Array.Empty<MicChoice>();
        private int micVolume = -1;
        private string micProblem;
        private bool teaching;
        private string teachLine;
        private static readonly string[] Greetings = { "hey", "hi", "hiya", "hello", "yo", "ok", "okay", "oi", "um", "uh" };

        internal MicChoice[] Microphones => microphones;
        internal int MicVolume => micVolume;
        internal string MicProblem => micProblem;
        internal double HearingLive => hearing.Live;
        internal bool Teaching => teaching;
        internal string TeachLine => teachLine;
        internal string[] NameAliases => Saved.NameAliases ?? Array.Empty<string>();

        // Lists physical microphones: pw-dump goes through bridge/speech/sources.py, which keeps only real
        // ALSA or Bluetooth inputs and fingerprints them.
        internal static MicChoice[] ReadMicrophones()
        {
            byte[] inventory = ComputerProcess.Bytes("/usr/bin/pw-dump", Array.Empty<string>(), CancellationToken.None, 5000, 4 * 1024 * 1024);
            ProcessStartInfo info = ComputerProcess.Start("/usr/bin/python3", new[] { Path.Combine(AppContext.BaseDirectory, "bridge/speech/sources.py") });
            using Process filter = Process.Start(info);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using CancellationTokenRegistration abort = timeout.Token.Register(() => Bridge.Kill(filter));
            var read = filter.StandardOutput.ReadToEndAsync();
            var errors = filter.StandardError.ReadToEndAsync();
            filter.StandardInput.BaseStream.Write(inventory); filter.StandardInput.Close();
            filter.WaitForExit();
            if (filter.ExitCode != 0) throw new InvalidOperationException("Microphone inventory could not be verified.");
            using JsonDocument rows = JsonDocument.Parse(read.GetAwaiter().GetResult());
            var found = new List<MicChoice>();
            foreach (JsonElement row in rows.RootElement.EnumerateArray())
            {
                if (found.Count == 8) break;
                found.Add(new MicChoice
                {
                    Node = row.GetProperty("node").GetString(),
                    Description = row.GetProperty("description").GetString(),
                    Fingerprint = row.GetProperty("fingerprint").GetString(),
                    Default = row.TryGetProperty("default", out JsonElement flag) && flag.ValueKind == JsonValueKind.True,
                });
            }
            return found.ToArray();
        }

        // The mic she should use: the one saved in INPUT, else the system default, else the first one found.
        internal MicChoice ResolveMicrophone(MicChoice[] mics)
        {
            return mics.FirstOrDefault(m => m.Node == Saved.InputMicrophone) ?? mics.FirstOrDefault(m => m.Default) ?? mics.FirstOrDefault();
        }

        private void ApplyMicrophones(MicChoice[] mics)
        {
            microphones = mics;
            micProblem = null;
            Ears.Device = mics.Any(m => m.Node == Saved.InputMicrophone) ? Saved.InputMicrophone : null;
            NotifySettings();
        }

        private string MicTarget => Ears.Device ?? "@DEFAULT_SOURCE@";

        private static string Pactl()
        {
            foreach (string place in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Append("/usr/bin"))
            {
                if (!Path.IsPathFullyQualified(place)) continue;
                string file = Path.Combine(place, "pactl");
                if (File.Exists(file)) return file;
            }
            return null;
        }

        private static int ReadVolume(string target)
        {
            string pactl = Pactl();
            if (pactl == null) return -1;
            byte[] output = ComputerProcess.Bytes(pactl, new[] { "get-source-volume", target }, CancellationToken.None, 3000, 64 * 1024);
            Match percent = Regex.Match(System.Text.Encoding.UTF8.GetString(output), @"(\d+)%");
            return percent.Success ? int.Parse(percent.Groups[1].Value) : -1;
        }

        internal void RefreshMicrophones(Action after = null)
        {
            if (!OperatingSystem.IsLinux() || Program.Smoke != null) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    MicChoice[] mics = ReadMicrophones();
                    string device = mics.Any(m => m.Node == Saved.InputMicrophone) ? Saved.InputMicrophone : null;
                    int volume = ReadVolume(device ?? "@DEFAULT_SOURCE@");
                    Dispatcher.UIThread.Post(() => { ApplyMicrophones(mics); micVolume = volume; NotifySettings(); after?.Invoke(); });
                }
                catch (Exception error)
                {
                    Dispatcher.UIThread.Post(() => { micProblem = error.Message; NotifySettings(); });
                }
            });
        }

        internal void SetMicVolume(int percent)
        {
            if (!OperatingSystem.IsLinux()) return;
            micVolume = Math.Max(0, Math.Min(150, percent));
            string target = MicTarget, pactl = Pactl(), value = micVolume + "%";
            if (pactl == null) { micProblem = "Install pactl (PulseAudio tools) so she can set your input volume."; NotifySettings(); return; }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { ComputerProcess.Bytes(pactl, new[] { "set-source-volume", target, value }, CancellationToken.None, 3000, 64 * 1024); }
                catch (Exception error) { Dispatcher.UIThread.Post(() => { micProblem = error.Message; NotifySettings(); }); }
            });
        }

        // Saves the INPUT choice for TALK and, with Listen for Capri on, restarts the name listener on it.
        internal void SaveInputMicrophone(string node)
        {
            Saved.InputMicrophone = string.IsNullOrWhiteSpace(node) ? null : node;
            Save();
            RefreshMicrophones(() =>
            {
                if (!Saved.ListenCapri) return;
                Saved.MicrophoneNode = null;
                Saved.MicrophoneFingerprint = null;
                Save();
                StartNameListening();
            });
        }

        internal void MainframeTestMic()
        {
            if (teaching) return;
            if (hearing.Testing) StopHearingTest(); else StartHearingTest();
        }

        // Her offline ears don't always hear "Capri" the way someone says it. The word they hear right after the
        // greeting ("hey company") is saved, and from then on it counts as her name when it follows a greeting.
        internal static string[] LearnAliases(IEnumerable<string> heard, string[] known)
        {
            var learned = new List<string>(known ?? Array.Empty<string>());
            foreach (string line in heard)
            {
                string[] words = Regex.Split((line ?? "").Normalize(NormalizationForm.FormKC).ToLowerInvariant(), @"[^\p{L}']+")
                    .Select(word => word.Trim('\'')).Where(word => word.Length > 0).ToArray();
                int at = 0;
                while (at < words.Length && Array.IndexOf(Greetings, words[at]) >= 0) at++;
                if (at == 0 || at >= words.Length) continue;
                string word = words[at];
                if (word == "capri" || Array.IndexOf(Greetings, word) >= 0 || !Regex.IsMatch(word, @"\A[a-z][a-z']{1,31}\z")) continue;
                learned.Remove(word);
                learned.Add(word);
            }
            while (learned.Count > 8) learned.RemoveAt(0);
            return learned.ToArray();
        }

        // Teach her your voice: about 25 seconds with her offline ears in the sandbox, then she learns from what
        // they heard (see LearnAliases).
        internal void TeachName()
        {
            if (teaching || !OperatingSystem.IsLinux() || Program.Smoke != null) return;
            string python = Saved.OwnedAsrPython, manifest = Saved.OwnedAsrManifest;
            if (string.IsNullOrWhiteSpace(python) || string.IsNullOrWhiteSpace(manifest) || !File.Exists(python) || !File.Exists(manifest))
            {
                teachLine = "Set up Listen for Capri first. Teaching uses her offline ears.";
                NotifySettings();
                return;
            }
            MicChoice mic = ResolveMicrophone(microphones);
            if (mic == null)
            {
                teachLine = "No physical microphone found.";
                NotifySettings();
                return;
            }
            if (hearing.Testing) StopHearingTest();
            if (StopListening()) Talk.Dismiss();
            teaching = true;
            teachLine = "Starting her offline ears…";
            NotifySettings();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var heard = new List<string>();
                string problem = null;
                try { RunTeach(python, manifest, mic, heard); }
                catch (Exception error) { problem = error.Message; }
                Dispatcher.UIThread.Post(() => FinishTeach(heard, problem));
            });
        }

        private void TeachSays(string line)
        {
            Dispatcher.UIThread.Post(() => { if (teaching) { teachLine = line; NotifySettings(); } });
        }

        private void RunTeach(string python, string manifest, MicChoice mic, List<string> heard)
        {
            using Process child = Bridge.Start(python, "speech/teach_name.py", "ears", manifest);
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(75));
            using CancellationTokenRegistration kill = limit.Token.Register(() => Bridge.Kill(child));
            try
            {
                child.StandardInput.WriteLine(JsonSerializer.Serialize(new { source = mic.Node, fingerprint = mic.Fingerprint, manifest, seconds = 25 }));
                child.StandardInput.Flush();
                string line;
                while ((line = Bridge.ReadLine(child.StandardOutput, 65536)) != null)
                {
                    using JsonDocument reply = JsonDocument.Parse(line);
                    JsonElement value = reply.RootElement;
                    string kind = value.GetProperty("event").GetString();
                    if (kind == "error") throw new InvalidOperationException(value.GetProperty("message").GetString());
                    if (kind == "done") return;
                    if (kind == "listening") TeachSays("Say \"Hey Capri\" now, five times, with a pause after each.");
                    else if (kind == "heard")
                    {
                        string text = value.GetProperty("text").GetString();
                        heard.Add(text);
                        TeachSays("Heard \"" + text + "\" (" + heard.Count + "/5)");
                    }
                }
                if (limit.IsCancellationRequested) throw new InvalidOperationException("Teaching took too long and stopped.");
                throw new InvalidOperationException("Teaching stopped. Check the selected microphone and the local decoder setup.");
            }
            finally { Bridge.Kill(child); }
        }

        private void FinishTeach(List<string> heard, string problem)
        {
            teaching = false;
            string[] before = NameAliases;
            string[] after = LearnAliases(heard, before);
            string[] added = after.Where(word => Array.IndexOf(before, word) < 0).ToArray();
            if (added.Length > 0) { Saved.NameAliases = after; Save(); }
            teachLine = problem != null ? problem
                : heard.Count == 0 ? "She heard nothing. Check the level with Test, then try again."
                : added.Length > 0 ? "Learned. She now also answers to \"Hey " + string.Join("\", \"Hey ", added) + "\"."
                : heard.Any(NameListeningText.Named) ? "She already hears \"Capri\" from you. Nothing new to learn."
                : "She heard \"" + heard[0] + "\" with no greeting. Start with \"Hey\" and try again.";
            NotifySettings();
        }

        internal void ClearNameAliases()
        {
            if (teaching || NameAliases.Length == 0) return;
            Saved.NameAliases = null;
            Save();
            teachLine = "She forgot the name sounds she learned.";
            if (NameListeningEnabled) StartNameListening();
            NotifySettings();
        }
    }
}
