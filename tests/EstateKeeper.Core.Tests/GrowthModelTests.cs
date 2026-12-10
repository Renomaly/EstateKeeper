using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Phase 3: adaptive bidding growth.</summary>
public class GrowthModelTests
{
    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Current = Clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(400));

    // Share of the final count reached, by hours before the close.
    private static readonly (double Hours, double Share)[] Normal = [(108, 0.4), (72, 0.65), (48, 0.78), (24, 0.88), (6, 0.96), (2, 0.99)];
    private static readonly (double Hours, double Share)[] LateRush = [(108, 0.15), (72, 0.25), (48, 0.3), (24, 0.4), (6, 0.7), (2, 0.9)];

    private static LotteryCycle Past(int cyclesAgo) => Clock.CycleAt(Current.EntryStartsAt.AddDays(-9 * cyclesAgo));

    private static DateTimeOffset Left(double hours) => Current.ResultsStartAt.AddHours(-hours);

    private static double ProgressAt(double hoursLeft) => EntryProjection.Progress(Current, Left(hoursLeft));

    private static PlotTraits Plot(int plot = 5, int ward = 1, string world = "Alpha", PlotSize size = PlotSize.Medium) =>
        new(world, ResidentialDistrict.Mist, ward, plot, size, true, false, 16_000_000);

    private static LotteryObservation Seen(PlotTraits p, LotteryCycle cycle, double hoursLeft, int entries) => new()
    {
        World = p.World,
        DataCenter = "North",
        District = p.District,
        Ward = p.Ward,
        Plot = p.Plot,
        Size = p.Size,
        Personal = p.Personal,
        FreeCompany = p.FreeCompany,
        Price = p.Price,
        CycleStart = cycle.EntryStartsAt,
        Phase = ObservedPhase.Entry,
        ObservedAt = cycle.ResultsStartAt.AddHours(-hoursLeft),
        Entries = entries,
    };

    private static CycleOutcome Final(PlotTraits p, LotteryCycle cycle, int final) => new()
    {
        World = p.World,
        DataCenter = "North",
        District = p.District,
        Ward = p.Ward,
        Plot = p.Plot,
        Size = p.Size,
        Personal = p.Personal,
        FreeCompany = p.FreeCompany,
        Price = p.Price,
        CycleStart = cycle.EntryStartsAt,
        Status = OutcomeStatus.Confirmed,
        ConfirmedEntries = final,
    };

    private sealed class Builder
    {
        public LotteryHistoryData Data { get; } = new() { Observations = [], Outcomes = [] };

        public Builder Periods(PlotTraits p, int final, (double Hours, double Share)[] curve, int periods = 6, bool withCounts = true)
        {
            for (var c = 1; c <= periods; c++)
            {
                var cycle = Past(c);
                Data.Outcomes.Add(Final(p, cycle, final));
                if (withCounts)
                {
                    foreach (var (hours, share) in curve)
                    {
                        Data.Observations.Add(Seen(p, cycle, hours, (int)Math.Round(final * share)));
                    }
                }
            }

            return this;
        }

        public Builder Now(PlotTraits p, params (double Hours, int Entries)[] counts)
        {
            foreach (var (hours, entries) in counts)
            {
                Data.Observations.Add(Seen(p, Current, hours, entries));
            }

            return this;
        }

        // Plenty of ordinary medium personal plots, so reference groups exist.
        public Builder Neighbourhood(int final = 20)
        {
            for (var i = 0; i < 10; i++)
            {
                Periods(Plot(plot: 10 + i, ward: 2), final, Normal, periods: 3);
            }

            return this;
        }

        public EntryProjection Model(double hoursLeft) => new(Data, Clock, Left(hoursLeft));
    }

    [Fact]
    public void QuietEarlyPeriodLeansOnHistory()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 40, Normal).Model(114);

        var early = model.Project(2, ProgressAt(114), plot)!;
        Assert.InRange(early.Likely, 25, 60);
        Assert.True(early.Low >= 2);

        // Without history, two early entries only grow by the usual curve.
        var blank = new EntryProjection(new LotteryHistoryData(), Clock, Left(114)).Project(2, ProgressAt(114), plot)!;
        Assert.True(blank.Likely < 10, blank.ToString());
    }

    [Fact]
    public void ZeroEntriesOnAPopularPlotDoNotMeanZero()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 60, Normal).Model(60);

        // Halfway through with nobody yet is unusual for a plot that ends near 60, so far fewer are expected, but not zero.
        var mid = model.Project(0, ProgressAt(60), plot)!;
        Assert.True(mid.Likely >= 3 && mid.High >= 10, mid.ToString());
        Assert.True(model.Project(0, ProgressAt(110), plot)!.Likely >= 30);

        // Late on, zero still allows for some last-minute entries, but far fewer.
        var late = model.Project(0, ProgressAt(3), plot)!;
        Assert.InRange(late.Likely, 0, 5);
        Assert.True(late.High >= 1);
    }

    [Fact]
    public void RapidIncreaseIsAccelerating()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 20, Normal).Now(plot, (64, 10), (58, 30)).Model(57);

        Assert.Equal(BiddingTrend.Accelerating, model.TrendOf(plot, Left(57)));
        Assert.True(model.Project(30, ProgressAt(57), plot, ProgressAt(58))!.Likely > 30);
    }

    [Fact]
    public void LateSurgesAreLearnedNotAssumed()
    {
        var surge = Plot(plot: 5);
        var popular = Plot(plot: 7);
        var builder = new Builder().Neighbourhood()
            .Periods(surge, 40, LateRush, periods: 8)
            .Periods(popular, 120, Normal, periods: 8)
            .Now(surge, (34, 10), (30, 12));
        var model = builder.Model(30);
        var band = model.PopularityOf(surge);

        Assert.True(model.Growth.HasLateSurge(surge, band));
        Assert.True(model.Growth.LateShare(24, surge, band) > 0.4);

        // A popular plot whose entries come in steadily is not assumed to surge.
        Assert.False(model.Growth.HasLateSurge(popular, model.PopularityOf(popular)));
        Assert.Equal(BiddingTrend.LateSurgeExpected, model.TrendOf(surge, Left(30)));

        // The same count projects higher on the plot that usually surges.
        Assert.True(model.Project(12, ProgressAt(30), surge)!.Likely > model.Project(12, ProgressAt(30), Plot(plot: 12, ward: 2))!.Likely);
    }

    [Fact]
    public void StaleCountsNearTheDeadlineAreNotOverTrusted()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 30, Normal).Now(plot, (80, 6), (70, 10)).Model(2);

        var fresh = model.Project(10, ProgressAt(2), plot)!;
        var stale = model.Project(10, ProgressAt(2), plot, ProgressAt(70))!;
        Assert.True(stale.Likely > fresh.Likely, $"{stale} vs {fresh}");
        Assert.True(stale.High - stale.Low >= fresh.High - fresh.Low);
        Assert.Equal(BiddingTrend.InsufficientData, model.TrendOf(plot, Left(2)));
    }

    [Fact]
    public void IrregularObservationsStillGiveSensibleProjections()
    {
        var plot = Plot();
        var builder = new Builder().Neighbourhood();
        var random = new Random(7);
        for (var c = 1; c <= 8; c++)
        {
            var cycle = Past(c);
            builder.Data.Outcomes.Add(Final(plot, cycle, 30));

            // Between one and four counts at random times, some periods with big gaps.
            var times = Enumerable.Range(0, random.Next(1, 5)).Select(_ => random.NextDouble() * 118 + 1).Order().ToList();
            foreach (var hours in times)
            {
                var share = 1 - (0.7 * hours / 120);
                builder.Data.Observations.Add(Seen(plot, cycle, hours, (int)Math.Round(30 * share)));
            }
        }

        var model = builder.Model(100);
        var previous = int.MaxValue;
        foreach (var hours in new[] { 110.0, 90, 60, 30, 12, 3, 0.5 })
        {
            var p = model.Project(10, ProgressAt(hours), plot)!;
            Assert.True(p.Low >= 10 && p.Likely >= p.Low && p.High >= p.Likely, p.ToString());
            Assert.True(p.Likely <= previous, $"{hours}h: {p.Likely} after {previous}");
            previous = p.Likely;
        }
    }

    [Fact]
    public void UnexpectedlyQuietPopularPlotFollowsTheCount()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 100, Normal).Now(plot, (36, 5), (13, 8)).Model(12);

        var p = model.Project(8, ProgressAt(12), plot, ProgressAt(13))!;
        Assert.InRange(p.Likely, 8, 30);
        Assert.Equal(BiddingTrend.SlowerThanExpected, model.TrendOf(plot, Left(12)));
    }

    [Fact]
    public void UnexpectedlyCompetitiveQuietPlotKeepsGrowing()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 5, Normal).Now(plot, (72, 10), (60, 40)).Model(60);

        Assert.True(model.Project(40, ProgressAt(60), plot)!.Likely >= 45);
        Assert.Equal(BiddingTrend.Accelerating, model.TrendOf(plot, Left(60)));
    }

    [Fact]
    public void MissingGrowthHistoryFallsBackWithoutInventingAny()
    {
        var plot = Plot();

        // Final counts only (like shipped history): demand is known, growth is not.
        var model = new Builder().Periods(plot, 30, Normal, withCounts: false).Model(60);
        Assert.False(model.HasLearned);
        var p = model.Project(10, ProgressAt(60), plot)!;
        Assert.True(p.Low >= 10 && p.High > p.Low);

        // Unknown is not zero: an unknown count gives history's range, zero gives what's left to come.
        var unknown = model.ProjectUnknown(plot)!;
        Assert.InRange(unknown.Likely, 25, 35);
        Assert.True(model.Project(0, ProgressAt(60), plot)!.Likely < unknown.Likely);

        // Nothing known at all: no count and no history says nothing.
        var blank = new EntryProjection(new LotteryHistoryData(), Clock, Left(60));
        Assert.Null(blank.ProjectUnknown(plot));
        Assert.Null(blank.Project(0, ProgressAt(60), plot));
        Assert.Equal(BiddingTrend.InsufficientData, blank.TrendOf(plot, Left(60)));
    }

    [Fact]
    public void ExtremeCountsAreHandledGracefully()
    {
        var plot = Plot();
        var builder = new Builder().Neighbourhood(final: 10);
        builder.Periods(Plot(plot: 25, ward: 3), 100_000, Normal, periods: 1);
        var model = builder.Model(119);

        var huge = model.Project(50_000, ProgressAt(119), plot)!;
        Assert.True(huge.Low >= 50_000 && huge.High <= 1_000_000, huge.ToString());

        var ordinary = model.Project(3, ProgressAt(100), Plot(plot: 11, ward: 2))!;
        Assert.InRange(ordinary.Likely, 3, 30);

        Assert.NotNull(model.Project(1, 0, plot));
        Assert.NotNull(model.Project(int.MaxValue / 2, 1, plot));
    }

    [Fact]
    public void ProjectionsNeverFallBelowTheLatestCount()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 3, Normal).Model(60);
        foreach (var count in new[] { 1, 5, 50, 500 })
        {
            foreach (var progress in new[] { 0.0, 0.2, 0.5, 0.8, 0.99, 1.0 })
            {
                var p = model.Project(count, progress, plot)!;
                Assert.True(p.Low >= count && p.Likely >= count && p.High >= count, $"{count} at {progress}: {p}");
            }
        }
    }

    [Theory]
    [InlineData("own")]
    [InlineData("comparables")]
    [InlineData("finals only")]
    public void FewEarlyEntriesStillProjectStrongCompetition(string evidence)
    {
        var plot = Plot();
        var builder = new Builder();
        switch (evidence)
        {
            case "own": builder.Periods(plot, 40, Normal); break;
            case "comparables": builder.Neighbourhood(final: 40); break;
            default: builder.Periods(plot, 40, Normal, withCounts: false); break;
        }

        // 6 hours into the period, 0 to 3 entries on a plot whose history says about 40.
        var model = builder.Model(114);
        var previous = 0;
        foreach (var count in new[] { 0, 1, 2, 3 })
        {
            var p = model.Project(count, ProgressAt(114), plot)!;
            Assert.True(p.Likely >= 25, $"{evidence}, {count} early: {p}");
            Assert.True(p.High >= 40, $"{evidence}, {count} early: {p}");
            Assert.True(p.Likely >= previous, $"{evidence}: more entries never project fewer ({count}: {p})");
            previous = p.Likely;
        }

        // A plot that stays that quiet is believed more as the period goes on.
        var late = builder.Model(24).Project(1, ProgressAt(24), plot)!;
        Assert.True(late.Likely <= 10, late.ToString());
    }
}
