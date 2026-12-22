using System;
using Avalonia;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        private const double FollowUpPatience = 10, FollowUpSettle = 0.6;
        private bool conversing, followingUp;
        private int emptyFollowUps;
        private double conversationStarted, replyFinishedAt = -1, quietSince = -1, listenAt = -1;
        private LiveCallWindow liveCall;
        private bool teleporting, hiddenForCall;
        private double teleportAt;
        private PixelRect callArea;

        internal bool Conversing => conversing;
        internal bool InHoloCall => liveCall != null || teleporting || hiddenForCall;

        private void StartConversation(double listenIn = -1)
        {
            if (!conversing) conversationStarted = Now;
            conversing = true;
            replyFinishedAt = quietSince = -1;
            listenAt = listenIn < 0 ? -1 : Now + listenIn;
        }

        private void FollowUp()
        {
            replyFinishedAt = quietSince = listenAt = -1;
            followingUp = true;
            VoiceTurn();
        }

        internal void EndConversation()
        {
            if (!conversing && liveCall == null) return;
            conversing = followingUp = false;
            emptyFollowUps = 0;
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
                    else if (Now - quietSince >= 2) { if (liveCall != null && emptyFollowUps < 4) FollowUp(); else EndConversation(); }
                }
            }
            TickHoloCall();
        }

        private void TickHoloCall()
        {
            bool wanted = (conversing || Listening) && !away && !quitting;
            if (!wanted) { CloseHoloCall(); return; }
            if (liveCall == null)
            {
                if (!hiddenForCall)
                {
                    if (!teleporting)
                    {
                        teleporting = true;
                        teleportAt = Now;
                        callArea = Area;
                        if (IsVisible) Hide();
                        GlitchOut(() => { teleporting = false; hiddenForCall = true; });
                        return;
                    }
                    if (teleporting && Now - teleportAt < 2) return;
                    if (teleporting) { Halt(); teleporting = false; hiddenForCall = true; Hide(); }
                }
                if (!conversing) conversationStarted = Now;
                HoloCallCanvas.Load();
                liveCall = new LiveCallWindow();
                liveCall.Canvas.OpenedAt = Now;
                liveCall.Canvas.LoadIntro();
                liveCall.Canvas.HangUp += EndConversation;
                PixelRect area = callArea.Width > 0 ? callArea : Area;
                LiveCallWindow opening = liveCall;
                opening.Place(area, DesktopScaling);
                opening.Opened += (_, _) => { opening.Place(area, DesktopScaling); DispatcherTimer.RunOnce(() => opening.Place(area, DesktopScaling), TimeSpan.FromMilliseconds(150)); };
                opening.Show();
            }
            HoloCallView view = liveCall.Canvas.View;
            view.Listening = Listening;
            view.Level = HearingLive;
            view.Thinking = !Listening && Talk.Thinks && !Narrating;
            view.Speaking = !Listening && (Narrating || !Talk.Thinks && (Talk.Aloud || Talk.Reply != null && !Talk.Done));
            view.Caption = NarrationCaption;
            view.Mouth = Narrating ? -1 : Talk.MouthCell(Now);
            view.Elapsed = TimeSpan.FromSeconds(Math.Max(0, Now - conversationStarted));
            liveCall.Canvas.Advance(Now);
            if (IsVisible) Hide();
        }

        private void CloseHoloCall()
        {
            if (liveCall != null)
            {
                LiveCallWindow closing = liveCall;
                liveCall = null;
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
