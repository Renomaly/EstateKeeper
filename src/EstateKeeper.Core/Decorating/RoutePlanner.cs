using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Decorating;

/// <summary>How a shopping route weighs travel against gil (Renomaly approved the three, 2026-12-13).</summary>
public enum RouteStrategy
{
    /// <summary>Lowest cost, however many worlds it takes; ties go to fewer stops.</summary>
    MaximumSavings,

    /// <summary>An extra world or data centre only when it saves at least its threshold. The default.</summary>
    Balanced,

    /// <summary>Fewest data centre transfers, then fewest worlds to travel to, then lowest cost.</summary>
    Fastest,
}

/// <summary>One item to buy on the market board, with the listings a route may use.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Name">The item's name.</param>
/// <param name="Quantity">Pieces to buy.</param>
/// <param name="Listings">Usable listings on any world (fresh enough to act on; the caller filters).</param>
/// <param name="HomeReliable">Whether the home world's data for this item is complete and fresh, so a saving against it can be shown.</param>
public sealed record RouteNeed(uint ItemId, string Name, int Quantity, IReadOnlyList<MarketListing> Listings, bool HomeReliable = false)
{
    /// <summary>
    /// Gets what a gil merchant the run can reach charges for one, or null when none sells it. A merchant needs no
    /// other world, so each strategy weighs the market's lower price against the travel it takes (DalamudQA on PR 95:
    /// a data centre transfer was planned to save 3 gil).
    /// </summary>
    public long? MerchantUnit { get; init; }

    /// <summary>
    /// Gets listings past the list's age limit that may still save a trip (<see cref="PriceAge.Older"/>). Only
    /// <see cref="StrategyComparison.Compare"/> uses them, and only when they make a route travel less.
    /// </summary>
    public IReadOnlyList<MarketListing> OlderListings { get; init; } = [];
}

/// <summary>What a route may do. Reachability (attunement, Lifestream's answers, excluded worlds) arrives as data.</summary>
public sealed class RouteOptions
{
    /// <summary>Gets or sets the world the player is on, where the route starts.</summary>
    public string CurrentWorld { get; set; } = string.Empty;

    /// <summary>Gets or sets the player's home world, for savings and the trip home.</summary>
    public string HomeWorld { get; set; } = string.Empty;

    /// <summary>Gets or sets a world's data centre.</summary>
    public Func<string, string> DataCentreOf { get; set; } = _ => string.Empty;

    /// <summary>Gets or sets the worlds the route may visit (travel scope and reachability), or null for any world with a listing.</summary>
    public IReadOnlySet<string>? AllowedWorlds { get; set; }

