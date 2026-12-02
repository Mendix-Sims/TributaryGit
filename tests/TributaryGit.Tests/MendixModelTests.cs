using TributaryGit.Mendix;

using Xunit;

namespace TributaryGit.Tests
{
    public class MendixModelTests
    {
        [Fact]
        public void Bson_ParsesMendixUnit_AndReadsTypeNameAndGuid()
        {
            var id = Guid.NewGuid();
            var doc = BsonDocument.Parse(Bson.Element("Forms$Page", id, "Popup1").Bool("Excluded", false).ToBytes());

            Assert.Equal("Forms$Page", doc.GetString("$Type"));
            Assert.Equal("Popup1", doc.GetString("Name"));
            Assert.Equal(id, (Guid)doc["$ID"]);
            Assert.Contains("Excluded: false", doc.ToReadableText());
            Assert.DoesNotContain("$ID", doc.ToReadableText()); // regenerated ids are hidden from the text diff
        }

        [Theory]
        [InlineData("Microflows$Microflow", "Microflow")]
        [InlineData("DomainModels$DomainModel", "Domain model")]
        [InlineData("Projects$ModuleImpl", "Module")]
        [InlineData("Forms$Page", "Page")]
        [InlineData("", "Unit")]
        public void FriendlyType_MatchesStudioProWording(string type, string expected)
        {
            Assert.Equal(expected, MendixProject.FriendlyType(type));
        }

        [Fact]
        public void UnitPaths_RoundTrip()
        {
            var id = Guid.Parse("014c3155-4976-4d12-9f36-21b1f428d4e2");
            var path = MendixProject.UnitRelPath(id);
            Assert.Equal("mprcontents/01/4c/014c3155-4976-4d12-9f36-21b1f428d4e2.mxunit", path);
            Assert.True(MendixProject.IsUnitPath(path));
            Assert.Equal(id, MendixProject.UnitIdFromPath(path));
            Assert.True(MendixProject.IsMprPath("App.mpr"));
            Assert.False(MendixProject.IsMprPath("sub/App.mpr"));
            Assert.False(MendixProject.IsUnitPath("other/x.mxunit"));
        }

        [Theory]
        [InlineData("{\"BranchName\":\"\",\"ModelerVersion\":\"11.12.6\",\"ModelChanges\":[{\"Status\":\"Added\",\"UnitID\":\"0e31a483-2c27-4653-bd4b-3f5079c799e9\",\"UnitType\":\"Forms$Page\",\"UnitName\":\"Popup1\",\"Module\":\"MyFirstModule\"}],\"RelatedStories\":[],\"SolutionVersion\":\"\",\"MPRFormatVersion\":\"Version2\",\"HasModelerVersion\":true}")]
        [InlineData("{\"BranchName\":\"\",\"ModelerVersion\":\"9.24.18.31862\",\"ModelChanges\":[{\"Status\":\"Modified\",\"UnitID\":\"94773810-141c-4e08-9e4f-fdf292a065a3\",\"UnitType\":\"Microflows$Microflow\",\"UnitName\":\"SUB_X\",\"Module\":\"M\"}],\"RelatedStories\":[],\"isWebModelerCommit\":false,\"SolutionVersion\":\"\",\"HasModelerVersion\":true}")]
        public void MetadataNote_RoundTripsStudioProJsonExactly(string json)
        {
            var note = MetadataNote.TryParse(json);
            Assert.NotNull(note);
            Assert.Equal(json, note.ToJson());
        }

        [Fact]
        public void MetadataNote_GarbageIsIgnored()
        {
            Assert.Null(MetadataNote.TryParse("not json"));
            Assert.Null(MetadataNote.TryParse(""));
            Assert.Null(MetadataNote.TryParse(null));
        }

