using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Platform;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        private HarnessFx harnessFx;
        private string huskTicker = "";
        private double harnessLean;
        private double harnessLift;

        internal void TickHarness(double now)
        {
            if (Program.Smoke != null) return;
            if (Math.Abs(harnessLean) + Math.Abs(harnessLift) > 0.1)
            {
                body.Lean = harnessLean;
                body.Lift = harnessLift;
                harnessLean *= 0.78;
                harnessLift *= 0.78;
            }
            else if (body.Lean != 0 || body.Lift != 0)
            {
                body.Lean = 0;
                body.Lift = 0;
                harnessLean = 0;
                harnessLift = 0;
            }
            if (huskTicker.Length > 0 && now - huskMoodAt > 14)
            {
                huskTicker = "";
                if (harnessFx != null) harnessFx.Action("", Hip);
            }
        }

        internal IntPtr FindHuskWindow(string source, string cwd, string title)
        {
            if (Program.Smoke != null) return IntPtr.Zero;
            List<Spot> spots = Windows();
            string who = HuskWatch.Name(source).ToLowerInvariant();
            string leaf = HuskWatch.Leaf(cwd ?? "").ToLowerInvariant();
            Spot best = null;
            int bestScore = 0;
            foreach (Spot spot in spots)
            {
                string text = ((spot.Name ?? "") + " " + (spot.Class ?? "")).ToLowerInvariant();
                int score = 0;
                if (text.Contains(who)) score += 5;
                if (source != "claude" && text.Contains(source)) score += 4;
                if (leaf.Length > 0 && text.Contains(leaf)) score += 3;
                if (!string.IsNullOrWhiteSpace(title) && (spot.Name ?? "").IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0) score += 2;
                if (spot.Seat) score++;
                if (score > bestScore) { best = spot; bestScore = score; }
            }
            return best == null ? IntPtr.Zero : new IntPtr(best.Window);
        }

        // Called for each event Husk gets from a coding agent: she points at its window when it starts a tool,
        // takes the hit when one fails and celebrates when it stops.
        internal void HarnessReact(HuskAct act)
        {
            if (Program.Smoke != null || husk == null || husk.Mode == 0 || quitting) return;
            if (act.Point) HarnessPoint(act);
            if (!string.IsNullOrWhiteSpace(act.Ticker))
            {
                huskTicker = act.Ticker;
                HarnessFx fx = EnsureHarnessFx();
                if (fx != null) fx.Action(huskTicker, Head);
            }
            if (act.Impact) HarnessImpact(act);
            if (act.Celebrate) HarnessVictory(act);
        }

        private HarnessFx EnsureHarnessFx()
        {
            if (harnessFx != null) return harnessFx;
            PixelRect room = Room();
            if (room.Width <= 0 || room.Height <= 0) return null;
            harnessFx = HarnessFx.Start(room, Desk.Scale > 0 ? Desk.Scale : 1);
            return harnessFx;
        }

        private void HarnessPoint(HuskAct act)
        {
            if (act.Window == IntPtr.Zero) return;
            Spot spot = Find(act.Window.ToInt64());
            if (spot == null) return;
            PixelRect target = BoundsOf(spot);
            guide?.Stop();
            guide = null;
            guiding = false;
            guideStarting = true;
            guideQuiet = true;
            guideSpot = SpotNear(target);
            guideTarget = target;
            guideLabel = HuskWatch.Name(act.Source);
            guideLine = act.Question ?? "";
            nextRoamAt = Now + 120;
            nextSatelliteAt = Now + 120;
            Teleport(guideSpot);
        }

        private void HarnessImpact(HuskAct act)
        {
            PixelPoint at = Head;
            if (act.Window != IntPtr.Zero)
            {
                Spot spot = Find(act.Window.ToInt64());
                if (spot != null)
                {
                    PixelRect bounds = BoundsOf(spot);
                    at = new PixelPoint(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
                }
            }
            HarnessFx fx = EnsureHarnessFx();
            if (fx != null) fx.Impact(at, act.Detail);
            int direction = Math.Sign(Hip.X - at.X);
            if (direction == 0) direction = -1;
            harnessLean = direction * Px(20);
            harnessLift = Px(12);
            Play(seat == null ? glitch : perchGlitch);
            if (ambient != null)
            {
                ambient.Glyph(Head, "ERR");
                ambient.Ring(Head, Px(56));
            }
        }

        private void HarnessVictory(HuskAct act)
        {
            string title = HuskWatch.Name(act.Source);
            string answer = act.Summary ?? act.Reply ?? act.Line ?? "";
            bool elsewhere = away || (husk != null && husk.Elsewhere(act));
            if (elsewhere)
            {
                PixelRect room = Room();
                if (room.Width > 0 && room.Height > 0)
                    HarnessPanel.Show(room, Desk.Scale > 0 ? Desk.Scale : 1, title, answer, Head);
                return;
            }
            HarnessPanel.Dismiss();
            if (dragging || falling || hanging || outro != null) return;
            PixelRect area = WorkAt(Hip);
            PixelPoint centre = new PixelPoint(area.X + area.Width / 2, area.Bottom - (int)Math.Round(body.Size * 0.95 * DesktopScaling));
            Teleport(centre);
            HarnessFx fx = EnsureHarnessFx();
            if (fx != null) fx.Victory(new PixelPoint(centre.X, centre.Y - Px(body.Size * 0.5)), answer);
            Play(grin);
            if (ambient != null) ambient.Ring(Head, Px(96));
        }

        internal void DismissHarnessPanel()
        {
            HarnessPanel.Dismiss();
        }

        internal void StopHarness()
        {
            if (harnessFx != null) { harnessFx.Stop(); harnessFx = null; }
            HarnessPanel.Dismiss();
            huskTicker = "";
            harnessLean = 0;
            harnessLift = 0;
            body.Lean = 0;
            body.Lift = 0;
        }
    }
}
