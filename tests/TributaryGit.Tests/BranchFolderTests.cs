using TributaryGit.Mendix;

using Xunit;

namespace TributaryGit.Tests
{
    /// <summary>
    ///     Studio Pro can't open a git worktree ("not a version controlled app"), so Mendix branches are checked out
    ///     into their own folder with a real .git directory, named like Studio Pro's own checkouts.
    /// </summary>
    public class BranchFolderTests
    {
        [Theory]
        [InlineData("Victaulic Prefabrication and Catalog-main", "main", "Victaulic Prefabrication and Catalog")]
        [InlineData("Victaulic Prefabrication and Catalog-FABS_1778_1930_1185_LargeFabMerge_2", "FABS_1778_1930_1185_LargeFabMerge", "Victaulic Prefabrication and Catalog")]
        [InlineData("App-feature-x", "feature/x", "App")]
        [InlineData("SomeFolder", "main", "SomeFolder")]
        [InlineData("SomeFolder", null, "SomeFolder")]
        public void AppNameFromFolder_StripsTheCurrentBranchSuffix(string folder, string branch, string expected)
        {
            Assert.Equal(expected, BranchFolder.AppNameFromFolder(folder, branch));
        }

        [Fact]
        public void SuggestPath_UsesAppDashBranch_AndSkipsExistingFolders()
        {
            var root = Path.Combine(Path.GetTempPath(), $"tg-bf-{Guid.NewGuid():N}");
            try
            {
                var repo = Path.Combine(root, "My App-main");
                Directory.CreateDirectory(repo);
                Assert.Equal(Path.Combine(root, "My App-UAT"), BranchFolder.SuggestPath(repo, "main", "UAT"));
                Assert.Equal(Path.Combine(root, "My App-feature-x"), BranchFolder.SuggestPath(repo, "main", "feature/x"));

                Directory.CreateDirectory(Path.Combine(root, "My App-UAT"));
                Assert.Equal(Path.Combine(root, "My App-UAT_2"), BranchFolder.SuggestPath(repo, "main", "UAT"));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Fact]
        public async Task CreateAsync_LocalAndRemoteBranches_GetARealRepositoryWithRemoteNotesAndUpstream()
        {
            GitSetup.Ensure();
            using var server = new TempRepo();
            File.WriteAllText(Path.Combine(server.Path, "a.txt"), "main");
            server.Git("add -A");
            server.Git("commit -q -m main");
            server.Git("notes --ref=mx_metadata add -m note HEAD");
            server.Git("checkout -q -b UAT");
            File.WriteAllText(Path.Combine(server.Path, "a.txt"), "uat");
            server.Git("commit -q -am uat");
            server.Git("checkout -q main");

            using var source = new TempRepo();
            source.Git($"remote add origin \"{server.Path}\"");
            source.Git("fetch -q origin +refs/notes/*:refs/notes/*");
            source.Git("fetch -q origin");
            source.Git("checkout -q -b main --track origin/main");
            source.Git("checkout -q -b local-work");
            File.WriteAllText(Path.Combine(source.Path, "b.txt"), "local");
            source.Git("add -A");
            source.Git("commit -q -m local");
            source.Git("branch -q --set-upstream-to=origin/main local-work");
            var localHead = source.Git("rev-parse HEAD");
            source.Git("checkout -q main");
            source.Git("config mendix.sprintr-project-id fed6711f-9018-4656-beca-124ffdc3713e");

            var root = Path.Combine(Path.GetTempPath(), $"tg-bf-{Guid.NewGuid():N}");
            try
            {
                // Local branch whose name matches the new repository's unborn default branch.
                var mainFolder = Path.Combine(root, "App-main");
                Assert.True(await BranchFolder.CreateAsync(source.Path, mainFolder, "origin", "main", "refs/remotes/origin/main", null, null, false, null));
                AssertRealRepo(mainFolder, "main", "origin/main", server.Path);
                Assert.Equal("main", File.ReadAllText(Path.Combine(mainFolder, "a.txt")));
                Assert.Equal("fed6711f-9018-4656-beca-124ffdc3713e", Git(mainFolder, "config mendix.sprintr-project-id")); // else Studio Pro shows "private server"

                // Local-only commits come along.
                var localFolder = Path.Combine(root, "App-local-work");
                Assert.True(await BranchFolder.CreateAsync(source.Path, localFolder, "origin", "local-work", "refs/remotes/origin/main", null, null, false, null));
                AssertRealRepo(localFolder, "local-work", "origin/main", server.Path);
                Assert.Equal(localHead, Git(localFolder, "rev-parse HEAD"));

                // Remote branch: a new tracking branch, no network needed.
                var uatFolder = Path.Combine(root, "App-UAT");
                Assert.True(await BranchFolder.CreateAsync(source.Path, uatFolder, "origin", null, null, "origin/UAT", "UAT", true, null));
                AssertRealRepo(uatFolder, "UAT", "origin/UAT", server.Path);
                Assert.Equal("uat", File.ReadAllText(Path.Combine(uatFolder, "a.txt")));

                // Refuses option-like remote names.
                Assert.False(await BranchFolder.CreateAsync(source.Path, Path.Combine(root, "x"), "--upload-pack=x", "main", null, null, null, false, null));
            }
            finally
            {
                TryDelete(root);
            }
        }

        private static void AssertRealRepo(string folder, string branch, string upstream, string remoteUrl)
        {
            Assert.True(Directory.Exists(Path.Combine(folder, ".git")), ".git must be a directory for Studio Pro");
            Assert.Equal(branch, Git(folder, "rev-parse --abbrev-ref HEAD"));
            Assert.Equal(upstream, Git(folder, "rev-parse --abbrev-ref @{u}"));
            Assert.Equal(Path.GetFullPath(remoteUrl), Path.GetFullPath(Git(folder, "remote get-url origin")));
            Assert.Equal("true", Git(folder, "config core.longpaths"));
            Assert.NotEmpty(Git(folder, "notes --ref=mx_metadata list"));
            Assert.Empty(Git(folder, "for-each-ref refs/tributarygit"));
            Assert.Equal("origin", Git(folder, "remote"));
            Assert.DoesNotContain("local-work", Git(folder, "for-each-ref --format=%(refname) refs/remotes"));
            Assert.Equal(branch, Git(folder, "for-each-ref --format=%(refname:short) refs/heads"));
            Assert.Empty(Git(folder, "status --porcelain"));
        }

        private static string Git(string dir, string args)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Native.OS.GitExecutable ?? "git", args)
            {
                WorkingDirectory = dir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = System.Diagnostics.Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0)
                throw new InvalidOperationException($"git {args} failed in {dir}: {p.StandardError.ReadToEnd()}");
            return output.Trim();
        }

        private static void TryDelete(string dir)
        {
            try
            {
                if (!Directory.Exists(dir))
                    return;
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(dir, true);
            }
            catch
            {
                // best effort
            }
        }
    }
}
