using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>How much of an item is kept for each plan.</summary>
/// <param name="Item">The seed, soil or crop.</param>
/// <param name="Held">How many the player has.</param>
/// <param name="Plans">For each plan, in their order: how many are kept for it, and how many it still takes.</param>
public sealed record CrossKept(uint Item, int Held, IReadOnlyList<(int Kept, int Takes)> Plans)
{
    /// <summary>Gets how many are for no plan, so other beds can have them.</summary>
    public int Free => Held - Plans.Sum(p => p.Kept);

    /// <summary>Gets how many are missing for all plans.</summary>
    public int Missing => Plans.Sum(p => p.Takes - p.Kept);

    /// <summary>Gets a value indicating whether more than one plan needs it and there isn't enough for all of them.</summary>
    public bool Contested => Missing > 0 && Plans.Count(p => p.Takes > 0) > 1;
}

/// <summary>
/// Shares beds, seeds and soils out between the player's plans: "explicit resource reservations … Players should be able
/// to prioritise, pause or reorder competing plans" (Renomaly, 2026-12-26). The first plan gets what it needs first, for
/// all of its steps and with the seeds that are crossed on the way, and the next one what's left. A patch in which
/// something of a plan grows stays that plan's until it's harvested, whatever the order says. Beds without a plan get what
/// no plan needs.
/// </summary>
public sealed class CrossShares
{
    private readonly List<(CrossUse Use, CrossProgress Progress, Dictionary<uint, int> Kept, Dictionary<uint, int> Buys)> plans = [];
    private readonly IReadOnlyCollection<Estate> homes;
    private readonly Func<uint, int> held;

    /// <summary>Initializes a new instance of the <see cref="CrossShares"/> class.</summary>
    /// <param name="uses">The plans, the one that goes first in front.</param>
    /// <param name="homes">The player's homes, and those shared with them.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    /// <param name="now">The time now.</param>
    /// <param name="log">What the player's harvests gave, or null.</param>
    public CrossShares(IReadOnlyCollection<CrossUse> uses, IReadOnlyCollection<Estate> homes, Func<uint, int> held, DateTimeOffset now, HarvestLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(homes);
        ArgumentNullException.ThrowIfNull(held);
        (this.homes, this.held) = (homes, held);
        Dictionary<uint, int> left = [];
        List<Dictionary<uint, int>> takes = [];
        var all = uses.Select(u => (Use: u, Progress: new CrossProgress(u, homes, now))).Select(p => (p.Use, p.Progress, p.Progress.Takes)).ToList();

        // What a plan bought for itself stays with it, whichever goes first. Otherwise both would buy the same again.
        int Bought(uint item) => all.Skip(plans.Count + 1).Where(o => !o.Use.Away).Sum(o => Math.Min(o.Takes.GetValueOrDefault(item), o.Progress.LeftOfTrips(item)));
        foreach (var (use, progress, most) in all)
        {
            // What another character has for its plan isn't in these bags.
            Dictionary<uint, int> needs = use.Away ? [] : new(most), kept = [], buys = [];

            // What it buys although it also grows it: a few seeds to start with, and the last crops.
            if (!progress.Done && !use.Away)
            {
                // Until the last cross is harvested, nobody knows whether the last ones have to be bought at all.
                var ((seeds, last), waits) = (progress.Buys(held, log), progress.Crossing);
                foreach (var (crop, count) in seeds.Where(s => s.Value > 0))
                {
                    buys[Crops.Find(crop)!.Seed] = count - (waits && crop == use.Target ? Math.Min(count, use.Strategy.BuysLast) : 0);
                }

                if (use is { Crops: true, Strategy.BuysLast: > 0 and var lasts } && Crops.Find(use.Target) is { } target)
                {
                    needs[target.Item] = waits ? lasts - last : lasts;
                    left[target.Item] = kept[target.Item] = lasts - last;
                    buys[target.Item] = waits ? 0 : last;
                }
            }

            foreach (var (item, need) in needs.Where(n => !kept.ContainsKey(n.Key)))
            {
                var have = left.TryGetValue(item, out var rest) ? rest : held(item);
                kept[item] = Math.Min(Math.Max(0, have - Bought(item)), need);
                left[item] = have - kept[item];
            }

            plans.Add((use, progress, kept, buys));
            takes.Add(needs);
        }

        Kept =
        [
            .. from item in takes.SelectMany(t => t.Keys).Distinct()
               let shares = plans.Select((p, n) => (p.Kept.GetValueOrDefault(item), takes[n].GetValueOrDefault(item))).ToList()
               select new CrossKept(item, Math.Max(held(item), shares.Sum(s => s.Item1)), shares),
        ];
    }

