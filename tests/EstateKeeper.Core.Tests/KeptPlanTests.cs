using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;
using Xunit.Abstractions;

namespace EstateKeeper.Core.Tests;

/// <summary>Plans that keep growing a crop, played for months (mock-ups approved by Renomaly, 2026-12-26).</summary>
public class KeptPlanTests(ITestOutputHelper output)
{
    private const int Krakka = 49, Cabbage = 9, Mimett = 46, Apple = 17, Fig = 65, Kukuru = 36, Apricot = 37, Onion = 50;

    private static readonly CrossTable Table = new([(Mimett, Krakka, Cabbage), (Cabbage, Krakka, Cabbage), (Kukuru, Apple, Fig), (Onion, Mimett, Kukuru), (Apricot, Mimett, Kukuru)]);
    private static readonly CrossAim Onions = new(Onion, 0, Crops: true) { Keeps = true };

    private readonly Dictionary<uint, SeedOffer> prices = new()
    {
        [Seed(Krakka)] = new(0, 3_480, true),
        [Seed(Cabbage)] = new(0, 900, true),
        [Seed(Apple)] = new(0, 700, true),
        [Seed(Fig)] = new(0, 1_500, true),
        [Seed(Onion)] = new(0, 122_000),
        [Soils.Best.Item] = new(0, 1_190),
        [Soils.ForCrossing[1].Item] = new(0, 400, true),
        [Soils.ForCrossing[2].Item] = new(0, 200, true),
        [Soils.Potting] = new(0, 120, true),
        [7761] = new(0, 150, true),
        [7762] = new(0, 300, true),
        [7763] = new(0, 900, true),
        [Crops.Find(Onion)!.Item] = new(0, 127_000),
    };

    private static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    private static IReadOnlyList<Estate> Homes(int pots = 0) =>
        [PlayedGarden.Home("Amberdome", [PlanterKind.Deluxe, .. Enumerable.Repeat(PlanterKind.Flowerpot, pots)]), PlayedGarden.Home("Frostlantern", PlanterKind.Oblong)];

    private (PlayedGarden Garden, CrossChoice Ways) Garden(int luck, int pots = 0, Action<CrossUse>? answers = null)
    {
        PlayedGarden garden = new(Homes(pots), Table, prices, luck) { Answers = answers };
        return (garden, CrossWays.Of(garden.Course().Asking(Table, Onions, CrossPatch.Of(Homes(pots), PlayedGarden.Start, pots: pots > 0), i => prices.GetValueOrDefault(i) ?? new())));
    }

    private static int Owned(PlayedGarden garden) => garden.Held(Crops.Find(Onion)!.Item);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ItGrowsAboutAsManyAsItSaysForHalfAYear(int part)
    {
        double grown = 0, weeks = 0, gil = 0;
        CrossFlow? flow = null;
        foreach (var luck in new[] { part, part + 2 })
        {
            var (garden, ways) = Garden(luck, pots: 4);
            var way = ways.Best!;
            flow = way.Dates!.Flow!;
            garden.Begin(Onions, way.Strategy.Copy(), way.Kind, ways.Day, u => u.Pots = true);
            var limit = garden.Use.Limits!.Gil;
            Assert.InRange(limit, Math.Max(flow.First, flow.Monthly), Math.Max(flow.First, flow.Monthly) * 1.6);
            garden.Play(182, () =>
            {
                // Never more than a week ahead, and a day.
                var use = garden.Use;
                Assert.InRange(use.Until!.Value, garden.Now.AddHours(-1), garden.Now.AddDays(8.1));
                Assert.All(use.Plantings.Where(p => p.PlantedAt is null), p => Assert.True(p.From < use.Until));
                Assert.Null(use.DoneAt);
                return false;
            });
            var use = garden.Use;

            // A patch counts once all of its beds are harvested.
            Assert.InRange(Owned(garden) - use.Grown, 0, 7);
            Assert.All(use.Plantings.Where(p => p.Patch < 0), p => Assert.Equal(Onion, p.Crop));
            Assert.Contains(use.Plantings, p => p.Patch < 0);

            // It stays within a month's limit without a question, and old harvests are only a number.
            Assert.Equal(limit, use.Limits!.Gil);
            Assert.All(garden.Months, m => Assert.True(m.Gil <= limit, $"{m.Gil} of {limit}"));
            Assert.DoesNotContain(use.Plantings, p => p.HarvestedAt < garden.Now - CrossMonth.Keeps - TimeSpan.FromDays(32));
            var first = garden.Log.Latest.Where(h => h.Crops.ContainsKey(Onion)).Min(h => h.At);
            grown += Owned(garden);
            weeks += (garden.Now - first).TotalDays / 7;
            gil += garden.Spent;

            // What it counted month by month is what was really spent, apart from what it bought and then no longer needed.
            var counted = garden.Months.Sum(m => m.Gil) + garden.Course().Spent(use, garden.Offer);
            output.WriteLine($"{luck}: {Owned(garden)} onions from {(first - PlayedGarden.Start).TotalDays:0} days on, {garden.Spent:N0} gil, counted {counted:N0} ({string.Join(" ", garden.Months.Select(m => $"{m.Gil:N0}"))}), first {flow.First:N0}, limit {limit:N0}, {use.Plantings.Count} plantings");
            Assert.InRange(counted, garden.Spent * 0.92, garden.Spent * 1.03);
        }

        output.WriteLine($"{grown / weeks:0.00} a week where {flow!.Weekly:0.00} were promised, {gil / grown:N0} each where {flow.Each:N0} were");
        Assert.InRange(grown / weeks, flow.Weekly * 0.75, flow.Weekly * 1.35);
        Assert.InRange((gil - flow.First) / grown, flow.Each * 0.6, flow.Each * 1.35);
    }

