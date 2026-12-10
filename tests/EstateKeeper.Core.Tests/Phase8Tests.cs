using System.Globalization;
using EstateKeeper.Core.Evaluation;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Phase 8: analytics, diagnostics, history storage and data management, plus regression checks.</summary>
public partial class OutlookTests
{
    // ---- Analytics ----

    [Fact]
    public void AnalyticsOnANewInstallSayThereIsNothingYet()
    {
        var a = PredictionAnalytics.Build(new LotteryHistoryData(), [], null, null, Clock, Left(30));
        Assert.Equal(0, a.CompletedLotteries);
        Assert.Equal(0, a.UniquePlots);
        Assert.Equal(0, a.Observations);
        Assert.Empty(a.Worlds);
        Assert.Null(a.Performance);
        Assert.False(a.Evaluated);
        Assert.Empty(a.Warnings);
        Assert.Equal(EntryProjection.ModelVersion, a.ModelVersion);
        Assert.Equal(EstateData.CurrentSchemaVersion, a.SchemaVersion);
        Assert.Equal("No finished lotteries to check yet", PredictionAnalytics.Describe(null));
    }

    [Fact]
    public void AnalyticsCountRealDataAndKeepEvaluationSeparate()
    {
        var plot = Plot();
        var builder = new Builder().Neighbourhood().Periods(plot, 40, Normal).Now(plot, (30, 12));
        var now = Left(30);
        var measured = PredictionPerformance.Measure(builder.Data, Clock, now);
        var a = PredictionAnalytics.Build(builder.Data, [], builder.Model(30), measured, Clock, now);

        // Collection: 11 plots, 6 finished periods for the plot (3 for its neighbours), all on one world.
        Assert.Equal(11, a.UniquePlots);
        Assert.Equal(6, a.CompletedLotteries);
        Assert.Equal(builder.Data.Observations.Count, a.Observations);
        Assert.Equal(builder.Data.Outcomes.Count, a.ConfirmedFinals);
        var world = Assert.Single(a.Worlds);
        Assert.Equal(("Alpha", "North", 11), (world.World, world.DataCentre, world.Plots));
        Assert.Equal(a.ConfirmedFinals, world.ConfirmedFinals);
        Assert.Equal(6, world.Lotteries);

        // Learning and evaluation are reported separately.
        Assert.Equal(a.ConfirmedFinals, a.LearningFinals);
        Assert.True(a.GrowthLearned);
        Assert.False(a.SupplyOn);
        Assert.True(a.Evaluated);
        var p = a.Performance!;
        Assert.NotNull(p.Overall);
        Assert.Equal(p.Forecasts, p.Overall!.Forecasts);
        Assert.Equal(p.Forecasts, p.BySize.Sum(b => b.Forecasts));
        Assert.Equal(p.Forecasts, p.ByBuyers.Sum(b => b.Forecasts));
        Assert.Equal(["current count", "comparable average", "growth-1 (original)"], p.Baselines.Select(b => b.Name));
        Assert.All(p.Baselines, b => Assert.True(b.Forecasts <= p.Forecasts));

        // A thin group says how far along it is instead of a number.
        var thin = new PerformanceBucket("x", 12, 1, 0.5, 0.1, 1, false);
        Assert.Equal("Not enough yet: 12 of 30 projections, 1 of 3 lotteries", PredictionAnalytics.Describe(thin));
        var solid = new PerformanceBucket("x", 120, 5, 0.47, Math.Log(1.18), 1, true);
        Assert.Equal("about 18% off on average, final inside the range 47% of the time (aim 50%)", PredictionAnalytics.Describe(solid));
    }

    [Fact]
    public void AnalyticsIgnoreAnOldModelsMeasurementAndSaySo()
    {
        var old = new PredictionPerformance("hier-0", Left(100), 5, 200, []);
        var a = PredictionAnalytics.Build(new LotteryHistoryData(), [], null, old, Clock, Left(30));
        Assert.Null(a.Performance);
        Assert.Contains(a.Warnings, w => w.Contains("hier-0", StringComparison.Ordinal));
    }

