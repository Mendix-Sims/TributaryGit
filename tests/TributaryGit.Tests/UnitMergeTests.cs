using TributaryGit.Mendix;

using Xunit;
using Xunit.Abstractions;

namespace TributaryGit.Tests
{
    public class UnitMergeTests
    {
        private readonly ITestOutputHelper _output;
        public UnitMergeTests(ITestOutputHelper output) => _output = output;

        private static readonly Guid PageId = Guid.Parse("7a0c4d7e-2222-4a5b-9c3d-000000000001");
        private static readonly Guid A = Guid.Parse("7a0c4d7e-2222-4a5b-9c3d-00000000000a");
        private static readonly Guid B = Guid.Parse("7a0c4d7e-2222-4a5b-9c3d-00000000000b");
        private static readonly Guid C = Guid.Parse("7a0c4d7e-2222-4a5b-9c3d-00000000000c");
        private static readonly Guid D = Guid.Parse("7a0c4d7e-2222-4a5b-9c3d-00000000000d");
        private static readonly Guid E = Guid.Parse("7a0c4d7e-2222-4a5b-9c3d-00000000000e");

        private sealed record W(Guid Id, string Name, string Class = "btn", string Caption = "Save");

        private static byte[] Page(string title, params W[] widgets)
        {
            var items = widgets.Select(w => Bson.Element("Forms$ActionButton", w.Id, w.Name).Str("Class", w.Class).Str("CaptionText", w.Caption)).ToArray();
            return Bson.Element("Forms$Page", PageId, "Admin_Overview").Str("Title", title).Arr("Widgets", items).ToBytes();
        }

        private static readonly W[] Base = [new(A, "a"), new(B, "b"), new(C, "c")];

        private static List<(string Name, string Class, string Caption)> Widgets(byte[] bytes)
        {
            var doc = BsonDocument.Parse(bytes);
            return ((List<object>)doc["Widgets"]).OfType<BsonDocument>()
                .Select(w => (w.GetString("Name"), w.GetString("Class"), w.GetString("CaptionText"))).ToList();
        }

        [Fact]
        public void ChangesToDifferentElements_AreBothKept()
        {
            var r = UnitMerge.Merge(Page("T", Base),
                Page("T", new(A, "a", Class: "btn-primary"), new(B, "b"), new(C, "c")),
                Page("T", new(A, "a"), new(B, "b"), new(C, "c", Caption: "Close")));

            Assert.True(r.Success, r.Message);
            Assert.Equal([("a", "btn-primary", "Save"), ("b", "btn", "Save"), ("c", "btn", "Close")], Widgets(r.Merged));
        }

        [Fact]
        public void DifferentPropertiesOfOneElement_AreBothKept()
        {
            var r = UnitMerge.Merge(Page("T", Base),
                Page("T", new(A, "a", Class: "x"), new(B, "b"), new(C, "c")),
                Page("Title 2", new(A, "a", Caption: "y"), new(B, "b"), new(C, "c")));

            Assert.True(r.Success, r.Message);
            Assert.Equal(("a", "x", "y"), Widgets(r.Merged)[0]);
            Assert.Equal("Title 2", BsonDocument.Parse(r.Merged).GetString("Title"));
        }

        [Fact]
        public void SamePropertyChangedDifferently_FailsWithoutWriting()
        {
            var r = UnitMerge.Merge(Page("T", Base),
                Page("T", new(A, "a", Class: "left"), new(B, "b"), new(C, "c")),
                Page("T", new(A, "a", Class: "right"), new(B, "b"), new(C, "c")));

            Assert.False(r.Success);
            Assert.Null(r.Merged);
            Assert.Single(r.Conflicts);
            Assert.Contains("Class", r.Conflicts[0]);
        }

        [Fact]
        public void AdditionsOnBothSidesToAnOrderedList_AreAListOrderConflict()
        {
            var b = Page("T", Base);
            var m = Page("T", new(A, "a"), new(D, "d"), new(B, "b"), new(C, "c"));
            var t = Page("T", new(A, "a"), new(B, "b"), new(C, "c"), new(E, "e"));

            var r = UnitMerge.Merge(b, m, t);
            Assert.False(r.Success);
            var c = Assert.Single(r.Details);
            Assert.Equal("list order", c.Kind);
            Assert.Equal(PageId, c.ElementId);

            // Resolved with Local: Local's list (with d), Server's addition e is not added.
            var mine = UnitMerge.Merge(b, m, t, new Dictionary<Guid, MergeSide> { [PageId] = MergeSide.Mine });
            Assert.True(mine.Success, mine.Message);
            Assert.Equal(["a", "d", "b", "c"], Widgets(mine.Merged).Select(w => w.Name));
        }