    /// <summary>Gets or sets worlds the player excluded.</summary>
    public IReadOnlySet<string> ExcludedWorlds { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets what an extra world must save for Balanced to visit it (Renomaly's default 20,000 gil).</summary>
    public long WorldThreshold { get; set; } = 20_000;

    /// <summary>Gets or sets what a data centre transfer must save for Balanced to make it (Renomaly's default 100,000 gil).</summary>
    public long TransferThreshold { get; set; } = 100_000;

    /// <summary>Gets or sets the most extra pieces a purchase may bring (stacks can't be split).</summary>
    public int MaxExcess { get; set; }

    /// <summary>Gets or sets a value indicating whether the player goes home after the last stop.</summary>
    public bool ReturnHome { get; set; }
}

/// <summary>One item bought at one stop.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Name">The item's name.</param>
/// <param name="Quantity">Pieces bought here.</param>
/// <param name="Cost">Cost with tax.</param>
/// <param name="Listings">The listings to buy.</param>
public sealed record RouteLine(uint ItemId, string Name, int Quantity, long Cost, IReadOnlyList<MarketListing> Listings);

/// <summary>Pieces the route buys from a gil merchant because the market's price isn't worth its travel.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Name">The item's name.</param>
/// <param name="Quantity">Pieces bought there.</param>
/// <param name="UnitPrice">The merchant's price for one.</param>
public sealed record RouteMerchantLine(uint ItemId, string Name, int Quantity, long UnitPrice)
{
    /// <summary>Gets what the pieces cost.</summary>
    public long Cost => UnitPrice * Quantity;
}

/// <summary>One world on the route.</summary>
/// <param name="World">The world.</param>
/// <param name="DataCentre">Its data centre.</param>
/// <param name="Lines">What to buy there.</param>
public sealed record RouteStop(string World, string DataCentre, IReadOnlyList<RouteLine> Lines)
{
    /// <summary>Gets the stop's cost with tax.</summary>
    public long Cost => Lines.Sum(l => l.Cost);

    /// <summary>Gets the pieces bought at the stop.</summary>
    public int Pieces => Lines.Sum(l => l.Quantity);
}

/// <summary>Pieces of an item no allowed world can supply.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Name">The item's name.</param>
/// <param name="Short">Pieces left out.</param>
/// <param name="OnlyLargerStacks">Whether listings exist but only in stacks bigger than allowed.</param>
public sealed record RouteGap(uint ItemId, string Name, int Short, bool OnlyLargerStacks);

/// <summary>
/// A recommended route: the worlds in visiting order and what to buy on each. A heuristic, so it is "recommended",
/// never "optimal". Travel is counted in stops and transfers, never in time.
/// </summary>
/// <param name="Strategy">The strategy it was planned with.</param>
/// <param name="Stops">The worlds in visiting order: the current world, the rest of its data centre, then other data centres one at a time.</param>
/// <param name="Gaps">Pieces left out because nothing reachable sells them.</param>
/// <param name="Transfers">Data centre transfers on the way out (the trip home isn't counted).</param>
/// <param name="ReturnsHome">Whether the route ends with the trip home.</param>
/// <param name="Covered">Needed pieces the route buys (extra pieces from whole stacks aren't counted).</param>
public sealed record RoutePlan(RouteStrategy Strategy, IReadOnlyList<RouteStop> Stops, IReadOnlyList<RouteGap> Gaps, int Transfers, bool ReturnsHome, int Covered)
{
    /// <summary>Gets the pieces it buys from merchants instead of travelling for them.</summary>
    public IReadOnlyList<RouteMerchantLine> Merchant { get; init; } = [];

    /// <summary>Gets what those merchant pieces cost.</summary>
    public long MerchantCost => Merchant.Sum(m => m.Cost);

    /// <summary>Gets what the market board purchases cost with tax.</summary>
    public long MarketCost => Stops.Sum(s => s.Cost);

    /// <summary>Gets the route's cost: market board purchases with tax, and the merchant pieces it chose.</summary>
    public long Cost => MarketCost + MerchantCost;

    /// <summary>Gets the pieces it leaves out.</summary>
    public int Missing => Gaps.Sum(g => g.Short);

    /// <summary>Gets how many worlds it visits.</summary>
    public int Worlds => Stops.Count;

    /// <summary>Gets how many worlds it travels to: every stop except the world the player is already on.</summary>
    public int Trips { get; init; }

    /// <summary>Gets an item's cost on this route, or null when the route doesn't buy all of it.</summary>
    public long? CostOf(uint itemId) =>
        Gaps.Any(g => g.ItemId == itemId) ? null
        : Stops.SelectMany(s => s.Lines).Where(l => l.ItemId == itemId).Select(l => (long?)l.Cost)
            .Concat(Merchant.Where(m => m.ItemId == itemId).Select(m => (long?)m.Cost))
            .Aggregate((long?)null, (a, b) => (a ?? 0) + b);
}

/// <summary>
/// Plans which worlds to visit (plan Phase 3). Every strategy first covers as many pieces as the allowed worlds can
/// supply, and only then compares cost or travel, so no strategy looks cheaper by leaving items out. The method is a
/// deterministic add-then-drop search: start from the current world, add the world with the best net saving until none
/// qualifies, then try dropping each stop by moving its purchases onto the stops that remain. Consolidation only moves
/// a purchase; it never drops one. Each strategy then picks the best by its own rules from the routes found for all
/// three, so none shows a route that another one beats on its terms.
/// </summary>
public static class RoutePlanner
{
    /// <summary>Plans a route with one strategy.</summary>
    /// <param name="needs">What to buy on the market board.</param>
    /// <param name="strategy">The strategy.</param>
    /// <param name="options">Scope, thresholds and where the player is.</param>
    /// <returns>The route.</returns>
    public static RoutePlan Plan(IReadOnlyList<RouteNeed> needs, RouteStrategy strategy, RouteOptions options)
    {
        ArgumentNullException.ThrowIfNull(needs);
        ArgumentNullException.ThrowIfNull(options);
        var search = new Search(needs, options);
        return search.Build(strategy, search.Solve(strategy));
    }

    /// <summary>Plans a route with each strategy, sharing the search between them.</summary>
    /// <param name="needs">What to buy on the market board.</param>
    /// <param name="strategies">The strategies.</param>
    /// <param name="options">Scope, thresholds and where the player is.</param>
    /// <returns>One route per strategy, in the same order.</returns>
    public static IReadOnlyList<RoutePlan> PlanAll(IReadOnlyList<RouteNeed> needs, IReadOnlyList<RouteStrategy> strategies, RouteOptions options)
    {
        ArgumentNullException.ThrowIfNull(needs);
        ArgumentNullException.ThrowIfNull(strategies);
        ArgumentNullException.ThrowIfNull(options);
        var search = new Search(needs, options);
        return strategies.Select(s => search.Build(s, search.Solve(s))).ToList();
    }

    /// <summary>Plans the route that buys everything it can on one world, for comparing savings.</summary>
    /// <param name="needs">What to buy.</param>
    /// <param name="world">The world.</param>
    /// <param name="options">Options; scope and exclusions are ignored for this one world.</param>
    /// <returns>The one-stop route.</returns>
    public static RoutePlan PlanOn(IReadOnlyList<RouteNeed> needs, string world, RouteOptions options)
    {
        ArgumentNullException.ThrowIfNull(needs);
        ArgumentNullException.ThrowIfNull(options);
        var only = new RouteOptions
        {
            CurrentWorld = world,
            HomeWorld = options.HomeWorld,
            DataCentreOf = options.DataCentreOf,
            AllowedWorlds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { world },
            MaxExcess = options.MaxExcess,
        };
        var search = new Search(needs, only);
        return search.Build(RouteStrategy.MaximumSavings, search.All);
    }

    /// <summary>
    /// The cheapest set of worlds by exhaustive search, for tests on small cases: full coverage first, then cost plus
    /// the strategy's travel penalties. Null when there are more than <paramref name="maxWorlds"/> candidate worlds.
    /// </summary>
    /// <param name="needs">What to buy.</param>
    /// <param name="strategy">The strategy whose objective to use.</param>
    /// <param name="options">The options.</param>
    /// <param name="maxWorlds">Most candidate worlds to try (2^n sets).</param>
    /// <returns>The best route found by trying every set of worlds.</returns>
    public static RoutePlan? Exhaustive(IReadOnlyList<RouteNeed> needs, RouteStrategy strategy, RouteOptions options, int maxWorlds = 12)
    {
        ArgumentNullException.ThrowIfNull(needs);
        ArgumentNullException.ThrowIfNull(options);
        var search = new Search(needs, options);
        if (search.WorldCount > maxWorlds)
        {
            return null;
        }

        var target = search.Evaluate(search.All).Covered;
        ulong best = search.All;
        var bestScore = search.Score(strategy, search.Evaluate(search.All), search.All);
        for (ulong set = 0; set <= search.All; set++)
        {
            var result = search.Evaluate(set);
            if (result.Covered < target)
            {
                continue;
            }

            var score = search.Score(strategy, result, set);
            if (score.CompareTo(bestScore) < 0)
            {
                best = set;
                bestScore = score;
            }
        }

        return search.Build(strategy, best);
    }

    private readonly record struct Outcome(int Covered, long Cost);

    private sealed class Search
    {
        private readonly IReadOnlyList<RouteNeed> needs;
        private readonly RouteOptions options;
        private readonly List<string> worlds;
        private readonly List<string> centres;
        private readonly ulong[] itemWorlds;
        private readonly List<MarketListing>[] usable;
        private readonly Dictionary<(int Item, ulong Mask), ListingSelection> memo = [];
        private readonly string startCentre;
        private readonly Dictionary<string, int> worldIndex;
        private List<ulong>? candidates;

        public Search(IReadOnlyList<RouteNeed> needs, RouteOptions options)
        {
            this.needs = needs;
            this.options = options;
            var compare = StringComparer.OrdinalIgnoreCase;
            bool Allowed(string world) =>
                world.Length > 0 && !options.ExcludedWorlds.Contains(world) && (options.AllowedWorlds is null || options.AllowedWorlds.Contains(world));

            // At most 64 worlds fit the bit sets; a region has about half that. Busiest worlds first if there are ever more.
            worlds = needs.SelectMany(n => n.Quantity > 0 ? n.Listings : [])
                .Where(l => l.Quantity > 0 && l.Unit > 0 && Allowed(l.World))
                .GroupBy(l => l.World, compare)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, compare)
                .Take(64)
                .Select(g => g.Key)
                .OrderBy(w => w, compare)
                .ToList();
            centres = worlds.Select(options.DataCentreOf).ToList();
            startCentre = options.CurrentWorld.Length > 0 ? options.DataCentreOf(options.CurrentWorld) : string.Empty;
            var index = worlds.Select((w, i) => (w, i)).ToDictionary(p => p.w, p => p.i, compare);
            worldIndex = index;
            usable = new List<MarketListing>[needs.Count];
            itemWorlds = new ulong[needs.Count];
            for (var i = 0; i < needs.Count; i++)
            {
                usable[i] = needs[i].Quantity > 0
                    ? needs[i].Listings.Where(l => l.Quantity > 0 && l.Unit > 0 && index.ContainsKey(l.World)).ToList()
                    : [];
                foreach (var listing in usable[i])
                {
                    itemWorlds[i] |= 1UL << index[listing.World];
                }
            }
        }

        public int WorldCount => worlds.Count;

        public ulong All => worlds.Count == 64 ? ulong.MaxValue : (1UL << worlds.Count) - 1;

        public Outcome Evaluate(ulong set)
        {
            var covered = 0;
            long cost = 0;
            for (var i = 0; i < needs.Count; i++)
            {
                var pick = Pick(i, set);
                var merchant = FromMerchant(i, pick);
                covered += Math.Min(pick.Quantity + merchant, needs[i].Quantity);
                cost += pick.Cost + (merchant * (needs[i].MerchantUnit ?? 0));
            }

            return new Outcome(covered, cost);
        }

        /// <summary>Lower is better. Coverage is compared before this is used.</summary>
        public (long A, long B, long C) Score(RouteStrategy strategy, Outcome outcome, ulong set)
        {
            var stops = Used(set);
            var count = System.Numerics.BitOperations.PopCount(stops);
            var transfers = Transfers(stops);
            return strategy switch
            {
                RouteStrategy.MaximumSavings => (outcome.Cost, count, transfers),
                RouteStrategy.Fastest => (transfers, Trips(stops), outcome.Cost),
                _ => (outcome.Cost + Penalty(stops), count, transfers),
            };
        }

        /// <summary>The best candidate by the strategy's own rules. Every candidate buys as many pieces as the allowed worlds can supply.</summary>
        public ulong Solve(RouteStrategy strategy) => Used(Candidates().MinBy(set => Score(strategy, Evaluate(set), set)));

        /// <summary>
        /// The routes every strategy chooses from: each strategy's starting set, consolidated each strategy's way. One
        /// greedy path can miss a route another finds: Balanced once cost 70 gil beside a Fastest of 28 with the same
        /// travel (DalamudQA, 2026-12-23).
        /// </summary>
        private List<ulong> Candidates()
        {
            if (candidates is not null)
            {
                return candidates;
            }

            var target = Evaluate(All).Covered;
            var found = new List<ulong>();
            foreach (var start in new[] { Used(All), Add(target), Cover(target) }.Distinct())
            {
                // Drop stops that cost nothing to lose, those that save less than their threshold, and all it can.
                found.Add(Drop(start, target, (_, _) => 0, strict: false));
                found.Add(Drop(start, target, Threshold, strict: true));
                found.Add(Drop(start, target, (_, _) => long.MaxValue, strict: true));
            }

            return candidates = found.Where(set => Evaluate(set).Covered >= target).Distinct().ToList();
        }

        public RoutePlan Build(RouteStrategy strategy, ulong set)
        {
            var compare = StringComparer.OrdinalIgnoreCase;
            var lines = new Dictionary<string, List<RouteLine>>(compare);
            var gaps = new List<RouteGap>();
            var merchant = new List<RouteMerchantLine>();
            var covered = 0;
            for (var i = 0; i < needs.Count; i++)
            {
                var need = needs[i];
                if (need.Quantity <= 0)
                {
                    continue;
                }

                var pick = Pick(i, set);
                var fromMerchant = FromMerchant(i, pick);
                covered += Math.Min(pick.Quantity + fromMerchant, need.Quantity);
                if (fromMerchant > 0)
                {
                    merchant.Add(new RouteMerchantLine(need.ItemId, need.Name, fromMerchant, need.MerchantUnit ?? 0));
                }

                foreach (var group in pick.Picked.Select(p => usable[i][p]).GroupBy(l => l.World, compare))
                {
                    if (!lines.TryGetValue(group.Key, out var list))
                    {
                        lines[group.Key] = list = [];
                    }

                    var bought = group.OrderBy(l => l.Unit).ToList();
                    list.Add(new RouteLine(need.ItemId, need.Name, bought.Sum(l => l.Quantity), bought.Sum(l => l.Cost), bought));
                }

                if (pick.Short > 0 && fromMerchant == 0)
                {
                    gaps.Add(new RouteGap(need.ItemId, need.Name, pick.Short, pick.OnlyLargerStacks));
                }
            }

            // Itinerary: the current world, the rest of its data centre, then other data centres one at a time.
            var stops = lines
                .Select(kv => new RouteStop(kv.Key, options.DataCentreOf(kv.Key), kv.Value))
                .OrderBy(s => compare.Equals(s.World, options.CurrentWorld) ? 0 : compare.Equals(s.DataCentre, startCentre) ? 1 : 2)
                .ThenBy(s => s.DataCentre, compare)
                .ThenBy(s => s.World, compare)
                .ToList();
            var transfers = stops.Select(s => s.DataCentre).Distinct(compare).Count(dc => !compare.Equals(dc, startCentre));
            return new RoutePlan(strategy, stops, gaps, transfers, options.ReturnHome && stops.Count > 0, covered)
            {
                Trips = stops.Count(s => !compare.Equals(s.World, options.CurrentWorld)),
                Merchant = merchant,
            };
        }

        private ListingSelection Pick(int item, ulong set)
        {
            var mask = set & itemWorlds[item];
            if (memo.TryGetValue((item, mask), out var pick))
            {
                return pick;
            }

            var need = needs[item];
            if (mask == 0)
            {
                pick = ListingSelection.Nothing(need.Quantity);
            }
            else if (mask == itemWorlds[item])
            {
                pick = ListingSelector.Choose(usable[item], need.Quantity, options.MaxExcess);
            }
            else
            {
                // Choose over the allowed listings, then map the picks back to the item's full list.
                var map = new List<int>();
                var subset = new List<MarketListing>();
                for (var l = 0; l < usable[item].Count; l++)
                {
                    if ((mask & (1UL << WorldIndex(usable[item][l].World))) != 0)
                    {
                        map.Add(l);
                        subset.Add(usable[item][l]);
                    }
                }

                var chosen = ListingSelector.Choose(subset, need.Quantity, options.MaxExcess);
                pick = chosen with { Picked = chosen.Picked.Select(p => map[p]).ToList() };
            }

            // The merchant sells every piece when that costs no more than the market, or than the market's part and
            // the merchant's rest, by the rules Acquisition uses for one item.
            if (need.MerchantUnit is { } unit && pick.Picked.Count > 0 && unit * need.Quantity <= pick.Cost + (unit * pick.Short))
            {
                pick = ListingSelection.Nothing(need.Quantity);
            }

            memo[(item, mask)] = pick;
            return pick;
        }

        /// <summary>The pieces the merchant sells: whatever the market pick leaves, when a merchant sells the item.</summary>
        private int FromMerchant(int item, ListingSelection pick) => needs[item].MerchantUnit is null ? 0 : pick.Short;

        private int WorldIndex(string world) => worldIndex[world];

        /// <summary>The worlds of the set that the cheapest assignment actually buys from.</summary>
        private ulong Used(ulong set)
        {
            ulong used = 0;
            for (var i = 0; i < needs.Count; i++)
            {
                foreach (var p in Pick(i, set).Picked)
                {
                    used |= 1UL << WorldIndex(usable[i][p].World);
                }
            }

            return used;
        }

        private int Trips(ulong stops) => Enumerable.Range(0, worlds.Count).Count(w => (stops & (1UL << w)) != 0 && !IsCurrent(w));

        private int Transfers(ulong set)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var w = 0; w < worlds.Count; w++)
            {
                if ((set & (1UL << w)) != 0 && !centres[w].Equals(startCentre, StringComparison.OrdinalIgnoreCase))
                {
                    seen.Add(centres[w]);
                }
            }

            return seen.Count;
        }

