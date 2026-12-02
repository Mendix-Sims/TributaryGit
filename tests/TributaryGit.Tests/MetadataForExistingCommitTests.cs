using TributaryGit.Mendix;

using Xunit;

namespace TributaryGit.Tests
{
    public class MetadataForExistingCommitTests
    {
        [Fact]
        public void BuildNoteForCommit_DescribesTheCommitLikeStudioPro()
        {
            GitSetup.Ensure();
            using var repo = new TempRepo();
            var module = Guid.NewGuid();
            var page = Guid.NewGuid();
            var root = Guid.NewGuid();

            void WriteModel(string pageHash, string pageName)
            {
                File.WriteAllBytes(Path.Combine(repo.Path, "App.mpr"), MprBuilder.Build("11.12.6", new MprBuilder.Unit[]
                {
                    new(module, root, "Modules", "m"), new(page, module, "Documents", pageHash),
                }));
                foreach (var (id, type, name) in new[] { (module, "Projects$ModuleImpl", "MyFirstModule"), (page, "Forms$Page", pageName) })
                {
                    var rel = MendixProject.UnitRelPath(id);
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(repo.Path, rel))!);
                    File.WriteAllBytes(Path.Combine(repo.Path, rel), Bson.Element(type, id, name).ToBytes());
                }
            }

            WriteModel("h1", "Home");
            repo.Git("add -A");
            repo.Git("commit -q -m v1");
            WriteModel("h2", "Home");
            repo.Git("add -A");
            repo.Git("commit -q -m v2");
            MendixProject.Detect(repo.Path);

            var sha = repo.Git("rev-parse HEAD");
            var note = MendixService.BuildNoteForCommit(repo.Path, sha);

            Assert.NotNull(note);
            Assert.Equal("11.12.6", note.ModelerVersion);
            Assert.Equal("Version2", note.MPRFormatVersion);
            var change = Assert.Single(note.ModelChanges);
            Assert.Equal("Modified", change.Status);
            Assert.Equal("Home", change.UnitName);
            Assert.Equal("MyFirstModule", change.Module);

            // written as a git note the app (and Team Server) can read back
            Assert.True(MendixService.WriteNoteAsync(repo.Path, sha, note, null).GetAwaiter().GetResult());
            Assert.Equal(note.ToJson(), MetadataNote.TryParse(NotesCommand.ReadAsync(repo.Path, sha).GetAwaiter().GetResult())!.ToJson());

            Assert.Null(MendixService.BuildNoteForCommit(repo.Path, "HEAD")); // only real object ids
        }
    }
}
