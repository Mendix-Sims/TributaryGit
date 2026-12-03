using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace TributaryGit.Models
{
    /// <summary>How this copy of TributaryGit was installed, which decides whether it can replace itself.</summary>
    public enum InstallKind
    {
        /// <summary>Installed by a package manager (.deb/.rpm), a development build, or a read-only folder.</summary>
        None,
        WindowsFolder,
        MacAppBundle,
        LinuxAppImage,
    }

    /// <summary>
    ///     In-app updates from the GitHub releases of Mendix-Sims/TributaryGit-releases. The download is verified against the
    ///     release's SHA256SUMS before anything is replaced, and every step can be rolled back.
    /// </summary>
    public static class SelfUpdater
    {
        /// <summary>Public, releases-only repository (the source repository is private).</summary>
        public const string Repository = "Mendix-Sims/TributaryGit-releases";
        public const string LatestReleaseApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
        public const string ReleasesPage = "https://github.com/" + Repository + "/releases/latest";
        public const string DownloadUrlPrefix = "https://github.com/" + Repository + "/releases/download/";
        public const string AfterUpdateArg = "--after-update";

        private const string OldSuffix = ".tributarygit-old";

        public static HttpClient CreateClient(TimeSpan timeout)
        {
            var client = new HttpClient { Timeout = timeout };
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"TributaryGit/{version?.ToString(2) ?? "0.0"}");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        // ---------------------------------------------------------------- what can be updated

        public static InstallKind DetectInstallKind()
        {
            try
            {
                var dir = AppContext.BaseDirectory;
                if (OperatingSystem.IsWindows())
                {
                    // Native release builds have no managed TributaryGit.dll; development builds do and are left alone.
                    if (File.Exists(Path.Combine(dir, "TributaryGit.exe")) && !File.Exists(Path.Combine(dir, "TributaryGit.dll")) && IsWritable(dir))
                        return InstallKind.WindowsFolder;
                }
                else if (OperatingSystem.IsMacOS())
                {
                    var bundle = GetMacBundlePath();
                    if (bundle != null && IsWritable(Path.GetDirectoryName(bundle)))
                        return InstallKind.MacAppBundle;
                }
                else if (OperatingSystem.IsLinux())
                {
                    var appImage = Environment.GetEnvironmentVariable("APPIMAGE");
                    if (!string.IsNullOrEmpty(appImage) && File.Exists(appImage) && IsWritable(Path.GetDirectoryName(appImage)))
                        return InstallKind.LinuxAppImage;
                }
            }
            catch
            {
                // treat as not updatable
            }

            return InstallKind.None;
        }

        /// <summary>The release file this installation needs, e.g. "tributarygit_2026.28.win-x64.zip".</summary>
        public static string ExpectedAssetName(string version, InstallKind kind, Architecture arch)
        {
            var arm = arch == Architecture.Arm64;
            return kind switch
            {
                InstallKind.WindowsFolder => $"tributarygit_{version}.win-{(arm ? "arm64" : "x64")}.zip",
                InstallKind.MacAppBundle => $"tributarygit_{version}.osx-{(arm ? "arm64" : "x64")}.zip",
                InstallKind.LinuxAppImage => $"tributarygit-{version}.linux.{(arm ? "arm64" : "amd64")}.AppImage",
                _ => null,
            };
        }

        public static ReleaseAsset FindAsset(Version release, InstallKind kind, Architecture arch)
        {
            if (release?.TagName == null || release.Assets == null || kind == InstallKind.None)
                return null;

            var name = ExpectedAssetName(release.TagName.TrimStart('v'), kind, arch);
            return release.Assets.FirstOrDefault(a => a.Name == name && IsTrustedUrl(a.DownloadUrl));
        }

        public static bool CanInstall(Version release) =>
            FindAsset(release, DetectInstallKind(), RuntimeInformation.ProcessArchitecture) != null
            && FindChecksums(release) != null;

        public static ReleaseAsset FindChecksums(Version release) =>
            release?.Assets?.FirstOrDefault(a => a.Name == "SHA256SUMS" && IsTrustedUrl(a.DownloadUrl));

        /// <summary>Only files attached to this repository's releases are downloaded.</summary>
        public static bool IsTrustedUrl(string url) =>
            !string.IsNullOrEmpty(url)
            && url.StartsWith(DownloadUrlPrefix, StringComparison.Ordinal)
            && !url.Contains("..", StringComparison.Ordinal);

        /// <summary>Reads the hash of <paramref name="fileName"/> from `sha256sum` output ("hash  name" or "hash *name").</summary>
        public static string ParseChecksum(string sums, string fileName)
        {
            if (string.IsNullOrEmpty(sums) || string.IsNullOrEmpty(fileName))
                return null;

            foreach (var raw in sums.Split('\n'))
            {
                var line = raw.Trim();
                var space = line.IndexOf(' ');
                if (space != 64)
                    continue;

                var hash = line[..space];
                var name = line[(space + 1)..].TrimStart(' ', '*');
                if (name == fileName && hash.All(Uri.IsHexDigit))
                    return hash.ToLowerInvariant();
            }

            return null;
        }

        // ---------------------------------------------------------------- download + install

        /// <summary>
        ///     Downloads, verifies and installs <paramref name="release"/>. Returns the path to start afterwards
        ///     (executable, AppImage or .app bundle). Throws with a readable message on any failure; the installed
        ///     copy is left as it was.
        /// </summary>
        public static async Task<string> InstallAsync(Version release, IProgress<string> progress, CancellationToken token)
        {
            var kind = DetectInstallKind();
            var asset = FindAsset(release, kind, RuntimeInformation.ProcessArchitecture)
                ?? throw new InvalidOperationException("This installation can't update itself. Download the new version from the releases page.");
            var sums = FindChecksums(release)
                ?? throw new InvalidOperationException("The release has no SHA256SUMS file, so the download can't be verified.");

            var work = Path.Combine(Path.GetTempPath(), $"tributarygit-update-{Guid.NewGuid():N}");
            Directory.CreateDirectory(work);
            try
            {
                using var client = CreateClient(TimeSpan.FromMinutes(10));

                progress?.Report("Checking the release ...");
                var expected = ParseChecksum(await client.GetStringAsync(sums.DownloadUrl, token).ConfigureAwait(false), asset.Name)
                    ?? throw new InvalidOperationException($"SHA256SUMS has no entry for {asset.Name}.");

                var file = Path.Combine(work, asset.Name);
                await DownloadAsync(client, asset, file, progress, token).ConfigureAwait(false);

                progress?.Report("Verifying the download ...");
                string actual;
                await using (var stream = File.OpenRead(file))
                    actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
                if (actual != expected)
                    throw new InvalidOperationException("The downloaded file does not match the release checksum. Nothing was changed.");

                token.ThrowIfCancellationRequested();
                progress?.Report("Installing ...");
                return kind switch
                {
                    InstallKind.WindowsFolder => InstallWindows(file, work),
                    InstallKind.MacAppBundle => InstallMac(file, work),
                    InstallKind.LinuxAppImage => InstallAppImage(file),
                    _ => throw new InvalidOperationException("This installation can't update itself."),
                };
            }
            finally
            {
                TryDeleteDirectory(work);
            }
        }

        private static async Task DownloadAsync(HttpClient client, ReleaseAsset asset, string file, IProgress<string> progress, CancellationToken token)
        {
            using var response = await client.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? asset.Size;

            await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using var output = File.Create(file);
            var buffer = new byte[81920];
            long done = 0;
            var lastPercent = -1;
            int read;
            while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                done += read;
                var percent = total > 0 ? (int)(done * 100 / total) : -1;
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    progress?.Report(percent >= 0 ? $"Downloading ... {percent}% of {total / 1048576.0:0.0} MB" : $"Downloading ... {done / 1048576.0:0.0} MB");
                }
            }
        }

        /// <summary>
        ///     Windows lets a running .exe and its loaded DLLs be renamed but not overwritten: rename each file to
        ///     *.tributarygit-old, copy the new one in its place, and clean the old ones up on the next start.
        /// </summary>
        private static string InstallWindows(string zip, string work)
        {
            var extracted = Path.Combine(work, "extracted");
            ZipFile.ExtractToDirectory(zip, extracted);
            var source = Directory.Exists(Path.Combine(extracted, "TributaryGit")) ? Path.Combine(extracted, "TributaryGit") : extracted;
            if (!File.Exists(Path.Combine(source, "TributaryGit.exe")))
                throw new InvalidOperationException("The downloaded package does not contain TributaryGit.exe.");

            var target = Path.GetFullPath(AppContext.BaseDirectory);
            ReplaceFolderContents(source, target);
            return Path.Combine(target, "TributaryGit.exe");
        }

        /// <summary>Copies every file of <paramref name="source"/> into <paramref name="target"/>, keeping the replaced files as *.tributarygit-old. All or nothing.</summary>
        public static void ReplaceFolderContents(string source, string target)
        {
            target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target)) + Path.DirectorySeparatorChar;
            var moved = new List<(string Current, string Old)>();
            var written = new List<string>();
            try
            {
                foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(source, file);
                    var dest = Path.GetFullPath(Path.Combine(target, rel));
                    if (!dest.StartsWith(target, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Unexpected path in the update package: {rel}");

                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    if (File.Exists(dest))
                    {
                        var old = dest + OldSuffix;
                        if (File.Exists(old) && !TryDeleteFile(old))
                            old = $"{dest}{OldSuffix}-{Guid.NewGuid():N}";
                        File.Move(dest, old);
                        moved.Add((dest, old));
                    }

                    File.Copy(file, dest);
                    written.Add(dest);
                }
            }
            catch
            {
                foreach (var file in written)
                    TryDeleteFile(file);
                for (var i = moved.Count - 1; i >= 0; i--)
                {
                    try
                    { File.Move(moved[i].Old, moved[i].Current, true); }
                    catch { /* best effort */ }
                }
                throw;
            }
        }

        /// <summary>Swaps the whole .app bundle: the running app keeps its files open, the new bundle is started afterwards.</summary>
        private static string InstallMac(string zip, string work)
        {
            var bundle = GetMacBundlePath() ?? throw new InvalidOperationException("TributaryGit.app was not found.");
            var parent = Path.GetDirectoryName(bundle)!;
            var extracted = Path.Combine(work, "extracted");
            Directory.CreateDirectory(extracted);

            // ditto keeps symlinks, permissions and the code signature intact.
            Run("/usr/bin/ditto", "-x", "-k", zip, extracted);
            var fresh = Directory.GetDirectories(extracted, "*.app").FirstOrDefault()
                ?? throw new InvalidOperationException("The downloaded package does not contain an app bundle.");

            var id = Guid.NewGuid().ToString("N")[..8];
            var staged = Path.Combine(parent, $".{Path.GetFileName(bundle)}.new-{id}");
            var old = Path.Combine(parent, $".{Path.GetFileName(bundle)}{OldSuffix}-{id}");
            Run("/usr/bin/ditto", fresh, staged); // onto the same volume, so the swap below is two renames

            Directory.Move(bundle, old);
            try
            {
                Directory.Move(staged, bundle);
            }
            catch
            {
                Directory.Move(old, bundle);
                TryDeleteDirectory(staged);
                throw;
            }

            return bundle;
        }

        /// <summary>Renaming over a running AppImage is safe on Linux: the running process keeps the old file.</summary>
        private static string InstallAppImage(string downloaded)
        {
            var appImage = Environment.GetEnvironmentVariable("APPIMAGE")!;
            var staged = appImage + ".new";
            File.Copy(downloaded, staged, true);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(staged, (UnixFileMode)0b111_101_101); // 755
            File.Move(staged, appImage, true);
            return appImage;
        }

        // ---------------------------------------------------------------- restart + cleanup

        /// <summary>Starts the updated copy; it waits for this process to exit before opening its window.</summary>
        public static void StartUpdated(string path)
        {
            var pid = Environment.ProcessId.ToString();
            var start = new ProcessStartInfo { UseShellExecute = false };
            if (OperatingSystem.IsMacOS())
            {
                start.FileName = "/usr/bin/open";
                foreach (var a in new[] { "-n", path, "--args", AfterUpdateArg, pid })
                    start.ArgumentList.Add(a);
            }
            else
            {
                start.FileName = path;
                start.ArgumentList.Add(AfterUpdateArg);
                start.ArgumentList.Add(pid);
                start.WorkingDirectory = Path.GetDirectoryName(path)!;
            }

            Process.Start(start);
        }

        /// <summary>
        ///     Called first thing in Main: after an update, waits for the previous process to close (so the
        ///     single-instance check doesn't hand over to it) and returns the remaining arguments.
        /// </summary>
        public static string[] HandleAfterUpdateArgs(string[] args)
        {
            if (args.Length < 2 || args[0] != AfterUpdateArg)
                return args;

            if (int.TryParse(args[1], out var pid))
            {
                try
                {
                    using var previous = Process.GetProcessById(pid);
                    previous.WaitForExit(30000);
                }
                catch
                {
                    // already gone
                }
            }

            return args[2..];
        }

        /// <summary>Removes the files kept from the previous version (they could not be deleted while it was running).</summary>
        public static void CleanupPreviousVersion()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "*" + OldSuffix + "*", SearchOption.AllDirectories))
                        TryDeleteFile(file);
                }
                else if (OperatingSystem.IsMacOS() && GetMacBundlePath() is { } bundle)
                {
                    var name = Path.GetFileName(bundle);
                    foreach (var dir in Directory.GetDirectories(Path.GetDirectoryName(bundle)!, $".{name}*"))
                    {
                        var leaf = Path.GetFileName(dir);
                        if (leaf.StartsWith($".{name}{OldSuffix}-", StringComparison.Ordinal) || leaf.StartsWith($".{name}.new-", StringComparison.Ordinal))
                            TryDeleteDirectory(dir);
                    }
                }
            }
            catch
            {
                // never block startup
            }
        }

        // ---------------------------------------------------------------- helpers

        private static string GetMacBundlePath()
        {
            var macOS = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            var contents = Path.GetDirectoryName(macOS);
            var bundle = contents == null ? null : Path.GetDirectoryName(contents);
            return Path.GetFileName(macOS) == "MacOS" && Path.GetFileName(contents) == "Contents"
                && bundle != null && bundle.EndsWith(".app", StringComparison.Ordinal) ? bundle : null;
        }

        private static bool IsWritable(string dir)
        {
            if (string.IsNullOrEmpty(dir))
                return false;

            try
            {
                var probe = Path.Combine(dir, $".tributarygit-write-test-{Guid.NewGuid():N}");
                File.WriteAllBytes(probe, []);
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void Run(string file, params string[] args)
        {
            var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var a in args)
                start.ArgumentList.Add(a);
            using var proc = Process.Start(start)!;
            var err = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            if (proc.ExitCode != 0)
                throw new InvalidOperationException($"{Path.GetFileName(file)} failed: {err.Trim()}");
        }

        private static bool TryDeleteFile(string file)
        {
            try
            {
                File.Delete(file);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void TryDeleteDirectory(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
            catch
            {
                // ignore
            }
        }
    }
}
