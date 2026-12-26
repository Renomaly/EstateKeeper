#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// What a growing plan recommends at certain prices, and how it goes on when a cross never works. Whole plans again, in a
/// pretend world that EstateKeeper can't see into, and its books are looked through at the end.
/// </summary>
public sealed class GardenStrategyTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const WorldPatchKind Oblong = WorldPatchKind.Oblong, Deluxe = WorldPatchKind.Deluxe;

    // What a pair for Thavnairian Onions gives instead.
    private const uint ApricotSeed = 7751;

    // One patch's worth of seeds or soils that were bought for a cross and then weren't planted, twice over.
    private const int Spare = 16;

    // One of its crosses never gives what's wanted from it: a pair of one kind then gives nothing, and one of two kinds always
    // its other seed.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cross_that_never_works_stops_and_the_plan_goes_on_another_way(bool last)
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]) { Answers = false };
        var plan = trial.Start(WorldTrial.Onion, 4);
        var never = last ? plan.Target : plan.Strategy.Crosses.Keys.First(c => c != plan.Target);
        trial.World.Luck = GardenLuck.Without(Crops.Find(never)!.Seed, 1);
        trial.Play(() => plan.Fork is { Stops: true });
        var fork = plan.Fork!;
        Tell(trial, plan);
        output.WriteLine($"{fork.Got} of {fork.Tried} in {fork.Harvests}, {fork.Spent} spent, best {fork.Best}: {string.Join(", ", fork.Ways.Select(w => $"{w.Kind} {w.Left} left, {w.Gil} in all, {w.DoneBy:d MMM}, lacks {w.Lacks}"))}; allowed {plan.Limits!.Gil}, {plan.Limits.DoneBy:d MMM}, {plan.Limits.Each}");
        Assert.Equal((never, 0), (fork.Gives, fork.Got));
        Assert.InRange(fork.Harvests, 2, 3);
        Assert.True(!last || trial.World.Books.Lines.Any(l => l.Deed == WorldDeed.Harvested && l.Gave.ContainsKey(ApricotSeed)), "the pair should have given its other seed");
        Assert.Contains(fork.Ways, w => w.Kind == CrossOnward.Pair && w.Lacks == 0);
        Assert.Contains(fork.Ways, w => w.Kind == CrossOnward.Buy && w.Lacks == 0);
        Assert.Contains(fork.Ways, w => w.Kind == CrossOnward.Same && w.Lacks == 0);

        // One is recommended whenever some way keeps to what the player agreed to, and none when all of them go beyond it.
        Assert.Equal(fork.Ways.Any(w => w.Lacks == 0 && plan.Limits.Beyond(w).Count == 0), fork.Best is not null);

        // Without a shopping trip's record, seeds that it bought and no longer needs aren't known as its own.
        Assert.Equal(trial.World.Books.Spent, fork.Spent, 0.3 * fork.Spent);

        // Until the player has answered, that cross isn't planted again and nothing is bought for it.
        var pair = new[] { Crops.Find(fork.One)!.Seed, Crops.Find(fork.Other)!.Seed };
        var (planted, spent, asked) = (trial.Planted.Count(p => pair.Contains(p.Seed)), trial.World.Books.Spent, trial.Time.Now);
        trial.Play(() => trial.Time.Now - asked > TimeSpan.FromDays(3));
        Assert.Equal((planted, spent), (trial.Planted.Count(p => pair.Contains(p.Seed)), trial.World.Books.Spent));

        // The way on that's recommended gets there, for no more than the player then agreed to.
        (trial.Answers, trial.World.Luck) = (true, GardenLuck.Rolled(2));
        trial.Play(() => plan.DoneAt is not null);
        Tell(trial, plan);
        Assert.True(trial.World.Held(WorldTrial.Onion.Item) >= 4);
        trial.Fine(new(WorldTrial.Onion.Item, 0, plan.Limits!.Gil, Spare));
    }

    [Fact]
    public void A_slower_way_that_saves_little_is_still_offered_and_not_recommended()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]);
        var choice = trial.Ways(WorldTrial.Onion, 10);
        var (best, cheapest, fastest, buy) = (choice.Best!, choice[CrossWayKind.Cheapest], choice[CrossWayKind.Fastest], choice[CrossWayKind.Buy]);
        output.WriteLine(string.Join("\n", choice.All.Select(w => $"{w.Kind}: {w.Spend} gil, done {w.Dates?.Middle:d MMM}")));
        Assert.Equal(CrossWayKind.Balanced, best.Kind);
        Assert.True(cheapest.Works && cheapest.Spend < best.Spend && cheapest.Dates!.Middle > best.Dates!.Middle);

        // Each day that the recommended way is sooner costs less than a day is worth, and the fastest way's days cost more.
        Assert.True((best.Spend - cheapest.Spend) / (cheapest.Dates!.Middle - best.Dates!.Middle).TotalDays < choice.Day * 2);
        Assert.True((fastest.Spend - best.Spend) / (best.Dates.Middle - fastest.Dates!.Middle).TotalDays > choice.Day);
        Assert.True(buy.Spend > best.Spend);
    }

    [Fact]
    public void A_way_the_player_cant_pay_for_is_never_recommended()
    {
        var full = new WorldTrial([[Deluxe], [Oblong]]).Ways(WorldTrial.Onion, 10);
        var (balanced, cheapest) = (full[CrossWayKind.Balanced].Spend, full[CrossWayKind.Cheapest].Spend);
        Assert.True(cheapest < balanced);

        // Too little for the balanced way, and enough for a cheaper one.
        var some = new WorldTrial([[Deluxe], [Oblong]], gil: (balanced + cheapest) / 2);
        var choice = some.Ways(WorldTrial.Onion, 10);
        output.WriteLine($"{some.World.Gil} gil: {string.Join(", ", choice.All.Select(w => $"{w.Kind} {w.Spend}"))}, {choice.Best?.Kind}");
        Assert.NotNull(choice.Best);
        Assert.True(choice.Best.Spend <= some.World.Gil);

        // Too little for any: none is recommended, and the page says how much it takes.
        var none = new WorldTrial([[Deluxe], [Oblong]], gil: cheapest / 4);
        choice = none.Ways(WorldTrial.Onion, 10);
        var why = GrowPage.Why(choice, choice[CrossWayKind.Cheapest], new(WorldTrial.Onion.Id, 10, true));
        output.WriteLine($"{none.World.Gil} gil: {string.Join(", ", choice.All.Select(w => $"{w.Kind} {w.Spend}"))}. {why}");
        Assert.Null(choice.Best);
        Assert.Matches("^The least it takes is about [\\d,]+ gil, and you have [\\d,]+\\. It helps to ", why);
        Assert.All(choice.All.Where(w => w.Works), w => Assert.True(w.Spend > none.World.Gil));
    }

    [Fact]
    public void A_custom_strategy_is_saved_opened_again_and_never_changed_by_a_poor_harvest()
    {
        var trial = new WorldTrial([[Deluxe], [Oblong]]);

        // One that EstateKeeper wouldn't choose: Mimett Gourds from Krakka Roots, in the best soil.
        CrossStrategy mine = new() { Name = "My onions", Custom = true };
        foreach (var gives in new[] { WorldTrial.Onion.Id, 46, 36 })
        {
            var (one, other) = gives switch { 46 => (9, 49), 36 => (17, 65), _ => (36, 46) };
            mine.Crosses[gives] = CrossRule.Of(CrossTable.Known.For(gives).Single(p => (p.One, p.Other) == (one, other)));
        }

        var choice = trial.Ways(WorldTrial.Onion, 6);
        var way = choice[CrossWayKind.Balanced] with { Kind = CrossWayKind.Own, Strategy = mine };
        trial.Start(WorldTrial.Onion, 6, way, choice.Day);
        var key = mine.Key;
        trial.Visit();
        trial.Restart();
        var plan = trial.Work.Plans.All.Single();
        Assert.Equal(("My onions", true, key), (plan.Strategy.Name, plan.Strategy.Custom, plan.Strategy.Key));

        // Half as many crosses take as should. EstateKeeper may stop and ask, and only the player changes the strategy.
        trial.World.Luck = GardenLuck.Poor(4);
        trial.OnwardFrom = fork => fork.Ways.Single(w => w.Kind == CrossOnward.Same);
        trial.Always = () => Assert.Equal((key, true), (plan.Strategy.Key, plan.Strategy.Custom));
        trial.Play(() => plan.DoneAt is not null, daysAtMost: 300);
        Tell(trial, plan);
        trial.Fine(new(WorldTrial.Onion.Item, 6, plan.Limits!.Gil, Spare));
        Assert.All(plan.Plantings.Where(p => !p.Grows), p => Assert.True(mine.Crosses[p.Gives].Crosses(p.Crop, p.Beside)));
    }

    private void Tell(WorldTrial trial, CrossUse plan)
    {
        output.WriteLine($"{plan.Way} {string.Join(", ", plan.Strategy.Crosses.Select(r => $"{GardenBooks.Name(Crops.Find(r.Key)!.Seed)} = {GardenBooks.Name(Crops.Find(r.Value.One)!.Seed)} + {GardenBooks.Name(Crops.Find(r.Value.Other)!.Seed)}"))}, buys {plan.Strategy.BuysLast}; up to {plan.Limits!.Gil} gil");
        output.WriteLine($"{trial.Days:0.0} days, {trial.Trips} trips, {trial.World.Books.Spent} gil, asked {trial.Asked.Count} times: {string.Join("; ", trial.Asked)}, stopped {trial.Forked.Count} times: {string.Join("; ", trial.Forked)}");
        output.WriteLine(trial.Story(400));
    }
}
#endif