        private bool IsCurrent(int world) => worlds[world].Equals(options.CurrentWorld, StringComparison.OrdinalIgnoreCase);

        /// <summary>What Balanced asks a set of stops to justify: a threshold per world beyond the current one, a bigger one per transfer.</summary>
        private long Penalty(ulong stops)
        {
            long total = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var w = 0; w < worlds.Count; w++)
            {
                if ((stops & (1UL << w)) == 0 || IsCurrent(w))
                {
                    continue;
                }

                var away = !centres[w].Equals(startCentre, StringComparison.OrdinalIgnoreCase);
                total += away && seen.Add(centres[w]) ? options.TransferThreshold : options.WorldThreshold;
            }

            return total;
        }

        /// <summary>What visiting <paramref name="world"/> must save, given the other stops: a transfer when it is the only stop on its data centre.</summary>
        private long Threshold(int world, ulong others)
        {
            if (IsCurrent(world))
            {
                return 0;
            }

            if (centres[world].Equals(startCentre, StringComparison.OrdinalIgnoreCase))
            {
                return options.WorldThreshold;
            }

            for (var w = 0; w < worlds.Count; w++)
            {
                if (w != world && (others & (1UL << w)) != 0 && centres[w].Equals(centres[world], StringComparison.OrdinalIgnoreCase))
                {
                    return options.WorldThreshold;
                }
            }

            return options.TransferThreshold;
        }

        /// <summary>Balanced, adding: more coverage always qualifies; otherwise the world must save at least its threshold.</summary>
        private ulong Add(int target)
        {
            ulong set = 0;
            for (var w = 0; w < worlds.Count; w++)
            {
                if (IsCurrent(w))
                {
                    set |= 1UL << w;
                }
            }

            while (true)
            {
                var now = Evaluate(set);
                var best = -1;
                (int Covered, long Net) bestGain = (0, 0);
                for (var w = 0; w < worlds.Count; w++)
                {
                    var bit = 1UL << w;
                    if ((set & bit) != 0)
                    {
                        continue;
                    }

                    var with = Evaluate(set | bit);
                    var covered = with.Covered - now.Covered;
                    var threshold = Threshold(w, set);

                    // Net of the threshold, so a nearby world beats a transfer that saves only a little more.
                    var net = now.Cost - with.Cost - threshold;
                    var qualifies = covered > 0 || (now.Covered >= target && now.Cost - with.Cost >= threshold && now.Cost - with.Cost > 0);
                    if (!qualifies)
                    {
                        continue;
                    }

                    if (best < 0 || covered > bestGain.Covered || (covered == bestGain.Covered && net > bestGain.Net))
                    {
                        best = w;
                        bestGain = (covered, net);
                    }
                }

                if (best < 0)
                {
                    return set;
                }

                set |= 1UL << best;
            }
        }

        /// <summary>Fastest: cover everything with the fewest transfers, then the fewest worlds.</summary>
        private ulong Cover(int target)
        {
            ulong set = 0;
            for (var w = 0; w < worlds.Count; w++)
            {
                if (IsCurrent(w) && Evaluate(1UL << w).Covered > 0)
                {
                    set |= 1UL << w;
                }
            }

            while (Evaluate(set).Covered < target)
            {
                var now = Evaluate(set);
                var best = -1;
                (int NoTransfer, int Covered, long Cost) bestKey = default;
                for (var w = 0; w < worlds.Count; w++)
                {
                    var bit = 1UL << w;
                    if ((set & bit) != 0)
                    {
                        continue;
                    }

                    var with = Evaluate(set | bit);
                    if (with.Covered <= now.Covered)
                    {
                        continue;
                    }

                    var key = (Transfers(set | bit) == Transfers(set) ? 1 : 0, with.Covered - now.Covered, -with.Cost);
                    if (best < 0 || key.CompareTo(bestKey) > 0)
                    {
                        best = w;
                        bestKey = key;
                    }
                }

                if (best < 0)
                {
                    break;
                }

                set |= 1UL << best;
            }

            return set;
        }

        /// <summary>
        /// Consolidation: drops a stop when its purchases can move to the stops that remain for less than the stop's
        /// threshold (strict) or for no more than it (not strict). Coverage never falls. Cheapest move first.
        /// </summary>
        private ulong Drop(ulong set, int target, Func<int, ulong, long> threshold, bool strict)
        {
            while (true)
            {
                var now = Evaluate(set);
                var best = -1;
                var bestExtra = long.MaxValue;
                for (var w = 0; w < worlds.Count; w++)
                {
                    var bit = 1UL << w;
                    if ((set & bit) == 0)
                    {
                        continue;
                    }

                    var without = Evaluate(set & ~bit);
                    if (without.Covered < Math.Min(target, now.Covered))
                    {
                        continue;
                    }

                    var extra = without.Cost - now.Cost;
                    var limit = threshold(w, set & ~bit);
                    var ok = strict ? extra < limit : extra <= limit;
                    if (ok && extra < bestExtra)
                    {
                        best = w;
                        bestExtra = extra;
                    }
                }

                if (best < 0)
                {
                    return set;
                }

                set &= ~(1UL << best);
            }
        }
    }
}

