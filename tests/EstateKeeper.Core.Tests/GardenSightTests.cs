using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// A garden read while the player is there, as it was recorded in the game (DalamudQA, 2026-12-27): a deluxe patch keeps eight
/// sets of numbers, one for each bed in order; planting Paprika in the 3rd made its set 1/1/0/0/123 and removing it 0/0/0/0/123; the
/// bed isn't the target any more when the game says that a crop was fertilized or removed.
/// </summary>
public sealed class GardenSightTests : IPatchStore
{
    private const int Paprika = 1, Mimett = 46, Kukuru = 36, Onion = 50;
    private const uint Soil = 7764;

    private static readonly BedNumbers Empty = new(0, 0, 0, 0, 123);

    private readonly Estate home = new() { Id = Guid.NewGuid(), Kind = EstateKind.PersonalHouse, Garden = new() };
    private readonly HarvestLog log = new();
    private readonly List<PatchSeen> yard = [];
    private readonly CropNumber names = new();
    private GardenSight sight;
    private DateTimeOffset now = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    public GardenSightTests()
    {
        sight = Arrive();
    }

    private Garden Garden => home.Garden!;

    private PatchBook Book => new([], log, null);

    void IPatchStore.Store(Planter planter) => Storeroom.Put(home, planter, now);

    void IPatchStore.PutBack(Planter planter) => Storeroom.Back(home, planter, planter.Number, Book, now);

    Planter? IPatchStore.Swap(Planter old) => Storeroom.Swap(home, old, PlanterKind.Deluxe, Book, now);

    private static Crop Crop(int id) => Crops.Find(id)!;

    private GardenSight Arrive(bool pots = false) => sight = new(home.Id, Garden, pots, log, this, names);

    private PatchSeen Place(int slot, PlanterKind kind, params int[] crops)
    {
        PatchSeen patch = new(slot, kind, [.. Enumerable.Range(0, 8).Select(n => n < crops.Length && crops[n] > 0 ? new BedNumbers(crops[n], 1, 0, 0, 123) : Empty)]);
        yard.RemoveAll(p => p.Slot == slot);
        yard.Add(patch);
        return patch;
    }

    private void Set(int slot, int bed, BedNumbers numbers)
    {
        var at = yard.FindIndex(p => p.Slot == slot);
        yard[at] = yard[at] with { Beds = [.. yard[at].Beds.Select((b, n) => n == bed - 1 ? numbers : b)] };
    }

    // Looks four times a second, as the plugin does.
    private bool Wait(double seconds, bool whole = true)
    {
        var news = false;
        for (var n = 0; n < seconds * 4; n++)
        {
            now = now.AddSeconds(0.25);
            news |= sight.Look([.. yard], whole, now);
        }

        return news;
    }

    private void Plant(int slot, int bed, int crop, uint soil = Soil)
    {
        sight.Open(slot, bed, now);
        sight.Pick(Crop(crop), soil, now);
        Wait(0.5);
        sight.Say(GardenSaid.Planted, now);
        Set(slot, bed, new(crop, 1, 0, 0, 123));
        Wait(0.5);
    }

    private void Harvest(int slot, int bed, uint seed = 0, int count = 9)
    {
        var item = Crops.Find(yard.Find(p => p.Slot == slot)!.Beds[bed - 1].First)!.Item;
        sight.Open(slot, bed, now);
        Wait(0.5);
        Set(slot, bed, Empty);
        Wait(0.25);
        sight.Got(item, count, now);
        if (seed > 0)
        {
            sight.Got(seed, 1, now);
        }
    }

    // Made up. The real ones say where a home is.
    [Theory]
    [InlineData(0x00000000u, 1, 0, 1)]
    [InlineData(0x01001234u, 19, 52, 2)]
    [InlineData(0x07003B4Fu, 60, 79, 8)]
    public void A_beds_mark_says_its_plot_its_patch_and_which_bed_it_is(uint gimmick, int plot, int slot, int bed) => Assert.Equal(new(plot, slot, bed), BedMark.Of(gimmick));

    [Fact]
    public void An_empty_patch_is_known_at_once_without_a_click()
    {
        Place(7, PlanterKind.Deluxe);

        Assert.True(Wait(0.25));

        var patch = Assert.Single(Garden.Planters);
        Assert.Equal((PlanterKind.Deluxe, 1, 7), (patch.Kind, patch.Number, patch.Slot));
        Assert.All(patch.Beds, b => Assert.Equal(BedLook.Empty, b.Look));
        Assert.Equal(now, Garden.YardSeenAt);
        Assert.False(Wait(5));
    }

