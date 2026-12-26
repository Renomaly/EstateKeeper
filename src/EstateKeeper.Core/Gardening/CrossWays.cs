using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>One of the ways to what the player wants. Saved as a number: never renumber them.</summary>
public enum CrossWayKind
{
    /// <summary>It costs the least, with the player's own supplies counted.</summary>
    Cheapest = 0,

    /// <summary>The player spends the least, because it uses what they have.</summary>
    Supplies = 1,

    /// <summary>It's done the soonest.</summary>
    Fastest = 2,

    /// <summary>The market board has it today.</summary>
    Buy = 3,
}

/// <summary>A way to what the player wants, with what it costs and when it's done.</summary>
/// <param name="Kind">What it's best at.</param>
/// <param name="Route">Which two crops are crossed for each crop on the way. Empty when nothing has to be crossed.</param>
/// <param name="Dates">How it's likely to go, or null for buying it.</param>
/// <param name="Needs">The seeds and soils it takes, without those it crosses itself.</param>
/// <param name="Spend">What the player spends.</param>
/// <param name="Supplies">What the seeds and soils are worth that they have already.</param>
/// <param name="Unpriced">How many of the things to buy nobody is known to sell.</param>
/// <param name="Steps">How many steps it has until only the wanted crops are left to grow.</param>
public sealed record CrossWay(CrossWayKind Kind, IReadOnlyDictionary<int, CrossPair> Route, CrossDates? Dates, IReadOnlyList<CrossNeed> Needs, long Spend, long Supplies, int Unpriced, int Steps)
{
    /// <summary>Gets what it costs in all: "the ways must show gil to spend and full cost" (Renomaly, 2026-12-26).</summary>
    public long Full => Spend + Supplies;

    /// <summary>Gets when its first patch is planted.</summary>
    public DateTimeOffset From => Dates?.Growths is [var first, ..] ? first.From : DateTimeOffset.MinValue;

    /// <summary>Gets how many kinds of seeds are to be gathered.</summary>
    public int Gathers => Needs.Count(n => n.ToGet > 0 && n.Offer.Gathered);

    /// <summary>Gets how many seeds and soils are to be found or bought.</summary>
    public int ToGet => Needs.Sum(n => n.ToGet);

    /// <summary>Gets a value indicating whether it can be done: it has dates, or somebody sells it.</summary>
    public bool Works => Dates is not null || (Kind == CrossWayKind.Buy && Unpriced == 0);
}

/// <summary>What there is to choose from.</summary>
/// <param name="All">The four ways, in the order they're shown.</param>
/// <param name="Best">The one to go for, or null when none of them works.</param>
public sealed record CrossChoice(IReadOnlyList<CrossWay> All, CrossWay? Best)
{
    /// <summary>Gets one of the ways.</summary>
    /// <param name="kind">Which one.</param>
    public CrossWay this[CrossWayKind kind] => All.First(w => w.Kind == kind);
}

/// <summary>Compares the ways to what a player wants.</summary>
public static class CrossWays
{
    // Buying it or growing it faster is worth a tenth more.
    private const double Little = 1.1;

    // Nobody chooses another way for fewer days than this.
    private static readonly TimeSpan Sooner = TimeSpan.FromDays(3);

