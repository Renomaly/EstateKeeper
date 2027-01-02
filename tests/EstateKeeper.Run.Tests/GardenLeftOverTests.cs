#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// A round that broke off before a new crop got its first Fish Meal. The page said both that the bed was still to do and that
/// nothing was left, as Fish Meal alone is no reason to start a round (DalamudQA, 2027-01-02).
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
}
#endif
