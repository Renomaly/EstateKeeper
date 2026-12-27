#if QA_BUILD
using System.Text.Json;
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Things happen in the gardens that EstateKeeper doesn't see: a watering, a harvest, a bed that's planted again. The
/// player sets each one right on the bed's page, takes it back, or has the garden checked. The plan goes on from there.
/// </summary>
public sealed class GardenCorrectionTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string Player = QaWorldPlayer.Who;

    private const WorldPatchKind Oblong = WorldPatchKind.Oblong, Deluxe = WorldPatchKind.Deluxe;

    private static readonly Crop Onion = WorldTrial.Onion;

    // What EstateKeeper knows about the beds, the harvests and what the plan has done. What comes next is worked out from it.
    private static string Known(WorldTrial trial) => JsonSerializer.Serialize(new
    {
        Beds = trial.Homes.Select(h => h.Garden!.Planters),
        Done = trial.Work.Plans.All.Select(u => new { u.Grown, Plantings = u.Plantings.Where(p => p.PlantedAt is not null).Select(p => new { p.Crop, p.Beds, p.PlantedAt, p.HarvestedAt, p.Got, p.Tried }) }),
        Harvests = trial.Data.Harvests?.Latest ?? [],
        Crosses = trial.Data.Harvests?.Crosses ?? [],
    });

    private static Bed BedOf(WorldTrial trial, int number, int home = 1) => trial.Homes[home - 1].Garden!.Planters[0].Beds[number - 1];

    private static BedReading Reading(WorldTrial trial, int number) => BedReading.Of(BedOf(trial, number), trial.Time.Now);

    // The player says something, and it's as it should be. Then they take it back, and it's as it was.
    private static void ThereAndBack(WorldTrial trial, Func<GardenCorrections, OwnRecord?> what, Action right)
    {
        var before = Known(trial);
        var record = trial.Work.Plans.Correct(what);
        Assert.NotNull(record);
        right();
        Assert.True(trial.Work.Plans.Undo(record));
        Assert.Equal(before, Known(trial));
        Assert.DoesNotContain(record, trial.Work.Plans.Records);
        Assert.NotNull(trial.Work.Plans.Correct(what));
        right();
    }

    // The player harvests a bed without EstateKeeper, and remembers what came out.
    private static MissedHarvest Harvest(WorldTrial trial, int home, int number, Crop? next = null)
    {
        var bed = trial.Bed(home, number);
        var crop = Crops.OfSeed(bed.Seed)!;
        var (reply, fruit, seed) = trial.World.Harvest(Player, bed);
        Assert.Equal(WorldReply.Done, reply);
        return new(crop, trial.Time.Now, fruit, Crops.OfSeed(seed)?.Id ?? 0, next);
    }

    private static void Ripe(WorldTrial trial, int home = 1) =>
        trial.Play(() => trial.World.Homes[home - 1].Patches[0].Beds.All(b => trial.World.LookAt(b) == WorldLook.Ripe), visit: () =>
        {
            // They only water, so everything is ripe at the same time.
            trial.Settings.GardeningHarvests = trial.Days < 1;
            trial.Visit();
        });

    [Fact]
    public void A_watering_nobody_saw_is_set_right_and_taken_back()
    {
        var trial = new WorldTrial([[Deluxe]]);
        trial.Start(Onion, 10);
        trial.Visit();
        while (trial.Work.Gardener.ToDo(trial.Homes[0], null, trial.Time.Now).All(s => s.Job != TendJob.Water))
        {
            trial.Tick(3_600);
        }

        Assert.InRange(trial.Days, 0.7, 2.5);
        for (var number = 1; number <= 8; number++)
        {
            trial.World.Water(Player, trial.Bed(1, number));
        }

        var garden = trial.Homes[0].Garden!;
        ThereAndBack(trial, c => c.Watered(trial.Homes[0], garden.Planters[0].Beds), () =>
        {
            Assert.Empty(trial.Work.Gardener.ToDo(trial.Homes[0], null, trial.Time.Now));
            Assert.All(garden.Planters[0].Beds, b => Assert.Equal(trial.Time.Now, b.WateredAt));
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void A_harvest_nobody_saw_is_set_right_and_the_plan_goes_on(int luck)
    {
        var trial = new WorldTrial([[Deluxe]]);
        trial.World.Luck = GardenLuck.Rolled(luck);
        var plan = trial.Start(Onion, 10);
        Ripe(trial);
        trial.Settings.GardeningHarvests = true;
        var home = trial.Homes[0];
        var patch = home.Garden!.Planters[0];
        var seeds = 0;
        for (var number = 1; number <= 8; number++)
        {
            var missed = Harvest(trial, 1, number);
            seeds += missed.Seed == 0 ? 0 : 1;
            Assert.Contains(Reading(trial, number).State, new[] { BedState.Ready, BedState.Stays });
            ThereAndBack(trial, c => c.Harvested(home, patch, patch.Beds[number - 1], missed), () => Assert.Equal(BedState.Empty, Reading(trial, number).State));
        }

        // All of it counts for the plan, and it plants what comes next.
        var first = plan.Plantings.Where(p => p.PlantedAt is not null).ToList();
        Assert.All(first, p => Assert.NotNull(p.HarvestedAt));
        Assert.Equal((seeds, true), (first.Sum(p => p.Got ?? 0), plan.News is not null));
        Assert.All(trial.Data.Harvests!.Latest[0].Each, e => Assert.True(e.Yours));
        Assert.False(trial.Work.Plans.Thinking);

        // They also took the crops that were to stay for the next cross, whose seeds and soils were there already.
        End(trial, plan, spare: 16);
    }

    [Fact]
    public void A_bed_that_was_planted_again_is_set_right_and_the_plan_goes_on()
    {
        var trial = new WorldTrial([[Deluxe]]);
        var plan = trial.Start(Onion, 10);
        Ripe(trial);
        trial.Settings.GardeningHarvests = true;
        var home = trial.Homes[0];
        var patch = home.Garden!.Planters[0];

        // The player harvests bed 3 and plants something of their own there.
        var own = Crops.OfSeed(8182)!;
        trial.World.Give(8182, 1);
        trial.World.Give(GardenRules.PottingSoil, 1);
        var missed = Harvest(trial, 1, 3, own);
        Assert.Equal(WorldReply.Done, trial.World.Plant(Player, trial.Bed(1, 3), 8182, GardenRules.PottingSoil));
        ThereAndBack(trial, c => c.Harvested(home, patch, patch.Beds[2], missed), () =>
        {
            Assert.Equal((own, BedState.Growing), (patch.Beds[2].Growing, Reading(trial, 3).State));
            Assert.Equal((3, true), (trial.Data.Harvests!.Latest[0].Each[0].Bed, trial.Data.Harvests.Latest[0].Each[0].Yours));
        });

        // The plan leaves it alone until it's harvested, and gets there all the same.
        End(trial, plan, spare: 12);
        Assert.DoesNotContain(trial.World.Books.Lines, l => l.Deed == WorldDeed.Removed && l.Who == QaWorldHands.Who && l.Where == trial.Bed(1, 3).ToString());
    }

    [Fact]
    public void A_week_on_another_computer_is_set_right_bed_by_bed()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]);
        trial.World.Luck = GardenLuck.Rolled(2);
        var plan = trial.Start(Onion, 10);
        trial.Play(() => trial.Days >= 4);

        // Nobody opens EstateKeeper here for a week, and the player goes on by its last list.
        var beds = trial.Homes.SelectMany((h, n) => h.Garden!.Planters[0].Beds.Select(b => (Home: h, Patch: h.Garden.Planters[0], Known: b, Bed: trial.Bed(n + 1, b.Number)))).ToList();
        Dictionary<Bed, MissedHarvest> harvests = [];
        for (var day = 0; day < 14; day++)
        {
            trial.Time.MoveOn(TimeSpan.FromHours(12));
            foreach (var (home, patch, known, bed) in beds)
            {
                if (trial.World.LookAt(bed) == WorldLook.Ripe)
                {
                    var crop = Crops.OfSeed(bed.Seed)!;
                    var (_, fruit, seed) = trial.World.Harvest(Player, bed);
                    harvests[known] = new(crop, trial.Time.Now, fruit, Crops.OfSeed(seed)?.Id ?? 0);
                }
                else if (trial.World.LookAt(bed) is WorldLook.Well or WorldLook.Wilting)
                {
                    trial.World.Water(Player, bed);
                }
            }
        }

        Assert.NotEmpty(harvests);
        foreach (var (home, patch, known, bed) in beds)
        {
            if (harvests.TryGetValue(known, out var missed))
            {
                trial.Work.Plans.Correct(c => c.Harvested(home, patch, known, missed));
            }
            else if (known.Look != BedLook.Empty)
            {
                trial.Work.Plans.Correct(c => c.Watered(home, [known]));
            }
        }

        Assert.All(beds, b => Assert.Equal(b.Bed.Seed, b.Known.Growing?.Seed ?? 0));
        Assert.Equal(harvests.Values.Sum(h => h.Seed == 0 ? 0 : 1), trial.Data.Harvests!.Latest.SelectMany(h => h.Each).Count(e => e.Seed != 0 && e.Yours));

        // They also took the crops that were to stay for the next cross, whose seeds were there already.
        End(trial, plan, spare: 16);
    }

    [Fact]
    public void The_right_numbers_replace_the_wrong_ones()
    {
        // EstateKeeper is told of one onion more than came out of bed 2.
        var trial = new WorldTrial([[Deluxe]]);
        var plan = trial.Start(Onion, 8);
        trial.Play(() => plan.DoneAt is not null);
        var harvest = trial.Data.Harvests!.Latest[0];
        var (home, patch) = (trial.Homes[0], trial.Homes[0].Garden!.Planters[0]);
        var (grown, each) = (plan.Grown, harvest.Each.First(e => e.Crop == Onion.Id));
        for (var n = 0; plan.Ready >= plan.Wanted; n++)
        {
            Assert.NotNull(trial.Work.Plans.Correct(c => c.Received(home, patch, harvest.Each.Where(e => e.Crop == Onion.Id).ElementAt(n), 0, 0)));
        }

        // Fewer than they wanted, so it isn't done after all. Taken back, it is.
        Assert.Null(plan.DoneAt);
        Assert.Contains(plan.Plantings, p => p.PlantedAt is null);
        foreach (var record in trial.Work.Plans.Records.ToList())
        {
            Assert.True(trial.Work.Plans.Undo(record));
        }

        Assert.Equal((grown, true), (plan.Grown, plan.DoneAt is not null));
        Assert.Equal(1, each.Crops);
        Assert.Contains(harvest.Each, e => !e.Yours);
    }

    // Nothing is bought or planted before every bed has been seen, whoever gardens.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_garden_is_checked_before_anything_is_bought_or_planted(bool automatic)
    {
        var trial = new WorldTrial([[Deluxe]]);
        trial.Settings.AutomaticGardening = automatic;
        var plan = trial.Start(Onion, 10);
        trial.Tick();
        var home = trial.Homes[0];
        Assert.NotEmpty(trial.Work.Supplies.StageOf(plan, trial.Work.Plans.Shares(trial.Time.Now), trial.Time.Now)!.Items);

        // Someone else has planted bed 5 by now.
        Assert.Equal(WorldReply.Done, trial.World.Plant(GardenWorld.Neighbour, trial.Bed(1, 5), 8182, GardenRules.PottingSoil, fromBags: false));
        trial.Work.Gardener.Check(home.Garden!, check: true);
        Assert.True(home.Garden!.Checking);
        Assert.Empty(trial.Work.Supplies.StageOf(plan, trial.Work.Plans.Shares(trial.Time.Now), trial.Time.Now)!.Items);
        var today = trial.Player.Tasks(trial.Work).Select(t => $"{t.Task.Title}: {t.Task.When.Words}");
        Assert.Equal([automatic ? "Check 8 beds: next round" : "Check 8 beds: click each once"], today);
        Assert.All(automatic ? trial.Work.Gardener.ToDo(home, null, trial.Time.Now) : trial.Work.Gardener.Tasks(home, null, trial.Time.Now), s => Assert.Equal(TendJob.Look, s.Job));

        if (automatic)
        {
            trial.Visit();
        }
        else
        {
            foreach (var bed in home.Garden.Planters[0].Beds)
            {
                Assert.True(home.Garden.Checking);
                trial.Gardens.Show(bed, trial.Bed(1, bed.Number));
            }

            trial.VisitByHand();
        }

        Assert.False(home.Garden.Checking);
        Assert.Equal(8182u, BedOf(trial, 5).Growing!.Seed);
        output.WriteLine(trial.Story(20));
        trial.Fine(null, automatic ? QaWorldHands.Who : Player);
    }

    private void End(WorldTrial trial, CrossUse plan, int spare = 6)
    {
        trial.Play(() => plan.DoneAt is not null, daysAtMost: 120);
        output.WriteLine($"{trial.Days:0.0} days, {trial.World.Books.Spent} of {plan.Limits!.Gil} gil, asked {trial.Asked.Count} times: {string.Join("; ", trial.Asked)}");
        trial.Fine(new(Onion.Item, 10, plan.Limits.Gil, spare), QaWorldHands.Who, Player);
    }
}
#endif