/// <summary>One strategy's figures, for choosing between them.</summary>
/// <param name="Plan">The route.</param>
/// <param name="Savings">Gil saved against buying the same items on the home world, or null when there isn't enough reliable home data.</param>
/// <param name="SavingsItems">How many items the saving covers.</param>
/// <param name="LeftOut">Pieces this strategy leaves out that another one buys.</param>
public sealed record StrategyResult(RoutePlan Plan, long? Savings, int SavingsItems, int LeftOut)
{
    /// <summary>Gets the note shown first when strategies cover different numbers of pieces, or null.</summary>
    public string? CoverageNote => LeftOut > 0 ? $"{Label(Plan.Strategy)} leaves out {LeftOut} piece{(LeftOut == 1 ? string.Empty : "s")}" : null;

    /// <summary>Gets the saving as text: a figure with how many items it covers, or that there isn't enough data.</summary>
    public string SavingsText(int items) =>
        Savings is { } gil && SavingsItems > 0
            ? $"{gil:N0} gil saved on {SavingsItems} of {items} item{(items == 1 ? string.Empty : "s")}"
            : "Not enough price data";

    /// <summary>Gets a strategy's name as players see it.</summary>
    public static string Label(RouteStrategy strategy) => strategy switch
    {
        RouteStrategy.MaximumSavings => "Maximum Savings",
        RouteStrategy.Fastest => "Fastest",
        _ => "Balanced",
    };
}

