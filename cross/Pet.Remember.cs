namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        private double huskRememberedAt = -1000;

        private void RememberMoment(string[] set, string line)
        {
            string moment = Moment(set);
            if (moment == null || string.IsNullOrWhiteSpace(line) || Program.Smoke != null || Brain == null) return;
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
                default: return "their coding agent";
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
