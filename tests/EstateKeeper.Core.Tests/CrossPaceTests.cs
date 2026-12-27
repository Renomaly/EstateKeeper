using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;
using Xunit.Abstractions;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// Replanting in halves against replanting whole, over 4,000 pairs of plans with the same start and the same luck (specification, phase 5).
/// Each comparison writes the middle and the longest time, the seeds and soil, the average cost, and how often a plan ends after its last expected day.
/// </summary>
public class CrossPaceTests(ITestOutputHelper output)
{
    private const int Krakka = 49, Cabbage = 9, Mimett = 46, Apple = 17, Fig = 65, Kukuru = 36, Onion = 50, Pairs = 4_000;

    private static readonly DateTimeOffset Now = new(2027, 1, 2, 11, 0, 0, TimeSpan.FromHours(11));

    // About what they cost in December 2026.
    private static readonly Dictionary<uint, long> Prices = new()
    {
        [Crops.Find(Krakka)!.Seed] = 3_480,
        [Crops.Find(Cabbage)!.Seed] = 99,
        [Crops.Find(Apple)!.Seed] = 3_000,
        [Crops.Find(Fig)!.Seed] = 750,
        [Soils.ForCrossing[0].Item] = 1_190,
        [Soils.ForCrossing[1].Item] = 300,
        [Soils.Potting] = 200,
    };

    public static TheoryData<string> Gardens => ["Deluxe", "Oblong", "Round", "Deluxe Oblong", "Deluxe Deluxe Deluxe"];

    [Theory]
    [MemberData(nameof(Gardens))]
    public void HalvesTakeNoLongerThanWholePatchesAndCostNoMore(string garden)
    {
        var whole = Play(garden, Route(CrossPace.Whole, temporary: false));
        foreach (var pace in new[] { CrossPace.Halves, CrossPace.Each })
        {
            var halves = Play(garden, Route(pace, temporary: false));
            Compare($"{garden}, {pace}", whole, halves);
            Assert.True(halves.At(.5) <= whole.At(.5), "the middle plan takes longer");
            Assert.True(halves.At(.95) <= whole.At(.95) + 1, "19 of 20 plans take longer");
            Assert.True(halves.Gil <= whole.Gil * 1.01, "they cost more");
        }
    }

    // Seeds that only stand there for a cross save more with whole patches, so there halves may cost a little more. The planner weighs that.
    [Theory]
    [MemberData(nameof(Gardens))]
    public void WithTemporarySeedsHalvesStillTakeNoLonger(string garden)
    {
        var (whole, halves) = (Play(garden, Route(CrossPace.Whole, temporary: true)), Play(garden, Route(CrossPace.Each, temporary: true)));
        Compare($"{garden}, temporary seeds", whole, halves);
        Assert.True(halves.At(.5) <= whole.At(.5), "the middle plan takes longer");
        Assert.True(halves.At(.95) <= whole.At(.95), "19 of 20 plans take longer");
        Assert.True(halves.Gil <= whole.Gil * 1.06, "they cost much more");
    }

    // Onions take ten days, so the ones that are there can grow while the last crosses do. Only in beds that nothing else needs.
    [Theory]
    [MemberData(nameof(Gardens))]
    public void TheFirstOnionsInSpareBedsNeverMoveTheEnd(string garden)
    {
        foreach (var temporary in new[] { false, true })
        {
            var (without, with) = (Play(garden, Route(CrossPace.Each, temporary), spare: false), Play(garden, Route(CrossPace.Each, temporary)));
            Compare($"{garden}, onions in spare beds{(temporary ? ", temporary seeds" : string.Empty)}", without, with, ("before", "now"));
            Assert.True(with.At(.5) <= without.At(.5), "the middle plan takes longer");
            Assert.True(with.At(.95) <= without.At(.95), "19 of 20 plans take longer");
            Assert.True(with.Mean <= without.Mean + .05, "they take longer on average");
            Assert.InRange(with.Gil, without.Gil * .99, without.Gil * 1.01);
        }
    }