/// <summary>
/// The three strategies side by side (plan Phase 3): estimated total, worlds, transfers, pieces covered and missing,
/// and savings against the home world. Savings count only items whose home-world data is complete and fresh and that
/// both plans buy in full; otherwise the comparison says there isn't enough price data. No times, and nothing is
/// called optimal.
/// </summary>
/// <param name="Results">Maximum Savings, Balanced, Fastest.</param>
/// <param name="Home">The plan that buys what it can on the home world.</param>
/// <param name="Items">How many items were planned.</param>
public sealed record StrategyComparison(IReadOnlyList<StrategyResult> Results, RoutePlan Home, int Items)
{
    /// <summary>Gets the result for a strategy.</summary>
    public StrategyResult Of(RouteStrategy strategy) => Results.First(r => r.Plan.Strategy == strategy);

    /// <summary>Compares the three strategies for the same needs.</summary>
    /// <param name="needs">What to buy.</param>
    /// <param name="options">The options.</param>
    /// <returns>The comparison.</returns>
    public static StrategyComparison Compare(IReadOnlyList<RouteNeed> needs, RouteOptions options)
    {
        ArgumentNullException.ThrowIfNull(needs);
        ArgumentNullException.ThrowIfNull(options);
        var home = RoutePlanner.PlanOn(needs, options.HomeWorld, options);
        var plans = RoutePlanner.PlanAll(needs, [RouteStrategy.MaximumSavings, RouteStrategy.Balanced, RouteStrategy.Fastest], options)
            .Select(p => WithLessTravel(p, needs, options)).ToList();
        var most = plans.Max(p => p.Covered);
        var results = plans.Select(plan =>
        {
            long saved = 0;
            var counted = 0;
            foreach (var need in needs.Where(n => n.Quantity > 0 && n.HomeReliable))
            {
                if (home.CostOf(need.ItemId) is { } atHome && plan.CostOf(need.ItemId) is { } onRoute)
                {
                    saved += atHome - onRoute;
                    counted++;
                }
            }

            return new StrategyResult(plan, counted > 0 ? saved : null, counted, most - plan.Covered);
        }).ToList();
        return new StrategyComparison(results, home, needs.Count(n => n.Quantity > 0));
    }

