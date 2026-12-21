using System;

namespace CapriDesktop
{
    internal sealed class DecisionSight
    {
        private readonly object gate = new object();
        private readonly Brain main, fallback;
        private Brain current;
        private bool onMain, cancelled;

        internal DecisionSight(Brain main, Brain decision, Brain fallback = null)
        {
            this.main = main;
            this.fallback = decision == null ? null : fallback;
            current = decision ?? main;
            onMain = decision == null;
        }

        internal static DecisionSight For(Brain brain, bool game)
        {
            Brain main = brain.ForkVision();
            if (game && ComputerJobs.FastHands() && main.Remote != null && main.Remote.Claude && main.Remote.Model != Brain.Fastest) main.Remote = new Cloud(main.Remote.Key, Brain.Fastest);
            if (game && !ComputerJobs.GamesDecide()) return new DecisionSight(main, null);
            Func<Brain> decide = Brain.Decider, behind = Brain.DecisionFallback;
            Brain picked = decide == null ? null : decide();
            return new DecisionSight(main, picked, picked == null || behind == null ? null : behind());
        }

        internal Brain Current { get { lock (gate) return current; } }
        internal bool OnMain { get { lock (gate) return onMain; } }

        internal string See(byte[] jpeg, string system, string instruction, int limit)
        {
            while (true)
            {
                Brain looking = Current;
                try { return looking.See(jpeg, system, instruction, limit, true, preserveWhitespace: true, computerAction: true); }
                catch (BrainException error) { if (!Next(looking, error)) throw; }
            }
        }

        internal void Cancel()
        {
            Brain looking;
            lock (gate) { cancelled = true; looking = current; }
            looking.Cancel();
        }

        internal static string Name(Brain brain) { return brain.Remote == null ? (brain.Server != null && brain.Local == null ? "LiteLLM/server " : "") + (brain.Model ?? "her brain") : Cloud.CompanyOf(brain.Remote.Kind) + " " + brain.Remote.Model; }

        private bool Next(Brain failed, BrainException error)
        {
            lock (gate)
            {
                if (cancelled) return false;
                if (failed != current) return true;
                if (onMain) return false;
                if (fallback != null && failed != fallback)
                {
                    current = fallback;
                    Brain.Log("decision", -1, Name(failed) + " couldn't decide (" + Brain.Redacted(error.Detail ?? error.Message) + "), used your fallback " + Name(fallback) + ".");
                    return true;
                }
                onMain = true;
                current = main;
                Brain.Log("decision", -1, Name(failed) + " couldn't decide (" + Brain.Redacted(error.Detail ?? error.Message) + "), used her main brain " + Name(main) + ".");
                return true;
            }
        }
    }
}