        [Fact]
        public void AdditionsOnBothSidesToAnUnorderedList_AreBothKept()
        {
            static byte[] Flow(params Guid[] objects) =>
                Bson.Element("Microflows$Microflow", PageId, "ACT_X")
                    .Doc("ObjectCollection", new Bson().Id("$ID", A).Str("$Type", "Microflows$MicroflowObjectCollection")
                        .Arr("Objects", objects.Select(o => Bson.Element("Microflows$ActionActivity", o)).ToArray())).ToBytes();

            var r = UnitMerge.Merge(Flow(B), Flow(B, D), Flow(B, E));
            Assert.True(r.Success, r.Message);
            var objects = ((List<object>)((BsonDocument)BsonDocument.Parse(r.Merged)["ObjectCollection"])["Objects"]).OfType<BsonDocument>().Select(o => (Guid)o["$ID"]).ToList();
            Assert.Equal([B, D, E], objects);
        }

        [Fact]
        public void DeletionOnOneSide_UnchangedOnTheOther_IsKept()
        {
            var r = UnitMerge.Merge(Page("T", Base),
                Page("T", new(A, "a"), new(C, "c")),
                Page("T", new(A, "a"), new(B, "b"), new(C, "c", Class: "z")));

            Assert.True(r.Success, r.Message);
            Assert.Equal([("a", "btn", "Save"), ("c", "z", "Save")], Widgets(r.Merged));
        }

        [Fact]
        public void DeletedOnOneSide_ChangedOnTheOther_Fails()
        {
            var r = UnitMerge.Merge(Page("T", Base),
                Page("T", new(A, "a"), new(C, "c")),
                Page("T", new(A, "a"), new(B, "b", Class: "changed"), new(C, "c")));

            Assert.False(r.Success);
            Assert.Contains(r.Conflicts, c => c.Contains("deleted"));
        }

        [Fact]
        public void AConflictResolvedPerElement_UsesThatSideAndKeepsTheRest()
        {
            var b = Page("T", Base);
            var m = Page("T", new(A, "a", Class: "left"), new(B, "b", Caption: "Mine only"), new(C, "c"));
            var t = Page("T", new(A, "a", Class: "right", Caption: "Theirs caption"), new(B, "b"), new(C, "c", Class: "Theirs only"));

            Assert.False(UnitMerge.Merge(b, m, t).Success);

            var useTheirs = UnitMerge.Merge(b, m, t, new Dictionary<Guid, MergeSide> { [A] = MergeSide.Theirs });
            Assert.True(useTheirs.Success, useTheirs.Message);
            Assert.Equal([("a", "right", "Theirs caption"), ("b", "btn", "Mine only"), ("c", "Theirs only", "Save")], Widgets(useTheirs.Merged));

            var useMine = UnitMerge.Merge(b, m, t, new Dictionary<Guid, MergeSide> { [A] = MergeSide.Mine });
            Assert.True(useMine.Success, useMine.Message);
            Assert.Equal([("a", "left", "Save"), ("b", "btn", "Mine only"), ("c", "Theirs only", "Save")], Widgets(useMine.Merged));
        }

        [Fact]
        public void AChoiceOnANonConflictingElement_OverridesTheOtherSidesChange()
        {
            // Mine only changed the title; theirs only changed button a. Choosing Mine for a undoes their change to it.
            var b = Page("T", Base);
            var t = Page("T", new(A, "a", Class: "theirs"), new(B, "b"), new(C, "c"));
            var r = UnitMerge.Merge(b, Page("T2", Base), t, new Dictionary<Guid, MergeSide> { [A] = MergeSide.Mine });
            Assert.True(r.Success, r.Message);
            Assert.Equal("btn", Widgets(r.Merged)[0].Class);
            Assert.Equal("T2", BsonDocument.Parse(r.Merged).GetString("Title"));
        }

