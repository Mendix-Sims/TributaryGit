using System.Runtime.InteropServices;
using System.Text.Json;

using TributaryGit.Models;

using Xunit;

namespace TributaryGit.Tests
{
    public class SelfUpdaterTests
    {
        private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        private static Models.Version Release(params string[] assetNames) => new()
        {
            TagName = "v2026.28",
            Assets = assetNames.Select(n => new ReleaseAsset
            {
                Name = n,
                DownloadUrl = $"https://github.com/Mendix-Sims/TributaryGit-releases/releases/download/v2026.28/{n}",
            }).ToList(),
        };

        [Fact]
        public void GitHubReleaseJson_IsRead()
        {
            const string json = """
                {"tag_name":"v2026.28","name":"2026.28","published_at":"2026-12-03T12:00:00Z","body":"notes",
                 "assets":[{"name":"SHA256SUMS","size":1234,"browser_download_url":"https://github.com/Mendix-Sims/TributaryGit-releases/releases/download/v2026.28/SHA256SUMS"}]}
                """;
            var ver = JsonSerializer.Deserialize<Models.Version>(json)!;
            Assert.Equal("v2026.28", ver.TagName);
            var asset = Assert.Single(ver.Assets);
            Assert.Equal(1234, asset.Size);
            Assert.True(SelfUpdater.IsTrustedUrl(asset.DownloadUrl));
        }

        [Theory]
        [InlineData(InstallKind.WindowsFolder, Architecture.X64, "tributarygit_2026.28.win-x64.zip")]
        [InlineData(InstallKind.WindowsFolder, Architecture.Arm64, "tributarygit_2026.28.win-arm64.zip")]
        [InlineData(InstallKind.MacAppBundle, Architecture.Arm64, "tributarygit_2026.28.osx-arm64.zip")]
        [InlineData(InstallKind.MacAppBundle, Architecture.X64, "tributarygit_2026.28.osx-x64.zip")]
        [InlineData(InstallKind.LinuxAppImage, Architecture.X64, "tributarygit-2026.28.linux.amd64.AppImage")]
        [InlineData(InstallKind.LinuxAppImage, Architecture.Arm64, "tributarygit-2026.28.linux.arm64.AppImage")]
        [InlineData(InstallKind.None, Architecture.X64, null)]
        public void AssetNames_MatchWhatTheReleaseWorkflowPublishes(InstallKind kind, Architecture arch, string expected)
        {
            Assert.Equal(expected, SelfUpdater.ExpectedAssetName("2026.28", kind, arch));
        }

        [Fact]
        public void FindAsset_PicksThePlatformFile_AndNeedsChecksums()
        {
            var release = Release("tributarygit_2026.28.win-x64.zip", "tributarygit_2026.28.osx-arm64.zip", "SHA256SUMS");
            Assert.Equal("tributarygit_2026.28.win-x64.zip", SelfUpdater.FindAsset(release, InstallKind.WindowsFolder, Architecture.X64)!.Name);
            Assert.Null(SelfUpdater.FindAsset(release, InstallKind.WindowsFolder, Architecture.Arm64));
            Assert.Null(SelfUpdater.FindAsset(release, InstallKind.None, Architecture.X64));
            Assert.NotNull(SelfUpdater.FindChecksums(release));
            Assert.Null(SelfUpdater.FindChecksums(Release("tributarygit_2026.28.win-x64.zip")));
        }

