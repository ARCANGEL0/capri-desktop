using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Platform;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        private AmbientFx ambient;
        private GuideFx guide;
        private bool guideStarting;
        private bool guiding;
        private bool guideQuiet;
        private bool peeking;
        private PixelPoint guideSpot;
        private PixelRect guideTarget;
        private string guideLabel = "";
        private string guideLine = "";
        private double nextRoamAt = -1;
        private double nextShardAt = -1;
        private double nextSatelliteAt = -1;
        private double nextZapAt = -1;
        private double guideUntil = -1;
        private double guideTapAt = -1;
        private double peekReturnAt = -1;

        // Runs every frame while she's out. Each check below keeps its own timer and decides whether it's time
        // for its effect or move. Capri span stretches or shortens those timers.
        internal void TickAutonomy(double now)
        {
            if (Program.Smoke != null || away || quitting) return;
            TickHarness(now);
            AmbientFx effects = EnsureAmbient();
            if (effects != null)
            {
                CheckShards(now, effects);
                CheckSatellite(now, effects);
                CheckMouseZap(now, effects);
            }
            CheckPeek(now);
            CheckGuide(now);
            CheckRoam(now);
            TickInteractive(now);
        }

        private AmbientFx EnsureAmbient()
        {
            if (ambient != null) return ambient;
            PixelRect room = Room();
            if (room.Width <= 0 || room.Height <= 0) return null;
            ambient = AmbientFx.Start(room, Desk.Scale > 0 ? Desk.Scale : 1);
            return ambient;
        }

        private PixelRect Room()
        {
            IReadOnlyList<Screen> screens = Screens.All;
            if (screens.Count == 0) return new PixelRect();
            int left = screens.Min(s => s.Bounds.X);
            int top = screens.Min(s => s.Bounds.Y);
            int right = screens.Max(s => s.Bounds.Right);
            int bottom = screens.Max(s => s.Bounds.Bottom);
            return new PixelRect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }

        private void CheckShards(double now, AmbientFx effects)
        {
            double pace = EffectPace();
            if (nextShardAt < 0) { nextShardAt = now + (3 + random.NextDouble() * 6) * pace; return; }
            if (now < nextShardAt || !Drowsy || Asleep) return;
            nextShardAt = now + (3 + random.NextDouble() * 6) * pace;
            PixelPoint at = Head;
            effects.Shard(new PixelPoint(at.X + random.Next(-Px(body.Size * 0.3), Px(body.Size * 0.3)), at.Y + random.Next(0, Px(body.Size * 0.2))));
        }

        private void CheckSatellite(double now, AmbientFx effects)
        {
            double pace = EffectPace();
            if (nextSatelliteAt < 0) { nextSatelliteAt = now + (90 + random.NextDouble() * 90) * pace; return; }
            if (now < nextSatelliteAt || !Drowsy || Asleep || guiding || peeking) return;
            nextSatelliteAt = now + (90 + random.NextDouble() * 90) * pace;
            PixelRect area = WorkAt(Hip);
            PixelPoint from = Head;
            int side = random.Next(2) == 0 ? -1 : 1;
            int x = side < 0 ? area.X + Px(90) : area.Right - Px(90);
            int y = area.Y + Px(60 + random.NextDouble() * 80);
            effects.Satellite(from, new PixelPoint(x, y), delegate { nextSatelliteAt = Now + (120 + random.NextDouble() * 120) * pace; });
            if (Drowsy) Play(grin);
        }

        private void CheckMouseZap(double now, AmbientFx effects)
        {
            double pace = EffectPace();
            if (nextZapAt < 0) { nextZapAt = now + (12 + random.NextDouble() * 20) * pace; return; }
            if (now < nextZapAt || !Drowsy || Asleep || guiding || peeking) return;
            nextZapAt = now + (18 + random.NextDouble() * 26) * pace;
            PixelPoint? mouse = MouseAt != null ? MouseAt() : Mouse();
            if (mouse == null) return;
            PixelPoint head = Head;
            int reach = Px(230);
            int dx = mouse.Value.X - head.X, dy = mouse.Value.Y - head.Y;
            if (dx * dx + dy * dy > reach * reach || random.NextDouble() > 0.35) return;
            effects.Zap(head, mouse.Value);
            effects.Ring(mouse.Value, Px(26));
            Play(grin);
            nextZapAt = now + 30 * pace;
        }

        private void CheckRoam(double now)
        {
            if (Saved.Wander <= 0 || !Drowsy || guiding || peeking || guideStarting) return;
            double pace = MotionPace();
            double wait = ((Saved.Wander >= 3 ? 25 : 45) + random.NextDouble() * (Saved.Wander >= 3 ? 45 : 75)) * pace;
            if (nextRoamAt < 0 && pace > 1) { nextRoamAt = now + wait; return; }
            if (now < nextRoamAt) return;
            nextRoamAt = now + wait;
            double pick = random.NextDouble();
            if (seat != null && !seat.Floor && pick < 0.55 && Stroll()) return;
            if (pick < 0.70) { PeekEdge(now); return; }
            if (Saved.PossessWindows && pick < 0.86 && Desk is HyprlandDesk && PossessRandom()) return;
            Wander();
        }

        private bool PossessRandom()
        {
            List<Spot> spots = Windows().FindAll(s => s.Seat && s.Bounds.Width > Px(260) && s.Bounds.Height > Px(120));
            if (spots.Count == 0) return false;
            Spot spot = spots[random.Next(spots.Count)];
            PixelRect bounds = BoundsOf(spot);
            Ledge ledge = new Ledge { Window = spot.Window, Bounds = bounds, Left = bounds.X, Right = bounds.Right, Y = bounds.Y };
            int x = bounds.X + bounds.Width / 2;
            if (Perches.Covered(Windows(), ledge, x)) return false;
            nextPossessAt = Now - 1;
            GlitchOut(delegate { Hop(ledge, x); }, true);
            return true;
        }

        private void PeekEdge(double now)
        {
            PixelRect area = WorkAt(Hip);
            int inset = Px(body.Size * 0.45);
            int floor = area.Bottom - Px(body.Size * 0.85);
            bool left = random.Next(2) == 0;
            PixelPoint hidden = new PixelPoint(left ? area.X - inset : area.Right + inset, floor);
            GlitchOut(delegate
            {
                if (quitting) return;
                seat = null;
                falling = false;
                hanging = false;
                walking = false;
                Move(hidden);
                body.Opacity = 0;
                Talk.Dismiss(false);
                peeking = true;
                peekReturnAt = Now + 6 + random.NextDouble() * 14;
            }, true);
        }

        private void CheckPeek(double now)
        {
            if (!peeking || now < peekReturnAt) return;
            peeking = false;
            peekReturnAt = -1;
            nextRoamAt = now + 20;
            GlitchOut(delegate
            {
                body.Opacity = 1;
                if (!Wander()) Play(idle);
            }, true);
        }

        internal string ShowAround(string topic, bool quiet = false)
        {
            if (Program.Smoke != null) return "Not while I'm being tested.";
            PixelRect target;
            string label;
            string line;
            if (!GuideTarget(topic, out target, out label, out line)) return "I can't find that right now.";
            if (away) ComeBack();
            StopMoves();
            EndWalk();
            guide?.Stop();
            guide = null;
            guiding = false;
            guideQuiet = quiet;
            guideStarting = true;
            guideSpot = SpotNear(target);
            guideTarget = target;
            guideLabel = label;
            guideLine = line;
            nextRoamAt = Now + 150;
            nextSatelliteAt = Now + 150;
            Teleport(guideSpot);
            return "On it. Let me show you.";
        }

        internal string RoamNow()
        {
            if (Program.Smoke != null) return "Not while I'm being tested.";
            if (Saved.Wander == 0) SetWander(2);
            if (!Wander())
                if (!Stroll()) return "There's nowhere to roam right now.";
            nextRoamAt = Now + 45 + random.NextDouble() * 45;
            return "Roaming.";
        }

        private bool GuideTarget(string topic, out PixelRect target, out string label, out string line)
        {
            target = new PixelRect();
            label = "CAPRI";
            line = "Here, look.";
            Screen screen = ScreenHere() ?? (Screens.All.Count > 0 ? Screens.All[0] : null);
            if (screen == null) return false;
            PixelRect area = WorkAt(new PixelPoint(screen.Bounds.X + screen.Bounds.Width / 2, screen.Bounds.Y + screen.Bounds.Height / 2));
            List<Spot> spots = Windows();
            if (topic == "icon")
            {
                target = new PixelRect(area.Right - Px(170), area.Y, Px(150), Px(34));
                label = "MY ICON";
                line = "That's my corner of the tray. I live there when you hide me.";
                return true;
            }
            if (topic == "desk")
            {
                target = new PixelRect(area.X + area.Width / 3, area.Bottom - Px(36), area.Width / 3, Px(28));
                label = "DESK";
                line = "This is my ledge. I sit here and watch you work.";
                return true;
            }
            if (topic == null || topic == "coding" || topic == "window")
            {
                string[] names = topic == null || topic == "coding"
                    ? new[] { "claude", "codex", "opencode", "agent" }
                    : new string[0];
                Spot found = spots.Find(s => names.Any(n => (s.Name ?? "").IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0 || (s.Class ?? "").IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0));
                if (found == null && topic == "window") found = spots.Find(s => s.Seat && s.Bounds.Width > Px(300));
                if (found == null && topic == null)
                {
                    target = new PixelRect(area.X + area.Width / 3, area.Bottom - Px(36), area.Width / 3, Px(28));
                    label = "DESK";
                    line = "This is my ledge. I sit here and watch you work.";
                    return true;
                }
                if (found == null) return false;
                target = BoundsOf(found);
                label = topic == "window" ? "WINDOW" : "CODING";
                line = topic == "window" ? "That window's mine to perch on. Watch." : "That's where your coding assistant is working. I keep an eye on it.";
                return true;
            }
            return false;
        }

        private PixelPoint SpotNear(PixelRect target)
        {
            PixelRect area = WorkAt(new PixelPoint(target.X + target.Width / 2, target.Y));
            int side = Px(150 * (Desk.Scale > 0 ? Desk.Scale : 1) + 30);
            int reach = Px(230 * (Desk.Scale > 0 ? Desk.Scale : 1) + 90);
            int roomLeft = target.X - area.X, roomRight = area.Right - target.Right;
            int x;
            if (Math.Max(roomLeft, roomRight) >= side + 40)
                x = roomRight >= roomLeft ? target.Right + reach : target.X - reach;
            else
                x = target.X + target.Width / 2 < area.X + area.Width / 2 ? area.Right - side : area.X + side;
            x = Math.Max(area.X + side, Math.Min(area.Right - side, x));
            int cy = Math.Max(area.Y, Math.Min(area.Bottom, target.Y + target.Height / 2));
            int y = cy > area.Y + area.Height * 0.6 ? area.Bottom - Px(body.Size * 0.05) : cy + Px(body.Size * 0.55) + Px(50);
            y = Math.Max(area.Y + Px(body.Size) + Px(40), Math.Min(area.Bottom, y));
            return new PixelPoint(x, y);
        }

        private void CheckGuide(double now)
        {
            if (guideStarting)
            {
                if (Leaving || Falling || away) return;
                guideStarting = false;
                BeginGuide();
                return;
            }
            if (!guiding || guide == null) return;
            if (now >= guideTapAt)
            {
                guideTapAt = now + 3 + random.NextDouble() * 4;
                guide.Tap();
                if (now < guideUntil) SetFacing(!FacingLeft);
            }
            if (now >= guideUntil) guide.Retract();
        }

        private void BeginGuide()
        {
            PixelRect room = Room();
            if (room.Width <= 0 || room.Height <= 0) { FinishGuide(); return; }
            guide = GuideFx.Start(room, Desk.Scale > 0 ? Desk.Scale : 1, Head, guideTarget, guideLabel, FinishGuide);
            if (guide == null) { FinishGuide(); return; }
            guide.Follow = delegate { return Head; };
            guiding = true;
            guideUntil = Now + 12;
            guideTapAt = Now + 2.5;
            Play(grin);
            if (!guideQuiet) Talk.Answer("(show you around)", guideLine);
            Sfx.Play(Cue.Click);
        }

        private void FinishGuide()
        {
            if (guide != null) { guide.Stop(); guide = null; }
            guiding = false;
            guideStarting = false;
            guideQuiet = false;
            nextRoamAt = Now + 30;
            if (!quitting && !away && !dragging && !falling) Play(seat != null ? perch : idle);
        }
    }
}