    [Fact]
    public void What_was_recorded_in_the_game_is_followed_step_by_step()
    {
        Place(7, PlanterKind.Deluxe);
        Wait(1);
        Plant(7, 3, Paprika);

        var beds = Garden.Planters[0].Beds;
        Assert.Equal((Paprika, Soil, BedLook.Well), (beds[2].Crop, beds[2].Soil, beds[2].Look));
        Assert.InRange((now - beds[2].PlantedAt!.Value).TotalSeconds, 0, 1);
        Assert.Equal(7, beds.Count(b => b.Look == BedLook.Empty));

        // The game has dropped the target by then, and the numbers stay as they are.
        sight.Say(GardenSaid.Fertilized, now);
        Wait(1);
        Assert.Equal(1, beds[2].Fertilized);
        var ready = beds[2].ReadyAt;

        sight.Say(GardenSaid.RefusedFertilizer, now);
        Wait(1);
        Assert.Equal((1, ready), (beds[2].Fertilized, beds[2].ReadyAt));

        sight.Say(GardenSaid.Removed, now);
        Set(7, 3, Empty);
        Wait(5);
        Assert.All(beds, b => Assert.Equal(BedLook.Empty, b.Look));
        Assert.Empty(log.Latest);
    }

    [Theory]
    [InlineData(-1.5)]
    [InlineData(1.5)]
    public void The_numbers_may_come_before_or_after_the_words(double after)
    {
        Place(7, PlanterKind.Round);
        Wait(1);
        sight.Open(7, 2, now);
        sight.Pick(Crop(Mimett), Soil, now);
        if (after < 0)
        {
            Set(7, 2, new(Mimett, 1, 0, 0, 123));
            Wait(-after);
            sight.Say(GardenSaid.Planted, now);
        }
        else
        {
            sight.Say(GardenSaid.Planted, now);
            Wait(after);
            Set(7, 2, new(Mimett, 1, 0, 0, 123));
        }

        Wait(6);
        var bed = Garden.Planters[0].Beds[1];
        Assert.Equal((Mimett, Soil), (bed.Crop, bed.Soil));
        Assert.NotNull(bed.PlantedAt);
    }

    [Fact]
    public void A_harvest_is_written_down_with_what_it_gave()
    {
        Place(7, PlanterKind.Round, Mimett, Kukuru);
        Wait(1);
        Harvest(7, 1, Crop(Onion).Seed, 9);
        Wait(3);

        var each = Assert.Single(Assert.Single(log.Latest).Each);
        Assert.Equal((1, Mimett, 9, Onion), (each.Bed, each.Crop, each.Crops, each.Seed));
        Assert.Equal(BedLook.Empty, Garden.Planters[0].Beds[0].Look);
        Assert.Equal(Kukuru, Garden.Planters[0].Beds[1].Crop);
    }

    [Fact]
    public void Beds_harvested_right_after_each_other_keep_their_own_crops_apart()
    {
        Place(7, PlanterKind.Round, Mimett, Mimett, Mimett);
        Wait(1);
        Harvest(7, 1, 0, 9);
        Wait(0.5);
        Harvest(7, 2, Crop(Onion).Seed, 11);
        Wait(0.5);
        Harvest(7, 3, 0, 13);
        Wait(6);

        Assert.Equal([(1, 9, 0), (2, 11, Onion), (3, 13, 0)], Assert.Single(log.Latest).Each.Select(e => (e.Bed, e.Crops, e.Seed)));
    }

    [Fact]
    public void A_bed_can_be_planted_again_before_its_harvest_is_counted()
    {
        Place(7, PlanterKind.Round, Mimett);
        Wait(1);
        Harvest(7, 1);
        Plant(7, 1, Kukuru);
        Wait(6);

        Assert.Equal(9, Assert.Single(Assert.Single(log.Latest).Each).Crops);
        Assert.Equal((Kukuru, Soil), (Garden.Planters[0].Beds[0].Crop, Garden.Planters[0].Beds[0].Soil));
    }

