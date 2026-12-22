using EstateKeeper.Core.Entries;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Tests;

/// <summary>This period's saved data must follow the period when the lottery schedule moves (audit N-1, QA Q-2 and Q-3).</summary>
public class ScheduleMoveTests
{
    // Entries 16 Dec 14:59 UTC to 21 Dec 14:59, results to 25 Dec 14:59.
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Start = new(2026, 12, 16, 14, 59, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset EarlierStart = Start.AddDays(-9);

    private readonly LotteryClock clock = new();
    private readonly EstateData data = new();
    private readonly LotteryHistory history = new(new LotteryHistoryData());

    private EntryLedger Ledger => new(data.Entries, clock);

    private ScheduleMoved? Move(double hours, DateTimeOffset? at = null)
    {
        var state = new LotteryClock().StateAt(at ?? Now);
        return ScheduleMove.Observe(data, history, clock, state.Phase, state.PhaseEndsAt.AddHours(hours), at ?? Now);
    }

    private static LotteryEntry Entry(int plot = 19) => new()
    {
        CharacterId = 1, World = "Adamantoise", District = ResidentialDistrict.Mist, Ward = 12, Plot = plot, Deposit = 3_000_000,
    };

    private static LotteryObservation Seen(DateTimeOffset cycle, DateTimeOffset at, int entries) => new()
    {
        World = "Adamantoise", District = ResidentialDistrict.Mist, Ward = 12, Plot = 19, CycleStart = cycle, ObservedAt = at, Entries = entries, Phase = ObservedPhase.Entry,
    };

    [Theory]
    [InlineData(2)]
    [InlineData(-2)]
    [InlineData(30)]
    public void Entries_stay_in_their_period(double hours)
    {
        var entry = Ledger.Add(Entry(), Now);

        var moved = Move(hours);

        Assert.Equal(new ScheduleMoved(Start, Start.AddHours(hours), 1), moved);
        Assert.Same(entry, Assert.Single(Ledger.InCycle(Now)));
        Assert.Throws<InvalidOperationException>(() => Ledger.Add(Entry(20), Now));
        Assert.Equal(clock.CycleAt(Now), Ledger.CycleOf(entry));
        Assert.Empty(Ledger.ActionItems(Now));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-2)]
    public void Earlier_entries_keep_their_period_and_refund_deadline(double hours)
    {
        var lost = Entry();
        lost.CycleStart = EarlierStart;
        lost.Outcome = EntryOutcome.Lost;
        data.Entries.Add(lost);
        var due = Assert.Single(Ledger.ActionItems(Now)).DueAt;

        Move(hours);

        Assert.Equal(EarlierStart, lost.CycleStart);
        Assert.Equal(due, Assert.Single(Ledger.ActionItems(Now)).DueAt);
    }

    [Fact]
    public void Entry_follows_a_move_found_just_after_the_old_schedule_changed_period()
    {
        // By the old schedule a new period began an hour ago; PaissaDB shows the results still open for another hour.
        var entry = Entry();
        entry.CycleStart = EarlierStart;
        data.Entries.Add(entry);
        var at = Start.AddHours(1);

        var moved = ScheduleMove.Observe(data, history, clock, LotteryPhase.Results, Start.AddHours(2), at);

        Assert.Equal(new ScheduleMoved(EarlierStart, EarlierStart.AddHours(2), 1), moved);
        Assert.Same(entry, Assert.Single(Ledger.InCycle(at)));
        Assert.Equal(ActionKind.CheckResult, Assert.Single(Ledger.ActionItems(at)).Kind);
    }

    [Fact]
    public void A_move_under_a_minute_changes_nothing()
    {
        var entry = Ledger.Add(Entry(), Now);

        Assert.Null(Move(0.01));
        Assert.Equal(Start, entry.CycleStart);
        Assert.Equal(LotteryClock.DefaultAnchor, clock.Anchor);
    }

    [Fact]
    public void Assumptions_and_alert_states_follow_and_survive_a_restart()
    {
        data.OddsAssumptions.Add(new OddsAssumption { World = "Adamantoise", Ward = 1, Plot = 1, Planned = 2, CycleStart = Start });
        data.OddsAssumptions.Add(new OddsAssumption { World = "Adamantoise", Ward = 1, Plot = 2, Planned = 2, CycleStart = EarlierStart });
        data.OpportunityAlerts.Add(new OpportunityAlertState { WatchId = Guid.NewGuid(), CycleStart = Start, Shown = 3 });
        data.OpportunityPairsSent = [OpportunityAlerts.CycleTag(Start) + "a|b", OpportunityAlerts.CycleTag(EarlierStart) + "c|d"];

        Move(2);
        data.LotteryAnchor = clock.Anchor;
        var directory = Directory.CreateTempSubdirectory("ek-move-").FullName;
        try
        {
            var path = Path.Combine(directory, "data.json");
            new JsonFileStore<EstateData>(path).Save(data);
            var loaded = new JsonFileStore<EstateData>(path).Load().Value;
            var current = new LotteryClock(loaded.LotteryAnchor).CycleAt(Now).EntryStartsAt;

            Assert.Equal(Start.AddHours(2), current);
            Assert.Equal(1, Assert.Single(loaded.OddsAssumptions, a => a.CycleStart == current).Plot);
            Assert.Equal(current, Assert.Single(loaded.OpportunityAlerts).CycleStart);
            Assert.Equal([OpportunityAlerts.CycleTag(current) + "a|b", OpportunityAlerts.CycleTag(EarlierStart) + "c|d"], loaded.OpportunityPairsSent);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Counts_follow_without_changing_a_snapshot_being_read_and_earlier_periods_stay()
    {
        history.Data.Observations.AddRange([Seen(EarlierStart, EarlierStart.AddDays(1), 5), Seen(Start, Start.AddHours(1), 7), Seen(Start, Start.AddDays(1), 9)]);
        history.Data.Predictions.Add(new PredictionRecord { World = "Adamantoise", Ward = 12, Plot = 19, CycleStart = Start, MadeAt = Now });
        history.Data.Supply.Add(new SupplyCensus { World = "Adamantoise", CycleStart = Start, ObservedAt = Now });
        history.RefreshOutcomes(clock, Now);
        var snapshot = history.Data.Snapshot();
        var to = Start.AddHours(2);

        Move(2);

        Assert.Equal([EarlierStart, to, to], history.Data.Observations.Select(o => o.CycleStart));
        Assert.Equal([EarlierStart, to], history.Data.Outcomes.Select(o => o.CycleStart).Order());
        Assert.Equal(to, Assert.Single(history.Data.Predictions).CycleStart);
        Assert.Equal(to, Assert.Single(history.Data.Supply).CycleStart);
        Assert.Equal([EarlierStart, Start, Start], snapshot.Observations.Select(o => o.CycleStart));
        Assert.Equal(Start, Assert.Single(snapshot.Predictions).CycleStart);

        // The clean-up at the next start keeps the count seen before the period's new start.
        Assert.Equal(0, history.Sanitize().InvalidRemoved);
        Assert.Equal(3, history.Data.Observations.Count);
    }
}
