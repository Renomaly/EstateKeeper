using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>How much of an item is kept for each plan.</summary>
/// <param name="Item">The seed or soil. Any of the crossing soils counts as the best one.</param>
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
    private readonly List<(CrossUse Use, CrossProgress Progress, Dictionary<uint, int> Kept)> plans = [];
    private readonly Func<uint, int> held;

    /// <summary>Initializes a new instance of the <see cref="CrossShares"/> class.</summary>
    /// <param name="uses">The plans, the one that goes first in front.</param>
    /// <param name="homes">The player's homes, and those shared with them.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    /// <param name="now">The time now.</param>
    public CrossShares(IReadOnlyCollection<CrossUse> uses, IReadOnlyCollection<Estate> homes, Func<uint, int> held, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(held);
        this.held = held;
        Dictionary<uint, int> left = [];
        List<IReadOnlyDictionary<uint, int>> takes = [];
        foreach (var use in uses)
        {
            var progress = new CrossProgress(use, homes, now);
            var needs = progress.Takes;
            Dictionary<uint, int> kept = [];
            foreach (var (item, need) in needs)
            {
                // Any of the crossing soils will do, the best ones first.
                var open = need;
                foreach (var kind in item == Soils.Best.Item ? Soils.ForCrossing.Select(s => s.Item) : [item])
                {
                    var have = left.TryGetValue(kind, out var rest) ? rest : held(kind);
                    kept[kind] = Math.Min(have, open);
                    left[kind] = have - kept[kind];
                    open -= kept[kind];
                }
            }

            plans.Add((use, progress, kept));
            takes.Add(needs);
        }

        Kept =
        [
            .. from item in takes.SelectMany(t => t.Keys).Distinct()
               select new CrossKept(item, All(item, held), [.. plans.Select((p, n) => (All(item, i => p.Kept.GetValueOrDefault(i)), takes[n].GetValueOrDefault(item)))]),
        ];

        static int All(uint item, Func<uint, int> count) => item == Soils.Best.Item ? Soils.ForCrossing.Sum(s => count(s.Item)) : count(item);
    }

    /// <summary>Gets each plan and how far it is, in their order.</summary>
    public IReadOnlyList<(CrossUse Use, CrossProgress Progress)> Plans => [.. plans.Select(p => (p.Use, p.Progress))];

    /// <summary>Gets what's kept for them, item by item.</summary>
    public IReadOnlyList<CrossKept> Kept { get; }

    /// <summary>Gets what the player still has to buy or gather for them. Seeds that some plan crosses itself are neither bought nor gathered.</summary>
    public IReadOnlyList<CrossKept> ToGet => [.. Kept.Where(k => k.Missing > 0 && !plans.Exists(p => p.Use.Route.Keys.Any(c => Crops.Find(c)?.Seed == k.Item)))];

    /// <summary>Gets how many of an item are kept for a plan.</summary>
    public int Of(CrossUse use, uint item) => plans.Find(p => p.Use == use).Kept?.GetValueOrDefault(item) ?? 0;

    /// <summary>Gets how many of an item no plan needs.</summary>
    public int Free(uint item) => held(item) - plans.Sum(p => p.Kept.GetValueOrDefault(item));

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
    public CrossTending In(Estate home, bool harvests, Func<Bed, bool>? holds = null)
    {
        ArgumentNullException.ThrowIfNull(home);
        var parts = plans.Select(p => p.Progress.In(home, harvests, i => p.Kept.GetValueOrDefault(i), holds, (at, patch) => Mine(p.Use, at, patch))).ToList();
        return parts.Count == 0 ? CrossTending.None : new(parts.SelectMany(p => p.Patches).ToHashSet(), [.. parts.SelectMany(p => p.Steps)], parts.Select(p => p.Lacks).FirstOrDefault(l => l != 0));
    }

    /// <summary>Notes for all plans which patches have been planted and harvested.</summary>
    /// <param name="log">What the player's harvests gave, or null.</param>
    /// <returns>Whether there was something new, and what was harvested for which plan.</returns>
    public (bool New, IReadOnlyList<(CrossUse Use, CrossPlanting Planting)> Harvested) Observe(HarvestLog? log = null)
    {
        var found = false;
        List<(CrossUse, CrossPlanting)> harvested = [];
        foreach (var plan in plans)
        {
            var (news, over) = plan.Progress.Observe((home, patch) => Mine(plan.Use, home, patch), log);
            found |= news;
            harvested.AddRange(over.Select(p => (plan.Use, p)));
        }

        return (found, harvested);
    }

    private bool Mine(CrossUse use, Guid home, int patch) => Queue(home, patch) is [var first, ..] && first == use;
}

/// <summary>One plan in the order of all, with what grows for it already.</summary>
/// <param name="Plan">The plan.</param>
/// <param name="Growing">What it has planted.</param>
/// <param name="Grown">How many of the wanted crops have been harvested, when it's the crops the player wants.</param>
public sealed record CrossTurn(CrossOutlook Plan, IReadOnlyList<CrossGrowth> Growing, int Grown = 0)
{
    /// <summary>Gets a value indicating whether to try out how far luck moves its end. That takes a while.</summary>
    public bool Luck { get; init; } = true;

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
                before.AddRange(rests.Patches.Select(p => new CrossGrowth(p, null, 0, p.Beds, now, DateTimeOffset.MaxValue, 0)));
                Use(rests.Seeds);
                continue;
            }

            var growing = order.Where(o => !ReferenceEquals(o, turn)).SelectMany(o => o.Growing);
            var dates = turn.Plan.After([.. before, .. growing]).Dates(new(now, c => Math.Max(0, seeds(c) - used.GetValueOrDefault(c)), turn.Growing, turn.Grown), turn.Luck);
            all.Add(dates);
            before.AddRange(dates?.Growths ?? []);
            Use(turn.Plan.Uses(dates?.Growths ?? []));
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
