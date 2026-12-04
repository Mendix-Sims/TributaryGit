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

        /// <summary>
        ///     Git's rename detection pairs different model documents with similar content: base document X "renamed" to Y on
        ///     one side and to Z on the other leaves X deleted by both, Y added by us and Z added by them. Each has one answer.
        /// </summary>
        [Fact]
        public async Task RenameArtifactsOnModelDocuments_AreResolvedById()
        {
            GitSetup.Ensure();
            using var repo = new TempRepo();
            var body = string.Join("\n", Enumerable.Range(0, 40).Select(i => $"line {i} of a model document"));
            Guid X = Guid.NewGuid(), Y = Guid.NewGuid(), Z = Guid.NewGuid();
            string P(Guid id) => MendixProject.UnitRelPath(id).Replace('\\', '/');
            void Write(Guid id, string text)
            {
                var full = Path.Combine(repo.Path, MendixProject.UnitRelPath(id));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }

            File.WriteAllBytes(Path.Combine(repo.Path, "App.mpr"), MprBuilder.Build("10.24.26", []));
            Write(X, body);
            repo.Git("add -A");
            repo.Git("commit -q -m base");

            repo.Git("checkout -q -b feature");
            repo.Git($"rm -q {P(X)}");
            Write(Z, body + "\nfeature");
            repo.Git("add -A");
            repo.Git("commit -q -m feature");

            repo.Git("checkout -q main");
            repo.Git($"rm -q {P(X)}");
            Write(Y, body + "\nmain");
            repo.Git("add -A");
            repo.Git("commit -q -m main");
            MendixProject.Detect(repo.Path);

            Assert.ThrowsAny<Exception>(() => repo.Git("-c merge.renames=true merge --no-commit feature"));
            Assert.NotEmpty(repo.Git("ls-files -u"));

            var (resolved, _) = await ConflictAutoResolver.TryResolveAsync(repo.Path, "CONFLICT (rename/rename)", null);

            Assert.True(resolved);
            Assert.Empty(repo.Git("ls-files -u"));
            var files = repo.Git("ls-files mprcontents").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Trim()).ToHashSet();
            Assert.DoesNotContain(P(X), files);
            Assert.Contains(P(Y), files);
            Assert.Contains(P(Z), files);
            Assert.EndsWith("feature", File.ReadAllText(Path.Combine(repo.Path, MendixProject.UnitRelPath(Z))).TrimEnd());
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