    // The player's own crops stand in every other bed when the plan begins. Those it crosses can be partners at once, or it waits for their
    // harvest, whichever the planner expects to be sooner. Sometimes that's waiting: all beds begin together then. The planner goes by 400
    // tries, so where the two are as good as equal it can miss the sooner one by a few hours.
    [Theory]
    [InlineData("Deluxe", Fig)]
    [InlineData("Deluxe", Apple)]
    [InlineData("Deluxe", Cabbage)]
    [InlineData("Oblong", Fig)]
    [InlineData("Oblong", Apple)]
    [InlineData("Oblong", Cabbage)]
    [InlineData("Round", Fig)]
    [InlineData("Round", Cabbage)]
    [InlineData("Deluxe Oblong", Fig)]
    [InlineData("Deluxe Oblong", Cabbage)]
    public void CropsThatGrowAlreadyArePartnersWhenThatIsSooner(string garden, int crop)
    {
        foreach (var hours in new[] { 6, 72 })
        {
            var (waits, beside) = (Play(garden, Route(CrossPace.Each, temporary: false, adopts: false), stands: (crop, hours)), Play(garden, Route(CrossPace.Each, temporary: false), stands: (crop, hours)));
            Compare($"{garden}, {NameOf(crop)} for {hours} hours, {(beside.Expected < waits.Expected ? "picks beside them" : "waits for them")}", waits, beside, ("waiting", "beside"));
            var picked = beside.Expected < waits.Expected ? beside : waits;
            Assert.True(picked.Mean <= waits.Mean + .25, "they take longer on average");
            Assert.True(picked.At(.5) <= waits.At(.5) + .5, "the middle plan takes longer");
            Assert.True(picked.At(.95) <= waits.At(.95) + 1, "19 of 20 plans take longer");
            Assert.True(picked.Gil <= waits.Gil * 1.03, "they cost more");
        }
    }

    private static string NameOf(int crop) => crop switch { Fig => "Old World Figs", Apple => "Mirror Apples", _ => "Midland Cabbages" };

    // Krakka Root with Midland Cabbage, Mirror Apple with Old World Fig, and what they give with each other.
    private static CrossStrategy Route(CrossPace pace, bool temporary, bool adopts = true)
    {
        var strategy = CrossStrategy.Of(new Dictionary<int, CrossPair>
        {
            [Mimett] = CrossTable.Known.Of(Krakka, Cabbage)!,
            [Kukuru] = CrossTable.Known.Of(Apple, Fig)!,
            [Onion] = CrossTable.Known.Of(Mimett, Kukuru)!,
        });
        foreach (var rule in strategy.Crosses.Values)
        {
            (rule.Pace, rule.Temporary) = (pace, temporary);
        }

        strategy.Adopts = adopts;
        return strategy;
    }

    private static Played Play(string garden, CrossStrategy strategy, bool spare = true, (int Crop, int Hours)? stands = null)
    {
        CrossPatch[] patches = [.. garden.Split(' ').Select(k => new CrossPatch(new Estate { Nickname = k }, Enum.Parse<PlanterKind>(k)))];
        if (stands is { } there)
        {
            var from = Now.AddHours(-there.Hours);
            var ready = from + Crops.Find(there.Crop)!.Grows;
            patches[0] = patches[0] with { FreeAt = ready, Standing = [new(there.Crop, Soils.Best.Item, BedSet.Of(Enumerable.Range(1, patches[0].Beds).Where(b => b % 2 == 1)), from, ready)] };
        }

        CrossOutlook outlook = new(new(Onion, 10, Crops: true), strategy, patches, CrossOutlook.Even) { SpareBeds = spare };
        CrossStand stand = new(Now, c => strategy.Crosses.ContainsKey(c) ? 0 : 9_999, []);
        var dates = outlook.Dates(stand)!;
        return new([.. ParallelEnumerable.Range(1, Pairs).AsOrdered().Select(n => outlook.Try(stand, n)!)], (dates.Late - Now).TotalDays, dates.Days);
    }

    private void Compare(string what, Played one, Played other, (string One, string Other)? names = null)
    {
        var (first, second) = names ?? ("whole", "halves");
        output.WriteLine(what);
        output.WriteLine($"  {first}: {one}");
        output.WriteLine($"  {second}: {other}");
        output.WriteLine($"  {one.Plans.Zip(other.Plans).Count(p => p.Second.Days > p.First.Days) * 100.0 / Pairs:0}% of the plans end later in the second");
    }

    private sealed record Played(CrossGo[] Plans, double Last, double Expected)
    {
        private readonly double[] days = [.. Plans.Select(p => p.Days).Order()];

        public double Gil { get; } = Plans.Average(p => p.Takes.Seeds.Sum(s => s.Value * (double)Prices.GetValueOrDefault(Crops.Find(s.Key)!.Seed)) + p.Takes.Soils.Sum(s => s.Value * (double)Prices[s.Key]));

        public double Mean => days.Average();

        // The seeds that are bought: what a cross gave costs nothing.
        private double Seeds => Plans.Average(p => p.Takes.Seeds.Where(s => Prices.ContainsKey(Crops.Find(s.Key)!.Seed)).Sum(s => s.Value));

        private double Soil => Plans.Average(p => p.Takes.Soils.Sum(s => s.Value));

        public double At(double part) => days[(int)(part * (days.Length - 1))];

        public override string ToString() =>
            FormattableString.Invariant($"middle {At(.5):0.0} days, 19 of 20 {At(.95):0.0}, longest {days[^1]:0.0}; {Seeds:0.0} seeds, {Soil:0.0} soil, {Gil:N0} gil; {days.Count(d => d > Last) * 100.0 / days.Length:0}% after the last expected day");
    }
}
