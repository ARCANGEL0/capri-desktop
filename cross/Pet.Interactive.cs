using System;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        internal static readonly string[] InteractiveSpans = { "Rarely", "Frequently", "Alive" };
        private static readonly double[][] InteractiveFirstDelays = { new[] { 1200.0, 1800.0 }, new[] { 90.0, 150.0 }, new[] { 15.0, 30.0 } };
        private static readonly double[][] InteractiveAgainDelays = { new[] { 3600.0, 3600.0 }, new[] { 300.0, 420.0 }, new[] { 45.0, 75.0 } };
        private static readonly double[] InteractiveMotionPaces = { 8, 1, 0.4 };
        private static readonly double[] InteractiveEffectPaces = { 4, 1, 0.6 };
        private static readonly string[] InteractiveActions = { "possess", "walk", "teleport", "point" };

        private double nextInteractiveAt = -1;
        private double nextLookAtAt = -1;
        private double nextPeekAt = -1;
        private bool peekLook;
        private int interactiveStep;
        private string interactiveActed;
        internal Func<List<Spot>, Spot> InteractiveChooser;
        internal Action<string> InteractiveSaid;
        internal Action<string> InteractiveActed;
        internal string LastInteractiveAction { get { return interactiveActed; } }

        private int InteractiveSpanIndex()
        {
            return Math.Max(0, Math.Min(InteractiveSpans.Length - 1, Saved.InteractiveSpan));
        }

        private double InteractiveDelay(double[][] steps, int span)
        {
            double[] step = steps[span];
            return step[0] + random.NextDouble() * step[1];
        }

        internal double MotionPace()
        {
            return Saved.CapriInteractive ? InteractiveMotionPaces[InteractiveSpanIndex()] : 1;
        }

        internal double EffectPace()
        {
            return Saved.CapriInteractive ? InteractiveEffectPaces[InteractiveSpanIndex()] : 1;
        }

        internal void TickInteractive(double now)
        {
            if (!Saved.CapriInteractive || away || quitting || Asleep || !Drowsy || guiding || peeking || possession != null || lightning != null) return;
            int span = InteractiveSpanIndex();
            if (Program.Smoke == null && span == 2) CheckLookAt(now);
            if (Program.Smoke == null) CheckPeek(now, span);
            if (nextInteractiveAt < 0) { nextInteractiveAt = now + InteractiveDelay(InteractiveFirstDelays, span); return; }
            if (now < nextInteractiveAt) return;
            nextInteractiveAt = now + InteractiveDelay(InteractiveAgainDelays, span);
            List<Spot> spots = InteractiveCandidates();
            if (spots.Count == 0) return;
            Spot spot = InteractivePick(spots);
            if (spot == null) return;
            string action = InteractiveActions[interactiveStep++ % InteractiveActions.Length];
            GlitchOut(delegate { if (!quitting) InteractiveDo(action, spot); }, true);
        }

        private void CheckPeek(double now, int span)
        {
            if (Saved.Watch || Saved.Lite || glancing || Hushed || !Talk.Quiet || Brain.Model == null) return;
            double[] low = { 900, 300, 120 }, high = { 1800, 600, 300 };
            if (nextPeekAt < 0) { nextPeekAt = now + low[span] + random.NextDouble() * (high[span] - low[span]); return; }
            if (now < nextPeekAt) return;
            nextPeekAt = now + low[span] + random.NextDouble() * (high[span] - low[span]);
            if (Unseeing() != null) return;
            peekLook = true;
            Glance(now);
        }

        private void CheckLookAt(double now)
        {
            if (nextLookAtAt < 0) { nextLookAtAt = now + 30 + random.NextDouble() * 45; return; }
            if (now < nextLookAtAt) return;
            nextLookAtAt = now + 45 + random.NextDouble() * 75;
            ShowAround(null, true);
        }

        private List<Spot> InteractiveCandidates()
        {
            return Windows().FindAll(s => s.Seat && s.Bounds.Width > Px(260) && s.Bounds.Height > Px(120));
        }

        private Spot InteractivePick(List<Spot> spots)
        {
            if (InteractiveChooser != null) return InteractiveChooser(spots);
            return spots.Count == 0 ? null : spots[random.Next(spots.Count)];
        }

        private void InteractiveDo(string action, Spot spot)
        {
            if (action == "possess") { PossessInteractiveNow(spot); return; }
            if (action == "walk") { if (!InteractiveWalk(spot)) return; }
            else if (action == "teleport") { if (!InteractiveTeleport(spot)) return; }
            else if (action == "point") { if (!InteractivePointFlash(spot)) return; }
            else return;
            InteractiveDone(action, spot);
        }

        private void InteractiveDone(string action, Spot spot)
        {
            interactiveActed = action;
            if (InteractiveActed != null) InteractiveActed(action);
            InteractiveTalk(spot);
        }

        private Ledge InteractiveLedge(Spot spot, out int x)
        {
            PixelRect bounds = BoundsOf(spot);
            x = bounds.X + bounds.Width / 2;
            return new Ledge { Window = spot.Window, Bounds = bounds, Left = bounds.X, Right = bounds.Right, Y = bounds.Y };
        }

        private bool InteractiveWalk(Spot spot)
        {
            int x;
            Ledge ledge = InteractiveLedge(spot, out x);
            if (Perches.Covered(Windows(), ledge, x)) return false;
            Hop(ledge, x);
            if (!Stroll()) Wander();
            return true;
        }

        private bool InteractiveTeleport(Spot spot)
        {
            Teleport(SpotNear(BoundsOf(spot)));
            return true;
        }

        private bool InteractivePointFlash(Spot spot)
        {
            PixelRect bounds = BoundsOf(spot);
            PixelPoint to = SpotNear(bounds);
            PixelPoint from = Head;
            AmbientFx effects = Program.Smoke == null ? EnsureAmbient() : null;
            if (effects != null)
            {
                effects.Zap(from, to);
                effects.Ring(to, Px(26));
                Play(grin);
            }
            if (Program.Smoke != null) { Teleport(to); return true; }
            Screen screen = Screens.ScreenFromPoint(to) ?? Screens.Primary ?? ScreenHere();
            if (screen == null) { Teleport(to); return true; }
            List<Spot> spots = Windows();
            int index = spots.FindIndex(w => w.Window == spot.Window);
            List<PixelRect> covers = CoversBefore(spots, Math.Max(0, index));
            double scale = Desk.Scale > 0 ? Desk.Scale : 1;
            lightning = LightningTrail.Start(screen.Bounds, scale, from, to, covers, delegate { if (!quitting) Teleport(to); }, delegate { lightning = null; });
            if (lightning == null) Teleport(to);
            return true;
        }

        internal bool PossessInteractiveNow(Spot pick = null)
        {
            if (!Saved.CapriInteractive) return false;
            List<Spot> spots = InteractiveCandidates();
            if (spots.Count == 0) return false;
            Spot spot = pick ?? InteractivePick(spots);
            if (spot == null || !spot.Seat) return false;
            int x;
            Ledge ledge = InteractiveLedge(spot, out x);
            if (Perches.Covered(Windows(), ledge, x)) return false;
            Hop(ledge, x);
            InteractiveOverlay(spot, BoundsOf(spot), x);
            InteractiveDone("possess", spot);
            return true;
        }

        private void InteractiveOverlay(Spot spot, PixelRect bounds, int x)
        {
            if (!Saved.PossessWindows || !(Desk is HyprlandDesk) || possession != null || lightning != null) return;
            Screen screen = Screens.ScreenFromPoint(new PixelPoint(bounds.X, bounds.Y)) ?? Screens.Primary ?? ScreenHere();
            if (screen == null) return;
            List<Spot> spots = Windows();
            int index = spots.FindIndex(w => w.Window == spot.Window);
            List<PixelRect> covers = CoversBefore(spots, Math.Max(0, index));
            double scale = Desk.Scale > 0 ? Desk.Scale : 1;
            double entry = Math.Max(0, Math.Min(x - bounds.X, bounds.Width));
            possession = Possession.Start(screen.Bounds, scale, bounds, covers, entry, delegate { return Desk.Pointer(); }, delegate { Dispatcher.UIThread.Post(delegate { possession = null; }); });
        }

        private void InteractiveTalk(Spot spot)
        {
            if (quitting || away || !Talk.Quiet) return;
            string name = ((spot.Name ?? "") + " " + (spot.Class ?? "")).ToLowerInvariant();
            bool shell = Regex.IsMatch(name, @"\b(kitty|alacritty|foot|wezterm|rio|ghostty|konsole|terminal|xterm)\b");
            bool claude = name.Contains("claude") || shell && husk != null && husk.Active("claude");
            bool codex = name.Contains("codex") || shell && husk != null && husk.Active("codex");
            string[] lines;
            if (claude) lines = InteractiveClaudeLines;
            else if (codex) lines = InteractiveCodexLines;
            else if (name.Contains("chrome") || name.Contains("firefox") || name.Contains("edge") || name.Contains("safari") || name.Contains("browser") || name.Contains("chromium")) lines = InteractiveBrowserLines;
            else if (name.Contains("code") || name.Contains("terminal") || name.Contains("vim") || name.Contains("studio") || name.Contains("jetbrains")) lines = InteractiveCodeLines;
            else lines = InteractiveChatLines;
            string line = Spontaneous(lines);
            if (InteractiveSaid != null) InteractiveSaid(line);
            Blurt(InteractiveHeard, line);
        }
    }
}
