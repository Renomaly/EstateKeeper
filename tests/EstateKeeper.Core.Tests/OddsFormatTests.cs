using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

public sealed class OddsFormatTests
{
    [Fact]
    public void SmallOddsKeepTheirDetail()
    {
        Assert.Equal("0.9%", OddsFormat.Percent(0.0094));
        Assert.Equal("25%", OddsFormat.Percent(0.25));
        Assert.Equal("<0.1%", OddsFormat.Percent(0.00001));
    }
}