    [Fact]
    public void ItPausesWithEnoughAndGoesOnWithFewer()
    {
        var (garden, ways) = Garden(2);
        garden.Begin(Onions, ways.Best!.Strategy.Copy(), more: u => u.Enough = 3);
        garden.Play(120, () => garden.Use.Full);
        Assert.True(garden.Use.Full && Owned(garden) >= 3, $"{Owned(garden)}");
        Assert.Empty(garden.Shares().ToGet);
        Assert.DoesNotContain(garden.Use.Plantings, p => p.PlantedAt is null);

        // What grows is still harvested, and nothing is planted.
        var planted = garden.Use.Plantings.Count(p => p.PlantedAt is not null);
        garden.Play(20);
        Assert.Equal(planted, garden.Use.Plantings.Count(p => p.PlantedAt is not null));
        Assert.All(garden.Use.Plantings, p => Assert.NotNull(p.HarvestedAt));
        Assert.Null(garden.Use.DoneAt);

        // The player uses some of them.
        garden.Bags[Crops.Find(Onion)!.Item] = 2;
        garden.Play(3);
        Assert.False(garden.Use.Full);
        Assert.True(garden.Use.Plantings.Count(p => p.PlantedAt is not null) > planted);
    }

    [Fact]
    public void FinishingItPlantsNothingMoreAndEndsWithTheLastHarvest()
    {
        var (garden, ways) = Garden(1, pots: 2);
        garden.Begin(Onions, ways.Best!.Strategy.Copy(), more: u => u.Pots = true);
        garden.Play(40);
        var (planted, spent) = (garden.Use.Plantings.Count(p => p.PlantedAt is not null), garden.Spent);
        garden.Use.Ends = true;
        garden.Play(1);
        Assert.Null(garden.Use.DoneAt);
        garden.Play(20);
        Assert.NotNull(garden.Use.DoneAt);
        Assert.All(garden.Use.Plantings, p => Assert.NotNull(p.HarvestedAt));
        Assert.Equal((planted, spent), (garden.Use.Plantings.Count, garden.Spent));
    }

    [Fact]
    public void ItAsksBeforeItGoesOverTheMonthsLimitAndGoesOnInTheNextOne()
    {
        // The player never answers.
        var (garden, ways) = Garden(3, answers: _ => { });
        garden.Begin(Onions, ways.Best!.Strategy.Copy(), more: u => u.Limits!.Gil = 60_000);
        garden.Play(29, () => garden.Use.Asks is not null);
        var asks = garden.Use.Asks!;
        Assert.Equal([CrossAsk.Gil], garden.Use.Limits!.Beyond(asks));
        Assert.True(garden.Spent <= 60_000);
        var planted = garden.Use.Plantings.Count(p => p.PlantedAt is not null);
        garden.Play(40, () => garden.Now.Month == 2 && garden.Now.Day > 2);
        Assert.Null(garden.Use.Asks);
        Assert.True(garden.Use.Plantings.Count(p => p.PlantedAt is not null) > planted);
        Assert.Equal(60_000, garden.Use.Limits!.Gil);

        // It has settled for less than it could grow by now, so it takes a lower limit to ask once more. Whoever agrees isn't
        // asked again in the same month.
        garden.Use.Limits!.Gil = 25_000;
        garden.Play(150, () => garden.Use.Asks is not null);
        Assert.NotNull(garden.Use.Asks);
        CrossLimits.Allow(garden.Use);
        var (month, asked) = (garden.Now.Month, 0);
        garden.Play(31, () =>
        {
            asked += garden.Use.Asks is null ? 0 : 1;
            return garden.Now.Month != month;
        });
        Assert.Equal(0, asked);
    }

