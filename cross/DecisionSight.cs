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

        internal string See(byte[] jpeg, string system, string instruction, int limit) => run(b => b.See(jpeg, system, instruction, limit, true, preserveWhitespace: true, computerAction: true));

        // skydive v2 plans from text most of the time, so no picture = any brain works, even when vision is down
        internal string Ask(string system, string user, int limit) => run(b => b.Aside(system, user, limit, true));

        internal static readonly int[] Backoff = { 2000, 5000 };
        internal Action<int> Nap;

        // fix #4: one 429/503 used to kill the job. now wait it out a couple times (Retry-After if they send it), then fallback, then main
        string run(Func<Brain, string> call)
        {
            int tries = 0;
            while (true)
            {
                Brain looking = Current;
                try { return call(looking); }
                catch (BrainException error)
                {
                    // fix #4b: brain parks a 429 w/o Retry-After for 60s on its own, so only wait when the wait is short, else move on
                    double left = error.RetryAt == default(DateTime) ? -1 : (error.RetryAt - DateTime.UtcNow).TotalMilliseconds;
                    if (busy(error) && tries < Backoff.Length && !cancelled && left <= 12000)
                    {
                        int ms = left > 0 ? (int)left + 150 : Backoff[tries];
                        tries++;
                        Brain.Log("decision", -1, Name(looking) + " is busy (" + Brain.Redacted(error.Detail ?? error.Message) + "), waiting " + ms + " ms.");
                        sleep(ms);
                        continue;
                    }
                    tries = 0;
                    if (!Next(looking, error)) throw;
                }
            }
        }

        static bool busy(BrainException e) => e.Status == 429 || e.Status == 503 || e.Status == 529 || Brain.Stalled(e) && e.Message != Brain.Gone;

        void sleep(int ms)
        {
            if (Nap != null) { Nap(ms); return; }
            for (int waited = 0; waited < ms && !cancelled; waited += 100) System.Threading.Thread.Sleep(100);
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
