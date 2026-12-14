using System;
using System.IO;
using SkiaSharp;
using Avalonia.Controls;
using Avalonia.Platform;

namespace CapriDesktop
{
    internal sealed partial class Pet
    {
        private MainframeGlass glassScene;
        private GlassHostWindow glassWindow;

        internal MainframeGlass Glass { get { return glassScene; } }
        private static readonly string[] GlassPages = { "home", "calls", "mods", "settings" };
        private static readonly string[] GlassSheets = { "resources", "spend", "security", "layers", "remote", "memory", "vault", "uninstall", "server", "thinking" };

        internal void OpenGlassFirst()
        {
            if (Program.Smoke != null) { OpenMainframe(); return; }
            try { OpenGlass(null); }
            catch (Exception error) { Brain.Log("glass", -1, error.GetType().Name + ": " + error.Message); OpenMainframe(); }
        }

        internal bool GlassPage(string page)
        {
            if (Program.Smoke != null) return false;
            string name = (page ?? "").Trim().ToLowerInvariant();
            if (name == "" || name == "main") name = "home";
            if (name == "plugins") name = "mods";
            if (name == "personality" || name == "memories") name = "brain";
            try
            {
                if (name == "points" || Array.IndexOf(GlassPages, name) >= 0) { OpenGlass(name); return true; }
                if (Array.IndexOf(GlassSheets, name) >= 0) { OpenGlass("home"); glassScene.OpenSheet(name); return true; }
                OpenGlass("settings");
                GlassSettings settings = glassScene.Tabs[MainframeGlass.Settings] as GlassSettings;
                if (settings != null) settings.OpenSection(name);
                glassScene.Redraw();
                return true;
            }
            catch (Exception error)
            {
                Brain.Log("glass", -1, error.GetType().Name + ": " + error.Message);
                return false;
            }
        }

        internal Window GlassFrame(string page) { return GlassPage(page) ? glassWindow : null; }

        internal void OpenGlass(string page)
        {
            if (glassScene == null)
            {
                Version v = typeof(Pet).Assembly.GetName().Version;
                glassScene = new MainframeGlass(this, v.Major + "." + v.Minor + "." + Math.Max(0, v.Build) + "V");
            }
            if (glassWindow == null) glassWindow = new GlassHostWindow(glassScene, GlassZoom());
            bool hidden = !glassWindow.IsVisible;
            if (hidden) glassScene.Boot();
            int tab = Array.IndexOf(GlassPages, page);
            if (page == "points") glassScene.ShowPoints();
            else if (tab >= 0) { glassScene.Back(); glassScene.Go(tab); }
            glassWindow.Show();
            if (glassWindow.WindowState == WindowState.Minimized) glassWindow.WindowState = WindowState.Normal;
            glassWindow.Activate();
            glassScene.Redraw();
        }

        internal void GlassShot()
        {
            if (glassScene == null) OpenGlass("points");
            for (int tab = 0; tab < 5; tab++)
            {
                glassScene.ShowPoints();
                glassScene.PointsTab(tab);
                for (int frame = 0; frame < 2; frame++) Shoot(Path.Combine(Path.GetTempPath(), "capri-glass-shot-" + tab + ".png"), GlassClock.Now + 5000);
            }
            Shoot(Path.Combine(Path.GetTempPath(), "capri-glass-shot.png"), GlassClock.Now + 5000);
            for (int tab = 0; tab < 4; tab++)
            {
                glassScene.Back();
                glassScene.Go(tab);
                double tabAt = GlassClock.Now + 5000; for (int frame = 0; frame < 2; frame++) Shoot(Path.Combine(Path.GetTempPath(), "capri-glass-tab-" + tab + ".png"), tabAt + frame * 8000);
            }
            glassScene.Back();
            glassScene.Boot();
            double start = GlassClock.Now + 10000;
            for (int ms = 0; ms <= 1200; ms += 100) Shoot(Path.Combine(Path.GetTempPath(), "capri-glass-boot-" + ms.ToString("0000") + ".png"), start + ms);
        }

        private void Shoot(string path, double now)
        {
            SKImageInfo info = new SKImageInfo((int)MainframeGlass.WindowWidth, (int)MainframeGlass.WindowHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (SKSurface surface = SKSurface.Create(info))
            {
                surface.Canvas.Clear(new SKColor(10, 12, 16));
                using (GlassSkia g = new GlassSkia(surface.Canvas, MainframeGlass.WindowWidth, MainframeGlass.WindowHeight, 1, 1))
                    ((IGlassScene)glassScene).Draw(g, now);
                using (SKImage image = surface.Snapshot())
                using (SKData png = image.Encode(SKEncodedImageFormat.Png, 100))
                using (FileStream file = File.Create(path))
                    png.SaveTo(file);
            }
        }

        private double GlassZoom()
        {
            Screen screen = Screens == null ? null : Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (screen == null) return 1;
            double tall = screen.WorkingArea.Height / screen.Scaling;
            return Math.Max(.6, Math.Min(1, (tall - 32) / MainframeGlass.WindowHeight));
        }
    }
}
