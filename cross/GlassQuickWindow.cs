using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using SkiaSharp;

namespace CapriDesktop
{
    internal sealed class GlassQuickWindow : Window
    {
        private readonly GlassQuickView view;
        private readonly GlassQuickSurface surface;
        private float zoom = 1;
        private string before;
        private int mouseDown = -1;
        private Point? hoverFrom;
        private bool through;

        internal GlassQuickWindow(GlassQuickView view)
        {
            this.view = view;
            Title = "Capri Quick Tools";
            SystemDecorations = SystemDecorations.None;
            CanResize = false;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.Transparent;
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
            WindowStartupLocation = WindowStartupLocation.Manual;
            Focusable = true;
            NativeSurface.Register(this, NativeSurfaceRole.Mainframe);
            surface = new GlassQuickSurface(view, () => zoom, Finished);
            Content = surface;
            view.Changed = delegate { Dispatcher.UIThread.Post(surface.Request); };
            view.Dismissed = Dismissed;
            surface.PointerMoved += Moved;
            surface.PointerExited += (s, e) => { hoverFrom = null; };
            surface.PointerPressed += Pressed;
            surface.PointerReleased += Released;
            surface.PointerWheelChanged += Wheel;
            KeyDown += Down;
        }

        internal void Kick() { surface.Request(); }

        internal void Present(PixelRect bounds, double scaling, string previous)
        {
            before = previous;
            double w = bounds.Width / scaling, h = bounds.Height / scaling;
            zoom = (float)Math.Min(1, Math.Min(w / GlassQuickView.Wide, h / GlassQuickView.High));
            view.Fit((float)(w / zoom), (float)(h / zoom));
            Width = w;
            Height = h;
            mouseDown = -1;
            hoverFrom = null;
            Through(false);
            Position = bounds.Position;
            Look.Position(this, bounds.Position);
            if (!IsVisible) Show();
            Activate();
            surface.Request();
        }

        internal void Cancel()
        {
            view.Abort();
            Finished();
        }

        private void Through(bool on)
        {
            if (through == on) return;
            if (HerCursor.ClicksThrough(this, on)) through = on;
        }

        private void Dismissed()
        {
            mouseDown = -1;
            Through(true);
            string address = before;
            before = null;
            HyprlandDesktop desktop = HyprlandDesktop.Current;
            if (desktop == null || string.IsNullOrEmpty(address)) return;
            string code = "local w=hl.get_window(" + System.Text.Json.JsonSerializer.Serialize(address) + "); if w then hl.dispatch(hl.dsp.focus({window=w})) end";
            Task.Run(async delegate
            {
                try
                {
                    using (CancellationTokenSource limit = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
                        await desktop.SurfaceRequest("/eval " + code, limit.Token).ConfigureAwait(false);
                }
                catch (Exception) { }
            });
        }

        private void Finished()
        {
            mouseDown = -1;
            if (view.State == GlassQuickState.Closed && IsVisible) Hide();
        }

        private System.Drawing.PointF At(PointerEventArgs e)
        {
            Point p = e.GetPosition(surface);
            return new System.Drawing.PointF((float)(p.X / zoom), (float)(p.Y / zoom));
        }

        private void Moved(object sender, PointerEventArgs e)
        {
            if (view.State != GlassQuickState.Open) return;
            Point p = e.GetPosition(surface);
            if (hoverFrom == null) { hoverFrom = p; return; }
            Point from = hoverFrom.Value;
            if (Math.Abs(p.X - from.X) + Math.Abs(p.Y - from.Y) < 3) return;
            int slot = view.HitSlot(At(e));
            if (slot >= 0 && slot != view.Sel) { view.Walk(slot, GlassClock.Now); surface.Request(); }
        }

        private void Pressed(object sender, PointerPressedEventArgs e)
        {
            if (view.State != GlassQuickState.Open) return;
            PointerPointProperties button = e.GetCurrentPoint(surface).Properties;
            if (button.IsRightButtonPressed)
            {
                mouseDown = -1;
                view.Close(GlassClock.Now);
                surface.Request();
                e.Handled = true;
                return;
            }
            if (!button.IsLeftButtonPressed) return;
            mouseDown = view.HitSlot(At(e));
            e.Handled = true;
        }

        private void Released(object sender, PointerReleasedEventArgs e)
        {
            if (view.State != GlassQuickState.Open || e.InitialPressMouseButton != MouseButton.Left) return;
            int slot = view.HitSlot(At(e)), down = mouseDown;
            mouseDown = -1;
            if (slot >= 0 && down == slot) view.Click(slot, GlassClock.Now);
            else if (slot < 0 && down < 0) view.Close(GlassClock.Now);
            surface.Request();
            e.Handled = true;
        }

        private void Wheel(object sender, PointerWheelEventArgs e)
        {
            e.Handled = true;
            if (view.State != GlassQuickState.Open || e.Delta.Y == 0) return;
            view.Scroll(e.Delta.Y > 0 ? -1 : 1);
            surface.Request();
        }

        private void Down(object sender, KeyEventArgs e)
        {
            if (view.State != GlassQuickState.Open) return;
            int vk = 0;
            if (e.Key >= Key.D1 && e.Key <= Key.D9) vk = 0x31 + (e.Key - Key.D1);
            else if (e.Key >= Key.NumPad1 && e.Key <= Key.NumPad9) vk = 0x61 + (e.Key - Key.NumPad1);
            else if (e.Key == Key.Escape) vk = 0x1B;
            else if (e.Key == Key.Up) vk = 0x26;
            else if (e.Key == Key.Down) vk = 0x28;
            else if (e.Key == Key.Enter) vk = 0x0D;
            if (vk == 0) return;
            view.Press(vk);
            surface.Request();
            e.Handled = true;
        }
    }

