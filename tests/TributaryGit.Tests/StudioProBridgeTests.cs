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
    }
}
