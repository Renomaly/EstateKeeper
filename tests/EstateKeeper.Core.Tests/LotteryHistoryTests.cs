using System.Text.Json;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

public sealed class LotteryHistoryTests : IDisposable
{
    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Cycle = Clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(90));
    private readonly string directory = Path.Combine(Path.GetTempPath(), "ek-history-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    internal static LivePlot Live(int plot, int? entries, DateTimeOffset seen, LottoPhase phase = LottoPhase.Entry, ResidentialDistrict district = ResidentialDistrict.Mist, PlotSize size = PlotSize.Small, DateTimeOffset? until = null) => new()
    {
        World = "Homeworld",
        District = district,
        Ward = 3,
        Plot = plot,
        Size = size,
        Price = 3_750_000,
        IsLottery = true,
        AllowsPersonal = true,
        Entries = entries,
        Phase = phase,
        PhaseUntil = until,
        LastUpdated = seen,
    };

    private static DateTimeOffset Day(double days) => Cycle.EntryStartsAt.AddDays(days);

    [Fact]
    public void NullCountsAreRejectedAndZeroIsKept()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        var report = history.Record([Live(1, null, Day(1)), Live(2, 0, Day(1))], Clock, Day(1.1));

        Assert.Equal(1, report.Rejected[RejectReason.UnknownCount]);
        var kept = Assert.Single(history.Data.Observations);
        Assert.Equal(0, kept.Entries);
        Assert.Equal(2, kept.Plot);
    }

    [Fact]
    public void UsesTheSightingTimeNotTheDownloadTime()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        history.Record([Live(1, 5, Day(1))], Clock, Day(1.5));

        var kept = Assert.Single(history.Data.Observations);
        Assert.Equal(Day(1), kept.ObservedAt);
        Assert.Equal(Day(1.5), kept.RecordedAt);
        Assert.Equal(Cycle.EntryStartsAt, kept.CycleStart);
        Assert.Equal(ObservationFreshness.Recent, kept.Freshness);
    }

    [Fact]
    public void GradesFreshness()
    {
        Assert.Equal(ObservationFreshness.Fresh, ObservationCheck.Freshness(TimeSpan.FromMinutes(20)));
        Assert.Equal(ObservationFreshness.Recent, ObservationCheck.Freshness(TimeSpan.FromHours(5)));
        Assert.Equal(ObservationFreshness.Stale, ObservationCheck.Freshness(TimeSpan.FromDays(2)));
    }

    [Fact]
    public void RepeatedDownloadsDoNotAddSamples()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        var plot = Live(1, 5, Day(1));
        Assert.Equal(1, history.Record([plot], Clock, Day(1.1)).Added);
        var again = history.Record([plot], Clock, Day(1.2));
        Assert.Equal(0, again.Added);
        Assert.Equal(1, again.Duplicates);

        // Same count seen again soon after: nothing new. Six hours later it confirms the count still held.
        Assert.Equal(1, history.Record([Live(1, 5, Day(1).AddHours(2))], Clock, Day(1.2)).Unchanged);
        Assert.Equal(1, history.Record([Live(1, 5, Day(1).AddHours(7))], Clock, Day(1.4)).Added);
        Assert.Equal(2, history.Data.Observations.Count);
    }

    [Fact]
    public void ComparesWithTheSamePlotOnlyHoweverTheWorldIsWritten()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        var elsewhere = Live(1, 9, Day(1));
        elsewhere.World = "Cactuar";
        history.Record([Live(1, 5, Day(1)), elsewhere], Clock, Day(1.1));

        // Both in one download: the second is compared with the first, too.
        var written = Live(1, 5, Day(1));
        written.World = $" {written.World.ToUpperInvariant()} ";
        var report = history.Record([written, Live(2, 7, Day(1)), Live(2, 7, Day(1))], Clock, Day(1.2));

        Assert.Equal(2, report.Duplicates);
        Assert.Equal(1, report.Added);
        Assert.Equal(0, report.Flagged);
        Assert.Equal(3, history.Data.Observations.Count);
        Assert.Equal(3, history.Data.Outcomes.Count);
    }

    [Fact]
    public void SurvivesARestartWithoutDuplicating()
    {
        var file = HistoryStorage.StoreIn(directory);
        var data = new LotteryHistoryData();
        new LotteryHistory(data).Record([Live(1, 5, Day(1)), Live(2, 7, Day(1))], Clock, Day(1.1));
        file.Save(data);

        var reloaded = file.Load().Value;
        var history = new LotteryHistory(reloaded);
        var report = history.Record([Live(1, 5, Day(1)), Live(2, 7, Day(1))], Clock, Day(1.2));

        Assert.Equal(2, report.Duplicates);
        Assert.Equal(2, history.Data.Observations.Count);
        Assert.Equal(2, history.Data.Outcomes.Count);
    }

    [Fact]
    public void DecreasesAreFlaggedAndNeverLearnedFrom()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        history.Record([Live(1, 9, Day(1))], Clock, Day(1.1));
        var report = history.Record([Live(1, 4, Day(2))], Clock, Day(2.1));

        Assert.Equal(1, report.Flagged);
        var flagged = history.Data.Observations.Single(o => o.Entries == 4);
        Assert.Equal(ObservationIssue.Decrease, flagged.Issue);
        Assert.False(flagged.IsUsable);
        Assert.Equal(9, history.Data.Outcomes.Single().AtLeast);
    }

    [Fact]
    public void ALateHigherSightingFlagsALowerNewerOne()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        history.Record([Live(1, 3, Day(2))], Clock, Day(2.1));
        history.Record([Live(1, 8, Day(1))], Clock, Day(2.2));

        Assert.Equal(ObservationIssue.Decrease, history.Data.Observations.Single(o => o.Entries == 3).Issue);
    }

    [Fact]
    public void ConflictingCountsForOneSightingAreBothExcluded()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        history.Record([Live(1, 5, Day(1))], Clock, Day(1.1));
        history.Record([Live(1, 6, Day(1))], Clock, Day(1.2));

        Assert.All(history.Data.Observations, o => Assert.Equal(ObservationIssue.Conflict, o.Issue));
        Assert.Equal(OutcomeStatus.Unknown, history.Data.Outcomes.Single().Status);
    }

    [Fact]
    public void CountsFromAnEarlierPeriodAreNotCarriedIntoThisOne()
    {
        var history = new LotteryHistory(new LotteryHistoryData());

        // PaissaDB says "entry phase" but the count was last seen during the previous results period.
        var carried = Live(1, 12, Cycle.EntryStartsAt.AddDays(-1));
        var report = history.Record([carried], Clock, Day(1));

        Assert.Equal(1, report.Rejected[RejectReason.PhaseMismatch]);
        Assert.Empty(history.Data.Observations);
        Assert.False(ObservationCheck.CountIsCurrent(carried, Clock, Day(1)));
        Assert.True(ObservationCheck.CountIsCurrent(Live(1, 12, Day(0.5)), Clock, Day(1)));
    }

    [Fact]
    public void SeparatePeriodsAreNeverMerged()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        var next = Clock.CycleFrom(Cycle.EndsAt);
        history.Record([Live(1, 20, Day(4.8))], Clock, Day(4.9));
        history.Record([Live(1, 2, next.EntryStartsAt.AddDays(1))], Clock, next.EntryStartsAt.AddDays(1.1));

        Assert.Equal(2, history.Data.Outcomes.Count);
        Assert.All(history.Data.Observations, o => Assert.True(o.IsUsable));
        Assert.Equal(2, history.Data.Outcomes.Single(o => o.CycleStart == next.EntryStartsAt).AtLeast);
    }

    [Fact]
    public void ClassifiesOutcomes()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        var close = Cycle.ResultsStartAt;
        history.Record(
            [
                Live(1, 4, Day(1)),                          // only seen early: partial once entries close
                Live(2, 10, close.AddHours(-3)),             // seen just before the close
                Live(3, 10, close.AddHours(-3)),
                Live(4, 6, Day(3)),
            ],
            Clock,
            Day(4.9));
        Assert.All(history.Data.Outcomes, o => Assert.Equal(OutcomeStatus.InProgress, o.Status));

        history.Record(
            [
                Live(3, 12, close.AddHours(5), LottoPhase.Results), // the count after entries closed: confirmed
                Live(4, 5, close.AddHours(5), LottoPhase.Results),  // lower than during entries: not trusted
            ],
            Clock,
            close.AddHours(6));
        history.RefreshOutcomes(Clock, close.AddHours(6));

        OutcomeStatus StatusOf(int plot) => history.Data.Outcomes.Single(o => o.Plot == plot).Status;
        Assert.Equal(OutcomeStatus.Partial, StatusOf(1));
        Assert.Equal(OutcomeStatus.LastSeenBeforeClose, StatusOf(2));
        Assert.Equal(OutcomeStatus.Confirmed, StatusOf(3));
        Assert.Equal(12, history.Data.Outcomes.Single(o => o.Plot == 3).ConfirmedEntries);
        Assert.NotEqual(OutcomeStatus.Confirmed, StatusOf(4));
        Assert.Null(history.Data.Outcomes.Single(o => o.Plot == 2).ConfirmedEntries);
        Assert.Equal(10, history.Data.Outcomes.Single(o => o.Plot == 2).AtLeast);
    }

    [Fact]
    public void ScheduleMismatchesAreRejectedAndSuggestAMove()
    {
        var shifted = Cycle.ResultsStartAt.AddDays(1);
        var plots = Enumerable.Range(1, 6).Select(i => Live(i, 3, Day(1), until: shifted)).ToList();
        var history = new LotteryHistory(new LotteryHistoryData());

        Assert.Equal(6, history.Record(plots, Clock, Day(1.1)).Rejected[RejectReason.ScheduleMismatch]);
        var suggestion = ScheduleCheck.Suggest(plots, Clock, Day(1.1));
        Assert.NotNull(suggestion);
        Assert.Equal(LotteryPhase.Entry, suggestion!.Value.Phase);
        Assert.Equal(shifted, suggestion.Value.EndsAt);

        // Plots that agree with the schedule suggest nothing.
        var onTime = Enumerable.Range(1, 6).Select(i => Live(i, 3, Day(1), until: Cycle.ResultsStartAt)).ToList();
        Assert.Null(ScheduleCheck.Suggest(onTime, Clock, Day(1.1)));
        Assert.Equal(6, history.Record(onTime, Clock, Day(1.1)).Added);
    }

    [Fact]
    public void StoredPeriodsKeepTheirBoundariesAfterTheScheduleMoves()
    {
        var clock = new LotteryClock();
        var cycle = clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(90));
        clock.Observe(LotteryPhase.Entry, cycle.ResultsStartAt.AddDays(1));

        var stored = clock.CycleFrom(cycle.EntryStartsAt);
        Assert.Equal(cycle, stored);
    }

    [Fact]
    public void TimeZonesDoNotChangeThePeriod()
    {
        var utc = Day(1);
        var sydney = utc.ToOffset(TimeSpan.FromHours(11));
        var history = new LotteryHistory(new LotteryHistoryData());
        history.Record([Live(1, 5, sydney)], Clock, utc.AddHours(1));
        history.Record([Live(1, 5, utc)], Clock, utc.AddHours(2));

        var kept = Assert.Single(history.Data.Observations);
        Assert.Equal(TimeSpan.Zero, kept.ObservedAt.Offset);
        Assert.Equal(Cycle.EntryStartsAt, kept.CycleStart);

        var json = JsonSerializer.Serialize(kept);
        Assert.Equal(kept.ObservedAt, JsonSerializer.Deserialize<LotteryObservation>(json)!.ObservedAt);
    }

    [Fact]
    public void RejectsBadTimestamps()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        var report = history.Record([Live(1, 5, default), Live(2, 5, Day(3))], Clock, Day(1));
        Assert.Equal(1, report.Rejected[RejectReason.MissingTimestamp]);
        Assert.Equal(1, report.Rejected[RejectReason.FutureTimestamp]);
        Assert.Empty(history.Data.Observations);
    }

    [Fact]
    public void PrunesOldDataButKeepsConfirmedOutcomes()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        history.Record([Live(1, 7, Cycle.ResultsStartAt.AddHours(2), LottoPhase.Results)], Clock, Cycle.ResultsStartAt.AddHours(3));
        Assert.Equal(OutcomeStatus.Confirmed, history.Data.Outcomes.Single().Status);

        var later = Day(200);
        history.Record([], Clock, later);
        Assert.Empty(history.Data.Observations);
        Assert.Equal(OutcomeStatus.Confirmed, history.Data.Outcomes.Single().Status);
    }

    [Fact]
    public void SanitizeRemovesCorruptAndDuplicateRecords()
    {
        var good = new LotteryObservation { World = "Homeworld", Ward = 3, Plot = 1, CycleStart = Cycle.EntryStartsAt, ObservedAt = Day(1), Entries = 4 };
        var copy = new LotteryObservation { World = "Homeworld", Ward = 3, Plot = 1, CycleStart = Cycle.EntryStartsAt, ObservedAt = Day(1), Entries = 4 };
        var data = new LotteryHistoryData
        {
            Observations =
            [
                good,
                copy,
                new LotteryObservation { World = "", Ward = 3, Plot = 1, ObservedAt = Day(1) },
                new LotteryObservation { World = "Homeworld", Ward = 99, Plot = 1, CycleStart = Cycle.EntryStartsAt, ObservedAt = Day(1) },
                new LotteryObservation { World = "Homeworld", Ward = 3, Plot = 1, CycleStart = Cycle.EntryStartsAt, ObservedAt = Day(1), Entries = -2 },
                null!,
            ],
            Outcomes = null!,
            Predictions = null!,
        };

        var report = new LotteryHistory(data).Sanitize();
        Assert.Equal(4, report.InvalidRemoved);
        Assert.Equal(1, report.DuplicatesRemoved);
        Assert.Single(data.Observations);
        Assert.NotNull(data.Outcomes);
    }

    [Fact]
    public void CorruptedFileIsKeptAsideAndHistoryStartsEmpty()
    {
        Directory.CreateDirectory(directory);
        var file = HistoryStorage.StoreIn(directory);
        File.WriteAllText(file.Path, "{ \"observations\": [ {\"world\": ");
        var opened = HistoryStorage.Open(new EstateData(), file);

        Assert.NotNull(opened.RecoveredFrom);
        Assert.True(File.Exists(opened.RecoveredFrom));
        Assert.Empty(new LotteryHistory(opened.History).Data.Observations);
    }

    [Fact]
    public void LearnsOnlyFromConfirmedFinalCounts()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        for (var i = 1; i <= 10; i++)
        {
            history.Record([Live(i, 5, Day(0.25))], Clock, Day(0.3));
            history.Record([Live(i, 20, Cycle.ResultsStartAt.AddHours(-2))], Clock, Cycle.ResultsStartAt.AddHours(-1));
        }

        // Only "last seen before close": nothing learned yet.
        history.RefreshOutcomes(Clock, Cycle.EndsAt);
        Assert.False(new EntryProjection(history.Data, Clock, Cycle.EndsAt).HasLearned);

        // Once the results period shows the final counts, growth is learned from them.
        for (var i = 1; i <= 10; i++)
        {
            history.Record([Live(i, 20, Cycle.ResultsStartAt.AddHours(3), LottoPhase.Results)], Clock, Cycle.ResultsStartAt.AddHours(4));
        }

        var learned = new EntryProjection(history.Data, Clock, Cycle.EndsAt);
        Assert.True(learned.HasLearned);
        // Growth learned from 10 periods (5 early, 20 final) carries most of the weight, shrunk a little towards the built-in curve.
        Assert.InRange(learned.Project(5, 0.05)!.Likely, 17, 23);
    }

    [Fact]
    public void PredictionsAreRecordedOnceAndScoredAgainstConfirmedOutcomes()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        history.Record([Live(1, 4, Day(1))], Clock, Day(1.1));
        PredictionRecord Prediction(int stage, int low, int likely, int high) => new()
        {
            World = "Homeworld", District = ResidentialDistrict.Mist, Ward = 3, Plot = 1, CycleStart = Cycle.EntryStartsAt,
            MadeAt = Day(1.1), ModelVersion = "test", Stage = stage, Entries = 4, ObservedAt = Day(1), Low = low, Likely = likely, High = high,
        };

        Assert.True(history.RecordPrediction(Prediction(1, 8, 10, 14)));
        Assert.False(history.RecordPrediction(Prediction(1, 8, 10, 14)));
        Assert.True(history.RecordPrediction(Prediction(3, 9, 11, 12)));
        Assert.Equal(11, history.Data.Outcomes.Single().EstimatedEntries);

        // No confirmed outcome yet: nothing to score.
        Assert.Equal(0, Backtest.Score(history.Data.Predictions, history.Data.Outcomes).Compared);

        history.Record([Live(1, 13, Cycle.ResultsStartAt.AddHours(2), LottoPhase.Results)], Clock, Cycle.ResultsStartAt.AddHours(3));
        var score = Backtest.Score(history.Data.Predictions, history.Data.Outcomes, "test");
        Assert.Equal(2, score.Compared);
        Assert.Equal(2.5, score.MeanAbsoluteError);
        Assert.Equal(0.5, score.WithinRange);
        Assert.Equal(11, history.Data.Outcomes.Single().EstimatedEntries);
    }
}
