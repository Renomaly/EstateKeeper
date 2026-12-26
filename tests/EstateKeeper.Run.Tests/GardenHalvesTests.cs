#if QA_BUILD
using EstateKeeper.Core.Gardening;
using EstateKeeper.QA;
using EstateKeeper.Qa;
using Xunit;
using Xunit.Abstractions;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// A patch that's planted again in halves (specification approved by Renomaly, 2026-12-26): one crop is harvested and planted
/// again beside the other, and then the other one. A break between the two never leaves a bed planted twice or forgotten.
/// </summary>
public class GardenHalvesTests(ITestOutputHelper output)
{
    private const int Beds = 6;

    // Deeds of that visit before the break: three harvests, three plantings, and the same for the other half.
    public static TheoryData<CrossPace, int> Breaks
    {
        get
        {
            TheoryData<CrossPace, int> breaks = [];
            foreach (var pace in new[] { CrossPace.Halves, CrossPace.Each })
            {
                foreach (var after in new[] { 2, 3, 5, 6, 8, 9, 11 })
                {
                    breaks.Add(pace, after);
                }
            }

            return breaks;
        }
    }

    [Theory]
    [MemberData(nameof(Breaks))]
    public void A_break_between_the_halves_forgets_no_bed_and_plants_none_twice(CrossPace pace, int after)
    {
        var (trial, plan) = BothRipe(pace);
        var from = trial.World.Books.Lines.Count;
        trial.Shop();
        trial.Work.Rounds.Start([trial.Homes[0].Id], trial.Time.Now);
        trial.Until(() => Deeds(trial, from).Count >= after);

        // The game closes, and the player comes back a day later.
        trial.Restart();
        trial.Tick(24 * 3_600);
        trial.Visit();
        plan = trial.Work.Plans.All.Single();
        Replanted(trial, from);
        End(trial, plan, QaWorldHands.Who);
    }

    [Theory]
    [InlineData(CrossPace.Halves)]
    [InlineData(CrossPace.Each)]
    public void By_hand_one_half_follows_the_other_on_the_same_visit(CrossPace pace)
    {
        var (trial, plan) = BothRipe(pace, automatic: false);
        var from = trial.World.Books.Lines.Count;
        output.WriteLine(string.Join("\n", trial.VisitByHand()));
        Replanted(trial, from);
        End(trial, plan, QaWorldPlayer.Who);
    }

    // They do the first half only, and come back for the other one the next day.
    [Fact]
    public void By_hand_the_other_half_can_wait_for_a_day()
    {
        var (trial, plan) = BothRipe(CrossPace.Halves, automatic: false);
        var from = trial.World.Books.Lines.Count;
        trial.VisitByHand(t => Deeds(trial, from).Count >= Beds);
        Assert.Equal(Beds, Deeds(trial, from).Count);
        trial.Tick(24 * 3_600);
        trial.VisitByHand();
        Replanted(trial, from);
        End(trial, plan, QaWorldPlayer.Who);
    }

    // A plan in one oblong patch, at the first visit that finds both of its crops ripe.
    private static (WorldTrial Trial, CrossUse Plan) BothRipe(CrossPace pace, bool automatic = true)
    {
        var trial = new WorldTrial([[WorldPatchKind.Oblong]]);
        trial.Settings.AutomaticGardening = automatic;
        CrossStrategy strategy = new() { Name = "In halves", Custom = true };
        foreach (var (gives, one, other) in new[] { (36, 17, 65), (46, 9, 49), (50, 36, 46) })
        {
            var rule = strategy.Crosses[gives] = CrossRule.Of(CrossTable.Known.For(gives).Single(p => (p.One, p.Other) == (one, other)));
            (rule.Layout, rule.Pace, rule.Temporary) = (CrossLayout.ByTurns, pace, true);
        }

        // They have all it takes, and have allowed all it may take: this is about the beds only.
        foreach (var item in new[] { 17, 65, 9, 49 }.Select(c => Crops.Find(c)!.Seed).Append(Soils.Best.Item).Append(Soils.Potting))
        {
            trial.World.Give(item, 200);
        }

        var choice = trial.Ways(WorldTrial.Onion, 5);
        var plan = trial.Start(WorldTrial.Onion, 5, choice[CrossWayKind.Balanced] with { Kind = CrossWayKind.Own, Strategy = strategy }, choice.Day);
        (plan.Limits!.Gil, plan.Limits.DoneBy) = (10_000_000, trial.Time.Now.AddYears(1));

        // None of the first crosses take, so all of the patch is needed once more.
        trial.World.Luck = GardenLuck.None();
        Action visit = automatic ? trial.Visit : () => trial.VisitByHand();
        visit();
        Assert.All(trial.World.Beds, b => Assert.NotEqual(0u, b.Seed));

        // They only water until both are ripe.
        trial.Settings.AutomaticGardening = false;
        for (var day = 0; day < 20 && trial.World.Beds.Any(b => trial.World.LookAt(b) != WorldLook.Ripe); day++)
        {
            trial.Tick(20 * 3_600);
            trial.VisitByHand(t => t.Job != TendJob.Water);
        }

        (trial.Settings.AutomaticGardening, trial.World.Luck) = (automatic, GardenLuck.Rolled(1));
        Assert.All(trial.World.Beds, b => Assert.Equal(WorldLook.Ripe, trial.World.LookAt(b)));
        return (trial, plan);
    }

    private static List<WorldLine> Deeds(WorldTrial trial, int from) => [.. trial.World.Books.Lines.Skip(from).Where(l => l.Deed is WorldDeed.Harvested or WorldDeed.Planted)];

    // Every bed was harvested once and planted once, with the other crop beside it.
    private void Replanted(WorldTrial trial, int from)
    {
        output.WriteLine(string.Join("\n", trial.World.Books.Lines.Skip(from).Where(l => l.Deed is not (WorldDeed.Bought or WorldDeed.Watered))));
        var deeds = Deeds(trial, from);
        Assert.Equal(Beds, deeds.Where(d => d.Deed == WorldDeed.Harvested).Select(d => d.Where).Distinct().Count());
        Assert.Equal(Beds, deeds.Where(d => d.Deed == WorldDeed.Planted).Select(d => d.Where).Distinct().Count());
        Assert.Equal(2 * Beds, deeds.Count);
        Assert.All(deeds.Where(d => d.Deed == WorldDeed.Planted), d => Assert.Contains(" beside ", d.Note, StringComparison.Ordinal));
        Assert.All(trial.World.Beds, b => Assert.NotEqual(0u, b.Seed));

        // Three out and three in, and then the others: a half never stands alone.
        Assert.Equal("HHHPPPHHHPPP", string.Concat(deeds.Select(d => d.Deed == WorldDeed.Planted ? 'P' : 'H')));
    }

    private void End(WorldTrial trial, CrossUse plan, string who)
    {
        trial.Play(() => plan.DoneAt is not null, daysAtMost: 400, visit: who == QaWorldPlayer.Who ? () => trial.VisitByHand() : null);
        output.WriteLine($"{trial.Days:0.0} days, {trial.World.Books.Spent:N0} gil");
        trial.Fine(new(WorldTrial.Onion.Item, 5, plan.Limits!.Gil, Beds), who);
        Assert.All(plan.Plantings.Where(p => !p.Grows), p => Assert.Equal(plan.Strategy.Crosses[p.Gives].Pace, p.Pace));
    }
}
#endif