    [Fact]
    public void AnalyticsWarnAboutUnreliableData()
    {
        var plot = Plot();
        var builder = new Builder().Periods(plot, 40, Normal, periods: 3);
        // Counts that go down are flagged; make more than a tenth of them so.
        foreach (var o in builder.Data.Observations.Take(builder.Data.Observations.Count / 2))
        {
            o.Issue = ObservationIssue.Decrease;
        }

        builder.Data.Observations.AddRange(Enumerable.Range(0, 40).Select(i => Seen(Plot(plot: 40 + i, world: "Beta"), Past(1), 10, 5)));
        builder.Data.Outcomes.Add(Final(Plot(plot: 50, world: "Beta"), Past(1), 0));
        builder.Data.Outcomes[^1].Status = OutcomeStatus.Partial;
        var a = PredictionAnalytics.Build(builder.Data, [], null, null, Clock, Left(30));
        Assert.Contains(a.Warnings, w => w.Contains("flagged as unreliable", StringComparison.Ordinal));
        Assert.Contains(a.Warnings, w => w.Contains("no confirmed final count", StringComparison.Ordinal));
        Assert.Contains(a.Warnings, w => w.Contains("No confirmed results yet for Beta", StringComparison.Ordinal));
    }

    [Fact]
    public void DiagnosticsHoldOnlyWhatTheyAreGiven()
    {
        var plot = Plot();
        var builder = new Builder().Neighbourhood().Periods(plot, 40, Normal);
        var now = Left(30);
        var a = PredictionAnalytics.Build(builder.Data, [], builder.Model(30), PredictionPerformance.Measure(builder.Data, Clock, now), Clock, now);
        var settings = new Dictionary<string, string> { ["version.EstateKeeper"] = "0.1.0.999", ["Watched worlds"] = "Alpha", ["Characters tracked"] = "2" };
        var report = a.Diagnostics(settings, HistoryStorage.Stats(builder.Data, 12_345), now);

        Assert.Contains("Prediction model: " + EntryProjection.ModelVersion, report, StringComparison.Ordinal);
        Assert.Contains("Storage schema: " + EstateData.CurrentSchemaVersion, report, StringComparison.Ordinal);
        Assert.Contains("EstateKeeper: 0.1.0.999", report, StringComparison.Ordinal);
        Assert.Contains("Characters tracked: 2", report, StringComparison.Ordinal);
        Assert.Contains("| Alpha | North | 11 |", report, StringComparison.Ordinal);
        Assert.Contains("### By time left", report, StringComparison.Ordinal);
        Assert.Contains("### Baselines (same projections)", report, StringComparison.Ordinal);
        Assert.Contains("History file: 12 KB", report, StringComparison.Ordinal);
        Assert.Contains("Contains no character names", report, StringComparison.Ordinal);

        // No individual plot, count or time is listed: only totals.
        Assert.DoesNotContain("Ward", report, StringComparison.Ordinal);
    }

    // ---- History storage (schema 3) ----

