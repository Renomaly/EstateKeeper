#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;
using Xunit.Abstractions;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// "A patch that's stored for any number of days comes back with the same crops and the same time left, and the plan's dates
/// have moved by as many days" (specification approved by Renomaly, 2026-12-26). Whole plans are played with a stay in the
/// outdoor storeroom, and beside the same plan without one.
/// </summary>
public sealed class GardenStoreroomTests(ITestOutputHelper output)
{
    private static WorldTrial Garden(bool automatic, params WorldPatchKind[] patches)
    {
        var trial = new WorldTrial([patches.Length == 0 ? [WorldPatchKind.Deluxe] : patches]);
        trial.Settings.AutomaticGardening = automatic;
        return trial;
    }

    private static string Left(WorldTrial trial) => string.Join("\n", trial.Homes[0].Garden!.Planters.Concat(trial.Homes[0].Garden!.Stored).SelectMany(p => p.Beds.Select(b =>
    {
        var reading = BedReading.Of(b, trial.Time.Now);
        return $"{p.Number}.{b.Number} {b.Crop} {reading.State} ready {(reading.ReadyAt - trial.Time.Now)?.TotalMinutes:0} water {(reading.WiltsAt - trial.Time.Now)?.TotalMinutes:0}";
    })));

    // The player stores a patch, or puts it back, and EstateKeeper sees that.
    private static void Store(WorldTrial trial, int patch = 1, bool back = false)
    {
        var there = trial.World.Homes[0].Patches[patch - 1];
        Assert.Equal(WorldReply.Done, back ? trial.World.PutBack(QaWorldPlayer.Who, there) : trial.World.Store(QaWorldPlayer.Who, there));
        trial.Gardens.Count(trial.Homes[0], trial.Work.Plans);
    }

    [Theory]
    [InlineData(1, 3, true)]
    [InlineData(10, 3, true)]
    [InlineData(10, 9, true)]
    [InlineData(10, 25, true)]
    [InlineData(45, 13, true)]
    [InlineData(10, 9, false)]
    [InlineData(2.5, 20, false)]
    public void A_stored_patch_goes_on_where_it_was_and_its_plan_ends_as_many_days_later(double days, int after, bool automatic)
    {
        // The same plan twice, with the same luck. Only one of them has its patch stored for a while.
        var (trial, same) = (Garden(automatic), Garden(automatic));
        var (plan, twin) = (trial.Start(WorldTrial.Onion, 10), same.Start(WorldTrial.Onion, 10));
        foreach (var (one, use) in new[] { (trial, plan), (same, twin) })
        {
            one.Play(() => one.Days >= after, visit: automatic ? one.Visit : () => one.VisitByHand());
            Assert.Null(use.DoneAt);
        }

        Assert.Equal(Left(same), Left(trial));
        var (left, early, late, limit) = (Left(trial), plan.Early, plan.Late, plan.Limits!.DoneBy);
        var deeds = trial.World.Books.Lines.Count;
        Store(trial);

        // The plan is looked at every day, and by whoever comes to garden. There's nothing to do and nothing to buy.
        for (var day = 1.0; day < days; day++)
        {
            trial.Tick(24 * 3_600);
            Assert.Equal(left, Left(trial));
            Assert.Empty(automatic ? [] : trial.VisitByHand());
            if (automatic)
            {
                trial.Visit();
            }
        }

        trial.Tick((days - Math.Ceiling(days) + 1) * 24 * 3_600);
        Store(trial, back: true);
        Assert.Equal([WorldDeed.Stored, WorldDeed.PutBack], trial.World.Books.Lines.Skip(deeds).Select(l => l.Deed));
        Assert.Equal(left, Left(trial));
        foreach (var (was, now) in new[] { (early, plan.Early), (late, plan.Late), (limit, plan.Limits.DoneBy) })
        {
            Assert.InRange((now - was)!.Value.TotalDays, days - .02, days + .02);
        }

        // Both go on to the end, in the same steps.
        foreach (var (one, use) in new[] { (trial, plan), (same, twin) })
        {
            one.Play(() => use.DoneAt is not null, visit: automatic ? one.Visit : () => one.VisitByHand());
            one.Fine(new(WorldTrial.Onion.Item, 10, use.Limits!.Gil, 14), automatic ? QaWorldHands.Who : QaWorldPlayer.Who);
        }

        output.WriteLine($"{trial.Days:0.0} days, and {same.Days:0.0} without the storeroom; asked: {string.Join("; ", trial.Asked)}");
        Assert.InRange(trial.Days - same.Days, days - .6, days + .6);
        Assert.Equal(same.Planted.Select(p => (p.Where, p.Seed)), trial.Planted.Select(p => (p.Where, p.Seed)));
        Assert.Equal(same.Asked.Count, trial.Asked.Count);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(9, true)]
    [InlineData(4, false)]
    [InlineData(14, false)]
    public void A_larger_patch_takes_a_round_ones_place_and_the_plan_goes_on_there(int after, bool automatic)
    {
        // The same plan twice, with the same luck. One of the players swaps their patch in the middle of it, whatever grows there.
        var (trial, same) = (Garden(automatic, WorldPatchKind.Round), Garden(automatic, WorldPatchKind.Round));
        var (plan, twin) = (trial.Start(WorldTrial.Onion, 10), same.Start(WorldTrial.Onion, 10));
        trial.Play(() => trial.Days >= after, visit: automatic ? trial.Visit : () => trial.VisitByHand());
        var (home, old) = (trial.Homes[0], trial.Homes[0].Garden!.Planters[0]);
        var crops = old.Beds.Count(b => b.Growing is not null);
        trial.World.Give(GrowPage.DeluxePatch, 1);
        Assert.Equal(WorldReply.Done, trial.World.Swap(QaWorldPlayer.Who, trial.World.Homes[0].Patches[0], GrowPage.DeluxePatch, WorldPatchKind.Deluxe));
        Assert.Equal(PlanterKind.Deluxe, trial.Work.Plans.Swap(home, old)!.Kind);
        Assert.Equal((1, crops > 0 ? 1 : 0), (home.Garden!.Planters.Count, home.Garden.Stored.Count));

        foreach (var (one, use) in new[] { (trial, plan), (same, twin) })
        {
            one.Play(() => use.DoneAt is not null, visit: automatic ? one.Visit : () => one.VisitByHand());
            one.Fine(new(WorldTrial.Onion.Item, 10, use.Limits!.Gil, 14), automatic ? QaWorldHands.Who : QaWorldPlayer.Who);
        }

        output.WriteLine($"{crops} crops stored; {trial.Days:0.0} days, and {same.Days:0.0} without the larger patch; asked: {string.Join("; ", trial.Asked)}");
        Assert.True(trial.Days < same.Days - 10);
        Assert.Contains(trial.Planted, p => p.Where.Contains("patch 1, bed 8", StringComparison.Ordinal));
        Assert.Equal(crops, home.Garden.Stored.Sum(p => p.Beds.Count(b => b.Growing is not null)));
    }

