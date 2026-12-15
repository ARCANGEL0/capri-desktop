using System;
using Avalonia;
using Avalonia.Platform;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        private int fxTicket;

        private double FxScale { get { return Desk.Scale > 0 ? Desk.Scale : 1; } }

        private void HideBody(int ticket) { if (ticket == fxTicket) body.IsVisible = false; }

        private void ShowBody(int ticket) { if (ticket == fxTicket) body.IsVisible = true; }

        private Action GlitchFx(Action then)
        {
            if (Program.Smoke != null) return then;
            bool[] fired = { false };
            Action wrapped = null;
            wrapped = delegate
            {
                fired[0] = true;
                fxTicket++;
                body.IsVisible = true;
                int before = Arrivals;
                then();
                if (Arriving && Arrivals == before) ArriveFx();
            };
            if (!IsVisible || body.Opacity <= 0) return wrapped;
            Screen screen = ScreenHere();
            if (screen == null) return wrapped;
            int ticket = ++fxTicket;
            body.IsVisible = true;
            PixelRect at = new PixelRect(anchor.X + Px(FrameX), anchor.Y + Px(FrameY), Math.Max(1, (int)Math.Ceiling(body.Bounds.Width * DesktopScaling)), Math.Max(1, (int)Math.Ceiling(body.Bounds.Height * DesktopScaling)));
            GlitchBurst.Out(screen.Bounds, FxScale, body, DesktopScaling, at, delegate { return fired[0] || outro == wrapped; }, delegate { HideBody(ticket); }, delegate { ShowBody(ticket); });
            return wrapped;
        }

        private void ArriveBack(bool sat)
        {
            if (ribbons.Waiting) ArriveAs(sat);
            else ArriveFx();
        }

        private void ArriveFx()
        {
            if (Program.Smoke != null || !IsVisible || body.Opacity <= 0) return;
            Screen screen = ScreenHere();
            if (screen == null) return;
            int ticket = ++fxTicket;
            body.IsVisible = true;
            int wide = Px(body.Size * 0.44);
            int top = anchor.Y + Px(body.Size * 0.1);
            int bottom = seat != null ? Hip.Y + Px(body.Size * 0.2) : Feet;
            PixelRect box = new PixelRect(Hip.X - wide / 2, top, Math.Max(1, wide), Math.Max(1, bottom - top));
            GlitchBurst.In(screen.Bounds, FxScale, box, delegate { HideBody(ticket); }, delegate { ShowBody(ticket); });
        }
    }
}
