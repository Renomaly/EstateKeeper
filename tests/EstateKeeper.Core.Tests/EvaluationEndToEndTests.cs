using System.Text.Json;
using EstateKeeper.Core.Evaluation;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// End-to-end checks of the Phase 4 evaluation on realistic simulated lotteries with known answers.
/// The simulation only exercises the machinery; it says nothing about real accuracy.
/// </summary>
public class EvaluationEndToEndTests
{
    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Last = Clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(400));
    private static readonly DateTimeOffset Now = Last.EndsAt;

    private static LotteryCycle Ago(int cycles) => Clock.CycleAt(Last.EntryStartsAt.AddDays(-9 * cycles));

    /// <summary>
    /// Two worlds, three districts, all sizes and buyer types; per-plot demand from very quiet to highly sought;
    /// a concave growth curve, some plots with late rushes; counts seen at irregular times with gaps (stale counts);
    /// final counts seen in the results period; a few plots whose final is never confirmed.
    /// </summary>
    internal static LotteryHistoryData Realistic(int cycles, int seed = 42, bool flatGrowth = false)
    {
        var random = new Random(seed);
        var data = new LotteryHistoryData();
        string[] worlds = ["Alpha", "Beta"];
        ResidentialDistrict[] districts = [ResidentialDistrict.Mist, ResidentialDistrict.Goblet, ResidentialDistrict.Shirogane];
        var plots = new List<(string World, ResidentialDistrict District, int Ward, int Plot, PlotSize Size, bool P, bool F, double Demand, bool LateRush)>();
        foreach (var world in worlds)
        {
            foreach (var district in districts)
            {
                for (var i = 0; i < 8; i++)
                {
                    var size = (PlotSize)(i % 3);
                    var demand = Math.Exp(1 + (random.NextDouble() * 3)) * (size == PlotSize.Large ? 2 : 1);
                    plots.Add((world, district, 1 + random.Next(30), 1 + random.Next(60), size, i % 4 != 0, i % 2 == 0, demand, random.NextDouble() < 0.2));
                }
            }
        }

        for (var c = cycles - 1; c >= 0; c--)
        {
            var cycle = Ago(c);
            var season = 1 + (0.3 * Math.Sin(c));
            foreach (var p in plots)
            {
                var final = (int)Math.Round(p.Demand * season * Math.Exp((random.NextDouble() - 0.5) * 0.8));
                var shape = p.LateRush ? 3.0 : 1.0;
                double Share(double hoursLeft) => flatGrowth ? 1 : 1 - Math.Pow(hoursLeft / 120, 1.0 / shape);
                var seen = random.Next(0, 7);
                var last = 0;
                foreach (var hoursLeft in Enumerable.Range(0, seen).Select(_ => 0.5 + (random.NextDouble() * 119)).OrderDescending())
                {
                    last = Math.Max(last, (int)Math.Floor(final * Share(hoursLeft)));
                    data.Observations.Add(Seen(p.World, p.District, p.Ward, p.Plot, p.Size, p.P, p.F, cycle, cycle.ResultsStartAt.AddHours(-hoursLeft), ObservedPhase.Entry, last));
                }

                if (random.NextDouble() < 0.05)
                {
                    continue; // final never seen
                }

                data.Observations.Add(Seen(p.World, p.District, p.Ward, p.Plot, p.Size, p.P, p.F, cycle, cycle.ResultsStartAt.AddHours(2 + random.Next(48)), ObservedPhase.Results, final));
                data.Outcomes.Add(new CycleOutcome
                {
                    World = p.World, DataCenter = "North", District = p.District, Ward = p.Ward, Plot = p.Plot, Size = p.Size,
                    Personal = p.P, FreeCompany = p.F, Price = 10_000_000, CycleStart = cycle.EntryStartsAt,
                    Status = OutcomeStatus.Confirmed, ConfirmedEntries = final, AtLeast = final,
                });
            }
        }

        return data;
    }

    private static LotteryObservation Seen(string world, ResidentialDistrict district, int ward, int plot, PlotSize size, bool personal, bool fc, LotteryCycle cycle, DateTimeOffset at, ObservedPhase phase, int entries) => new()
    {
        World = world, DataCenter = "North", District = district, Ward = ward, Plot = plot, Size = size, Personal = personal, FreeCompany = fc,
        Price = 10_000_000, CycleStart = cycle.EntryStartsAt, Phase = phase, ObservedAt = at, Entries = entries,
    };

    // Knows every answer from outside the harness, to check the scoring wiring (never something a real model could do).
    private sealed class AnswerKey(LotteryHistoryData full, int offset, string name) : IForecastModel
    {
        public string Name => name;

        public Func<ForecastQuestion, Forecast?> Train(LotteryHistoryData known, LotteryClock clock, DateTimeOffset at)
        {
            var cycle = clock.CycleAt(at).EntryStartsAt;
            var finals = full.Outcomes.Where(o => o.CycleStart == cycle).ToDictionary(o => (o.World, o.District, o.Ward, o.Plot), o => o.ConfirmedEntries!.Value);
            return q => finals.TryGetValue((q.Plot.World, q.Plot.District, q.Plot.Ward, q.Plot.Plot), out var f)
                ? new Forecast(Math.Max(0, f + offset - 1), Math.Max(0, f + offset), f + offset + 1)
                : null;
        }
    }

    // Records anything in its training data that it shouldn't be able to see.
    private sealed class LeakDetector : IForecastModel
    {
        public List<string> Violations { get; } = [];

        public int Trainings { get; private set; }

        public string Name => "leak detector";

        public Func<ForecastQuestion, Forecast?> Train(LotteryHistoryData known, LotteryClock clock, DateTimeOffset at)
        {
            Trainings++;
            var current = clock.CycleAt(at);
            Violations.AddRange(known.Observations.Where(o => o.ObservedAt > at).Select(o => $"count seen after {at:u}"));
            Violations.AddRange(known.Outcomes.Where(o => clock.CycleFrom(o.CycleStart).ResultsStartAt > at).Select(o => $"final of {o.CycleStart:u} before its results"));
            Violations.AddRange(known.Outcomes.Where(o => o.CycleStart == current.EntryStartsAt).Select(_ => "own lottery's final"));
            Violations.AddRange(known.Predictions.Select(_ => "recorded prediction"));
            return q => new Forecast(q.Entries, q.Entries, q.Entries);
        }
    }

    [Fact]
    public void ScoringMatchesKnownAnswers()
    {
        var data = Realistic(cycles: 4);
        var replay = Backtester.Run(data, Clock, [new AnswerKey(data, 0, "perfect"), new AnswerKey(data, 5, "plus five")], Now);
        Assert.NotEmpty(replay.Cases);

        var perfect = MetricSet.Of(Backtester.ScoresFor(replay.Cases, "perfect"));
        Assert.Equal(0, perfect.MeanAbsoluteError);
        Assert.Equal(0, perfect.RootMeanSquaredError);
        Assert.Equal(0, perfect.Bias);
        Assert.Equal(1, perfect.Coverage);
        Assert.Equal(2, perfect.MeanWidth!.Value, 1); // ±1 except where clipped at zero

        var plusFive = MetricSet.Of(Backtester.ScoresFor(replay.Cases, "plus five"));
        Assert.Equal(5, plusFive.MeanAbsoluteError);
        Assert.Equal(5, plusFive.MedianAbsoluteError);
        Assert.Equal(5, plusFive.Bias);
        Assert.Equal(0, plusFive.Coverage);

        var ranking = Backtester.RankingFor(replay.Cases, "perfect");
        Assert.Equal(1, ranking.Concordance);
        Assert.Equal(1, ranking.QuietPrecision!.Value, 1);
        Assert.Equal("better", Backtester.Compare(replay.Cases, "perfect", "plus five", 3).Verdict);
    }

    [Fact]
    public void NoModelEverSeesTheFutureAcrossAWholeRun()
    {
        var data = Realistic(cycles: 6, seed: 7);
        var detector = new LeakDetector();
        var replay = Backtester.Run(data, Clock, [detector], Now);
        Assert.Equal(replay.Cycles.Count * 8, detector.Trainings);
        Assert.Empty(detector.Violations);

        // A copy made the way /estate backtest makes it gives the same replay.
        var copy = JsonSerializer.Deserialize<LotteryHistoryData>(JsonSerializer.Serialize(data))!;
        var again = Backtester.Run(copy, Clock, [new CurrentModel()], Now);
        var first = Backtester.Run(data, Clock, [new CurrentModel()], Now);
        Assert.Equal(first.Cases.Select(c => c.Forecasts.Values.FirstOrDefault()), again.Cases.Select(c => c.Forecasts.Values.FirstOrDefault()));
        Assert.Equal(first.Cases.Count, again.Cases.Count);
    }

    [Fact]
    public void BaselinesBehaveAsTheirDefinitionsSay()
    {
        var data = Realistic(cycles: 5, seed: 11);
        var replay = Backtester.Run(data, Clock, Evaluator.Baselines, Now);
        foreach (var c in replay.Cases)
        {
            // Current count is the count, exactly.
            Assert.Equal(new Forecast(c.Entries, c.Entries, c.Entries), c.Forecasts["current count"]);

            // Nothing goes below the count.
            Assert.All(c.Forecasts.Values, f => Assert.True(f.Low >= c.Entries));
        }

        // Current count can only underpredict.
        Assert.True(MetricSet.Of(Backtester.ScoresFor(replay.Cases, "current count")).Bias <= 0);

        // With no growth at all (every count already final), current count is perfect.
        var flat = Backtester.Run(Realistic(cycles: 3, seed: 11, flatGrowth: true), Clock, [new CurrentCountModel()], Now);
        Assert.Equal(0, MetricSet.Of(Backtester.ScoresFor(flat.Cases.Where(c => c.Entries == c.Final), "current count")).MeanAbsoluteError ?? 0);
    }

    [Fact]
    public void FullPipelineProducesASensibleReport()
    {
        var data = Realistic(cycles: 12);
        var report = Evaluator.Run(data, Clock, Now);
        var markdown = report.ToMarkdown();

        Assert.Equal(12, report.Cycles);
        Assert.Equal(7, report.TuningCycles);
        Assert.Equal(5, report.EvaluationCycles);
        Assert.True(report.SkippedUnconfirmed > 0);
        Assert.True(report.SkippedNoCount > 0);
        Assert.Equal(6, report.Results.Count); // current, with supply, four baselines
        Assert.All(report.Results, r => Assert.True(r.Overall.Reliable, r.Model));
        Assert.Equal(5, report.Comparisons.Count);
        Assert.All(report.Comparisons, c => Assert.Contains(c.Verdict, new[] { "better", "worse", "no clear difference" }));
        Assert.True(report.Tuning.Ran);
        Assert.NotNull(report.Tuning.IntervalScale);
        Assert.Equal(7, report.Results[0].Breakdowns.Count);

        // Growth exists in the simulation, so projecting it must beat ignoring it.
        Assert.Equal("better", report.Comparisons.Single(c => c.Baseline == "current count").Verdict);
        Assert.Contains("## Tuning", markdown, StringComparison.Ordinal);

        if (Environment.GetEnvironmentVariable("ESTATEKEEPER_SAMPLE_REPORT") is { Length: > 0 } path)
        {
            File.WriteAllText(path, markdown);
        }
    }

    [Fact]
    public void ThinDataIsFlaggedEverywhere()
    {
        var report = Evaluator.Run(Realistic(cycles: 2, seed: 5), Clock, Now);
        Assert.Equal(0, report.TuningCycles);
        Assert.False(report.Tuning.Ran);
        Assert.All(report.Results, r => Assert.False(r.Overall.Reliable));
        Assert.All(report.Comparisons, c => Assert.Null(c.Low95));
        Assert.Contains(report.Limitations, l => l.Contains("too few to hold some back", StringComparison.Ordinal));
        Assert.Contains("*", report.ToMarkdown(), StringComparison.Ordinal);
    }
}
