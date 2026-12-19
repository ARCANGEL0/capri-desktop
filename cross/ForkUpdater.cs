using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Json;
using System.Text;

namespace CapriDesktop
{
    // Capri for CyberArch updates from ARCANGEL0/capri-desktop, the cybershell-ai branch's cybershell-v* releases, never from
    // upstream. cyber_install.sh unpacks a release tarball into ~/.config/Capri/app and writes its tag to .release there; only
    // a Capri started from such a folder replaces itself. A source build just gets told what the newest release is.
    internal static class ForkUpdater
    {
        internal const string Repo = "ARCANGEL0/capri-desktop";
        internal const string Api = "https://api.github.com/repos/" + Repo + "/releases?per_page=30";
        internal const string Page = "https://github.com/" + Repo + "/releases/latest";
        internal const string PagePrefix = "https://github.com/" + Repo + "/releases/";
        internal const string Prefix = "cybershell-v";
        internal const string Marker = ".release";
        private const long Largest = 512L * 1024 * 1024;

        internal static readonly string TarballName = NameFor(RuntimeInformation.ProcessArchitecture);

        internal static string NameFor(Architecture cpu)
        {
            if (cpu == Architecture.X64) return "Capri-linux-x64.tar.gz";
            if (cpu == Architecture.Arm64) return "Capri-linux-arm64.tar.gz";
            return null;
        }

        // The folder she runs from when cyber_install.sh put her there, with the tag it installed. Null for anything else.
        internal static string InstalledTag(out string folder)
        {
            folder = null;
            try
            {
                string self = Limbs.SelfPath();
                if (string.IsNullOrEmpty(self)) return null;
                string dir = Path.GetDirectoryName(Path.GetFullPath(self));
                string marker = Path.Combine(dir, Marker);
                if (!File.Exists(marker)) return null;
                string tag = File.ReadAllText(marker).Trim();
                if (Pet.ReleaseVersion(tag) == null) return null;
                folder = dir;
                return tag;
            }
            catch (Exception) { return null; }
        }

        internal static Version Installed()
        {
            string folder;
            return Pet.ReleaseVersion(InstalledTag(out folder));
        }

        // The CyberArch version this build was made as, from cybershell-version at the repo root.
        internal static Version Built()
        {
            foreach (System.Reflection.AssemblyMetadataAttribute meta in typeof(ForkUpdater).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false))
                if (meta.Key == "CybershellVersion") return Pet.ReleaseVersion(meta.Value);
            return null;
        }

        internal static Version Current() { return Installed() ?? Built(); }

        // What she shows as her version: the CyberArch one, or the upstream build number if this build has none.
        internal static string Shown() { Version v = Current() ?? typeof(ForkUpdater).Assembly.GetName().Version; return v.ToString(3); }

