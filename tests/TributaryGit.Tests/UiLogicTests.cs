using Xunit;

namespace TributaryGit.Tests
{
    public class UiLogicTests
    {
        private static Models.Commit C(string sha, params string[] parents) => new() { SHA = sha, Subject = sha, Parents = parents.ToList() };

        [Fact]
        public void CommitGraph_MarksMergesAndCollapsesThem()
        {
            Models.CommitGraph.SetDefaultPens(); // done by the app at start-up
            // M merges branch b2->b1 into main m1
            var commits = new List<Models.Commit> { C("M", "m1", "b2"), C("b2", "b1"), C("m1", "base"), C("b1", "base"), C("base") };

            var expanded = Models.CommitGraph.Generate(commits, false, Models.CommitGraphHighlighting.All, new HashSet<string>());
            Assert.Equal(commits.Count, expanded.Dots.Count);
            Assert.True(expanded.Dots[0].IsMerge);
            Assert.False(expanded.Dots[0].IsCollapsed);
            Assert.All(expanded.Dots.Skip(1), d => Assert.False(d.IsMerge));

            var visible = new List<Models.Commit> { C("M", "m1", "b2"), C("m1", "base"), C("base") };
            var collapsed = Models.CommitGraph.Generate(visible, false, Models.CommitGraphHighlighting.All, new HashSet<string>(), new HashSet<string> { "M" });
            Assert.True(collapsed.Dots[0].IsMerge);
            Assert.True(collapsed.Dots[0].IsCollapsed);
            Assert.Equal("M", collapsed.Dots[0].SHA);
            Assert.Empty(collapsed.Links); // a collapsed merge does not draw its second-parent lane
        }

        [Fact]
        public void ChangeTree_GroupsModelUnitsUnderVirtualModuleFolders()
        {
            var unit = new Models.Change { Path = "mprcontents/05/18/05187788-4364-4339-ab9d-bb3a85e48e9b.mxunit", MendixModule = "MyFirstModule", MendixDocument = "Page 'Popup2'", MendixLabel = "Page · Popup2 · MyFirstModule" };
            var css = new Models.Change { Path = "theme-cache/web/theme.compiled.css" };

            var nodes = ViewModels.ChangeTreeNode.Build(new List<Models.Change> { unit, css }, new HashSet<string>(), false);

            var model = Assert.Single(nodes, n => n.DisplayName == "Model");
            Assert.True(model.IsVirtual);
            var module = Assert.Single(model.Children);
            Assert.Equal("MyFirstModule", module.DisplayName);
            var leaf = Assert.Single(module.Children);
            Assert.Equal("Page 'Popup2'", leaf.DisplayName);
            Assert.Same(unit, leaf.Change);
            Assert.False(leaf.HasMendixLabel); // the tree already says what it is

            var theme = Assert.Single(nodes, n => n.DisplayName == "theme-cache");
            Assert.False(theme.IsVirtual);

            // Folder-path actions (copy path, open in Explorer) must not receive the virtual "Model" path.
            var selection = new ViewModels.ChangeSelection(new List<object> { model });
            Assert.False(selection.IsSingleFolder);
            Assert.Contains(unit, selection.Changes);

            var realFolder = new ViewModels.ChangeSelection(new List<object> { theme });
            Assert.True(realFolder.IsSingleFolder);
        }

        [Theory]
        [InlineData("README.md", "Model")]
        [InlineData("javasource/mymodule/actions/A.java", "Java")]
        [InlineData("javascriptsource/m/actions/a.js", "JavaScript action")]
        [InlineData("themesource/m/web/main.scss", "Theme")]
        [InlineData("widgets/x.mpk", "Widget")]
        [InlineData("userlib/a.jar", "Library")]
        [InlineData("App.mpr", "Model index")]
        public void Classify_MendixFolders(string path, string expected)
        {
            var actual = Mendix.MendixService.Classify(path);
            if (expected == "Model" && path == "README.md")
                Assert.Null(actual);
            else
                Assert.Equal(expected, actual);
        }
    }
}
