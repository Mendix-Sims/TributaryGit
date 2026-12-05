using TributaryGit.Mendix;

using Xunit;
using Xunit.Abstractions;

namespace TributaryGit.Tests
{
    /// <summary>The Studio Pro-style conflict view: conflict groups from the merge engine, accepted changes, interactive merge.</summary>
    public class ModelConflictTests
    {
        private readonly ITestOutputHelper _output;
        public ModelConflictTests(ITestOutputHelper output) => _output = output;

        private static readonly Guid PageId = Guid.Parse("6f0c4d7e-1111-4a5b-9c3d-000000000001");
        private static readonly Guid ButtonA = Guid.Parse("6f0c4d7e-1111-4a5b-9c3d-000000000002");
        private static readonly Guid ButtonB = Guid.Parse("6f0c4d7e-1111-4a5b-9c3d-000000000003");
        private static readonly Guid TextC = Guid.Parse("6f0c4d7e-1111-4a5b-9c3d-000000000004");
        private static readonly Guid EnumId = Guid.Parse("6f0c4d7e-1111-4a5b-9c3d-0000000000e0");

        private static byte[] Page(string aClass = "btn", string aCaption = "Save", string bClass = "btn", string text = "Hello", bool withText = true, string title = "Overview", double x = 0)
        {
            var widgets = new List<Bson>
            {
                Bson.Element("Forms$ActionButton", ButtonA, "actionButton1").Str("Class", aClass).Str("CaptionText", aCaption).Double("RelativeMiddlePoint", x),
                Bson.Element("Forms$ActionButton", ButtonB, "actionButton2").Str("Class", bClass),
            };
            if (withText)
                widgets.Add(Bson.Element("Forms$DynamicText", TextC, "text1").Str("Content", text));

            return Bson.Element("Forms$Page", PageId, "Admin_Overview").Str("Title", title).Arr("Widgets", widgets.ToArray()).ToBytes();
        }

        private static ModelConflict View(byte[] b, byte[] m, byte[] t)
        {
            var c = ModelConflict.Compute(BsonDocument.Parse(b), BsonDocument.Parse(m), BsonDocument.Parse(t), "Page 'Admin_Overview'", "Local branch", "Server", b, m, t);
            c.ShowVisualChanges = true;
            return c;
        }

        [Fact]
        public void ChangesToDifferentElements_AreAcceptedChanges()
        {
            var c = View(Page(), Page(aClass: "btn-primary"), Page(text: "Hi"));

            Assert.Equal(0, c.ConflictCount);
            Assert.True(c.IsResolved);
            Assert.Contains(c.AllElements, e => e.Element.Contains("actionButton1") && e.MineStatus == "Modified" && e.TheirsStatus == "");
            Assert.Contains(c.AllElements, e => e.Element.Contains("text1") && e.MineStatus == "" && e.TheirsStatus == "Modified");
            Assert.IsType<ModelConflictGroup>(c.Items[0]);
            Assert.Equal("Accepted changes", ((ModelConflictGroup)c.Items[0]).Title);
        }

        [Fact]
        public void DifferentPropertiesOfTheSameElement_AreNotAConflict()
        {
            var c = View(Page(), Page(aClass: "btn-primary"), Page(aCaption: "Store"));

            Assert.Equal(0, c.ConflictCount);
            var button = Assert.Single(c.AllElements);
            Assert.Equal(("Modified", "Modified"), (button.MineStatus, button.TheirsStatus));
            var cls = Assert.Single(button.AllProperties, p => p.Property == "Class");
            Assert.Equal(("btn", "btn-primary", "btn"), (cls.Original, cls.Mine, cls.Theirs));
        }

        [Fact]
        public void SamePropertyChangedDifferently_IsConflictNumberOne()
        {
            var c = View(Page(), Page(bClass: "btn-left"), Page(bClass: "btn-right"));

            var group = Assert.Single(c.Groups);
            Assert.Equal("Conflict #1", group.Title);
            Assert.Equal(ButtonB, group.Target.Id);
            Assert.True(group.Target.IsConflict);
            Assert.Same(group, c.Items[0]);
            Assert.Same(group.Target, c.Items[1]);
            Assert.Same(group, c.SelectedItem);
            Assert.Same(group.Target, c.SelectedElement);
            var cls = Assert.Single(c.Properties);
            Assert.Equal(("btn", "btn-left", "btn-right"), (cls.Original, cls.Mine, cls.Theirs));
            Assert.False(c.IsResolved);
        }

