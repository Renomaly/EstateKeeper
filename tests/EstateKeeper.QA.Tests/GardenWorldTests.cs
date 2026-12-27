namespace EstateKeeper.QA.Tests;

/// <summary>The pretend world's own rules, against cases worked out by hand from what FFXIV Gardening publishes.</summary>
public class GardenWorldTests
{
    private const uint Krakka = 8182, Mimett = 8171, Kukuru = 7750, Fig = 13765, MirrorApple = 7731, SunLemon = 7728, Onion = 8183, Gysahl = 8572, Apricot = 7751, Cabbage = 7723;
    private const string You = "the player";

    private DateTimeOffset now = new(2027, 1, 4, 8, 0, 0, TimeSpan.Zero);

    private GardenWorld World(params WorldPatchKind[] patches)
    {
        var world = new GardenWorld(() => now, [new WorldHome("Home", patches)], 1_000_000) { Luck = GardenLuck.Rolled(1) };
        foreach (var crop in GardenRules.Crops)
        {
            world.Give(crop.Seed, 99);
        }

        world.Give(GardenRules.PottingSoil, 99);
        world.Give(GardenRules.BestSoil, 99);

        // A seed of every crop takes more room than any bags have.
        world.Room = 50;
        return world;
    }

    private static WorldBed Bed(GardenWorld world, int number, int patch = 1) => world.Homes[0].Patches[patch - 1].Beds[number - 1];

    // The game looks after its crops every 63 minutes, so whatever is due shows by then at the latest.
    [Fact]
    public void A_krakka_root_is_ripe_after_three_days_with_water_on_each()
    {
        var world = World(WorldPatchKind.Round);
        var bed = Bed(world, 1);
        Assert.Equal(WorldReply.Done, world.Plant(You, bed, Krakka, GardenRules.PottingSoil));
        for (var day = 0; day < 3; day++)
        {
            now = now.AddHours(23);
            Assert.Equal(WorldLook.Well, world.LookAt(bed));
            Assert.Equal(WorldReply.Done, world.Water(You, bed));
        }

        now = now.AddHours(2.9);
        Assert.Equal(WorldLook.Well, world.LookAt(bed));
        Assert.Equal(WorldReply.Refused, world.Harvest(You, bed).Reply);
        now = now.AddHours(0.1).AddMinutes(63);
        Assert.Equal(WorldLook.Ripe, world.LookAt(bed));

        // It stays ripe for as long as nobody comes, and gives its crops and none of its own seeds.
        now = now.AddDays(40);
        Assert.Equal((WorldReply.Done, 9, 0u), world.Harvest(You, bed));
        Assert.Equal(WorldLook.Empty, world.LookAt(bed));
        Assert.Equal((9, 98), (world.Held(8165), world.Held(Krakka)));
    }

    [Theory]
    [InlineData(Krakka, 24)]
    [InlineData(Kukuru, 36)]
    [InlineData(Mimett, 48)]
    public void Without_water_a_crop_wilts_and_withers_a_day_later(uint seed, int hours)
    {
        var world = World(WorldPatchKind.Round);
        var bed = Bed(world, 1);
        world.Plant(You, bed, seed, GardenRules.PottingSoil);
        now = now.AddHours(hours - 0.1);
        Assert.Equal(WorldLook.Well, world.LookAt(bed));
        now = now.AddHours(0.1).AddMinutes(63);
        Assert.Equal(WorldLook.Wilting, world.LookAt(bed));
        now = now.AddHours(24).AddMinutes(-64);
        Assert.Equal(WorldLook.Wilting, world.LookAt(bed));
        now = now.AddMinutes(64 + 63);
        Assert.Equal(WorldLook.Withered, world.LookAt(bed));
        Assert.Equal(WorldReply.Refused, world.Water(You, bed));
        Assert.Contains(world.Books.Judge(world, You), w => w.StartsWith("a crop withered", StringComparison.Ordinal));
    }

