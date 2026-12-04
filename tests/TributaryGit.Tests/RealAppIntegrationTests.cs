using TributaryGit.Mendix;

using Xunit;
using Xunit.Abstractions;

namespace TributaryGit.Tests
{
    /// <summary>
    ///     Opt-in checks against real Mendix app repositories (read-only). Set TRIBUTARYGIT_MENDIX_APPS to a folder that
    ///     contains app checkouts (e.g. C:\Users\me\Mendix). Without it these tests pass without doing anything.
    /// </summary>
    public class RealAppIntegrationTests(ITestOutputHelper output)
    {
        private static string AppsRoot => Environment.GetEnvironmentVariable("TRIBUTARYGIT_MENDIX_APPS");

        private static IEnumerable<string> Apps()
        {
            if (string.IsNullOrEmpty(AppsRoot) || !Directory.Exists(AppsRoot))
                yield break;
            foreach (var dir in Directory.GetDirectories(AppsRoot))
            {
                if (Directory.Exists(Path.Combine(dir, ".git")) && Directory.GetFiles(dir, "*.mpr").Length > 0)
                    yield return dir;
            }
        }

        [Fact]
        public async Task BranchFolder_ChecksOutARemoteBranchFromARealApp_QuicklyAndAsARealRepository()
        {
            GitSetup.Ensure();
            var repo = Apps().FirstOrDefault(a => a.EndsWith("-main", StringComparison.OrdinalIgnoreCase)) ?? Apps().FirstOrDefault();
            if (repo == null)
            {
                output.WriteLine("TRIBUTARYGIT_MENDIX_APPS not set - skipped");
                return;
            }

            var target = Path.Combine(Path.GetTempPath(), $"tg-real-bf-{Guid.NewGuid():N}", "App-main");
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Assert.True(await BranchFolder.CreateAsync(repo, target, "origin", null, null, "origin/main", "main", true, null));
                output.WriteLine($"{Path.GetFileName(repo)} -> {sw.Elapsed.TotalSeconds:n1}s");
                Assert.True(Directory.Exists(Path.Combine(target, ".git")));
                Assert.NotNull(MendixProject.Detect(target));
                Assert.Equal(Git(repo, "remote get-url origin"), Git(target, "remote get-url origin"));
                Assert.Equal(Git(repo, "rev-parse origin/main"), Git(target, "rev-parse HEAD"));
                Assert.Equal(string.Empty, Git(target, "status --porcelain"));
            }
            finally
            {
                var dir = Path.GetDirectoryName(target)!;
                foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(dir, true);
            }
        }
        [Fact]
        public async Task ComputedModelChanges_MatchStudioProMetadata()
        {
            GitSetup.Ensure();
            var apps = Apps().ToList();
            if (apps.Count == 0)
            {
                output.WriteLine("TRIBUTARYGIT_MENDIX_APPS not set - skipped");
                return;
            }

            int compared = 0, matched = 0;
            foreach (var repo in apps.Take(6))
            {
                var project = MendixProject.Detect(repo);
                Assert.NotNull(project);

                var shas = Git(repo, "rev-list --no-merges -n 15 HEAD").Split('\n', StringSplitOptions.RemoveEmptyEntries);
                using var reader = new BlobReader(repo);
                int appCompared = 0, appMatched = 0;
                foreach (var sha in shas)
                {
                    var note = MetadataNote.TryParse(await NotesCommand.ReadAsync(repo, sha));
                    if (note == null || Git(repo, $"rev-list --count {sha}") == "1")
                        continue; // no metadata, or the initial upload (Studio Pro records it without changes)

                    var computed = ModelDiff.Compute(
                        ModelSnapshot.Load(ModelSource.Revision(reader, sha + "^"), project.MprRelPath),
                        ModelSnapshot.Load(ModelSource.Revision(reader, sha), project.MprRelPath));

                    var a = note.ModelChanges.Select(c => $"{c.Status} {c.UnitID}").ToHashSet();
                    var b = computed.Select(c => $"{c.Status} {c.UnitID}").ToHashSet();
                    appCompared++;
                    if (a.SetEquals(b))
                        appMatched++;
                }
                output.WriteLine($"{Path.GetFileName(repo)}: {appMatched}/{appCompared} commits match Studio Pro");
                compared += appCompared;
                matched += appMatched;
            }

            Assert.True(compared > 0);
            Assert.True(matched >= compared * 0.85, $"only {matched}/{compared} commits matched");
        }

        [Fact]
        public void EveryModelUnitOfARealApp_ParsesAndDiffs()
        {
            GitSetup.Ensure();
            // MPR v2 apps only (v1 apps keep their units inside the .mpr)
            var repos = Apps().Where(r => Directory.Exists(Path.Combine(r, "mprcontents"))).Take(2).ToList();
            if (repos.Count == 0)
            {
                output.WriteLine("TRIBUTARYGIT_MENDIX_APPS not set - skipped");
                return;
            }

            foreach (var repo in repos)
            {
                var units = Directory.GetFiles(Path.Combine(repo, "mprcontents"), "*.mxunit", SearchOption.AllDirectories);
                var parsed = 0;
                foreach (var u in units)
                {
                    var doc = BsonDocument.Parse(File.ReadAllBytes(u));
                    Assert.False(string.IsNullOrEmpty(doc.GetString("$Type")), u);
                    var diff = StructuredDiff.Compute(doc, doc, null, null, "x", "a", "b");
                    Assert.Empty(diff.Elements); // identical documents have no changes
                    parsed++;
                }
                output.WriteLine($"{Path.GetFileName(repo)}: {parsed} units parsed and self-diffed");
            }
        }

        private static string Git(string repo, string args)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(Native.OS.GitExecutable, args)
            {
                WorkingDirectory = repo,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = System.Diagnostics.Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return o.Trim();
        }
    }
}