        [Fact]
        public void ComparisonPane_ShowsFullValuesWithChangedLinesMarked()
        {
            var p = new ModelConflictProperty
            {
                Property = "Expression",
                Original = "$a = 1 ⏎ and ⏎ $b = 2",
                Mine = "$a = 1 ⏎ and ⏎ $b = 3",
                Theirs = "$a = 1 ⏎ and ⏎ $b = 2 ⏎ and ⏎ $c = 4",
            };

            Assert.Equal(["$a = 1", "and", "$b = 2"], p.OriginalLines.Select(l => l.Text));
            Assert.Equal([false, false, true], p.MineLines.Select(l => l.IsChanged));
            Assert.Equal([false, false, false, false, true], p.TheirsLines.Select(l => l.IsChanged));
        }

        [Fact]
        public void Activities_AreFoundInStudioProByTheirOutputVariable()
        {
            var flowId = Guid.NewGuid();
            var activityId = Guid.NewGuid();
            byte[] Flow(bool withActivity)
            {
                var objects = new List<Bson>();
                if (withActivity)
                    objects.Add(new Bson().Id("$ID", activityId).Str("$Type", "Microflows$ActionActivity").Str("Caption", "Activity").Bool("AutoGenerateCaption", true)
                        .Doc("Action", new Bson().Id("$ID", Guid.NewGuid()).Str("$Type", "Microflows$CreateChangeAction").Str("Entity", "AdminMasterData.History").Str("VariableName", "NewHistory_1")));
                return Bson.Element("Microflows$Microflow", flowId, "ACT_Log").Doc("ObjectCollection",
                    new Bson().Id("$ID", Guid.NewGuid()).Str("$Type", "Microflows$MicroflowObjectCollection").Arr("Objects", objects.ToArray())).ToBytes();
            }

            var b = Flow(false);
            var m = Flow(true);
            var c = ModelConflict.Compute(BsonDocument.Parse(b), BsonDocument.Parse(m), BsonDocument.Parse(b), "Microflow", "Local branch", "Server", b, m, b);
            var activity = Assert.Single(c.AllElements, e => e.Id == activityId);
            Assert.Equal("NewHistory_1", activity.FindKey);
            Assert.Contains("AdminMasterData.History → $NewHistory_1", activity.Element);
        }

        [Fact]
        public void LayoutOnlyCollisions_AreNotConflicts()
        {
            var c = View(Page(), Page(x: 10), Page(x: 20));
            Assert.Equal(0, c.ConflictCount);
            Assert.True(c.IsResolved);
        }

        [Fact]
        public void DeletedOnOneSide_ChangedOnTheOther_IsAConflict()
        {
            var c = View(Page(), Page(withText: false), Page(text: "Changed"));

            var group = Assert.Single(c.Groups);
            Assert.Equal(TextC, group.Target.Id);
            Assert.Equal("Deleted", group.Target.MineStatus);
            Assert.Equal("Modified", group.Target.TheirsStatus);
        }

        [Fact]
        public void BothSidesAddingToAnOrderedList_IsAListOrderConflict()
        {
            static byte[] Enum(params (Guid Id, string Name)[] values) =>
                Bson.Element("Enumerations$Enumeration", EnumId, "ENU_NestingLogic")
                    .Arr("Values", values.Select(v => Bson.Element("Enumerations$EnumerationValue", v.Id, v.Name)).ToArray()).ToBytes();

            var v1 = (Guid.NewGuid(), "Assembly_Priority");
            var v2 = (Guid.NewGuid(), "Hole_Cut_Priority");
            var b = Enum(v1, v2);
            var m = Enum(v1, v2, (Guid.NewGuid(), "Saw_Spacer_Cutting"));
            var t = Enum(v1, v2, (Guid.NewGuid(), "Saw_Spacer_Cutting"));

            var c = ModelConflict.Compute(BsonDocument.Parse(b), BsonDocument.Parse(m), BsonDocument.Parse(t), "Enumeration", "Local branch", "Server", b, m, t);
            var group = Assert.Single(c.Groups);
            Assert.Equal("Conflict #1 (list order)", group.Title);
            Assert.Equal(EnumId, group.Target.Id);

            // The list itself is shown, numbered by the original positions; + = added on that side.
            var list = Assert.Single(group.Target.AllProperties, p => p.Property == "Values");
            Assert.Equal("1. Enumeration value 'Assembly_Priority'\n2. Enumeration value 'Hole_Cut_Priority'", list.Original);
            Assert.EndsWith("+. Enumeration value 'Saw_Spacer_Cutting'", list.Mine);
            Assert.EndsWith("+. Enumeration value 'Saw_Spacer_Cutting'", list.Theirs);
            Assert.Contains("Values", group.Target.Reason);

            // Resolving with one side keeps that side's list: one Saw_Spacer_Cutting, not two.
            c.EnterInteractive();
            c.ResolveSelected(MergeSide.Theirs);
            Assert.True(c.IsResolved);
            var merged = UnitMerge.Merge(b, m, t, c.Choices());
            Assert.True(merged.Success, merged.Message);
            var values = ((List<object>)BsonDocument.Parse(merged.Merged)["Values"]).OfType<BsonDocument>().Select(v => v.GetString("Name")).ToList();
            Assert.Equal(["Assembly_Priority", "Hole_Cut_Priority", "Saw_Spacer_Cutting"], values);
        }

