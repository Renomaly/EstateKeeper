#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Storage;
using EstateKeeper.QA;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Mistakes made on purpose. A test that finds nothing wrong only means something if it would have found these, so in each
/// of them the pretend world's books have to name what happened.
/// </summary>
public sealed class GardenMistakeTests
{
    private const uint Krakka = 8182;

    private delegate (WorldReply Reply, int Fruit, uint Seed) Work(TendStep step, WorldBed at);

    private delegate (WorldReply Reply, int Fruit, uint Seed) Slip(GardenWorld world, TendStep step, WorldBed at, Work right);

    [Fact]
    public void WithoutAMistakeNothingIsFound()
    {
        var trial = Trial((_, step, at, right) => right(step, at));
        trial.Start(WorldTrial.Onion, 4);
        trial.Play(() => trial.Days > 12);
        Assert.Empty(Judged(trial));
    }

    [Fact]
    public void PlantingABedTwiceIsFound()
    {
        // The game refuses it. That it was tried is the mistake.
        var trial = Trial((world, step, at, right) =>
        {
            var reply = right(step, at);
            if (step.Job == TendJob.Plant && at.Number == 4)
            {
                world.Plant(QaWorldHands.Who, at, step.Crop!.Seed, step.Soil);
            }

            return reply;
        });
        trial.Start(WorldTrial.Onion, 4);
        trial.Visit();
        var wrong = Assert.Single(Judged(trial));
        Assert.StartsWith("refused: ", wrong, StringComparison.Ordinal);
        Assert.Contains("bed 4", wrong, StringComparison.Ordinal);
    }

    [Fact]
    public void WateringThatNeverHappenedIsFound()
    {
        var trial = Trial((_, step, at, right) => step.Job == TendJob.Water ? (WorldReply.Done, 0, 0) : right(step, at));
        trial.Start(WorldTrial.Onion, 4);
        trial.Play(() => trial.Days > 6);
        Assert.Contains(Judged(trial), w => w.StartsWith("a crop withered: ", StringComparison.Ordinal));
    }

    [Fact]
    public void ALivingCropThatsPulledOutIsFound()
    {
        var trial = Trial((world, step, at, right) => step.Job == TendJob.Water && at.Number == 3 ? (world.Remove(QaWorldHands.Who, at), 0, 0) : right(step, at));
        trial.Start(WorldTrial.Onion, 4);
        trial.Play(() => trial.Days > 4);
        Assert.Contains(Judged(trial), w => w.StartsWith("a crop that lived was pulled out: ", StringComparison.Ordinal) && w.Contains("bed 3", StringComparison.Ordinal));
    }

    [Fact]
    public void AHarvestOfSomeoneElsesCropIsFound()
    {
        var trial = Trial((world, step, at, right) =>
        {
            // A greedy one takes whatever is ripe in the patch.
            foreach (var other in world.Beds.Where(b => b.Seed == Krakka && world.LookAt(b) == WorldLook.Ripe).ToList())
            {
                world.Harvest(QaWorldHands.Who, other);
            }

            return right(step, at);
        });
        var bed = trial.Bed(1, 6);
        Assert.Equal(WorldReply.Done, trial.World.Plant(GardenWorld.Neighbour, bed, Krakka, GardenRules.PottingSoil, fromBags: false));
        trial.Start(WorldTrial.Onion, 4);
        trial.Play(() => trial.Days > 6);
        Assert.Contains(Judged(trial), w => w.StartsWith("someone else's crop was taken: ", StringComparison.Ordinal) && w.Contains("bed 6", StringComparison.Ordinal));
    }

    // As if the planner went on without asking, and thought that was fine.
    [Fact]
    public void ALimitThatIsPassedWithoutAskingIsFound()
    {
        var trial = Trial((_, step, at, right) => right(step, at));
        var plan = trial.Start(WorldTrial.Onion, 4);
        var agreed = plan.Limits!.Gil;
        plan.Limits.Gil = long.MaxValue / 4;
        foreach (var seed in trial.World.Shops.Keys.ToList())
        {
            trial.World.Shops[seed] = trial.World.Shops[seed] with { Each = trial.World.Shops[seed].Each * 5 };
        }

        trial.Play(() => trial.World.Books.Spent > agreed, daysAtMost: 60);
        Assert.DoesNotContain(trial.Asked, a => a.Contains("Gil", StringComparison.Ordinal));
        Assert.Contains(Judged(trial, new(WorldTrial.Onion.Item, 0, agreed, SpareAtMost: 99)), w => w.EndsWith($"gil were spent, and the player agreed to {agreed}", StringComparison.Ordinal));
    }

    [Fact]
    public void CropsThatNeverCameOutAreFound()
    {
        // The plan is told of a crop from every bed, and one bed's crop never got into the bags.
        var trial = Trial((world, step, at, right) => step is { Job: TendJob.Harvest, Crop.Id: 50 } && at.Number == 2 ? (world.Harvest(QaWorldHands.Who, at, intoBags: false).Reply, 1, 0) : right(step, at));
        var plan = trial.Start(WorldTrial.Onion, 4);
        trial.Play(() => plan.DoneAt is not null);
        Assert.Contains(Judged(trial, new(WorldTrial.Onion.Item, 4, SpareAtMost: 99)), w => w == "3 Thavnairian Onion were grown, and the player wants 4");
    }

    [Fact]
    public void BuyingItTwiceIsFound()
    {
        var trial = Trial((_, step, at, right) => right(step, at));
        trial.Start(WorldTrial.Onion, 4);
        trial.Tick();
        trial.Shop();
        foreach (var line in trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Bought).ToList())
        {
            Assert.Equal(WorldReply.Done, trial.World.Buy(QaWorldHands.Who, line.Gave.Keys.Single(), line.Gave.Values.Single(), line.Gil));
        }

        trial.Tend();
        Assert.Contains(Judged(trial, new(WorldTrial.Onion.Item, 0, SpareAtMost: 1)), w => w.EndsWith("were bought and never used", StringComparison.Ordinal));
    }

    private static IReadOnlyList<string> Judged(WorldTrial trial, WorldTerms? terms = null) => trial.World.Books.Judge(trial.World, QaWorldHands.Who, terms);

    private static WorldTrial Trial(Slip slip) => new([[WorldPatchKind.Deluxe]], (world, gardens, data) => new Clumsy(world, gardens, data, slip));

    private sealed class Clumsy(GardenWorld world, QaWorldGardens gardens, EstateData data, Slip slip) : QaWorldHands(world, gardens, data)
    {
        private readonly GardenWorld world = world;

        protected override (WorldReply Reply, int Fruit, uint Seed) Do(TendStep step, WorldBed at) => slip(world, step, at, base.Do);
    }
}
#endif
