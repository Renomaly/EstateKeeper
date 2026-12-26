#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Whole growing plans, from the first seed that's bought to the last crop that's harvested, in a pretend world. In every
/// one of them the world's books are looked through at the end: no limit passed, no living crop removed, nothing used or
/// bought twice, and nothing tried that the game would refuse.
/// </summary>
public sealed class GardenPlanTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const WorldPatchKind Round = WorldPatchKind.Round, Oblong = WorldPatchKind.Oblong, Deluxe = WorldPatchKind.Deluxe;
    private const uint Mimett = 8171, Kukuru = 7750, Onion = 8183, Cabbage = 7723, Krakka = 8182;
    private const string Player = "the player";

    // They buy before they harvest, and what comes out then decides what's planted: at the most all that goes into both gardens on one visit is left over.
    private const int LastTrip = 14;

    private static readonly Crop Apricot = Crops.OfSeed(7751)!, Bean = Crops.OfSeed(Kukuru)!;

    [Fact]
    public void Ten_onions_grow_from_nothing_to_the_last_harvest()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]);
        var plan = trial.Start(WorldTrial.Onion, 10);
        Tell(trial, plan);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, LastTrip));
        Assert.InRange(trial.Days, 25, 80);
    }

    // A player who buys all of it on the first day has something left over when the plan changes on the way. Only that may
    // come on top of the limit.
    [Fact]
    public void Buying_everything_on_the_first_day_costs_no_more_than_what_is_left_over()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]) { Buys = Buying.Everything };
        var plan = trial.Start(WorldTrial.Onion, 10);
        Tell(trial, plan);
        var spare = trial.World.Everything.Where(i => trial.World.Shops.ContainsKey(i.Key) && i.Key != WorldTrial.Onion.Item).Sum(i => i.Value * (trial.World.Shops[i.Key] is { Merchant: false, Each: var each } ? Core.Decorating.MarketRun.WithTax(each) : trial.World.Shops[i.Key].Each));
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil + spare, SpareAtMost: 2 * LastTrip));
    }

    [Fact]
    public void Seeds_that_are_there_already_skip_the_stages_that_grow_them()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]], before: world =>
        {
            world.Give(Mimett, 30);
            world.Give(Kukuru, 15);
            world.Give(Kukuru, 15, withRetainer: true);
        });
        var plan = trial.Start(WorldTrial.Onion, 10);
        Tell(trial, plan);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, LastTrip));
        Assert.All(trial.Planted, p => Assert.Contains(p.Seed, new[] { Mimett, Kukuru, Onion }));
        Assert.Equal(0, trial.World.Books.Count(Mimett, WorldDeed.Bought).In + trial.World.Books.Count(Kukuru, WorldDeed.Bought).In);
        Assert.InRange(trial.Days, 14, 40);
    }

    [Fact]
    public void Crops_that_grow_already_are_waited_for_and_never_pulled_out()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]], before: world =>
        {
            foreach (var bed in world.Homes[0].Patches[0].Beds)
            {
                world.Grow(bed, Onion, 100, Player);
            }
        });
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.Visit();

        // The free patch is planted at once, and the other one once its onions are harvested.
        Assert.All(trial.Planted, p => Assert.StartsWith("Home 2", p.Where, StringComparison.Ordinal));
        Assert.Equal(6, trial.Planted.Select(p => p.Where).Distinct().Count());
        Tell(trial, plan);
        trial.Fine(new(WorldTrial.Onion.Item, 18, plan.Limits!.Gil, LastTrip));

        // They're ripe after 140 hours. EstateKeeper finds that out when it comes to water them, at most a day later.
        Assert.InRange((trial.Planted.First(p => p.Where.StartsWith("Home 1", StringComparison.Ordinal)).At - WorldTrial.Began).TotalHours, 140, 170);
    }

    [Fact]
    public void Patches_of_every_kind_in_several_homes_are_planted_in_the_right_order()
    {
        var trial = new WorldTrial([[Round], [Oblong], [Deluxe]]);
        var plan = trial.Start(WorldTrial.Onion, 10);
        Tell(trial, plan);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, LastTrip));
        Assert.Equal(["Home 1", "Home 2", "Home 3"], trial.Planted.Select(p => p.Where[..6]).Distinct().Order());

        // A seed that's crossed on the way is only planted once a harvest has given it, or the few that it starts with were bought.
        foreach (var crossed in plan.Strategy.Crosses.Keys.Select(c => Crops.Find(c)!.Seed))
        {
            var first = trial.World.Books.Lines.First(l => l.Deed is WorldDeed.Harvested or WorldDeed.Bought && l.Gave.ContainsKey(crossed)).At;
            Assert.All(trial.Planted.Where(p => p.Seed == crossed), p => Assert.True(p.At >= first));
        }

        // Beds are filled in such an order that no topsoil for crossing is ever wasted on a seed with nothing beside it.
        var crossing = trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Planted && l.Took.Keys.Any(i => GardenRules.TakeIn100(i) > 0)).ToList();
        Assert.NotEmpty(crossing);
        Assert.All(crossing, l => Assert.Contains(" beside ", l.Note, StringComparison.Ordinal));
    }

    // Weeks are in the game too: a plan that's paused is still watered and harvested, and keeps what it has.
    [Fact]
    public void A_plan_that_is_paused_stopped_and_started_again_keeps_its_crops_and_supplies()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]);
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.Visit();
        trial.Turn(plan);
        var planted = trial.Planted.Count;
        var paused = trial.Time.Now;
        trial.Play(() => trial.Time.Now - paused > TimeSpan.FromDays(9));
        Assert.Equal(planted, trial.Planted.Count);
        Assert.All(trial.World.Beds, b => Assert.Equal(0u, b.Seed));
        var held = trial.World.Everything.ToDictionary(i => i.Key, i => i.Value);
        Assert.True(held.GetValueOrDefault(Crops.Find(plan.Plantings[0].Gives)!.Seed) > 0);

        trial.Turn(plan);
        trial.Play(() => trial.Planted.Count > planted);
        trial.Stop(plan);
        var spent = trial.World.Books.Spent;
        var stopped = trial.Time.Now;
        trial.Play(() => trial.Time.Now - stopped > TimeSpan.FromDays(9));
        Assert.Equal(spent, trial.World.Books.Spent);
        Assert.All(trial.World.Beds, b => Assert.Equal(0u, b.Seed));

        // The new plan begins where the old one ended: with the seeds that came out.
        var again = trial.Start(WorldTrial.Onion, 10);
        Assert.NotEmpty(again.Had);
        Tell(trial, again);
        trial.Fine(new(WorldTrial.Onion.Item, 10, spent + again.Limits!.Gil, SpareAtMost: LastTrip));
    }

    [Fact]
    public void Two_plans_for_one_patch_take_turns()
    {
        var trial = new WorldTrial([[Deluxe]]);
        var upper = trial.Start(WorldTrial.Onion, 6);
        NobodySells(trial, Apricot);
        var lower = trial.Start(Apricot, 6);
        trial.Always = () => Share(trial);
        Tell(trial, upper, lower);
        trial.Fine(new(WorldTrial.Onion.Item, 6, upper.Limits!.Gil + lower.Limits!.Gil, LastTrip));

        // Never both at once, and the upper one first.
        var turns = trial.Work.Plans.All.SelectMany(u => u.Plantings.Where(p => p.PlantedAt is not null).Select(p => (Use: u, From: p.PlantedAt!.Value, To: p.HarvestedAt!.Value))).OrderBy(t => t.From).ToList();
        Assert.Same(upper, turns[0].Use);
        Assert.All(turns, t => Assert.All(turns.Where(o => o.Use != t.Use), o => Assert.True(o.To <= t.From || t.To <= o.From)));
        Assert.True(upper.DoneAt < lower.DoneAt);
    }

    [Fact]
    public void Two_plans_that_grow_the_same_seed_count_each_one_once()
    {
        var trial = new WorldTrial([[Deluxe], [Deluxe], [Oblong]]);
        var upper = trial.Start(WorldTrial.Onion, 8);
        NobodySells(trial, Bean);
        var lower = trial.Start(Bean, 60);
        Assert.NotEmpty(upper.Strategy.Crosses.Keys.Intersect(lower.Strategy.Crosses.Keys));
        trial.Always = () => Share(trial);
        Tell(trial, upper, lower);
        trial.Fine(new(WorldTrial.Onion.Item, 8, upper.Limits!.Gil + lower.Limits!.Gil, LastTrip));
        Assert.True(trial.World.Held(Bean.Item) >= 60);
    }

    [Fact]
    public void A_plan_that_moves_up_gets_the_supplies_and_free_beds_from_then_on()
    {
        var trial = new WorldTrial([[Deluxe]]);
        var first = trial.Start(WorldTrial.Onion, 6);
        NobodySells(trial, Apricot);
        var second = trial.Start(Apricot, 6);
        trial.Visit();
        var grows = trial.World.Beds.Select(b => b.Seed).ToList();
        Assert.All(grows, seed => Assert.NotEqual(0u, seed));
        trial.Work.Plans.Put([second, first], trial.Time.Now);
        trial.Visit();

        // What's in the ground stays there, and it's still the first plan's.
        Assert.Equal(grows, trial.World.Beds.Select(b => b.Seed));
        Assert.Single(first.Plantings.Where(p => p.PlantedAt is not null).Select(p => (p.Home, p.Patch, p.Step)).Distinct());
        trial.Always = () => Share(trial);
        Tell(trial, first, second);
        trial.Fine(new(WorldTrial.Onion.Item, 6, first.Limits!.Gil + second.Limits!.Gil, LastTrip));
        var next = trial.Work.Plans.All.SelectMany(u => u.Plantings.Where(p => p.PlantedAt is not null).Select(p => (Use: u, At: p.PlantedAt))).OrderBy(p => p.At).ToList();
        Assert.Equal([first, second], next.Select(n => n.Use).Distinct());
        Assert.True(second.DoneAt < first.DoneAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_someone_else_plants_in_a_bed_of_the_plan_stays_theirs(bool halfway)
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]);
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.Visit();
        var (bed, other) = (trial.Bed(1, 4), trial.Bed(1, 5));
        trial.Play(() => trial.World.LookAt(bed) == WorldLook.Ripe && trial.World.LookAt(other) == WorldLook.Ripe || halfway && trial.Days > 2);
        if (halfway)
        {
            trial.World.Remove(GardenWorld.Neighbour, bed);
        }
        else
        {
            trial.World.Harvest(GardenWorld.Neighbour, bed, intoBags: false);
        }

        Assert.Equal(WorldReply.Done, trial.World.Plant(GardenWorld.Neighbour, bed, Krakka, GardenRules.PottingSoil, fromBags: false));

        // They come back for it two days after it's ripe.
        DateTimeOffset? ripe = null;
        trial.Always = () =>
        {
            ripe ??= bed.Seed == Krakka && trial.World.LookAt(bed) == WorldLook.Ripe ? trial.Time.Now : null;
            if (trial.Time.Now - ripe > TimeSpan.FromDays(2) && bed.Seed == Krakka)
            {
                trial.World.Harvest(GardenWorld.Neighbour, bed, intoBags: false);
            }
        };
        Tell(trial, plan);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, LastTrip));
        Assert.Contains(trial.Planted, p => p.Who == QaWorldHands.Who && p.Where == bed.ToString() && p.At > ripe);
    }

    // The connection breaks at a bed that the game has just planted, and EstateKeeper never hears of it.
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(8)]
    public void No_bed_is_planted_twice_after_a_restart(int after)
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]);
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.Tick();
        trial.Shop();
        trial.Work.Rounds.Start([.. trial.Homes.Select(h => h.Id)], trial.Time.Now);
        trial.Until(() => trial.Planted.Count == after - 1 && trial.Work.Gardener.Working);
        trial.Hands.Hinder("unseen");
        trial.Until(() => trial.Planted.Count == after);
        trial.Tick(5);
        trial.Restart();
        plan = trial.Work.Plans.All.Single();
        trial.Visit();
        output.WriteLine(trial.Story(60));

        // Every bed once, and those with a temporary seed once more after that was pulled out.
        Assert.Equal(14 + trial.World.Books.Lines.Count(l => l.Deed == WorldDeed.Removed), trial.Planted.Count);
        Assert.Equal(14, trial.Planted.Select(p => p.Where).Distinct().Count());
        Tell(trial, plan);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, LastTrip));
    }

    private static void NobodySells(WorldTrial trial, Crop crop) => Assert.True(trial.World.Shops.Remove(crop.Item) && trial.World.Shops.Remove(crop.Seed));

    // Nothing is kept for two plans at once, and no patch has two.
    private static void Share(WorldTrial trial)
    {
        var shares = trial.Work.Plans.Shares(trial.Time.Now);
        Assert.All(shares.Kept, k => Assert.True(k.Free >= 0, $"{GardenBooks.Name(k.Item)}: {k.Held} held, {string.Join(" and ", k.Plans.Select(p => p.Kept))} kept"));
        Assert.All(shares.Plans.SelectMany(p => p.Progress.Growing.Select(g => (g.Home, g.Patch)).Distinct()).CountBy(p => p), p => Assert.Equal(1, p.Value));
    }

    private void Tell(WorldTrial trial, params CrossUse[] plans)
    {
        foreach (var plan in plans)
        {
            output.WriteLine($"{plan.Way} {string.Join(", ", plan.Strategy.Crosses.Select(r => $"{GardenBooks.Name(Crops.Find(r.Key)!.Seed)} = {GardenBooks.Name(Crops.Find(r.Value.One)!.Seed)} + {GardenBooks.Name(Crops.Find(r.Value.Other)!.Seed)}"))}; up to {plan.Limits!.Gil} gil, {plan.Early:d MMM} to {plan.Late:d MMM}");
        }

        trial.Play(() => plans.All(p => p.DoneAt is not null));
        output.WriteLine($"{trial.Days:0.0} days, {trial.Trips} trips, {trial.World.Books.Spent} gil, asked {trial.Asked.Count} times: {string.Join("; ", trial.Asked)}, stopped {trial.Forked.Count} times: {string.Join("; ", trial.Forked)}");
        output.WriteLine(trial.Story(500));
    }
}
#endif