        [Fact]
        public void DeletedVersusChanged_ResolvedEitherWay()
        {
            var b = Page("T", Base);
            var m = Page("T", new(A, "a"), new(C, "c"));                                   // mine deleted B
            var t = Page("T", new(A, "a"), new(B, "b", Class: "changed"), new(C, "c"));   // theirs changed B

            var keepDeletion = UnitMerge.Merge(b, m, t, new Dictionary<Guid, MergeSide> { [B] = MergeSide.Mine });
            Assert.True(keepDeletion.Success, keepDeletion.Message);
            Assert.Equal(["a", "c"], Widgets(keepDeletion.Merged).Select(w => w.Name));

            var keepChange = UnitMerge.Merge(b, m, t, new Dictionary<Guid, MergeSide> { [B] = MergeSide.Theirs });
            Assert.True(keepChange.Success, keepChange.Message);
            Assert.Equal([("a", "btn", "Save"), ("b", "changed", "Save"), ("c", "btn", "Save")], Widgets(keepChange.Merged));

            // and the other way round (the skeleton side is the one that deleted)
            var t2 = Page("T", new(A, "a"), new(C, "c", Class: "x"));                       // theirs deleted B
            var m2 = Page("T", new(A, "a"), new(B, "b", Class: "mine"), new(C, "c"));      // mine changed B
            var keepMine = UnitMerge.Merge(b, m2, t2, new Dictionary<Guid, MergeSide> { [B] = MergeSide.Mine });
            Assert.True(keepMine.Success, keepMine.Message);
            Assert.Equal([("a", "btn", "Save"), ("b", "mine", "Save"), ("c", "x", "Save")], Widgets(keepMine.Merged));
        }

        [Fact]
        public void TheBand_FollowsTheChoices()
        {
            var b = Page("T", Base);
            var m = Page("T", new(A, "a", Class: "left"), new(B, "b"), new(C, "c"));
            var t = Page("T", new(A, "a", Class: "right"), new(B, "b"), new(C, "c", Caption: "z"));
            var view = ModelConflict.Compute(BsonDocument.Parse(b), BsonDocument.Parse(m), BsonDocument.Parse(t), "Page", "Mine", "Theirs", b, m, t);
            view.ShowVisualChanges = true;

            Assert.False(view.IsResolved);
            Assert.True(view.IsUnresolved);
            Assert.Contains("1 of 1 conflict(s) left", view.BandText);

            // Interactive merge: the conflict group is selected first; resolving it makes the band green.
            var group = Assert.Single(view.Groups);
            var a = group.Target;
            Assert.Equal(A, a.Id);
            Assert.False(view.CanResolveSelected);
            view.EnterInteractive();
            Assert.Same(group, view.SelectedItem);
            Assert.True(view.CanResolveSelected);
            view.ResolveSelected(MergeSide.Theirs);
            Assert.True(view.IsResolved);
            Assert.Equal(MergeSide.Theirs, view.Choices()[A]);
            Assert.True(group.ShowCheck);

            view.Cancel();
            Assert.Null(a.Choice);
            Assert.False(view.IsResolved);
            Assert.False(view.IsInteractive);

            view.ResolveAllConflicts(MergeSide.Mine);
            Assert.True(view.IsResolved);
            Assert.Equal(MergeSide.Mine, a.Choice);
        }

        private static readonly Guid GridId = Guid.Parse("7a0c4d7e-2222-4a5b-9c3d-0000000000f1");
        private static readonly Guid BoxA = Guid.Parse("7a0c4d7e-2222-4a5b-9c3d-0000000000f2");
        private static readonly Guid BoxB = Guid.Parse("7a0c4d7e-2222-4a5b-9c3d-0000000000f3");

        /// <summary>Page with containers; <paramref name="gridIn"/> says which one holds the grid (null = none).</summary>
        private static byte[] Moves(Guid? gridIn, string gridClass, bool withB)
        {
            Bson Grid() => Bson.Element("Forms$DataGrid", GridId, "dataGrid2_1").Str("Class", gridClass);
            Bson Box(Guid id, string name) => Bson.Element("Forms$DivContainer", id, name).Arr("Widgets", gridIn == id ? [Grid()] : []);
            var widgets = new List<Bson> { Box(BoxA, "layoutGrid4") };
            if (withB)
                widgets.Add(Box(BoxB, "customDataGrid2_1"));
            return Bson.Element("Forms$Page", PageId, "P").Arr("Widgets", widgets.ToArray()).ToBytes();
        }

