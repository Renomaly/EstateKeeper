using EstateKeeper.Core.Evaluation;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Phase 4: backtesting and validation infrastructure. All data here is simulated, only to test the machinery.</summary>
public class EvaluationTests
{
    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Last = Clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(400));
    private static readonly DateTimeOffset Now = Last.EndsAt;

    private static LotteryCycle Ago(int cycles) => Clock.CycleAt(Last.EntryStartsAt.AddDays(-9 * cycles));

    // A simulated history: plots with their own typical demand, entries arriving along a concave curve with noise,
    // counts seen at irregular times, and the final count seen in the results period.
    private static LotteryHistoryData Simulate(int cycles, int plots = 12, int seed = 1, int unconfirmedPerCycle = 0)
    {
        var random = new Random(seed);
        var data = new LotteryHistoryData();
        var typical = Enumerable.Range(0, plots).Select(i => 3 + (i * 4) + random.Next(0, 3)).ToArray();
        for (var c = cycles - 1; c >= 0; c--)
        {
            var cycle = Ago(c);
            for (var i = 0; i < plots + unconfirmedPerCycle; i++)
            {
                var plot = new { World = i % 2 == 0 ? "Alpha" : "Beta", District = ResidentialDistrict.Mist, Ward = 1 + (i % 3), Plot = 1 + i, Size = (PlotSize)(i % 3) };
                var final = i < plots ? Math.Max(0, (int)Math.Round(typical[i] * Math.Exp((random.NextDouble() - 0.5) * 0.6))) : 5;
                var times = Enumerable.Range(0, random.Next(1, 6)).Select(_ => 1 + (random.NextDouble() * 118)).Order().ToList();
                foreach (var hoursLeft in times.OrderDescending())
                {
                    var share = 1 - Math.Pow(hoursLeft / 120, 1.5);
                    data.Observations.Add(Observation(plot.World, plot.District, plot.Ward, plot.Plot, plot.Size, cycle, cycle.ResultsStartAt.AddHours(-hoursLeft), ObservedPhase.Entry, (int)Math.Floor(final * share)));
                }

                if (i >= plots)
                {
                    continue; // seen during entries, but the final count never confirmed
                }

                data.Observations.Add(Observation(plot.World, plot.District, plot.Ward, plot.Plot, plot.Size, cycle, cycle.ResultsStartAt.AddHours(3), ObservedPhase.Results, final));
                data.Outcomes.Add(new CycleOutcome
                {
                    World = plot.World, DataCenter = "North", District = plot.District, Ward = plot.Ward, Plot = plot.Plot, Size = plot.Size,
                    Personal = true, FreeCompany = false, Price = 10_000_000, CycleStart = cycle.EntryStartsAt,
                    Status = OutcomeStatus.Confirmed, ConfirmedEntries = final, AtLeast = final, SeenAt = cycle.ResultsStartAt.AddHours(3),
                });
            }
        }

        return data;
    }

    private static LotteryObservation Observation(string world, ResidentialDistrict district, int ward, int plot, PlotSize size, LotteryCycle cycle, DateTimeOffset at, ObservedPhase phase, int entries) => new()
    {
        World = world, DataCenter = "North", District = district, Ward = ward, Plot = plot, Size = size, Personal = true, FreeCompany = false,
        Price = 10_000_000, CycleStart = cycle.EntryStartsAt, Phase = phase, ObservedAt = at, Entries = entries,
    };

    private static IReadOnlyList<IForecastModel> AllModels() => [new CurrentModel(), .. Evaluator.Baselines];

    [Fact]
    public void MetricsAreCalculatedExactly()
    {
        var m = MetricSet.Of([new(10, 8, 12, 14), new(20, 15, 16, 18), new(0, 0, 1, 2), new(5, 4, 5, 6)], reliableCount: 4);
        Assert.Equal(4, m.Count);
        Assert.Equal((2 + 4 + 1 + 0) / 4.0, m.MeanAbsoluteError);
        Assert.Equal(1.5, m.MedianAbsoluteError);
        Assert.Equal(Math.Sqrt((4 + 16 + 1 + 0) / 4.0), m.RootMeanSquaredError!.Value, 9);
        Assert.Equal((2 - 4 + 1 + 0) / 4.0, m.Bias);
        Assert.Equal(0.75, m.Coverage); // 10 in 8-14, 0 in 0-2, 5 in 4-6; 20 above 15-18
        Assert.Equal((6 + 3 + 2 + 2) / 4.0, m.MeanWidth);
        Assert.True(m.Reliable);
        Assert.False(MetricSet.Of([new(1, 1, 1, 1)]).Reliable);
        Assert.Null(MetricSet.Of([]).MeanAbsoluteError);
    }

    [Fact]
    public void RankingCountsPairsAndQuietestThird()
    {
        // Perfect order in one group; reversed order in another.
        var right = new List<Scored> { new(1, 0, 1, 2), new(5, 0, 5, 9), new(9, 0, 9, 9) };
        var wrong = new List<Scored> { new(1, 0, 9, 9), new(5, 0, 5, 9), new(9, 0, 1, 9) };
        var score = RankingScore.Of([right, wrong]);
        Assert.Equal(6, score.Pairs);
        Assert.Equal(0.5, score.Concordance);
        Assert.Equal(0.5, score.QuietPrecision);
        Assert.False(score.Reliable);
    }

    [Fact]
    public void ReplayIsChronologicalAndTuningComesBeforeEvaluation()
    {
        var data = Simulate(cycles: 8);
        var replay = Backtester.Run(data, Clock, AllModels(), Now);
        Assert.Equal(8, replay.Cycles.Count);
        Assert.Equal(replay.Cycles.Order(), replay.Cycles);
        Assert.Equal(replay.Cases.Select(c => c.CycleStart).Order(), replay.Cases.Select(c => c.CycleStart));
        foreach (var c in replay.Cases)
        {
            var cycle = Clock.CycleFrom(c.CycleStart);
            Assert.InRange(c.PredictedAt, cycle.EntryStartsAt, cycle.ResultsStartAt);
            Assert.True(c.CountAgeHours >= 0);
        }

        var report = Evaluator.Run(data, Clock, Now);
        Assert.Equal(4, report.TuningCycles); // the oldest 60% of 8
        Assert.Equal(4, report.EvaluationCycles);
        Assert.True(report.Tuning.Ran);
    }

    [Fact]
    public void NoLotteryCanSeeItsOwnResultOrAnythingLater()
    {
        var data = Simulate(cycles: 6, seed: 3);
        var at = Ago(2).ResultsStartAt.AddHours(-24);
        var known = Backtester.KnownAt(data, Clock, at);
        Assert.All(known.Observations, o => Assert.True(o.ObservedAt <= at));
        Assert.DoesNotContain(known.Outcomes, o => Clock.CycleFrom(o.CycleStart).ResultsStartAt > at);
        Assert.Empty(known.Predictions);

        // Change one lottery's final counts, and every later lottery entirely: its own forecasts must not move.
        var target = Ago(2).EntryStartsAt;
        var before = Backtester.Run(data, Clock, AllModels(), Now).Cases.Where(c => c.CycleStart == target).ToList();
        var altered = Simulate(cycles: 6, seed: 3);
        foreach (var o in altered.Outcomes.Where(o => o.CycleStart >= target))
        {
            o.ConfirmedEntries = o.ConfirmedEntries * 10 + 50;
        }

        foreach (var o in altered.Observations.Where(o => (o.CycleStart == target && o.Phase == ObservedPhase.Results) || o.CycleStart > target))
        {
            o.Entries = o.Entries * 10 + 50;
        }

        var after = Backtester.Run(altered, Clock, AllModels(), Now).Cases.Where(c => c.CycleStart == target).ToList();
        Assert.Equal(before.Count, after.Count);
        for (var i = 0; i < before.Count; i++)
        {
            Assert.Equal(before[i].Key, after[i].Key);
            Assert.Equal(before[i].Entries, after[i].Entries);
            Assert.Equal(before[i].Forecasts, after[i].Forecasts);
            Assert.NotEqual(before[i].Final, after[i].Final);
        }
    }

    [Fact]
    public void PlotsWithoutAConfirmedFinalAreNeverScored()
    {
        var data = Simulate(cycles: 3, plots: 6, unconfirmedPerCycle: 2);
        var replay = Backtester.Run(data, Clock, AllModels(), Now);
        Assert.Equal(6, replay.SkippedUnconfirmed); // 2 per lottery × 3
        Assert.DoesNotContain(replay.Cases, c => c.Key.Plot > 6);
    }

    [Fact]
    public void SmallOrEmptyDataSaysSoInsteadOfGuessing()
    {
        var empty = Evaluator.Run(new LotteryHistoryData(), Clock, Now);
        Assert.Equal(0, empty.Cycles);
        Assert.Contains(empty.Limitations, l => l.Contains("nothing can be evaluated", StringComparison.Ordinal));
        Assert.All(empty.Results, r => Assert.Null(r.Overall.MeanAbsoluteError));

        var small = Evaluator.Run(Simulate(cycles: 2, plots: 3), Clock, Now);
        Assert.Equal(0, small.TuningCycles);
        Assert.False(small.Tuning.Ran);
        Assert.All(small.Results, r => Assert.False(r.Overall.Reliable));
        Assert.All(small.Comparisons, c => Assert.Contains("not enough lotteries", c.Verdict, StringComparison.Ordinal));
        Assert.Contains("can't yet be relied on", small.ToMarkdown(), StringComparison.Ordinal);
    }

    [Fact]
    public void ModelVersionsAreComparedOnTheirOwnRecords()
    {
        var cycle = Ago(1);
        var outcomes = new List<CycleOutcome>
        {
            new() { World = "Alpha", District = ResidentialDistrict.Mist, Ward = 1, Plot = 1, CycleStart = cycle.EntryStartsAt, Status = OutcomeStatus.Confirmed, ConfirmedEntries = 10 },
            new() { World = "Alpha", District = ResidentialDistrict.Mist, Ward = 1, Plot = 2, CycleStart = cycle.EntryStartsAt, Status = OutcomeStatus.Partial, AtLeast = 4 },
        };
        PredictionRecord Record(string version, int plot, int likely) => new()
        {
            World = "Alpha", District = ResidentialDistrict.Mist, Ward = 1, Plot = plot, CycleStart = cycle.EntryStartsAt,
            ModelVersion = version, Low = likely - 2, Likely = likely, High = likely + 2,
        };

        var scores = Backtest.ScoreVersions([Record("hier-2", 1, 14), Record("hier-3", 1, 11), Record("hier-3", 2, 50)], outcomes);
        Assert.Equal(4, scores["hier-2"].MeanAbsoluteError);
        Assert.Equal(1, scores["hier-3"].MeanAbsoluteError);
        Assert.Equal(1, scores["hier-3"].Count); // plot 2 has no confirmed final

        // A model clearly closer in every lottery is "better"; with too few lotteries there is no verdict.
        var cases = Enumerable.Range(0, 6).Select(i => new EvaluationCase
        {
            Key = new PlotCycleKey("ALPHA", ResidentialDistrict.Mist, 1, 1, Ago(i).EntryStartsAt),
            CycleStart = Ago(i).EntryStartsAt, Checkpoint = 24, PredictedAt = Ago(i).ResultsStartAt.AddHours(-24), Entries = 5, CountAgeHours = 0,
            Final = 20 + i, Buyers = "private", World = "Alpha", Popularity = Core.Prediction.Popularity.Unknown, PlotLotteries = 0,
            Forecasts = new Dictionary<string, Forecast> { ["a"] = new(18 + i, 19 + i, 21 + i), ["b"] = new(5, 5 + i, 9) },
        }).ToList();
        Assert.Equal("better", Backtester.Compare(cases, "a", "b", 5).Verdict);
        Assert.Equal("worse", Backtester.Compare(cases, "b", "a", 5).Verdict);
        Assert.Contains("not enough", Backtester.Compare(cases.Take(3).ToList(), "a", "b", 5).Verdict, StringComparison.Ordinal);
    }

    [Fact]
    public void IntervalsAreConsistentAndCalibrationMovesTowardsHalf()
    {
        var replay = Backtester.Run(Simulate(cycles: 6, seed: 5), Clock, AllModels(), Now);
        Assert.NotEmpty(replay.Cases);
        foreach (var c in replay.Cases)
        {
            foreach (var (name, f) in c.Forecasts)
            {
                Assert.True(f.Low <= f.Likely && f.Likely <= f.High, $"{name}: {f}");
                Assert.True(f.Low >= c.Entries, $"{name} below the count: {f} vs {c.Entries}");
            }
        }

        var model = EntryProjection.ModelVersion;
        var scale = Evaluator.CalibrateIntervals(replay.Cases, model)!.Value;
        var before = MetricSet.Of(Backtester.ScoresFor(replay.Cases, model)).Coverage!.Value;
        var after = replay.Cases.Where(c => c.Forecasts.ContainsKey(model)).Average(c =>
        {
            var f = c.Forecasts[model];
            var low = EntryProjection.Scale(f.Low, f.Likely, c.Entries, scale);
            var high = EntryProjection.Scale(f.High, f.Likely, c.Entries, scale);
            return c.Final >= low && c.Final <= high ? 1.0 : 0.0;
        });
        Assert.True(Math.Abs(after - 0.5) <= Math.Abs(before - 0.5) + 1e-9, $"{before} -> {after} at {scale}");
    }

    [Fact]
    public void EvaluationIsReproducible()
    {
        var first = Evaluator.Run(Simulate(cycles: 7, seed: 9), Clock, Now).ToMarkdown();
        var second = Evaluator.Run(Simulate(cycles: 7, seed: 9), Clock, Now).ToMarkdown();
        Assert.Equal(first, second);
        Assert.Contains("## Against simpler baselines", first, StringComparison.Ordinal);
        Assert.Contains("growth-1 (original)", first, StringComparison.Ordinal);
    }
}
