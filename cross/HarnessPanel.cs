using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace CapriDesktop
{
    // A small panel beside her with the agent's last answer. Only one is open at a time, and it closes
    // itself after 24 seconds.
    internal sealed class HarnessPanel : PassiveWindow
    {
        private static readonly Color Violet = Color.FromRgb(123, 61, 255);
        private static readonly Color Paper = Color.FromRgb(255, 244, 246);
        private static readonly Color Ink = Color.FromRgb(20, 16, 28);
        private static readonly Color Cyan = Color.FromRgb(53, 246, 255);
        private static HarnessPanel open;

        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(24) };

        private HarnessPanel(PixelRect room, double scale, string title, string body, PixelPoint at)
        {
            Look.Overlay(this, "Capri harness answer");
            Width = 680;
            Height = 280;
            CanResize = false;
            Focusable = false;
            StackPanel stack = new StackPanel { Orientation = Orientation.Vertical };
            stack.Children.Add(new TextBlock
            {
                Text = title + " · full answer",
                FontFamily = Look.Mono,
                FontSize = 13,
                Foreground = new SolidColorBrush(Cyan),
                Margin = new Thickness(0, 0, 0, 8)
            });
            stack.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Violet), Margin = new Thickness(0, 0, 0, 10) });
            stack.Children.Add(new ScrollViewer
            {
                Content = new TextBlock
                {
                    Text = body,
                    FontFamily = Look.Mono,
                    FontSize = 13,
                    Foreground = new SolidColorBrush(Paper),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 12, 0)
                },
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Height = 208
            });
            Content = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(238, Ink.R, Ink.G, Ink.B)),
                BorderBrush = new SolidColorBrush(Violet),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14),
                Child = stack
            };
            Place(room, scale, at);
            timer.Tick += delegate { Dismiss(); };
            Opened += delegate { Place(room, scale, at); timer.Start(); };
            Closed += delegate { if (open == this) open = null; timer.Stop(); };
        }

        internal static HarnessPanel Show(PixelRect room, double scale, string title, string body, PixelPoint at)
        {
            if (string.IsNullOrWhiteSpace(body)) return null;
            Dismiss();
            HarnessPanel panel = new HarnessPanel(room, scale, title, HuskHook.Cap(body, 6000), at);
            open = panel;
            panel.Show();
            return panel;
        }

        private void Place(PixelRect room, double scale, PixelPoint at)
        {
            double unit = scale > 0 && !double.IsNaN(scale) && !double.IsInfinity(scale) ? scale : 1;
            int wide = (int)Math.Round(Width * unit);
            int high = (int)Math.Round(Height * unit);
            int x = (int)Math.Round(at.X - wide / 2.0);
            int y = (int)Math.Round(at.Y - high - 28 * unit);
            if (room.Width > wide && room.Height > high)
            {
                x = Math.Max(room.X + 4, Math.Min(room.Right - wide - 4, x));
                y = Math.Max(room.Y + 4, Math.Min(room.Bottom - high - 4, y));
            }
            Position = new PixelPoint(x, y);
        }

        internal static void Dismiss()
        {
            HarnessPanel panel = open;
            open = null;
            if (panel == null) return;
            panel.timer.Stop();
            if (Dispatcher.UIThread.CheckAccess()) panel.Close();
            else Dispatcher.UIThread.Post(delegate { panel.Close(); });
        }
    }
}