        private static (string Parent, string Class) WhereIsGrid(byte[] page)
        {
            foreach (var box in ((List<object>)BsonDocument.Parse(page)["Widgets"]).OfType<BsonDocument>())
            {
                var grid = ((List<object>)box["Widgets"]).OfType<BsonDocument>().FirstOrDefault();
                if (grid != null)
                    return (box.GetString("Name"), grid.GetString("Class"));
            }
            return (null, null);
        }

        [Fact]
        public void MovedIntoANewContainer_ChangedOnTheOtherSide_KeepsBoth()
        {
            // Local moves the grid into a container it adds; Server changes the grid where it was.
            var r = UnitMerge.Merge(Moves(BoxA, "x", false), Moves(BoxB, "x", true), Moves(BoxA, "server", false));
            Assert.True(r.Success, r.Message + string.Join("; ", r.Conflicts));
            Assert.Equal(("customDataGrid2_1", "server"), WhereIsGrid(r.Merged));
        }

        [Fact]
        public void MovedBetweenExistingLists_ChangedOnTheOtherSide_KeepsBoth()
        {
            var r = UnitMerge.Merge(Moves(BoxA, "x", true), Moves(BoxA, "server", true), Moves(BoxB, "x", true));
            Assert.True(r.Success, r.Message + string.Join("; ", r.Conflicts));
            Assert.Equal(("customDataGrid2_1", "server"), WhereIsGrid(r.Merged));
        }

        [Fact]
        public void MovedToDifferentPlacesOnBothSides_IsNotMergedSilently()
        {
            var b = Bson.Element("Forms$Page", PageId, "P").Arr("Widgets",
                Bson.Element("Forms$DivContainer", BoxA, "a").Arr("Widgets", Bson.Element("Forms$DataGrid", GridId, "g")),
                Bson.Element("Forms$DivContainer", BoxB, "b").Arr("Widgets"),
                Bson.Element("Forms$DivContainer", C, "c").Arr("Widgets")).ToBytes();
            var m = Bson.Element("Forms$Page", PageId, "P").Arr("Widgets",
                Bson.Element("Forms$DivContainer", BoxA, "a").Arr("Widgets"),
                Bson.Element("Forms$DivContainer", BoxB, "b").Arr("Widgets", Bson.Element("Forms$DataGrid", GridId, "g")),
                Bson.Element("Forms$DivContainer", C, "c").Arr("Widgets")).ToBytes();
            var t = Bson.Element("Forms$Page", PageId, "P").Arr("Widgets",
                Bson.Element("Forms$DivContainer", BoxA, "a").Arr("Widgets"),
                Bson.Element("Forms$DivContainer", BoxB, "b").Arr("Widgets"),
                Bson.Element("Forms$DivContainer", C, "c").Arr("Widgets", Bson.Element("Forms$DataGrid", GridId, "g"))).ToBytes();
            Assert.False(UnitMerge.Merge(b, m, t).Success);
        }

        [Fact]
        public void ReorderedOnBothSidesDifferently_Fails()
        {
            var r = UnitMerge.Merge(Page("T", Base),
                Page("T", new(B, "b"), new(A, "a"), new(C, "c")),
                Page("T", new(A, "a"), new(C, "c"), new(B, "b")));

            Assert.False(r.Success);
        }

        [Fact]
        public void ReorderedOnOneSide_IsKept()
        {
            var r = UnitMerge.Merge(Page("T", Base),
                Page("T", new(C, "c"), new(A, "a"), new(B, "b")),
                Page("T", new(A, "a", Class: "q"), new(B, "b"), new(C, "c")));

            Assert.True(r.Success, r.Message);
            Assert.Equal([("c", "btn", "Save"), ("a", "q", "Save"), ("b", "btn", "Save")], Widgets(r.Merged));
        }

        [Fact]
        public void UnchangedParts_AreCopiedByteForByte()
        {
            var basePage = Page("T", Base);
            var mine = Page("T", new(A, "a", Class: "x"), new(B, "b"), new(C, "c"));
            var r = UnitMerge.Merge(basePage, mine, basePage);
            Assert.True(r.Success);
            Assert.Equal(mine, r.Merged);
            Assert.Equal(basePage, UnitMerge.Rewrite(basePage));
        }

