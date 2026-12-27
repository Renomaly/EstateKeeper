#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;
using Xunit.Abstractions;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Plans that begin in a garden where the player's own crops grow. "If a plan needs a cross with something that already grows, it can
/// plant the empty beds beside it at once" (specification, phase 5). What it doesn't cross it waits for.
/// </summary>
public sealed class GardenPartnerTests(ITestOutputHelper output)
{
    private const int Apple = 17, Fig = 65, Cabbage = 9, Krakka = 49, Onion = 50, Mimett = 46, Kukuru = 36;

    // Beds 1, 3, 5 and 7 hold a crop of the player's.
    private static WorldTrial Garden(int crop, int hours, bool automatic, WorldPatchKind kind = WorldPatchKind.Deluxe, string? who = null)
    {
        var trial = new WorldTrial([[kind]], before: world =>
        {
            foreach (var bed in world.Homes[0].Patches[0].Beds.Where(b => b.Number % 2 == 1))
            {
                world.Grow(bed, Crops.Find(crop)!.Seed, hours, who ?? QaWorldPlayer.Who);
            }
        });
        trial.Settings.AutomaticGardening = automatic;
        return trial;
    }

    // The classic route, each crop at its own time.
    private static CrossUse Classic(WorldTrial trial, bool adopts = true, CrossPace pace = CrossPace.Each)
    {
        CrossStrategy strategy = new() { Name = "Classic", Custom = true, Adopts = adopts };
        foreach (var (gives, one, other) in new[] { (36, Apple, Fig), (46, Cabbage, Krakka), (Onion, 36, 46) })
        {
            var rule = strategy.Crosses[gives] = CrossRule.Of(CrossTable.Known.For(gives).Single(p => (p.One, p.Other) == (one, other)));
            (rule.Layout, rule.Pace) = (CrossLayout.ByTurns, pace);
        }

        var choice = trial.Ways(WorldTrial.Onion, 5);
        var plan = trial.Start(WorldTrial.Onion, 5, choice[CrossWayKind.Balanced] with { Kind = CrossWayKind.Own, Strategy = strategy }, choice.Day);
        (plan.Limits!.Gil, plan.Limits.DoneBy) = (10_000_000, trial.Time.Now.AddYears(1));
        return plan;
    }

    [Theory]
    [InlineData(Fig, 24, true)]
    [InlineData(Apple, 24, true)]
    [InlineData(Cabbage, 12, true)]
    [InlineData(Fig, 24, false)]
    [InlineData(Apple, 24, false)]
    [InlineData(Cabbage, 12, false)]
    public void A_crop_the_plan_crosses_is_a_partner_at_once(int crop, int hours, bool automatic)
    {
        var trial = Garden(crop, hours, automatic);
        var plan = Classic(trial);
        var from = trial.World.Books.Lines.Count;
        Action visit = automatic ? trial.Visit : () => trial.VisitByHand();
        visit();

        // The free beds are planted on the first visit, and what stood there still does.
        var first = trial.World.Books.Lines.Skip(from).Where(l => l.Deed == WorldDeed.Planted).ToList();
        output.WriteLine(string.Join("\n", first));
        Assert.Equal(["2", "4", "6", "8"], first.Select(l => l.Where[^1..]).Order());
        Assert.All(first, l => Assert.Contains($" beside {GardenRules.Of(Crops.Find(crop)!.Seed)!.Name}", l.Note, StringComparison.Ordinal));
        var adopted = Assert.Single(plan.Plantings, p => p.Adopted);
        Assert.Equal((crop, "1 3 5 7"), (adopted.Crop, string.Join(" ", adopted.Beds)));

        // What the player had planted costs the plan nothing.
        var paid = trial.World.Books.Spent;
        Assert.True(trial.Work.Plans.Spent(plan, trial.Time.Now) <= paid, $"{trial.Work.Plans.Spent(plan, trial.Time.Now)} of {paid}");

        // It goes on to the end, with every bed looked after and every cross beside its partner.
        trial.Play(() => plan.DoneAt is not null, visit: visit);
        var lone = trial.World.Books.Lines.Skip(from).Where(l => l.Deed == WorldDeed.Planted && !l.Note.Contains(" beside ", StringComparison.Ordinal) && !l.Note.StartsWith("Thavnairian Onion", StringComparison.Ordinal)).ToList();
        output.WriteLine($"{trial.Days:0} days, {lone.Count} planted without a partner:\n{string.Join("\n", lone)}");
        Assert.Empty(trial.World.Books.Judge(trial.World, automatic ? QaWorldHands.Who : QaWorldPlayer.Who, new(WorldTrial.Onion.Item, 5, plan.Limits!.Gil, SpareAtMost: 40)));
    }