        [Theory]
        [InlineData("https://github.com/Mendix-Sims/TributaryGit-releases/releases/download/v2026.28/x.zip", true)]
        [InlineData("https://github.com/someone-else/TributaryGit/releases/download/v2026.28/x.zip", false)]
        [InlineData("https://github.com/Mendix-Sims/TributaryGit/releases/download/v2026.28/x.zip", false)] // private source repo
        [InlineData("http://github.com/Mendix-Sims/TributaryGit/releases/download/v2026.28/x.zip", false)]
        [InlineData("https://github.com/Mendix-Sims/TributaryGit-releases/releases/download/../../evil/x.zip", false)]
        [InlineData("https://evil.example/https://github.com/Mendix-Sims/TributaryGit-releases/releases/download/x.zip", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void OnlyThisRepositorysReleaseFilesAreDownloaded(string url, bool trusted)
        {
            Assert.Equal(trusted, SelfUpdater.IsTrustedUrl(url));
        }

        [Fact]
        public void ParseChecksum_ReadsSha256sumOutput()
        {
            var sums = $"{Sha}  tributarygit_2026.28.win-x64.zip\n{Sha.ToUpperInvariant().Replace('0', '1')} *tributarygit_2026.28.osx-x64.zip\r\nnot a line\n";
            Assert.Equal(Sha, SelfUpdater.ParseChecksum(sums, "tributarygit_2026.28.win-x64.zip"));
            Assert.Equal(Sha.Replace('0', '1'), SelfUpdater.ParseChecksum(sums, "tributarygit_2026.28.osx-x64.zip"));
            Assert.Null(SelfUpdater.ParseChecksum(sums, "tributarygit_2026.28.win-x64.zi"));
            Assert.Null(SelfUpdater.ParseChecksum(sums, "missing.zip"));
            Assert.Null(SelfUpdater.ParseChecksum("zz  a.zip", "a.zip"));
        }

        [Fact]
        public void ReplaceFolderContents_KeepsOldFilesAside()
        {
            using var dirs = new TempDirs();
            File.WriteAllText(Path.Combine(dirs.Target, "TributaryGit.exe"), "old");
            File.WriteAllText(Path.Combine(dirs.Target, "keep.txt"), "user file");
            File.WriteAllText(Path.Combine(dirs.Source, "TributaryGit.exe"), "new");
            File.WriteAllText(Path.Combine(dirs.Source, "libSkiaSharp.dll"), "new dll");

            SelfUpdater.ReplaceFolderContents(dirs.Source, dirs.Target);

            Assert.Equal("new", File.ReadAllText(Path.Combine(dirs.Target, "TributaryGit.exe")));
            Assert.Equal("new dll", File.ReadAllText(Path.Combine(dirs.Target, "libSkiaSharp.dll")));
            Assert.Equal("old", File.ReadAllText(Path.Combine(dirs.Target, "TributaryGit.exe.tributarygit-old")));
            Assert.Equal("user file", File.ReadAllText(Path.Combine(dirs.Target, "keep.txt")));
        }

        [Fact]
        public void ReplaceFolderContents_RollsBackWhenAFileCannotBeWritten()
        {
            using var dirs = new TempDirs();
            File.WriteAllText(Path.Combine(dirs.Target, "a.txt"), "old a");
            Directory.CreateDirectory(Path.Combine(dirs.Target, "z.txt")); // a folder where the new file must go: copying fails
            File.WriteAllText(Path.Combine(dirs.Source, "a.txt"), "new a");
            File.WriteAllText(Path.Combine(dirs.Source, "z.txt"), "new z");

            Assert.ThrowsAny<Exception>(() => SelfUpdater.ReplaceFolderContents(dirs.Source, dirs.Target));

            Assert.Equal("old a", File.ReadAllText(Path.Combine(dirs.Target, "a.txt")));
            Assert.False(File.Exists(Path.Combine(dirs.Target, "a.txt.tributarygit-old")));
        }

        [Fact]
        public void AfterUpdateArguments_AreRemoved()
        {
            Assert.Equal(["C:/repo"], SelfUpdater.HandleAfterUpdateArgs(["--after-update", "999999", "C:/repo"]));
            Assert.Empty(SelfUpdater.HandleAfterUpdateArgs(["--after-update", "999999"]));
            Assert.Equal(["C:/repo"], SelfUpdater.HandleAfterUpdateArgs(["C:/repo"]));
        }

        private sealed class TempDirs : IDisposable
        {
            private readonly string _root = Path.Combine(Path.GetTempPath(), $"tg-update-{Guid.NewGuid():N}");
            public string Source => Path.Combine(_root, "source");
            public string Target => Path.Combine(_root, "target");

            public TempDirs()
            {
                Directory.CreateDirectory(Source);
                Directory.CreateDirectory(Target);
            }

            public void Dispose()
            {
                try
                { Directory.Delete(_root, true); }
                catch { /* ignore */ }
            }
        }
    }
}

namespace TributaryGit.Tests
{
    /// <summary>Against the real GitHub release (opt-in: set TRIBUTARYGIT_NETWORK_TESTS=1).</summary>
    public class SelfUpdaterNetworkTests
    {
        [Fact]
        public async Task LatestRelease_HasVerifiableDownloadsForEveryPlatform()
        {
            if (Environment.GetEnvironmentVariable("TRIBUTARYGIT_NETWORK_TESTS") != "1")
                return;

            using var client = SelfUpdater.CreateClient(TimeSpan.FromMinutes(5));
            var json = await client.GetStringAsync(SelfUpdater.LatestReleaseApi);
            var release = System.Text.Json.JsonSerializer.Deserialize<Models.Version>(json)!;
            var sums = await client.GetStringAsync(SelfUpdater.FindChecksums(release)!.DownloadUrl);

            foreach (var kind in new[] { InstallKind.WindowsFolder, InstallKind.MacAppBundle, InstallKind.LinuxAppImage })
            {
                foreach (var arch in new[] { System.Runtime.InteropServices.Architecture.X64, System.Runtime.InteropServices.Architecture.Arm64 })
                {
                    var asset = SelfUpdater.FindAsset(release, kind, arch);
                    Assert.True(asset != null, $"{kind} {arch}");
                    Assert.NotNull(SelfUpdater.ParseChecksum(sums, asset.Name));
                }
            }

            // download one and check it against SHA256SUMS
            var win = SelfUpdater.FindAsset(release, InstallKind.WindowsFolder, System.Runtime.InteropServices.Architecture.X64)!;
            var bytes = await client.GetByteArrayAsync(win.DownloadUrl);
            Assert.Equal(SelfUpdater.ParseChecksum(sums, win.Name), Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));
        }
    }
}
