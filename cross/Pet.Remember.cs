using System;
using System.Collections.Generic;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        private double huskRememberedAt = -1000;
        private string ownLine, ownHeard;
        private double ownAt;

        internal void Spoke(string heard, string said)
        {
            if (string.IsNullOrWhiteSpace(said)) return;
            if (!string.IsNullOrEmpty(heard) && !heard.StartsWith("(", StringComparison.Ordinal) && heard != "startup" && heard != "pets you") return;
            ownLine = said.Trim();
            ownHeard = heard;
            ownAt = Now;
        }

        private void CatchUpOwnLine()
        {
            string line = ownLine;
            ownLine = null;
            if (line == null || Now - ownAt > 900 || Program.Smoke != null || Brain == null) return;
            List<ChatMessage> history = Brain.History;
            for (int i = history.Count - 1; i >= 0 && i >= history.Count - 16; i--)
                if (history[i].Role == "assistant" && (history[i].Content ?? "").Trim() == line) return;
            Brain.Remember(ownHeard == "(code/husk mode)" ? "(You said this on your own about their coding agent, not in reply to them.)" : "(You said this on your own a moment ago, not in reply to them.)", line);
        }

        private void RememberMoment(string[] set, string line)
        {
            string moment = Moment(set);
            if (moment == null || string.IsNullOrWhiteSpace(line) || Program.Smoke != null || Brain == null) return;
            int cut = moment.IndexOf(". ", StringComparison.Ordinal);
            if (cut > 0) moment = moment.Substring(0, cut + 1);
            Brain.Remember("(" + moment + " You said this about it, on your own.)", line);
        }

        private void RememberHusk(HuskAct act)
        {
            if (act == null || string.IsNullOrWhiteSpace(act.Line) || Program.Smoke != null || Brain == null) return;
            string what = HuskMoment(act.Kind, AgentName(act.Source));
            if (what == null) return;
            bool urgent = act.Kind == "approval" || act.Kind == "input" || act.Kind == "error" || act.Kind == "failure";
            if (!urgent && Now - huskRememberedAt < 45) return;
            huskRememberedAt = Now;
            Brain.Remember("(You noticed " + what + ", and you said this about it, on your own.)", act.Line);
        }

        private static string AgentName(string source)
        {
            switch (source)
            {
                case "claude": return "Claude Code";
                case "codex": return "Codex";
                case "opencode": return "OpenCode";
                case "ghost": return "Ghost";
                default: return HuskHook.Label(source);
            }
        }

        private static string HuskMoment(string kind, string agent)
        {
            switch (kind)
            {
                case "prompt": return "they gave " + agent + ", another AI, a job instead of you";
                case "done": return agent + " finished the job they gave it";
                case "failure": return agent + " hit a snag on their job";
                case "error": return agent + " hit an error";
                case "approval": return agent + " was waiting for their approval";
                case "input": return agent + " was waiting for their answer";
                case "hi": return "they opened a " + agent + " session";
                case "bye": return "they closed their " + agent + " session";
                case "compact": return agent + " squeezed its memory";
                case "interrupt": return "they stopped " + agent;
                default: return null;
            }
        }
    }
}