    // A trip isn't worth it only because nearer prices are a day old: a data centre transfer was recommended to pay 16 gil
    // for what costs 40 at home (DalamudQA, 2026-12-28). So the pieces the route travels for may come from older listings
    // when that saves a trip, unless the trip saves more than such a trip has to. Maximum Savings travels for any saving.
    // An older listing never counts as cheaper than the prices it stands in for. It's often gone, and a plan of 1.5 million
    // gil read as 520,000 (DalamudQA, 2026-12-28).
    private static RoutePlan WithLessTravel(RoutePlan plan, IReadOnlyList<RouteNeed> needs, RouteOptions options)
    {
        if (plan.Strategy == RouteStrategy.MaximumSavings || plan.Trips == 0)
        {
            return plan;
        }

        var away = plan.Stops.Where(s => !s.World.Equals(options.CurrentWorld, StringComparison.OrdinalIgnoreCase)).SelectMany(s => s.Lines).Select(l => l.ItemId).ToHashSet();
        if (!needs.Any(n => n.OlderListings.Count > 0 && away.Contains(n.ItemId)))
        {
            return plan;
        }

        var dearest = plan.Stops.SelectMany(s => s.Lines).GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.SelectMany(l => l.Listings).Max(l => l.Unit));
        var near = RoutePlanner.Plan([.. needs.Select(n => away.Contains(n.ItemId) ? n with { Listings = [.. n.Listings, .. n.OlderListings.Select(l => l.NoCheaperThan(dearest[n.ItemId]))] } : n)], plan.Strategy, options);
        var (transfers, trips) = (plan.Transfers - near.Transfers, plan.Trips - near.Trips);
        if (near.Covered < plan.Covered || transfers < 0 || (transfers == 0 && trips <= 0))
        {
            return plan;
        }

        // Older stacks can also fit together with fresh ones that couldn't be used without them. That's a saving that may not
        // be there. Compared before tax, which is rounded down for each stack.
        if (Goods(near) < Goods(plan))
        {
            return plan;
        }

        // The first world after a transfer counts as the transfer, as it does when a route is planned.
        var worth = (transfers * options.TransferThreshold) + (Math.Max(0, trips - transfers) * options.WorldThreshold);
        return near.Cost - plan.Cost <= worth ? near : plan;

        static long Goods(RoutePlan route) => route.MerchantCost + route.Stops.SelectMany(s => s.Lines).SelectMany(l => l.Listings).Sum(l => l.Unit * l.Quantity);
    }
}