    [Fact]
    public void APlanForASetNumberGoesFirst()
    {
        var (garden, ways) = Garden(0, pots: 2);
        garden.Begin(Onions, ways.Best!.Strategy.Copy(), more: u => u.Pots = true);
        garden.Play(10);
        var six = CrossWays.Of(garden.Course().Asking(Table, new(Kukuru, 6), CrossPatch.Of(Homes(), garden.Now), i => prices.GetValueOrDefault(i) ?? new())).Best!;
        garden.Begin(new(Kukuru, 6), six.Strategy.Copy(), six.Kind);
        Assert.Equal([false, true], garden.Uses.Select(u => u.Keeps));
        garden.Play(60, () => garden.Uses[0].DoneAt is not null);
        Assert.NotNull(garden.Uses[0].DoneAt);
        Assert.Null(garden.Uses[1].DoneAt);
        Assert.Null(garden.Uses[1].Asks);

        // And the other one has all beds again.
        garden.Play(30);
        Assert.True(garden.Uses[1].Plantings.Where(p => p is { PlantedAt: not null, HarvestedAt: null, Patch: > 0 }).Select(p => p.Home).Distinct().Count() == 2);
        Assert.True(garden.Uses[1].Grown > 0);
    }

    [Fact]
    public void ItKeepsSeedsComing()
    {
        PlayedGarden garden = new(Homes(), Table, prices, 1);
        CrossAim seeds = new(Kukuru, 0, Crops: false) { Keeps = true };
        var ways = CrossWays.Of(garden.Course().Asking(Table, seeds, CrossPatch.Of(Homes(), PlayedGarden.Start), i => prices.GetValueOrDefault(i) ?? new()));
        garden.Begin(seeds, ways.Best!.Strategy.Copy(), ways.Best.Kind);
        garden.Play(60, () => garden.Use.Asks is not null);
        Assert.Null(garden.Use.Asks);
        Assert.Null(garden.Use.DoneAt);
        var weekly = ways.Best.Dates!.Flow!.Weekly;
        output.WriteLine($"{garden.Use.Grown} seeds counted, {garden.Held(Seed(Kukuru))} there, {weekly:0.0} a week promised, {garden.Spent:N0} gil");
        Assert.Equal(garden.Held(Seed(Kukuru)), garden.Use.Grown);
        Assert.InRange(garden.Use.Grown, weekly * 4, weekly * 11);
    }

    [Fact]
    public void TwoOfThemGrowInTheirOwnGardens()
    {
        var (garden, ways) = Garden(1);
        garden.Begin(Onions, ways.Best!.Strategy.Copy(), more: u => u.Limits!.Homes.RemoveAll(h => h != garden.Homes[0].Id));
        CrossAim figs = new(Fig, 0, Crops: true) { Keeps = true };
        var fig = CrossWays.Of(garden.Course().Asking(Table, figs, CrossPatch.Of([garden.Homes[1]], garden.Now), i => prices.GetValueOrDefault(i) ?? new())).Best!;
        garden.Begin(figs, fig.Strategy.Copy(), fig.Kind, more: u => u.Limits!.Homes.RemoveAll(h => h != garden.Homes[1].Id));
        garden.Play(60);
        Assert.All(garden.Uses[0].Plantings, p => Assert.Equal(garden.Homes[0].Id, p.Home));
        Assert.All(garden.Uses[1].Plantings, p => Assert.Equal(garden.Homes[1].Id, p.Home));
        Assert.True(garden.Uses[0].Grown > 0 && garden.Uses[1].Grown > 50, $"{garden.Uses[0].Grown} {garden.Uses[1].Grown}");
        Assert.All(garden.Uses, u => Assert.Null(u.Asks));
    }
}
