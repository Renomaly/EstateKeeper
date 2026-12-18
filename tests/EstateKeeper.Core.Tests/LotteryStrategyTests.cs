using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class LotteryStrategyTests
{
    private static StrategyPlot Plot(int number, double others, long price = 16_000_000, string world = "Homeworld", double weight = 1) =>
        new(new LivePlot
        {
            World = world,
            District = ResidentialDistrict.Mist,
            Ward = 5,
            Plot = number,
            Size = PlotSize.Medium,
            Price = price,
            IsLottery = true,
            AllowsFreeCompany = true,
            Entries = (int)others,
            Phase = LottoPhase.Entry,
        }, others, weight);

    private static StrategyEntrant Character(string name, string world = "Homeworld", string? account = null) =>
        new(name, world, new TrackedCharacter { ContentId = (ulong)name.GetHashCode(StringComparison.Ordinal) & 0xFFFFFF, Name = name, HomeWorldName = world, AccountTag = account });

    private static StrategyEntrant Member(int n, string world = "Homeworld") => new($"FC member {n}", world);

    private static List<StrategyEntrant> FourEntrants() => [Character("Aria"), Character("Kit"), Member(1), Member(2)];

    private static List<StrategyPlot> MockPlots() => [Plot(8, 10), Plot(30, 11), Plot(19, 14), Plot(44, 26)];

    [Fact]
    public void MatchesTheApprovedMockUpNumbers()
    {
        var entrants = FourEntrants();
        var plots = MockPlots();

        var one = LotteryStrategy.OnePlot(entrants, plots, null, freeCompany: true);
        Assert.Equal(0.286, one.Win, 3);
        Assert.Equal(0, one.TwoOrMore, 9);
        Assert.Single(one.Plots);
        Assert.Equal(64_000_000, one.Deposits);

        var spread = LotteryStrategy.Spread(entrants, plots, null, freeCompany: true);
        Assert.Equal(0.251, spread.Win, 3);
        Assert.Equal(4, spread.Plots.Count);
        Assert.True(spread.TwoOrMore > 0.02);

        var mix = LotteryStrategy.BestMix(entrants, plots, null, freeCompany: true);
        Assert.Equal(0.295, mix.Win, 3);
        Assert.True(mix.Win >= one.Win && mix.Win >= spread.Win);
        Assert.Equal(8_000_000, mix.FeeAtRisk);
        Assert.True(LotteryStrategy.EitherIsFine([one, spread, mix]));
    }

    [Fact]
    public void BestMixIsNeverWorseThanAnyOtherSplit()
    {
        var entrants = FourEntrants();
        var plots = MockPlots();
        var mix = LotteryStrategy.BestMix(entrants, plots, null, true);
        for (var a = 0; a <= 4; a++)
        {
            for (var b = 0; a + b <= 4; b++)
            {
                for (var c = 0; a + b + c <= 4; c++)
                {
                    var counts = new Dictionary<StrategyPlot, int> { [plots[0]] = a, [plots[1]] = b, [plots[2]] = c, [plots[3]] = 4 - a - b - c };
                    var custom = LotteryStrategy.Custom(entrants, plots, counts, true);
                    Assert.True(mix.Win >= custom.Win - 1e-9, $"{a}/{b}/{c} beat the best mix");
                }
            }
        }
    }

    [Fact]
    public void StackingOnAQuietPlotBeatsSpreadingOverBusyOnes()
    {
        var plots = new List<StrategyPlot> { Plot(1, 8), Plot(2, 11), Plot(3, 14), Plot(4, 26) };
        var one = LotteryStrategy.OnePlot(FourEntrants(), plots, null, true);
        var spread = LotteryStrategy.Spread(FourEntrants(), plots, null, true);
        Assert.True(one.Win > spread.Win);
    }

    [Fact]
    public void CalculatorMatchesTheMockUp()
    {
        var result = LotteryStrategy.Calculate(14, 4);
        Assert.Equal(0.222, result.OneWin, 3);
        Assert.Equal(0.241, result.SpreadWin, 3);
        Assert.Equal(0, LotteryStrategy.Calculate(14, 0).OneWin);
        Assert.Equal(0, LotteryStrategy.Calculate(14, 1).SpreadTwoOrMore, 9);
    }

    [Fact]
    public void EntrantsOnlyEnterOnTheirOwnWorld()
    {
        var entrants = new List<StrategyEntrant> { Character("Aria", "Alpha"), Character("Kit", "Beta") };
        var plots = new List<StrategyPlot> { Plot(1, 5, world: "Alpha"), Plot(2, 5, world: "Beta"), Plot(3, 1, world: "Gamma") };
        foreach (var outcome in new[]
        {
            LotteryStrategy.OnePlot(entrants, plots, null, false),
            LotteryStrategy.Spread(entrants, plots, null, false),
            LotteryStrategy.BestMix(entrants, plots, null, false),
        })
        {
            Assert.All(outcome.Assignments, a => Assert.Equal(a.Entrant.World, a.Plot.Plot.World));
            Assert.Equal(2, outcome.Assignments.Count);
        }
    }

    [Fact]
    public void BudgetLimitsTheEntries()
    {
        var entrants = FourEntrants();
        var plots = MockPlots();
        Assert.Equal(2, LotteryStrategy.OnePlot(entrants, plots, 32_000_000, true).Assignments.Count);
        Assert.Equal(2, LotteryStrategy.Spread(entrants, plots, 32_000_000, true).Assignments.Count);
        Assert.Equal(2, LotteryStrategy.BestMix(entrants, plots, 32_000_000, true).Assignments.Count);
    }

    [Fact]
    public void PersonalWinsOnSeparateAccountsDontClash()
    {
        var plots = new List<StrategyPlot> { Plot(1, 5), Plot(2, 5) };
        var counts = new Dictionary<StrategyPlot, int> { [plots[0]] = 1, [plots[1]] = 1 };

        var separate = LotteryStrategy.Custom([Character("Aria", account: "A"), Character("Kit", account: "B")], plots, counts, freeCompany: false);
        Assert.Equal(0, separate.TwoOrMore, 9);
        Assert.Equal(0, separate.FeeAtRisk);

        var shared = LotteryStrategy.Custom([Character("Aria", account: "A"), Character("Kit", account: "A")], plots, counts, freeCompany: false);
        Assert.Equal(1.0 / 36, shared.TwoOrMore, 6);

        var fc = LotteryStrategy.Custom([Character("Aria"), Character("Kit")], plots, counts, freeCompany: true);
        Assert.Equal(1.0 / 36, fc.TwoOrMore, 6);
        Assert.Equal(8_000_000, fc.FeeAtRisk);
    }

    [Fact]
    public void CustomCountsUseCharactersFirstAndRespectRoom()
    {
        var entrants = FourEntrants();
        var plots = MockPlots();
        var custom = LotteryStrategy.Custom(entrants, plots, new Dictionary<StrategyPlot, int> { [plots[0]] = 1, [plots[1]] = 9 }, true);
        Assert.Equal(4, custom.Assignments.Count);
        Assert.Equal("Aria", custom.Assignments[0].Entrant.Name);
        Assert.Equal("Kit, 2 FC members", custom.WhoEnters(plots[1]));
        Assert.Equal(0, LotteryStrategy.Room(entrants, custom, plots[2]));
    }

    [Fact]
    public void FavouritesPullTheBestMix()
    {
        var plots = new List<StrategyPlot> { Plot(1, 10), Plot(2, 10, weight: 2) };
        var mix = LotteryStrategy.BestMix([Character("Aria")], plots, null, true);
        Assert.Same(plots[1], mix.Assignments[0].Plot);
    }

    [Fact]
    public void FormatsWithOneDecimal()
    {
        Assert.Equal("28.6%", LotteryStrategy.Percent(0.2857));
        Assert.Equal("0.0%", LotteryStrategy.Percent(0));
        Assert.Equal("<0.1%", LotteryStrategy.Percent(0.0004));
    }
}