        // The newest finished cybershell-v* release in GitHub's list, or null when there isn't one.
        internal static LinuxAppImageUpdater.ReleaseDocument Latest(string json)
        {
            LinuxAppImageUpdater.ReleaseDocument[] all = null;
            try { using (MemoryStream input = new MemoryStream(Encoding.UTF8.GetBytes(json ?? ""))) all = (LinuxAppImageUpdater.ReleaseDocument[])new DataContractJsonSerializer(typeof(LinuxAppImageUpdater.ReleaseDocument[])).ReadObject(input); }
            catch (Exception) { }
            if (all == null) return null;
            LinuxAppImageUpdater.ReleaseDocument best = null;
            Version bestVersion = null;
            foreach (LinuxAppImageUpdater.ReleaseDocument release in all)
            {
                if (release == null || release.Draft || release.Prerelease || release.Tag == null || !release.Tag.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                Version found = Pet.ReleaseVersion(release.Tag);
                if (found == null || (bestVersion != null && found <= bestVersion)) continue;
                best = release;
                bestVersion = found;
            }
            return best;
        }

        internal static bool Official(string address)
        {
            Uri uri;
            return Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "github.com" && uri.IsDefaultPort
                && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && uri.Query.Length == 0
                && uri.AbsolutePath.StartsWith("/" + Repo + "/releases/download/" + Prefix, StringComparison.Ordinal)
                && !uri.AbsolutePath.Contains("/../", StringComparison.Ordinal);
        }

        // Downloads and checks the newer tarball into her data folder. Null when there's nothing newer or she wasn't installed
        // by cyber_install.sh.
        internal static LinuxUpdateReady Prepare(string json, string dataFolder)
        {
            string folder, name = TarballName;
            string tag = InstalledTag(out folder);
            if (tag == null || name == null) return null;
            string directory = Path.Combine(dataFolder, "updates");
            LinuxAppImageUpdater.ReleaseDocument release = Latest(json);
            string version = release == null ? null : Pet.Newer(release.Tag, Pet.ReleaseVersion(tag));
            if (version == null) { Tidy(directory, null); return null; }
            LinuxAppImageUpdater.ReleaseFile app = LinuxAppImageUpdater.Find(release.Assets, name), sums = LinuxAppImageUpdater.Find(release.Assets, LinuxAppImageUpdater.SumsName);
            if (app == null) throw new AppImageUpdateException("Capri " + version + " has no build for this computer's CPU.");
            if (sums == null) throw new AppImageUpdateException("Capri " + version + " has no checksum list, so I won't install it.");
            if (app.Size <= 0 || app.Size > Largest) throw new AppImageUpdateException("The download's size looks wrong, so I won't install it.");
            const string outside = "The download isn't on the CyberArch fork's releases, so I won't install it.";
            if (!Official(app.Url) || !Official(sums.Url)) throw new AppImageUpdateException(outside);
            string list;
            using (MemoryStream memory = new MemoryStream())
            {
                LinuxAppImageUpdater.Fetch(sums.Url, memory, 1024 * 1024, -1, Official, outside);
                list = Encoding.UTF8.GetString(memory.ToArray());
            }
            string hash = LinuxAppImageUpdater.Checksum(list, name, "the download");
            Directory.CreateDirectory(directory);
            string destination = Path.Combine(directory, "Capri-" + version + ".tar.gz");
            Tidy(directory, destination);
            LinuxUpdateReady ready = new LinuxUpdateReady { Version = version, Path = destination, AppImage = folder, Hash = hash, Size = app.Size, Tag = release.Tag };
            if (File.Exists(destination))
            {
                if (LinuxAppImageUpdater.Matches(destination, app.Size, hash)) return ready;
                File.Delete(destination);
            }
            string partial = destination + ".partial";
            try
            {
                using (FileStream target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    LinuxAppImageUpdater.Fetch(app.Url, target, app.Size, app.Size, Official, outside);
                    target.Flush(true);
                }
                if (!LinuxAppImageUpdater.Matches(partial, app.Size, hash)) throw new AppImageUpdateException("The download didn't match its checksum, so I won't install it.");
                File.Move(partial, destination, true);
                return ready;
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
        }

        private static void Tidy(string directory, string keep)
        {
            if (!Directory.Exists(directory)) return;
            foreach (string file in Directory.GetFiles(directory, "Capri-*.tar.gz*"))
                if (!string.Equals(file, keep, StringComparison.Ordinal))
                    try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // Unpacks the checked tarball beside her folder while she's still running, so a full disk or a folder she can't write
        // is said out loud. Then a small sh script waits for her to close, swaps the folders, and starts the new one.
        internal static Process Install(LinuxUpdateReady update, int parent, string log)
        {
            if (update == null || parent <= 0 || !File.Exists(update.Path)) throw new AppImageUpdateException("The download is gone. Check for updates again.");
            if (!LinuxAppImageUpdater.Matches(update.Path, update.Size, update.Hash)) throw new AppImageUpdateException("The download didn't match its checksum, so I won't install it. Check for updates again.");
            string app = update.AppImage;
            if (app == null || !Directory.Exists(app)) throw new AppImageUpdateException("The folder I run from isn't there any more.");
            string next = app.TrimEnd('/') + ".capri-new";
            LinuxAppImageUpdater.Drop(next);
            try
            {
                Directory.CreateDirectory(next);
                ProcessStartInfo unpack = new ProcessStartInfo("tar") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                foreach (string part in new[] { "-xzf", update.Path, "-C", next, "--strip-components=1", "--no-same-owner" }) unpack.ArgumentList.Add(part);
                using (Process tar = Process.Start(unpack))
                {
                    if (tar == null) throw new IOException("tar didn't start");
                    tar.StandardError.ReadToEnd();
                    if (!tar.WaitForExit(120000) || tar.ExitCode != 0) throw new IOException("tar failed");
                }
                if (!File.Exists(Path.Combine(next, "Capri"))) throw new IOException("no Capri in the tarball");
                File.WriteAllText(Path.Combine(next, Marker), (update.Tag ?? Prefix + update.Version) + "\n");
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is System.ComponentModel.Win32Exception)
            {
                LinuxAppImageUpdater.Drop(next);
                if (LinuxAppImageUpdater.ReadOnlyError(error)) throw new AppImageUpdateException(Path.GetDirectoryName(app) + " is read-only for me, so I can't update there.", true);
                if (LinuxAppImageUpdater.FullError(error)) throw new AppImageUpdateException("The disk is full, so I couldn't unpack the update.");
                throw new AppImageUpdateException("I couldn't unpack the update next to my folder.");
            }
            ProcessStartInfo start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(app) };
            foreach (string part in new[] { "-c", Script, "capri-update", app, next, parent.ToString(System.Globalization.CultureInfo.InvariantCulture), log ?? "/dev/null", update.Version })
                start.ArgumentList.Add(part);
            Process helper = null;
            try { helper = Process.Start(start); }
            catch (Exception) { }
            if (helper == null) { LinuxAppImageUpdater.Drop(next); throw new AppImageUpdateException("The update helper didn't start, so nothing changed."); }
            return helper;
        }

        // $1 her folder, $2 the unpacked new folder beside it, $3 her process id, $4 the log, $5 the new version. Same wording
        // as the AppImage script, so RolledBack still finds a version that didn't take.
        internal const string Script = @"app=$1
next=$2
parent=$3
log=$4
version=$5
backup=""$app.capri-backup.$$""
note() { printf '%s %s\n' ""$(date '+%Y-%m-%d %H:%M:%S')"" ""$*"" >>""$log"" 2>/dev/null || :; }
launch() { nohup ""$1/Capri"" >/dev/null 2>&1 & child=$!; }
waited=0
while kill -0 ""$parent"" 2>/dev/null; do
    waited=$((waited + 1))
    if [ ""$waited"" -gt 600 ]; then
        rm -rf -- ""$next""
        note ""Capri was still open after 2 minutes, so nothing changed.""
        exit 1
    fi
    sleep 0.2 2>/dev/null || sleep 1
done
if ! mv -f -- ""$app"" ""$backup""; then
    rm -rf -- ""$next""
    note ""Couldn't move $app aside, so nothing changed.""
    launch ""$app""
    exit 1
fi
if ! mv -f -- ""$next"" ""$app""; then
    mv -f -- ""$backup"" ""$app""
    rm -rf -- ""$next""
    note ""Capri $version didn't take: it couldn't be put in place, so the old one is back.""
    launch ""$app""
    exit 1
fi
launch ""$app""
sleep 4
if kill -0 ""$child"" 2>/dev/null; then
    rm -rf -- ""$backup""
    note ""Updated $app to Capri $version.""
    exit 0
fi
rm -rf -- ""$app.capri-failed""
mv -f -- ""$app"" ""$app.capri-failed"" 2>/dev/null
if mv -f -- ""$backup"" ""$app""; then
    rm -rf -- ""$app.capri-failed""
    note ""Capri $version didn't take: it closed within 4 seconds, so the old one is back.""
else
    note ""Capri $version closed within 4 seconds. The old one is at $backup.""
fi
launch ""$app""
exit 1
";
    }
}
