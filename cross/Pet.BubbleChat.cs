using System;
using Avalonia;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        internal PixelRect HoloCallBox
        {
            get
            {
                if (holoCall == null) return default;
                PixelRect work = callArea.Width > 0 ? callArea : Area;
                return new PixelRect(work.X + (int)Math.Round(work.Width * 0.03), work.Y + (int)Math.Round(work.Height * 0.08),
                    (int)Math.Ceiling(HoloCallCanvas.Wide * DesktopScaling), (int)Math.Ceiling(HoloCallCanvas.Tall * DesktopScaling));
            }
        }
    }
}
