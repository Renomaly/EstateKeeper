using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ReplannerTests
{
    // Worlds are named <data centre letter><number>.
    private static string Centre(string world) => world[..1];

    private static ReplanChoice Decide((string, long)[] options, string[] tried, int outstanding, long room, string[] ahead, string current = "A1") =>
        Replanner.Decide(options, tried, outstanding, room, current, ahead, Centre, _ => true);

    [Fact]
    public void AWorldAlreadyOnTheRouteCarriesOn()
    {
        var choice = Decide([("A2", 100)], ["A1"], 2, 10_000, ["A2", "A3"]);
        Assert.Equal(ReplanKind.CarryOn, choice.Kind);
        Assert.Equal("A2", choice.World);
        Assert.Equal(MarketRun.WithTax(100) * 2, choice.Cost);
    }

    [Fact]
    public void ANewWorldOnAVisitedDataCentreIsANewWorld()
    {
        Assert.Equal(ReplanKind.NewWorld, Decide([("A4", 100)], ["A1"], 1, 10_000, ["A2"]).Kind);
    }

    [Fact]
    public void AWorldOnAnotherDataCentreIsANewTransfer()
    {
        Assert.Equal(ReplanKind.NewTransfer, Decide([("B1", 100)], ["A1"], 1, 10_000, ["A2"]).Kind);
        Assert.Equal(ReplanKind.NewWorld, Decide([("B1", 100)], ["A1"], 1, 10_000, ["B2"]).Kind);
    }

    [Fact]
    public void NothingOverWhatIsLeftIsChosen()
    {
        var choice = Decide([("A2", 1_000), ("A3", 2_000)], ["A1"], 2, 1_500, ["A2"]);
        Assert.Equal(ReplanKind.None, choice.Kind);
        Assert.Contains("A2", choice.Note);
    }

    [Fact]
    public void TheCheapestWorldThatFitsWins()
    {
        // A2 is tried already; A3 fits, B1 is dearer.
        var choice = Decide([("A2", 50), ("A3", 100), ("B1", 120)], ["A1", "A2"], 1, 10_000, []);
        Assert.Equal("A3", choice.World);
    }

    [Fact]
    public void OnlyOutstandingPiecesAreCosted()
    {
        Assert.Equal(MarketRun.WithTax(100), Decide([("A2", 100)], ["A1"], 1, 10_000, ["A2"]).Cost);
        Assert.Equal(ReplanKind.None, Decide([("A2", 100)], ["A1"], 0, 10_000, ["A2"]).Kind);
    }

    [Fact]
    public void AnItemIsTriedOnFourWorldsAtMost()
    {
        Assert.Equal(ReplanKind.None, Decide([("A5", 100)], ["A1", "A2", "A3", "A4"], 1, 10_000, []).Kind);
    }

    [Fact]
    public void UnreachableWorldsAreLeftOut()
    {
        var choice = Replanner.Decide([("B1", 50), ("A2", 100)], ["A1"], 1, 10_000, "A1", [], Centre, w => w != "B1");
        Assert.Equal("A2", choice.World);
    }
}