    [Fact]
    public void A_wilting_crop_goes_on_growing_and_does_well_again_with_water()
    {
        var world = World(WorldPatchKind.Round);
        var bed = Bed(world, 1);
        world.Plant(You, bed, Krakka, GardenRules.PottingSoil);
        now = now.AddHours(40);
        Assert.Equal(WorldLook.Wilting, world.LookAt(bed));
        world.Water(You, bed);
        Assert.Equal(WorldLook.Well, world.LookAt(bed));

        // Watered at hour 40, it wilts at 64 and would wither at 88. It's ripe at 72 all the same.
        now = now.AddHours(25);
        Assert.Equal(WorldLook.Wilting, world.LookAt(bed));
        now = now.AddHours(60);
        Assert.Equal(WorldLook.Ripe, world.LookAt(bed));
    }

    [Fact]
    public void A_fertilizer_takes_a_hundredth_of_the_time_left_and_only_once_an_hour()
    {
        var world = World(WorldPatchKind.Round);
        world.Give(GardenRules.FishMeal, 5);
        var bed = Bed(world, 1);
        world.Plant(You, bed, Onion, GardenRules.PottingSoil);
        Assert.Equal(WorldReply.Done, world.Fertilize(You, bed));
        Assert.Equal(WorldReply.Refused, world.Fertilize(You, bed));
        now = now.AddHours(1);

        // 240 hours less 2.4, and after an hour less a hundredth of the 236.6 that are left then.
        Assert.Equal(WorldReply.Done, world.Fertilize(You, bed));
        Assert.Equal(3, world.Held(GardenRules.FishMeal));
        Assert.Equal(240 - 2.4 - 2.366, (bed.Plant!.RipeAt - bed.Plant.PlantedAt).TotalHours, 0.001);
    }

    [Fact]
    public void Of_ten_thousand_mirror_apples_beside_figs_eighty_nine_in_a_hundred_cross()
    {
        var luck = GardenLuck.Rolled(7);
        var gives = GardenRules.Cross(MirrorApple, Fig)!;
        var crossed = Enumerable.Range(0, 10_000).Count(_ => luck.Decide("pair", GardenRules.TakeIn100(GardenRules.BestSoil), gives) == Kukuru);
        Assert.InRange(crossed, 8_800, 9_000);

        // Half of them each, when there are two.
        var both = GardenRules.Cross(Mimett, Kukuru)!;
        var given = Enumerable.Range(0, 10_000).Select(_ => luck.Decide("pair", 89, both)).ToList();
        Assert.InRange(given.Count(g => g == Onion), 4_250, 4_650);
        Assert.InRange(given.Count(g => g == Apricot), 4_250, 4_650);
        Assert.Equal(0, GardenRules.TakeIn100(GardenRules.PottingSoil));
    }

    [Fact]
    public void Average_luck_gives_what_the_odds_say_to_the_nearest_whole_seed()
    {
        var luck = GardenLuck.Average();
        var both = GardenRules.Cross(Mimett, Kukuru)!;
        var given = Enumerable.Range(0, 100).Select(_ => luck.Decide("pair", 89, both)).ToList();
        Assert.InRange(given.Count(g => g == Onion), 44, 45);
        Assert.InRange(given.Count(g => g == 0), 10, 12);

        // Luck that never gives a seed gives the other one, and none has none of either.
        Assert.DoesNotContain(Onion, Enumerable.Range(0, 100).Select(_ => GardenLuck.Without(Onion, 3).Decide("pair", 89, both)));
        Assert.All(Enumerable.Range(0, 100), _ => Assert.Equal(0u, GardenLuck.None().Decide("pair", 89, both)));
        var same = Enumerable.Range(0, 2).Select(_ => GardenLuck.Rolled(5)).Select(l => string.Join(",", Enumerable.Range(0, 50).Select(_ => l.Decide("pair", 89, both)))).ToList();
        Assert.Equal(same[0], same[1]);
    }

