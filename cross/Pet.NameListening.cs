using System;
using System.IO;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed partial class Settings
    {
        [DataMember] internal bool ListenCapri;
        [DataMember] internal bool ListenCapriHold;
        [DataMember] internal string ListenCapriHoldContext;
        [DataMember] internal string ListenCapriHoldMic;
        [DataMember] internal string[] NameAliases;
    }

    internal static class NameListeningText
    {
        internal static bool Named(string text)
        {
            return Regex.IsMatch(text ?? "", @"(?<!\w)capri(?!\w)", RegexOptions.IgnoreCase);
        }

        internal static string Request(string text)
        {
            text = (text ?? "").Trim();
            text = Regex.Replace(text, @"^(?:hey\s+)?capri(?:[\s,:.!?]+|$)", "", RegexOptions.IgnoreCase);
            return Regex.Replace(text, @"[\s,:.!?]+capri[.!?]*$", "", RegexOptions.IgnoreCase).Trim();
        }

        internal static bool NameAlone(string text)
        {
            if (text == null) return false;
            string normalized;
            try { normalized = text.Normalize(NormalizationForm.FormKC); }
            catch (ArgumentException) { normalized = text; }
            normalized = normalized.ToLowerInvariant().Replace('\u0130', 'i').Replace('\u0131', 'i');
            const string word = @"[\p{L}\p{N}_]";
            string name = @"(?<!" + word + @")capri(?!" + word + @")";
            if (!Regex.IsMatch(normalized, name, RegexOptions.CultureInvariant)) return false;
            string left = Regex.Replace(normalized, name, " ", RegexOptions.CultureInvariant);
            foreach (string part in Regex.Split(left, @"[^\p{L}\p{N}]+"))
                if (part.Length > 0 && !Regex.IsMatch(part, @"\A(?:hey|hi|hiya|hello|yo|ok|okay|oi|um|uh)\z", RegexOptions.CultureInvariant))
                    return false;
            return true;
        }
    }

    internal sealed partial class Pet
    {
        private sealed record NameContext(IBrainProvider Provider, string Model, Cloud Remote, string RemoteModel,
            object Local, string Session, string Source, string Fingerprint, string Python, string Manifest,
            string RemoteKey, string VoiceConfiguration);
        private readonly OwnedNameEars nameEars = new OwnedNameEars();
        private NameContext nameContext;
        private Task nameLifetime = Task.CompletedTask;
        private long nameEpoch;
        private bool nameStopped = true, nameStartup, nameClosed, nameChecking, nameStarting, nameChoosing, nameRetry;
        private double nameRetryAt;
        private bool nameBarPaused;
        private double nameHeardAt = double.NegativeInfinity;
        private bool nameLockPaused;
        private bool nameMicGate, nameDeliberate;
        internal const string NameMicChangedStatus = "Name listening stopped after a state change. Turn Listen for Capri off and on to resume.";
        private bool nameActivationNote;
        private string nameIdentity, nameStatus = "Local name listening is off.";
        private double nextNameIdentityCheck, macSpeechUntil;

        internal bool NameListeningEnabled => Saved.ListenCapri && !nameStopped;
        internal string NameListeningStatus => nameStatus;
        internal bool NameBarredNow { get { return NameBarred; } }
        internal static Func<bool?> LockedForNameListening = delegate
        {
            if (!OperatingSystem.IsLinux()) return false;
            return LockedFromDesktop(HyprlandDesktop.Current?.VisualSnapshot, Limbs.SessionLocked);
        };
        internal static bool? LockedFromDesktop(HyprlandSnapshot snapshot, Func<bool?> logind)
        {
            if (snapshot != null) return snapshot.Locked;
            return logind == null ? null : logind();
        }
        internal static bool? LockedFromSnapshot(HyprlandSnapshot snapshot) => snapshot == null ? null : (bool?)snapshot.Locked;
        internal static bool NameBarredByLock() => LockedForNameListening() == true;
        private bool NameBarred => NameBarredAt(LockedForNameListening());
        private bool NameBarredAt(bool? locked) => nameClosed || quitting || Listening || teaching ||
            Talk?.Typer.Secret == true || locked == true;

        private NameContext CaptureNameContext() => new NameContext(Brain.Provider, Brain.Model, Brain.Remote,
            Brain.Remote?.Model, Brain.Local, HyprlandDesktop.Current?.SessionId, Saved.MicrophoneNode,
            Saved.MicrophoneFingerprint, Saved.OwnedAsrPython, Saved.OwnedAsrManifest,
            Brain.Remote?.Key, Saved.VoiceProvider + "|" + Saved.VoiceId + "|" + Saved.OwnedVoicePython + "|" + Saved.OwnedVoiceProfile + "|" + Saved.Silent + "|" + Saved.LocalVoiceUrl + "|" + Saved.LocalVoiceModel + "|" + Saved.LocalVoiceName + "|" + Saved.LocalVoiceFormat + "|" + Saved.SpeechModel);

        private bool SameNameContext(NameContext value)
        {
            if (value == null) return false;
            return ReferenceEquals(value.Provider, Brain.Provider) && ReferenceEquals(value.Remote, Brain.Remote) &&
                ReferenceEquals(value.Local, Brain.Local) && value.Model == Brain.Model && value.RemoteModel == Brain.Remote?.Model &&
                value.RemoteKey == Brain.Remote?.Key && value.Session == HyprlandDesktop.Current?.SessionId &&
                value.Source == Saved.MicrophoneNode && value.Fingerprint == Saved.MicrophoneFingerprint &&
                value.Python == Saved.OwnedAsrPython && value.Manifest == Saved.OwnedAsrManifest &&
                value.VoiceConfiguration == Saved.VoiceProvider + "|" + Saved.VoiceId + "|" + Saved.OwnedVoicePython + "|" +
                    Saved.OwnedVoiceProfile + "|" + Saved.Silent + "|" + Saved.LocalVoiceUrl + "|" + Saved.LocalVoiceModel + "|" +
                    Saved.LocalVoiceName + "|" + Saved.LocalVoiceFormat + "|" + Saved.SpeechModel;
        }

        private static string NameIdentity(NameContext value)
        {
            string account = value.Provider?.Identity ?? "local";
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(account + "|" + value.Model + "|" +
                value.RemoteModel + "|" + value.Session + "|" + value.Source + "|" + value.Fingerprint)));
        }

        private NameListeningState NameState() => NameState(LockedForNameListening());
        private NameListeningState NameState(bool? observedLock) => new NameListeningState(nameIdentity, Saved.MicrophoneNode,
            Saved.MicrophoneFingerprint, NameBarredAt(observedLock), SpeechAudio.MicrophoneHeld || Chimes.Masking || (OperatingSystem.IsMacOS() && Now < macSpeechUntil),
            Talk?.ThinkingNow == true || ComputerJobs.Active, ComputerJobs.GameRunning);

        private void InitializeNameListening()
        {
            SpeechAudio.BeforePlayback += GateNamePlayback;
            RefreshMicrophones();
            if (OperatingSystem.IsMacOS())
            {
                Voice.Playback = wav =>
                {
                    if (Saved.ListenCapri)
                    {
                        nameEars.GateForPlayback();
                        macSpeechUntil = Now + Voice.Seconds(wav) + 0.7;
                    }
                    Limbs.Speak(wav);
                };
                Voice.Silence = () => { Limbs.Hush(); macSpeechUntil = Now + 0.7; };
            }
            bool staleHold = Saved.ListenCapriHold && !NameHoldContextMatches();
            bool micMoved = staleHold && Saved.ListenCapriHoldMic != null && Saved.ListenCapriHoldMic != NameMic();
            if (staleHold) ClearNameHold();
            if (micMoved && Saved.ListenCapri)
            {
                nameMicGate = true;
                nameStatus = NameMicChangedStatus;
            }
            nameStartup = Saved.ListenCapri && !staleHold && !(OperatingSystem.IsLinux() && Saved.ListenCapriHold);
            if (Saved.ListenCapri && Saved.ListenCapriHold && !nameStartup)
            {
                nameStatus = "Paused after a locked screen. Turn Listen for Capri off and on, or unlock, to bring her back.";
                nameLockPaused = true;
            }
            Closed += (_, _) =>
            {
                nameClosed = true;
                SpeechAudio.BeforePlayback -= GateNamePlayback;
                StopNameListening("Local name listening stopped.");
            };
        }

        private void GateNamePlayback() => nameEars.GateForPlayback();

        private string NameMic() => Saved.MicrophoneNode + "|" + Saved.MicrophoneFingerprint;

        private bool NameMicMoved(NameContext from) => from != null && (from.Source != Saved.MicrophoneNode || from.Fingerprint != Saved.MicrophoneFingerprint);

        private void StopForChangedContext(NameContext from)
        {
            if (NameMicMoved(from))
            {
                nameMicGate = true;
                StopNameListening(NameMicChangedStatus);
                return;
            }
            StopNameListening("Restarting name listening after a settings change.");
        }

        private void DropNameHoldForChangedContext()
        {
            if (!Saved.ListenCapriHold && !nameLockPaused) return;
            if (NameHoldContextMatches() && (nameContext == null || SameNameContext(nameContext))) return;
            ClearNameHold();
        }

        private void ClearNameHold()
        {
            Saved.ListenCapriHold = false;
            Saved.ListenCapriHoldContext = null;
            Saved.ListenCapriHoldMic = null;
            Save();
            nameLockPaused = false;
        }

        private string NameHoldContext()
        {
            string context = Saved.MicrophoneNode + "|" + Saved.MicrophoneFingerprint + "|" + Saved.OwnedAsrPython + "|" +
                Saved.OwnedAsrManifest + "|" + Brain.Model + "|" + Brain.Remote?.Model + "|" + Brain.Remote?.Key + "|" +
                Saved.BrainProvider + "|" + Brain.Server + "|" + HyprlandDesktop.Current?.SessionId + "|" +
                Saved.VoiceProvider + "|" + Saved.VoiceId + "|" +
                Saved.OwnedVoicePython + "|" + Saved.OwnedVoiceProfile + "|" + Saved.Silent + "|" + Saved.LocalVoiceUrl + "|" +
                Saved.LocalVoiceModel + "|" + Saved.LocalVoiceName + "|" + Saved.LocalVoiceFormat + "|" + Saved.SpeechModel;
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(context)));
        }

        private void HoldNameListening()
        {
            Saved.ListenCapriHold = true;
            Saved.ListenCapriHoldContext = NameHoldContext();
            Saved.ListenCapriHoldMic = NameMic();
            Save();
        }

        private bool NameHoldContextMatches()
        {
            return Saved.ListenCapriHoldContext != null && Saved.ListenCapriHoldContext == NameHoldContext();
        }

        private void StartNameListeningFromHold()
        {
            StartNameListening();
            if (nameStopped && Saved.ListenCapri && LockedForNameListening() == true)
            {
                HoldNameListening();
                nameLockPaused = true;
                SetNameStatus("Paused while the screen is locked.");
            }
        }

        internal void ObserveNameLock(bool? locked)
        {
            DropNameHoldForChangedContext();
            if (locked == true)
            {
                if (nameContext != null && !SameNameContext(nameContext))
                {
                    if (!nameStopped) StopForChangedContext(nameContext);
                    return;
                }
                if (!nameStopped)
                {
                    HoldNameListening();
                    StopNameListening("Paused while the screen is locked.");
                    nameLockPaused = true;
                }
                return;
            }
            if (locked != false) return;
            if (nameLockPaused && Saved.ListenCapriHold && Saved.ListenCapri && !NameBarredAt(locked) && !nameClosed &&
                (nameContext == null || SameNameContext(nameContext)))
            {
                ClearNameHold();
                StartNameListeningFromHold();
            }
        }

        internal void SetNameListening(bool on)
        {
            if (!(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) || Program.Smoke != null) return;
            EnableNameListening(on);
        }

        private void EnableNameListening(bool on)
        {
            nameMicGate = false;
            if (on && OperatingSystem.IsLinux() && Saved.ListenCapriHold)
            {
                bool? locked = LockedForNameListening();
                if (locked == true)
                {
                    Saved.ListenCapri = true;
                    Save();
                    StopNameListening("Paused while the screen is locked.");
                    nameLockPaused = true;
                    return;
                }
                if (locked == null)
                {
                    if (Talk == null) return;
                    long promptTicket = nameEpoch;
                    Talk.AskFor("(name listening)", "Capri can't reliably detect whether your screen is locked. Her microphone may keep listening while your screen is locked. Type YES to resume listening, or NO to keep her paused.", answer =>
                    {
                        if (promptTicket != nameEpoch) return;
                        if (!string.Equals(answer?.Trim(), "yes", StringComparison.OrdinalIgnoreCase))
                        {
                            Saved.ListenCapri = false;
                            Save();
                            StopNameListening("Local name listening is off.");
                            return;
                        }
                        bool? answerLock = LockedForNameListening();
                        if (answerLock == true)
                        {
                            Saved.ListenCapri = true;
                            HoldNameListening();
                            StopNameListening("Paused while the screen is locked.");
                            nameLockPaused = true;
                            return;
                        }
                        Saved.ListenCapri = true;
                        ClearNameHold();
                        StartNameListeningFromHold();
                    });
                    return;
                }
                if (Saved.ListenCapriHold || Saved.ListenCapriHoldContext != null || nameLockPaused) ClearNameHold();
            }
            Saved.ListenCapri = on;
            if (on && OperatingSystem.IsMacOS())
            {
                Saved.MicrophoneNode = null;
                Saved.MicrophoneFingerprint = null;
            }
            Save();
            if (!on) { StopNameListening("Local name listening is off."); return; }
            nameActivationNote = true;
            StartNameListening();
        }

        private static bool NameMicrophoneSet(string source, string fingerprint)
        {
            return !string.IsNullOrWhiteSpace(source) && !string.IsNullOrWhiteSpace(fingerprint) &&
                (!OperatingSystem.IsMacOS() || (source == "mac-default" && fingerprint.Length == 64));
        }

        private void SetNameStatus(string status)
        {
            if (nameStatus == status) return;
            nameStatus = status;
            NotifySettings();
        }

        private string NameBarStatus()
        {
            return Listening ? "TALK owns the microphone. Name listening resumes when TALK finishes."
                : "Name listening paused while her mic is busy. It resumes on its own.";
        }

        private void StopNameListening(string status = "Name listening stopped. Turn Listen for Capri on to resume.")
        {
            nameRetry = false;
            nameEpoch++;
            nameStopped = true;
            nameStarting = false;
            nameStartup = false;
            nameLockPaused = false;
            nameBarPaused = false;
            nameDeliberate = status == "Local name listening is off." || status == "Local name listening stopped.";
            nameEars.Stop();
            SetNameStatus(status);
        }

        private async void StartNameListening()
        {
            StopNameListening();
            bool? startLock = LockedForNameListening();
            if (NameBarredAt(startLock))
            {
                if (startLock == true && Saved.ListenCapri)
                {
                    HoldNameListening();
                    nameLockPaused = true;
                    nameActivationNote = false;
                    SetNameStatus("Paused while the screen is locked.");
                    return;
                }
                nameActivationNote = false;
                nameBarPaused = true;
                SetNameStatus(NameBarStatus());
                return;
            }
            NameContext captured = CaptureNameContext();
            if (!NameMicrophoneSet(captured.Source, captured.Fingerprint))
            { nameActivationNote = false; ChooseNameMicrophone(); return; }
            long ticket = nameEpoch;
            nameContext = captured;
            nameStopped = false;
            nameStarting = true;
            SetNameStatus("Starting local name listening…");
            if (nameActivationNote)
            {
                nameActivationNote = false;
                if (Talk != null) Talk.Answer("(name listening)", "She can't always tell when the screen is locked, so on some desktops she may keep listening while it is.");
            }
            try
            {
                await nameLifetime;
                bool moved = false;
                string identity = await Task.Run(() =>
                {
                    if (string.IsNullOrWhiteSpace(captured.Python) || string.IsNullOrWhiteSpace(captured.Manifest) ||
                        !File.Exists(captured.Python) || !File.Exists(captured.Manifest))
                        throw new InvalidOperationException("Set up the local Moonshine decoder before enabling name listening.");
                    moved = OperatingSystem.IsLinux() && Program.Smoke == null && MicrophoneGone(captured);
                    return NameIdentity(captured);
                });
                if (ticket != nameEpoch || nameStopped) return;
                bool? gateLock = LockedForNameListening();
                bool contextChanged = !SameNameContext(captured);
                if (NameBarredAt(gateLock))
                {
                    if (gateLock == true)
                    {
                        HoldNameListening();
                        StopNameListening("Paused while the screen is locked.");
                        nameLockPaused = true;
                        return;
                    }
                    StopNameListening(NameBarStatus());
                    nameBarPaused = true;
                    return;
                }
                if (moved) throw new MicrophoneMoved();
                nameContext = captured;
                nameIdentity = identity;
                nextNameIdentityCheck = Now + 1;
                nameLifetime = nameEars.Start(captured.Python, captured.Manifest, NameState(),
                    status => Dispatcher.UIThread.Post(() => { if (ticket == nameEpoch && !nameStopped) SetNameStatus(status); }),
                    transcript => ValidateNameFinal(ticket, captured, identity, transcript),
                    error => Dispatcher.UIThread.Post(() => { if (ticket == nameEpoch) { StopNameListening(error); RetryNameListening(); } }), Saved.NameAliases);
            }
            catch (MicrophoneMoved)
            {
                if (ticket != nameEpoch) return;
                nameStarting = false;
                Saved.MicrophoneNode = null;
                Saved.MicrophoneFingerprint = null;
                Save();
                StartNameListening();
            }
            catch (Exception error)
            {
                if (ticket == nameEpoch)
                {
                    StopNameListening(error is InvalidOperationException ? error.Message :
                        "Local name listening could not start. Check the retained decoder and account setup.");
                    if (!(error is InvalidOperationException)) RetryNameListening();
                }
            }
            finally { if (ticket == nameEpoch) nameStarting = false; }
        }

        private void RetryNameListening()
        {
            nameRetry = true;
            nameRetryAt = Now + 3;
        }

        private static bool MicrophoneGone(NameContext captured)
        {
            try { return !System.Linq.Enumerable.Any(ReadMicrophones(), m => m.Node == captured.Source && m.Fingerprint == captured.Fingerprint); }
            catch (Exception) { return false; }
        }

        private void ChooseNameMicrophone()
        {
            if (OperatingSystem.IsMacOS()) { ChooseMacNameMicrophone(); return; }
            long ticket = nameEpoch;
            nameChoosing = true;
            Talk.Answer("(microphone)", "Checking available physical microphones…");
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    MicChoice[] mics = ReadMicrophones();
                    Dispatcher.UIThread.Post(() =>
                    {
                        nameChoosing = false;
                        if (ticket != nameEpoch || !Saved.ListenCapri) return;
                        ApplyMicrophones(mics);
                        MicChoice pick = ResolveMicrophone(mics);
                        if (pick == null) { StopNameListening("No physical microphone is available."); return; }
                        Saved.MicrophoneNode = pick.Node;
                        Saved.MicrophoneFingerprint = pick.Fingerprint;
                        Save();
                        StartNameListening();
                    });
                }
                catch (Exception error) { Dispatcher.UIThread.Post(() => { nameChoosing = false; if (ticket == nameEpoch && Saved.ListenCapri) StopNameListening(error.Message); }); }
            });
        }

        private void ChooseMacNameMicrophone()
        {
            long ticket = nameEpoch;
            Talk.Answer("(microphone)", "Checking the macOS default microphone…");
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string helper = Path.Combine(AppContext.BaseDirectory, "capri-mic");
                    using var process = new System.Diagnostics.Process();
                    process.StartInfo = new System.Diagnostics.ProcessStartInfo(helper)
                    {
                        UseShellExecute = false, RedirectStandardOutput = true,
                        RedirectStandardError = true, CreateNoWindow = true
                    };
                    process.StartInfo.ArgumentList.Add("--identity");
                    process.Start();
                    string result = process.StandardOutput.ReadToEnd();
                    if (!process.WaitForExit(5000)) { Bridge.Kill(process); throw new InvalidOperationException("The macOS microphone check timed out."); }
                    if (process.ExitCode != 0) throw new InvalidOperationException("No macOS default microphone is available.");
                    using var json = System.Text.Json.JsonDocument.Parse(result);
                    string uid = json.RootElement.GetProperty("uid").GetString();
                    string name = json.RootElement.GetProperty("name").GetString();
                    if (string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("No macOS default microphone is available.");
                    string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uid))).ToLowerInvariant();
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (ticket != nameEpoch || !Saved.ListenCapri) return;
                        Talk.AskFor("(microphone)", "Listen for Hey Capri will use your Mac's CURRENT default mic: " + name +
                            ". Change the default mic under System Settings > Sound > Input first if needed. Type YES to enable local listening, or NO to cancel.", answer =>
                        {
                            if (ticket != nameEpoch || !Saved.ListenCapri) return;
                            if (!string.Equals(answer?.Trim(), "yes", StringComparison.OrdinalIgnoreCase))
                            {
                                Saved.ListenCapri = false; Save(); StopNameListening("Local name listening is off."); return;
                            }
                            Saved.MicrophoneNode = "mac-default";
                            Saved.MicrophoneFingerprint = fingerprint;
                            Save(); StartNameListening();
                        });
                    });
                }
                catch (Exception error)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (ticket == nameEpoch && Saved.ListenCapri)
                            StopNameListening("Mac microphone setup failed: " + error.Message);
                    });
                }
            });
        }

        private void ValidateNameFinal(long ticket, NameContext captured, string identity, NameTranscript transcript)
        {
            int providerGeneration = captured.Provider?.Generation ?? 0;
            _ = Task.Run(() =>
            {
                bool current;
                try { current = identity == NameIdentity(captured); }
                catch (Exception) { current = false; }
                Dispatcher.UIThread.Post(() =>
                {
                    if (ticket != nameEpoch || nameStopped || !Saved.ListenCapri) return;
                    if (!current || !SameNameContext(captured))
                    { StopForChangedContext(captured); return; }
                    if (providerGeneration != (captured.Provider?.Generation ?? 0)) return;
                    if (NameBarred || Chimes.Masking || SpeechAudio.MicrophoneHeld || (OperatingSystem.IsMacOS() && Now < macSpeechUntil) || !nameEars.IsCurrent(transcript)) return;
                    NameLineAccepted(transcript.Text);
                });
            });
        }

        internal void NameLineAccepted(string text)
        {
            nameHeardAt = Now;
            if (away) ComeBack();
            if (shushed) ToggleShush(false);
            napAsked = napping = false;
            bool woke = Asleep;
            if (woke) Wake();
            string request = NameListeningText.NameAlone(text) ? "" : NameListeningText.Request(text);
            if (request.Length > 0 && Saved.SttProvider == null)
            {
                Chimes.Play(Chime.Heard);
                if (Program.Smoke == null) StartConversation();
                Hear(request, true);
                return;
            }
            if (!woke) Play(seat != null ? perchGlitch : glitch);
            Chimes.Play(Chime.Listening);
            if (Program.Smoke == null) StartConversation(0.6);
        }

        private void TickNameListening()
        {
            if (!(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) || Program.Smoke != null || nameClosed) return;
            DropNameHoldForChangedContext();
            bool? locked = OperatingSystem.IsLinux() ? Pet.LockedForNameListening() : null;
            if (nameStartup && opened && locked != true && !NameBarredAt(locked))
            { nameStartup = false; StartNameListeningFromHold(); if (nameStopped) nameRetry = true; }
            if (OperatingSystem.IsLinux() && Saved.ListenCapri) ObserveNameLock(locked);
            if (nameStopped)
            {
                if (nameBarPaused && nameContext != null && !SameNameContext(nameContext) && NameMicMoved(nameContext))
                {
                    nameBarPaused = false;
                    nameMicGate = true;
                    SetNameStatus("The listening context changed. Turn Listen for Capri off and on to resume.");
                    return;
                }
                if (nameBarPaused && Saved.ListenCapri && !nameClosed && !NameBarredAt(locked) &&
                    (nameContext == null || SameNameContext(nameContext)))
                {
                    nameBarPaused = false;
                    nameMicGate = false;
                    StartNameListening();
                    return;
                }
                if (Now >= nameRetryAt && !nameMicGate && !nameLockPaused && !nameDeliberate && !nameChoosing && Saved.ListenCapri && !nameClosed && !NameBarredAt(locked))
                {
                    nameRetryAt = Now + 3;
                    StartNameListening();
                }
                return;
            }
            if (NameBarredAt(locked) || nameContext != null && !SameNameContext(nameContext))
            {
                bool contextChanged = nameContext != null && !SameNameContext(nameContext);
                if (!contextChanged && locked == true)
                {
                    if (!Saved.ListenCapriHold && Saved.ListenCapri) HoldNameListening();
                    StopNameListening("Paused while the screen is locked.");
                    nameLockPaused = true;
                    return;
                }
                if (contextChanged)
                {
                    StopForChangedContext(nameContext);
                    return;
                }
                StopNameListening(NameBarStatus());
                nameBarPaused = true;
                return;
            }
            if (nameStarting || !nameEars.Active)
            {
                if (!nameStarting && !nameChoosing && !nameStopped && !nameMicGate && Now >= nameRetryAt && Saved.ListenCapri && !NameBarredAt(locked) &&
                    (nameContext == null || SameNameContext(nameContext)))
                {
                    nameRetryAt = Now + 3;
                    StartNameListening();
                }
                return;
            }
            nameEars.Update(NameState(locked));
            if (nameChecking || Now < nextNameIdentityCheck) return;
            nameChecking = true;
            nextNameIdentityCheck = Now + 1;
            long ticket = nameEpoch;
            NameContext captured = nameContext;
            string identity = nameIdentity;
            _ = Task.Run(() =>
            {
                bool current;
                try { current = identity == NameIdentity(captured); }
                catch (Exception) { current = false; }
                Dispatcher.UIThread.Post(() =>
                {
                    nameChecking = false;
                    if (ticket == nameEpoch && !nameStopped && (!current || !SameNameContext(captured)))
                        StopForChangedContext(captured);
                });
            });
        }

    }
}