    /// <summary>Gets each plan and how far it is, in their order.</summary>
    public IReadOnlyList<(CrossUse Use, CrossProgress Progress)> Plans => [.. plans.Select(p => (p.Use, p.Progress))];

    /// <summary>Gets what's kept for them, item by item.</summary>
    public IReadOnlyList<CrossKept> Kept { get; }

    /// <summary>
    /// Gets what the player still has to buy or gather for them, and how many of each they need for that, with those they have.
    /// Of the seeds that some plan crosses itself, only those it starts with are bought.
    /// </summary>
    public IReadOnlyList<(uint Item, int Need, int Missing)> ToGet => Gets(plans.Select(p => p.Use));

    /// <summary>Gets the same for one of the plans.</summary>
    /// <param name="use">The plan.</param>
    public IReadOnlyList<(uint Item, int Need, int Missing)> For(CrossUse use) => Gets([use]);

    /// <summary>Gets the crops whose seeds a plan still needs: those it has to get, and those it's still to cross.</summary>
    public IReadOnlySet<int> Needs =>
        plans.Where(p => p.Use.DoneAt is null).SelectMany(p => p.Use.Plantings).Where(p => p is { PlantedAt: null, Grows: false }).Select(p => p.Gives)
            .Concat(from item in ToGet
                    where item.Missing > 0
                    from crop in Crops.All
                    where crop.Seed == item.Item
                    select crop.Id)
            .ToHashSet();

    /// <summary>Gets how many of an item are kept for a plan.</summary>
    public int Of(CrossUse use, uint item) => plans.Find(p => p.Use == use).Kept?.GetValueOrDefault(item) ?? 0;

    /// <summary>Gets how many of an item the player has for a plan: all but what's kept for the other plans.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="item">The item.</param>
    public int Has(CrossUse use, uint item) => Math.Max(0, held(item) - plans.Where(p => p.Use != use).Sum(p => p.Kept.GetValueOrDefault(item)));

    /// <summary>Leaves the crops that stay for more crosses in their beds, also once they're ripe, and no others.</summary>
    public void Mark() => Mark(homes, plans.SelectMany(p => p.Progress.Kept));

    /// <summary>Leaves some crops in their beds once they're ripe, and no others.</summary>
    /// <param name="homes">The player's homes, and those shared with them.</param>
    /// <param name="kept">The beds with those crops.</param>
    public static void Mark(IEnumerable<Estate> homes, IEnumerable<Bed> kept)
    {
        ArgumentNullException.ThrowIfNull(homes);
        var stay = kept.ToHashSet();
        foreach (var bed in homes.SelectMany(h => h.Garden is { } garden ? garden.Planters.Concat(garden.Stored) : []).SelectMany(p => p.Beds))
        {
            bed.StaysForPlan = stay.Contains(bed);
        }
    }

    /// <summary>Gets how many of an item no plan needs.</summary>
    public int Free(uint item) => held(item) - plans.Sum(p => p.Kept.GetValueOrDefault(item));

    /// <summary>
    /// Gets the plan that keeps a patch, or null when its beds are free for whatever the player wants. A plan that's done
    /// keeps none, though its last crops may still grow there (DalamudQA, 2026-12-29).
    /// </summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch.</param>
    public CrossUse? Keeps(Guid home, Planter planter)
    {
        ArgumentNullException.ThrowIfNull(planter);
        return Queue(home, planter.Place).FirstOrDefault(u => u.DoneAt is null) is { } use && !(use.Paused && !use.KeepsBeds) ? use : null;
    }

    /// <summary>
    /// Gets the plan of another character that a patch belongs to, or null. Nothing at all is done there while the player is
    /// on this one: "Another character never touches a plan's beds or supplies" (specification approved by Renomaly, 2026-12-26).
    /// </summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch.</param>
    public CrossUse? Away(Guid home, Planter planter)
    {
        ArgumentNullException.ThrowIfNull(planter);
        return Queue(home, planter.Place) is [{ Away: true } use, ..]
            && (Keeps(home, planter) == use || plans.Find(p => p.Use == use).Progress.Patches.Any(p => p.Grows && (p.Home, p.Patch) == (home, planter.Place))) ? use : null;
    }

