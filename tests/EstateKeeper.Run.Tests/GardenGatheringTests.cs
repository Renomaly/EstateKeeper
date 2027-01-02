#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Growing plans that have a pretend Gather &amp; Chill gather their seeds and soils: "EstateKeeper only starts and stops its
/// own list, and counts your bags itself", "when gathering stops early, the plan goes on with what's there and buys the rest
/// only if it may" (specification approved by Renomaly, 2026-12-26).
/// </summary>
public sealed class GardenGatheringTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const WorldPatchKind Oblong = WorldPatchKind.Oblong, Deluxe = WorldPatchKind.Deluxe;

    [Fact]
    public void A_round_gathers_shops_and_plants_until_the_plan_is_done()
    {
        var trial = Trial();
        var plan = trial.Start(WorldTrial.Onion, 10);
        Tell(trial, plan);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, SpareAtMost: 2));
        Assert.NotEmpty(trial.Gathered);
        Assert.All(trial.Gathered, g => Assert.Contains("Done", g, StringComparison.Ordinal));
        Assert.Equal(trial.Gathered.Count, trial.Gatherer.Jobs);

        // What can be gathered was never bought.
        var bought = trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Bought).SelectMany(l => l.Gave.Keys).ToHashSet();
        Assert.DoesNotContain(bought, i => trial.World.Shops[i].Gathered);
        Assert.False(plan.FellShort);
    }

    [Fact]
    public void What_is_missing_when_it_gives_up_is_bought()
    {
        var trial = Trial();
        trial.Gatherer.Behave("gives up 5");
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.OnTheHunt = () =>
        {
            if (!trial.Work.Gathering.Going)
            {
                trial.Gatherer.Behave("gives up 5");
            }
        };
        Tell(trial, plan);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, SpareAtMost: 2));
        Assert.Contains(trial.Gathered, g => g.Contains("Short", StringComparison.Ordinal));
        Assert.Contains(trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Bought).SelectMany(l => l.Gave.Keys), i => trial.World.Shops[i].Gathered);
    }

    [Fact]
    public void A_plan_that_may_not_buy_goes_on_with_what_was_gathered()
    {
        var trial = Trial(Buying.Nothing);
        var plan = trial.Start(Straight, 40, CrossWayKind.Balanced);
        trial.Gatherer.Behave("gives up 2");
        trial.OnTheHunt = () =>
        {
            if (!trial.Work.Gathering.Going)
            {
                trial.Gatherer.Behave("gives up 2");
            }
        };
        Tell(trial, plan);
        Assert.Equal(0, trial.World.Books.Spent);
        Assert.Contains(trial.Gathered, g => g.Contains("Short", StringComparison.Ordinal));
        trial.Fine(new(Straight.Item, 40, 0, SpareAtMost: 2));
    }

    [Theory]
    [InlineData("busy", 0)]
    [InlineData("gone", 0)]
    [InlineData("gone 7", 7)]
    [InlineData("silent", 0)]
    public void When_it_cannot_gather_the_rest_is_bought_and_the_round_goes_on(string mood, int came)
    {
        var trial = Trial();
        var plan = trial.Start(WorldTrial.Onion, 10);
        Assert.Null(trial.Gatherer.Behave(mood));
        trial.Visit();
        output.WriteLine($"{trial.Work.Gathering.Refused}\n{string.Join("\n", trial.Gathered.Concat(trial.Reviews))}\n{trial.Story()}");
        Assert.Equal(came, trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Gathered).Sum(l => l.Gave.Values.Sum()));
        Assert.Single(trial.Reviews);
        Assert.NotEmpty(trial.Planted);
        Assert.Empty(trial.Asked);
        Assert.Null(plan.Asks);

        // The next stage is gathered again, once it can be.
        Assert.False(plan.FellShort);
        trial.Gatherer.Behave("works");
        Tell(trial, plan);
        Assert.Contains(trial.Gathered, g => g.Contains("Done", StringComparison.Ordinal));
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, SpareAtMost: 2));
    }

    [Theory]
    [InlineData("busy")]
    [InlineData("gone")]
    public void Without_shopping_the_plan_waits_and_the_next_round_tries_again(string mood)
    {
        var trial = Trial(Buying.Nothing);
        var plan = trial.Start(Straight, 40, CrossWayKind.Balanced);
        trial.Gatherer.Behave(mood);
        trial.Visit();
        Assert.Empty(trial.Planted);
        Assert.True(mood == "gone" ? trial.Work.Gathering.Missing is not null : trial.Work.Gathering.Refused is not null);
        trial.Gatherer.Behave("works");
        trial.Visit();
        Assert.NotEmpty(trial.Planted);
        Tell(trial, plan);
    }

    [Fact]
    public void Someone_else_s_job_is_never_stopped()
    {
        var trial = Trial();
        trial.Start(WorldTrial.Onion, 10);
        var item = trial.World.Shops.First(s => s.Value.Gathered).Key;
        var (job, _) = trial.Gatherer.Start([new(item, 999)]);
        trial.Visit();
        Assert.NotNull(trial.Work.Gathering.Refused);
        Assert.Equal(GathererState.Running, trial.Gatherer.Look(job!.Value)!.Value.State);
        trial.Work.Gathering.Stop(trial.Time.Now);
        trial.Work.Gathering.LeaveOff();
        Assert.Equal(GathererState.Running, trial.Gatherer.Look(job.Value)!.Value.State);
    }

    [Fact]
    public void The_player_stops_it_and_keeps_what_came()
    {
        var trial = Trial();
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.OnTheHunt = () =>
        {
            if (trial.Work.Gathering.Order is { Got: >= 6, End: null, Stopping: false })
            {
                trial.Work.Rounds.GoOn(trial.Time.Now);
            }
        };
        trial.Visit();
        output.WriteLine(string.Join("\n", trial.Gathered.Concat(trial.Reviews)));
        Assert.Contains("Stopped", trial.Gathered[0], StringComparison.Ordinal);
        Assert.False(trial.Gatherer.Works);
        Assert.Equal(6, trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Gathered).Sum(l => l.Gave.Values.Sum()));

        // The rest came from the shops, and everything was planted.
        Assert.Single(trial.Reviews);
        Assert.NotEmpty(trial.Planted);
        Assert.Null(plan.Asks);
    }

    [Theory]
    [InlineData("paused")]
    [InlineData("stopped")]
    [InlineData("by hand")]
    public void Nothing_is_gathered_for_a_plan_that_no_longer_wants_it(string what)
    {
        var trial = Trial();
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.Tick();
        Assert.True(trial.Work.Gathering.Start([plan], trial.Time.Now));
        trial.Until(() => trial.Work.Gathering.Order?.Got >= 3, 40_000);
        switch (what)
        {
            case "paused":
                plan.Paused = true;
                break;
            case "stopped":
                trial.Work.Plans.Put([], trial.Time.Now);
                break;
            default:
                plan.GathersForMe = false;
                break;
        }

        trial.Until(() => !trial.Work.Gathering.Going, 300);
        Assert.Equal((GatherEnd.Stopped, false), (trial.Work.Gathering.Order!.End, trial.Gatherer.Works));

        // Nothing ended early for the plan: it's gathered for again once it goes on.
        Assert.Null(plan.GatherOver);
        plan.Paused = false;
        trial.Tick();
        Assert.Equal(what == "paused", trial.Work.Gathering.Lacks(plan).Count > 0);
    }

    // The list of the round's stops says "after gathering" or "after shopping" by this.
    [Fact]
    public void A_stop_waits_for_gathering_until_that_has_ended()
    {
        var trial = Trial();
        trial.Start(WorldTrial.Onion, 10);
        trial.Tick();
        var supplies = trial.Work.Supplies;
        var home = trial.Homes.First(h => supplies.BringsTo(h.Id) > 0).Id;
        Assert.True(supplies.GathersFor(home));
        trial.Work.Rounds.Start([.. trial.Homes.Select(h => h.Id)], trial.Time.Now);
        trial.Until(() => trial.Work.Gathering.Order?.Got >= 2, 40_000);
        Assert.Equal((true, true), (supplies.BringsTo(home) > 0, supplies.GathersFor(home)));

        // What's still missing is bought now.
        trial.Work.Gathering.Stop(trial.Time.Now);
        trial.Until(() => trial.Work.Rounds.Tour?.Phase != TourPhase.Gathers, 300);
        Assert.Equal((TourPhase.Shops, true, false), (trial.Work.Rounds.Tour!.Phase, supplies.BringsTo(home) > 0, supplies.GathersFor(home)));
        trial.Work.Rounds.End(trial.Time.Now);

        // Without the plugin the next round would only shop.
        trial.Gatherer.Behave("gone");
        Assert.False(supplies.GathersFor(home));
    }

    [Fact]
    public void Full_bags_end_it_and_the_plan_goes_on()
    {
        var trial = Trial();
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.World.Room = 1;
        trial.OnTheHunt = () => trial.World.Room = trial.Work.Gathering.Going ? trial.World.Room : 100;
        trial.Visit();
        output.WriteLine(string.Join("\n", trial.Gathered.Concat(trial.Reviews)));
        Assert.Contains("Short", trial.Gathered[0], StringComparison.Ordinal);
        Tell(trial, plan);
    }

    [Fact]
    public void After_a_restart_it_is_counted_afresh_and_nothing_is_gathered_twice()
    {
        var trial = Trial();
        trial.Start(WorldTrial.Onion, 10);
        trial.Tick();
        var wanted = trial.Work.Gathering.Lacks(trial.Work.Plans.All[0]).Sum(l => l.Count);
        trial.Work.Rounds.Start([.. trial.Homes.Select(h => h.Id)], trial.Time.Now);
        trial.Until(() => trial.Work.Gathering.Order?.Got >= 5, 40_000);

        // The game crashed: EstateKeeper no longer knows about its order. Gather & Chill is gone with it.
        trial.Gatherer.Behave("gone");
        trial.Restart();
        trial.Gatherer.Behave("works");
        trial.Tick();
        Assert.Equal(wanted - 5, trial.Work.Gathering.Lacks(trial.Work.Plans.All[0]).Sum(l => l.Count));
        Assert.False(trial.Work.Gathering.Going);
        trial.Visit();
        Assert.Equal(wanted, trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Gathered).Sum(l => l.Gave.Values.Sum()));
    }

    [Fact]
    public void Someone_who_gardens_by_hand_presses_gather_now()
    {
        var trial = Trial(Buying.WhatsNext);
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.Play(() => plan.DoneAt is not null, visit: () =>
        {
            trial.Tick();
            if (trial.Work.Gathering.Lacks(plan).Count > 0)
            {
                Assert.True(trial.Work.Gathering.Start([plan], trial.Time.Now), trial.Work.Gathering.Refused);
                trial.Hunt();
            }

            trial.VisitByHand();
        });
        output.WriteLine($"{trial.Days:0.0} days, {trial.World.Books.Spent:N0} spent\n{string.Join("\n", trial.Gathered)}");
        Assert.NotEmpty(trial.Gathered);
        Assert.DoesNotContain(trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Bought).SelectMany(l => l.Gave.Keys), i => trial.World.Shops[i].Gathered);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, SpareAtMost: 8), QaWorldPlayer.Who);
    }

    [Fact]
    public void Two_plans_are_gathered_for_in_one_job()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong], [Deluxe]]) { Buys = Buying.ForThem, Gathers = true, ForMe = true };
        var onions = trial.Start(WorldTrial.Onion, 4);
        var second = trial.Start(Crops.OfSeed(7756)!, 5);
        trial.Play(() => trial.Work.Plans.All.All(u => u.DoneAt is not null));
        output.WriteLine($"{trial.Days:0.0} days\n{string.Join("\n", trial.Gathered.Concat(trial.Reviews))}");
        Assert.NotEmpty(trial.Gathered);
        Assert.DoesNotContain(trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Bought).SelectMany(l => l.Gave.Keys), i => trial.World.Shops[i].Gathered);
        trial.Fine(new(WorldTrial.Onion.Item, 4, onions.Limits!.Gil + second.Limits!.Gil, SpareAtMost: 3));
    }

    // One of the crops whose seeds are gathered, which nobody has to cross for.
    private static Crop Straight => Crops.OfSeed(7715)!;

    private static WorldTrial Trial(Buying buys = Buying.ForThem) => new([[Deluxe], [Oblong]]) { Buys = buys, Gathers = true, ForMe = true };

    private void Tell(WorldTrial trial, CrossUse plan)
    {
        try
        {
            trial.Play(() => plan.DoneAt is not null);
        }
        finally
        {
            output.WriteLine($"{trial.Days:0.0} days, {trial.Trips} trips, {trial.World.Books.Spent:N0} spent of {plan.Limits?.Gil:N0}, asked {trial.Asked.Count} times, refused {trial.Refused}");
            output.WriteLine(string.Join("\n", trial.Gathered));
            output.WriteLine(string.Join("\n", trial.Reviews));
            output.WriteLine(string.Join("\n", trial.Asked));
            output.WriteLine(trial.Story(200));
        }
    }
}
#endif