    [Fact]
    public void The_other_patches_go_on_meanwhile()
    {
        var trial = Garden(true, WorldPatchKind.Deluxe, WorldPatchKind.Deluxe);
        var plan = trial.Start(WorldTrial.Onion, 10, CrossWayKind.Fastest);
        trial.Play(() => trial.Days >= 6);
        Assert.Contains(plan.Plantings, p => p is { Patch: 1, PlantedAt: not null });
        Store(trial);
        var from = trial.World.Books.Lines.Count;
        var until = trial.Days + 12;
        trial.Play(() => trial.Days >= until);
        var deeds = trial.World.Books.Lines.Skip(from).Where(l => l.Where.Length > 0).ToList();
        Assert.All(deeds, l => Assert.Contains("patch 2", l.Where, StringComparison.Ordinal));
        Assert.Contains(deeds, l => l.Deed == WorldDeed.Harvested);

        // EstateKeeper starts afresh while it's still there.
        trial.Restart();
        plan = trial.Work.Plans.All.Single();
        trial.Tick(24 * 3_600);
        Store(trial, back: true);
        trial.Play(() => plan.DoneAt is not null);
        output.WriteLine($"{trial.Days:0.0} days");
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, 14));
    }

    // Between the halves of a patch: one half ripe, or just planted again, and the other one not yet.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void A_round_that_breaks_off_goes_on_once_the_patch_is_back(int after)
    {
        var trial = Garden(true);
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.Play(() => trial.Work.Gardener.All(trial.Homes[0], null, trial.Time.Now).Any(s => s.Job == TendJob.Harvest));
        var from = trial.World.Books.Lines.Count;
        trial.Shop();
        trial.Work.Rounds.Start([trial.Homes[0].Id], trial.Time.Now);
        trial.Until(() => trial.World.Books.Lines.Count - from >= after);
        trial.Restart();
        plan = trial.Work.Plans.All.Single();
        Store(trial);
        trial.Tick(10 * 24 * 3_600);
        trial.Visit();
        Store(trial, back: true);
        trial.Play(() => plan.DoneAt is not null);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, 14));
    }
}
#endif