        /// <summary>A real `git merge` that stops on a page both branches edited: merged, written, index hash updated.</summary>
        [Fact]
        public void ConflictedPageInARealMerge_IsMergedAndTheIndexHashUpdated()
        {
            GitSetup.Ensure();
            using var repo = new TempRepo();
            var rel = MendixProject.UnitRelPath(PageId);
            var full = Path.Combine(repo.Path, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            static string H(byte[] b) => Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(b));
            void Write(byte[] page)
            {
                File.WriteAllBytes(full, page);
                File.WriteAllBytes(Path.Combine(repo.Path, "App.mpr"), MprBuilder.Build("10.24.26", [new(PageId, Guid.Empty, "Documents", H(page))]));
            }

            Write(Page("T", Base));
            repo.Git("add -A");
            repo.Git("commit -q -m base");

            repo.Git("checkout -q -b feature");
            File.WriteAllBytes(full, Page("T", new(A, "a", Class: "btn-primary"), new(B, "b"), new(C, "c"))); // like Studio Pro: index left as is
            repo.Git("commit -q -am feature");

            repo.Git("checkout -q main");
            Write(Page("T", new(A, "a"), new(B, "b"), new(C, "c", Caption: "Close")));
            repo.Git("commit -q -am main");
            MendixProject.Detect(repo.Path);

            Assert.ThrowsAny<Exception>(() => repo.Git("merge --no-commit feature"));
            Assert.Contains(rel, repo.Git("diff --name-only --diff-filter=U"));

            var (result, toStage) = ConflictAutoResolver.MergeUnit(repo.Path, rel, "App.mpr");

            Assert.True(result.Success, result.Message);
            Assert.Equal([rel, "App.mpr"], toStage);
            var merged = File.ReadAllBytes(full);
            Assert.Equal([("a", "btn-primary", "Save"), ("b", "btn", "Save"), ("c", "btn", "Close")], Widgets(merged));
            Assert.Equal(H(merged), MprReader.Parse(File.ReadAllBytes(Path.Combine(repo.Path, "App.mpr"))).Units[PageId].ContentsHash);
        }

