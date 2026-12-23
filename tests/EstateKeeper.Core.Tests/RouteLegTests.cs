using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class RouteLegTests
{
    [Fact]
    public void ARouteSplitsWhereItChangesDataCentre() =>
        Assert.Equal(
            [new RouteLeg("Aether", 2, false), new RouteLeg("Primal", 1, true), new RouteLeg("Crystal", 3, true)],
            RouteLeg.Of(["Aether", "Aether", "Primal", "Crystal", "Crystal", "Crystal"], "Aether"));

    [Fact]
    public void ARouteWithNothingToBuyWhereItStartsBeginsWithATransfer() =>
        Assert.Equal([new RouteLeg("Primal", 2, true)], RouteLeg.Of(["Primal", "primal"], "Aether"));

    [Fact]
    public void NothingIsATransferWhileTheStartIsNotKnown() =>
        Assert.Equal([new RouteLeg("Primal", 1, false), new RouteLeg("Aether", 1, true)], RouteLeg.Of(["Primal", "Aether"], string.Empty));

    [Fact]
    public void AWorldWithoutADataCentreStaysWithTheOneBeforeIt()
    {
        Assert.Equal([new RouteLeg("Aether", 3, false)], RouteLeg.Of(["Aether", string.Empty, "Aether"], "Aether"));
        Assert.Equal([new RouteLeg("Aether", 1, false)], RouteLeg.Of([string.Empty], "Aether"));
    }

    [Fact]
    public void ARouteWithoutWorldsHasNoParts() => Assert.Empty(RouteLeg.Of([], "Aether"));
}
