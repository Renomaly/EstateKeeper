using EstateKeeper.Core.Evaluation;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Phase 6: housing supply and demand.</summary>
public class SupplyTests
{
    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Current = Clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(400));

    private static LotteryCycle Past(int cyclesAgo) => Clock.CycleAt(Current.EntryStartsAt.AddDays(-9 * cyclesAgo));

    private static DateTimeOffset Left(double hours) => Current.ResultsStartAt.AddHours(-hours);

    private sealed record Slot(ResidentialDistrict District, int Ward, int Plot, PlotSize Size, bool Personal, bool FreeCompany, long Price, double Appeal)
    {
        public PlotTraits Traits => new("Alpha", District, Ward, Plot, Size, Personal, FreeCompany, Price);

        public SupplyPlot Supply => new(District, Ward, Plot, Size, Personal, FreeCompany, Price);
    }

    private static SupplyCensus Census(LotteryCycle cycle, IEnumerable<SupplyPlot> open, double hoursIn = 1) => new()
    {
        World = "Alpha",
        DataCenter = "North",
        CycleStart = cycle.EntryStartsAt,
        ObservedAt = cycle.EntryStartsAt.AddHours(hoursIn),
        Plots = open.Select(p => p.Encode()).ToList(),
    };

    private static CycleOutcome Final(PlotTraits p, LotteryCycle cycle, int final) => new()
    {
        World = p.World, DataCenter = "North", District = p.District, Ward = p.Ward, Plot = p.Plot, Size = p.Size,
        Personal = p.Personal, FreeCompany = p.FreeCompany, Price = p.Price, CycleStart = cycle.EntryStartsAt,
        Status = OutcomeStatus.Confirmed, ConfirmedEntries = final,
    };

    private static LotteryObservation Seen(PlotTraits p, LotteryCycle cycle, double hoursLeft, int entries) => new()
    {
        World = p.World, DataCenter = "North", District = p.District, Ward = p.Ward, Plot = p.Plot, Size = p.Size,
        Personal = p.Personal, FreeCompany = p.FreeCompany, Price = p.Price, CycleStart = cycle.EntryStartsAt,
        Phase = ObservedPhase.Entry, ObservedAt = cycle.ResultsStartAt.AddHours(-hoursLeft), Entries = entries,
    };

    /// <summary>
    /// A simulated world: 40 plot slots, a different random subset open each period (supply swings from scarce to
    /// plentiful). With <paramref name="supplyMatters"/>, each size's private and Free Company bidders are shared
    /// across the open plots by appeal (demand shared, as in real lotteries); without it, each plot's count ignores
    /// what else is open. Counts are seen during the period and finals in the results period.
    /// </summary>
    private static (LotteryHistoryData Data, List<Slot> Slots) World(int periods, bool supplyMatters, int seed = 7)
    {
        var random = new Random(seed);
        var slots = Enumerable.Range(0, 40).Select(i => new Slot(
            i % 2 == 0 ? ResidentialDistrict.Mist : ResidentialDistrict.Goblet,
            1 + (i / 4),
            1 + (i % 30),
            (PlotSize)(i % 3),
            i % 5 != 0,
            i % 4 != 1,
            (i % 3 + 1) * 10_000_000L,
            Math.Exp((random.NextDouble() - 0.5) * 1.2))).ToList();
        var data = new LotteryHistoryData();
        for (var c = periods; c >= 1; c--)
        {
            var cycle = Past(c);
            var level = 0.15 + (0.75 * random.NextDouble());
            var open = slots.Where(_ => random.NextDouble() < level).ToList();
            if (open.Count == 0)
            {
                open.Add(slots[random.Next(slots.Count)]);
            }

            data.Supply.Add(Census(cycle, open.Select(s => s.Supply)));
            foreach (var s in open)
            {
                double mean;
                if (supplyMatters)
                {
                    // Bidders for this size in each pool the plot is open to, shared by appeal across the open plots in that pool.
                    double Share(Func<Slot, bool> pool) => s.Appeal / open.Where(o => o.Size == s.Size && pool(o)).Sum(o => o.Appeal);
                    var pools = new List<double>();
                    if (s.Personal) pools.Add(60 * Share(o => o.Personal));
                    if (s.FreeCompany) pools.Add(25 * Share(o => o.FreeCompany));
                    mean = pools.Sum() * (s.Size == PlotSize.Large ? 1.5 : 1);
                }
                else
                {
                    mean = 14 * s.Appeal * (s.Size == PlotSize.Large ? 1.5 : 1);
                }

                var final = (int)Math.Round(mean * Math.Exp((random.NextDouble() - 0.5) * 0.3));
                foreach (var (hours, share) in new[] { (100.0, 0.3), (60.0, 0.6), (24.0, 0.85), (5.0, 0.97) })
                {
                    data.Observations.Add(Seen(s.Traits, cycle, hours, (int)Math.Floor(final * share)));
                }

                data.Outcomes.Add(Final(s.Traits, cycle, final));
            }
        }

        return (data, slots);
    }

    private static PredictionSettings On => PredictionSettings.Default with { UseSupply = true };

    // ---- Supply weighting ----

    [Fact]
    public void ALoneLargePlotHasNoCompetitors()
    {
        var plot = new PlotTraits("Alpha", ResidentialDistrict.Mist, 1, 5, PlotSize.Large, true, false, 40_000_000);
        var model = new EntryProjection(new LotteryHistoryData(), Clock, Left(60)).Supply;
        Assert.Equal(1, model.Effective(plot, [new SupplyPlot(ResidentialDistrict.Mist, 1, 5, PlotSize.Large, true, false, 40_000_000)]));

        // Three comparable large private plots at the same price in the same district: four plots share the bidders.
        SupplyPlot Other(int n) => new(ResidentialDistrict.Mist, 2, n, PlotSize.Large, true, false, 40_000_000);
        Assert.Equal(4, model.Effective(plot, [Other(1), Other(2), Other(3)]), 6);
    }

    [Fact]
    public void BuyerPoolsAreSeparate()
    {
        var model = new EntryProjection(new LotteryHistoryData(), Clock, Left(60)).Supply;
        var personal = new PlotTraits("Alpha", ResidentialDistrict.Mist, 1, 5, PlotSize.Medium, true, false, 16_000_000);
        var fcOnly = new SupplyPlot(ResidentialDistrict.Mist, 2, 5, PlotSize.Medium, false, true, 16_000_000);
        var both = new SupplyPlot(ResidentialDistrict.Mist, 3, 5, PlotSize.Medium, true, true, 16_000_000);
        Assert.Equal(1, model.Effective(personal, [fcOnly]), 6);  // FC-only plots don't compete for private buyers
        Assert.Equal(2, model.Effective(personal, [both]), 6);

        // A plot open to both sits half in each pool.
        var open = personal with { FreeCompany = true };
        Assert.Equal(1.5, model.Effective(open, [fcOnly]), 6);
    }

    [Fact]
    public void PriceSizeAndDistrictReduceCompetition()
    {
        var model = new EntryProjection(new LotteryHistoryData(), Clock, Left(60)).Supply;
        var plot = new PlotTraits("Alpha", ResidentialDistrict.Mist, 1, 5, PlotSize.Medium, true, false, 16_000_000);
        var same = model.Effective(plot, [new(ResidentialDistrict.Mist, 2, 5, PlotSize.Medium, true, false, 16_000_000)]) - 1;
        var pricey = model.Effective(plot, [new(ResidentialDistrict.Mist, 2, 5, PlotSize.Medium, true, false, 64_000_000)]) - 1;
        var bigger = model.Effective(plot, [new(ResidentialDistrict.Mist, 2, 5, PlotSize.Large, true, false, 16_000_000)]) - 1;
        var small = model.Effective(plot, [new(ResidentialDistrict.Mist, 2, 5, PlotSize.Small, true, false, 16_000_000)]) - 1;
        var elsewhere = model.Effective(plot, [new(ResidentialDistrict.Goblet, 2, 5, PlotSize.Medium, true, false, 16_000_000)]) - 1;
        Assert.Equal(1, same, 6);
        Assert.True(pricey < 0.1, $"{pricey}");
        Assert.Equal(0.25, bigger, 6);
        Assert.Equal(0.25, small, 6);
        Assert.Equal(0.6, elsewhere, 6);
        var sizeTwoAway = new PlotTraits("Alpha", ResidentialDistrict.Mist, 1, 5, PlotSize.Small, true, false, 16_000_000);
        Assert.Equal(1, model.Effective(sizeTwoAway, [new(ResidentialDistrict.Mist, 2, 5, PlotSize.Large, true, false, 16_000_000)]), 6);
    }

    [Fact]
    public void DesirablePlotsDrawMoreOfTheSharedDemand()
    {
        var data = new LotteryHistoryData();
        var target = new PlotTraits("Alpha", ResidentialDistrict.Mist, 1, 5, PlotSize.Medium, true, false, 16_000_000);
        var hot = new PlotTraits("Alpha", ResidentialDistrict.Mist, 2, 6, PlotSize.Medium, true, false, 16_000_000);
        var dull = new PlotTraits("Alpha", ResidentialDistrict.Mist, 3, 7, PlotSize.Medium, true, false, 16_000_000);
        for (var c = 1; c <= 6; c++)
        {
            data.Outcomes.Add(Final(target, Past(c), 10));
            data.Outcomes.Add(Final(hot, Past(c), 60));
            data.Outcomes.Add(Final(dull, Past(c), 2));
        }

        var model = new EntryProjection(data, Clock, Left(60)).Supply;
        var withHot = model.Effective(target, [new(hot.District, hot.Ward, hot.Plot, hot.Size, true, false, 16_000_000)]) - 1;
        var withDull = model.Effective(target, [new(dull.District, dull.Ward, dull.Plot, dull.Size, true, false, 16_000_000)]) - 1;
        Assert.True(withHot > 2, $"{withHot}");
        Assert.True(withDull < 0.5, $"{withDull}");
    }

    // ---- Data reliability ----

    [Fact]
    public void NoFullDownloadThisPeriodMeansNoAssumptions()
    {
        var (data, slots) = World(10, supplyMatters: true);
        var model = new EntryProjection(data, Clock, Left(60), On).Supply;
        var picture = model.Picture(slots[0].Traits);
        Assert.False(picture.Known);
        Assert.Empty(model.Conditions(slots[0].Traits));
        var adjustment = model.Adjust(slots[0].Traits);
        Assert.False(adjustment.Applied);
        Assert.Contains("isn't fully known", adjustment.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void OldAndFutureDownloadsAreNotThisPeriodsSupply()
    {
        var (data, slots) = World(10, supplyMatters: true);
        // A census from after "now" isn't known yet.
        data.Supply.Add(Census(Current, [slots[0].Supply], hoursIn: 80));
        var model = new EntryProjection(data, Clock, Left(60), On).Supply;
        Assert.False(model.Picture(slots[0].Traits).Known);
        var later = new EntryProjection(data, Clock, Left(30), On).Supply;
        Assert.True(later.Picture(slots[0].Traits).Known);

        // And the backtester's knowledge cut-off drops it too.
        Assert.DoesNotContain(Backtester.KnownAt(data, Clock, Left(60)).Supply, c => c.CycleStart == Current.EntryStartsAt);
    }

    [Fact]
    public void FewPeriodsOfSupplyDataLearnNothing()
    {
        var (data, slots) = World(3, supplyMatters: true);
        var e = new EntryProjection(data, Clock, Left(60), On).Supply.Elasticity;
        Assert.False(e.Usable);
        Assert.Equal(0, e.Value);
        Assert.Contains("Not enough", e.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void LearnsASupplyEffectOnlyWhenThereIsOne()
    {
        var (shared, _) = World(14, supplyMatters: true);
        var learned = new EntryProjection(shared, Clock, Left(60), On).Supply.Elasticity;
        Assert.True(learned.Usable, learned.Note);
        Assert.InRange(learned.Value, 0.4, 1);

        var (independent, _) = World(14, supplyMatters: false);
        var none = new EntryProjection(independent, Clock, Left(60), On).Supply.Elasticity;
        Assert.True(!none.Usable || none.Value < 0.2, none.ToString());
    }

    [Fact]
    public void ScarceAndPlentifulPeriodsMoveTheEstimateWithinTheCap()
    {
        var (data, slots) = World(14, supplyMatters: true);
        var target = slots.First(s => s.Size == PlotSize.Large && s.Personal && !s.FreeCompany);

        // Only the target open: scarce.
        var scarce = Clone(data);
        scarce.Supply.Add(Census(Current, [target.Supply]));
        var alone = new EntryProjection(scarce, Clock, Left(60), On);
        var up = alone.Supply.Adjust(target.Traits);
        Assert.True(up.Applied, up.Reason);
        Assert.InRange(up.Factor, 1.01, 1.35 + 1e-9);
        Assert.Contains(SupplyCondition.ScarceCategory, alone.Supply.Conditions(target.Traits));

        // Every slot open: plentiful, and unusually high availability.
        var busy = Clone(data);
        busy.Supply.Add(Census(Current, slots.Select(s => s.Supply)));
        var crowded = new EntryProjection(busy, Clock, Left(60), On);
        var down = crowded.Supply.Adjust(target.Traits);
        Assert.True(down.Applied, down.Reason);
        Assert.InRange(down.Factor, (1 / 1.35) - 1e-9, 0.99);
        Assert.Contains(SupplyCondition.HighAvailability, crowded.Supply.Conditions(target.Traits));

        // The projections follow (same count, same time).
        var higher = alone.Project(3, EntryProjection.Progress(Current, Left(60)), target.Traits)!;
        var lower = crowded.Project(3, EntryProjection.Progress(Current, Left(60)), target.Traits)!;
        Assert.True(higher.Likely > lower.Likely, $"{higher} vs {lower}");
        Assert.True(higher.Supply!.Applied);
    }

    [Fact]
    public void AdjustmentsStayOffUntilBacktestingShowsTheyHelp()
    {
        var (data, slots) = World(14, supplyMatters: true);
        var target = slots.First(s => s.Size == PlotSize.Large && s.Personal && !s.FreeCompany);
        data.Supply.Add(Census(Current, [target.Supply]));
        var progress = EntryProjection.Progress(Current, Left(60));

        var off = new EntryProjection(data, Clock, Left(60));
        Assert.False(off.UsesSupply);
        Assert.Null(off.Project(3, progress, target.Traits)!.Supply);

        var notHelping = new PredictionPerformance(EntryProjection.ModelVersion, Left(70), 14, 100, []) { SupplyHelps = false };
        Assert.False(new EntryProjection(data, Clock, Left(60), performance: notHelping).UsesSupply);

        var helping = notHelping with { SupplyHelps = true };
        var on = new EntryProjection(data, Clock, Left(60), performance: helping);
        Assert.True(on.UsesSupply);
        Assert.True(on.Project(3, progress, target.Traits)!.Supply!.Applied);

        // The shared outlook explains the adjustment and the scarcity.
        var outlook = PlotOutlook.Build(on, target.Traits, new CountReport(3, Left(60.2), true), Current, Left(60));
        Assert.Contains(outlook.Notes, n => n.StartsWith("Fewer comparable plots than usual", StringComparison.Ordinal));
        Assert.Contains(outlook.Conditions, c => c.StartsWith("This is the only large plot open to private buyers", StringComparison.Ordinal));
        Assert.Equal(0, outlook.Supply!.Comparable);
        Assert.NotNull(outlook.Supply.UsualComparable);
    }

    // ---- Evaluation: with vs without ----

    [Fact]
    public void BacktestSwitchesSupplyOnOnlyWhenItHelps()
    {
        var (shared, _) = World(12, supplyMatters: true, seed: 11);
        var helps = PredictionPerformance.Measure(shared, Clock, Past(0).EntryStartsAt);
        Assert.True(helps.SupplyHelps, helps.SupplyNote);

        var (independent, _) = World(12, supplyMatters: false, seed: 11);
        var not = PredictionPerformance.Measure(independent, Clock, Past(0).EntryStartsAt);
        Assert.False(not.SupplyHelps, not.SupplyNote);

        // With no supply data at all, nothing changes and nothing is switched on.
        var blank = Clone(shared);
        blank.Supply.Clear();
        var none = PredictionPerformance.Measure(blank, Clock, Past(0).EntryStartsAt);
        Assert.False(none.SupplyHelps);
        Assert.Contains("changed no projections", none.SupplyNote, StringComparison.Ordinal);
    }

    // ---- Storage ----

    [Fact]
    public void CensusRecordsOnlyLotteryPlotsAndKeepsTheFullest()
    {
        LivePlot Plot(int n, bool lottery, LottoPhase phase) => new()
        {
            World = "Alpha", District = ResidentialDistrict.Mist, Ward = 1, Plot = n, Size = PlotSize.Small, Price = 3_000_000,
            IsLottery = lottery, AllowsPersonal = true, AllowsFreeCompany = n % 2 == 0, Phase = phase, Entries = 1,
        };

        var census = SupplyCensus.From("Alpha", "North", [Plot(1, true, LottoPhase.Entry), Plot(2, true, LottoPhase.Entry), Plot(3, false, LottoPhase.Entry)], Clock, Left(60))!;
        Assert.Equal(2, census.Plots.Count);
        Assert.Equal(Current.EntryStartsAt, census.CycleStart);
        var decoded = census.Open.Single(p => p.Plot == 2);
        Assert.Equal((PlotSize.Small, true, true, 3_000_000L), (decoded.Size!.Value, decoded.Personal, decoded.FreeCompany, decoded.Price));
        Assert.Null(SupplyCensus.From("Alpha", null, [Plot(3, false, LottoPhase.Entry)], Clock, Left(60)));
        Assert.Null(SupplyPlot.Decode("nonsense"));

        var history = new LotteryHistory(new LotteryHistoryData());
        Assert.True(history.RecordCensus(census));
        var smaller = SupplyCensus.From("Alpha", "North", [Plot(1, true, LottoPhase.Results)], Clock, Left(-10))!;
        Assert.False(history.RecordCensus(smaller)); // won plots dropping off in results don't shrink the period's supply
        Assert.Equal(2, Assert.Single(history.Data.Supply).Plots.Count);
    }

    private static LotteryHistoryData Clone(LotteryHistoryData data) =>
        System.Text.Json.JsonSerializer.Deserialize<LotteryHistoryData>(System.Text.Json.JsonSerializer.Serialize(data))!;
}
