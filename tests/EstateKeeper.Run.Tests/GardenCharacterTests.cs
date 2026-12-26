#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;
using Xunit.Abstractions;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// "Another character never touches a plan's beds or supplies" (specification approved by Renomaly, 2026-12-26). The player
/// logs in with another of their characters in the middle of whole plans, and in the middle of a round.
/// </summary>
public sealed class GardenCharacterTests(ITestOutputHelper output)
{
    private static WorldTrial Garden(bool automatic, params IReadOnlyList<IReadOnlyList<WorldPatchKind>> homes)
    {
        var trial = new WorldTrial(homes.Count == 0 ? [[WorldPatchKind.Deluxe]] : homes);
        trial.Settings.AutomaticGardening = automatic;
        return trial;
    }

    private static Action VisitOf(WorldTrial trial, bool automatic) => automatic ? trial.Visit : () => trial.VisitByHand();

    // Everything that was done in some gardens since a line of the world's books.
    private static List<WorldLine> Deeds(WorldTrial trial, int from, string where = "") => [.. trial.World.Books.Lines.Skip(from).Where(l => l.Where.StartsWith(where, StringComparison.Ordinal) && l.Where.Length > 0)];

    [Theory]
    [InlineData(1, true)]
    [InlineData(9, true)]
    [InlineData(17, true)]
    [InlineData(9, false)]
    [InlineData(17, false)]
    public void Another_character_leaves_a_plan_alone(int after, bool automatic)
    {
        // The same plan twice, with the same luck. In one the player is there with another character for a day, and in the other nobody comes.
        var (trial, same) = (Garden(automatic), Garden(automatic));
        var (plan, twin) = (trial.Start(WorldTrial.Onion, 10), same.Start(WorldTrial.Onion, 10));
        foreach (var one in new[] { trial, same })
        {
            one.Play(() => one.Days >= after, visit: VisitOf(one, automatic));
        }

        var (bags, spent, from) = (trial.World.Bags.ToDictionary(), trial.World.Books.Spent, trial.World.Books.Lines.Count);
        var dates = (plan.Early, plan.Late, plan.Limits!.DoneBy, plan.Costs);
        trial.LogIn(2);
        for (var hours = 0; hours < 24; hours += 6)
        {
            Assert.True(plan.Away);
            Assert.False(trial.Work.Plans.Thinking);
            Assert.Empty(trial.Work.Gardener.All(trial.Homes[0], null, trial.Time.Now));
            Assert.Empty(trial.Work.Gardener.ToDo(trial.Homes[0], null, trial.Time.Now));
            Assert.Empty(trial.Work.Plans.Shares(trial.Time.Now).ToGet);
            Assert.Empty(trial.Data.Wishlist);
            VisitOf(trial, automatic)();
            trial.Tick(6 * 3_600);
        }

        Assert.Empty(Deeds(trial, from));
        Assert.Equal((spent, 0), (trial.World.Books.Spent, trial.World.Bags.Count));
        Assert.Equal(dates, (plan.Early, plan.Late, plan.Limits.DoneBy, plan.Costs));

        // EstateKeeper may start afresh in between. It works its plans out again then, in both.
        trial.Restart();
        same.Restart();
        (plan, twin) = (trial.Work.Plans.All.Single(), same.Work.Plans.All.Single());
        trial.LogIn(1);
        Assert.False(plan.Away);
        Assert.Equal(bags.OrderBy(b => b.Key), trial.World.Bags.OrderBy(b => b.Key));
        same.Tick(trial.Time.Now.Subtract(same.Time.Now).TotalSeconds);
        foreach (var (one, use) in new[] { (trial, plan), (same, twin) })
        {
            one.Play(() => use.DoneAt is not null, visit: VisitOf(one, automatic));
            one.Fine(new(WorldTrial.Onion.Item, 10, use.Limits!.Gil, 14), automatic ? QaWorldHands.Who : QaWorldPlayer.Who);
        }

        output.WriteLine($"{trial.Days:0.0} days, and {same.Days:0.0} when nobody came");
        Assert.Equal(same.Planted.Select(p => (p.Where, p.Seed)), trial.Planted.Select(p => (p.Where, p.Seed)));
        Assert.InRange(trial.Days - same.Days, -.01, .01);
    }