    [Fact]
    public void What_others_do_is_seen_and_isnt_the_players()
    {
        Place(7, PlanterKind.Round, Mimett);
        Wait(1);
        Set(7, 1, Empty);
        Set(7, 2, new(Kukuru, 1, 0, 0, 123));
        Wait(6);

        var beds = Garden.Planters[0].Beds;
        Assert.Equal(BedLook.Empty, beds[0].Look);
        Assert.Equal((Kukuru, null, 0u), (beds[1].Crop, beds[1].PlantedAt, beds[1].Soil));
        Assert.Empty(log.Latest);
    }

    [Fact]
    public void Crops_from_before_are_known_and_how_they_do_once_they_are_looked_at()
    {
        Place(7, PlanterKind.Oblong, Onion, Mimett);
        Wait(1);

        var beds = Garden.Planters[0].Beds;
        Assert.Equal([Onion, Mimett, 0, 0, 0, 0], beds.Select(b => b.Crop));
        Assert.Equal([BedLook.Unseen, BedLook.Unseen], beds.Take(2).Select(b => b.Look));

        // Tending says that it does well, and waters it.
        sight.Open(7, 1, now);
        sight.Say(GardenSaid.Tended, now);
        Wait(1);
        Assert.Equal((Onion, BedLook.Well), (beds[0].Crop, beds[0].Look));
        Assert.NotNull(beds[0].WateredAt);
        Assert.NotNull(beds[0].ReadyAt);

        sight.Open(7, 2, now);
        Assert.True(sight.Show(BedLook.Ready, null, now));
        Assert.Equal((Mimett, BedLook.Ready), (beds[1].Crop, beds[1].Look));
    }

    // The numbers of a harvest that DalamudQA recorded on 2026-12-29: the second one was 4 just before the game offered it.
    [Fact]
    public void A_ripe_crop_is_seen_without_a_click()
    {
        Place(7, PlanterKind.Oblong);
        Wait(1);
        Plant(7, 1, Mimett);
        Plant(7, 2, Mimett);
        var beds = Garden.Planters[0].Beds;
        var planted = beds[0].PlantedAt;

        // It grows, and the game hasn't said yet that it's ripe.
        now = now.AddHours(20);
        Set(7, 1, new(Mimett, 3));
        Wait(5);
        Assert.Equal((BedLook.Well, planted), (beds[0].Look, beds[0].PlantedAt));
        Assert.Empty(sight.TakeShown());

        // Now it does, sooner than EstateKeeper reckoned.
        Set(7, 1, new(Mimett, 4));
        Wait(5);
        Assert.Equal((Mimett, BedLook.Ready, planted, Soil), (beds[0].Crop, beds[0].Look, beds[0].PlantedAt, beds[0].Soil));
        Assert.Equal((BedState.Ready, BedState.Growing), (BedReading.Of(beds[0], now).State, BedReading.Of(beds[1], now).State));
        Assert.NotNull(beds[0].RipeSeenAt);
        Assert.Equal([(1, 1, BedLook.Ready)], sight.TakeShown());
        Assert.Empty(sight.TakeShown());

        // It's told once, and tending the patch doesn't make it a new crop.
        Assert.False(Wait(5));
        sight.Open(7, 1, now);
        sight.Say(GardenSaid.Tended, now);
        Wait(5);
        Assert.Equal((BedLook.Ready, planted), (beds[0].Look, beds[0].PlantedAt));
        Assert.True(sight.Show(BedLook.Ready, Crop(Mimett), now));
        Assert.Equal((false, null), (names.RipeWrong, beds[0].RipeSeenAt));

        // The other one is told as ready by its time already, so it's no news that it is.
        beds[1].Water(now);
        beds[1].ReadyAt = now.AddHours(-2);
        Set(7, 2, new(Mimett, 4));
        Wait(5);
        Assert.Equal((BedLook.Ready, null), (beds[1].Look, beds[1].RipeSeenAt));
    }

    [Fact]
    public void A_ripe_crop_that_nobody_knew_is_seen_on_arrival()
    {
        var patch = Place(7, PlanterKind.Oblong, Onion, Mimett);
        Set(7, 1, patch.Beds[0] with { Second = 4 });
        Wait(1);
        var beds = Garden.Planters[0].Beds;
        Assert.Equal((Onion, BedLook.Ready), (beds[0].Crop, beds[0].Look));
        Assert.Equal((Mimett, BedLook.Unseen), (beds[1].Crop, beds[1].Look));

        // Its harvest is noted like any other.
        sight.Open(7, 1, now);
        Set(7, 1, Empty);
        sight.Got(Crop(Onion).Item, 5, now);
        Wait(5);
        Assert.Equal(BedLook.Empty, beds[0].Look);
        Assert.Equal(5, log.Latest.Single().Crops[Onion]);
    }