    internal sealed class GlassQuickSurface : Control
    {
        private readonly GlassQuickView scene;
        private readonly Func<float> zoom;
        private readonly Action finished;
        private SKPicture picture;
        private bool asked;
        private Cursor hand;
        private DispatcherTimer idle;

        internal GlassQuickSurface(GlassQuickView scene, Func<float> zoom, Action finished)
        {
            this.scene = scene;
            this.zoom = zoom;
            this.finished = finished;
            ClipToBounds = false;
        }

        internal void Request()
        {
            if (asked) return;
            asked = true;
            TopLevel top = TopLevel.GetTopLevel(this);
            if (top != null && top.IsVisible) top.RequestAnimationFrame(delegate { Frame(); });
            else Dispatcher.UIThread.Post(Frame, DispatcherPriority.Render);
        }

        private void Frame()
        {
            asked = false;
            if (idle != null) idle.Stop();
            Paint(GlassClock.Now);
            int wait = scene.Wait(GlassClock.Now);
            if (wait == 0) { Request(); return; }
            if (wait < 0) { finished(); return; }
            if (idle == null)
            {
                idle = new DispatcherTimer();
                idle.Tick += delegate { idle.Stop(); Request(); };
            }
            idle.Interval = TimeSpan.FromMilliseconds(wait);
            idle.Start();
        }

        private void Paint(double now)
        {
            float z = zoom();
            System.Drawing.SizeF size = scene.Size;
            TopLevel top = TopLevel.GetTopLevel(this);
            float device = z * (float)(top == null ? 1 : top.RenderScaling);
            using (SKPictureRecorder recorder = new SKPictureRecorder())
            {
                SKCanvas canvas = recorder.BeginRecording(new SKRect(0, 0, size.Width * z, size.Height * z));
                using (GlassSkia g = new GlassSkia(canvas, size.Width, size.Height, z, device))
                {
                    try { scene.Draw(g, now); }
                    catch (Exception error) { Brain.Log("glass", -1, error.GetType().Name + ": " + error.Message + " " + error.StackTrace); }
                }
                picture = recorder.EndRecording();
            }
            InvalidateVisual();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            Point p = e.GetPosition(this);
            float z = zoom();
            bool wantHand = scene.State == GlassQuickState.Open && scene.HitSlot(new System.Drawing.PointF((float)(p.X / z), (float)(p.Y / z))) >= 0;
            if (wantHand && hand == null) hand = new Cursor(StandardCursorType.Hand);
            Cursor = wantHand ? hand : null;
            base.OnPointerMoved(e);
        }

        public override void Render(DrawingContext context)
        {
            SKPicture shown = picture;
            if (shown == null) return;
            context.Custom(new QuickDraw(shown, new Rect(Bounds.Size)));
        }

        private sealed class QuickDraw : ICustomDrawOperation
        {
            private readonly SKPicture picture;

            internal QuickDraw(SKPicture picture, Rect bounds)
            {
                this.picture = picture;
                Bounds = bounds;
            }

            public Rect Bounds { get; }

            public void Dispose() { }

            public bool Equals(ICustomDrawOperation other) { return false; }

            public bool HitTest(Point p) { return true; }

            public void Render(ImmediateDrawingContext context)
            {
                ISkiaSharpApiLeaseFeature lease = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
                if (lease == null) return;
                using (ISkiaSharpApiLease l = lease.Lease())
                    l.SkCanvas.DrawPicture(picture);
            }
        }
    }
}
