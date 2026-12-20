using System;
using System.Collections.Generic;
using System.Net;

namespace CapriDesktop
{
    internal sealed class DecisionSight
    {
        internal const int MostHops = 2;
        private readonly object gate = new object();
        private readonly Brain main;
        private readonly HashSet<string> tried = new HashSet<string>();
        private Brain current;
        private int hops;
        private bool onMain, cancelled;
        internal Func<string, List<string>> Catalog = key => Brain.CloudModels(key);

        internal DecisionSight(Brain main, Brain decision)
        {
            this.main = main;
            current = decision ?? main;
            onMain = decision == null;
            if (decision?.Remote != null) tried.Add(decision.Remote.Model);
        }

        internal static DecisionSight For(Brain brain, bool game)
        {
            Brain main = brain.ForkVision();
            if (game && ComputerJobs.FastHands() && main.Remote != null && main.Remote.Claude && main.Remote.Model != Brain.Fastest) main.Remote = new Cloud(main.Remote.Key, Brain.Fastest);
            Func<Brain> decide = Brain.Decider;
            Brain picked = game && !ComputerJobs.GamesDecide() || decide == null ? null : decide();
            return new DecisionSight(main, picked);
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

        internal static string Name(Brain brain) { return brain.Remote == null ? brain.Model ?? "her brain" : Cloud.CompanyOf(brain.Remote.Kind) + " " + brain.Remote.Model; }

        private bool Next(Brain failed, BrainException error)
        {
            lock (gate)
            {
                if (cancelled) return false;
                if (failed != current) return true;
                if (onMain) return false;
                Cloud remote = failed.Remote;
                bool gone = error.Status == 404 || error.Status == 410;
                if (remote != null && gone) Brain.MarkGone(remote.Kind, remote.Model);
                bool hop = gone || error.Status >= 500 || Brain.Stalled(error) || remote != null && error.Message == Brain.Sightless(remote);
                if (remote != null && hop && hops < MostHops)
                {
                    string next = null;
                    try { next = Brain.DecisionModels(remote.Kind, Catalog(remote.Key)).Find(id => !tried.Contains(id)); }
                    catch (BrainException) { }
                    catch (WebException) { }
                    if (next != null)
                    {
                        hops++;
                        tried.Add(next);
                        current = new Brain { Remote = new Cloud(remote.Key, next), Model = next };
                        Brain.Log("decision", -1, Name(failed) + " wasn't answering (" + Brain.Redacted(error.Detail ?? error.Message) + "), used " + Name(current) + ".");
                        return true;
                    }
                }
                onMain = true;
                current = main;
                Brain.Log("decision", -1, Name(failed) + " couldn't decide (" + Brain.Redacted(error.Detail ?? error.Message) + "), used her main brain " + Name(main) + ".");
                return true;
            }
        }
    }
}
