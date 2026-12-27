using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// Seeds by turns, or five beside three partners that stay: "Add both and look at other examples on ffxivgardening"
/// (Renomaly, 2026-12-26). Neither is better for every cross, so each plan takes what's better for it.
/// </summary>
public class CrossLayoutTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 2, 11, 0, 0, TimeSpan.FromHours(11));

    // Prices that go from very cheap to dear, so that a seed more or less is worth something for some crops and not for others.
    private static SeedOffer Offer(uint item) =>
        item == Soils.Best.Item ? new(0, 1_200, true)
        : item == Soils.ForCrossing[1].Item ? new(0, 400, true)
        : item == Soils.ForCrossing[2].Item ? new(0, 150, true)
        : item == Soils.Potting ? new(0, 20, true)
        : new(0, 50 + (item * 7919 % 13 * 700), true);

    private static CrossSearch Search(CrossTable table, int crop, PlanterKind kind) =>
        new(new(table, new(crop, 10), [new(new Estate { Nickname = "Amberdome" }, kind)], new(Now, _ => 0, []), Offer, CrossOutlook.Even));

    /// <summary>Every crop that can be crossed, with the pair in front: 49 crosses, and for each some hundred plans that are played three times with the same luck.</summary>
    [Theory]
    [InlineData(PlanterKind.Deluxe)]
    [InlineData(PlanterKind.Oblong)]
    public void EachPlanTakesTheLayoutThatsBetterForIt(PlanterKind kind)
    {
        var (plans, turns, stays) = (0, 0, 0);
        double chosen = 0;
        List<string> worse = [];
        Dictionary<CrossLayout, double> all = [];
        foreach (var crop in CrossTable.Known.Crossed)
        {
            // The same seeds in the same soil, and only the way they stand differs.
            var pair = CrossTable.Known.For(crop).First(p => p.One != crop && p.Other != crop);
            var search = Search(new([(crop, pair.One, pair.Other)]), crop, kind);
            var ways = CrossWays.Of(search);
            double Weighed(CrossRated way) => CrossWays.Score(way.Spend, way.Days, way.Visits, ways.Day);
            var own = ways.All.Single(w => w.Kind == CrossWayKind.Balanced).Strategy;
            Dictionary<CrossLayout, double> each = [];
            foreach (var layout in Enum.GetValues<CrossLayout>())
            {
                var strategy = own.Copy();
                if (!strategy.Crosses.TryGetValue(crop, out var rule))
                {
                    break;
                }

                rule.Layout = layout;
                each[layout] = Weighed(search.Tried(strategy, CrossOutlook.Tries)!);
            }

            if (each.Count == 0)
            {
                continue;
            }

            plans += CrossOutlook.Tries;
            var took = own.Crosses[crop].Layout;
            turns += took == CrossLayout.ByTurns ? 1 : 0;
            stays += took == CrossLayout.ByTurns ? 0 : 1;
            chosen += each[took];
            if (each[took] > each.Values.Min() * 1.02)
            {
                worse.Add($"Crop {crop}: {took} comes to {each[took]:N0}, the best to {each.Values.Min():N0}");
            }

            foreach (var (layout, score) in each)
            {
                all[layout] = all.GetValueOrDefault(layout) + score;
            }
        }

        Assert.Empty(worse);

        // Both are right for some, and choosing for each cross is better than any one of them for all.
        Assert.True(plans >= 4_000, $"{plans} plans");
        Assert.True(turns > 0 && stays > 0, $"{turns} by turns, {stays} with partners that stay");
        Assert.All(all.Values, score => Assert.True(chosen < score));
    }
}