    /// <summary>Gets the four ways, and the one to go for.</summary>
    /// <param name="table">What crosses give.</param>
    /// <param name="aim">What the player wants.</param>
    /// <param name="patches">The patches it may use.</param>
    /// <param name="course">The plans that go before it.</param>
    /// <param name="offers">What a seed or a soil costs, and how many of them no other plan needs.</param>
    /// <param name="finished">What one of the wanted costs on the market board.</param>
    /// <param name="chance">How often a cross gives a crop.</param>
    /// <param name="now">The time now.</param>
    public static CrossChoice Of(CrossTable table, CrossAim aim, IReadOnlyList<CrossPatch> patches, CrossCourse course, Func<uint, SeedOffer> offers, long? finished, Func<CrossPair, int, double> chance, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(course);
        ArgumentNullException.ThrowIfNull(offers);
        SeedOffer Seed(int crop) => offers(Crops.Find(crop)!.Seed);
        List<CrossWay> found = [];
        foreach (var route in Routes(table, aim, patches, Seed, offers, now))
        {
            CrossOutlook outlook = new(aim, route, patches, chance);
            if (course.With(outlook, luck: false).Dates is { } dates)
            {
                found.Add(Cost(outlook, route, dates));
            }
        }

        CrossWay buy = new(CrossWayKind.Buy, new Dictionary<int, CrossPair>(), null, [], (finished ?? 0) * aim.Wanted, 0, finished is null ? 1 : 0, 0);
        if (found.Count == 0)
        {
            return new([buy], buy.Works ? buy : null);
        }

        // Two ways are often the same, and then their dates are tried out once.
        Dictionary<CrossWay, CrossDates?> tried = [];
        CrossWay Best(CrossWayKind kind, IEnumerable<CrossWay> order)
        {
            var best = order.First();
            if (!tried.TryGetValue(best, out var dates))
            {
                tried[best] = dates = course.With(new(aim, best.Route, patches, chance)).Dates;
            }

            return best with { Kind = kind, Dates = dates ?? best.Dates };
        }

        var cheapest = Best(CrossWayKind.Cheapest, found.OrderBy(w => w.Unpriced).ThenBy(w => w.Full).ThenBy(w => w.Dates!.Middle));
        var supplies = Best(CrossWayKind.Supplies, found.OrderBy(w => w.Unpriced).ThenBy(w => w.Spend).ThenBy(w => w.Dates!.Middle));
        var fastest = Best(CrossWayKind.Fastest, found.OrderBy(w => w.Dates!.Middle).ThenBy(w => w.Unpriced).ThenBy(w => w.Full));
        return new([cheapest, supplies, fastest, buy], Advise(cheapest, fastest, buy));

        CrossWay Cost(CrossOutlook outlook, IReadOnlyDictionary<int, CrossPair> route, CrossDates dates)
        {
            var needs = outlook.Needs(dates.Growths, Seed, offers, Soils.Best);

            // Seeds that are crossed on the way may be in the bags already.
            var own = outlook.Uses(dates.Growths).Sum(u => Math.Min(u.Value, Seed(u.Key).Owned) * (Seed(u.Key).Price ?? 0));
            CrossSteps steps = new();
            var last = dates.Growths.Where(g => g.Pair is not null).Select(g => steps.Next(g.Patch.Home?.Id, g.Patch.Number)).DefaultIfEmpty(1).Max();
            return new(
                CrossWayKind.Cheapest,
                route,
                dates,
                needs,
                needs.Sum(n => n.ToGet * (n.Offer.Costs ?? 0)),
                needs.Sum(n => n.Have * (n.Offer.Price ?? 0)) + own,
                needs.Count(n => n.ToGet > 0 && n.Offer.Costs is null),
                last);
        }
    }

    // Buying is worth a little more than growing, and so are days: the cheapest way isn't always the one to go for.
    private static CrossWay Advise(CrossWay cheapest, CrossWay fastest, CrossWay buy) =>
        buy.Works && buy.Full <= cheapest.Full * Little ? buy
        : fastest.Unpriced <= cheapest.Unpriced && fastest.Full <= cheapest.Full * Little && cheapest.Dates!.Middle - fastest.Dates!.Middle >= Sooner ? fastest
        : cheapest;

    // The routes worth a look: the best ones with and without what's in the bags, and growing the crops from bought seeds.
    private static IEnumerable<IReadOnlyDictionary<int, CrossPair>> Routes(CrossTable table, CrossAim aim, IReadOnlyList<CrossPatch> patches, Func<int, SeedOffer> seed, Func<uint, SeedOffer> soil, DateTimeOffset now)
    {
        List<IReadOnlyDictionary<int, CrossPair>> routes = [];
        if (aim.Crops && (seed(aim.Target).CanGet || seed(aim.Target).Owned >= aim.Wanted))
        {
            routes.Add(new Dictionary<int, CrossPair>());
        }

        // What's gathered costs nothing, and what's in the bags could be sold.
        SeedOffer Free(int crop) => seed(crop) is var offer ? offer with { Price = offer.Costs } : new();
        SeedOffer Full(int crop) => Free(crop) is var offer ? offer with { Owned = offer.CanGet ? 0 : offer.Owned } : new();
        foreach (var goal in Enum.GetValues<CrossGoal>())
        {
            foreach (var offers in new[] { Free, Full })
            {
                if (table.For(aim.Target).Count > 0 && CrossPlanner.Route(table, new(aim.Target, aim.Wanted, goal, patches, offers, soil, now)) is { } route)
                {
                    routes.Add(route);
                }
            }
        }

        return routes.DistinctBy(r => string.Join(" ", r.OrderBy(p => p.Key).Select(p => $"{p.Key}:{p.Value.One}+{p.Value.Other}")));
    }
}
