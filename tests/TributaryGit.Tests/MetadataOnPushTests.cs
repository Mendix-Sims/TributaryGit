using TributaryGit.Mendix;

using Xunit;

namespace TributaryGit.Tests
{
    /// <summary>
    ///     Mendix Portal shows no version for, and cannot build, a pushed revision without a Studio Pro metadata note.
    ///     Every commit a push publishes must get one, also merge commits made outside the commit panel.
    /// </summary>
    public class MetadataOnPushTests
    {
        [Fact]
        public async Task AddMissingNotesForPush_AnnotatesOnlyUnpushedCommits_AndKeepsExistingNotes()
        {
            GitSetup.Ensure();
            using var remote = new TempRepo();
            using var repo = new TempRepo();
            var module = Guid.NewGuid();
            var page = Guid.NewGuid();
            var root = Guid.NewGuid();

            void WriteModel(string pageHash)
            {
                File.WriteAllBytes(Path.Combine(repo.Path, "App.mpr"), MprBuilder.Build("10.24.26", new MprBuilder.Unit[]
                {
                    new(module, root, "Modules", "m"), new(page, module, "Documents", pageHash),
                }));
                foreach (var (id, type, name) in new[] { (module, "Projects$ModuleImpl", "MyFirstModule"), (page, "Forms$Page", "Home") })
                {
                    var rel = MendixProject.UnitRelPath(id);
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(repo.Path, rel))!);
                    File.WriteAllBytes(Path.Combine(repo.Path, rel), Bson.Element(type, id, name + pageHash).ToBytes());
                }
            }

            // c1: committed by Studio Pro (has its own note) and already pushed
            WriteModel("h1");
            repo.Git("add -A");
            repo.Git("commit -q -m c1");
            var c1 = repo.Git("rev-parse HEAD");
            var studioProNote = "{\"BranchName\":\"main\",\"ModelerVersion\":\"10.24.26.123458\",\"ModelChanges\":[]}";
            repo.Git($"notes --ref=mx_metadata add -m \"{studioProNote.Replace("\"", "\\\"")}\" {c1}");
            repo.Git($"remote add origin \"{remote.Path}\"");
            repo.Git("push -q origin main:published");

            // c2 on a side branch, merged back with a merge commit (like the Merge dialog does): both unpushed, no notes
            repo.Git("checkout -q -b feature");
            WriteModel("h2");
            repo.Git("add -A");
            repo.Git("commit -q -m c2");
            var c2 = repo.Git("rev-parse HEAD");
            repo.Git("checkout -q main");
            repo.Git("merge -q --no-ff -m \"Merge branch feature\" feature");
            var merge = repo.Git("rev-parse HEAD");
            MendixProject.Detect(repo.Path);

            var added = await MendixService.AddMissingNotesForPushAsync(repo.Path, merge, "origin", "published", null);

            Assert.Equal(2, added);
            var mergeNote = MetadataNote.TryParse(await NotesCommand.ReadAsync(repo.Path, merge));
            Assert.NotNull(mergeNote);
            Assert.Equal("10.24.26", mergeNote.ModelerVersion);
            Assert.Equal("published", mergeNote.BranchName);
            Assert.Equal("Modified", Assert.Single(mergeNote.ModelChanges).Status); // vs the first parent (c1)
            Assert.NotNull(MetadataNote.TryParse(await NotesCommand.ReadAsync(repo.Path, c2)));

            // Studio Pro's own note on the pushed commit is left alone
            Assert.Equal("10.24.26.123458", MetadataNote.TryParse(await NotesCommand.ReadAsync(repo.Path, c1))!.ModelerVersion);

            // running again adds nothing
            Assert.Equal(0, await MendixService.AddMissingNotesForPushAsync(repo.Path, merge, "origin", "published", null));
        }

        [Fact]
        public async Task ListUnpushed_RejectsUnsafeArguments()
        {
            GitSetup.Ensure();
            using var repo = new TempRepo();
            Assert.Empty(await NotesCommand.ListUnpushedAsync(repo.Path, "HEAD", "origin"));
            Assert.Empty(await NotesCommand.ListUnpushedAsync(repo.Path, "4d543a8", "--upload-pack=x"));
        }
    }
}