        /// <summary>Old model vs new model: Added, Modified, Moved, a deleted module (only the module is listed), ignored conversion unit.</summary>
        [Fact]
        public void ModelDiff_FollowsStudioProRules()
        {
            var project = Guid.NewGuid();
            var moduleA = Guid.NewGuid();
            var moduleB = Guid.NewGuid();
            var folder = Guid.NewGuid();
            var page = Guid.NewGuid();
            var microflow = Guid.NewGuid();
            var moved = Guid.NewGuid();
            var conversion = Guid.NewGuid();
            var gone1 = Guid.NewGuid();
            var gone2 = Guid.NewGuid();
            var added = Guid.NewGuid();

            var oldSrc = new FakeSource();
            var newSrc = new FakeSource();
            void Unit(FakeSource s, Guid id, string type, string name) => s.Files[MendixProject.UnitRelPath(id)] = Bson.Element(type, id, name).ToBytes();

            foreach (var s in new[] { oldSrc, newSrc })
            {
                Unit(s, moduleA, "Projects$ModuleImpl", "ModuleA");
                Unit(s, moduleB, "Projects$ModuleImpl", "ModuleB");
                Unit(s, folder, "Projects$Folder", "Pages");
                Unit(s, page, "Forms$Page", "Home");
                Unit(s, microflow, "Microflows$Microflow", "ACT_Save");
                Unit(s, moved, "Microflows$Microflow", "SUB_Move");
                Unit(s, conversion, "Projects$ProjectConversion", "");
                Unit(s, gone1, "Forms$Page", "Old1");
                Unit(s, gone2, "Forms$Page", "Old2");
            }
            Unit(newSrc, added, "Forms$Page", "New");

            oldSrc.Files["App.mpr"] = MprBuilder.Build("10.24.0", new MprBuilder.Unit[]
            {
                new(moduleA, project, "Modules", "a"), new(moduleB, project, "Modules", "b"),
                new(folder, moduleA, "Folders", "f"), new(page, folder, "Documents", "p1"),
                new(microflow, moduleA, "Documents", "m1"), new(moved, moduleA, "Documents", "mv"),
                new(conversion, project, "ProjectConversion", "c1"),
                new(gone1, moduleB, "Documents", "g1"), new(gone2, moduleB, "Documents", "g2"),
            });
            newSrc.Files["App.mpr"] = MprBuilder.Build("10.24.0", new MprBuilder.Unit[]
            {
                new(moduleA, project, "Modules", "a"),
                new(folder, moduleA, "Folders", "f"), new(page, folder, "Documents", "p2"),       // modified
                new(microflow, moduleA, "Documents", "m1"),                                        // unchanged
                new(moved, folder, "Documents", "mv"),                                             // moved
                new(conversion, project, "ProjectConversion", "c2"),                              // ignored
                new(added, folder, "Documents", "n1"),                                             // added
            });

            var changes = ModelDiff.Compute(ModelSnapshot.Load(oldSrc, "App.mpr"), ModelSnapshot.Load(newSrc, "App.mpr"));
            string Row(ModelChange c) => $"{c.Status} {c.UnitType} {c.UnitName} [{c.Module}]";
            var rows = changes.Select(Row).ToList();
            Assert.Contains("Modified Forms$Page Home [ModuleA]", rows);
            Assert.Contains("Moved Microflows$Microflow SUB_Move [ModuleA]", rows);
            Assert.Contains("Added Forms$Page New [ModuleA]", rows);
            Assert.Contains("Deleted Projects$ModuleImpl ModuleB [ModuleB]", rows); // Studio Pro lists a module as its own module
            Assert.DoesNotContain(rows, r => r.Contains("Old1") || r.Contains("Old2"));          // inside the deleted module
            Assert.DoesNotContain(rows, r => r.Contains("ProjectConversion"));
            Assert.DoesNotContain(rows, r => r.Contains("ACT_Save"));
            Assert.Equal(4, rows.Count);
        }

