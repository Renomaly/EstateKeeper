using EstateKeeper.Core.Evaluation;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Wrong and contradicting counts: what they undo, what they don't hide, and when the history says it changed.</summary>
public sealed class HistoryCorrectionTests
{
    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Cycle = Clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(90));
    private static readonly DateTimeOffset Drawn = Cycle.ResultsStartAt.AddHours(3);

    private static DateTimeOffset Day(double days) => Cycle.EntryStartsAt.AddDays(days);

    private static LivePlot Entry(int count, DateTimeOffset at, int plot = 1) => LotteryHistoryTests.Live(plot, count, at);

    private static LivePlot Final(int count, DateTimeOffset at, int plot = 1) => LotteryHistoryTests.Live(plot, count, at, LottoPhase.Results);

    private static LotteryHistory Seen(params LivePlot[] sightings)
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        foreach (var s in sightings)
        {
            history.Record([s], Clock, s.LastUpdated.AddMinutes(10));
        }

        return history;
    }

    private static CycleOutcome Outcome(LotteryHistory h) => h.Data.Outcomes.Single();

    [Fact]
    public void TwoCountsForOneResultsSightingAreNotAConfirmedResult()
    {
        var h = Seen(Final(12, Drawn), Final(15, Drawn));
        Assert.DoesNotContain(true, h.Data.Observations.Select(o => o.IsUsable));
        Assert.NotEqual(OutcomeStatus.Confirmed, Outcome(h).Status);
    }

    [Fact]
    public void TwoResultsSightingsThatDisagreeAreNotAConfirmedResult()
    {
        var h = Seen(Final(12, Drawn), Final(15, Drawn.AddHours(1)));
        Assert.NotEqual(OutcomeStatus.Confirmed, Outcome(h).Status);
    }

    [Fact]
    public void TheOrderTheSameSightingsArriveInDoesNotChangeTheOutcome()
    {
        var early = Entry(14, Cycle.ResultsStartAt.AddHours(-1));
        var final = Final(12, Drawn);
        var inOrder = new LotteryHistory(new LotteryHistoryData());
        inOrder.Record([early], Clock, Drawn.AddHours(1));
        inOrder.Record([final], Clock, Drawn.AddHours(1));
        var late = new LotteryHistory(new LotteryHistoryData());
        late.Record([final], Clock, Drawn.AddHours(1));
        late.Record([early], Clock, Drawn.AddHours(1));
        Assert.Equal((Outcome(inOrder).Status, Outcome(inOrder).ConfirmedEntries), (Outcome(late).Status, Outcome(late).ConfirmedEntries));
    }

    [Fact]
    public void RebuildAndARestartCorrectAContradictedResult()
    {
        var h = Seen(Final(12, Drawn), Final(15, Drawn));
        var again = new LotteryHistory(h.Data);
        again.Sanitize();
        again.Rebuild(Clock, Cycle.EndsAt);
        Assert.NotEqual(OutcomeStatus.Confirmed, Outcome(again).Status);
    }

    [Fact]
    public void AContradictedResultTeachesNothing()
    {
        var clean = new List<LivePlot>();
        for (var i = 1; i <= 10; i++)
        {
            clean.AddRange([Entry(5, Day(0.25), i), Final(20, Drawn, i)]);
        }

        var h = Seen([.. clean]);
        Assert.True(new EntryProjection(h.Data, Clock, Cycle.EndsAt).HasLearned);
        for (var i = 1; i <= 10; i++)
        {
            h.Record([Final(40, Drawn, i)], Clock, Drawn.AddHours(1));
        }

        Assert.DoesNotContain(true, h.Data.Observations.Where(o => o.Phase == ObservedPhase.Results).Select(o => o.IsUsable));
        Assert.False(new EntryProjection(h.Data, Clock, Cycle.EndsAt).HasLearned);
    }

    [Fact]
    public void AConfirmedResultSurvivesItsSightingsExpiring()
    {
        var h = Seen(Entry(7, Day(1)), Final(12, Drawn));
        h.Record([], Clock, Drawn.AddDays(121));
        Assert.True(h.Data.Observations.Count == 0);
        h.RefreshOutcomes(Clock, Drawn.AddDays(121));
        Assert.Equal((OutcomeStatus.Confirmed, 12), (Outcome(h).Status, Outcome(h).ConfirmedEntries));
    }

    [Fact]
    public void AConfirmedResultSurvivesWhenOnlyTheResultsSightingExpiredFirst()
    {
        // Naively recomputing whenever any sighting is left would lose this one.
        var h = Seen(Entry(7, Day(1)), Final(12, Drawn));
        h.Data.Observations.RemoveAll(o => o.Phase == ObservedPhase.Results);
        h.RefreshOutcomes(Clock, Drawn.AddDays(100));
        Assert.Equal(OutcomeStatus.Confirmed, Outcome(h).Status);
    }

    [Fact]
    public void AConflictDownloadedAgainIsStoredOnce()
    {
        var h = Seen(Entry(5, Day(1)), Entry(6, Day(1)));
        var version = h.Version;
        for (var i = 0; i < 50; i++)
        {
            h.Record([Entry(6, Day(1))], Clock, Day(1.1));
        }

        Assert.True(h.Data.Observations.Count == 2 && h.Version == version, $"{h.Data.Observations.Count} records, version went up {h.Version - version} times");
    }

    [Fact]
    public void ARestartCleansTheCopiesUp()
    {
        // As a file written before repeats of a conflict were left out.
        var h = Seen(Entry(5, Day(1)), Entry(6, Day(1)));
        var copies = h.Data.Snapshot().Observations;
        h.Data.Observations.AddRange([copies[1], h.Data.Snapshot().Observations[1]]);
        Assert.Equal(2, new LotteryHistory(h.Data).Sanitize().DuplicatesRemoved);
        Assert.Equal(2, h.Data.Observations.Count);
    }

    [Fact]
    public void TheFirstCountAndPlainRepeatsAreNotStoredAgain()
    {
        var h = Seen(Entry(5, Day(1)), Entry(6, Day(1)), Entry(5, Day(1)), Entry(9, Day(2)), Entry(9, Day(2)));
        Assert.Equal(3, h.Data.Observations.Count);
    }

    [Fact]
    public void APlacardReadWithASlowPcClockIsNoConflict()
    {
        // The real route: PaissaDB's time for the plot is a few seconds ahead of this PC's clock, and the placard shows one more.
        var world = new LiveWorld { World = "Homeworld", Plots = [Entry(12, Day(1))] };
        var h = new LotteryHistory(new LotteryHistoryData());
        h.Record(world.Plots, Clock, Day(1.01));
        var placard = new Housing.PlacardInfo(world.Plots[0].District, 3, 1, Housing.PlotSize.Small, 3_750_000, false, true) { Participants = 13 };
        for (var i = 0; i < 5; i++)
        {
            var plot = PaissaFeed.ApplyPlacard([world], "Homeworld", placard, Day(1).AddSeconds(-5), Cycle.ResultsStartAt);
            Assert.NotNull(plot);
            h.Record([plot], Clock, Day(1.02 + (i * 0.01)));
        }

        Assert.True(h.Data.Observations.Count(o => !o.IsUsable) == 0, $"{h.Data.Observations.Count} records, {h.Data.Observations.Count(o => !o.IsUsable)} flagged");
    }

    [Fact]
    public void AGoodCountAfterAConflictIsStored()
    {
        var h = Seen(Entry(5, Day(1)), Entry(6, Day(1)), Entry(5, Day(1).AddHours(1)));
        Assert.True(h.Data.Observations.Any(o => o.IsUsable && o.Entries == 5), string.Join(", ", h.Data.Observations.Select(o => $"{o.Entries} {o.Issue}")));
    }

    [Fact]
    public void AGoodFinalCountAfterAConflictConfirmsTheResult()
    {
        var h = Seen(Final(12, Drawn), Final(15, Drawn), Final(12, Drawn.AddHours(1)));
        Assert.True(h.Data.Observations.Any(o => o.IsUsable && o.Entries == 12), string.Join(", ", h.Data.Observations.Select(o => $"{o.Entries} {o.Issue}")));
    }

    [Fact]
    public void TheSameCountSixHoursLaterIsStored()
    {
        var h = Seen(Entry(5, Day(1)), Entry(6, Day(1)), Entry(5, Day(1).AddHours(7)));
        Assert.True(h.Data.Observations.Any(o => o.IsUsable && o.Entries == 5), string.Join(", ", h.Data.Observations.Select(o => $"{o.Entries} {o.Issue}")));
    }

    [Fact]
    public void ARepeatedDecreaseNeverBecomesUsable()
    {
        var h = Seen(Entry(10, Day(1)), Entry(8, Day(1.1)), Entry(8, Day(1.2)), Entry(8, Day(2)));
        Assert.Equal([10], h.Data.Observations.Where(o => o.IsUsable).Select(o => o.Entries));
    }

    [Fact]
    public void ACorrectedCountAfterADecreaseIsStored()
    {
        var h = Seen(Entry(10, Day(1)), Entry(8, Day(1.1)), Entry(11, Day(1.2)));
        Assert.Equal([10, 11], h.Data.Observations.Where(o => o.IsUsable).Select(o => o.Entries));
    }

    [Theory]
    [InlineData("empty download")]
    [InlineData("rejected only")]
    [InlineData("duplicates only")]
    public void PruningAloneChangesTheVersion(string with)
    {
        var recent = Entry(7, Day(110));
        var h = Seen(Entry(7, Day(1)), recent);
        var version = h.Version;
        var now = Day(122);
        IEnumerable<LivePlot> plots = with switch { "rejected only" => [LotteryHistoryTests.Live(2, null, now)], "duplicates only" => [recent], _ => [] };
        h.Record(plots, Clock, now);
        Assert.True(h.Data.Observations.Count == 1);
        Assert.NotEqual(version, h.Version);
    }

    [Fact]
    public void NothingPrunedLeavesTheVersion()
    {
        var h = Seen(Entry(7, Day(1)));
        var version = h.Version;
        h.Record([], Clock, Day(2));
        h.Record([Entry(7, Day(1))], Clock, Day(2));
        Assert.Equal(version, h.Version);
    }

    [Fact]
    public void WhatWasPrunedIsPrunedAgainAfterARestart()
    {
        // The stale file: as saved before pruning. Loading and one download bring it to the same state.
        var saved = Seen(Entry(7, Day(1)), Entry(7, Day(110))).Data.Snapshot();
        var h = new LotteryHistory(saved);
        h.Record([], Clock, Day(122));
        Assert.True(h.Data.Observations.Count == 1);
    }

    [Fact]
    public void ANewPredictionMarksTheHistoryAsChanged()
    {
        var h = Seen(Entry(7, Day(1)));
        var version = h.Version;
        Assert.True(h.RecordPrediction(new PredictionRecord { World = "Homeworld", Ward = 3, Plot = 1, CycleStart = Cycle.EntryStartsAt, MadeAt = Day(1), ModelVersion = EntryProjection.ModelVersion, Checkpoint = 24, Likely = 9 }));
        Assert.NotEqual(version, h.Version);
    }

    [Fact]
    public void ASecondGoodFinalCountAfterAWithdrawnOneConfirmsAgain()
    {
        var h = Seen(Final(12, Drawn), Final(15, Drawn), Final(15, Drawn.AddHours(1)));
        Assert.Equal((OutcomeStatus.Confirmed, 15), (Outcome(h).Status, Outcome(h).ConfirmedEntries));
    }

    [Fact]
    public void ATooLowCountAfterTheDrawDoesNotUndoTheResult()
    {
        var h = Seen(Final(12, Drawn), Final(8, Drawn.AddHours(1)));
        Assert.Equal((OutcomeStatus.Confirmed, 12), (Outcome(h).Status, Outcome(h).ConfirmedEntries));
    }

    [Fact]
    public void ARepeatedWrongCountIsStoredOnce()
    {
        var h = Seen(Entry(10, Day(1)), Entry(8, Day(1.05)), Entry(8, Day(1.1)), Entry(8, Day(1.15)));
        Assert.True(h.Data.Observations.Count == 2);
    }

    [Fact]
    public void AKeyCanBeWrittenAsText()
    {
        var key = new PlotCycleKey("Homeworld", Housing.ResidentialDistrict.Mist, 3, 1, new DateTimeOffset(2026, 12, 17, 15, 0, 0, TimeSpan.Zero));
        Assert.Equal("Homeworld Mist W3 P1 2026-12-17 15:00", key.ToString());
    }
}