        [Fact]
        public void ListOrderConflict_InAPartOfTheElement_ShowsTheList()
        {
            // Data grid › Control bar › New buttons: the list sits in a part of the grid, not on the grid itself.
            var gridId = Guid.NewGuid();
            var (n, v, m) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            byte[] Doc(params (Guid Id, string Caption)[] buttons) =>
                Bson.Element("Forms$Page", PageId, "P").Arr("Widgets",
                    Bson.Element("Forms$DataGrid", gridId, "grid4").Doc("ControlBar",
                        new Bson().Id("$ID", Guid.NewGuid()).Str("$Type", "Forms$GridControlBar")
                            .Arr("NewButtons", buttons.Select(b => Bson.Element("Forms$GridActionButton", b.Id, b.Caption)).ToArray()))).ToBytes();

            var b = Doc((n, "New"), (m, "Manage"), (v, "View"));
            var mine = Doc((n, "New"), (v, "View"), (m, "Manage"), (Guid.NewGuid(), "History"));
            var theirs = Doc((n, "New"), (v, "View"), (m, "Manage"), (Guid.NewGuid(), "History"));

            var c = ModelConflict.Compute(BsonDocument.Parse(b), BsonDocument.Parse(mine), BsonDocument.Parse(theirs), "Page", "Local branch", "Server", b, mine, theirs);
            var group = Assert.Single(c.Groups);
            Assert.Equal(gridId, group.Target.Id);
            var list = Assert.Single(group.Target.AllProperties, p => p.Property.EndsWith("New buttons", StringComparison.Ordinal));
            Assert.Equal("Grid control bar › New buttons", list.Property);
            Assert.Contains("1. Grid action button 'New'", list.Original);
            Assert.Contains("3. Grid action button 'View'", list.Mine);
            Assert.Contains("+. Grid action button 'History'", list.Theirs);

            // Buttons also show their caption (English first).
            static Bson Caption(string en, string nl) => new Bson().Id("$ID", Guid.NewGuid()).Str("$Type", "Forms$ClientTemplate").Doc("Template",
                new Bson().Id("$ID", Guid.NewGuid()).Str("$Type", "Texts$Text").Arr("Items",
                    new Bson().Id("$ID", Guid.NewGuid()).Str("$Type", "Texts$Translation").Str("LanguageCode", "nl_NL").Str("Text", nl),
                    new Bson().Id("$ID", Guid.NewGuid()).Str("$Type", "Texts$Translation").Str("LanguageCode", "en_US").Str("Text", en)));
            var button = BsonDocument.Parse(Bson.Element("Forms$ActionButton", Guid.NewGuid(), "actionButton15").Doc("CaptionTemplate", Caption("New", "Nieuw")).ToBytes());
            Assert.Contains("Button 'actionButton15' \"New\"", StructuredDiff.ElementLabels(button).Values);
        }

        [Fact]
        public void AnElementChoice_DecidesItsOwnPropertiesButNestedElementsStillMerge()
        {
            // Container with a nested button: Local changes the container class and the button caption; Server changes
            // the container class differently. Choosing Server for the container keeps Local's button change.
            var containerId = Guid.NewGuid();
            var buttonId = Guid.NewGuid();
            byte[] Doc(string containerClass, string caption) =>
                Bson.Element("Forms$Page", PageId, "P").Arr("Widgets",
                    Bson.Element("Forms$DivContainer", containerId, "container1").Str("Class", containerClass)
                        .Arr("Widgets", Bson.Element("Forms$ActionButton", buttonId, "button1").Str("CaptionText", caption))).ToBytes();

            var b = Doc("a", "Save");
            var m = Doc("local", "Store");
            var t = Doc("server", "Save");
            Assert.False(UnitMerge.Merge(b, m, t).Success);

            var r = UnitMerge.Merge(b, m, t, new Dictionary<Guid, MergeSide> { [containerId] = MergeSide.Theirs });
            Assert.True(r.Success, r.Message);
            var container = ((List<object>)BsonDocument.Parse(r.Merged)["Widgets"]).OfType<BsonDocument>().Single();
            Assert.Equal("server", container.GetString("Class"));
            Assert.Equal("Store", ((List<object>)container["Widgets"]).OfType<BsonDocument>().Single().GetString("CaptionText"));
        }