    /// <summary>Gets the plans a patch is kept for, the one that has it now in front.</summary>
    /// <param name="home">The home.</param>
    /// <param name="patch">The patch's number.</param>
    public IReadOnlyList<CrossUse> Queue(Guid home, int patch) =>
    [
        .. from plan in plans.Select((p, n) => (p.Use, p.Progress, At: n))
           from place in plan.Progress.Patches
           where (place.Home, place.Patch) == (home, patch)

           // What grows is never cleared for another plan. One that's paused lends its free beds, unless the player said no.
           orderby place.Grows ? 0 : plan.Use.Paused && !plan.Use.KeepsBeds ? 2 : 1, plan.At
           select plan.Use,
    ];

    /// <summary>Gets the beds of a patch that belong to a plan already.</summary>
    /// <param name="use">The plan that has the patch.</param>
    /// <param name="home">The home.</param>
    /// <param name="patch">The patch's number.</param>
    public IReadOnlySet<int> BedsOf(CrossUse use, Guid home, int patch) => plans.Find(p => p.Use == use).Progress?.BedsOf(home, patch) ?? new HashSet<int>();

    /// <summary>Gets what there is to plant in a garden for all plans.</summary>
    /// <param name="home">The home.</param>
    /// <param name="harvests">Whether crops that are ready are harvested before that.</param>
    /// <param name="holds">Whether nothing may be used in a bed, because a round broke off there, or null.</param>
    /// <param name="byHand">Whether the player does it. Then a temporary seed that still stands is theirs to pull out as well.</param>
    public CrossTending In(Estate home, bool harvests, Func<Bed, bool>? holds = null, bool byHand = false)
    {
        ArgumentNullException.ThrowIfNull(home);
        var parts = plans.Select(p => (p.Use, Tending: p.Progress.In(home, harvests, i => p.Kept.GetValueOrDefault(i), holds, (at, patch) => Mine(p.Use, at, patch)))).ToList();
        return parts.Count == 0 ? CrossTending.None : new(
            parts.Where(p => p.Use.DoneAt is null).SelectMany(p => p.Tending.Patches).ToHashSet(),
            [.. parts.SelectMany(p => p.Tending.Steps), .. byHand ? plans.SelectMany(p => p.Progress.Swaps(home, i => p.Kept.GetValueOrDefault(i) + Math.Max(0, Free(i)))) : []],
            parts.Select(p => p.Tending.Lacks).FirstOrDefault(l => l != 0)) { After = parts.SelectMany(p => p.Tending.After).ToHashSet(), Feeds = parts.SelectMany(p => p.Tending.Feeds).ToHashSet() };
    }

    /// <summary>Gets what there is to plant in a garden for one plan, whether or not its seeds and soils are there.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="home">The home.</param>
    public IReadOnlyList<TendStep> Wants(CrossUse use, Estate home)
    {
        static int Plenty(uint item) => int.MaxValue / 2;
        ArgumentNullException.ThrowIfNull(home);
        return plans.Find(p => p.Use == use).Progress is not { } progress ? []
            : [.. progress.In(home, harvests: true, Plenty, mine: (at, patch) => Mine(use, at, patch)).Steps, .. progress.Swaps(home, Plenty), .. progress.Feeds(home)];
    }

    /// <summary>Notes for all plans which patches have been planted and harvested.</summary>
    /// <param name="log">What the player's harvests gave, or null.</param>
    /// <returns>Whether there was something new, and what was harvested for which plan.</returns>
    public (bool New, IReadOnlyList<(CrossUse Use, CrossSowing Sowing)> Harvested) Observe(HarvestLog? log = null)
    {
        var found = false;
        List<(CrossUse, CrossSowing)> harvested = [];
        foreach (var plan in plans)
        {
            var (news, over) = plan.Progress.Observe((home, patch) => Mine(plan.Use, home, patch), log);
            found |= news;
            harvested.AddRange(over.Select(s => (plan.Use, s)));
        }

        Mark();
        return (found, harvested);
    }

