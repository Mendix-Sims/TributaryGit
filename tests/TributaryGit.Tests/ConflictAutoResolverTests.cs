using System.Security.Cryptography;
using System.Text;

using TributaryGit.Mendix;

using Xunit;

namespace TributaryGit.Tests
{
    /// <summary>A real `git merge` that stops on the model index and theme-cache, like Studio Pro apps do.</summary>
    public class ConflictAutoResolverTests
    {
        private static readonly Guid Root = Guid.NewGuid();
        private static readonly Guid A = Guid.NewGuid();
        private static readonly Guid B = Guid.NewGuid();

        private static string Hash(string s) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

        private static void WriteApp(TempRepo repo, string a, string b, string css)
        {
            File.WriteAllBytes(Path.Combine(repo.Path, "App.mpr"), MprBuilder.Build("10.24.26", new MprBuilder.Unit[]
            {
                new(A, Root, "Documents", Hash(a)), new(B, Root, "Documents", Hash(b)),
            }));
            foreach (var (id, text) in new[] { (A, a), (B, b) })
            {
                var path = Path.Combine(repo.Path, MendixProject.UnitRelPath(id));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
            }
            Directory.CreateDirectory(Path.Combine(repo.Path, "theme-cache", "web"));
            File.WriteAllText(Path.Combine(repo.Path, "theme-cache", "web", "theme.compiled.css"), css);
        }

        private static TempRepo DivergedApp(Action<TempRepo> extraOnMain = null, Action<TempRepo> extraOnFeature = null)
        {
            GitSetup.Ensure();
            var repo = new TempRepo();
            WriteApp(repo, "a0", "b0", ".x{color:red}\n");
            File.WriteAllText(Path.Combine(repo.Path, "notes.txt"), "base\n");
            repo.Git("add -A");
            repo.Git("commit -q -m base");
            // like real apps: theme-cache is ignored but still tracked, so plain `git add` refuses it
            File.WriteAllText(Path.Combine(repo.Path, ".gitignore"), "theme-cache/\n");
            repo.Git("add .gitignore");
            repo.Git("commit -q -m ignore-theme-cache");

            repo.Git("checkout -q -b feature");
            WriteApp(repo, "a1", "b0", ".x{color:green}\n");   // feature changes element A
            extraOnFeature?.Invoke(repo);
            repo.Git("add -A");
            repo.Git("commit -q -m feature");

            repo.Git("checkout -q main");
            WriteApp(repo, "a0", "b1", ".x{color:blue}\n");    // main changes element B
            extraOnMain?.Invoke(repo);
            repo.Git("add -A");
            repo.Git("commit -q -m main");
            MendixProject.Detect(repo.Path);
            return repo;
        }

        private static string Merge(TempRepo repo)
        {
            try
            {
                repo.Git("merge --no-commit feature");
                return string.Empty;
            }
            catch (Exception)
            {
                // git prints the CONFLICT lines on stdout (TributaryGit's commands collect stdout and stderr).
                var unmerged = repo.Git("diff --name-only --diff-filter=U").Split('\n', StringSplitOptions.RemoveEmptyEntries);
                return string.Join("\n", unmerged.Select(f => $"CONFLICT (content): Merge conflict in {f.Trim()}"));
            }
        }

        [Fact]
        public async Task ModelIndexAndThemeCache_AreResolved_SoNoErrorIsShown()
        {
            using var repo = DivergedApp();
            var output = Merge(repo);
            Assert.True(ConflictAutoResolver.LooksLikeConflict(output), output);

            var (resolved, reason) = await ConflictAutoResolver.TryResolveAsync(repo.Path, output, null);

            Assert.True(resolved, reason);
            Assert.Equal(string.Empty, repo.Git("ls-files --unmerged"));
            var units = MprReader.Parse(File.ReadAllBytes(Path.Combine(repo.Path, "App.mpr"))).Units;
            Assert.Equal(Hash("a1"), units[A].ContentsHash);   // from feature
            Assert.Equal(Hash("b1"), units[B].ContentsHash);   // from main
            Assert.Equal(".x{color:blue}", File.ReadAllText(Path.Combine(repo.Path, "theme-cache", "web", "theme.compiled.css")).Trim());   // this side kept
        }

        [Fact]
        public async Task OtherConflicts_StillShowTheError()
        {
            using var repo = DivergedApp(
                main => File.WriteAllText(Path.Combine(main.Path, "notes.txt"), "main\n"),
                feature => File.WriteAllText(Path.Combine(feature.Path, "notes.txt"), "feature\n"));
            var output = Merge(repo);

            var (resolved, _) = await ConflictAutoResolver.TryResolveAsync(repo.Path, output, null);

            Assert.False(resolved);
            Assert.Equal("notes.txt", repo.Git("diff --name-only --diff-filter=U").Trim());   // the rest is resolved
        }

        [Fact]
        public async Task SameElementChangedOnBothSides_ShowsTheErrorWithTheReason()
        {
            using var repo = DivergedApp(
                main => WriteApp(main, "a2", "b1", ".x{color:blue}\n"));   // main also changes A
            var output = Merge(repo);

            var (resolved, reason) = await ConflictAutoResolver.TryResolveAsync(repo.Path, output, null);

            Assert.False(resolved);
            Assert.Contains("changed on both branches", reason);
            Assert.Contains("App.mpr", repo.Git("diff --name-only --diff-filter=U"));
        }

        [Fact]
        public async Task NonMendixRepos_AndOtherErrors_AreLeftAlone()
        {
            GitSetup.Ensure();
            using var repo = new TempRepo();
            Assert.Equal((false, (string)null), await ConflictAutoResolver.TryResolveAsync(repo.Path, "CONFLICT (content): Merge conflict in a.txt", null));
            Assert.False(ConflictAutoResolver.LooksLikeConflict("error: Your local changes to the following files would be overwritten by merge"));
        }
    }
}