        [Fact]
        public void TechnicalOnlyChanges_AreReported()
        {
            var b = Page();
            var mine = Bson.Element("Forms$Page", PageId, "Admin_Overview").Str("Title", "Overview")
                .Arr("Widgets",
                    Bson.Element("Forms$ActionButton", ButtonA, "actionButton1").Str("Class", "btn").Str("CaptionText", "Save").Double("RelativeMiddlePoint", 0).Id("TypePointer", Guid.NewGuid()),
                    Bson.Element("Forms$ActionButton", ButtonB, "actionButton2").Str("Class", "btn"),
                    Bson.Element("Forms$DynamicText", TextC, "text1").Str("Content", "Hello")).ToBytes();

            var c = ModelConflict.Compute(BsonDocument.Parse(b), BsonDocument.Parse(mine), BsonDocument.Parse(Page(bClass: "b")), "Page", "Local branch", "Server", b, mine, null);
            Assert.True(c.MineHasTechnicalChangesOnly);
            Assert.Contains("Update all widgets", c.Note);
        }

        /// <summary>
        ///     Opt-in, read-only: TRIBUTARYGIT_CONFLICT_UNIT="&lt;repo&gt;|&lt;mprcontents/..mxunit&gt;" prints the
        ///     conflict view of a real document.
        /// </summary>
        [Fact]
        public void RealConflictedUnit_CanBeCompared()
        {
            var spec = Environment.GetEnvironmentVariable("TRIBUTARYGIT_CONFLICT_UNIT");
            if (string.IsNullOrEmpty(spec))
            {
                _output.WriteLine("TRIBUTARYGIT_CONFLICT_UNIT not set - skipped");
                return;
            }

            GitSetup.Ensure();
            var parts = spec.Split('|');
            var c = ModelConflict.Create(parts[0], parts[1], "Local branch", "Server");
            Assert.NotNull(c);
            c.ShowVisualChanges = true;

            _output.WriteLine(c.Title);
            _output.WriteLine(c.Summary);
            _output.WriteLine(c.BandText);
            foreach (var item in c.Items)
            {
                if (item is ModelConflictGroup g)
                {
                    _output.WriteLine($"▽ {g.Title}");
                    continue;
                }
                var e = (ModelConflictElement)item;
                _output.WriteLine($"   {e.Element} [{e.Location}] local={e.MineText} server={e.TheirsText} {(e.IsConflict ? "CONFLICT: " + e.Reason : "")}");
                foreach (var p in e.AllProperties.Where(p => p.IsConflict || e.IsConflict).Take(6))
                    _output.WriteLine($"      {p.Property}: '{Short(p.Original)}' | local '{Short(p.Mine)}' | server '{Short(p.Theirs)}'");
            }
        }

        /// <summary>
        ///     Opt-in, drives a running Studio Pro (navigation only): TRIBUTARYGIT_LIVE_SHOW="&lt;repo&gt;|&lt;unit path&gt;|&lt;part of
        ///     the element label&gt;" shows that element via Studio Pro's Changes pane, as double-click in the conflict view does.
        /// </summary>
        [Fact]
        public async Task Live_ShowElementInStudioPro()
        {
            var spec = Environment.GetEnvironmentVariable("TRIBUTARYGIT_LIVE_SHOW");
            if (string.IsNullOrEmpty(spec))
                return;

            GitSetup.Ensure();
            var parts = spec.Split('|');
            var view = ModelConflict.Create(parts[0], parts[1], "Local branch", "Server");
            Assert.NotNull(view);
            view.ShowVisualChanges = true;
            var element = view.AllElements.First(e => e.Element.StartsWith(parts[2], StringComparison.Ordinal));
            var hint = view.ChangesHint(element);
            _output.WriteLine($"element: {element.Element} | hint: local={hint.Local} server={hint.Server} quoted=[{hint.Quoted}] contains=[{hint.Contains}] kind=[{hint.Kind}] ordinal={hint.Ordinal}");
            _output.WriteLine($"document: {view.ChangesPaneItem} [{view.ChangesPaneModule}] open={hint.Open}");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var r = await StudioProBridge.ShowInChangesPaneAsync(MendixProject.Detect(parts[0]).MprFullPath, "FABS-3049/New_Datagrid2", view.ChangesPaneItem, view.ChangesPaneModule, hint);
            _output.WriteLine($"result: {r} in {watch.Elapsed.TotalSeconds:0.0} s");
        }

        private static string Short(string s) => s.Length > 60 ? s[..60] + "…" : s;
    }
}
