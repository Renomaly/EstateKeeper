#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// A round that broke off before a new crop got its first Fish Meal. The page said both that the bed was still to do and that
/// nothing was left, as Fish Meal alone is no reason to start a round (DalamudQA, 2027-01-02).
/// The same for a garden the player wants checked while nothing in it is due.
/// </summary>
public sealed class GardenLeftOverTests
{
    [Fact]
    public void A_first_fish_meal_that_was_left_over_can_still_be_given()
    {
        var trial = new WorldTrial([[WorldPatchKind.Deluxe]]);
        trial.Settings.GardeningFertilizes = true;
        trial.World.Give(TendPlan.Fertilizer, 1);
        var (home, now) = (trial.Homes[0], trial.Time.Now);
        var planter = (home.Garden ??= new()).Planter(PlanterKind.Deluxe, 1);
        var bed = planter.Beds[0];
        var crop = Crops.Find(49)!;
        bed.Plant(crop, Soils.Potting, now.AddMinutes(-10));
        bed.See(BedLook.Well, crop, now);
        foreach (var other in planter.Beds.Skip(1))
        {
            other.Clear(now);
        }

        // Without that round it waits until there's something else to do.
        Assert.Empty(trial.Work.Gardener.ToDo(home, null, now));

        Round round = new() { Home = home.Id, StartedAt = now.AddMinutes(-11), BrokeAt = now.AddMinutes(-9) };
        round.Steps.Add(new() { Kind = PlanterKind.Deluxe, Patch = 1, Bed = 1, Job = TendJob.Plant, Crop = crop.Id, Soil = Soils.Potting, Mark = RoundMark.Done, At = now.AddMinutes(-10) });
        round.Steps.Add(new() { Kind = PlanterKind.Deluxe, Patch = 1, Bed = 1, Job = TendJob.Fertilize, Crop = crop.Id, Mark = RoundMark.Begun, At = now.AddMinutes(-9), Had = 1 });
        trial.Data.Rounds = [round];
        Assert.Equal(RoundFate.Open, Assert.Single(trial.Work.Gardener.Broken(home)!.Beds).Fate);
        var step = Assert.Single(trial.Work.Gardener.ToDo(home, null, now));
        Assert.Equal((bed, TendJob.Fertilize), (step.Bed, step.Job));

        // Once the player has ended that round, it's over.
        round.Ended = true;
        Assert.Empty(trial.Work.Gardener.ToDo(home, null, now));
    }

    [Fact]
    public void A_garden_is_checked_when_the_player_asks_though_nothing_else_is_due()
    {
        var trial = new WorldTrial([[WorldPatchKind.Deluxe]]);
        trial.World.Give(8182, 1);
        trial.World.Give(Soils.Potting, 1);
        Assert.Equal(WorldReply.Done, trial.World.Plant(QaWorldPlayer.Who, trial.Bed(1, 1), 8182, GardenRules.PottingSoil));
        trial.Tick();
        var (home, gardener) = (trial.Homes[0], trial.Work.Gardener);
        gardener.Check(home.Garden!, check: true);
        gardener.Check(home.Garden!, check: false);
        Assert.Empty(gardener.ToDo(home, null, trial.Time.Now));

        gardener.Check(home.Garden!, check: true);
        var steps = gardener.ToDo(home, null, trial.Time.Now);
        Assert.Equal(8, steps.Count);
        Assert.All(steps, s => Assert.Equal(TendJob.Look, s.Job));
        home.Garden!.Rule = TendRule.LeaveAlone;
        Assert.Empty(gardener.ToDo(home, null, trial.Time.Now));
        home.Garden.Rule = null;

        // It looks at each bed and does nothing else. Then the check is over.
        var from = trial.World.Books.Lines.Count;
        trial.Visit();
        Assert.False(home.Garden.Checking);
        Assert.Empty(gardener.ToDo(home, null, trial.Time.Now));
        Assert.DoesNotContain(trial.World.Books.Lines.Skip(from), l => l.Deed is WorldDeed.Planted or WorldDeed.Refused);
        Assert.Equal(Crops.Find(49), home.Garden.Planters[0].Beds[0].Growing);
    }
}
#endif
