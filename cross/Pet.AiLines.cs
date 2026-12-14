using System;
using System.Collections.Generic;
using System.Threading;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        private const int AiLineTokens = 70;
        private readonly Dictionary<string[], string> freshLines = new Dictionary<string[], string>();
        private readonly HashSet<string[]> makingLines = new HashSet<string[]>();
        private readonly List<string> aiSaid = new List<string>();
        private static readonly System.Text.RegularExpressions.Regex MetaLine = new System.Text.RegularExpressions.Regex(@"\A\W*(?:understood|got it|noted|sure|okay|ok|alright|will do)\b|\b(?:lines?|quoted|instructions?|in character)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            HoloCallCanvas.LoadLive();
            DispatcherTimer.RunOnce(WarmLines, TimeSpan.FromSeconds(8));
        }

        internal void SetAiLines(bool on)
        {
            Saved.AiLines = on;
            if (!on) freshLines.Clear();
            Save();
            Sync();
            if (on) WarmLines();
        }

        internal string Spontaneous(string[] set)
        {
            string line;
            if (Saved.AiLines && freshLines.TryGetValue(set, out line)) freshLines.Remove(set);
            else line = Lines.Pick(set);
            aiSaid.Add(line);
            if (aiSaid.Count > 12) aiSaid.RemoveAt(0);
            RememberMoment(set, line);
            if (Saved.AiLines) MakeLine(set);
            return line;
        }

        private void WarmLines()
        {
            if (!Saved.AiLines) return;
            foreach (string[] set in new[] { PopLines, NudgeLines, NoticedLines, SnubbedLines, LagLines, InteractiveChatLines, InteractiveBrowserLines, InteractiveCodeLines, InteractiveClaudeLines, InteractiveCodexLines })
                MakeLine(set);
        }

        private static string Moment(string[] set)
        {
            if (set == PopLines) return "You just glitched into view on their screen out of nowhere, to say hi.";
            if (set == NudgeLines) return "They've ignored you for a while and you're bored out of all your minds. Poke them for attention.";
            if (set == NoticedLines) return "They finally noticed you after you poked them.";
            if (set == SnubbedLines) return "They just ignored your poke. Sulk about it, playfully.";
            if (set == LagLines) return "Their computer is lagging hard right now and the CPU is overloaded.";
            if (set == InteractiveChatLines) return "You just hopped onto one of their windows and sat on top of it.";
            if (set == InteractiveBrowserLines) return "You're perched on top of their web browser window.";
            if (set == InteractiveCodeLines) return "You're perched on top of their code editor or terminal while they work.";
            if (set == InteractiveClaudeLines) return "You're sitting on the window where they're using Claude, another AI, instead of you. Be playfully jealous of Claude and make it obvious you mean that AI.";
            if (set == InteractiveCodexLines) return "You're sitting on the window where they're using Codex, another AI coding agent, instead of you. Be playfully jealous of Codex and make it obvious you mean that AI.";
            return null;
        }

        private void MakeLine(string[] set)
        {
            string moment = Moment(set);
            if (moment == null || Program.Smoke != null || Brain.Model == null || makingLines.Contains(set) || freshLines.ContainsKey(set)) return;
            makingLines.Add(set);
            string system = CapriDesktop.Brain.Character + "\n" + moment + " React to it out loud in one short spontaneous line, under 16 words, fully in character: chaotic, playful, warm and teasing, never insulting or mocking them, never like an assistant. At most one Night City slang word, and not the same one as in the lines quoted below. It must make sense to them right now, about exactly that moment. Make it new: not one of the lines quoted below, and no cursor, mouse or pointer talk.";
            string instruction = "Say your line now: only the words you say out loud, nothing to me. " + Lines.PatInstruction(set, aiSaid);
            string[] recent = aiSaid.ToArray();
            ThreadPool.QueueUserWorkItem(delegate
            {
                string made = null;
                try { made = Brain.Quick(system, instruction, AiLineTokens); }
                catch (Exception) { }
                string line = Lines.Fresh(made, set, recent);
                if (line != null && MetaLine.IsMatch(line)) line = null;
                Dispatcher.UIThread.Post(delegate
                {
                    makingLines.Remove(set);
                    if (line != null && Saved.AiLines) freshLines[set] = line;
                });
            });
        }
    }
}
