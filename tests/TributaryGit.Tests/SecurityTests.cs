using TributaryGit.Mendix;

using Xunit;

namespace TributaryGit.Tests
{
    /// <summary>Model files, git config and remote names come from repositories: treat them as hostile.</summary>
    public class SecurityTests
    {
        [Fact]
        public void Bson_DeeplyNestedDocument_IsRejectedWithoutStackOverflow()
        {
            // 100,000 nested documents would overflow the stack of a naive recursive parser and kill the process.
            var inner = new Bson().Str("x", "y");
            byte[] bytes = inner.ToBytes();
            for (var i = 0; i < 2000; i++)
            {
                var wrapper = new List<byte>();
                var nameBytes = new byte[] { (byte)'d', 0 };
                var size = 4 + 1 + nameBytes.Length + bytes.Length + 1;
                wrapper.AddRange(BitConverter.GetBytes(size));
                wrapper.Add(0x03);
                wrapper.AddRange(nameBytes);
                wrapper.AddRange(bytes);
                wrapper.Add(0);
                bytes = wrapper.ToArray();
            }

            Assert.Throws<FormatException>(() => BsonDocument.Parse(bytes));
        }

        [Theory]
        [InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0x7F, 0 })]                  // size far beyond buffer
        [InlineData(new byte[] { 0x02, 0, 0, 0, 0 })]                           // size smaller than a document
        [InlineData(new byte[] { 0x0C, 0, 0, 0, 0x02, (byte)'a', 0, 0xFF, 0xFF, 0xFF, 0xFF, 0 })] // negative string length
        [InlineData(new byte[] { 0x0A, 0, 0, 0, 0x02, (byte)'a', (byte)'b', (byte)'c', (byte)'d', 0 })] // unterminated name
        [InlineData(new byte[] { 0x0B, 0, 0, 0, 0x05, (byte)'a', 0, 0x00, 0x00, 0x10, 0x00, 0 })]   // binary length beyond doc
        [InlineData(new byte[] { 0x08, 0, 0, 0, 0x7F, (byte)'a', 0, 0 })]                      // unknown element type
        public void Bson_MalformedInput_ThrowsFormatException(byte[] data)
        {
            Assert.Throws<FormatException>(() => BsonDocument.Parse(data));
        }

        [Fact]
        public void Bson_RandomCorruption_NeverCrashes()
        {
            var valid = new Bson()
                .Id("$ID", Guid.NewGuid()).Str("$Type", "Forms$Page").Str("Name", "Popup1")
                .Doc("Title", new Bson().Str("$Type", "Texts$Text").Arr("Items", new Bson().Str("LanguageCode", "en_US").Str("Text", "Hi")))
                .Bool("Flag", true).Double("Size", 1.5).ToBytes();

            var rng = new Random(1234);
            for (var i = 0; i < 5000; i++)
            {
                var copy = (byte[])valid.Clone();
                var flips = rng.Next(1, 6);
                for (var f = 0; f < flips; f++)
                    copy[rng.Next(copy.Length)] = (byte)rng.Next(256);
                if (rng.Next(4) == 0)
                    Array.Resize(ref copy, rng.Next(copy.Length));

                try
                {
                    var doc = BsonDocument.Parse(copy);
                    doc?.ToReadableText();
                }
                catch (FormatException)
                {
                    // expected for corrupt data
                }
            }
        }

        [Theory]
        [InlineData("origin", true)]
        [InlineData("upstream/fork", true)]
        [InlineData("my_remote-2.x", true)]
        [InlineData("--upload-pack=calc.exe", false)]
        [InlineData("-o", false)]
        [InlineData("origin;rm -rf", false)]
        [InlineData("a b", false)]
        [InlineData("a\nb", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void RemoteNames_ThatGitCouldReadAsOptions_AreRejected(string remote, bool safe)
        {
            Assert.Equal(safe, NotesCommand.IsSafeRemoteName(remote));
        }

        [Theory]
        [InlineData("4d543a88e4c1f0b2a7d6e5f4a3b2c1d0e9f8a7b6", true)]
        [InlineData("4d543a8", true)]
        [InlineData("HEAD", false)]
        [InlineData("--output=x", false)]
        [InlineData("4d543a8 --all", false)]
        [InlineData("", false)]
        public void ObjectIds_AreHexOnly(string sha, bool valid)
        {
            Assert.Equal(valid, NotesCommand.IsObjectId(sha));
        }

        [Fact]
        public void CatFile_RejectsSpecsWithLineBreaks()
        {
            GitSetup.Ensure();
            using var repo = new TempRepo();
            File.WriteAllText(Path.Combine(repo.Path, "a.txt"), "hello");
            repo.Git("add a.txt");
            repo.Git("commit -q -m init");

            using var reader = new BlobReader(repo.Path);
            Assert.Equal("hello", System.Text.Encoding.UTF8.GetString(reader.Read("HEAD:a.txt")));
            Assert.Null(reader.Read("HEAD:a.txt\nHEAD:a.txt"));
            Assert.Null(reader.Read("HEAD:a\r.txt"));
            // the protocol is still in sync after the rejected requests
            Assert.Equal("hello", System.Text.Encoding.UTF8.GetString(reader.Read("HEAD:a.txt")));
            Assert.Null(reader.Read("HEAD:missing.txt"));
        }

        [Fact]
        public void Detect_IgnoresLookalikeExtensions_AndNonGuidAppIds()
        {
            GitSetup.Ensure();
            using var repo = new TempRepo();

            // Windows matches "*.mpr" against ".mprx" (8.3 rules): such a file must not count as a Mendix app.
            File.WriteAllBytes(Path.Combine(repo.Path, "evil.mprx"), new byte[] { 1, 2, 3 });
            Assert.Null(MendixProject.Detect(repo.Path));

            File.WriteAllBytes(Path.Combine(repo.Path, "App.mpr"), MprBuilder.Build("10.24.0", []));
            repo.Git("config mendix.sprintr-project-id \"x/../../evil?q=1\"");
            var project = MendixProject.Detect(repo.Path);
            Assert.NotNull(project);
            Assert.Equal("App.mpr", project.MprRelPath);
            Assert.Equal(string.Empty, project.AppId);
            Assert.Equal(string.Empty, project.PortalUrl);

            var id = Guid.NewGuid();
            repo.Git($"config mendix.sprintr-project-id {id}");
            project = MendixProject.Detect(repo.Path);
            Assert.Equal(id.ToString("D"), project.AppId);
            Assert.Equal($"https://sprintr.home.mendix.com/link/project/{id:D}", project.PortalUrl);
        }

        [Fact]
        public void CorruptModelFiles_FallBackInsteadOfThrowing()
        {
            GitSetup.Ensure();
            using var repo = new TempRepo();
            File.WriteAllBytes(Path.Combine(repo.Path, "App.mpr"), MprBuilder.Build("10.24.0", []));
            Directory.CreateDirectory(Path.Combine(repo.Path, "mprcontents", "aa", "bb"));
            var unit = $"mprcontents/aa/bb/{Guid.NewGuid()}.mxunit";
            File.WriteAllBytes(Path.Combine(repo.Path, unit), new byte[] { 0xFF, 0xFF, 0xFF, 0x7F, 1, 2, 3 });
            repo.Git("add -A");
            repo.Git("commit -q -m init");
            File.WriteAllBytes(Path.Combine(repo.Path, unit), new byte[] { 0x05, 0, 0, 0, 0 });
            Assert.NotNull(MendixProject.Detect(repo.Path));

            var option = new Models.DiffOption(new Models.Change { Path = unit, WorkTree = Models.ChangeState.Modified }, true);
            Assert.Null(UnitDiff.TryCreateStructuredAsync(repo.Path, option, 3, false).GetAwaiter().GetResult());
            Assert.Null(UnitDiff.TryCreateAsync(repo.Path, option, 3, false).GetAwaiter().GetResult());

            // a corrupt .mpr in the index must not break committing (metadata is just skipped)
            File.WriteAllBytes(Path.Combine(repo.Path, "App.mpr"), new byte[] { 1, 2, 3, 4 });
            repo.Git("add App.mpr");
            Assert.Null(MendixService.BuildNoteForIndex(repo.Path, "HEAD"));
        }
    }
}
