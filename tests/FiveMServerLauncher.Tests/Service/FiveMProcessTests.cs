using FiveMServerLauncher.Service;
using Xunit;

namespace FiveMServerLauncher.Tests.Service;

public class FiveMProcessTests
{
    [Theory]
    [InlineData("FiveM")]
    [InlineData("FiveM_b3889_GTAProcess")]
    [InlineData("FiveM_cl2_ChromeBrowser")]
    [InlineData("fivem_rosservice")]
    public void IsRunning_WhenAnyFiveMProcessExists_ShouldBeTrue(string name)
    {
        Assert.True(FiveMProcess.IsRunning(() => ["explorer", name]));
    }

    [Fact]
    public void IsRunning_WhenOnlyOtherProgramsRun_ShouldBeFalse()
    {
        Assert.False(FiveMProcess.IsRunning(() => ["explorer", "CFXLauncher", "GTA5"]));
    }
}
