using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Watchlist;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// The availability resolver against the real December 2026 schedule: entries 16 Dec 15:00 to 21 Dec 15:00 UTC,
/// results to 25 Dec 15:00 (EstateKeeper's clock says 14:59; PaissaDB's phase ends say 15:00).
/// </summary>
public class PlotAvailabilityTests
{
    private static readonly LotteryClock Clock = new();

    private static readonly DateTimeOffset EntriesOpened = new(2026, 12, 16, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset EntriesClose = new(2026, 12, 21, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CycleEnds = new(2026, 12, 25, 15, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset LastEntriesClosed = new(2026, 12, 12, 15, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset EntryNow = new(2026, 12, 19, 4, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ResultsNow = new(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset NextEntryNow = new(2026, 12, 27, 0, 0, 0, TimeSpan.Zero);

    private static LivePlot Plot(LottoPhase phase, DateTimeOffset? until, int? entries, DateTimeOffset lastSeen, DateTimeOffset? firstSeen = null) => new()
    {
        World = "Adamantoise",
        District = ResidentialDistrict.Mist,
        Ward = 3,
        Plot = 7,
        Size = PlotSize.Small,
        IsLottery = true,
        AllowsPersonal = true,
        Phase = phase,
        PhaseUntil = until,
        Entries = entries,
        LastUpdated = lastSeen,
        FirstSeen = firstSeen ?? lastSeen,
    };

    private static PlotStatus At(LivePlot plot, DateTimeOffset now) => PlotAvailability.Resolve(plot, Clock, now);

    [Fact]
    public void AScanThisEntryPeriodConfirmsEntries()
    {
        var status = At(Plot(LottoPhase.Entry, EntriesClose, 30, EntryNow.AddHours(-3)), EntryNow);
        Assert.Equal(PlotAvailabilityStatus.TakingEntries, status.Status);
        Assert.True(status.Confirmed);
        Assert.True(status.CountIsCurrent);
        Assert.Equal(PlotCycle.This, status.Cycle());
    }

    [Fact]
    public void AnExpiredPhaseIsNeverProofOfEntries()
    {
        // Last seen in the draw that ended on 16 Dec, with entries: probably won, so only All shows it.
        var won = At(Plot(LottoPhase.Results, EntriesOpened, 12, EntriesOpened.AddDays(-2)), EntryNow);
        Assert.Equal(PlotAvailabilityStatus.AwaitingConfirmation, won.Status);
        Assert.Equal(AvailabilityReason.ProbablyWon, won.Reason);
        Assert.False(won.CountIsCurrent);
        Assert.Null(won.Cycle());
        Assert.Equal(PlotCycle.This, won.Cycle(includeUnconfirmed: true));
        Assert.Contains("12 entries", won.Explanation, StringComparison.Ordinal);

        // An entry phase from the lottery before, never scanned in its results period: the same.
        var older = At(Plot(LottoPhase.Entry, LastEntriesClosed, 4, LastEntriesClosed.AddDays(-1)), EntryNow);
        Assert.Equal(PlotAvailabilityStatus.AwaitingConfirmation, older.Status);
        Assert.False(older.CountIsCurrent);
    }

    [Fact]
    public void OnlyAFinalZeroMeansNobodyEntered()
    {
        // A results-period count is final, so 0 means the plot relists.
        var empty = At(Plot(LottoPhase.Results, EntriesOpened, 0, EntriesOpened.AddDays(-2)), EntryNow);
        Assert.Equal(PlotAvailabilityStatus.ExpectedRelist, empty.Status);
        Assert.Equal(AvailabilityReason.NoEntriesLastDraw, empty.Reason);
        Assert.False(empty.Confirmed);
        Assert.Equal(PlotCycle.This, empty.Cycle());
        Assert.Equal("Expected to take entries", empty.Label);

        // An entry-period 0 could still have grown, and a missing count is never read as 0.
        Assert.Equal(PlotAvailabilityStatus.AwaitingConfirmation, At(Plot(LottoPhase.Entry, LastEntriesClosed, 0, LastEntriesClosed.AddDays(-3)), EntryNow).Status);
        Assert.Equal(PlotAvailabilityStatus.AwaitingConfirmation, At(Plot(LottoPhase.Results, EntriesOpened, null, EntriesOpened.AddDays(-2)), EntryNow).Status);
    }

    [Fact]
    public void AnUnclaimedPlotIsExpectedOnceSeenAfterTheClaimWindow()
    {
        // Listed since 1 Dec, last placard in the results period with entries, then a ward scan after entries opened
        // still showed it for sale: the winner didn't claim it.
        var plot = Plot(LottoPhase.Results, EntriesOpened, 9, EntriesOpened.AddHours(20), new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var status = At(plot, EntryNow);
        Assert.Equal(PlotAvailabilityStatus.ExpectedRelist, status.Status);
        Assert.Equal(AvailabilityReason.StillForSale, status.Reason);
        Assert.False(status.CountIsCurrent);

        // A listing that started after entries opened says nothing about this lottery.
        Assert.Equal(PlotAvailabilityStatus.AwaitingConfirmation, At(Plot(LottoPhase.Unknown, null, null, EntryNow.AddHours(-1), EntriesOpened.AddDays(1)), EntryNow).Status);
    }

    [Fact]
    public void UnavailablePlotsJoinTheNextLottery()
    {
        var plot = Plot(LottoPhase.Unavailable, CycleEnds, null, EntryNow.AddHours(-6));
        var now = At(plot, EntryNow);
        Assert.Equal(PlotAvailabilityStatus.Upcoming, now.Status);

        // The time every other page has for it, though PaissaDB says a minute later.
        Assert.Equal(Clock.CycleAt(EntryNow).EndsAt, now.OpensAt);
        Assert.Equal(CycleEnds.AddMinutes(-1), now.OpensAt);
        Assert.Equal(PlotCycle.Next, now.Cycle());
        Assert.Equal(PlotCycle.Next, At(plot, ResultsNow).Cycle());

        // Once its wait is over it is expected, not confirmed, until someone scans it.
        var later = At(plot, NextEntryNow);
        Assert.Equal(PlotAvailabilityStatus.ExpectedRelist, later.Status);
        Assert.Equal(AvailabilityReason.UnavailableEnded, later.Reason);
        Assert.Equal(PlotCycle.This, later.Cycle());
    }

    [Fact]
    public void APlotFollowsTheCycleThroughEntriesDrawAndRelisting()
    {
        var busy = Plot(LottoPhase.Entry, EntriesClose, 40, EntryNow);
        Assert.Equal(PlotAvailabilityStatus.TakingEntries, At(busy, EntryNow).Status);

        var drawing = At(busy, ResultsNow);
        Assert.Equal(PlotAvailabilityStatus.InDraw, drawing.Status);
        Assert.True(drawing.CountIsCurrent);
        Assert.Equal(PlotCycle.This, drawing.Cycle());

        // The next entry period: 40 entries, never rescanned, so probably won.
        Assert.Equal(PlotAvailabilityStatus.AwaitingConfirmation, At(busy, NextEntryNow).Status);

        // A results scan with no entries relists in the next lottery.
        var quiet = Plot(LottoPhase.Results, CycleEnds, 0, ResultsNow.AddHours(-3));
        Assert.Equal(PlotAvailabilityStatus.InDraw, At(quiet, ResultsNow).Status);
        Assert.Equal(PlotAvailabilityStatus.ExpectedRelist, At(quiet, NextEntryNow).Status);
    }

    [Fact]
    public void InTheResultsPeriodUnscannedPlotsAwaitConfirmation()
    {
        // It joined this lottery when its wait ended on 16 Dec, but nobody scanned it, so its count is unknown.
        var status = At(Plot(LottoPhase.Unavailable, EntriesOpened, null, EntriesOpened.AddDays(-2)), ResultsNow);
        Assert.Equal(PlotAvailabilityStatus.AwaitingConfirmation, status.Status);
        Assert.Equal(AvailabilityReason.DrawUnscanned, status.Reason);
        Assert.Null(status.Cycle());
        Assert.Equal(PlotCycle.Next, status.Cycle(includeUnconfirmed: true));
    }

    [Fact]
    public void MissingDataStaysUnknown()
    {
        var status = At(Plot(LottoPhase.Unknown, null, null, default), EntryNow);
        Assert.Equal(PlotAvailabilityStatus.AwaitingConfirmation, status.Status);
        Assert.Null(status.ObservedAt);
        Assert.False(status.CountIsCurrent);

        var firstCome = Plot(LottoPhase.Unknown, null, null, EntryNow);
        firstCome.IsLottery = false;
        Assert.Equal(PlotAvailabilityStatus.ForSale, At(firstCome, EntryNow).Status);
        Assert.Equal(PlotCycle.This, At(firstCome, ResultsNow).Cycle());
    }

    [Fact]
    public void NewerDataReconcilesAtOnceAndDelayedDataIsIgnored()
    {
        var worlds = new List<LiveWorld>
        {
            new() { World = "Adamantoise", Plots = [Plot(LottoPhase.Results, EntriesOpened, 12, EntriesOpened.AddDays(-2))] },
        };
        var plot = worlds[0].Plots[0];
        Assert.Equal(PlotAvailabilityStatus.AwaitingConfirmation, At(plot, EntryNow).Status);

        // A placard read this period confirms it, replacing the expired phase.
        var placard = new PlacardInfo(ResidentialDistrict.Mist, 3, 7, PlotSize.Small, 3750000, false, true) { Participants = 2 };
        var revision = worlds[0].Revision;
        Assert.NotNull(PaissaFeed.ApplyPlacard(worlds, "Adamantoise", placard, EntryNow.AddMinutes(-5), EntriesClose));
        Assert.True(worlds[0].Revision > revision);
        var status = At(plot, EntryNow);
        Assert.Equal(PlotAvailabilityStatus.TakingEntries, status.Status);
        Assert.True(status.CountIsCurrent);

        // A PaissaDB update scanned before that placard arrives late: it doesn't undo it.
        var late = Event(phase: 2, until: EntriesOpened, entries: 12, seen: EntriesOpened.AddDays(-1));
        Assert.Null(PaissaFeed.Apply(worlds, late, id => id == 73 ? "Adamantoise" : null, EntryNow));
        Assert.Equal(PlotAvailabilityStatus.TakingEntries, At(worlds[0].Plots[0], EntryNow).Status);

        // A newer one applies.
        var newer = Event(phase: 1, until: EntriesClose, entries: 5, seen: EntryNow.AddMinutes(-1));
        Assert.NotNull(PaissaFeed.Apply(worlds, newer, id => id == 73 ? "Adamantoise" : null, EntryNow));
        Assert.Equal(5, worlds[0].Plots[0].Entries);
    }

    [Fact]
    public void OldPhasesNeverAnnounceAPlotAsOpen()
    {
        var watch = new WatchedPlot { World = "Adamantoise", District = ResidentialDistrict.Mist, Ward = 3, Plot = 7 };
        var before = new List<WatchSnapshot> { new() { WatchId = watch.Id, Listed = true, Taking = false } };
        var stale = Plot(LottoPhase.Entry, LastEntriesClosed, 8, LastEntriesClosed.AddDays(-1));
        bool Taking(LivePlot p) => PlotAvailability.IsTakingEntries(p, Clock, EntryNow);

        Assert.Empty(LoginSummaries.Watchlist([watch], before, _ => (true, stale), Taking));
        Assert.False(Assert.Single(LoginSummaries.Snapshot([watch], before, _ => (true, stale), Taking)).Taking);

        var fresh = Plot(LottoPhase.Entry, EntriesClose, 8, EntryNow.AddHours(-1));
        Assert.Equal(SummaryRowKind.WatchOpened, Assert.Single(LoginSummaries.Watchlist([watch], before, _ => (true, fresh), Taking)).Kind);
    }

    [Fact]
    public void EveryStatusReadsTheSameWayEverywhere()
    {
        // QA on PR 48: one plot read "Not scanned" in a list and "Awaiting confirmation" on its card. Narrow columns use
        // ShortLabel, the rest Label; both must start with the same word so a plot never reads two ways.
        foreach (var status in Enum.GetValues<PlotAvailabilityStatus>())
        {
            var resolved = new PlotStatus(status, AvailabilityReason.NoRecentScan, null, null, false, EntryPeriod: true);
            Assert.StartsWith(resolved.ShortLabel.Split(' ')[0], resolved.Label, StringComparison.Ordinal);
            Assert.DoesNotContain("scanned", resolved.Label, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal("Unconfirmed", At(Plot(LottoPhase.Results, EntriesOpened, 12, EntriesOpened.AddDays(-2)), EntryNow).Label);

        // QA on PR 49: a next-cycle plot is confirmed but has no count from this lottery, so lists show its status too.
        var nextCycle = At(Plot(LottoPhase.Unavailable, CycleEnds, null, EntryNow.AddHours(-4)), EntryNow);
        Assert.True(nextCycle.Confirmed);
        Assert.False(nextCycle.InCurrentLottery);
        Assert.Equal("Opens next cycle", nextCycle.Label);
        Assert.True(At(Plot(LottoPhase.Entry, EntriesClose, 3, EntryNow), EntryNow).InCurrentLottery);
    }

    private static string Event(int phase, DateTimeOffset until, int entries, DateTimeOffset seen) =>
        "{\"type\": \"plot_update\", \"data\": {\"world_id\": 73, \"district_id\": 339, \"ward_number\": 2, \"plot_number\": 6, \"size\": 0,"
        + " \"price\": 3750000, \"last_updated_time\": " + seen.ToUnixTimeSeconds() + ", \"first_seen_time\": 1764000000,"
        + " \"purchase_system\": 5, \"lotto_entries\": " + entries + ", \"lotto_phase\": " + phase
        + ", \"previous_lotto_phase\": null, \"lotto_phase_until\": " + until.ToUnixTimeSeconds() + "}}";
}
