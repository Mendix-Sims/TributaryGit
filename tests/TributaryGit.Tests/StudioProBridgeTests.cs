using TributaryGit.Mendix;

using Xunit;

namespace TributaryGit.Tests
{
    public class StudioProBridgeTests
    {
        [Theory]
        [InlineData("FacilityManagement.Admin_Region_Overview", true)]
        [InlineData("MyFirstModule.ACT_TestData_CreateTestData", true)]
        [InlineData("_Module._doc1", true)]
        [InlineData("Admin_Region_Overview", false)]               // module missing
        [InlineData("A.B.C", false)]
        [InlineData("Mod.Page'; Start-Process calc; '", false)]    // never reaches the script
        [InlineData("Mod.Page\nX", false)]
        [InlineData("1Mod.Page", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void OnlyPlainQualifiedNamesAreAccepted(string name, bool valid)
        {
            Assert.Equal(valid, StudioProBridge.IsValidQualifiedName(name));
        }

        [Theory]
        [InlineData("Forms$Page", "Admin_Region_Overview", "FacilityManagement", "FacilityManagement.Admin_Region_Overview", "", "FacilityManagement|**|Admin_Region_Overview")]
        [InlineData("MessageDefinitions$MessageDefinitionCollection", "MD_VFSData", "RESTServices", "RESTServices.MD_VFSData", "", "RESTServices|**|MD_VFSData")]
        [InlineData("JsonStructures$JsonStructure", "JSON_X", "Core", "Core.JSON_X", "", "Core|**|JSON_X")]
        [InlineData("DomainModels$DomainModel", "", "Core", "", "Domain model [Core]", "Core|Domain model")]
        [InlineData("Projects$ModuleSettings", "", "Core", "", "", "Core|Settings")]
        [InlineData("Security$ModuleSecurity", "", "Core", "", "", "Core|Security")]
        [InlineData("Navigation$NavigationDocument", "", "", "", "Navigation", "")]
        [InlineData("Settings$ProjectSettings", "", "", "", "Settings", "")]
        [InlineData("Security$ProjectSecurity", "", "", "", "App security", "")]
        [InlineData("Texts$SystemTextCollection", "", "", "", "System texts", "")]
        public void ModelElements_OpenTheRightThing(string type, string name, string module, string goTo, string display, string explorer)
        {
            var t = StudioProTarget.ForUnit(type, name, module);
            Assert.NotNull(t);
            Assert.Equal(goTo, t.GoTo);
            Assert.Equal(display, t.Display);
            Assert.Equal(explorer, t.ExplorerPath);
        }

        [Theory]
        [InlineData("Projects$Folder", "Pages", "Core")]
        [InlineData("Projects$ModuleImpl", "Core", "Core")]
        [InlineData("Projects$ProjectConversion", "", "")]
        [InlineData("Forms$Page", "Bad'Name", "Core")]
        public void FoldersModulesAndOddNames_AreNotOpened(string type, string name, string module)
        {
            Assert.Null(StudioProTarget.ForUnit(type, name, module));
        }

        [Fact]
        public void ModuleSecurity_FallsBackToAppSecurity()
        {
            Assert.Equal("App security", StudioProTarget.ForUnit("Security$ModuleSecurity", "", "Core").Fallback);
        }

        [Theory]
        [InlineData("theme/web/main.scss", "@App|Styling|web|main.scss")]
        [InlineData("theme/web/custom-variables.scss", "@App|Styling|web|custom-variables.scss")]
        [InlineData("themesource/atlas_core/web/core/_base.scss", "atlas_core|Styling|web|core|_base.scss")]
        [InlineData("javasource/oql/actions/AddDecimalParameter.java", "oql|**|AddDecimalParameter")]
        [InlineData("javascriptsource/datawidgets/actions/Clear_Selection.js", "datawidgets|**|Clear_Selection")]
        public void StylingAndActionSources_AreOpened(string path, string explorer)
        {
            Assert.Equal(explorer, StudioProTarget.ForFile(path)?.ExplorerPath);
        }

        [Theory]
        [InlineData("vendorlib/annotations-2.59.16.jar")]
        [InlineData("userlib/commons-io.jar")]
        [InlineData("widgets/clevr.CustomGroupBox.mpk")]
        [InlineData("Fabrication.mpr")]
        [InlineData("theme-cache/web/theme.compiled.css")]
        [InlineData("javasource/oql/proxies/Example.java")]
        [InlineData("deployment/model/x.json")]
        [InlineData("project-settings.user.json")]
        public void LibrariesWidgetsAndGeneratedFiles_AreNotOpened(string path)
        {
            Assert.Null(StudioProTarget.ForFile(path));
        }

        [Fact]
        public void MarketplaceModules_SkipGoTo()
        {
            var t = StudioProTarget.ForUnit("Forms$Page", "Account_Overview", "Administration").WithoutGoTo();
            Assert.Equal("", t.GoTo);
            Assert.Equal("Administration|**|Account_Overview", t.ExplorerPath);
        }
        [Fact]
        public void Elements_AreFoundByName_InTheirDocument()
        {
            var page = StudioProTarget.ForUnit("Forms$Page", "FinalInspection_Edit", "Quality");
            var diff = new ModelUnitDiff([]) { Document = page, DocumentAsFound = "FinalInspection_Edit" };

            var widget = diff.TargetFor(new ModelElementChange { Element = "Text 'text7'", Name = "text7", Status = "Moved" });
            Assert.Equal("text7", widget.FindText);
            Assert.Equal("FinalInspection_Edit", widget.FindDocument);
            Assert.Equal("Quality", widget.Module);
            Assert.Equal("Quality.FinalInspection_Edit", widget.GoTo);   // still opens the page when Find has no match

            // deleted or unnamed elements: just the document
            Assert.Same(page, diff.TargetFor(new ModelElementChange { Name = "layoutGrid1", Status = "Deleted" }));
            Assert.Same(page, diff.TargetFor(new ModelElementChange { Name = "", Status = "Modified" }));
        }

        [Fact]
        public void DomainModelElements_UseTheDomainModelAsDocument()
        {
            var dm = StudioProTarget.ForUnit("DomainModels$DomainModel", "", "Scheduling");
            var diff = new ModelUnitDiff([]) { Document = dm, DocumentAsFound = "(Domain model)" };
            var entity = diff.TargetFor(new ModelElementChange { Name = "FabBudget", Status = "Modified" });
            Assert.Equal("FabBudget", entity.FindText);
            Assert.Equal("(Domain model)", entity.FindDocument);
            Assert.True(entity.IsValid);
        }

        [Fact]
        public void UnsafeElementNames_FallBackToTheDocument()
        {
            var page = StudioProTarget.ForUnit("Forms$Page", "P", "M");
            Assert.Same(page, page.WithElement("a'; calc", "P"));
        }
    }
}