    [Fact]
    public void One_that_it_does_not_cross_is_waited_for()
    {
        var other = Crops.Find(42)!;
        var trial = Garden(other.Id, 24, automatic: true);
        var plan = Classic(trial);
        var from = trial.World.Books.Lines.Count;
        trial.Visit();
        Assert.DoesNotContain(trial.World.Books.Lines.Skip(from), l => l.Deed is WorldDeed.Planted or WorldDeed.Removed);
        Assert.DoesNotContain(plan.Plantings, p => p.Adopted);
        trial.Play(() => trial.World.Books.Lines.Skip(from).Any(l => l.Deed == WorldDeed.Planted));
        Assert.InRange(trial.Days, other.Grows.TotalDays - 1.5, other.Grows.TotalDays + 1);
        Assert.Empty(trial.World.Books.Judge(trial.World, QaWorldHands.Who));
    }

    [Fact]
    public void Someone_elses_crop_is_no_partner()
    {
        var trial = Garden(Fig, 24, automatic: true, who: GardenWorld.Neighbour);
        trial.Homes[0].Garden!.Planters[0].Beds.ForEach(b => b.ByOthers = b.Look != BedLook.Empty);
        var plan = Classic(trial);
        trial.Visit();
        Assert.DoesNotContain(plan.Plantings, p => p.Adopted);
    }

    [Fact]
    public void Whoever_wants_all_beds_to_begin_together_waits()
    {
        var trial = Garden(Fig, 96, automatic: true);
        var plan = Classic(trial, adopts: false);
        trial.Visit();
        Assert.DoesNotContain(plan.Plantings, p => p.Adopted);
        Assert.DoesNotContain(trial.Planted, p => p.Who == QaWorldHands.Who);
    }

    // Figs beside Mimett Gourds give Kukuru seeds, and those give onions beside the same gourds ("Compact onion farm", FFXIV Gardening).
    // So the next stage is planted beside crops of the last one, and only the first bed of an empty patch has nobody beside it.
    [Theory]
    [InlineData(CrossPace.Each, CrossLayout.ByTurns, true)]
    [InlineData(CrossPace.Halves, CrossLayout.ByTurns, true)]
    [InlineData(CrossPace.Each, CrossLayout.OneStays, true)]
    [InlineData(CrossPace.Each, CrossLayout.ByTurns, false)]
    [InlineData(CrossPace.Each, CrossLayout.OneStays, false)]
    public void A_stage_follows_the_last_one_beside_its_ripe_crops(CrossPace pace, CrossLayout layout, bool automatic)
    {
        var trial = new WorldTrial([[WorldPatchKind.Deluxe]], before: world => world.Give(Crops.Find(Mimett)!.Seed, 40));
        trial.Settings.AutomaticGardening = automatic;
        CrossStrategy strategy = new() { Name = "Gourds stay", Custom = true };
        foreach (var (gives, other) in new[] { (Kukuru, Fig), (Onion, Kukuru) })
        {
            var rule = strategy.Crosses[gives] = CrossRule.Of(CrossTable.Known.For(gives).Single(p => (p.One, p.Other) == (Mimett, other) || (p.One, p.Other) == (other, Mimett)));
            rule.Pace = pace;
            rule.Layout = layout == CrossLayout.ByTurns ? layout : rule.One == Mimett ? CrossLayout.OneStays : CrossLayout.OtherStays;
        }

        var choice = trial.Ways(WorldTrial.Onion, 10);
        var plan = trial.Start(WorldTrial.Onion, 10, choice[CrossWayKind.Balanced] with { Kind = CrossWayKind.Own, Strategy = strategy }, choice.Day);
        (plan.Limits!.Gil, plan.Limits.DoneBy) = (10_000_000, trial.Time.Now.AddYears(1));
        Action visit = automatic ? trial.Visit : () => trial.VisitByHand();
        visit();
        trial.Play(() => plan.DoneAt is not null, visit: visit);
        var sown = trial.World.Books.Lines.Where(l => l.Deed == WorldDeed.Planted && !l.Note.StartsWith("Thavnairian Onion", StringComparison.Ordinal)).ToList();
        output.WriteLine($"{trial.Days:0} days\n{string.Join("\n", sown)}");
        Assert.Contains(sown, l => l.Note.StartsWith("Royal Kukuru Bean beside Mimett Gourd", StringComparison.Ordinal));
        Assert.All(sown, l => Assert.True(l.At - sown[0].At < TimeSpan.FromHours(1) || l.Note.Contains(" beside ", StringComparison.Ordinal), l.ToString()));
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, 40), automatic ? QaWorldHands.Who : QaWorldPlayer.Who);
    }

    // The planner's own choice, whatever it is, keeps to the rules.
    [Theory]
    [InlineData(Fig)]
    [InlineData(Apple)]
    [InlineData(Cabbage)]
    [InlineData(Krakka)]
    public void The_planner_weighs_it_by_itself(int crop)
    {
        var trial = Garden(crop, 12, automatic: true);
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.Visit();
        trial.Play(() => plan.DoneAt is not null);
        output.WriteLine($"{trial.Days:0} days, beside them: {plan.Plantings.Any(p => p.Adopted)}, {plan.Strategy.Key}");
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, 14));
    }
}
#endif
