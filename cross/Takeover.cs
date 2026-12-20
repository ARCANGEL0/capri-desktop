using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace CapriDesktop
{
    internal sealed class Takeover : IDisposable
    {
        internal const int QuietMs = 120;
        internal const double OwnSeconds = 0.25;
        private readonly Process helper;
        private readonly Action tookOver;
        private int fired;

        private Takeover(Process helper, Action tookOver)
        {
            this.helper = helper;
            this.tookOver = tookOver;
        }

        internal bool Fired { get { return Volatile.Read(ref fired) == 1; } }

        internal static bool Wanted { get { return WaylandIdle.Wanted; } }

        internal static Takeover Watch(Action tookOver)
        {
            if (!Wanted || tookOver == null) return null;
            ProcessStartInfo start = new ProcessStartInfo(WaylandIdle.Helper) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            start.ArgumentList.Add(QuietMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Process process;
            try { process = Process.Start(start); }
            catch (Exception) { return null; }
            if (process == null) return null;
            Takeover watch = new Takeover(process, tookOver);
            process.StandardError.ReadToEndAsync();
            new Thread(watch.Listen) { IsBackground = true, Name = "Capri takeover" }.Start();
            return watch;
        }

        internal static bool Theirs(string line, double sinceOwn) { return line == "resumed" && sinceOwn > OwnSeconds; }

        private void Listen()
        {
            try
            {
                string line;
                bool ready = false;
                while ((line = helper.StandardOutput.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line == "ready") { ready = true; continue; }
                    if (!ready || !Theirs(line, WaylandIdle.SinceOwn())) continue;
                    if (Interlocked.Exchange(ref fired, 1) == 0) tookOver();
                    return;
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        public void Dispose()
        {
            try { if (!helper.HasExited) helper.Kill(); }
            catch (Exception) { }
            helper.Dispose();
        }
    }
}