        /// <summary>
        ///     Opt-in, read-only: TRIBUTARYGIT_CONFLICT_REPO=&lt;repo with a merge in progress&gt; analyses every conflicted
        ///     model document in memory (index stages only; nothing is written).
        /// </summary>
        [Fact]
        public void RealMerge_AllConflictedDocuments()
        {
            var repo = Environment.GetEnvironmentVariable("TRIBUTARYGIT_CONFLICT_REPO");
            if (string.IsNullOrEmpty(repo))
            {
                _output.WriteLine("TRIBUTARYGIT_CONFLICT_REPO not set - skipped");
                return;
            }

            GitSetup.Ensure();
            var psi = new System.Diagnostics.ProcessStartInfo(Native.OS.GitExecutable, "ls-files -u -z") { WorkingDirectory = repo, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
            using var p = System.Diagnostics.Process.Start(psi)!;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            var paths = ModelMergeSides.DocumentsChangedOnBothSides(repo);
            Assert.NotNull(paths);

            int auto = 0, conflicts = 0, failed = 0;
            foreach (var path in paths)
            {
                var view = ModelConflict.Create(repo, path, "Local", "Server");
                if (view == null)
                {
                    _output.WriteLine($"?? {path}: not readable");
                    failed++;
                    continue;
                }
                view.ShowVisualChanges = true;
                var r = UnitMerge.Merge(view.BaseBytes, view.MineBytes, view.TheirsBytes);
                var state = r.Success ? "AUTO" : "CONFLICT";
                if (r.Success) auto++; else conflicts++;
                var sides = $"{(view.BaseBytes == null ? "-" : "B")}{(view.MineBytes == null ? "-" : "M")}{(view.TheirsBytes == null ? "-" : "T")}";
                _output.WriteLine($"{state,-8} {sides} {view.Title} | view: {view.ConflictCount} conflict(s), {view.AcceptedCount} accepted");
                var match = Environment.GetEnvironmentVariable("TRIBUTARYGIT_MATCH");
                if (!string.IsNullOrEmpty(match) && System.Text.RegularExpressions.Regex.IsMatch(view.Title, match))
                {
                    foreach (var item in view.Items.Take(40))
                    {
                        if (item is ModelConflictGroup g)
                            _output.WriteLine($"             ▽ {g.Title}");
                        else if (item is ModelConflictElement x)
                            _output.WriteLine($"                {x.Element} | local {x.MineText} | server {x.TheirsText}{(x.IsConflict ? " | " + x.Reason + " | " + string.Join("; ", x.AllProperties.Where(p => p.IsConflict).Take(2).Select(p => $"{p.Property}: {p.Original} → {p.Mine} / {p.Theirs}")) : "")}");
                    }
                }
                foreach (var e in view.AllElements.Where(e => e.IsConflict).Take(4))
                    _output.WriteLine($"           view conflict: {e.Element} [{e.Location}] {e.Reason}: {string.Join("; ", e.AllProperties.Where(x => x.IsConflict).Take(2).Select(x => x.Property))}");
                foreach (var c in r.Conflicts.Take(4))
                    _output.WriteLine($"           engine: {c}");
                if (!r.Success && r.Conflicts.Count == 0)
                    _output.WriteLine($"           engine: {r.Message}");
            }
            _output.WriteLine($"TOTAL {paths.Count}: {auto} merge automatically, {conflicts} need a choice, {failed} unreadable");
        }

        /// <summary>
        ///     Opt-in, WRITES to the repo: TRIBUTARYGIT_LIVE_UNIT="&lt;disposable repo&gt;|&lt;conflicted unit&gt;" saves the merged
        ///     document while Studio Pro has the app open and asks Studio Pro to synchronize (the TributaryGit Save path).
        /// </summary>
        [Fact]
        public async Task Live_SaveWhileStudioProIsOpen()
        {
            var spec = Environment.GetEnvironmentVariable("TRIBUTARYGIT_LIVE_UNIT");
            if (string.IsNullOrEmpty(spec))
                return;

            GitSetup.Ensure();
            var parts = spec.Split('|');
            var project = MendixProject.Detect(parts[0]);
            Assert.NotNull(project);

            var (result, toStage) = ConflictAutoResolver.MergeUnit(parts[0], parts[1], project.MprRelPath);
            _output.WriteLine($"merge: {result.Success} {result.Message}; stage: {string.Join(", ", toStage)}");
            Assert.True(result.Success);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var sync = await StudioProBridge.SyncAppDirectoryAsync(project.MprFullPath, "UAT");
            _output.WriteLine($"Studio Pro sync: {sync} after {sw.Elapsed.TotalSeconds:0.0}s");
        }

        /// <summary>Opt-in, read-only: how Studio Pro records a merge in progress in the .mpr (on a copy).</summary>
        [Fact]
        public void RealMerge_StudioProConflictInfo()
        {
            var repo = Environment.GetEnvironmentVariable("TRIBUTARYGIT_CONFLICT_REPO");
            if (string.IsNullOrEmpty(repo))
                return;

            var mpr = Directory.GetFiles(repo, "*.mpr").First();

            MendixProject.Detect(repo);
            var conflicted = StudioProConflicts.Read(mpr);
            var changes = new List<Models.Change>();
            StudioProConflicts.Apply(repo, Path.Combine(repo, ".git"), changes);
            _output.WriteLine($"Studio Pro conflicted documents: {conflicted.Count}; shown as conflicts: {changes.Count(c => c.IsConflicted)}");
            Assert.Equal(conflicted.Count, changes.Count(c => c.IsConflicted));
            var copy = Path.Combine(Path.GetTempPath(), $"tg-mpr-{Guid.NewGuid():N}.sqlite");
            File.WriteAllBytes(copy, MprReader.ReadShared(mpr));
            try
            {
                using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={copy};Mode=ReadOnly;Pooling=False");
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT name, sql FROM sqlite_master WHERE type='table'";
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                        _output.WriteLine($"TABLE {r.GetString(0)}: {r.GetValue(1)}");
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT UnitID, ContainmentName, TreeConflict, ContentsConflicts FROM Unit WHERE TreeConflict <> 0 OR (ContentsConflicts IS NOT NULL AND length(ContentsConflicts) > 0)";
                    using var r = cmd.ExecuteReader();
                    var n = 0;
                    while (r.Read())
                    {
                        var id = new Guid((byte[])r.GetValue(0));
                        var cc = r.IsDBNull(3) ? "" : r.GetValue(3) is byte[] b ? $"<{b.Length} bytes> {Convert.ToHexString(b.AsSpan(0, Math.Min(48, b.Length)))}" : r.GetValue(3).ToString();
                        if (n++ < 12)
                            _output.WriteLine($"UNIT {id} {r.GetValue(1)} tree={r.GetValue(2)} contents={(cc.Length > 400 ? cc[..400] : cc)}");
                    }
                    _output.WriteLine($"{n} unit(s) with conflict info");
                }
                foreach (var t in new[] { "_MetaData", "_Transaction" })
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $"SELECT * FROM {t}";
                    try
                    {
                        using var r = cmd.ExecuteReader();
                        while (r.Read())
                            _output.WriteLine($"{t}: {string.Join(" | ", Enumerable.Range(0, r.FieldCount).Select(i => $"{r.GetName(i)}={r.GetValue(i)}"))}");
                    }
                    catch (Exception e) { _output.WriteLine($"{t}: {e.Message}"); }
                }
            }
            finally
            {
                File.Delete(copy);
            }
        }

