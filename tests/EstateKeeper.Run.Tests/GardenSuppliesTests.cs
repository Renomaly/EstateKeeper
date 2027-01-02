#if QA_BUILD
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Growing plans whose supplies Shopping buys, trip by trip, in a pretend world: "the plan's list holds exactly what the next
/// stage still needs", "a plan never spends more than its limit, also after an interruption and with several plans" and
/// "nothing is bought twice after a crash" (specification approved by Renomaly, 2026-12-26).
/// </summary>
public sealed class GardenSuppliesTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const WorldPatchKind Oblong = WorldPatchKind.Oblong, Deluxe = WorldPatchKind.Deluxe;

    [Fact]
    public void A_round_shops_waters_harvests_and_plants_until_the_plan_is_done()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]) { Buys = Buying.ForThem };
        trial.Always = () => Exact(trial);
        var plan = trial.Start(WorldTrial.Onion, 10);
        Tell(trial, plan);

        // Seeds for a stage a harvest made unnecessary are never bought, so nearly nothing is left over.
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, SpareAtMost: 2));

        // What was spent is what Shopping's own records say, to the gil.
        Assert.Equal(trial.World.Books.Spent, plan.Trips.Sum(t => t.Gil));
        Assert.Equal(trial.Trips, plan.Trips.Count);

        // Its list goes with it, and so does what it kept.
        Assert.Empty(trial.Data.DecorProjects);
        Assert.Empty(trial.Data.DecorReservations);
        Assert.Empty(trial.Data.Wishlist);
    }

    // The limit is used up: nothing more is bought, the plan asks, and what grows is still watered and harvested.
    [Fact]
    public void A_plan_whose_supplies_get_dear_stops_buying_and_asks_first()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]) { Buys = Buying.ForThem, Raises = false, Answers = false };
        trial.Always = () => Exact(trial);
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.Visit();
        var most = plan.Limits!.Gil;
        foreach (var (item, offer) in trial.World.Shops.Where(s => !s.Value.Merchant).ToList())
        {
            trial.World.Shops[item] = offer with { Each = offer.Each * 12 };
        }

        trial.Play(() => plan.Asks is not null || trial.Refused > 0 || plan.DoneAt is not null, visit: () => { trial.Tick(); trial.Tend(); });
        output.WriteLine(string.Join("\n", trial.Reviews));
        output.WriteLine($"asks {plan.Asks?.Gil:N0} of {most:N0}, refused {trial.Refused}, spent {trial.World.Books.Spent:N0}");
        Assert.InRange(trial.World.Books.Spent, 1, most);
        Assert.True(plan.Asks is not null || trial.Refused > 0);

        // A fortnight without an answer. Nothing dies, and nothing is bought.
        var (before, until) = (trial.World.Books.Spent, trial.Time.Now.AddDays(14));
        trial.Play(() => trial.Time.Now >= until, visit: () => { trial.Tick(); trial.Tend(); });
        Assert.Equal(before, trial.World.Books.Spent);
        trial.Fine();

        // The player agrees, and it goes on to the end.
        (trial.Raises, trial.Answers) = (true, true);
        Tell(trial, plan);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits.Gil, SpareAtMost: 2));
        Assert.True(plan.Limits.Gil > most);
        Assert.Equal(trial.World.Books.Spent, plan.Trips.Sum(t => t.Gil));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_trip_that_breaks_off_is_gone_on_with_and_nothing_is_bought_twice(int at)
    {
        // Every second trip stops after a few purchases, as after a crash: EstateKeeper starts with only what it saved.
        var trial = new WorldTrial([[Deluxe], [Oblong]]) { Buys = Buying.ForThem };
        trial.Always = () => Exact(trial);
        var plan = trial.Start(WorldTrial.Onion, 10);
        var broken = 0;
        trial.OnTheWay = run =>
        {
            if (trial.Trips % 2 == 1 && trial.Data.ActiveRun?.Entries.Count(e => e.State == PurchaseState.Confirmed) == at && run.Running)
            {
                broken++;
                run.Stop("the game was closed");
            }
        };
        trial.Play(() => trial.Work.Plans.All[0].DoneAt is not null, visit: () =>
        {
            trial.Visit();
            if (trial.Trips % 3 == 0)
            {
                trial.Restart();
            }
        });
        plan = trial.Work.Plans.All[0];
        output.WriteLine($"{trial.Days:0.0} days, {trial.Trips} trips, {broken} broke off, {trial.World.Books.Spent:N0} of {plan.Limits!.Gil:N0}");
        output.WriteLine(string.Join("\n", trial.Reviews));
        Assert.True(broken > 2);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits.Gil, SpareAtMost: 2));
        Assert.Equal(trial.World.Books.Spent, plan.Trips.Sum(t => t.Gil));
    }

    [Fact]
    public void Two_plans_that_take_the_same_soil_buy_it_for_both_and_never_twice()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong], [Deluxe]]) { Buys = Buying.ForThem };
        trial.Always = () => Exact(trial);
        var onions = trial.Start(WorldTrial.Onion, 5);
        var second = trial.Start(Crops.OfSeed(7756)!, 5);
        trial.Play(() => trial.Work.Plans.All.All(u => u.DoneAt is not null));
        output.WriteLine($"{trial.Days:0.0} days, {trial.Trips} trips, {trial.World.Books.Spent:N0} of {onions.Limits!.Gil:N0} and {second.Limits!.Gil:N0}, asked {trial.Asked.Count} times");
        output.WriteLine(string.Join("\n", trial.Reviews));
        output.WriteLine(string.Join("\n", trial.Asked));
        trial.Fine(new(WorldTrial.Onion.Item, 5, onions.Limits.Gil + second.Limits.Gil, SpareAtMost: 3));
        Assert.All(new[] { onions, second }, u => Assert.InRange(u.Trips.Sum(t => t.Gil), 1, u.Limits!.Gil));
        Assert.Equal(trial.World.Books.Spent, onions.Trips.Concat(second.Trips).Sum(t => t.Gil));
        Assert.Contains(trial.Reviews, r => r.Contains("left for Five Thavnairian Onions", StringComparison.Ordinal) && r.Split(" left for ").Length > 2);
    }

    [Fact]
    public void Seeds_on_the_way_that_turn_cheap_are_bought_and_their_cross_is_dropped()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]) { Buys = Buying.ForThem };
        trial.Always = () => Exact(trial);
        var plan = trial.Start(WorldTrial.Onion, 10, CrossWayKind.Cheapest);
        trial.Visit();
        var before = Sowings(plan);
        var last = plan.Strategy.Crosses[plan.Target];
        var seeds = new[] { last.One, last.Other }.Where(plan.Strategy.Crosses.ContainsKey).ToList();
        output.WriteLine(string.Join(", ", seeds.Select(s => $"{GardenBooks.Name(Crops.Find(s)!.Seed)}: {plan.Weighed[s]:N0} each, {before.Count(g => g == s)} sowings")));

        // A little cheaper is no reason to change anything.
        void Price(double part) => seeds.ForEach(s => trial.World.Shops[Crops.Find(s)!.Seed] = trial.World.Shops[Crops.Find(s)!.Seed] with { Each = (long)Math.Max(1, plan.Weighed[s] * part) });
        Price(0.7);
        trial.Tick();
        Assert.Null(plan.News);
        Price(0.02);
        trial.Tick();
        output.WriteLine($"{plan.News?.Buys} of {plan.News?.Gives} to buy at {plan.News?.Each:N0}, {string.Join(" and ", seeds.Select(s => Sowings(plan).Count(g => g == s)))} sowings");
        Assert.InRange(plan.News!.Buys, 1, 60);
        var seed = plan.News.Gives;
        Assert.Contains(seed, seeds);
        Assert.True(Sowings(plan).Count(g => g == seed) < before.Count(g => g == seed));
        Tell(trial, plan);
        Assert.Contains(plan.Trips, t => t.Bought.Any(i => i.Item == Crops.Find(seed)!.Seed));

        // What was already bought for the crosses that are left out may stay over.
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, SpareAtMost: 8));
    }

    [Fact]
    public void The_last_things_a_plan_buys_need_no_garden()
    {
        // Leeks are cheaper on the market board than any way to grow them.
        var trial = new WorldTrial([[Deluxe]]) { Buys = Buying.ForThem };
        trial.Always = () => Exact(trial);
        var leeks = trial.Start(Crops.OfSeed(7752)!, 5);
        trial.Play(() => leeks.DoneAt is not null, daysAtMost: 2);
        Assert.Equal(1, trial.Trips);
        Assert.Equal(5, trial.World.Held(Crops.OfSeed(7752)!.Item));
        Assert.Equal(trial.World.Books.Spent, leeks.Trips.Sum(t => t.Gil));
        Assert.DoesNotContain(trial.Data.DecorProjects, p => p.PlanId is not null);
    }

    // Gardening and Shopping each have their own switch. Here the player only lets Shopping act for them.
    [Fact]
    public void Shopping_buys_for_a_player_who_gardens_by_hand()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]) { Buys = Buying.ForThem };
        trial.Settings.AutomaticGardening = false;
        trial.Always = () => Exact(trial);
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.Play(() => plan.DoneAt is not null, visit: () =>
        {
            // "Shop now" on the plan's page, once today's harvests are done.
            trial.VisitByHand();
            if (trial.Work.Supplies.Of(plan) is { ToBuy: > 0, Ripe.Count: 0 } stage && stage.Stage!.From <= trial.Time.Now.AddHours(12) && NextSupplies.Goes(plan))
            {
                trial.Trip([trial.Work.Supplies.ListOf(plan)!.Id]);
                trial.VisitByHand();
            }
        });
        output.WriteLine($"{trial.Days:0.0} days, {trial.Trips} trips, {trial.World.Books.Spent:N0} of {plan.Limits!.Gil:N0}");
        Assert.False(trial.Settings.AutomaticGardening);
        Assert.DoesNotContain(trial.World.Books.Lines, l => l.Who == QaWorldHands.Who && l.Deed != WorldDeed.Bought);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits.Gil, SpareAtMost: 8), QaWorldPlayer.Who);
        Assert.Equal(trial.World.Books.Spent, plan.Trips.Sum(t => t.Gil));
    }

    // Automatic shopping is off: the list is there all the same, and a round plants what it can and never waits for a trip.
    [Fact]
    public void Without_automatic_shopping_a_plan_only_keeps_its_list()
    {
        var trial = new WorldTrial([[Deluxe]]) { Buys = Buying.ForThem };
        trial.Shopping.On = false;
        trial.Always = () => Exact(trial);
        var plan = trial.Start(WorldTrial.Onion, 3);
        trial.Tick();
        Assert.False(trial.Work.Supplies.BuysFor(plan));
        Assert.NotEmpty(trial.Work.Supplies.Of(plan).Lines);
        for (var visit = 0; visit < 4; visit++)
        {
            trial.Visit();
            Assert.Null(trial.Shopping.Open);
        }

        Assert.Equal((0, 0), (trial.Trips, trial.World.Books.Spent));

        // It's turned on, and the plan does what the player chose for it.
        trial.Shopping.On = true;
        trial.Play(() => plan.DoneAt is not null);
        trial.Fine(new(WorldTrial.Onion.Item, 3, plan.Limits!.Gil, SpareAtMost: 2));
    }

    [Fact]
    public void A_paused_plan_buys_nothing_and_goes_on_where_it_was()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]) { Buys = Buying.ForThem };
        trial.Always = () => Exact(trial);
        var plan = trial.Start(WorldTrial.Onion, 5);
        trial.Visit();
        var spent = trial.World.Books.Spent;
        Assert.True(spent > 0);
        trial.Turn(plan);
        var until = trial.Time.Now.AddDays(10);
        trial.Play(() => trial.Time.Now >= until);
        Assert.Equal((true, spent), (plan.Paused, trial.World.Books.Spent));
        Assert.Empty(trial.Work.Supplies.Of(plan).Lines);

        // What it had bought stays kept for it.
        Assert.All(trial.World.Everything.Where(i => plan.Trips.SelectMany(t => t.Bought).Any(b => b.Item == i.Key)), i => Assert.Contains(trial.Data.DecorReservations, r => r.ItemId == i.Key));
        trial.Turn(plan);
        trial.Play(() => plan.DoneAt is not null);
        trial.Fine(new(WorldTrial.Onion.Item, 5, plan.Limits!.Gil, SpareAtMost: 2));
    }

    // The player closes Shopping's review and goes on without the trip. The gardens still get their water and are harvested.
    [Fact]
    public void A_round_can_go_on_without_its_trip()
    {
        var (without, reviews) = (0, 0);
        var trial = new WorldTrial([[Deluxe], [Oblong]]) { Buys = Buying.ForThem };
        trial.GoesWithout = () =>
        {
            without += reviews % 3 == 0 ? 0 : 1;
            return reviews++ % 3 != 0;
        };
        trial.Always = () =>
        {
            Assert.False(trial.Work.Rounds.Going);
            Exact(trial);
        };
        var plan = trial.Start(WorldTrial.Onion, 5);
        trial.Play(() => plan.DoneAt is not null);
        output.WriteLine($"{trial.Days:0.0} days, {trial.Trips} trips, {without} times without, {trial.World.Books.Spent:N0} of {plan.Limits!.Gil:N0}");
        Assert.True(without >= 4);

        // The second half of a patch is bought for before it's harvested.
        trial.Fine(new(WorldTrial.Onion.Item, 5, plan.Limits.Gil, SpareAtMost: 4));
    }

    // The crop each of a plan's sowings is for, apart from those that grow the wanted crop itself.
    private static List<int> Sowings(CrossUse plan) => [.. plan.Plantings.Where(p => !p.Grows).DistinctBy(p => (p.Home, p.Patch, p.Step, p.Gives)).Select(p => p.Gives)];

    // The list holds what the next stage lacks, and Shopping comes to the same number from what the player owns.
    private static void Exact(WorldTrial trial)
    {
        trial.Tick();
        foreach (var use in trial.Work.Plans.All.Where(NextSupplies.Goes))
        {
            var lines = trial.Work.Supplies.Of(use).Lines;
            var list = trial.Work.Supplies.ListOf(use);
            var written = trial.Data.Wishlist.Where(w => w.ProjectId == list?.Id).ToDictionary(w => w.ItemId, w => w.Quantity);
            Assert.Equal(lines.ToDictionary(l => l.Item, l => l.Quantity), written);
            foreach (var line in lines)
            {
                var others = trial.Data.DecorReservations.Where(r => r.ItemId == line.Item && r.ProjectId != list!.Id).Sum(r => r.Count);
                Assert.Equal(line.Buys, Math.Max(0, line.Quantity - Math.Max(0, trial.World.Everything.GetValueOrDefault(line.Item) - others)));
            }
        }
    }

    private void Tell(WorldTrial trial, CrossUse plan)
    {
        try
        {
            trial.Play(() => plan.DoneAt is not null);
        }
        finally
        {
            output.WriteLine($"{trial.Days:0.0} days, {trial.Trips} trips, {trial.World.Books.Spent:N0} spent of {plan.Limits?.Gil:N0}, asked {trial.Asked.Count} times, refused {trial.Refused}");
            output.WriteLine(string.Join("\n", trial.Reviews));
            output.WriteLine(string.Join("\n", trial.Asked));
            output.WriteLine(trial.Story(400));
        }
    }
}
#endif
