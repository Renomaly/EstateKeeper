using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// What the player reads and chooses about crosses in beds outside the plans (mock-ups 53 to 55, approved 2026-12-26): the empty beds
/// beside a crop, a crop that's ready before its partner, and what's to be planted today.
/// </summary>
public class CrossCareTests
{
    private const int Fig = 65, SunLemon = 14, Kukuru = 36, Glazenut = 42;

    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);
    private static readonly CrossTable Table = CrossTable.Known;
    private static readonly TendChoices All = new(Water: true, Harvest: true, Plant: true, Fertilize: false);
    private static readonly CropNames Names = new(NameOf, c => $"{NameOf(c)}s", c => $"{NameOf(c)} Seeds");

    private static string NameOf(Crop crop) => crop.Id switch { Fig => "Fig", SunLemon => "Lemon", Kukuru => "Bean", _ => $"Crop {crop.Id}" };

    private static GardenPage Page(Garden garden, DateTimeOffset? now = null) => new(garden, now ?? Now, TimeZoneInfo.Utc, NameOf);

    private static Garden Patch(PlanterKind kind, params (int Bed, int Crop, bool Ripe)[] crops)
    {
        var garden = new Garden();
        var patch = garden.Planter(kind, 1);
        patch.Beds.ForEach(b => b.Clear(Now.AddDays(-9)));
        foreach (var (bed, crop, ripe) in crops)
        {
            var grown = Crops.Find(crop)!;
            patch.Plant(bed, grown, Soils.Best.Item, ripe ? Now - grown.Grows - TimeSpan.FromHours(2) : Now.AddHours(-2));
            patch.Beds[bed - 1].Water(Now.AddHours(-2));
        }

        return garden;
    }

    private static Bed BedOf(Garden garden, int number) => garden.Planters[0].Beds[number - 1];

    private static Garden FigsWithEmptyBeds() => Patch(PlanterKind.Deluxe, (1, Fig, false), (3, Fig, false), (5, Fig, false), (7, Fig, false));

    private static CrossChosen Lemons(Garden garden, bool again)
    {
        var free = garden.Planters[0].Beds.Where(b => b.Look == BedLook.Empty).Select(b => (garden.Planters[0], b)).ToList();
        var beans = CrossIdeas.Of(free, Table, CrossOutlook.Even, _ => new()).Single(r => r.Gives.Id == Kukuru);
        return new(beans.Seeds.Single(s => s.Crop.Id == SunLemon), beans.Gives, Soils.Best.Item, again);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AChosenCrossIsPlantedInTheEmptyBedsAndGoesOnWhenAsked(bool again)
    {
        var garden = FigsWithEmptyBeds();
        var chosen = Lemons(garden, again);
        Assert.Equal([1, 3, 5, 7], chosen.Partners.Select(p => p.Bed.Number).Order());
        chosen.Choose();
        foreach (var bed in new[] { 2, 4, 6, 8 })
        {
            Assert.Equal((SunLemon, Soils.Best.Item, Kukuru, !again), (BedOf(garden, bed).Then, BedOf(garden, bed).ThenSoil, BedOf(garden, bed).ThenGives, BedOf(garden, bed).ThenOnce));
        }

        // The crops beside them are planted again as well, or stay as they were.
        Assert.All(new[] { 1, 3, 5, 7 }, bed => Assert.Equal(again ? (Fig, Kukuru) : (null, 0), (BedOf(garden, bed).Then, BedOf(garden, bed).ThenGives)));

        // The player's own list says so.
        var steps = TendPlan.For(garden, false, All, 0, Now, held: _ => 99);
        var job = Assert.Single(OwnPlanting.Of(Page(garden), _ => true, steps, _ => 99, NameOf, i => $"{i}"));
        Assert.Equal(("Plant beds 2, 4, 6 and 8", $"Lemon, {Soils.Best.Item}", "now", SunLemon), (job.Title, job.About, job.When.Words, job.Plants!.Id));
        Assert.Equal("Today", OwnPlanting.With(Page(garden), [job])[0].Name);

        // Without the seeds it says what's missing, and a plan's patch says nothing here.
        steps = TendPlan.For(garden, false, All, 0, Now, held: _ => 0);
        Assert.Equal("needs supplies", Assert.Single(OwnPlanting.Of(Page(garden), _ => true, steps, _ => 0, NameOf, i => $"{i}")).When.Words);
        Assert.Empty(OwnPlanting.Of(Page(garden), _ => false, steps, _ => 0, NameOf, i => $"{i}"));
    }

    [Fact]
    public void ItSaysWhatHappensOnWhichDay()
    {
        var garden = FigsWithEmptyBeds();
        var (lemon, fig) = (Crops.Find(SunLemon)!, Crops.Find(Fig)!);
        var days = Lemons(garden, again: true).Days(Page(garden), Names, CrossOutlook.Even);
        Assert.Equal(3, days.Count);
        Assert.Equal(new CrossDay("Today", "Plant 4 Lemons", "Each cross is decided on planting."), days[0]);
        var clock = new GardenClock(Now, TimeZoneInfo.Utc);
        var lemons = days.Single(d => d.What.StartsWith("Lemons are ready", StringComparison.Ordinal));
        var figs = days.Single(d => d.What.StartsWith("Figs are ready", StringComparison.Ordinal));
        Assert.Equal(clock.ShortDate(Now + lemon.Grows), lemons.When);
        Assert.Equal(clock.ShortDate(Now.AddHours(-2) + fig.Grows), figs.When);
        Assert.Contains("Bean Seeds", lemons.More, StringComparison.Ordinal);
        Assert.Equal("Harvest and plant them again, for 4 more crosses.", figs.More);

        // Whichever is ready first says so, and without going on the crops are only harvested.
        Assert.Equal(figs == days[1], figs.What.EndsWith(" first", StringComparison.Ordinal));
        Assert.Equal("Harvest them. The crosses aren't lost.", Lemons(garden, again: false).Days(Page(garden), Names, CrossOutlook.Even).Single(d => d.What.StartsWith("Figs", StringComparison.Ordinal)).More);

        // Ripe crops can be harvested once the seeds are in.
        garden = Patch(PlanterKind.Deluxe, (1, Fig, true), (3, Fig, true), (5, Fig, true), (7, Fig, true));
        days = Lemons(garden, again: true).Days(Page(garden), Names, CrossOutlook.Even);
        Assert.Equal(["Today", "Then"], days.Take(2).Select(d => d.When));
        Assert.Equal(("Harvest the Figs", "Plant them again, for 4 more crosses."), (days[1].What, days[1].More));
    }

    [Fact]
    public void OnlyWhatIsMissingIsBought()
    {
        var (lemon, soil) = (Crops.Find(SunLemon)!, Soils.Best.Item);
        var offers = new Dictionary<uint, SeedOffer> { [lemon.Seed] = new() { Price = 100 }, [soil] = new() { Price = 1_000, Owned = 3 } };
        Assert.Equal((4, 1, 1_400L), CrossChosen.ToBuy(4, lemon, soil, i => offers[i]));
        offers[lemon.Seed] = new() { Owned = 4 };
        Assert.Equal((0, 1, 1_000L), CrossChosen.ToBuy(4, lemon, soil, i => offers[i]));
        offers[soil] = new();
        Assert.Equal((0, 4, null), CrossChosen.ToBuy(4, lemon, soil, i => offers[i]));
        offers[soil] = new() { Owned = 9 };
        Assert.Equal((0, 0, 0L), CrossChosen.ToBuy(4, lemon, soil, i => offers[i]));
    }

    // Figs that are ready beside lemons that still grow.
    private static Garden Early() => Patch(PlanterKind.Deluxe, [.. Enumerable.Range(1, 8).Select(n => (n, n % 2 == 1 ? Fig : SunLemon, n % 2 == 1))]);

    [Fact]
    public void ACropThatIsReadyBeforeItsPartnerHasThreeWays()
    {
        var garden = Early();
        var early = Assert.Single(EarlyCrop.Of(Page(garden), Table, _ => true));
        Assert.Equal((Fig, SunLemon, Kukuru), (early.Crop.Id, early.Partner.Id, early.Gives));
        Assert.Equal([1, 3, 5, 7], early.Beds.Select(b => b.Bed.Number));
        Assert.Equal([2, 4, 6, 8], early.Beside.Select(b => b.Bed.Number));
        Assert.Empty(EarlyCrop.Of(Page(garden), Table, _ => false));

        // Nothing is chosen for them, so they're only harvested.
        Assert.Equal(EarlyWay.Harvest, early.WayIn(garden));

        early.Choose(EarlyWay.Replant);
        Assert.Equal(EarlyWay.Replant, early.WayIn(garden));
        var steps = TendPlan.For(garden, false, All, 0, Now, held: _ => 99);
        Assert.Equal(["Harvest 1", "Harvest 3", "Harvest 5", "Harvest 7", "Plant 1", "Plant 3", "Plant 5", "Plant 7"], steps.Where(s => s.Job != TendJob.Water).Select(s => $"{s.Job} {s.Bed.Number}"));

        early.Choose(EarlyWay.Keep);
        Assert.Equal(EarlyWay.Keep, early.WayIn(garden));
        Assert.DoesNotContain(TendPlan.For(garden, false, All, 0, Now, held: _ => 99), s => s.Job != TendJob.Water);
        Assert.All(early.Beside, b => Assert.Equal((SunLemon, Kukuru), (b.Bed.Then, b.Bed.ThenGives)));

        // Kept crops are still offered, so the player can change their mind.
        early = Assert.Single(EarlyCrop.Of(Page(garden), Table, _ => true));
        early.Choose(EarlyWay.Harvest);
        Assert.Equal(EarlyWay.Harvest, early.WayIn(garden));
        Assert.Equal(4, TendPlan.For(garden, false, All, 0, Now, held: _ => 99).Count(s => s.Job != TendJob.Water));

        // Something else in their beds is none of the three.
        early.Beds[0].Bed.Choose(Glazenut);
        Assert.Equal(EarlyWay.Other, early.WayIn(garden));
    }

    [Fact]
    public void ACropOfSomeoneElseIsNotOffered()
    {
        var garden = Early();
        garden.Planters[0].Beds.ForEach(b => b.ByOthers = b.Number % 2 == 1);
        Assert.Empty(EarlyCrop.Of(Page(garden), Table, _ => true));
    }

    /// <summary>
    /// A quick crop is planted again and again beside a slow one, and each time beside a partner that lives. Whoever is ready first
    /// waits for nobody, and nobody's partner is harvested away.
    /// </summary>
    [Theory]
    [InlineData(PlanterKind.Round)]
    [InlineData(PlanterKind.Oblong)]
    [InlineData(PlanterKind.Deluxe)]
    public void QuickCropsArePlantedAgainBesideASlowOneWithoutALostCross(PlanterKind kind)
    {
        // Every pair of a crop that takes a day with one that takes at least five.
        var pairs = (from quick in Crops.All
                     where !quick.PotOnly && quick.Grows <= TimeSpan.FromDays(1)
                     from slow in Crops.All
                     where !slow.PotOnly && slow.Grows >= TimeSpan.FromDays(5)
                     let pair = Table.Of(quick.Id, slow.Id)
                     where pair is not null
                     select (quick, slow, Gives: pair.Gives[0])).ToList();
        Assert.NotEmpty(pairs);
        foreach (var (quick, slow, gives) in pairs)
        {
            var garden = new Garden();
            var patch = garden.Planter(kind, 1);
            patch.Beds.ForEach(b => b.Clear(Now));
            foreach (var bed in patch.Beds)
            {
                bed.Choose(bed.Number % 2 == 1 ? slow.Id : quick.Id, Soils.Best.Item, gives);
            }

            var (crosses, planted) = (0, new Dictionary<int, int>());
            for (var day = 0; day <= 24; day++)
            {
                var now = Now.AddDays(day).AddMinutes(64 * day);
                patch.Beds.ForEach(b => b.See(BedReading.Of(b, now).State is BedState.Ready ? BedLook.Ready : b.Look, Crops.Find(b.Crop), now));
                foreach (var step in TendPlan.For(garden, false, All, 0, now, held: _ => 99))
                {
                    switch (step.Job)
                    {
                        case TendJob.Water:
                            step.Bed.Water(now);
                            break;
                        case TendJob.Harvest:
                            step.Bed.Clear(now);
                            break;
                        case TendJob.Plant:
                            crosses += CrossBeside.Of(patch, step.Bed, step.Crop!.Id, Table) is null ? 0 : 1;
                            planted[step.Crop!.Id] = planted.GetValueOrDefault(step.Crop.Id) + 1;
                            patch.Plant(step.Bed.Number, step.Crop, step.Soil, now);
                            break;
                    }
                }

                Assert.All(patch.Beds, b => Assert.NotEqual(BedLook.Empty, b.Look));
            }

            // Only the first crops of an empty patch have nobody beside them.
            var firsts = patch.Beds.Count / 2;
            Assert.True(planted[quick.Id] >= 20 * firsts, $"{quick.Id} beside {slow.Id}: {planted[quick.Id]}");
            Assert.True(planted.Values.Sum() - crosses <= firsts, $"{quick.Id} beside {slow.Id}: {planted.Values.Sum() - crosses} without a partner");
        }
    }
}
