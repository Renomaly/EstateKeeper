using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Evaluation;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Phase 5: prediction confidence, odds and the shared plot outlook.</summary>
public partial class OutlookTests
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

        public EntryProjection Model(double hoursLeft, PredictionPerformance? performance = null) => new(Data, Clock, Left(hoursLeft), performance: performance);
    }

    private static PlotOutlook Outlook(EntryProjection model, PlotTraits plot, int? reported, double hoursLeft, double ageHours = 0.1, YourEntries? yours = null) =>
        PlotOutlook.Build(model, plot, new CountReport(reported, reported is null ? null : Left(hoursLeft + ageHours), true), Current, Left(hoursLeft), yours);

    private static PredictionPerformance Measured(double logError, double coverage, double scale = 1, bool reliable = true) =>
        new(EntryProjection.ModelVersion, Left(120), 8, 400, PredictionPerformance.Stages.Select(s => new PerformanceBucket(s, 100, 8, coverage, logError, scale, reliable)).ToList());

    // ---- Odds ----

    [Fact]
    public void SingleEntryOddsCountYouOnTopOfTheReportedEntries()
    {
        Assert.Equal(1.0 / 15, LotteryOdds.Chance(14, 1), 9);
        Assert.Equal("6.7%", OddsFormat.Percent(LotteryOdds.Chance(14, 1)));
        Assert.Equal(1.0, LotteryOdds.Chance(0, 1));
        Assert.Equal(0, LotteryOdds.Chance(10, 0));
    }

    [Fact]
    public void MultipleEntriesShareOnePlotsDraw()
    {
        // Two of your entries among 18 others: 2 in 20.
        Assert.Equal(0.1, LotteryOdds.Chance(18, 2), 9);
        // Separate plots are separate draws.
        Assert.Equal(1 - (0.9 * 0.8), LotteryOdds.AtLeastOne([0.1, 0.2]), 9);
    }

    [Fact]
    public void EntriesAlreadyInTheCountAreNotCountedTwice()
    {
        var counted = new YourEntries(2, 0, 2);
        var notCounted = new YourEntries(2, 0, 0);
        Assert.Equal(3, LotteryOdds.OthersIn(5, counted));
        Assert.Equal(5, LotteryOdds.OthersIn(5, notCounted));
        Assert.Equal(2.0 / 5, LotteryOdds.Chance(LotteryOdds.OthersIn(5, counted), counted.Total), 9);
        Assert.Equal(2.0 / 7, LotteryOdds.Chance(LotteryOdds.OthersIn(5, notCounted), notCounted.Total), 9);

        // A count lower than your counted entries (impossible, but a stale count could suggest it) never goes negative.
        Assert.Equal(0, LotteryOdds.OthersIn(1, counted));
    }

    [Fact]
    public void AutoWorksOutWhichEntriesTheCountIncludes()
    {
        var reportedAt = Left(50);
        var entries = new[] { Left(60), Left(40) };
        Assert.Equal(1, YourEntries.From(entries, 0, CountedChoice.Auto, reportedAt).SubmittedCounted);
        Assert.Equal(2, YourEntries.From(entries, 0, CountedChoice.Yes, reportedAt).SubmittedCounted);
        Assert.Equal(0, YourEntries.From(entries, 0, CountedChoice.No, reportedAt).SubmittedCounted);
        Assert.Equal(0, YourEntries.From(entries, 0, CountedChoice.Auto, null).SubmittedCounted);
    }

    [Fact]
    public void AnEntryAddedByHandAfterTheCloseIsAmongTheFinalEntries()
    {
        // EstateKeeper missed it, and the player adds it once results are out. The nine final entries were counted before
        // that, and it was one of them.
        var ledger = new EntryLedger([], Clock);
        var late = Current.ResultsStartAt.AddHours(20);
        ledger.AddMissed(Entered(Kai, FcPlot(12)), late);
        Assert.Equal(late, ledger.All.Single().RecordedAt);
        var yours = YourEntries.From([.. ledger.All.Select(e => Current.MadeAt(e.RecordedAt))], 0, CountedChoice.Auto, Left(2));
        Assert.Equal(1.0 / 9, LotteryOdds.Chance(LotteryOdds.OthersIn(9, yours), yours.Total), 9);

        // One recorded while entries were open keeps its time.
        Assert.Equal(Left(1), Current.MadeAt(Left(1)));
    }

    [Fact]
    public void PlannedEntriesAddToYourShare()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 40, Normal).Now(plot, (30, 9), (10, 10)).Model(10);
        // One submitted entry already in the count of 10, two more planned (an alt and a Free Company): 3 of 12.
        var outlook = Outlook(model, plot, 10, 10, yours: new YourEntries(1, 2, 1));
        Assert.Equal(9, outlook.OthersNow);
        Assert.Equal(3.0 / 12, outlook.CurrentChance!.Value, 9);
        Assert.False(outlook.Hypothetical);
        Assert.Equal("Your 3 entries together", PlotHeadline.Of(outlook, []).Whose);

        // The projected final includes your three entries on top of other players'.
        Assert.Equal(outlook.OthersAtClose!.Low + 3, outlook.Projected!.Low);
        Assert.Equal(outlook.OthersAtClose.High + 3, outlook.Projected.High);
        Assert.Equal(3.0 / (outlook.OthersAtClose.High + 3), outlook.ProjectedChanceLow!.Value, 9);
        Assert.Equal(3.0 / (outlook.OthersAtClose.Low + 3), outlook.ProjectedChanceHigh!.Value, 9);
    }

    [Fact]
    public void ProjectedOddsAverageOverTheWholeSpread()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 40, Normal).Now(plot, (100, 8)).Model(96);
        var outlook = Outlook(model, plot, 8, 96);
        var others = outlook.OthersAtClose!;
        Assert.NotEmpty(others.Distribution);
        Assert.Equal(1.0, others.Distribution.Sum(d => d.Chance), 6);
        Assert.All(others.Distribution, d => Assert.True(d.Final >= 8));

        // 1/(F+1) is convex, so the true chance is at least the chance at the middle of the spread.
        var atMedian = LotteryOdds.Chance(others.Likely, 1);
        Assert.True(outlook.ProjectedChance >= atMedian * 0.98, $"{outlook.ProjectedChance} vs {atMedian}");
        Assert.True(outlook.ProjectedChanceLow <= outlook.ProjectedChanceHigh);
        Assert.True(outlook.ProjectedChanceHigh <= outlook.CurrentChance, "odds at the close can't beat odds now");
    }

    [Fact]
    public void ResultsPeriodShowsOnlyRealEntries()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 40, Normal).Model(-10);
        var outlook = PlotOutlook.Build(model, plot, new CountReport(10, Left(-5), false), Current, Left(-10), new YourEntries(1, 3, 1));
        Assert.Equal(0.1, outlook.CurrentChance!.Value, 9);
        Assert.Equal(0, outlook.Yours.Planned);
        Assert.Null(outlook.Projected);

        // What a card says under the chance goes with it: a count that's known isn't called unknown.
        Assert.Equal("At the final count", PlotOutlook.ChanceNote(outlook));
        var nobody = PlotOutlook.Build(model, plot, new CountReport(9, Left(-5), false), Current, Left(-10));
        Assert.Equal((null, "Entries have closed"), (nobody.CurrentChance, PlotOutlook.ChanceNote(nobody)));
        Assert.Equal("No entry count yet", PlotOutlook.ChanceNote(PlotOutlook.Build(model, plot, new CountReport(null, null, false), Current, Left(-10))));
        Assert.Equal("No entry count yet", PlotOutlook.ChanceNote(null));
        Assert.StartsWith("Likely ", PlotOutlook.ChanceNote(Outlook(new Builder().Neighbourhood().Periods(plot, 40, Normal).Model(60), plot, 12, 60)), StringComparison.Ordinal);
        Assert.Equal("Your chance in the draw", PlotHeadline.Of(outlook, []).Whose);
    }

    // ---- Zero, unknown, stale ----

    [Fact]
    public void ZeroEntriesAreACountNotAMissingOne()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 40, Normal).Model(60);
        var outlook = Outlook(model, plot, 0, 60);
        Assert.Equal(CountFreshness.Recent, outlook.Freshness);
        Assert.Equal(1.0, outlook.CurrentChance);
        Assert.StartsWith("0 entries, read ", PlotHeadline.Of(outlook, []).Count, StringComparison.Ordinal);
        Assert.NotNull(outlook.Projected);
        Assert.True(outlook.Projected!.High >= 1);
    }

    [Fact]
    public void UnknownCountFallsBackToHistoryWithLowConfidence()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 40, Normal).Model(60);
        var outlook = Outlook(model, plot, null, 60);
        Assert.Equal(CountFreshness.Unavailable, outlook.Freshness);
        Assert.Null(outlook.CurrentChance);
        Assert.NotNull(outlook.Projected);
        Assert.Equal(ConfidenceLevel.Low, outlook.Confidence.Level);
        Assert.Contains("Recent observations are unavailable.", outlook.Notes);
        Assert.Equal("No count yet in this lottery", PlotHeadline.Of(outlook, []).Count);
    }

    [Fact]
    public void UnknownCountWithNoHistoryIsInsufficientData()
    {
        var model = new EntryProjection(new LotteryHistoryData(), Clock, Left(60));
        var outlook = Outlook(model, Plot(), null, 60);
        Assert.Equal(ConfidenceLevel.InsufficientData, outlook.Confidence.Level);
        Assert.Null(outlook.Projected);
        Assert.Equal("Not enough data", outlook.ProjectedText);
        Assert.StartsWith("There isn't enough data", outlook.Insight, StringComparison.Ordinal);
        Assert.Equal("—", outlook.ProjectedOddsText);
    }

    [Fact]
    public void StaleCountsAreMarkedAndHoldConfidenceBack()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 40, Normal).Now(plot, (79, 20)).Model(60);
        var outlook = Outlook(model, plot, 20, 60, ageHours: 19);
        Assert.Equal(CountFreshness.Stale, outlook.Freshness);
        Assert.Equal(("20 entries, read 19 hours ago", HuntTone.Ask), (PlotHeadline.Of(outlook, []).Count, PlotHeadline.Of(outlook, []).Tone));
        Assert.True(outlook.Confidence.Level <= ConfidenceLevel.Moderate);
        Assert.Contains(outlook.Notes, n => n.StartsWith("Recent observations are unavailable", StringComparison.Ordinal));
        Assert.StartsWith("The last count was read 19 hours ago", outlook.Insight, StringComparison.Ordinal);

        // The same count an hour old is recent; near the close, an hour is already stale.
        Assert.Equal(CountFreshness.Recent, PredictionConfidence.FreshnessOf(1, 60));
        Assert.Equal(CountFreshness.Stale, PredictionConfidence.FreshnessOf(1.5, 3));
        Assert.Equal(CountFreshness.Unavailable, PredictionConfidence.FreshnessOf(null, 3));
    }

    // ---- Confidence ----

    [Fact]
    public void NoHistoryEarlyOnIsLowConfidence()
    {
        var plot = Plot();
        var data = new LotteryHistoryData { Observations = [Seen(plot, Current, 100, 3)], Outcomes = [] };
        var outlook = Outlook(new EntryProjection(data, Clock, Left(100)), plot, 3, 100);
        Assert.Equal(ConfidenceLevel.Low, outlook.Confidence.Level);
        Assert.Contains("Limited history for this plot.", outlook.Notes);
        Assert.Equal("Based primarily on current lottery activity.", outlook.Basis);
    }

    [Fact]
    public void NothingKnownAndNobodyYetIsInsufficientData()
    {
        var outlook = Outlook(new EntryProjection(new LotteryHistoryData(), Clock, Left(100)), Plot(), 0, 100);
        Assert.Equal(ConfidenceLevel.InsufficientData, outlook.Confidence.Level);
        Assert.Equal("Not enough data for a prediction yet.", outlook.Basis);
    }

    [Fact]
    public void HighConfidenceNeedsMeasuredResultsOrAFreshCountAtTheClose()
    {
        var plot = Plot();
        var builder = new Builder().Neighbourhood(40).Periods(plot, 40, Normal, periods: 12).Now(plot, (10, 35), (6, 38));

        // A tight range at 5h left, but nothing measured yet: Moderate at most.
        var unmeasured = Outlook(builder.Model(5), plot, 38, 5);
        Assert.True(unmeasured.Confidence.Level <= ConfidenceLevel.Moderate, unmeasured.Confidence.ToString());

        // The same with good measured results at this stage can be High.
        var measured = Outlook(builder.Model(5, Measured(0.1, 0.5)), plot, 38, 5);
        Assert.Equal(ConfidenceLevel.High, measured.Confidence.Level);

        // Poor measured results drop a level.
        var poor = Outlook(builder.Model(5, Measured(0.8, 0.1)), plot, 38, 5);
        Assert.True(poor.Confidence.Level < ConfidenceLevel.High);

        // Unmeasured, but 1h left with a fresh count and two counts seen: High.
        var pinned = Outlook(new Builder().Neighbourhood(40).Periods(plot, 40, Normal, periods: 12).Now(plot, (3, 39), (1.2, 40)).Model(1), plot, 40, 1);
        Assert.Equal(ConfidenceLevel.High, pinned.Confidence.Level);
    }

    [Fact]
    public void ConfidenceIsNotJustSampleSize()
    {
        var plot = Plot();
        // Lots of history, but the count is a day old and only seen once: never High.
        var model = new Builder().Neighbourhood(40).Periods(plot, 40, Normal, periods: 12).Now(plot, (30, 37)).Model(5);
        var outlook = Outlook(model, plot, 37, 5, ageHours: 25, yours: null);
        Assert.Equal(ConfidenceLevel.Low, outlook.Confidence.Level);
        Assert.Contains(outlook.Confidence.Reasons, r => r.Contains("old", StringComparison.Ordinal));
    }

    [Fact]
    public void WidelyVaryingHistoryCapsConfidence()
    {
        var plot = Plot();
        var builder = new Builder().Neighbourhood(20);
        var finals = new[] { 2, 80, 5, 120, 3, 60, 4, 90 };
        for (var c = 0; c < finals.Length; c++)
        {
            builder.Data.Outcomes.Add(Final(plot, Past(c + 1), finals[c]));
        }

        var outlook = Outlook(builder.Model(110, Measured(0.1, 0.5)), plot, null, 110);
        Assert.True(outlook.Confidence.Level <= ConfidenceLevel.Low, outlook.Confidence.ToString());
    }

    // ---- Calibration ----

    [Fact]
    public void MeasuredCalibrationWidensRanges()
    {
        var plot = Plot();
        var builder = new Builder().Neighbourhood().Periods(plot, 40, Normal).Now(plot, (80, 20));
        var plain = Outlook(builder.Model(70), plot, 20, 70).Projected!;
        var wide = Outlook(builder.Model(70, Measured(0.3, 0.3, scale: 2)), plot, 20, 70).Projected!;
        Assert.True(wide.High - wide.Low > plain.High - plain.Low, $"{wide} vs {plain}");
        Assert.Equal(2, wide.IntervalScale);

        // Unreliable measurements, or ones from another model version, change nothing.
        var unreliable = Outlook(builder.Model(70, Measured(0.3, 0.3, scale: 2, reliable: false)), plot, 20, 70).Projected!;
        Assert.Equal((plain.Low, plain.High), (unreliable.Low, unreliable.High));
        var other = Measured(0.3, 0.3, scale: 2) with { ModelVersion = "old" };
        var stale = Outlook(builder.Model(70, other), plot, 20, 70).Projected!;
        Assert.Equal((plain.Low, plain.High), (stale.Low, stale.High));
    }

    [Fact]
    public void PerformanceIsMeasuredFromFinishedLotteries()
    {
        var plot = Plot();
        var builder = new Builder().Neighbourhood().Periods(plot, 40, Normal);
        var measured = PredictionPerformance.Measure(builder.Data, Clock, Left(100));
        Assert.Equal(EntryProjection.ModelVersion, measured.ModelVersion);
        Assert.True(measured.Lotteries >= 3);
        Assert.Equal(4, measured.Buckets.Count);
        Assert.True(measured.Forecasts > 0);
        Assert.Equal(measured.Buckets[0], measured.For(48));
        Assert.Equal(measured.Buckets[3], measured.For(0.5));

        // Nothing finished: nothing reliable, ranges untouched.
        var none = PredictionPerformance.Measure(new LotteryHistoryData(), Clock, Left(100));
        Assert.All(none.Buckets, b => Assert.False(b.Reliable));
        Assert.Equal(1, none.ScaleFor(10));
    }

    // ---- Explanations and formatting ----

    [Fact]
    public void BasisSaysWhereThePredictionComesFrom()
    {
        var plot = Plot();
        var builder = new Builder().Neighbourhood().Periods(plot, 40, Normal, periods: 8);
        var early = Outlook(builder.Model(118), plot, 1, 118);
        Assert.StartsWith("Based on previous lotteries for this exact plot", early.Basis);
        Assert.NotNull(early.BasisCount);
        Assert.EndsWith("comparable lotteries", early.BasisCount);

        var late = Outlook(new Builder().Neighbourhood().Periods(plot, 40, Normal, periods: 8).Now(plot, (4, 38), (1.5, 40)).Model(1), plot, 40, 1);
        Assert.Equal("Based primarily on current lottery activity.", late.Basis);

        // Only other wards' plot 5 known: the same spot elsewhere.
        var equivalent = new Builder().Neighbourhood();
        foreach (var ward in new[] { 3, 4, 5, 6 })
        {
            equivalent.Periods(Plot(ward: ward), 40, Normal, periods: 4);
        }

        var viaWards = Outlook(equivalent.Model(118), plot, 1, 118);
        Assert.StartsWith("Based on equivalent plots across other wards", viaWards.Basis);
    }

    [Fact]
    public void RangesAndChancesFormatConsistently()
    {
        Assert.Equal("30–45", OddsFormat.CountRange(30, 45));
        Assert.Equal("30", OddsFormat.CountRange(30, 30));
        Assert.Equal("2.2–3.3%", OddsFormat.PercentRange(1.0 / 45, 1.0 / 30));
        Assert.Equal("2.2–3.3%", OddsFormat.PercentRange(1.0 / 30, 1.0 / 45));
        Assert.Equal("6.7%", OddsFormat.Percent(1.0 / 15));
        Assert.Equal("25%", OddsFormat.Percent(0.25));
        Assert.Equal("<0.1%", OddsFormat.Percent(0.0004));
        Assert.Equal(">99%", OddsFormat.Percent(1));
        Assert.Equal(">99%", OddsFormat.Percent(0.996));
        Assert.Equal(">99%", OddsFormat.Percent(0.9999));
        Assert.Equal("99%", OddsFormat.Percent(0.99));
        Assert.Equal("100%", OddsFormat.Percent(1, certain: true));
        Assert.Equal(">99%", OddsFormat.Percent(0.999, certain: true));
        Assert.Equal("Currently uncontested", OddsFormat.Current(1, entriesOpen: true));
        Assert.Equal("100%", OddsFormat.Current(1, entriesOpen: false));
        Assert.Equal(">99%", OddsFormat.Current(0.995, entriesOpen: false));
        Assert.Equal("95% to >99%", OddsFormat.PercentRange(0.95, 0.999));
        Assert.Equal("10–25%", OddsFormat.PercentRange(0.1, 0.25));
        Assert.Equal("50%", OddsFormat.PercentRange(0.5, 0.5));
        Assert.Equal("8 to 14%", OddsFormat.Between(0.14, 0.08));
        Assert.Equal("2.2 to 3.3%", OddsFormat.Between(1.0 / 45, 1.0 / 30));
        Assert.Equal("0.4 to 12%", OddsFormat.Between(0.004, 0.12));
        Assert.Equal("95 to >99%", OddsFormat.Between(0.95, 0.999));
        Assert.Equal("10%", OddsFormat.Between(0.099, 0.1));
        Assert.Equal("Read just now", OddsFormat.Updated(TimeSpan.FromSeconds(20)));
        Assert.Equal("Read 1 minute ago", OddsFormat.Updated(TimeSpan.FromMinutes(1.5)));
        Assert.Equal("Read 4 minutes ago", OddsFormat.Updated(TimeSpan.FromMinutes(4)));
        Assert.Equal("Read 2 hours ago", OddsFormat.Updated(TimeSpan.FromHours(2.2)));
        Assert.Equal("Read 19 hours ago", OddsFormat.Updated(TimeSpan.FromHours(19)));
        Assert.Equal("Read 3 days ago", OddsFormat.Updated(TimeSpan.FromDays(3)));
        Assert.Equal("High demand", PlotOutlook.Label(Popularity.HighlySought));
        Assert.Equal("Late surge expected", PlotOutlook.Label(BiddingTrend.LateSurgeExpected));
        Assert.Equal("Insufficient data", PlotOutlook.Label(ConfidenceLevel.InsufficientData));
    }

    [Fact]
    public void TheSameCountGivesTheSameWordsEverywhere()
    {
        var plot = Plot();
        var model = new Builder().Neighbourhood().Periods(plot, 40, Normal).Now(plot, (40, 14)).Model(36);
        var outlook = Outlook(model, plot, 14, 36, ageHours: 8.0 / 60);
        var words = PlotHeadline.Of(outlook, []);
        Assert.Equal(("With one entry", "14 entries, read 8 minutes ago"), (words.Whose, words.Count));
        Assert.Equal(OddsFormat.Percent(outlook.ProjectedChance!.Value), words.Figure);
        Assert.Equal("6.7%", outlook.CurrentOddsText);
        Assert.False(string.IsNullOrWhiteSpace(outlook.Insight));

        // Built twice from the same inputs, everything matches (the list, the watchlist and the details share one builder).
        var again = Outlook(model, plot, 14, 36, ageHours: 8.0 / 60);
        Assert.Equal(words, PlotHeadline.Of(again, []));
        Assert.Equal((outlook.ProjectedOddsText, outlook.ProjectedText, outlook.Insight), (again.ProjectedOddsText, again.ProjectedText, again.Insight));
    }

    [Fact]
    public void MeasuredPerformanceAndAssumptionsSurviveSaving()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ek-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var store = new EstateKeeper.Core.Storage.JsonFileStore<EstateKeeper.Core.Storage.EstateData>(Path.Combine(directory, "data.json"));
            var data = new EstateKeeper.Core.Storage.EstateData { Performance = Measured(0.15, 0.45, scale: 1.4) };
            data.OddsAssumptions.Add(new OddsAssumption { World = "Alpha", District = ResidentialDistrict.Mist, Ward = 1, Plot = 5, CycleStart = Current.EntryStartsAt, Planned = 2, Counted = CountedChoice.Yes });
            store.Save(data);
            var loaded = store.Load().Value;
            Assert.Equal(EntryProjection.ModelVersion, loaded.Performance!.ModelVersion);
            Assert.Equal(4, loaded.Performance.Buckets.Count);
            Assert.Equal(1.4, loaded.Performance.ScaleFor(10));
            Assert.True(loaded.Performance.Buckets[0].Good);
            var assumption = Assert.Single(loaded.OddsAssumptions);
            Assert.Equal((2, CountedChoice.Yes), (assumption.Planned, assumption.Counted));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void InsightPicksTheMostUsefulPoint()
    {
        var plot = Plot();
        // A plot whose entries usually arrive late, 30h before the close: the late surge is the key point.
        var late = new Builder().Neighbourhood().Periods(plot, 40, LateRush, periods: 8).Now(plot, (34, 14), (30.2, 15)).Model(30);
        var outlook = Outlook(late, plot, 15, 30);
        if (outlook.Trend == BiddingTrend.LateSurgeExpected)
        {
            Assert.StartsWith("Similar properties historically receive", outlook.Insight, StringComparison.Ordinal);
        }

        // Closed: the final count.
        var closed = PlotOutlook.Build(late, plot, new CountReport(40, Left(-1), false), Current, Left(-2));
        Assert.Equal("Entries have closed, so this is the final count.", closed.Insight);

        // Unknown count with history.
        var unknown = Outlook(new Builder().Neighbourhood().Periods(plot, 40, Normal).Model(60), plot, null, 60);
        Assert.StartsWith("This period's entry count hasn't been seen", unknown.Insight, StringComparison.Ordinal);
    }
}
