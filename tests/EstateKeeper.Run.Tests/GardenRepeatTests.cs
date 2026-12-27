#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;
using Xunit.Abstractions;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// "Repeat plan works the goal out anew" (specification approved by Renomaly, 2026-12-26): with today's prices and
/// supplies, and without counting what the first plan gave.
/// </summary>
public sealed class GardenRepeatTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_completed_plan_can_be_repeated(bool automatic, bool crops)
    {
        var trial = new WorldTrial([[WorldPatchKind.Deluxe]]);
        trial.Settings.AutomaticGardening = automatic;
        Action visit = automatic ? trial.Visit : () => trial.VisitByHand();
        var item = crops ? WorldTrial.Onion.Item : WorldTrial.Onion.Seed;
        var wanted = crops ? 10 : 3;
        var plan = trial.Start(WorldTrial.Onion, wanted, crops: crops);
        var first = trial.Play(() => plan.DoneAt is not null, visit: visit);
        trial.Fine();
        var had = trial.World.Held(item);
        Assert.InRange(had, wanted, 99);

        // What's left over doesn't have to be bought again, and what the first plan gave counts for nothing.
        var aim = trial.Work.Plans.Again(plan, trial.Time.Now);
        Assert.Equal((plan.Target, crops ? wanted : wanted + had, plan.Crops), (aim.Target, aim.Wanted, aim.Crops));
        var again = trial.Start(Crops.Find(aim.Target)!, aim.Wanted, crops: aim.Crops);
        Assert.Null(again.DoneAt);
        Assert.NotEqual(plan.Id, again.Id);
        Assert.Equal((0, 0), (again.Ready, again.Plantings.Count(p => p.PlantedAt is not null)));
        Assert.True(again.StartedAt > plan.DoneAt!.Value - TimeSpan.FromMinutes(1));
        var second = trial.Play(() => again.DoneAt is not null, visit: visit);
        trial.Fine();
        Assert.InRange(trial.World.Held(item), had + wanted, 99);
        output.WriteLine($"{first:0.0} days, and {second:0.0} when it's repeated, with {had} at first and {trial.World.Held(item)} at the end");
    }

    [Fact]
    public void It_is_worked_out_anew_from_todays_prices()
    {
        var trial = new WorldTrial([[WorldPatchKind.Deluxe]]);
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.Play(() => plan.DoneAt is not null, visit: trial.Visit);

        // The seeds have become as good as free, so nothing is crossed any more.
        trial.World.Shops[WorldTrial.Onion.Seed] = new WorldOffer(10);
        var again = trial.Start(WorldTrial.Onion, 10);
        output.WriteLine($"{plan.Way} {plan.Strategy.Key}, and then {again.Way} {again.Strategy.Key}");
        Assert.NotEmpty(plan.Strategy.Crosses);
        Assert.Empty(again.Strategy.Crosses);
    }
}
#endif