    // The numbers that DalamudQA recorded on 2026-12-30: the fourth one was 1 while two beds wilted, and 0 again once they were watered.
    [Fact]
    public void A_wilting_crop_is_seen_without_a_click()
    {
        Place(7, PlanterKind.Oblong);
        Wait(1);
        Plant(7, 1, Mimett);
        Plant(7, 2, Mimett);
        var beds = Garden.Planters[0].Beds;
        var (planted, wilts) = (beds[0].PlantedAt, beds[0].WateredAt + Crop(Mimett).Wilts);

        // The game shows it within the hour after its time.
        now = wilts!.Value.AddMinutes(55);
        Set(7, 1, new(Mimett, 2, 0, 1));
        Wait(5);
        Assert.Equal((BedLook.Wilting, wilts, planted, Soil), (beds[0].Look, beds[0].WiltingFrom, beds[0].PlantedAt, beds[0].Soil));
        Assert.Equal(BedState.Wilting, BedReading.Of(beds[0], now).State);
        Assert.Equal([(1, 1, BedLook.Wilting)], sight.TakeShown());
        Assert.False(Wait(5));

        // The player waters it, and the number follows a moment later.
        sight.Open(7, 1, now);
        sight.Say(GardenSaid.Tended, now);
        var watered = now;
        Wait(1);
        Set(7, 1, new(Mimett, 2));
        Wait(10);
        Assert.Equal((BedLook.Well, watered, null), (beds[0].Look, beds[0].WateredAt, beds[0].WateredSince));
        Assert.Equal(new LastWatering(Certainty.Seen, watered), LastWatering.Of(beds[0]));
        Assert.Empty(sight.TakeShown());
        Assert.False(names.WiltWrong);
    }

    // The number changes before the game says that the player watered it, or after that: it comes to the same.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Watering_a_wilting_crop_is_the_players_work_in_either_order(bool numberFirst)
    {
        Place(7, PlanterKind.Oblong);
        Wait(1);
        Plant(7, 1, Mimett);
        var bed = Garden.Planters[0].Beds[0];
        now = bed.WateredAt!.Value + Crop(Mimett).Wilts!.Value + TimeSpan.FromMinutes(40);
        Set(7, 1, new(Mimett, 2, 0, 1));
        Wait(5);
        Assert.Equal(BedLook.Wilting, bed.Look);

        sight.Open(7, 1, now);
        if (numberFirst)
        {
            Set(7, 1, new(Mimett, 2));
            Wait(1);
        }

        sight.Say(GardenSaid.Tended, now);
        var watered = now;
        Wait(1);
        Set(7, 1, new(Mimett, 2));
        Wait(10);
        Assert.Equal((BedLook.Well, watered, null), (bed.Look, bed.WateredAt, bed.WateredSince));
    }

    [Fact]
    public void Somebody_elses_watering_of_a_wilting_crop_is_seen_without_a_click()
    {
        var patch = Place(7, PlanterKind.Oblong, Onion, Mimett);
        Set(7, 1, patch.Beds[0] with { Second = 2, Fourth = 1 });
        Wait(1);
        var beds = Garden.Planters[0].Beds;
        Assert.Equal((Onion, BedLook.Wilting), (beds[0].Crop, beds[0].Look));
        Assert.Equal((Mimett, BedLook.Unseen), (beds[1].Crop, beds[1].Look));

        // Nobody saw it do well, so it may have been wilting for long.
        Assert.Equal(beds[0].LookedAt - BedReading.DiesAfter, beds[0].WiltingFrom);

        // It isn't believed to do well by the number alone then: it could be dead by now, and nobody knows how that shows.
        now = now.AddHours(3);
        Set(7, 1, patch.Beds[0] with { Second = 2 });
        Wait(5);
        Assert.Equal(BedLook.Wilting, beds[0].Look);

        // One that was seen well before it wilted can't be dead so soon.
        sight.Open(7, 2, now);
        Assert.True(sight.Show(BedLook.Well, Crop(Mimett), now));
        now = now.AddHours(20);
        Set(7, 2, patch.Beds[1] with { Second = 2, Fourth = 1 });
        Wait(5);
        var (wilting, looked) = (beds[1].Look, beds[1].LookedAt);
        Assert.Equal(BedLook.Wilting, wilting);
        now = now.AddHours(2);
        Set(7, 2, patch.Beds[1] with { Second = 2 });
        Wait(5);
        Assert.Equal((BedLook.Well, looked), (beds[1].Look, beds[1].WateredSince));
    }