    [Fact]
    public void SchemaTwoHistoryMovesToItsOwnFileWithoutLoss()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ek-phase8-" + Guid.NewGuid().ToString("N"));
        try
        {
            var plot = Plot();
            var builder = new Builder().Periods(plot, 40, Normal, periods: 2);
            var mainPath = Path.Combine(directory, "estate-data.json");
            Directory.CreateDirectory(directory);

            // A schema 2 file: history inside the main data.
            var old = new EstateData { SchemaVersion = 2, LotteryHistory = builder.Data };
            new JsonFileStore<EstateData>(mainPath).Save(old);
            Assert.Contains("\"lotteryHistory\"", File.ReadAllText(mainPath), StringComparison.Ordinal);

            var data = new JsonFileStore<EstateData>(mainPath).Load().Value;
            var migration = DataMigrations.Migrate(data, Clock);
            Assert.Equal((2, 3), (migration.FromVersion, migration.ToVersion));
            Assert.True(migration.Changed);

            var file = HistoryStorage.StoreIn(directory);
            var opened = HistoryStorage.Open(data, file);
            Assert.True(opened.MovedFromMain);
            Assert.Null(data.LotteryHistory);
            Assert.Equal(builder.Data.Observations.Count, opened.History.Observations.Count);
            Assert.Equal(builder.Data.Outcomes.Count, opened.History.Outcomes.Count);

            file.Save(opened.History);
            new JsonFileStore<EstateData>(mainPath).Save(data);
            Assert.DoesNotContain("\"lotteryHistory\"", File.ReadAllText(mainPath), StringComparison.Ordinal);

            // Next start: nothing to move, everything still there.
            var again = new JsonFileStore<EstateData>(mainPath).Load().Value;
            Assert.False(DataMigrations.Migrate(again, Clock).Changed);
            var reopened = HistoryStorage.Open(again, HistoryStorage.StoreIn(directory));
            Assert.False(reopened.MovedFromMain);
            Assert.Equal(builder.Data.Observations.Count, reopened.History.Observations.Count);

            // History in both places (an older build ran after a newer one): both kept, duplicates removed by the clean-up.
            again.LotteryHistory = new LotteryHistoryData { Observations = [.. builder.Data.Observations.Take(3)], Outcomes = [] };
            var merged = HistoryStorage.Open(again, HistoryStorage.StoreIn(directory));
            var history = new LotteryHistory(merged.History);
            var cleaned = history.Sanitize();
            Assert.Equal(3, cleaned.DuplicatesRemoved);
            Assert.Equal(builder.Data.Observations.Count, history.Data.Observations.Count);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void ANewerSchemaIsLeftAlone()
    {
        var data = new EstateData { SchemaVersion = EstateData.CurrentSchemaVersion + 1 };
        var report = DataMigrations.Migrate(data, Clock);
        Assert.True(report.IsNewerThanSupported);
        Assert.Equal(EstateData.CurrentSchemaVersion + 1, data.SchemaVersion);
    }

    [Fact]
    public void HistoryExportsAsCsv()
    {
        var plot = new PlotTraits("Alpha, Prime", ResidentialDistrict.Mist, 3, 7, PlotSize.Small, true, false, 3_000_000);
        var builder = new Builder().Periods(plot, 12, Normal, periods: 1);
        var counts = new StringWriter(CultureInfo.InvariantCulture);
        HistoryStorage.WriteObservations(builder.Data, counts);
        var lines = counts.ToString().TrimEnd().Split('\n');
        Assert.StartsWith("world,data_centre,district,ward,plot,size", lines[0], StringComparison.Ordinal);
        Assert.Equal(builder.Data.Observations.Count + 1, lines.Length);
        Assert.StartsWith("\"Alpha, Prime\",North,Mist,3,7,Small,1,0,3000000,", lines[1], StringComparison.Ordinal);

        var results = new StringWriter(CultureInfo.InvariantCulture);
        HistoryStorage.WriteOutcomes(builder.Data, results);
        Assert.Contains(",Confirmed,12,", results.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void RebuildKeepsCountsAndClearDeletesEverything()
    {
        var plot = Plot();
        var builder = new Builder().Periods(plot, 40, Normal, periods: 3);
        builder.Data.Observations.Add(builder.Data.Observations[0]);
        var history = new LotteryHistory(builder.Data);
        var before = history.Version;
        var counts = builder.Data.Observations.Count;

        var report = history.Rebuild(Clock, Left(30));
        Assert.Equal(1, report.DuplicatesRemoved);
        Assert.Equal(counts - 1, history.Data.Observations.Count);
        Assert.True(history.Version > before);

        var stats = HistoryStorage.Stats(history.Data, null);
        Assert.Equal(history.Data.Observations.Count, stats.Observations);

        history.Clear();
        Assert.Empty(history.Data.Observations);
        Assert.Empty(history.Data.Outcomes);
        Assert.Empty(history.Data.Predictions);
        Assert.Empty(history.Data.Supply);
        Assert.False(new EntryProjection(history.Data, Clock, Left(30)).HasLearned);
    }

    // ---- Regression checks across phases ----

    [Fact]
    public void LotteryTimesDoNotMoveWithDaylightSaving()
    {
        // The schedule is fixed in UTC; local display follows the player's zone, including daylight saving changes.
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2000, 1, 1), new DateTime(2099, 12, 31), TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 10, 1, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 4, 1, DayOfWeek.Sunday));
        var sydneyLike = TimeZoneInfo.CreateCustomTimeZone("Test DST", TimeSpan.FromHours(10), "Test DST", "Std", "Daylight", [rule]);
        var clock = new LotteryClock();
        var summer = clock.CycleAt(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));
        var winter = clock.CycleAt(new DateTimeOffset(2027, 6, 20, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(summer.ResultsStartAt.TimeOfDay, winter.ResultsStartAt.TimeOfDay);
        Assert.Equal(TimeSpan.FromHours(11), sydneyLike.GetUtcOffset(summer.ResultsStartAt));
        Assert.Equal(TimeSpan.FromHours(10), sydneyLike.GetUtcOffset(winter.ResultsStartAt));
        Assert.Equal(TimeZoneInfo.ConvertTime(summer.ResultsStartAt, sydneyLike).Hour, (TimeZoneInfo.ConvertTime(winter.ResultsStartAt, sydneyLike).Hour + 1) % 24);
    }

    [Fact]
    public void CharactersOnSeveralWorldsAreCheckedPerWorld()
    {
        var profile = Profile(characters: [Character(1, world: "Alpha", account: "A"), Character(2, world: "Beta", account: "A")]);
        Assert.Equal(EligibilityStatus.Eligible, profile.Eligibility(Open(1, world: "Alpha")).Status);
        Assert.Equal(EligibilityStatus.Eligible, profile.Eligibility(Open(1, world: "Beta")).Status);
        Assert.Equal(EligibilityStatus.Unknown, profile.Eligibility(Open(1, world: "Gamma")).Status);
    }
}