    // The beds of a deluxe patch: 1 2 3 above, 8 and 4 at the sides, 7 6 5 below.
    [Fact]
    public void The_neighbour_below_decides_before_the_one_above()
    {
        var world = World(WorldPatchKind.Deluxe);
        world.Plant(You, Bed(world, 1), Kukuru, GardenRules.PottingSoil);
        world.Plant(You, Bed(world, 7), Krakka, GardenRules.PottingSoil);
        world.Luck = Sure();
        world.Plant(You, Bed(world, 8), Mimett, GardenRules.BestSoil);
        Assert.Equal(Gysahl, Bed(world, 8).Plant!.Crossed);
    }

    [Fact]
    public void A_neighbour_that_gives_nothing_is_passed_over()
    {
        var world = World(WorldPatchKind.Deluxe);
        world.Plant(You, Bed(world, 1), MirrorApple, GardenRules.PottingSoil);
        world.Plant(You, Bed(world, 7), Kukuru, GardenRules.PottingSoil);
        world.Luck = Sure();
        world.Plant(You, Bed(world, 8), Fig, GardenRules.BestSoil);

        // Figs and Kukuru Beans never cross, so the apple above counts.
        Assert.Contains("beside Mirror Apple", world.Books.Lines[^1].Note, StringComparison.Ordinal);
        Assert.Equal(Kukuru, Bed(world, 8).Plant!.Crossed);
    }

    [Fact]
    public void A_ripe_neighbour_still_crosses_and_a_withered_one_does_not()
    {
        var world = World(WorldPatchKind.Round, WorldPatchKind.Round);
        world.Luck = Sure();
        world.Grow(Bed(world, 1), SunLemon, 130, You);
        Assert.Equal(WorldLook.Ripe, world.LookAt(Bed(world, 1)));
        world.Plant(You, Bed(world, 2), Fig, GardenRules.BestSoil);
        Assert.Equal(Kukuru, Bed(world, 2).Plant!.Crossed);

        world.Plant(You, Bed(world, 1, patch: 2), SunLemon, GardenRules.PottingSoil);
        now = now.AddHours(48 + 24 + 2);
        Assert.Equal(WorldLook.Withered, world.LookAt(Bed(world, 1, patch: 2)));
        world.Plant(You, Bed(world, 2, patch: 2), Fig, GardenRules.BestSoil);
        Assert.Equal(0u, Bed(world, 2, patch: 2).Plant!.Crossed);
    }

    [Fact]
    public void A_crossed_plant_gives_its_crops_and_one_seed()
    {
        var world = World(WorldPatchKind.Round);
        world.Luck = Sure();
        world.Plant(You, Bed(world, 1), SunLemon, GardenRules.PottingSoil);
        world.Plant(You, Bed(world, 2), Fig, GardenRules.BestSoil);
        Assert.Equal(0u, Bed(world, 1).Plant!.Crossed);
        now = now.AddHours(60);
        world.Water(You, Bed(world, 1));
        world.Water(You, Bed(world, 2));
        now = now.AddHours(62);
        Assert.Equal((WorldReply.Done, 3, Kukuru), world.Harvest(You, Bed(world, 2)));
        Assert.Equal((WorldReply.Done, 12, 0u), world.Harvest(You, Bed(world, 1)));
        Assert.Equal(99 + 1, world.Held(Kukuru));
        Assert.Empty(world.Books.Judge(world, You));
    }

    [Theory]
    [InlineData(WorldPatchKind.Round, 4, 4)]
    [InlineData(WorldPatchKind.Oblong, 6, 7)]
    [InlineData(WorldPatchKind.Deluxe, 8, 8)]
    public void Patches_have_the_beds_and_the_neighbours_of_the_games(WorldPatchKind kind, int beds, int pairs)
    {
        Assert.Equal(beds, GardenRules.Beds(kind));
        var touching = Enumerable.Range(1, beds).SelectMany(b => GardenRules.Beside(kind, b).Select(n => (Bed: b, Next: n))).ToHashSet();
        Assert.Equal(2 * pairs, touching.Count);
        Assert.All(touching, t => Assert.Contains((t.Next, t.Bed), touching));
    }