    [Theory]
    [InlineData(1, BedLook.Well)]
    [InlineData(0, BedLook.Wilting)]
    public void Where_the_game_says_otherwise_the_number_for_wilting_is_not_believed_any_more(int fourth, BedLook look)
    {
        Place(7, PlanterKind.Oblong);
        Wait(1);
        Plant(7, 1, Mimett);
        var bed = Garden.Planters[0].Beds[0];
        now = bed.WateredAt!.Value + Crop(Mimett).Wilts!.Value + TimeSpan.FromMinutes(40);
        Set(7, 1, new(Mimett, 2, 0, fourth));
        Wait(5);
        sight.Open(7, 1, now);
        Assert.True(sight.Show(look, Crop(Mimett), now));
        Wait(5);

        Assert.True(names.WiltWrong);
        Assert.Equal(look, bed.Look);
    }

    // An update of the game may change what the numbers mean one day.
    [Fact]
    public void Where_the_game_says_that_it_still_grows_the_number_is_not_believed_any_more()
    {
        Place(7, PlanterKind.Oblong);
        Wait(1);
        Plant(7, 1, Mimett);
        Plant(7, 2, Mimett);
        var beds = Garden.Planters[0].Beds;
        var planted = beds.Take(2).Select(b => b.PlantedAt).ToList();
        now = now.AddHours(2);
        Set(7, 1, new(Mimett, 4));
        Set(7, 2, new(Mimett, 4));
        Wait(5);
        Assert.Equal([BedLook.Ready, BedLook.Ready], beds.Take(2).Select(b => b.Look));
        foreach (var bed in new[] { 1, 2 })
        {
            sight.Open(7, bed, now);
            Assert.True(sight.Show(BedLook.Well, Crop(Mimett), now));
            Wait(5);
        }

        Assert.True(names.RipeWrong);
        Assert.Equal([BedLook.Well, BedLook.Well], beds.Take(2).Select(b => b.Look));
        Assert.Equal(planted, beds.Take(2).Select(b => b.PlantedAt));
        Assert.Equal([Soil, Soil], beds.Take(2).Select(b => b.Soil));
    }

    [Fact]
    public void What_is_known_about_a_crop_stays_on_the_next_visit()
    {
        Place(7, PlanterKind.Round);
        Wait(1);
        Plant(7, 1, Mimett);
        var planted = Garden.Planters[0].Beds[0].PlantedAt;

        now = now.AddDays(1);
        Arrive();
        Wait(5);
        Assert.Equal((Mimett, planted, Soil), (Garden.Planters[0].Beds[0].Crop, Garden.Planters[0].Beds[0].PlantedAt, Garden.Planters[0].Beds[0].Soil));

        // Someone took it since then.
        now = now.AddDays(1);
        Place(7, PlanterKind.Round, 0, Kukuru);
        Arrive();
        Wait(1);
        Assert.Equal((BedLook.Empty, Kukuru), (Garden.Planters[0].Beds[0].Look, Garden.Planters[0].Beds[1].Crop));
    }

    /// <summary>Whatever stands in a bed that was empty on the last visit was planted since, and that waters it (Renomaly, 2026-12-28).</summary>
    [Fact]
    public void A_crop_in_a_bed_that_was_empty_on_the_last_visit_was_watered_since()
    {
        Place(7, PlanterKind.Oblong, 0, Kukuru, Mimett);
        Wait(1);
        var visit = now;
        now = now.AddHours(1);
        Harvest(7, 3);
        Wait(5);
        var harvested = Garden.Planters[0].Beds[2].WateredSince;
        Assert.InRange(harvested!.Value, visit.AddHours(1), now);

        // The next day, before the game has filled in what grows there, and after it.
        now = now.AddDays(1);
        Arrive();
        yard[0] = yard[0] with { Beds = [.. Enumerable.Repeat(default(BedNumbers), 8)] };
        Wait(1);
        Place(7, PlanterKind.Oblong, Onion, Kukuru, Onion);
        Wait(10);
        Assert.Equal([Onion, Kukuru, Onion], Garden.Planters[0].Beds.Take(3).Select(b => b.Crop));
        Assert.InRange(Garden.Planters[0].Beds[0].WateredSince!.Value, visit.AddSeconds(-1), visit);
        Assert.Equal(harvested, Garden.Planters[0].Beds[2].WateredSince);

        // It was there before the first visit, so nothing is known of it.
        Assert.Null(Garden.Planters[0].Beds[1].WateredSince);
    }

