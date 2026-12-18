using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace CapriDesktop
{
    internal static class ChatLauncher
    {
        private static Process app;
        private static string ags;
        private static bool watching;
        private static int failures;

        private static bool Failed => failures >= 3;
        private static ChatWindow native;

        internal static ChatWindow Native => native;
        internal static bool UsingAgs => app != null && !app.HasExited;

        internal static void Toggle(Pet pet)
        {
            if (native != null && native.IsVisible) { native.Hide(); return; }
            if (UsingAgs)
            {
                if (Ask("toggle")) return;
                try { app.Kill(true); } catch (Exception) { }
                app = null;
            }
            else if (!Failed && Program.Smoke == null && Ask("toggle")) return;
            if (!Failed && Program.Smoke == null && OperatingSystem.IsLinux() && Launch(pet)) return;
            OpenNative(pet);
        }

        internal static void OpenNative(Pet pet)
        {
            if (native == null) native = new ChatWindow(pet);
            native.Open();
        }

        private static bool Launch(Pet pet)
        {
            try
            {
                ags ??= FindAgs();
                if (ags == null) return false;
                string dir = Stage();
                if (dir == null) return false;
                string gjs = FindOnPath("gjs");
                if (gjs == null) return false;
                string packed = Path.Combine(dir, "capri-chat.sh"), bundle = Path.Combine(dir, "chat.js");
                foreach (string old in new[] { packed, bundle }) if (File.Exists(old)) File.Delete(old);
                ProcessStartInfo pack = new ProcessStartInfo(ags) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir };
                foreach (string part in new[] { "bundle", "--gtk", "3", Path.Combine(dir, "app.ts"), packed }) pack.ArgumentList.Add(part);
                using (Process packing = Process.Start(pack))
                {
                    if (packing == null) return false;
                    Task<string> said = packing.StandardError.ReadToEndAsync();
                    packing.StandardOutput.ReadToEndAsync();
                    if (!packing.WaitForExit(30000)) { try { packing.Kill(true); } catch (Exception) { } return false; }
                    if (packing.ExitCode != 0 || !File.Exists(packed)) { File.WriteAllText(Path.Combine(dir, "chat.log"), said.Result); return false; }
                }
                string script = File.ReadAllText(packed);
                int mark = script.IndexOf("<<EOF", StringComparison.Ordinal);
                int from = mark < 0 ? -1 : script.IndexOf('\n', mark);
                int to = from < 0 ? -1 : script.IndexOf("\nEOF", from, StringComparison.Ordinal);
                if (from < 0 || to < 0) return false;
                File.WriteAllBytes(bundle, Convert.FromBase64String(script.Substring(from + 1, to - from - 1).Replace("\n", "")));
                pet.StartCompanion(true);
                if (!pet.CompanionUp) return false;
                string socket = SocketPath();
                if (socket != null && File.Exists(socket)) File.Delete(socket);
                ProcessStartInfo start = new ProcessStartInfo(gjs) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir };
                foreach (string part in new[] { "-m", bundle }) start.ArgumentList.Add(part);
                start.Environment["LD_PRELOAD"] = "";
                start.Environment["CAPRI_PID"] = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
                start.Environment["CAPRI_CHAT_DIR"] = dir;
                start.Environment["CAPRI_CHAT_OPEN"] = "1";
                string ready = Path.Combine(dir, "ready");
                if (File.Exists(ready)) File.Delete(ready);
                start.Environment["CAPRI_CHAT_READY"] = ready;
                Process opened = Process.Start(start);
                if (opened == null) return false;
                app = opened;
                StreamWriter log = new StreamWriter(Path.Combine(dir, "chat.log"), false) { AutoFlush = true };
                DataReceivedEventHandler keep = (_, e) => { if (e.Data == null) return; lock (log) { try { log.WriteLine(e.Data); } catch (Exception) { } } };
                opened.OutputDataReceived += keep;
                opened.ErrorDataReceived += keep;
                opened.Exited += delegate { lock (log) { try { log.WriteLine("exited " + opened.ExitCode.ToString(CultureInfo.InvariantCulture)); log.Dispose(); } catch (Exception) { } } };
                opened.EnableRaisingEvents = true;
                opened.BeginOutputReadLine();
                opened.BeginErrorReadLine();
                if (!watching)
                {
                    watching = true;
                    AppDomain.CurrentDomain.ProcessExit += delegate { try { if (app != null && !app.HasExited) app.Kill(true); } catch (Exception) { } };
                }
                Task.Run(() => Watch(pet, opened, ready));
                return true;
            }
            catch (Exception) { return false; }
        }

        private static void Watch(Pet pet, Process opened, string ready)
        {
            Stopwatch waited = Stopwatch.StartNew();
            while (waited.Elapsed < TimeSpan.FromSeconds(40))
            {
                if (File.Exists(ready)) { failures = 0; return; }
                if (opened.HasExited) break;
                System.Threading.Thread.Sleep(100);
            }
            try { if (!opened.HasExited) opened.Kill(true); } catch (Exception) { }
            failures++;
            if (app == opened) app = null;
            Dispatcher.UIThread.Post(delegate { OpenNative(pet); });
        }

        private static string SocketPath()
        {
            string run = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            return string.IsNullOrEmpty(run) ? null : Path.Combine(run, "astal", "capri-chat.sock");
        }

        private static bool Ask(string what)
        {
            string path = SocketPath();
            if (path == null || !File.Exists(path)) return false;
            try
            {
                using Socket socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                socket.Connect(new UnixDomainSocketEndPoint(path));
                socket.Send(Encoding.UTF8.GetBytes(what));
                socket.Shutdown(SocketShutdown.Send);
                socket.ReceiveTimeout = 1000;
                socket.Receive(new byte[64]);
                return true;
            }
            catch (Exception) { return false; }
        }

        private static string FindOnPath(string name)
        {
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries))
            {
                string path = Path.Combine(dir, name);
                if (File.Exists(path)) return path;
            }
            return File.Exists("/usr/bin/" + name) ? "/usr/bin/" + name : null;
        }

        private static string FindAgs()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            List<string> places = new List<string> { Path.Combine(home, ".local", "bin", "ags") };
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries)) places.Add(Path.Combine(dir, "ags"));
            foreach (string path in places)
            {
                if (!File.Exists(path)) continue;
                Match version = Regex.Match(Output(path, "--version"), @"(\d+)\.\d+");
                if (version.Success && int.Parse(version.Groups[1].Value, CultureInfo.InvariantCulture) >= 2) return path;
            }
            return null;
        }

        private static string Output(string file, string arg)
        {
            try
            {
                ProcessStartInfo start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                start.ArgumentList.Add(arg);
                using Process run = Process.Start(start);
                if (run == null) return "";
                Task<string> output = run.StandardOutput.ReadToEndAsync();
                if (!run.WaitForExit(3000)) { try { run.Kill(true); } catch (Exception) { } return ""; }
                return output.Result;
            }
            catch (Exception) { return ""; }
        }

        private static string FirstDir(params string[] dirs)
        {
            foreach (string dir in dirs) if (Directory.Exists(dir)) return dir;
            return null;
        }

        private static string Stage()
        {
            string from = Path.Combine(AppContext.BaseDirectory, "chat");
            if (!File.Exists(Path.Combine(from, "app.ts"))) return null;
            string agsJs = FirstDir("/usr/share/ags/js");
            string astal = FirstDir("/usr/share/astal/gjs", "/usr/share/astal-io/gjs", "/usr/lib/astal/gjs");
            if (agsJs == null || astal == null) return null;
            string gnim = FirstDir(Path.Combine(agsJs, "node_modules", "gnim"), Path.Combine(astal, "node_modules", "gnim"));
            string cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
            if (string.IsNullOrEmpty(cache)) cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
            string to = Path.Combine(cache, "capri", "chat");
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
            string modules = Path.Combine(to, "node_modules");
            Directory.CreateDirectory(modules);
            Link(modules, "ags", agsJs);
            Link(modules, "astal", astal);
            if (gnim != null) Link(modules, "gnim", gnim);
            return to;
        }

        private static void Link(string dir, string name, string target)
        {
            string at = Path.Combine(dir, name);
            FileInfo link = new FileInfo(at);
            if (link.LinkTarget == target) return;
            if (link.LinkTarget != null) { if (Directory.Exists(at)) new DirectoryInfo(at).Delete(); else link.Delete(); }
            else if (Directory.Exists(at) || File.Exists(at)) return;
            Directory.CreateSymbolicLink(at, target);
        }
    }
}
