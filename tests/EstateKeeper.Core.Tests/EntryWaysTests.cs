using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class EntryWaysTests
{
    private static StrategyPlot Plot(int number, double others, long price = 16_000_000, string world = "Homeworld", double weight = 1, ResidentialDistrict district = ResidentialDistrict.Mist, int ward = 5) =>
        new(new LivePlot
        {
            World = world,
            District = district,
            Ward = ward,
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

    private static StrategyEntrant Member(string world = "Homeworld") => new("A member", world);

    private static List<StrategyEntrant> FourEntrants() => [Character("Aria"), Character("Kit"), Member(), Member()];

    private static List<StrategyPlot> MockPlots() => [Plot(8, 10), Plot(30, 11), Plot(19, 14), Plot(44, 26)];

    private static EntryWay Way(IReadOnlyList<EntryWay> ways, EntryWayKind kind) => Assert.Single(ways, w => w.Kind == kind);

    // The two from the approved picture: Kai is down for Goblet W9 P12, and Rho has entered at Mist W14 P7.
    private static readonly StrategyPlot Goblet = Plot(12, 8.1, district: ResidentialDistrict.Goblet, ward: 9);
    private static readonly StrategyPlot Mist = Plot(7, 11.3, ward: 14);

    [Fact]
    public void MatchesTheNumbersOfTheFirstMockUp()
    {
        var ways = EntryWays.Compare(FourEntrants(), MockPlots(), freeCompany: true);
        Assert.Equal([EntryWayKind.OneEach, EntryWayKind.Together, EntryWayKind.Mix], ways.Select(w => w.Kind));

        var each = Way(ways, EntryWayKind.OneEach).Plan!;
        Assert.Equal(0.251, each.Win, 3);
        Assert.Equal(4, each.Plots.Count);
        Assert.True(each.TwoOrMore > 0.02);

        var one = Way(ways, EntryWayKind.Together).Plan!;
        Assert.Equal(0.286, one.Win, 3);
        Assert.Equal(0, one.TwoOrMore, 9);
        Assert.Single(one.Plots);
        Assert.Equal(64_000_000, one.Deposits);

        var mix = Way(ways, EntryWayKind.Mix);
        Assert.Equal(0.295, mix.Plan!.Win, 3);
        Assert.Equal(8_000_000, mix.Plan.FeeAtRisk);
        Assert.False(mix.Own);
        Assert.Equal("Best mix", WayWords.Title(mix, FourEntrants()));
        Assert.All(ways, w => Assert.False(w.Yours));
    }

    [Fact]
    public void SaysHowManyPlotsTheyAreSpreadOverWhenThereIsNotOneForEach()
    {
        var ways = EntryWays.Compare(FourEntrants(), MockPlots()[..3], freeCompany: true);
        var spread = Way(ways, EntryWayKind.OneEach);
        Assert.Equal((4, 3), (spread.Plan!.Assignments.Count, spread.Plan.Plots.Count));
        Assert.Equal("Spread over three plots", WayWords.Title(spread, FourEntrants()));
    }

    [Fact]
    public void ShowsWhatTheCharactersAreDownFor()
    {
        List<StrategyEntrant> two = [Character("Kai Vento") with { Chosen = Goblet }, Character("Rho Amari") with { Entered = Mist }];
        var ways = EntryWays.Compare(two, [Goblet, Mist, Plot(9, 30)], freeCompany: true);

        var each = Way(ways, EntryWayKind.OneEach);
        Assert.True(each.Yours);
        Assert.Equal("One plot each", WayWords.Title(each, two));
        Assert.Equal("Kai at Goblet W9 P12, Rho at Mist W14 P7. If both win, the Free Company keeps one and the other costs 8M¤.", WayWords.Text(each, two, freeCompany: true));
        Assert.Equal("18%", OddsFormat.Percent(each.Plan!.Win));

        // Kai can still go where Rho has entered.
        var both = Way(ways, EntryWayKind.Together);
        Assert.Empty(both.TooLate);
        Assert.Equal("Both on one plot", WayWords.Title(both, two));
        Assert.Equal("Kai joins Rho at Mist W14 P7, so two of you can never win at once.", WayWords.Text(both, two, freeCompany: true));

        var own = Way(ways, EntryWayKind.Mix);
        Assert.Null(own.Plan);
        Assert.Empty(own.TooLate);
        Assert.Equal("Your own mix", WayWords.Title(own, two));
        Assert.Equal("Pick the plots yourself and watch the chance change.", WayWords.Text(own, two, freeCompany: true));
    }

    [Fact]
    public void SaysWhenItIsTooLateForAWay()
    {
        List<StrategyEntrant> two = [Character("Kai Vento") with { Entered = Goblet }, Character("Rho Amari") with { Entered = Mist }];
        var ways = EntryWays.Compare(two, [Goblet, Mist], freeCompany: true);
        Assert.True(Way(ways, EntryWayKind.OneEach).Yours);

        // What it would have been: both on the quieter plot.
        var both = Way(ways, EntryWayKind.Together);
        Assert.Equal("Too late this cycle, Kai and Rho have entered", WayWords.TooLate(both));
        Assert.Equal("Goblet W9 P12 twice, so two of you can never win at once.", WayWords.Text(both, two, freeCompany: true));
        Assert.Equal("20%", OddsFormat.Percent(both.Plan!.Win));
        Assert.Equal("Too late this cycle, Kai and Rho have entered", WayWords.TooLate(Way(ways, EntryWayKind.Mix)));

        // Two who have entered for one plot can't have a plot each any more. A third can still join them or go elsewhere.
        List<StrategyEntrant> three = [two[0], two[1] with { Entered = Goblet }, Character("Ari Quill")];
        ways = EntryWays.Compare(three, [Goblet, Mist], freeCompany: true);
        Assert.Equal("Too late this cycle, Kai and Rho have entered", WayWords.TooLate(Way(ways, EntryWayKind.OneEach)));
        var all = Way(ways, EntryWayKind.Together);
        Assert.Empty(all.TooLate);
        Assert.Equal("All on one plot", WayWords.Title(all, three));
        Assert.Equal("Ari joins Kai and Rho at Goblet W9 P12, so two of you can never win at once.", WayWords.Text(all, three, freeCompany: true));
    }

    [Fact]
    public void KeepsWhatTheyChoseWhereItFits()
    {
        var (a, b, c) = (Plot(1, 10), Plot(2, 12), Plot(3, 30));

        // Kit wants the busy plot. It stays theirs, and Aria gets the best of the others.
        List<StrategyEntrant> two = [Character("Aria"), Character("Kit") with { Chosen = c }];
        var each = Way(EntryWays.Compare(two, [a, b, c], freeCompany: true), EntryWayKind.OneEach);
        Assert.False(each.Yours);
        Assert.Equal([a, c], each.Plan!.Assignments.Select(x => x.Plot));

        // Both want the same plot: that's theirs, and with a plot each the first of them has it.
        two = [Character("Aria") with { Chosen = b }, Character("Kit") with { Chosen = b }];
        var ways = EntryWays.Compare(two, [a, b, c], freeCompany: true);
        Assert.True(Way(ways, EntryWayKind.Together).Yours);
        Assert.Same(b, Way(ways, EntryWayKind.Together).Plan!.Plots[0]);
        Assert.Equal([b, a], Way(ways, EntryWayKind.OneEach).Plan!.Assignments.Select(x => x.Plot));
    }

    [Fact]
    public void SaysWhenOtherPlotsHaveBecomeClearlyBetter()
    {
        var (a, b, c, d) = (Plot(1, 10), Plot(2, 12), Plot(3, 30), Plot(4, 34));
        List<StrategyEntrant> two = [Character("Aria") with { Chosen = a }, Character("Kit") with { Chosen = c }];
        var each = Way(EntryWays.Compare(two, [a, b, c, d], freeCompany: true), EntryWayKind.OneEach);
        Assert.True(each.Yours);
        Assert.Equal([a, b], each.Better!.Assignments.Select(x => x.Plot));

        // Whoever chose one of the better plots keeps it.
        two = [Character("Aria") with { Chosen = c }, Character("Kit") with { Chosen = a }];
        each = Way(EntryWays.Compare(two, [a, b, c, d], freeCompany: true), EntryWayKind.OneEach);
        Assert.Equal([b, a], each.Better!.Assignments.Select(x => x.Plot));

        // Nothing is said over less than a point.
        two = [Character("Aria") with { Chosen = a }, Character("Kit") with { Chosen = b }];
        each = Way(EntryWays.Compare(two, [a, b, Plot(5, 11.5), d], freeCompany: true), EntryWayKind.OneEach);
        Assert.True(each.Yours);
        Assert.Null(each.Better);

        // Two who are down for one plot hear of a quieter one.
        two = [Character("Aria") with { Chosen = c }, Character("Kit") with { Chosen = c }];
        var both = Way(EntryWays.Compare(two, [a, b, c, d], freeCompany: true), EntryWayKind.Together);
        Assert.Same(a, both.Better!.Plots[0]);

        // Someone who has entered stays.
        two = [Character("Aria") with { Entered = c }, Character("Kit") with { Chosen = c }];
        Assert.Null(Way(EntryWays.Compare(two, [a, b, c, d], freeCompany: true), EntryWayKind.Together).Better);
    }

    [Fact]
    public void SendsWhoCanPay()
    {
        var (dear, cheap) = (Plot(1, 5, price: 16_000_000), Plot(2, 9, price: 3_000_000));
        List<StrategyEntrant> two = [Character("Aria") with { Gil = 20_000_000 }, Character("Kit") with { Gil = 4_000_000 }];
        var ways = EntryWays.Compare(two, [dear, cheap], freeCompany: true);
        Assert.Equal([dear, cheap], Way(ways, EntryWayKind.OneEach).Plan!.Assignments.Select(x => x.Plot));

        // Both can pay for the cheap one only.
        Assert.Same(cheap, Way(ways, EntryWayKind.Together).Plan!.Plots[0]);

        // With nothing in reach, the card says what is missing.
        two = [two[0], two[1] with { Gil = 1_000_000 }];
        Assert.Equal("Aria at Mist W5 P1, Kit at Mist W5 P2. Kit needs 2M¤ more.", WayWords.Text(EntryWays.Compare(two, [dear, cheap], freeCompany: true)[0], two, freeCompany: true));
    }

    [Fact]
    public void NoMixIsBetterThanTheBest()
    {
        var entrants = FourEntrants();
        var plots = MockPlots();
        var best = Way(EntryWays.Compare(entrants, plots, freeCompany: true), EntryWayKind.Mix).Plan!;
        foreach (var counts in Splits(4, 4))
        {
            var own = plots.Zip(counts).Where(p => p.Second > 0).ToDictionary(p => p.First, p => p.Second);
            var mine = Way(EntryWays.Compare(entrants, plots, freeCompany: true, own), EntryWayKind.Mix);
            Assert.True(mine.Own);
            Assert.Equal(4, mine.Plan!.Assignments.Count);
            Assert.True(best.Win >= mine.Plan.Win - 1e-9, $"{string.Join('/', counts)} beat the best mix");
        }
    }

    // Every way to share some entries out over some plots.
    private static IEnumerable<int[]> Splits(int entries, int plots)
    {
        if (plots == 1)
        {
            yield return [entries];
            yield break;
        }

        for (var here = 0; here <= entries; here++)
        {
            foreach (var rest in Splits(entries - here, plots - 1))
            {
                yield return [here, .. rest];
            }
        }
    }

    [Fact]
    public void TheBestMixHoldsForManyLotteries()
    {
        var random = new Random(4);
        for (var round = 0; round < 200; round++)
        {
            var entrants = Enumerable.Range(0, random.Next(2, 6)).Select(_ => Member()).ToList();
            var plots = Enumerable.Range(1, random.Next(2, 5)).Select(n => Plot(n, random.Next(1, 60))).ToList();
            var ways = EntryWays.Compare(entrants, plots, freeCompany: true);
            var offered = ways.Where(w => w.Plan is not null).Max(w => w.Plan!.Win);
            var top = Splits(entrants.Count, plots.Count).Max(counts =>
                1 - plots.Zip(counts).Aggregate(1.0, (miss, p) => miss * (1 - LotteryStrategy.PlotChance(p.First.Others, p.Second))));

            // The best mix stands on a card, unless a simpler way comes within half a point of it.
            Assert.InRange(offered, top - (EntryWays.Clearly / 2) - 1e-9, top + 1e-9);
        }
    }

    [Fact]
    public void EveryoneEntersOnTheirOwnWorld()
    {
        List<StrategyEntrant> two = [Character("Aria", "Alpha"), Character("Kit", "Beta")];
        List<StrategyPlot> plots = [Plot(1, 5, world: "Alpha"), Plot(2, 5, world: "Beta"), Plot(3, 1, world: "Gamma"), Plot(4, 7, world: "Beta")];
        var ways = EntryWays.Compare(two, plots, freeCompany: false);

        // One on each world is one plot each, so there's nothing to compare it with.
        Assert.Equal([EntryWayKind.OneEach, EntryWayKind.Mix], ways.Select(w => w.Kind));
        Assert.Equal([plots[0], plots[1]], ways[0].Plan!.Assignments.Select(a => a.Plot));
        Assert.Null(ways[1].Plan);

        // With two on one of the worlds, one plot a world is another way.
        List<StrategyEntrant> three = [.. two, Character("Rho", "Beta")];
        ways = EntryWays.Compare(three, plots, freeCompany: false);
        Assert.Equal("One plot a world", WayWords.Title(Way(ways, EntryWayKind.Together), three));
        Assert.Equal([plots[0], plots[1], plots[1]], Way(ways, EntryWayKind.Together).Plan!.Assignments.Select(a => a.Plot));
        Assert.Equal([plots[0], plots[1], plots[3]], Way(ways, EntryWayKind.OneEach).Plan!.Assignments.Select(a => a.Plot));

        // A character without a plot on their world is left over.
        var alone = EntryWays.Compare([.. two, Character("Ivo", "Delta")], plots, freeCompany: false)[0];
        Assert.EndsWith("Ivo isn't on a plot yet.", WayWords.Text(alone, [.. two, Character("Ivo", "Delta")], freeCompany: false), StringComparison.Ordinal);
    }

    [Fact]
    public void ALimitLeavesEntriesOut()
    {
        var ways = EntryWays.Compare(FourEntrants(), MockPlots(), freeCompany: true, limit: 32_000_000);
        Assert.Equal(2, Way(ways, EntryWayKind.OneEach).Plan!.Assignments.Count);
        Assert.Equal(2, Way(ways, EntryWayKind.Together).Plan!.Assignments.Count);
        var entrants = FourEntrants();
        Assert.EndsWith("2 members aren't on a plot yet.", WayWords.Text(EntryWays.Compare(entrants, MockPlots(), freeCompany: true, limit: 32_000_000)[0], entrants, freeCompany: true), StringComparison.Ordinal);
    }

    [Fact]
    public void OwnNumbersTakeCharactersFirstAndNoMoreThanThereAre()
    {
        var entrants = FourEntrants();
        var plots = MockPlots();
        var mine = Way(EntryWays.Compare(entrants, plots, freeCompany: true, new Dictionary<StrategyPlot, int> { [plots[0]] = 1, [plots[1]] = 9 }), EntryWayKind.Mix).Plan!;
        Assert.Equal(4, mine.Assignments.Count);
        Assert.Equal("Aria", mine.Assignments[0].Entrant.Name);
        Assert.Equal("Kit and 2 members", WayWords.Who(mine.On(plots[1])));
        Assert.Equal(0, EntryWays.Room(entrants, mine, plots[2]));

        var few = Way(EntryWays.Compare(entrants, plots, freeCompany: true, new Dictionary<StrategyPlot, int> { [plots[0]] = 1 }), EntryWayKind.Mix).Plan!;
        Assert.Equal(3, EntryWays.Room(entrants, few, plots[2]));

        // Someone who chose the plot goes before the others, and one who has entered is always counted.
        entrants = [entrants[0], entrants[1] with { Chosen = plots[0] }, entrants[2] with { Entered = plots[3] }, entrants[3]];
        mine = Way(EntryWays.Compare(entrants, plots, freeCompany: true, new Dictionary<StrategyPlot, int> { [plots[0]] = 1 }), EntryWayKind.Mix).Plan!;
        Assert.Equal([("Kit", plots[0]), ("A member", plots[3])], mine.Assignments.Select(a => (a.Entrant.Name, a.Plot)));
    }

    [Fact]
    public void KnowsWhenOwnNumbersAreWhatTheyAreDownFor()
    {
        var plots = MockPlots();
        List<StrategyEntrant> three = [Character("Aria") with { Chosen = plots[0] }, Character("Kit") with { Chosen = plots[0] }, Character("Rho") with { Chosen = plots[1] }];
        var mix = Way(EntryWays.Compare(three, plots, freeCompany: true), EntryWayKind.Mix);
        Assert.True(mix is { Yours: true, Own: true });
        Assert.Equal("Aria and Kit at Mist W5 P8, Rho at Mist W5 P30. If two win, the Free Company keeps one and the other costs 8M¤.", WayWords.Text(mix, three, freeCompany: true));

        // The player tries other numbers, then goes back.
        mix = Way(EntryWays.Compare(three, plots, freeCompany: true, new Dictionary<StrategyPlot, int> { [plots[0]] = 1, [plots[1]] = 2 }), EntryWayKind.Mix);
        Assert.False(mix.Yours);
        mix = Way(EntryWays.Compare(three, plots, freeCompany: true, new Dictionary<StrategyPlot, int> { [plots[0]] = 2, [plots[1]] = 1 }), EntryWayKind.Mix);
        Assert.True(mix.Yours);

        // Own numbers that come to one plot each are what they're down for, but the first card already says so.
        List<StrategyEntrant> two = [three[0], three[2]];
        var ways = EntryWays.Compare(two, plots, freeCompany: true, new Dictionary<StrategyPlot, int> { [plots[0]] = 1, [plots[1]] = 1 });
        Assert.True(Way(ways, EntryWayKind.OneEach).Yours);
        Assert.True(Way(ways, EntryWayKind.Mix) is { Yours: false, SameAsYours: true });
    }

    [Fact]
    public void FavouritesPullAndBackupsWait()
    {
        List<StrategyPlot> plots = [Plot(1, 10), Plot(2, 14, weight: 2), Plot(3, 8, weight: 0.5)];
        Assert.Equal([plots[1], plots[0], plots[2]], EntryWays.For(Character("Aria"), plots));
        Assert.Same(plots[1], Way(EntryWays.Compare([Character("Aria"), Character("Kit")], plots, freeCompany: true), EntryWayKind.Together).Plan!.Plots[0]);

        // What they're down for comes first, and a plot they can't pay for last.
        Assert.Equal([plots[2], plots[1], plots[0]], EntryWays.For(Character("Aria") with { Chosen = plots[2] }, plots));
        List<StrategyPlot> prices = [Plot(1, 5), Plot(2, 20, price: 3_000_000)];
        Assert.Equal([prices[1], prices[0]], EntryWays.For(Character("Aria") with { Gil = 5_000_000 }, prices));
    }

    [Fact]
    public void WithOnlyOnePlotThereIsOneWay()
    {
        var only = Plot(1, 10);
        List<StrategyEntrant> two = [Character("Aria"), Character("Kit")];
        var ways = EntryWays.Compare(two, [only], freeCompany: true);
        Assert.Equal([EntryWayKind.Together, EntryWayKind.Mix], ways.Select(w => w.Kind));
        Assert.Empty(EntryWays.Compare(two, [], freeCompany: true));
        Assert.Empty(EntryWays.Compare([], [only], freeCompany: true));
    }

    [Theory]
    [InlineData(false, "A", "A", "If both win, only one can be kept and the other costs 8M¤.")]
    [InlineData(false, "A", "B", "If both win, you keep both.")]
    [InlineData(true, "A", "B", "If both win, the Free Company keeps one and the other costs 8M¤.")]
    public void SaysWhatTwoWinsMean(bool freeCompany, string first, string second, string words)
    {
        var plan = LotteryStrategy.Evaluate([new(Character("Aria", account: first), Plot(1, 10)), new(Character("Kit", account: second), Plot(2, 10))], freeCompany);
        Assert.Equal(words, WayWords.TwoWins(plan, freeCompany));
    }

    [Fact]
    public void SaysUpToWhenThePricesDiffer()
    {
        var plan = LotteryStrategy.Evaluate([new(Character("Aria"), Plot(1, 10)), new(Character("Kit"), Plot(2, 10, price: 14_000_000)), new(Member(), Plot(3, 10))], freeCompany: true);
        Assert.Equal("If two win, the Free Company keeps one and the other costs up to 8M¤.", WayWords.TwoWins(plan, freeCompany: true));
        Assert.Equal("Aria at Mist W5 P1, Kit at Mist W5 P2, a member at Mist W5 P3.", WayWords.Where(plan));

        // Only so many are named.
        plan = LotteryStrategy.Evaluate([.. Enumerable.Range(1, 5).Select(n => new StrategyAssignment(Member(), Plot(n, 10)))], freeCompany: true);
        Assert.Equal("a member at Mist W5 P1, a member at Mist W5 P2, the rest on 3 more plots.", WayWords.Where(plan));
    }
}
