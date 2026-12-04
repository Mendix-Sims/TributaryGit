using TributaryGit.Mendix;

using Xunit;

namespace TributaryGit.Tests
{
    public class TeamServerTests
    {
        [Theory]
        [InlineData("https://git.api.mendix.com/fed6711f-9018-4656-beca-124ffdc3713e.git/", "fed6711f-9018-4656-beca-124ffdc3713e")]
        [InlineData("https://git.api.mendix.com/fed6711f-9018-4656-beca-124ffdc3713e.git", "fed6711f-9018-4656-beca-124ffdc3713e")]
        [InlineData("https://git.api.mendix.com/FED6711F-9018-4656-BECA-124FFDC3713E", "fed6711f-9018-4656-beca-124ffdc3713e")]
        [InlineData("https://someone@git.api.mendix.com/fed6711f-9018-4656-beca-124ffdc3713e.git/", "fed6711f-9018-4656-beca-124ffdc3713e")]
        public void TeamServerUrls_GiveTheAppId(string url, string id)
        {
            Assert.Equal(Guid.Parse(id), TeamServer.AppIdFromUrl(url));
        }

        [Theory]
        [InlineData("https://github.com/org/repo.git")]
        [InlineData("https://git.api.mendix.com.evil.example/fed6711f-9018-4656-beca-124ffdc3713e.git")]
        [InlineData("https://git.api.mendix.com/not-a-guid.git")]
        [InlineData("https://git.api.mendix.com/fed6711f-9018-4656-beca-124ffdc3713e.git/extra")]
        [InlineData("")]
        public void OtherUrls_AreNotTeamServer(string url)
        {
            Assert.Equal(Guid.Empty, TeamServer.AppIdFromUrl(url));
        }

        [Fact]
        public void CloningFromTeamServer_WritesStudioProsConfig()
        {
            var clone = new Commands.Clone("ctx", "C:/apps", "https://git.api.mendix.com/fed6711f-9018-4656-beca-124ffdc3713e.git/", "App-main", "", "");
            var args = typeof(Commands.Command).GetProperty("Args")!.GetValue(clone) as string;

            Assert.StartsWith("-c core.longpaths=true clone ", args);
            Assert.Contains("--config mendix.sprintr-project-id=fed6711f-9018-4656-beca-124ffdc3713e ", args);
            Assert.Contains("--config core.longpaths=true ", args);
            Assert.Contains("--config notes.rewriteRef=refs/notes/mx_metadata ", args);

            var other = new Commands.Clone("ctx", "C:/src", "https://github.com/org/repo.git", "", "", "");
            Assert.DoesNotContain("sprintr", typeof(Commands.Command).GetProperty("Args")!.GetValue(other) as string);
        }
    }
}
