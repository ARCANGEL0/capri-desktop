using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        private double nextInteractiveAt = -1;
        internal Func<List<Spot>, Spot> InteractiveChooser;
        internal Action<string> InteractiveSaid;

        internal void TickInteractive(double now)
        {
            if (!Saved.CapriInteractive || away || quitting || Asleep || !Drowsy || guiding || peeking || possession != null || lightning != null) return;
            if (nextInteractiveAt < 0) { nextInteractiveAt = now + 300 + random.NextDouble() * 420; return; }
            if (now < nextInteractiveAt) return;
            nextInteractiveAt = now + 900 + random.NextDouble() * 900;
            List<Spot> spots = InteractiveCandidates();
            if (spots.Count == 0) return;
            Spot spot = InteractivePick(spots);
            if (spot == null) return;
            GlitchOut(delegate { if (!quitting) PossessInteractiveNow(spot); }, true);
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

        internal bool PossessInteractiveNow(Spot pick = null)
        {
            if (!Saved.CapriInteractive) return false;
            List<Spot> spots = InteractiveCandidates();
            if (spots.Count == 0) return false;
            Spot spot = pick ?? InteractivePick(spots);
            if (spot == null || !spot.Seat) return false;
            PixelRect bounds = BoundsOf(spot);
            Ledge ledge = new Ledge { Window = spot.Window, Bounds = bounds, Left = bounds.X, Right = bounds.Right, Y = bounds.Y };
            int x = bounds.X + bounds.Width / 2;
            if (Perches.Covered(Windows(), ledge, x)) return false;
            Hop(ledge, x);
            InteractiveOverlay(spot, bounds, x);
            InteractiveTalk(spot);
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
            bool claude = husk != null && husk.Active("claude") || name.Contains("claude");
            bool codex = husk != null && husk.Active("codex") || name.Contains("codex");
            string[] lines;
            if (claude) lines = InteractiveClaudeLines;
            else if (codex) lines = InteractiveCodexLines;
            else if (name.Contains("chrome") || name.Contains("firefox") || name.Contains("edge") || name.Contains("safari") || name.Contains("browser") || name.Contains("chromium")) lines = InteractiveBrowserLines;
            else if (name.Contains("code") || name.Contains("terminal") || name.Contains("vim") || name.Contains("studio") || name.Contains("jetbrains")) lines = InteractiveCodeLines;
            else lines = InteractiveChatLines;
            string line = lines[random.Next(lines.Length)];
            if (InteractiveSaid != null) InteractiveSaid(line);
            Blurt(InteractiveHeard, line);
        }
    }
}