        [Fact]
        public void StructuredDiff_ShowsStudioProPathsAndNames()
        {
            Guid G() => Guid.NewGuid();
            var dataViewId = G();
            var textId = G();
            var propTypeId = G();

            Bson Text(string value) => new Bson().Id("$ID", G()).Str("$Type", "Texts$Text")
                .Arr("Items", new Bson().Id("$ID", G()).Str("$Type", "Texts$Translation").Str("LanguageCode", "en_US").Str("Text", value));

            Bson Page(string label, string editable, bool withCombo, double x)
            {
                var widgets = new List<Bson>
                {
                    Bson.Element("Forms$DynamicText", textId, "detailDescriptionLabel")
                        .Doc("Content", new Bson().Id("$ID", G()).Str("$Type", "Forms$ClientTemplate").Doc("Template", Text(label)))
                        .Doc("Appearance", new Bson().Id("$ID", G()).Str("$Type", "Forms$Appearance").Double("RelativeMiddlePoint", x)),
                };
                if (withCombo)
                {
                    widgets.Add(Bson.Element("CustomWidgets$CustomWidget", G(), "comboBox1")
                        .Doc("Type", new Bson().Id("$ID", G()).Str("$Type", "CustomWidgets$CustomWidgetType").Str("WidgetId", "com.mendix.widget.web.combobox.Combobox").Str("WidgetName", "Combo box")
                            .Doc("ObjectType", new Bson().Id("$ID", G()).Str("$Type", "CustomWidgets$WidgetObjectType")
                                .Arr("PropertyTypes", new Bson().Id("$ID", propTypeId).Str("$Type", "CustomWidgets$WidgetPropertyType").Str("Caption", "Filter type").Str("PropertyKey", "filterType"))))
                        .Doc("Object", new Bson().Id("$ID", G()).Str("$Type", "CustomWidgets$WidgetObject")
                            .Arr("Properties", new Bson().Id("$ID", G()).Str("$Type", "CustomWidgets$WidgetProperty").Id("TypePointer", propTypeId)
                                .Doc("Value", new Bson().Id("$ID", G()).Str("$Type", "CustomWidgets$WidgetValue").Str("PrimitiveValue", "contains")))));
                }

                return Bson.Element("Forms$Page", G(), "Popup2")
                    .Arr("Widgets", Bson.Element("Forms$DataView", dataViewId, "testDataDetailView").Str("Editability", editable).Arr("Widgets", widgets.ToArray()));
            }

            var oldDoc = BsonDocument.Parse(Page("Description: {1}", "Never", false, 1).ToBytes());
            var newDoc = BsonDocument.Parse(Page("Descriptions: {1}", "Always", true, 2).ToBytes());
            var diff = StructuredDiff.Compute(oldDoc, newDoc, null, null, "Page 'Popup2'", "Staged", "Working copy");

            var dataView = Assert.Single(diff.Elements, e => e.Element == "Data view 'testDataDetailView'");
            Assert.Equal("Modified", dataView.Status);
            Assert.Contains(dataView.AllProperties, p => p.Property == "Editability" && p.Original == "Never" && p.New == "Always");

            var text = Assert.Single(diff.Elements, e => e.Element == "Text 'detailDescriptionLabel'");
            Assert.Contains(text.AllProperties, p => p.Property == "Content › Template › English, United States" && p.Original == "Description: {1}" && p.New == "Descriptions: {1}");

            var combo = Assert.Single(diff.Elements, e => e.Element == "Combo box 'comboBox1'");
            Assert.Equal("Added", combo.Status);
            Assert.Contains(combo.AllProperties, p => p.Property == "Filter type › Primitive value" && p.New == "contains");

            // the layout-only change is hidden until "Show purely visual changes" is ticked
            diff.SelectedElement = text;
            Assert.DoesNotContain(diff.Properties, p => p.Property.Contains("Relative middle point"));
            diff.ShowVisualChanges = true;
            diff.SelectedElement = diff.Elements.First(e => e.Element == "Text 'detailDescriptionLabel'");
            Assert.Contains(diff.Properties, p => p.Property.Contains("Relative middle point") && p.IsVisualOnly);
        }
    }
}
