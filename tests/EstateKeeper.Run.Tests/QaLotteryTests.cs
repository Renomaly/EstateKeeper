#if QA_BUILD
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>The test lottery: either phase on any day, one entry followed to its result, and nothing left behind.</summary>
public sealed class QaLotteryTests
{
    private static readonly DateTimeOffset InEntry = LotteryClock.DefaultAnchor.AddDays(2);
    private static readonly DateTimeOffset InResults = LotteryClock.DefaultAnchor.AddDays(7);

    private readonly LotteryClock clock = new();
    private readonly List<LotteryEntry> entries = [Entry(1)];
    private readonly List<PlotChoice> choices = [];
    private readonly QaLottery lottery;

    public QaLotteryTests()
    {
        entries[0].CycleStart = clock.Anchor;
        lottery = new QaLottery(clock, entries, choices);
    }

    public static TheoryData<int> Hours => [.. Enumerable.Range(0, 9 * 24)];

    [Theory]
    [MemberData(nameof(Hours))]
    public void Either_phase_can_be_reached_at_any_time_and_put_back(int hour)
    {
        var now = LotteryClock.DefaultAnchor.AddHours(hour);
        foreach (var (name, phase) in new[] { ("entry", LotteryPhase.Entry), ("results", LotteryPhase.Results), ("entry", LotteryPhase.Entry) })
        {
            var stays = clock.StateAt(now).Phase == phase;
            Assert.Null(lottery.MoveTo(name, now));
            var state = clock.StateAt(now);
            Assert.Equal(phase, state.Phase);
            if (!stays)
            {
                Assert.Equal(QaLottery.Left, state.PhaseEndsAt - now);
            }
        }

        Assert.True(lottery.PutBack());
        Assert.Equal(new LotteryClock().StateAt(now), clock.StateAt(now));
        Assert.Equal((1, LotteryClock.DefaultAnchor), (Assert.Single(entries).Ward, entries[0].CycleStart));
        Assert.False(lottery.PutBack());
    }

    [Fact]
    public void An_entry_placed_in_the_test_waits_for_its_result_in_the_next_phase()
    {
        lottery.MoveTo("entry", InResults);
        Assert.Empty(entries);
        var ledger = new EntryLedger(entries, clock);
        var placed = ledger.Add(Entry(5), InResults);

        lottery.MoveTo("results", InResults);

        Assert.Same(placed, ledger.AwaitingResult(1, placed.District, placed.Ward, placed.Plot, InResults));
        Assert.Same(placed, Assert.Single(ledger.InCycle(InResults)));
        ledger.SetOutcome(placed.Id, EntryOutcome.Lost);
        Assert.Same(placed, ledger.RefundCandidate(1, new PlacardVisit(1, placed.District, placed.Ward, placed.Plot, InResults), placed.Deposit, InResults));
    }

    [Fact]
    public void A_plot_picked_in_the_test_is_still_picked_in_the_next_phase_and_gone_afterwards()
    {
        var picked = new PlotChoices(choices);
        picked.Choose(1, Live(3), null, PlotChoices.PeriodFor(clock.StateAt(InResults)), InResults);

        lottery.MoveTo("entry", InResults);
        Assert.Empty(choices);
        lottery.MoveTo("results", InResults);
        picked.Choose(1, Live(5), null, PlotChoices.PeriodFor(clock.StateAt(InResults)), InResults);
        lottery.MoveTo("entry", InResults);

        Assert.Equal(5, picked.Of(1, PlotChoices.PeriodFor(clock.StateAt(InResults)))?.Ward);
        lottery.PutBack();
        Assert.Equal(3, picked.Of(1, PlotChoices.PeriodFor(clock.StateAt(InResults)))?.Ward);
        Assert.Single(choices);
    }

    [Fact]
    public void Only_knows_the_two_phases()
    {
        Assert.Equal("say entry or results", lottery.MoveTo("claims", InEntry));
        Assert.False(lottery.Moved);
        Assert.Single(entries);
    }

    private static LivePlot Live(int ward) => new() { World = "Adamantoise", District = ResidentialDistrict.Mist, Ward = ward, Plot = 12 };

    private static LotteryEntry Entry(int ward) => new() { CharacterId = 1, World = "Adamantoise", District = ResidentialDistrict.Mist, Ward = ward, Plot = 12, Deposit = 3_000_000 };
}
#endif