    // At the title screen there are no bags, and nothing is worked out as if they were empty.
    [Fact]
    public void Nothing_changes_while_nobody_is_logged_in()
    {
        var trial = Garden(true);
        var plan = trial.Start(WorldTrial.Onion, 10);
        trial.Play(() => trial.Days >= 9);
        var (was, list, from) = ((plan.Early, plan.Late, plan.Costs, plan.Asks, plan.Corrected), trial.Data.Wishlist.Count, trial.World.Books.Lines.Count);
        trial.LogIn(0);
        for (var hours = 0; hours < 10; hours++)
        {
            trial.Tick(3_600);
        }

        Assert.False(plan.Away);
        Assert.Equal(was, (plan.Early, plan.Late, plan.Costs, plan.Asks, plan.Corrected));
        Assert.Equal((list, 0), (trial.Data.Wishlist.Count, Deeds(trial, from).Count));
        trial.LogIn(1);
        trial.Play(() => plan.DoneAt is not null);
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, 14));
    }

    // In the middle of a round: while a bed is being harvested, between two beds, and while one is being planted.
    [Theory]
    [InlineData(1, false, false)]
    [InlineData(3, false, false)]
    [InlineData(6, false, true)]
    [InlineData(8, false, false)]
    [InlineData(3, true, false)]
    [InlineData(5, true, true)]
    [InlineData(6, true, false)]
    public void A_round_stays_where_it_is_until_its_character_is_back(int after, bool temporary, bool afresh)
    {
        var trial = Garden(true);
        var ways = trial.Ways(WorldTrial.Onion, 10);
        var way = ways.Best!;
        if (temporary)
        {
            way = way with { Strategy = way.Strategy.Copy() };
            foreach (var rule in way.Strategy.Crosses.Values)
            {
                rule.Temporary = true;
            }
        }

        var plan = trial.Start(WorldTrial.Onion, 10, way, ways.Day);
        trial.Play(() => trial.Work.Gardener.All(trial.Homes[0], null, trial.Time.Now).Any(s => s.Job == TendJob.Harvest));
        var from = trial.World.Books.Lines.Count;
        trial.Shop();
        trial.Work.Rounds.Start([trial.Homes[0].Id], trial.Time.Now);
        trial.Until(() => trial.World.Books.Lines.Count(l => l.Where.Length > 0 && l.At >= trial.Time.Now.AddMinutes(-10)) >= after && trial.Work.Gardener.Working, 600);
        trial.LogIn(2);
        Assert.False(trial.Work.Rounds.Going || trial.Work.Gardener.Working);
        Assert.Null(trial.Work.Gardener.RoundAt(trial.Homes[0]));
        var stood = trial.World.Books.Lines.Count;
        trial.Visit();
        trial.Tick(3_600);
        if (afresh)
        {
            trial.Restart();
            plan = trial.Work.Plans.All.Single();
        }

        trial.Visit();
        Assert.Empty(Deeds(trial, stood));

        // Back again, the round is there with what's left of it, and goes on.
        trial.LogIn(1);
        Assert.NotNull(trial.Work.Gardener.RoundAt(trial.Homes[0]));
        Assert.Empty(Deeds(trial, stood));
        trial.Play(() => plan.DoneAt is not null);
        output.WriteLine($"{trial.Days:0.0} days, broke off after {stood - from} deeds: {trial.World.Books.Lines[stood - 2]}");
        trial.Fine(new(WorldTrial.Onion.Item, 10, plan.Limits!.Gil, 14));
    }

    // Two characters with a plan each, in two gardens. One comes in the morning and the other in the evening.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_character_works_on_their_own_plan(bool automatic)
    {
        var trial = Garden(automatic, [WorldPatchKind.Deluxe], [WorldPatchKind.Deluxe]);
        var first = trial.Start(WorldTrial.Onion, 10, homes: [trial.Homes[0]]);
        trial.LogIn(2, 10_000_000);
        var second = trial.Start(WorldTrial.Onion, 5, homes: [trial.Homes[1]]);
        Assert.Equal((1ul, 2ul), (first.Character, second.Character));
        for (var visits = 0; first.DoneAt is null || second.DoneAt is null; visits++)
        {
            Assert.True(visits < 400, $"not there after {visits} visits\n{trial.Story(20)}\n{trial.Standing(first)}\n{trial.Standing(second)}");
            var own = trial.World.Character;
            var from = trial.World.Books.Lines.Count;

            // Once the other plan is completed its beds are free, and this one may ask for them.
            var free = (own == 1 ? second : first).DoneAt is not null;
            VisitOf(trial, automatic)();
            Assert.All(Deeds(trial, from), l => Assert.True(free || l.Where.StartsWith($"Home {own},", StringComparison.Ordinal), $"{l}"));
            trial.Tick(12 * 3_600);
            trial.LogIn(3 - own);
        }

        output.WriteLine($"{first.DoneAt:d MMM} and {second.DoneAt:d MMM}, {trial.World.Books.Spent} gil");
        trial.Fine(null, automatic ? QaWorldHands.Who : QaWorldPlayer.Who);
        foreach (var (character, wanted) in new[] { (1, 10), (2, 5) })
        {
            trial.LogIn(character);
            Assert.InRange(trial.World.Held(WorldTrial.Onion.Item), wanted, wanted + 20);
        }
    }

    // The garden that all characters may use has one plan's patch, a free one and crops of the player's own.
    [Fact]
    public void What_isnt_a_plans_is_everybodys()
    {
        var trial = Garden(true, [WorldPatchKind.Deluxe], [WorldPatchKind.Oblong]);
        var plan = trial.Start(WorldTrial.Onion, 10, homes: [trial.Homes[0]]);
        trial.Play(() => trial.Days >= 2);
        foreach (var bed in new[] { 1, 3 })
        {
            trial.World.Grow(trial.Bed(2, bed), 7728, 500, "the player");
        }

        trial.Gardens.Show(trial.Homes[1]);
        trial.LogIn(2);
        var from = trial.World.Books.Lines.Count;
        trial.Visit();
        Assert.Equal(2, Deeds(trial, from, "Home 2").Count(l => l.Deed == WorldDeed.Harvested));
        Assert.Empty(Deeds(trial, from, "Home 1"));

        // A new plan of this one's gets none of the other's beds, however long it takes.
        Assert.All(trial.Ways(WorldTrial.Onion, 5).All.Where(w => w.Dates is not null), w => Assert.DoesNotContain(w.Dates!.Growths, g => g.Patch.Home == trial.Homes[0]));
        Assert.Equal(1ul, plan.Character);
    }
}
#endif
