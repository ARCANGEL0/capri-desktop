using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

namespace CapriDesktop
{
    // Her fast eyes: one long-lived capri-eyes helper keeps a screen-copy session per monitor, so a frame is a buffer
    // copy instead of a grim process. Anything odd (no helper, a rotated output, an error) falls back to grim.
    internal static class NativeEyes
    {
        private static readonly object gate = new object();
        private static Process helper;
        private static bool broken;

        internal static string Helper { get { return Path.Combine(AppContext.BaseDirectory, "native", "capri-eyes"); } }
        internal static bool Available { get { return OperatingSystem.IsLinux() && !broken && File.Exists(Helper); } }

        private static Process Running()
        {
            if (helper != null && !helper.HasExited) return helper;
            helper?.Dispose();
            helper = Process.Start(ComputerProcess.Start(Helper, Array.Empty<string>()));
            if (helper == null) { broken = true; throw new InvalidOperationException("capri-eyes didn't start."); }
            var ready = helper.StandardOutput.ReadLineAsync();
            if (!ready.Wait(TimeSpan.FromSeconds(3)) || ready.Result != "READY") { broken = true; Stop(); throw new InvalidOperationException("The compositor has no screen-copy for her."); }
            return helper;
        }

        // A frame of one output, in that output's buffer pixels, shrunk so its longest side fits within most.
        internal static SKBitmap Frame(string output, int x, int y, int width, int height, int most)
        {
            if (string.IsNullOrEmpty(output) || output.Contains(' ', StringComparison.Ordinal)) throw new ArgumentException("Bad output name.");
            lock (gate)
            {
                try
                {
                    Process process = Running();
                    process.StandardInput.Write(FormattableString.Invariant($"frame {output} {most} {x} {y} {width} {height}\n"));
                    process.StandardInput.Flush();
                    Stream stream = process.StandardOutput.BaseStream;
                    string head = ReadLine(stream);
                    string[] parts = head.Split(' ');
                    if (parts.Length != 3 || parts[0] != "FRAME") throw new InvalidOperationException("capri-eyes: " + head);
                    int w = int.Parse(parts[1]), h = int.Parse(parts[2]);
                    if (w < 1 || h < 1 || w > 8192 || h > 8192) throw new InvalidOperationException("capri-eyes sent an odd frame size.");
                    SKBitmap bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
                    try
                    {
                        byte[] row = new byte[w * 4];
                        IntPtr pixels = bitmap.GetPixels();
                        for (int line = 0; line < h; line++)
                        {
                            ReadExact(stream, row);
                            Marshal.Copy(row, 0, pixels + line * bitmap.RowBytes, row.Length);
                        }
                        return bitmap;
                    }
                    catch (Exception) { bitmap.Dispose(); throw; }
                }
                catch (InvalidOperationException) { throw; }
                catch (Exception error)
                {
                    Stop();
                    throw new InvalidOperationException("capri-eyes stopped: " + error.Message, error);
                }
            }
        }

        // The stream is shared with the frame bytes, so the header is read byte by byte without a buffering reader.
        private static string ReadLine(Stream stream)
        {
            StringBuilder line = new StringBuilder();
            for (int i = 0; i < 128; i++)
            {
                int b = stream.ReadByte();
                if (b < 0) throw new EndOfStreamException("capri-eyes closed.");
                if (b == '\n') return line.ToString();
                line.Append((char)b);
            }
            throw new InvalidOperationException("capri-eyes sent an overlong header.");
        }

        private static void ReadExact(Stream stream, byte[] buffer)
        {
            for (int at = 0; at < buffer.Length;)
            {
                int n = stream.Read(buffer, at, buffer.Length - at);
                if (n <= 0) throw new EndOfStreamException("capri-eyes closed mid-frame.");
                at += n;
            }
        }

        internal static void Disable() { lock (gate) { broken = true; Stop(); } }

        internal static void Stop()
        {
            lock (gate)
            {
                if (helper == null) return;
                ComputerProcess.Stop(helper);
                helper.Dispose();
                helper = null;
            }
        }
    }
}
