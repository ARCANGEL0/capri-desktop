using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Avalonia;

namespace CapriDesktop
{
    // Her own mouse and keyboard for a whole job: one capri-input --session helper keeps a virtual pointer and keyboard
    // alive, so she glides, holds keys and buttons, and types like a person instead of starting a process per input.
    // Every input is stamped as hers, so the idle watcher can tell her hands from theirs.
    internal sealed class NativeHands : IDisposable
    {
        internal const int Hz = 120;
        private readonly Process helper;
        private readonly object gate = new object();
        private readonly HashSet<string> heldKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> heldButtons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Timer heartbeat;
        private bool closed;

        internal Rect Layout { get; }
        internal double X { get; private set; }
        internal double Y { get; private set; }
        internal bool Holding { get { lock (gate) return heldKeys.Count > 0 || heldButtons.Count > 0; } }

        private NativeHands(Process helper, Rect layout, Point at)
        {
            this.helper = helper;
            Layout = layout;
            X = at.X;
            Y = at.Y;
            heartbeat = new Timer(delegate { try { if (Holding) Send("ping"); } catch (Exception) { } }, null, 700, 700);
        }

        internal static Rect LayoutOf(IReadOnlyList<HyprlandOutput> outputs)
        {
            if (outputs == null || outputs.Count == 0) throw new InvalidOperationException("No monitors to drive.");
            double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
            foreach (HyprlandOutput output in outputs)
            {
                left = Math.Min(left, output.Logical.X); top = Math.Min(top, output.Logical.Y);
                right = Math.Max(right, output.Logical.Right); bottom = Math.Max(bottom, output.Logical.Bottom);
            }
            return new Rect(left, top, right - left, bottom - top);
        }

        internal static NativeHands Open(Rect layout, Point pointer, string helperPath = null)
        {
            string path = helperPath ?? ArchInput.Helper;
            if (!OperatingSystem.IsLinux() || !File.Exists(path)) throw new InvalidOperationException("Native hands need Capri's native/capri-input helper.");
            string[] arguments = { "--session", Number(layout.X), Number(layout.Y), Number(Math.Ceiling(layout.Width)), Number(Math.Ceiling(layout.Height)) };
            Process process = Process.Start(ComputerProcess.Start(path, arguments)) ?? throw new InvalidOperationException("Couldn't start native hands.");
            try
            {
                var first = process.StandardOutput.ReadLineAsync();
                string ready = first.Wait(TimeSpan.FromSeconds(3)) ? first.Result : null;
                if (ready != "READY") throw new InvalidOperationException("The compositor didn't give her a virtual mouse and keyboard.");
                process.StandardInput.Write("G\n");
                process.StandardInput.Flush();
                return new NativeHands(process, layout, pointer);
            }
            catch (Exception)
            {
                ComputerProcess.Stop(process);
                process.Dispose();
                throw;
            }
        }

        private static string Number(double value) { return value.ToString("0.###", CultureInfo.InvariantCulture); }

        private void Send(string line, byte[] payload = null)
        {
            lock (gate)
            {
                if (closed) throw new ObjectDisposedException(nameof(NativeHands));
                WaylandIdle.Own();
                helper.StandardInput.Write(line + "\n");
                if (payload != null) { helper.StandardInput.Flush(); helper.StandardInput.BaseStream.Write(payload); helper.StandardInput.BaseStream.Flush(); }
                helper.StandardInput.Flush();
                var reply = helper.StandardOutput.ReadLineAsync();
                if (!reply.Wait(TimeSpan.FromSeconds(payload != null ? 8 : 2))) { closed = true; ComputerProcess.Stop(helper); throw new TimeoutException("Her hands stopped answering."); }
                string answer = reply.Result;
                if (answer == "ERR forbidden") throw new UnauthorizedAccessException("That key combination is blocked: it can end the desktop session.");
                if (answer != "OK") throw new InvalidOperationException("Her hands refused: " + line.Split(' ')[0] + ".");
                WaylandIdle.Own();
            }
        }

        internal void MoveTo(double x, double y)
        {
            x = Math.Clamp(x, Layout.X, Layout.Right - 1);
            y = Math.Clamp(y, Layout.Y, Layout.Bottom - 1);
            Send(FormattableString.Invariant($"move {Math.Round(x)} {Math.Round(y)}"));
            X = x; Y = y;
        }

        // A person's path: a curved, eased glide that overshoots a little on long moves, at about Hz steps a second.
        internal void Glide(double x, double y, CancellationToken token, Action<double, double> guard = null)
        {
            double w = Math.Max(1, Layout.Width), h = Math.Max(1, Layout.Height);
            List<double[]> path = Chores.Path((X - Layout.X) / w, (Y - Layout.Y) / h, (x - Layout.X) / w, (y - Layout.Y) / h, Environment.TickCount);
            foreach (double[] point in path)
            {
                token.ThrowIfCancellationRequested();
                guard?.Invoke(X, Y);
                MoveTo(Layout.X + point[0] * w, Layout.Y + point[1] * h);
                Thread.Sleep(1000 / Hz);
            }
            MoveTo(x, y);
        }

        internal void Relative(double dx, double dy) { Send(FormattableString.Invariant($"rel {dx:0.##} {dy:0.##}")); }

        internal void Click(string button = "left") { Send("click " + Button(button)); }

        internal void Down(string button = "left") { button = Button(button); Send("down " + button); lock (gate) heldButtons.Add(button); }

        internal void Up(string button = "left") { button = Button(button); Send("up " + button); lock (gate) heldButtons.Remove(button); }

        internal void Wheel(int vertical, int horizontal = 0) { Send(FormattableString.Invariant($"wheel {vertical} {horizontal}")); }

        internal void KeyDown(string key) { Send("kdown " + Key(key)); lock (gate) heldKeys.Add(key); }

        internal void KeyUp(string key) { Send("kup " + Key(key)); lock (gate) heldKeys.Remove(key); }

        internal void Tap(string key) { Send("tap " + Key(key)); }

        internal void Chord(string chord)
        {
            if (string.IsNullOrWhiteSpace(chord) || chord.Contains(' ', StringComparison.Ordinal)) throw new ArgumentException("A chord is keys joined with +, like CTRL+SHIFT+T.");
            Send("chord " + chord);
        }

        internal void Type(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            if (bytes.Length > 8192) throw new ArgumentException("That's too much text to type at once.");
            Send("text " + bytes.Length, bytes);
        }

        internal void Release()
        {
            try { Send("release"); }
            finally { lock (gate) { heldKeys.Clear(); heldButtons.Clear(); } }
        }

        private static string Button(string button)
        {
            string name = (button ?? "left").Trim().ToLowerInvariant();
            if (name != "left" && name != "right" && name != "middle") throw new ArgumentException("Buttons are left, right or middle.");
            return name;
        }

        private static string Key(string key)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Contains(' ', StringComparison.Ordinal) || key.Contains('+', StringComparison.Ordinal)) throw new ArgumentException("One key name, like W or Shift_L.");
            return key.Trim();
        }

        public void Dispose()
        {
            heartbeat.Dispose();
            lock (gate)
            {
                if (closed) return;
                closed = true;
            }
            ComputerProcess.Stop(helper);
            helper.Dispose();
        }
    }
}
