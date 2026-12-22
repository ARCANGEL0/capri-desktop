using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        private readonly object liveGate = new object();
        private readonly List<string> liveLines = new List<string>();
        private int liveSeq;
        private string narrationNext, narrationCaption;
        private bool narrating;
        private double narratingUntil = -1;
        private volatile Tuple<bool, bool, string, string> replySeenBox = Tuple.Create(false, true, "", "");
        private (bool Thinking, bool Done, string Text, string Full) replySeen
        {
            get { var b = replySeenBox; return (b.Item1, b.Item2, b.Item3, b.Item4); }
            set { replySeenBox = Tuple.Create(value.Thinking, value.Done, value.Text, value.Full); }
        }

        internal bool Narrating => Now < narratingUntil;
        internal string NarrationCaption => Narrating ? narrationCaption : null;

        internal (int Seq, string[] Lines) LiveNow()
        {
            lock (liveGate) return (liveSeq, liveLines.ToArray());
        }

        internal void Narrate(string line)
        {
            line = (line ?? "").Trim();
            if (line.Length == 0) return;
            if (line.Length > 300) line = line.Substring(0, 300) + "…";
            lock (liveGate)
            {
                liveLines.Add(line);
                liveSeq++;
                if (liveLines.Count > 40) liveLines.RemoveAt(0);
            }
            Brain.Log("skydive", -1, "says: " + line);
            Dispatcher.UIThread.Post(delegate { NarrateAloud(line); });
        }

        private bool NarratesAloud => (InHoloCall || GlassOnHolocall || conversing) && Speaks && !quitting;

        private void NarrateAloud(string line)
        {
            if (!NarratesAloud) return;
            lock (liveGate)
            {
                narrationNext = line;
                if (narrating) return;
                narrating = true;
            }
            ThreadPool.QueueUserWorkItem(delegate { NarrationLoop(); });
        }

        private void NarrationLoop()
        {
            while (true)
            {
                string line;
                lock (liveGate)
                {
                    line = narrationNext;
                    narrationNext = null;
                    if (line == null) { narrating = false; return; }
                }
                ISpeaker speaker = Speaker;
                int ticket = speechGeneration;
                string spoken = Brain.Masked(Speakers.Words(Saved.VoiceProvider, line, Brain.Cued(line)));
                if (Speakers.FishCues(Saved.VoiceProvider)) spoken = Voice.Spoken(spoken, true);
                byte[] wav = null;
                try { if (Voice.Spoken(spoken, Speakers.FishCues(Saved.VoiceProvider)).Length > 0) wav = StyledSpeech(speaker, spoken); }
                catch (Exception error) { Brain.Log("skydive", -1, "couldn't say it aloud: " + error.Message); }
                if (wav == null) continue;
                double seconds = Voice.Seconds(wav);
                double left = Dispatcher.UIThread.Invoke(() => narratingUntil - Now);
                if (left > 0) Thread.Sleep((int)(left * 1000) + 120);
                bool played = Dispatcher.UIThread.Invoke(() =>
                {
                    if (!NarratesAloud || !Talk.Thinks || !SpeechCurrent(speaker, ticket)) return false;
                    narratingUntil = Now + seconds;
                    narrationCaption = line;
                    voice.Play(wav);
                    return true;
                });
                if (!played) { lock (liveGate) narrationNext = null; }
            }
        }
    }
}
