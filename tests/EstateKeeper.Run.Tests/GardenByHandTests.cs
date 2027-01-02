#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Players who garden themselves, which is how everyone begins. They do what the pages say and nothing else, and EstateKeeper
/// never touches a bed. Then the ways between by hand and automatic, in the middle of everything.
/// </summary>
public sealed class GardenByHandTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const WorldPatchKind Oblong = WorldPatchKind.Oblong, Deluxe = WorldPatchKind.Deluxe;

    // They buy the next stage as soon as the page has it, and a lucky harvest may make it the last one.
    private const int OneStage = 14;

    private static readonly Crop Onion = WorldTrial.Onion;

    // An older save doesn't know the switch, and everything else that acts for the player has its own.
    [Fact]
    public void Automatic_gardening_is_off_until_its_notice_turns_it_on()
    {
        Assert.False(new Configuration().AutomaticGardening);
        Assert.False(Saved("""{ "Version": 1, "GardeningPlants": false }""").AutomaticGardening);
        foreach (var other in typeof(Configuration).GetProperties().Where(p => p.PropertyType == typeof(bool) && p.CanWrite && p.Name != nameof(Configuration.AutomaticGardening)))
        {
            Configuration all = new();
            other.SetValue(all, true);
            Assert.False(all.AutomaticGardening, other.Name);
        }

        // What it does is chosen while it's off, and kept, also after a restart.
        var trial = ByHand();
        (trial.Settings.GardeningPlants, trial.Settings.GardeningFertilizes, trial.Settings.GardeningStarts) = (false, true, TendStart.InYard);
        trial.Work.Gardener.TurnOn();
        Assert.True(trial.Settings.AutomaticGardening);
        trial.Settings.AutomaticGardening = false;
        var again = Saved(System.Text.Json.JsonSerializer.Serialize(trial.Settings));
        Assert.Equal((false, new(true, true, false, true), TendStart.InYard), (again.AutomaticGardening, again.GardeningChoices(), again.GardeningStarts));

        static Configuration Saved(string text) => System.Text.Json.JsonSerializer.Deserialize<Configuration>(text)!;
    }

    // The whole plan from the pages alone: what they say to buy, to water, to harvest and to plant, in that order.
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(8)]
    public void Ten_onions_grow_by_hand_and_EstateKeeper_touches_no_bed(int luck)
    {
        var trial = ByHand();
        if (luck > 0)
        {
            trial.World.Luck = GardenLuck.Rolled(luck);
        }

        var plan = trial.Start(Onion, 10);
        var nothing = 0;
        trial.Play(() => plan.DoneAt is not null, visit: () =>
        {
            nothing = trial.VisitByHand().Count > 0 ? 0 : nothing + 1;
            if (nothing == 14)
            {
                output.WriteLine(trial.Story(400));
                output.WriteLine(trial.Standing(plan));
                Assert.Fail("nothing happens for a week");
            }
        });
        output.WriteLine($"{trial.Days:0.0} days, {trial.Trips} trips, {trial.World.Books.Spent} of {plan.Limits!.Gil} gil, asked {trial.Asked.Count} times, stopped {trial.Forked.Count} times\n{trial.Story(400)}");
        Assert.False(trial.Settings.AutomaticGardening);
        Untouched(trial);
        Assert.InRange(trial.World.Held(Onion.Item), 10, 17);
        trial.Fine(new(Onion.Item, 10, plan.Limits.Gil, OneStage), QaWorldPlayer.Who);
    }

    [Fact]
    public void Nothing_is_left_to_do_after_the_tasks_were_done()
    {
        var trial = ByHand();
        trial.Start(Onion, 10);
        Assert.Equal(["Plant", "Plant"], trial.VisitByHand().Select(d => d.Split(' ')[0]));
        Assert.All(trial.Player.Tasks(trial.Work), t => Assert.True(t.Task.Done));
        Assert.Empty(trial.VisitByHand());
        Assert.Equal(2, trial.Player.Tasks(trial.Work).Count);
    }

    // A friend gives them the rest. EstateKeeper asks whether those count, and the plan is over if that's enough.
    [Fact]
    public void Crops_the_player_got_another_way_end_the_plan_when_they_count()
    {
        var trial = ByHand();
        var plan = trial.Start(Onion, 10);
        trial.Play(() => trial.Days >= 3, visit: () => trial.VisitByHand());
        trial.World.Give(Onion.Item, 4);
        Assert.Equal(4, Elsewhere());
        plan.Counted += 4;
        trial.Work.Plans.Changed(trial.Time.Now);
        Assert.Equal((0, null), (Elsewhere(), plan.DoneAt));
        Assert.Equal(4, plan.Ready);

        trial.World.Give(Onion.Item, 9);
        Assert.Equal(6, Elsewhere());
        plan.Counted += 6;
        trial.Work.Plans.Changed(trial.Time.Now);
        Assert.NotNull(plan.DoneAt);

        int Elsewhere() => trial.Work.Plans.Shares(trial.Time.Now).Plans[0].Progress.Elsewhere(trial.Work.Plans.Owned, trial.Data.Harvests, trial.Work.Plans.All);
    }

    // The onions a plan buys at its end are on its page, and no question about crops from elsewhere.
    [Fact]
    public void The_last_ones_are_bought_when_the_page_says_so()
    {
        var trial = ByHand();
        var choice = trial.Ways(Onion, 10);
        var way = choice.Best! with { Strategy = choice.Best!.Strategy.Copy() };
        way.Strategy.BuysLast = 2;
        var plan = trial.Start(Onion, 10, way, choice.Day);
        var bought = 0;
        trial.Always = () =>
        {
            var last = trial.Stage().GetValueOrDefault(Onion.Item);
            bought += last > 0 ? 1 : 0;
            Assert.InRange(last, 0, 2);
        };
        trial.Play(() => plan.DoneAt is not null, visit: () => trial.VisitByHand());
        Assert.InRange(trial.World.Books.Count(Onion.Item, WorldDeed.Bought).In, 0, 2);
        output.WriteLine($"on the page {bought} times\n{trial.Story(400)}");
        Untouched(trial);
    }

    // What Create growing plan says is what the plan says once it runs: its cost, its dates, its limit and its first supplies.
    [Theory]
    [InlineData(50, 10, true, false)]
    [InlineData(50, 10, false, false)]
    [InlineData(50, 10, true, true)]
    [InlineData(50, 25, true, false)]
    [InlineData(37, 12, true, false)]
    public void The_plan_says_the_same_before_and_after_its_start(int crop, int wanted, bool crops, bool gathers)
    {
        var trial = ByHand();
        trial.Gathers = gathers;
        var choice = trial.Ways(Crops.Find(crop)!, wanted, crops);
        foreach (var way in choice.All.Where(w => w is { Dates: not null, Works: true }))
        {
            var use = trial.Work.Plans.New(way, choice.Day, new(new(crop, wanted, crops), gathers), trial.Homes, trial.Time.Now);
            trial.Work.Plans.Begins(use, trial.Time.Now)().Apply();
            output.WriteLine($"{way.Kind}: {way.Spend} gil and {way.Dates!.Early:d MMM HH:mm} to {way.Dates.Late:d MMM HH:mm} before, {use.Costs} and {use.Early:d MMM HH:mm} to {use.Late:d MMM HH:mm} after, up to {use.Limits!.Gil}");
            GardenClock clock = new(trial.Time.Now, TimeZoneInfo.Utc);
            Assert.Equal((CrossPage.Near(way.Spend), clock.Between(way.Dates.Early, way.Dates.Late)), (CrossPage.Near(use.Costs ?? 0), clock.Between(use.Early!.Value, use.Late!.Value)));
            Assert.Equal(CrossLimits.Room(way.Spend), use.Limits.Gil);
        }
    }

    // They turn it on halfway through. It looks at every bed first, and then goes on with the plan.
    [Fact]
    public void Turned_on_halfway_it_looks_at_the_beds_first()
    {
        var trial = ByHand();
        var plan = trial.Start(Onion, 10);
        trial.Play(() => trial.Days >= 9, visit: () => trial.VisitByHand());
        Untouched(trial);

        // Something happened that it hasn't seen: a bed is empty that it takes for planted.
        var gone = trial.World.Beds.First(b => trial.World.LookAt(b) is WorldLook.Well or WorldLook.Wilting);
        trial.World.Remove(QaWorldPlayer.Who, gone);
        trial.Work.Gardener.TurnOn();
        for (var halves = 0; halves < 6 && trial.Work.Gardener.ToDo(trial.Homes[0], null, trial.Time.Now).Count == 0; halves++)
        {
            trial.Tick(12 * 3_600);
        }

        Assert.Equal(TendJob.Look, trial.Work.Gardener.ToDo(trial.Homes[0], null, trial.Time.Now)[0].Job);
        trial.Shop();
        trial.Tend();
        Assert.DoesNotContain(trial.World.Books.Lines, l => l.Who == QaWorldHands.Who && l.Deed == WorldDeed.Refused);
        trial.Play(() => plan.DoneAt is not null);
        trial.Fine(new(Onion.Item, 10, plan.Limits!.Gil, OneStage));
    }

    // Off in the middle of a round: it stops at once, what it did is written down, and the rest are tasks again.
    [Fact]
    public void Turned_off_in_the_middle_of_a_round_the_rest_are_tasks()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]);
        var plan = trial.Start(Onion, 10);
        trial.Tick();
        trial.Shop();
        trial.Work.Rounds.Start([.. trial.Homes.Select(h => h.Id)], trial.Time.Now);
        trial.Until(() => trial.Planted.Count >= 3);
        trial.Settings.AutomaticGardening = false;
        var planted = trial.Planted.Count;
        for (var n = 0; n < 120; n++)
        {
            trial.Tick();
        }

        Assert.InRange(trial.Planted.Count, planted, planted + 1);
        Assert.False(trial.Work.Gardener.Working);
        Assert.False(trial.Work.Rounds.Going);
        Assert.Equal(trial.Planted.Count, trial.Homes.SelectMany(h => h.Garden!.Planters).SelectMany(p => p.Beds).Count(b => b.Look == BedLook.Well));
        var tasks = trial.Player.Tasks(trial.Work).Where(t => !t.Task.Done).Select(t => t.Task).ToList();
        output.WriteLine(string.Join("\n", tasks.Select(t => $"{t.Title}, {t.Where}: {t.When.Words}")));

        // A temporary seed that stands is still to be planted for good.
        var lent = plan.Plantings.Where(p => p.PlantedAt is not null).Sum(p => p.Temporary.Count);
        Assert.Equal(14 - trial.Planted.Count + lent, tasks.Sum(t => t.Guide!.Beds.Count));

        // And the player goes on themselves.
        trial.Play(() => plan.DoneAt is not null, visit: () => trial.VisitByHand());
        trial.Fine(new(Onion.Item, 10, plan.Limits!.Gil, OneStage), QaWorldPlayer.Who, before: QaWorldHands.Who);
    }

    // Off between a harvest and its planting: the bed stays empty until the player plants it.
    [Fact]
    public void Turned_off_after_a_harvest_the_beds_stay_empty()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]);
        trial.Start(Onion, 10);
        trial.Play(() => trial.Work.Plans.Shares(trial.Time.Now).Plans[0].Progress.Growing is [var first, ..] && trial.Work.Plans.Shares(trial.Time.Now).Plans[0].Progress.ReadyAt(first) <= trial.Time.Now);
        var before = trial.World.Books.Lines.Count(l => l.Deed == WorldDeed.Harvested);
        trial.Shop();
        trial.Work.Rounds.Start([.. trial.Homes.Select(h => h.Id)], trial.Time.Now);
        trial.Until(() => trial.World.Books.Lines.Count(l => l.Deed == WorldDeed.Harvested) >= before + 4);
        trial.Settings.AutomaticGardening = false;
        var planted = trial.Planted.Count;
        trial.Tick(20 * 3_600);
        for (var n = 0; n < 60; n++)
        {
            trial.Tick();
        }

        Assert.InRange(trial.Planted.Count, planted, planted + 1);
        Assert.Contains(trial.Player.Tasks(trial.Work), t => t.Task is { Job: TendJob.Plant, Done: false });
    }

    // Planting switched off, and the rest on: it waters and harvests, and planting is the player's.
    [Fact]
    public void Without_planting_the_player_plants_and_it_does_the_rest()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]);
        trial.Settings.GardeningPlants = false;
        var plan = trial.Start(Onion, 10);
        trial.Play(() => plan.DoneAt is not null, visit: () =>
        {
            trial.Visit();
            trial.Player.Follow(trial.Work, leaves: t => t.Job != TendJob.Plant);
        });
        Assert.All(trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Planted), l => Assert.Equal(QaWorldPlayer.Who, l.Who));
        Assert.All(trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Harvested), l => Assert.Equal(QaWorldHands.Who, l.Who));
        Assert.InRange(trial.World.Held(Onion.Item), 10, 17);
        trial.Fine();
    }

    // They plant something else than the guide says. The plan goes on with what's in the beds, and pulls nothing out.
    [Fact]
    public void Something_else_in_the_beds_is_left_alone_and_the_plan_goes_on()
    {
        var trial = ByHand();
        var plan = trial.Start(Onion, 10);
        trial.Tick();
        trial.Shop(trial.Stage());
        var other = Crops.All.First(c => !c.PotOnly && plan.Strategy.Crosses.Values.All(r => r.One != c.Id && r.Other != c.Id) && !plan.Strategy.Crosses.ContainsKey(c.Id) && c.GrowHours < 130);
        trial.World.Give(other.Seed, 2);
        trial.World.Give(Soils.Potting, 2);
        var patch = trial.Homes[0].Garden!.Planters[0];
        trial.Player.Do(TendJob.Plant, patch, 1, other, Soils.Potting);
        trial.Player.Do(TendJob.Plant, patch, 2, other, Soils.Potting);
        trial.Work.Plans.Follow(trial.Time.Now, atOnce: true);
        trial.Play(() => trial.Days >= 5.4, visit: () => trial.VisitByHand());
        trial.Tick(3 * 3_600);
        trial.Player.Look();
        output.WriteLine(trial.Standing(plan));
        trial.Play(() => plan.DoneAt is not null, visit: () => trial.VisitByHand());
        output.WriteLine($"{trial.Days:0.0} days\n{trial.Story(400)}");
        Untouched(trial);
        trial.Fine(new(Onion.Item, 10, plan.Limits!.Gil, OneStage), QaWorldPlayer.Who);
    }

    // They stay away for four days, and everything withers. The page says what to clear, and the plan grows it again.
    [Fact]
    public void Crops_that_died_are_cleared_and_grown_again()
    {
        var trial = ByHand();
        var plan = trial.Start(Onion, 10);
        trial.Play(() => trial.Days >= 1, visit: () => trial.VisitByHand());
        trial.Tick(4 * 86_400);
        trial.Player.Look();
        output.WriteLine(trial.Standing(plan));
        Assert.Equal(["Remove 8 dead crops: now", "Remove 6 dead crops: now"], trial.Player.Tasks(trial.Work).Select(t => $"{t.Task.Title}: {t.Task.When.Words}"));
        trial.Play(() => plan.DoneAt is not null, visit: () => trial.VisitByHand());
        output.WriteLine($"{trial.Days:0.0} days\n{trial.Story(400)}");
        Untouched(trial);
        Assert.InRange(trial.World.Held(Onion.Item), 10, 17);
    }

    private static WorldTrial ByHand()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]);
        trial.Settings.AutomaticGardening = false;
        return trial;
    }

    private static void Untouched(WorldTrial trial) => Assert.DoesNotContain(trial.World.Books.Lines, l => l.Who == QaWorldHands.Who && l.Deed != WorldDeed.Bought);
}
#endif
