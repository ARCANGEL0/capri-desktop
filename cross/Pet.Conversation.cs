using System;
using Avalonia;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        private const double FollowUpPatience = 10, FollowUpSettle = 0.6;
        private bool conversing, followingUp;
        private double conversationStarted, replyFinishedAt = -1, quietSince = -1, listenAt = -1;
        private HoloCallWindow holoCall;
        private bool teleporting, hiddenForCall;
        private double teleportAt;
        private PixelRect callArea;

        internal bool Conversing => conversing;
        internal bool InHoloCall => holoCall != null || teleporting || hiddenForCall;

        // A conversation starts with the wake word or TALK and lasts until a turn goes quiet or the call is
        // hung up. listenIn opens the first turn after a short delay, so the chime is over before she listens.
        private void StartConversation(double listenIn = -1)
        {
            if (!conversing) conversationStarted = Now;
            conversing = true;
            replyFinishedAt = quietSince = -1;
            listenAt = listenIn < 0 ? -1 : Now + listenIn;
        }

        // After her answer she listens again. If nobody speaks for FollowUpPatience seconds, the call hangs up.
        private void FollowUp()
        {
            replyFinishedAt = quietSince = listenAt = -1;
            followingUp = true;
            VoiceTurn();
        }

        internal void EndConversation()
        {
            if (!conversing && holoCall == null) return;
            conversing = followingUp = false;
            replyFinishedAt = quietSince = listenAt = -1;
            if (StopListening()) Talk.Dismiss();
            CloseHoloCall();
        }

        private void TickConversation()
        {
            if (Program.Smoke != null) return;
            if (conversing && (away || quitting || Hushed || teaching || Talk.Typing || Talk.Typer.Secret)) EndConversation();
            if (conversing && !Listening && listenAt >= 0)
            {
                if (Now >= listenAt) FollowUp();
            }
            else if (conversing && !Listening)
            {
                if (Talk.Thinks || Talk.Reply != null && !Talk.Finished) replyFinishedAt = quietSince = -1;
                else if (Talk.Done && Talk.Finished)
                {
                    if (replyFinishedAt < 0) replyFinishedAt = Now;
                    else if (Now - replyFinishedAt >= FollowUpSettle) FollowUp();
                }
                else if (Talk.Quiet)
                {
                    if (quietSince < 0) quietSince = Now;
                    else if (Now - quietSince >= 2) EndConversation();
                }
            }
            TickHoloCall();
        }

        // Opens, updates and closes the holocall card to match the conversation.
        private void TickHoloCall()
        {
            bool wanted = (conversing || Listening) && !away && !quitting;
            if (!wanted) { CloseHoloCall(); return; }
            if (holoCall == null)
            {
                if (!hiddenForCall)
                {
                    // She glitches out first and the call opens once she's gone, so there are never two of her on screen.
                    if (!teleporting && IsVisible)
                    {
                        teleporting = true;
                        teleportAt = Now;
                        callArea = Area;
                        GlitchOut(() => { teleporting = false; hiddenForCall = true; Hide(); });
                        return;
                    }
                    if (teleporting && Now - teleportAt < 2) return;
                    if (teleporting) { Halt(); teleporting = false; hiddenForCall = true; Hide(); }
                }
                if (!conversing) conversationStarted = Now;
                HoloCallCanvas.Load();
                holoCall = new HoloCallWindow();
                holoCall.Canvas.OpenedAt = Now;
                holoCall.Canvas.LoadIntro();
                holoCall.Canvas.HangUp += EndConversation;
                PixelRect area = callArea.Width > 0 ? callArea : Area;
                HoloCallWindow opening = holoCall;
                opening.Place(area, DesktopScaling);
                opening.Opened += (_, _) => { opening.Place(area, DesktopScaling); DispatcherTimer.RunOnce(() => opening.Place(area, DesktopScaling), TimeSpan.FromMilliseconds(150)); };
                opening.Show();
            }
            HoloCallView view = holoCall.Canvas.View;
            view.Listening = Listening;
            view.Level = HearingLive;
            view.Thinking = !Listening && Talk.Thinks;
            view.Speaking = !Listening && !Talk.Thinks && (Talk.Aloud || Talk.Reply != null && !Talk.Done);
            view.Caption = Listening || Talk.Thinks ? null : Talk.Reply == null ? null : Talk.Shown;
            view.Elapsed = TimeSpan.FromSeconds(Math.Max(0, Now - conversationStarted));
            holoCall.Canvas.Advance(Now);
        }

        // Closing the call brings her back: she glitches in where she was, unless she is hidden for another reason.
        private void CloseHoloCall()
        {
            if (holoCall != null)
            {
                HoloCallWindow closing = holoCall;
                holoCall = null;
                closing.Canvas.HangUp -= EndConversation;
                closing.Close();
            }
            if (teleporting) { Halt(); teleporting = false; }
            if (!hiddenForCall) return;
            hiddenForCall = false;
            if (away || quitting) return;
            if (!IsVisible) { Show(); Look.OnTopAgain(this); }
            walking = falling = hanging = false;
            seat = null;
            Arrive();
        }
    }
}