    [Fact]
    public void Zeros_that_may_not_be_filled_in_yet_say_nothing_about_a_watering()
    {
        Place(7, PlanterKind.Round);
        yard[0] = yard[0] with { Beds = [.. Enumerable.Repeat(default(BedNumbers), 8)] };
        Wait(1);
        Assert.All(Garden.Planters[0].Beds, b => Assert.Equal((BedLook.Empty, null), (b.Look, b.WateredSince)));
        Place(7, PlanterKind.Round, Mimett);
        Wait(10);
        Assert.Equal((Mimett, null), (Garden.Planters[0].Beds[0].Crop, Garden.Planters[0].Beds[0].WateredSince));
    }

    /// <summary>DalamudQA planted seeds in beds and a flowerpot of a real garden, and their first number was the crop (2026-12-27).</summary>
    [Fact]
    public void A_garden_seen_for_the_first_time_shows_its_crops_without_a_click()
    {
        Place(7, PlanterKind.Oblong);
        foreach (var (bed, crop, fifth) in new[] { (2, Onion, 40), (3, Mimett, 0), (6, Kukuru, 11) })
        {
            Set(7, bed, new(crop, 1, 0, 0, fifth));
        }

        Wait(1);
        Assert.Equal([0, Onion, Mimett, 0, 0, Kukuru], Garden.Planters[0].Beds.Select(b => b.Crop));
        Assert.Equal([2, 3, 6], Garden.Planters[0].Beds.Where(b => b.Look == BedLook.Unseen).Select(b => b.Number));

        yard.Clear();
        Place(3, PlanterKind.Flowerpot);
        Set(3, 1, new(Onion, 1));
        Arrive(pots: true);
        Wait(1);
        Assert.Equal((Onion, BedLook.Unseen), (Garden.Planters[1].Beds[0].Crop, Garden.Planters[1].Beds[0].Look));
    }

    /// <summary>What the numbers mean may change with an update of the game.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Numbers_that_dont_name_the_crop_after_all_only_say_that_a_bed_isnt_empty(bool planted)
    {
        Place(7, PlanterKind.Round);
        Wait(1);
        Set(7, 1, new(1, Mimett, 0, 0, 123));
        sight.Open(7, 1, now);
        if (planted)
        {
            sight.Pick(Crop(Mimett), Soil, now);
            sight.Say(GardenSaid.Planted, now);
        }
        else
        {
            Wait(6);
            sight.Open(7, 1, now);
            sight.Show(BedLook.Well, Crop(Mimett), now);
        }

        Wait(1);
        Assert.True(names.Wrong);
        Assert.Equal(Mimett, Garden.Planters[0].Beds[0].Crop);

        Set(7, 2, new(1, Kukuru, 0, 0, 123));
        Wait(6);
        Assert.Equal((0, BedLook.Unseen), (Garden.Planters[0].Beds[1].Crop, Garden.Planters[0].Beds[1].Look));
    }

    [Fact]
    public void Numbers_that_say_nothing_change_nothing()
    {
        Place(7, PlanterKind.Round);
        yard[0] = yard[0] with { Beds = [.. Enumerable.Repeat(default(BedNumbers), 8)] };
        Garden.Planter(PlanterKind.Round, 1).Slot = 7;
        Wait(6, whole: false);
        Assert.All(Garden.Planters[0].Beds, b => Assert.Equal(BedLook.Unseen, b.Look));

        yard[0] = yard[0] with { Beds = [] };
        Arrive();
        Wait(6);
        Assert.All(Garden.Planters[0].Beds, b => Assert.Equal(BedLook.Unseen, b.Look));
    }