    private IReadOnlyList<(uint Item, int Need, int Missing)> Gets(IEnumerable<CrossUse> uses)
    {
        var some = uses.ToHashSet();
        return
        [
            .. from kept in Kept
               let parts = kept.Plans.Select((p, n) => (p.Kept, p.Takes, Plan: plans[n])).Where(p => some.Contains(p.Plan.Use)).ToList()
               let missing = parts.Sum(p => p.Plan.Use.Strategy.Crosses.Keys.Any(c => Crops.Find(c)?.Seed == kept.Item) ? p.Plan.Buys.GetValueOrDefault(kept.Item) : p.Takes - p.Kept)
               where missing > 0
               select (kept.Item, parts.Sum(p => p.Kept) + missing, missing),
        ];
    }

    private bool Mine(CrossUse use, Guid home, int patch) => Queue(home, patch) is [var first, ..] && first == use;
}

/// <summary>One plan in the order of all, with what grows for it already.</summary>
/// <param name="Plan">The plan.</param>
/// <param name="Growing">What it has planted.</param>
/// <param name="Grown">How many of the wanted crops have been harvested, when it's the crops the player wants.</param>
public sealed record CrossTurn(CrossOutlook Plan, IReadOnlyList<CrossGrowth> Growing, int Grown = 0)
{
    /// <summary>Gets how often to try out how far luck moves its end, or 0 to go by average harvests. That takes a while.</summary>
    public int Tries { get; init; } = CrossOutlook.Tries;

    /// <summary>Gets how many seeds of each crop it's still about to buy, of those it also crosses.</summary>
    public IReadOnlyDictionary<int, int> Buys { get; init; } = new Dictionary<int, int>();

    /// <summary>Gets what's kept for it while it's paused, or null while it goes on.</summary>
    public CrossRest? Rests { get; init; }
}

/// <summary>What's kept for a paused plan.</summary>
/// <param name="Seeds">How many seeds of each crop.</param>
/// <param name="Patches">The patches that stay empty for it.</param>
public sealed record CrossRest(IReadOnlyDictionary<int, int> Seeds, IReadOnlyList<CrossPatch> Patches);

/// <summary>Works out how several plans go one beside the other: who has which patch when, and what another order would change.</summary>
public static class CrossQueue
{
    /// <summary>Gets each plan's dates. A plan gets a patch once the ones before it are done there, and the seeds they leave.</summary>
    /// <param name="order">The plans, the one that goes first in front.</param>
    /// <param name="now">The time now.</param>
    /// <param name="seeds">How many seeds of a crop the player has.</param>
    /// <returns>The dates in the same order, with null for a plan that can't get there or is paused.</returns>
    public static IReadOnlyList<CrossDates?> Dates(IReadOnlyList<CrossTurn> order, DateTimeOffset now, Func<int, int> seeds)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(seeds);
        List<CrossDates?> all = [];
        List<CrossGrowth> before = [];
        Dictionary<int, int> used = [];
        foreach (var turn in order)
        {
            if (turn.Rests is { } rests)
            {
                // Nobody knows when it goes on.
                all.Add(null);
                before.AddRange(rests.Patches.Select(p => new CrossGrowth(p, 0, 0, 0, BedSet.All(p.Kind), now, DateTimeOffset.MaxValue, 0)));
                Use(rests.Seeds);
                continue;
            }

            var growing = order.Where(o => !ReferenceEquals(o, turn)).SelectMany(o => o.Growing);
            var dates = turn.Plan.After([.. before, .. growing]).Dates(new(now, c => Math.Max(0, seeds(c) - used.GetValueOrDefault(c)) + turn.Buys.GetValueOrDefault(c), turn.Growing, turn.Grown), turn.Tries);
            all.Add(dates);
            before.AddRange(dates?.Growths ?? []);
            Use(turn.Plan.Uses(dates?.Growths ?? []).ToDictionary(u => u.Key, u => Math.Max(0, u.Value - turn.Buys.GetValueOrDefault(u.Key))));
        }

        return all;

        void Use(IReadOnlyDictionary<int, int> seedsOf)
        {
            foreach (var (crop, count) in seedsOf)
            {
                used[crop] = used.GetValueOrDefault(crop) + count;
            }
        }
    }
}