        /// <summary>Opt-in, read-only: every .mxunit in the real apps survives a full rewrite byte for byte.</summary>
        [Fact]
        public void RealUnits_RoundTripExactly()
        {
            var root = Environment.GetEnvironmentVariable("TRIBUTARYGIT_MENDIX_APPS");
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                _output.WriteLine("TRIBUTARYGIT_MENDIX_APPS not set - skipped");
                return;
            }

            var count = 0;
            foreach (var dir in Directory.GetDirectories(root))
            {
                var contents = Path.Combine(dir, "mprcontents");
                if (!Directory.Exists(contents))
                    continue;
                foreach (var file in Directory.EnumerateFiles(contents, "*.mxunit", SearchOption.AllDirectories))
                {
                    var bytes = File.ReadAllBytes(file);
                    Assert.True(UnitMerge.Rewrite(bytes).AsSpan().SequenceEqual(bytes), file);
                    count++;
                }
            }
            _output.WriteLine($"{count} units round-tripped exactly");
        }

        /// <summary>Opt-in, read-only: TRIBUTARYGIT_CONFLICT_UNIT="&lt;repo&gt;|&lt;path&gt;" merges a real conflicted unit in memory.</summary>
        [Fact]
        public void RealConflictedUnit_Merges()
        {
            var spec = Environment.GetEnvironmentVariable("TRIBUTARYGIT_CONFLICT_UNIT");
            if (string.IsNullOrEmpty(spec))
            {
                _output.WriteLine("TRIBUTARYGIT_CONFLICT_UNIT not set - skipped");
                return;
            }

            GitSetup.Ensure();
            var parts = spec.Split('|');
            byte[] b, m, t;
            using (var reader = new BlobReader(parts[0]))
                (b, m, t) = ModelMergeSides.ReadThree(parts[0], reader, parts[1]);

            var r = UnitMerge.Merge(b, m, t);
            _output.WriteLine(r.Message);
            foreach (var c in r.Conflicts)
                _output.WriteLine("  conflict: " + c);
            Assert.True(r.Success);

            // The merged page differs from Mine only where Theirs changed, and from Theirs only where Mine changed.
            var merged = BsonDocument.Parse(r.Merged);
            var vsMine = StructuredDiff.Compute(BsonDocument.Parse(m), merged, null, null, "x", "a", "b");
            var vsTheirs = StructuredDiff.Compute(BsonDocument.Parse(t), merged, null, null, "x", "a", "b");
            vsMine.ShowVisualChanges = true;
            vsTheirs.ShowVisualChanges = true;
            var view = ModelConflict.Compute(BsonDocument.Parse(b), BsonDocument.Parse(m), BsonDocument.Parse(t), "x", "Mine", "Theirs");
            view.ShowVisualChanges = true;
            var mineKeys = view.AllElements.Where(e => !string.IsNullOrEmpty(e.MineStatus)).Select(e => e.Key).ToHashSet();
            var theirsKeys = view.AllElements.Where(e => !string.IsNullOrEmpty(e.TheirsStatus)).Select(e => e.Key).ToHashSet();
            _output.WriteLine($"merged vs mine: {string.Join(", ", vsMine.Elements.Select(e => e.Element))}");
            _output.WriteLine($"merged vs theirs: {string.Join(", ", vsTheirs.Elements.Select(e => e.Element))}");
            Assert.All(vsMine.Elements, e => Assert.Contains(e.Key, theirsKeys));
            Assert.All(vsTheirs.Elements, e => Assert.Contains(e.Key, mineKeys));
            Assert.NotEmpty(vsMine.Elements);
            Assert.NotEmpty(vsTheirs.Elements);
        }
    }
}