    [Fact]
    public void An_empty_bed_is_known_by_its_patch_and_not_by_its_fifth_number()
    {
        // As DalamudQA found it at a real garden: all eight were empty, and the fifth number of four of them was 0 too.
        Place(7, PlanterKind.Deluxe);
        for (var bed = 1; bed <= 4; bed++)
        {
            Set(7, bed, default);
        }

        Wait(0.25);
        Assert.All(Garden.Planters[0].Beds, b => Assert.Equal(BedLook.Empty, b.Look));

        // It changes by itself, which says nothing about the bed.
        Plant(7, 2, Mimett);
        var (ready, since) = (Garden.Planters[0].Beds[1].ReadyAt, Garden.Planters[0].Beds[0].EmptySince);
        Set(7, 1, new(0, 0, 0, 0, 77));
        Set(7, 2, new(Mimett, 1, 0, 0, 0));
        Set(7, 8, default);
        Assert.False(Wait(6));
        Assert.Equal((Mimett, ready, since), (Garden.Planters[0].Beds[1].Crop, Garden.Planters[0].Beds[1].ReadyAt, Garden.Planters[0].Beds[0].EmptySince));
    }

    [Fact]
    public void No_crop_is_lost_while_all_numbers_of_its_patch_are_zero()
    {
        Place(7, PlanterKind.Round, Mimett, Kukuru);
        Wait(1);
        Assert.Equal([Mimett, Kukuru, 0, 0], Garden.Planters[0].Beds.Select(b => b.Crop));

        // The game takes them away for a while, with one of the beds just opened, and on the next visit they aren't there yet.
        sight.Open(7, 1, now);
        var full = yard[0];
        yard[0] = full with { Beds = [.. Enumerable.Repeat(default(BedNumbers), 8)] };
        Wait(10);
        Arrive();
        Wait(10);
        Assert.Equal([Mimett, Kukuru, 0, 0], Garden.Planters[0].Beds.Select(b => b.Crop));
        Assert.Empty(log.Latest);

        // Someone has harvested one of them meanwhile. That shows as soon as they're back.
        yard[0] = full;
        Set(7, 1, default);
        Wait(6);
        Assert.Equal([0, Kukuru, 0, 0], Garden.Planters[0].Beds.Select(b => b.Crop));
        Assert.Equal(BedLook.Empty, Garden.Planters[0].Beds[0].Look);
    }

    [Fact]
    public void A_patch_with_nothing_but_zeros_is_empty_once_everything_else_is_there()
    {
        Place(7, PlanterKind.Round);
        yard[0] = yard[0] with { Beds = [.. Enumerable.Repeat(default(BedNumbers), 8)] };
        Wait(1);
        Assert.All(Garden.Planters[0].Beds, b => Assert.Equal(BedLook.Empty, b.Look));

        // Its last crop is harvested, and all of them are 0 again.
        Plant(7, 1, Mimett);
        now = now.AddDays(9);
        Harvest(7, 1);
        Set(7, 1, default);
        Wait(6);
        Assert.Equal(BedLook.Empty, Garden.Planters[0].Beds[0].Look);
        Assert.Equal(Mimett, Assert.Single(Assert.Single(log.Latest).Each).Crop);
    }

    [Fact]
    public void Nothing_is_gone_before_the_yard_is_all_there()
    {
        Place(7, PlanterKind.Round, Mimett);
        Place(9, PlanterKind.Round, Kukuru);
        Wait(1);
        Assert.Equal([1, 2], Garden.Planters.Select(p => p.Number));

        yard.RemoveAt(0);
        Arrive();
        Wait(20, whole: false);
        Assert.Equal(2, Garden.Planters.Count);
        Assert.Empty(Garden.Stored);

        // The one that's gone is the first one, and not whichever comes first.
        Wait(1);
        Assert.Equal((2, Kukuru), (Assert.Single(Garden.Planters).Number, Garden.Planters[0].Beds[0].Crop));
        Assert.Equal(Mimett, Assert.Single(Garden.Stored).Beds[0].Crop);
    }

    [Fact]
    public void A_patch_comes_back_from_the_storeroom_with_its_crops_and_dates()
    {
        Place(7, PlanterKind.Round);
        Wait(1);
        Plant(7, 1, Mimett);
        var patch = Garden.Planters[0];
        var left = patch.Beds[0].ReadyAt - now;

        yard.Clear();
        Wait(1);
        Assert.Same(patch, Assert.Single(Garden.Stored));

        now = now.AddDays(3);
        Place(12, PlanterKind.Round, Mimett);
        Arrive();
        Wait(1);
        Assert.Same(patch, Assert.Single(Garden.Planters));
        Assert.Empty(Garden.Stored);
        Assert.Equal(12, patch.Slot);
        Assert.InRange((patch.Beds[0].ReadyAt - now - left)!.Value.TotalSeconds, -5, 5);
    }

