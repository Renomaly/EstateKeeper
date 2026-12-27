using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Lists with a spending limit of their own, such as a growing plan's, in a run with other lists.</summary>
public class RunCapTests
{
    private const uint Soil = 7766, Seeds = 8182;

    private static readonly DateTimeOffset Now = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid Onions = Guid.NewGuid(), Lemons = Guid.NewGuid();

    // Both plans need the same soil, the onions four of it and the lemons six.
    private static readonly List<RunShare> Shares = [new(Onions, Soil, 4), new(Lemons, Soil, 6), new(Onions, Seeds, 2)];

    private static RunLedger Ledger(long onions, long lemons = 100_000) => new()
    {
        Limit = 50_000, Started = Now, Shares = [.. Shares], Caps = [new(Onions, "Onions", onions), new(Lemons, "Lemons", lemons)],
    };

    private static LedgerEntry Buy(RunLedger ledger, uint item, int quantity, long price, bool arrives = true)
    {
        var entry = ledger.Plan(item, $"Item {item}", "World", true, quantity, price, Now)!;
        Assert.True(ledger.Send(entry, 0, 1_000_000, Now));
        if (arrives)
        {
            ledger.Observe(entry, quantity, 1_000_000 - price, false, Now);
        }

        return entry;
    }

    [Fact]
    public void EachListPaysForThePiecesItGets()
    {
        // A stack of six: four for the onions, and the first two of the lemons'. The next stack has two too many.
        var parts = RunCosts.Of(Shares, null, [(Soil, 6, 6_001), (Soil, 6, 9_000), (Seeds, 1, 500)]);
        Assert.Equal([new(Onions, Soil, 4, 4_000), new(Lemons, Soil, 2, 2_001)], parts[0]);
        Assert.Equal([new(Lemons, Soil, 6, 9_000)], parts[1]);
        Assert.Equal([new(Onions, Seeds, 1, 500)], parts[2]);

        // What nobody needs any more goes with the last list that did, and a run of one list pays for all of it.
        Assert.Equal([new(Lemons, Soil, 3, 300)], RunCosts.Of(Shares, null, [(Soil, 10, 1_000), (Soil, 3, 300)])[1]);
        Assert.Equal([new(Onions, Soil, 6, 6_001)], RunCosts.Of([], Onions, [(Soil, 6, 6_001)])[0]);
    }

    [Fact]
    public void NothingIsBoughtThatTakesAListOverItsOwnLimit()
    {
        var ledger = Ledger(onions: 5_000);
        Assert.Null(ledger.OverCap(Soil, false, 4, 5_000));
        Assert.Equal((Onions, 5_000L), (ledger.OverCap(Soil, false, 4, 5_001)!.ListId, ledger.OverCap(Soil, false, 4, 5_001)!.Left));
        Assert.Null(ledger.Plan(Soil, "Soil", "World", true, 4, 5_001, Now));

        // Of a stack of ten the onions only pay their four tenths, and the lemons' limit covers the rest.
        Assert.Null(ledger.OverCap(Soil, false, 10, 12_500));
        Assert.Equal(Onions, ledger.OverCap(Soil, false, 10, 12_510)!.ListId);

        // What they have paid counts, and the lemons go on when the onions have nothing left.
        Buy(ledger, Soil, 4, 4_000);
        Assert.Equal((1_000L, null), (ledger.OverCap(Seeds, false, 1, 1_001)!.Left, ledger.OverCap(Seeds, false, 1, 1_000)));
        Assert.Null(ledger.OverCap(Soil, false, 6, 20_000));
    }

    [Fact]
    public void APurchaseInDoubtCountsUntilItFails()
    {
        var ledger = Ledger(onions: 5_000);
        var sent = Buy(ledger, Soil, 4, 4_500, arrives: false);
        Assert.Equal((4, 4_500L), (ledger.Parts().Single().Pieces, ledger.Parts().Single().Gil));
        Assert.Equal(500, ledger.OverCap(Seeds, false, 1, 501)!.Left);
        Assert.Equal(PurchaseState.Failed, ledger.Observe(sent, 0, 1_000_000, true, Now));
        Assert.Empty(ledger.Parts());
        Assert.Null(ledger.OverCap(Seeds, false, 1, 501));
    }

    [Theory]
    [InlineData(5_000, 4, 5_000)] // Its own limit.
    [InlineData(80_000, 4, 50_000)] // The run's.
    [InlineData(0, 4, 0)]
    [InlineData(5_000, 10, 12_502)] // The onions pay for four of ten, rounded down.
    public void TheRoomForAPurchaseIsWhatAllLimitsLeave(long onions, int quantity, long room)
    {
        var ledger = Ledger(onions);
        Assert.Equal(room, ledger.RoomFor(Soil, false, quantity));
        Assert.Null(ledger.OverCap(Soil, false, quantity, room));
    }

    [Fact]
    public void ARunIsAllowedNoMoreThanItsListsMaySpend()
    {
        RunAuthorisation Asks(long left, long part) => new(20_000, 10, 0) { Capped = [(new(Onions, "Onions", left), part)] };

        // The onions' part is 12,000, and 13,200 with the tolerance. The other lists keep theirs.
        Assert.Equal((22_000L, 0), (Asks(left: 50_000, part: 12_000).Limit, Asks(50_000, 12_000).Short.Count));
        Assert.Equal((21_800L, 0), (Asks(left: 13_000, part: 12_000).Limit, Asks(13_000, 12_000).Short.Count));
        Assert.Equal((Onions, 12_000L), (Asks(left: 11_999, part: 12_000).Short.Single().Cap.ListId, Asks(11_999, 12_000).Short.Single().Part));

        // One that goes on after an interruption keeps the smaller of the two.
        Assert.Equal(5_000, (Asks(50_000, 12_000) with { Carried = 5_000 }).Limit);
        Assert.Equal(21_800, (Asks(13_000, 12_000) with { Carried = 30_000 }).Limit);
        Assert.Equal(30_000, new RunAuthorisation(20_000, 10, 0) { Carried = 30_000 }.Limit);
    }
}