    [Fact]
    public void The_clock_can_go_straight_to_the_next_change()
    {
        var world = World(WorldPatchKind.Round);
        Assert.Null(world.NextChange);
        var bed = Bed(world, 1);
        world.Plant(You, bed, Krakka, GardenRules.PottingSoil);
        List<WorldLook> looks = [];
        while (world.NextChange is { } next)
        {
            Assert.InRange((next - now).TotalHours, 0.001, 25.1);
            now = next;
            looks.Add(world.LookAt(bed));
        }

        Assert.Equal([WorldLook.Wilting, WorldLook.Withered], looks);
    }

    [Fact]
    public void Full_bags_and_empty_purses_refuse()
    {
        var world = new GardenWorld(() => now, [new WorldHome("Home", WorldPatchKind.Round)], 100) { Room = 0 };
        world.Shops[Krakka] = new WorldOffer(60);
        Assert.Equal(WorldReply.BagsFull, world.Buy(You, Krakka, 1, 60));
        world.Room = 1;
        Assert.Equal(WorldReply.Refused, world.Buy(You, Cabbage, 1, 60));
        Assert.Equal(WorldReply.Done, world.Buy(You, Krakka, 1, 60));
        Assert.Equal(WorldReply.Refused, world.Buy(You, Krakka, 1, 60));
        Assert.Equal((40L, 60L, 1), (world.Gil, world.Books.Spent, world.Held(Krakka)));
    }

    [Fact]
    public void Only_what_was_bought_and_is_left_over_counts_as_a_waste()
    {
        // Two seeds bought and one planted: one too many. Seeds that come out of a harvest afterwards are no waste.
        var world = new GardenWorld(() => now, [new WorldHome("Home", WorldPatchKind.Round, WorldPatchKind.Round)], 1_000) { Luck = Sure() };
        world.Shops[Kukuru] = new WorldOffer(60);
        foreach (var item in new[] { SunLemon, Fig, GardenRules.PottingSoil, GardenRules.BestSoil })
        {
            world.Give(item, 4);
        }

        Assert.Equal(WorldReply.Done, world.Buy(You, Kukuru, 2, 120));
        world.Plant(You, Bed(world, 1, patch: 2), Kukuru, GardenRules.PottingSoil);
        Assert.Contains($"1 {GardenBooks.Name(Kukuru)} were bought and never used", world.Books.Judge(world, You, new WorldTerms(Kukuru, 0)));

        world.Plant(You, Bed(world, 1), SunLemon, GardenRules.PottingSoil);
        world.Plant(You, Bed(world, 2), Fig, GardenRules.BestSoil);
        now = now.AddHours(48);
        Assert.All(new[] { Bed(world, 1), Bed(world, 2), Bed(world, 1, patch: 2) }, bed => Assert.Equal(WorldReply.Done, world.Water(You, bed)));
        now = now.AddHours(48);
        Assert.All(new[] { Bed(world, 1), Bed(world, 2), Bed(world, 1, patch: 2) }, bed => Assert.Equal(WorldReply.Done, world.Water(You, bed)));
        now = now.AddHours(26);
        Assert.Equal(Kukuru, world.Harvest(You, Bed(world, 2)).Seed);
        world.Plant(You, Bed(world, 2, patch: 2), Kukuru, GardenRules.PottingSoil);
        Assert.Equal(1, world.Held(Kukuru));
        Assert.DoesNotContain(world.Books.Judge(world, You, new WorldTerms(Kukuru, 0)), w => w.Contains("never used", StringComparison.Ordinal));
    }

    // A crossing soil in which every seed crosses, and always to the first it can give.
    private static GardenLuck Sure()
    {
        for (var number = 0; ; number++)
        {
            var (tried, kept) = (GardenLuck.Rolled(number), GardenLuck.Rolled(number));
            if (Enumerable.Range(0, 4).All(_ => tried.Decide("pair", 89, [1]) != 0))
            {
                return kept;
            }
        }
    }
}