    [Fact]
    public void A_deluxe_patch_in_the_place_of_a_round_one_takes_its_number()
    {
        Place(7, PlanterKind.Round, Mimett);
        Wait(1);
        yard.Clear();
        Place(8, PlanterKind.Deluxe);
        Wait(1);

        Assert.Equal((PlanterKind.Deluxe, 1, 8), (Garden.Planters[0].Kind, Garden.Planters[0].Number, Garden.Planters[0].Slot));
        Assert.Equal(PlanterKind.Round, Assert.Single(Garden.Stored).Kind);
        Assert.All(Garden.Planters[0].Beds, b => Assert.Equal(BedLook.Empty, b.Look));
    }

    [Fact]
    public void It_does_so_too_when_the_round_one_was_cleared_away_a_while_before()
    {
        Place(7, PlanterKind.Round, Mimett);
        Wait(1);
        yard.Clear();
        Wait(60);
        Assert.Empty(Garden.Planters);

        Place(8, PlanterKind.Deluxe);
        Wait(1);
        Assert.Equal((PlanterKind.Deluxe, 1, 8), (Garden.Planters[0].Kind, Garden.Planters[0].Number, Garden.Planters[0].Slot));
        Assert.Equal((PlanterKind.Round, Mimett), (Assert.Single(Garden.Stored).Kind, Garden.Stored[0].Beds[0].Crop));
    }

    [Fact]
    public void When_the_garden_is_checked_again_its_empty_beds_need_no_click()
    {
        Place(7, PlanterKind.Oblong, Mimett);
        Wait(1);
        Garden.ChecksFrom = now;
        Assert.True(Wait(1));
        Assert.Equal([1], Garden.Planters[0].Beds.Where(Garden.Checks).Select(b => b.Number));

        sight.Open(7, 1, now);
        Assert.True(sight.Show(BedLook.Well, Crop(Mimett), now.AddSeconds(1)));
        Assert.True(Garden.EndCheck());
    }

    [Fact]
    public void Patches_are_found_among_the_other_pieces()
    {
        IReadOnlyList<BedNumbers>? Beds(int slot) => slot is 4 or 9 or 12 ? [Empty] : null;
        (int, uint)[] pieces = [(2, 0x20010), (4, 0x20038), (4, 0x20038), (6, 0x20036), (7, 0x301BC)];
        Assert.Equal([(4, PlanterKind.Deluxe, 1), (6, PlanterKind.Round, 0)], PatchSeen.Among(pieces, Garden, false, Beds).Select(s => (s.Slot, s.Kind, s.Beds.Count)));
        Assert.Equal([(7, PlanterKind.Flowerpot)], PatchSeen.Among(pieces, Garden, true, Beds).Select(s => (s.Slot, s.Kind)));

        // A known one that the game neither lists nor draws, but still keeps the beds of. One it keeps nothing about is gone.
        Garden.Planters.AddRange([new() { Kind = PlanterKind.Oblong, Number = 1, Slot = 9 }, new() { Kind = PlanterKind.Oblong, Number = 2, Slot = 10 }]);
        Assert.Equal([4, 6, 9], PatchSeen.Among(pieces, Garden, false, Beds).Select(s => s.Slot));
    }

    [Fact]
    public void Flowerpots_are_followed_apart_from_the_patches()
    {
        Place(7, PlanterKind.Round, Mimett);
        Wait(1);

        yard.Clear();
        Place(3, PlanterKind.Flowerpot);
        Place(5, PlanterKind.Flowerpot);
        Arrive(pots: true);
        Wait(6);
        Assert.Equal([BedLook.Empty, BedLook.Empty], Garden.Planters.Skip(1).Select(p => p.Beds[0].Look));
        Plant(5, 1, 70);
        Assert.Equal([PlanterKind.Round, PlanterKind.Flowerpot, PlanterKind.Flowerpot], Garden.Planters.Select(p => p.Kind));
        Assert.Equal((2, 70), (Garden.Planters[2].Number, Garden.Planters[2].Beds[0].Crop));

        Assert.Equal(BedLook.Empty, Garden.Planters[1].Beds[0].Look);

        // One that's picked up is gone.
        yard.RemoveAt(0);
        Wait(1);
        Assert.Equal([1, 2], Garden.Planters.Select(p => p.Number));
        Assert.Equal(70, Garden.Planters[1].Beds[0].Crop);
        Assert.Empty(Garden.Stored);
    }
}
