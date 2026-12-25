using System.Globalization;
using FiveMServerLauncher.Core;
using Xunit;

namespace FiveMServerLauncher.Tests.Core;

public class ByteSizeTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1536, "2 KB")]
    [InlineData(340_000_000, "324 MB")]
    [InlineData(34_913_000_000, "32.5 GB")]
    public void Format_ShouldUseTheLargestFittingUnit(long bytes, string expected)
    {
        Assert.Equal(expected, ByteSize.Format(bytes, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Format_ShouldWriteDecimalsInTheGivenCulture()
    {
        Assert.Equal("1,5 GB", ByteSize.Format(1_610_612_736, CultureInfo.GetCultureInfo("es")));
    }
}
