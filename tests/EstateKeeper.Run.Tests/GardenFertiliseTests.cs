#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>"EstateKeeper should Fertilise as well" (Renomaly, 2026-12-27): plans that count on Fish Meal, automatic and by hand.</summary>
public sealed class GardenFertiliseTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly Crop Onion = WorldTrial.Onion;

    // The whole plan with one Fish Meal for each crop whenever someone's there anyhow.
    [Theory]
    [InlineData(true, Buying.WhatsNext)]
    [InlineData(true, Buying.ForThem)]
    [InlineData(false, Buying.WhatsNext)]
    public void Ten_onions_grow_with_fish_meal(bool automatic, object buys)
    {
        WorldTrial trial = new([[WorldPatchKind.Deluxe], [WorldPatchKind.Oblong]]) { Feeds = automatic ? CrossFeeding.Worth : CrossFeeding.Daily, Buys = (Buying)buys };
        trial.Settings.AutomaticGardening = automatic;
        var plan = trial.Start(Onion, 10);
        Assert.Equal(CrossFeeding.Daily, plan.Strategy.Feeds);
        var expects = plan.Plantings.Sum(p => p.Meals * p.Beds.Count);
        trial.Play(() => plan.DoneAt is not null, visit: automatic ? null : () => trial.VisitByHand());
        var fed = Fed(trial);
        output.WriteLine($"{trial.Days:0.0} days, {fed.Count} Fish Meal of about {expects}, {trial.World.Held(TendPlan.Fertilizer)} left, {trial.Trips} trips, {trial.World.Books.Spent} of {plan.Limits!.Gil} gil, asked {trial.Asked.Count} times\n{trial.Story(80)}");
        Assert.InRange(fed.Count, expects / 2, expects * 2);

        // Nothing is left over but what a harvest that came sooner made unnecessary.
        Assert.InRange(trial.World.Held(TendPlan.Fertilizer), 0, 40);
        Assert.All(fed.GroupBy(f => (f.Where, f.At.Date)), g => Assert.Single(g));
        Assert.Equal(fed.Count, plan.Plantings.Sum(p => p.Fed.Values.Sum()));
        Assert.InRange(trial.World.Held(Onion.Item), 10, 17);
        trial.Fine(new(Onion.Item, 10, plan.Limits.Gil, 14), automatic ? QaWorldHands.Who : QaWorldPlayer.Who);
    }

    // Ten for each crop in its first hours, when they save the most.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ten_go_in_right_after_planting(bool automatic)
    {
        WorldTrial trial = new([[WorldPatchKind.Deluxe]]) { Feeds = CrossFeeding.Start };
        trial.Settings.AutomaticGardening = automatic;
        var plan = trial.Start(Onion, 3);
        Assert.Equal(CrossFeeding.Start, plan.Strategy.Feeds);
        Action visit = automatic ? trial.Visit : () => trial.VisitByHand();
        visit();
        var beds = trial.Planted.DistinctBy(p => p.Where).Count();
        Assert.Equal(beds, Fed(trial).Count);
        for (var hour = 0; hour < 12; hour++)
        {
            trial.Tick(3_700);
            visit();
        }

        Assert.All(Fed(trial).GroupBy(f => f.Where), g => Assert.Equal(FishMeal.AtStart, g.Count()));
        Assert.Equal(beds, Fed(trial).DistinctBy(f => f.Where).Count());

        // Nobody has to come for it after that.
        Assert.DoesNotContain(trial.Player.Tasks(trial.Work), t => t.Task is { Job: TendJob.Fertilize, Done: false });
        trial.Fine(null, automatic ? QaWorldHands.Who : QaWorldPlayer.Who);
    }

    // The player can choose otherwise while it grows, and nothing changes it back.
    [Fact]
    public void The_choice_can_be_changed_while_the_plan_grows()
    {
        WorldTrial trial = new([[WorldPatchKind.Deluxe], [WorldPatchKind.Oblong]]) { Feeds = CrossFeeding.Worth };
        var plan = trial.Start(Onion, 10);
        trial.Play(() => trial.Days >= 6);
        var before = Fed(trial).Count;
        Assert.True(before > 0);
        plan.Feed(CrossFeeding.None);
        trial.Work.Plans.Changed(trial.Time.Now);
        trial.Play(() => trial.Days >= 25);
        Assert.Equal(before, Fed(trial).Count);
        Assert.Equal((CrossFeeding.None, 0), (plan.Strategy.Feeds, plan.Plantings.Where(p => p.PlantedAt is null).Sum(p => p.Meals)));
        plan.Feed(CrossFeeding.Daily);
        trial.Work.Plans.Changed(trial.Time.Now);
        trial.Play(() => trial.Days >= 32);
        Assert.True(Fed(trial).Count > before);
        Assert.Equal(CrossFeeding.Daily, plan.Strategy.Feeds);
        trial.Fine(null, QaWorldHands.Who);
    }

    // With the switch off EstateKeeper leaves it to the player, and a plan without it uses none.
    [Fact]
    public void Nothing_is_fertilised_that_the_player_didnt_ask_for()
    {
        WorldTrial trial = new([[WorldPatchKind.Deluxe], [WorldPatchKind.Oblong]]) { Feeds = CrossFeeding.Daily };
        trial.Settings.GardeningFertilizes = false;
        trial.Start(Onion, 10);
        var tasks = 0;
        trial.Always = () => tasks += trial.Player.Tasks(trial.Work).Count(t => t.Task is { Job: TendJob.Fertilize, Done: false });
        trial.Play(() => trial.Days >= 6);
        Assert.Empty(Fed(trial));
        Assert.True(tasks > 0);

        trial = new([[WorldPatchKind.Deluxe], [WorldPatchKind.Oblong]]);
        trial.World.Give(TendPlan.Fertilizer, 99);
        trial.Start(Onion, 10);
        trial.Play(() => trial.Days >= 6);
        Assert.Empty(Fed(trial));
    }

    private static List<WorldLine> Fed(WorldTrial trial) => [.. trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Fertilized)];
}
#endif
