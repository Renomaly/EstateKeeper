using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class LotteryStrategyTests
{
    private static StrategyPlot Plot(int number, double others, long price = 16_000_000) =>
        new(new LivePlot { World = "Homeworld", District = ResidentialDistrict.Mist, Ward = 5, Plot = number, Size = PlotSize.Medium, Price = price, IsLottery = true }, others);

    private static StrategyEntrant Character(string name, string? account = null) =>
        new(name, "Homeworld", new TrackedCharacter { ContentId = (ulong)name.GetHashCode(StringComparison.Ordinal) & 0xFFFFFF, Name = name, HomeWorldName = "Homeworld", AccountTag = account });

    [Fact]
    public void AnEntryIsOneTicketAmongAll()
    {
        Assert.Equal(1.0 / 15, LotteryStrategy.PlotChance(14, 1), 9);
        Assert.Equal(3.0 / 17, LotteryStrategy.PlotChance(14, 3), 9);
        Assert.Equal(0, LotteryStrategy.PlotChance(14, 0));

        // Nobody else so far is no certain win.
        Assert.Equal(2.0 / 3, LotteryStrategy.PlotChance(0, 1), 9);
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
    public void PersonalWinsOnSeparateAccountsDontClash()
    {
        var (one, two) = (Plot(1, 5), Plot(2, 5));

        var separate = LotteryStrategy.Evaluate([new(Character("Aria", "A"), one), new(Character("Kit", "B"), two)], freeCompany: false);
        Assert.Equal(0, separate.TwoOrMore, 9);
        Assert.Equal(0, separate.FeeAtRisk);

        var shared = LotteryStrategy.Evaluate([new(Character("Aria", "A"), one), new(Character("Kit", "A"), two)], freeCompany: false);
        Assert.Equal(1.0 / 36, shared.TwoOrMore, 6);

        var fc = LotteryStrategy.Evaluate([new(Character("Aria"), one), new(Character("Kit"), two)], freeCompany: true);
        Assert.Equal(1.0 / 36, fc.TwoOrMore, 6);
        Assert.Equal(8_000_000, fc.FeeAtRisk);
        Assert.Equal(32_000_000, fc.Deposits);
    }

    [Fact]
    public void FormatsWithOneDecimal()
    {
        Assert.Equal("28.6%", LotteryStrategy.Percent(0.2857));
        Assert.Equal("0.0%", LotteryStrategy.Percent(0));
        Assert.Equal("<0.1%", LotteryStrategy.Percent(0.0004));
    }
}
