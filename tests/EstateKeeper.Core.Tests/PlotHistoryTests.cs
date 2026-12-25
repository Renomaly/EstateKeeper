using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What the Lottery history of a plot shows, for itself and for the same spot elsewhere.</summary>
public class PlotHistoryTests
{
    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Cycle = Clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(90));

    private static DateTimeOffset Ago(int cycles) => Clock.CycleAt(Cycle.EntryStartsAt.AddDays(-9 * cycles)).EntryStartsAt;

    private static CycleOutcome Final(string world, int ward, int plot, int entries, int cyclesAgo = 1, ResidentialDistrict district = ResidentialDistrict.Empyreum) => new()
    {
        World = world, District = district, Ward = ward, Plot = plot, CycleStart = Ago(cyclesAgo), Personal = false, FreeCompany = true,
        Status = OutcomeStatus.Confirmed, ConfirmedEntries = entries, AtLeast = entries, SeenAt = Ago(cyclesAgo).AddDays(6),
    };

    private static LotteryObservation Count(int ward, int plot, int entries, double daysIn, int cyclesAgo = 1, ObservedPhase phase = ObservedPhase.Entry) => new()
    {
        World = "Adamantoise", District = ResidentialDistrict.Empyreum, Ward = ward, Plot = plot, CycleStart = Ago(cyclesAgo), Phase = phase,
        ObservedAt = Ago(cyclesAgo).AddDays(daysIn), Entries = entries,
    };

    private static PlotPast Past(IEnumerable<CycleOutcome> shared, IEnumerable<LotteryObservation>? counts = null, LotteryHistoryData? own = null, DateTimeOffset? now = null) =>
        PlotHistory.For("Adamantoise", ResidentialDistrict.Empyreum, 2, 58, own ?? new(), shared, counts ?? [], w => w is "Gilgamesh" or "Adamantoise", now ?? Cycle.EndsAt);

    [Theory]
    [InlineData(1, 31)]
    [InlineData(30, 60)]
    [InlineData(31, 1)]
    [InlineData(58, 28)]
    [InlineData(60, 30)]
    public void TheOtherHalfOfAWardRepeatsTheFirst(int plot, int other) => Assert.Equal(other, PlotHistory.OtherHalf(plot));

    [Fact]
    public void KeepsThePlotItsOwnWorldAndOtherWorldsApart()
    {
        var past = Past(
        [
            Final("Adamantoise", 2, 58, 9),
            Final("Adamantoise", 8, 58, 5, cyclesAgo: 2),
            Final("Adamantoise", 2, 28, 7),                       // the same ward's other half
            Final("Gilgamesh", 2, 58, 3),
            Final("Tonberry", 2, 58, 4),                          // another data centre
            Final("Adamantoise", 8, 57, 6),                       // another spot
            Final("Adamantoise", 8, 58, 6, 1, ResidentialDistrict.Mist),
        ]);
        Assert.Equal([(2, 58, 9)], past.Here.Select(p => (p.Ward, p.Plot, p.Entries!.Value)));
        Assert.Equal([(2, 28, 7), (8, 58, 5)], past.Wards.Select(p => (p.Ward, p.Plot, p.Entries!.Value)));
        Assert.Equal([("Gilgamesh", 3)], past.Worlds.Select(p => (p.World, p.Entries!.Value)));
        Assert.True(past.Wards[0] is { Personal: false, FreeCompany: true, Final: true });
        Assert.Equal(Ago(2), past.Since);
    }

    [Fact]
    public void ALotteryWithoutAFinalCountShowsTheHighestSeen()
    {
        var past = Past([Final("Adamantoise", 8, 28, 12)],
        [
            Count(2, 58, 4, 1), Count(2, 58, 11, 4),
            Count(8, 28, 10, 4.9), Count(8, 28, 12, 6.5, phase: ObservedPhase.Results), // its final count is known
        ]);
        Assert.Equal([(11, false)], past.Here.Select(p => (p.Entries!.Value, p.Final)));
        Assert.Equal([(12, true)], past.Wards.Select(p => (p.Entries!.Value, p.Final)));
    }

    [Fact]
    public void ALotteryThatStillTakesEntriesIsLeftOut()
    {
        var counts = new[] { Count(2, 58, 4, 1, cyclesAgo: 0) };
        Assert.Empty(Past([], counts, now: Cycle.EntryStartsAt.AddDays(4.9)).Here);
        Assert.Single(Past([], counts, now: Cycle.EntryStartsAt.AddDays(5)).Here);
    }

    [Fact]
    public void WithoutAnyHistoryThereIsNoStart()
    {
        var past = Past([]);
        Assert.Null(past.Since);
        Assert.Empty(past.Here);
        Assert.Empty(past.Wards);
        Assert.Empty(past.Worlds);
    }
}
