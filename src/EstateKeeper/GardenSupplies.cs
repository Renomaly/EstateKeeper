using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper;

/// <summary>What the next stage of a plan takes, as its shopping list has it.</summary>
/// <param name="Stage">The stage, or null when nothing is needed any more.</param>
/// <param name="Lines">What's on the list.</param>
/// <param name="Spent">What has been spent for the plan so far.</param>
internal sealed record StageSupplies(PlanStage? Stage, IReadOnlyList<SupplyLine> Lines, long Spent)
{
    /// <summary>Gets the homes where something could be planted now if its supplies were in the bags, and in how many beds.</summary>
    public IReadOnlyDictionary<Guid, int> Lacking { get; init; } = new Dictionary<Guid, int>();

    /// <summary>Gets the homes where something of the plan is ready to harvest. What comes out may change what it takes next.</summary>
    public IReadOnlyList<Guid> Ripe { get; init; } = [];

    /// <summary>Gets what another plugin is to gather for it.</summary>
    public IReadOnlyList<GatherLine> Gathers { get; init; } = [];

    /// <summary>Gets everything the plan still takes until it's done, and what one of them costs it. What's gathered costs nothing.</summary>
    public IReadOnlyList<(uint Item, int Count, long Each)> Rest { get; init; } = [];

    /// <summary>Gets how many things have to be bought for it.</summary>
    public int ToBuy => Lines.Count(l => l.Buys > 0);
}

/// <summary>
/// The supplies of the growing plans (specification approved by Renomaly, 2026-12-26). Each plan has a shopping list that
/// holds what its next stage still needs. Shopping buys from it as from any other list, with its own review and its own
/// safeguards, and never more than the plan's spending limit leaves.
/// </summary>
/// <param name="work">All that works in the gardens.</param>
internal sealed class GardenSupplies(GardenWork work)
{
    // How often the lists are looked at. Something that was planted or bought is seen at once.
    private static readonly TimeSpan LooksEvery = TimeSpan.FromSeconds(1);

    private readonly Dictionary<Guid, StageSupplies> stages = [];
    private DateTimeOffset lookedAt;

    /// <summary>Gets a value indicating whether the player lets Shopping buy by itself. Gardening never turns that on.</summary>
    public bool CanBuy => work.Host.Shops.On;

    /// <summary>Gets whether Shopping buys a plan's supplies: the player chose it for the plan, and automatic shopping is on.</summary>
    /// <param name="use">The plan.</param>
    public bool BuysFor(CrossUse use) => use.Shops && work.Host.Shops.On;

    /// <summary>Gets the shopping list of a plan, or null while it has none.</summary>
    /// <param name="use">The plan.</param>
    public DecorProject? ListOf(CrossUse use) => NextSupplies.ListOf(work.Host.Data, use);

    /// <summary>Gets the plan a shopping list belongs to, or null.</summary>
    /// <param name="list">The list.</param>
    public CrossUse? PlanOf(Guid? list) => NextSupplies.PlanOf(work.Host.Data, list);

    /// <summary>Gets what's on a plan's list.</summary>
    /// <param name="use">The plan.</param>
    public StageSupplies Of(CrossUse use) => stages.GetValueOrDefault(use.Id) ?? new(null, [], 0);

    /// <summary>Gets what may still be spent for a plan, or as good as anything when it has no limit.</summary>
    /// <param name="use">The plan.</param>
    public long Left(CrossUse use) => NextSupplies.Left(use, Of(use).Spent);

    /// <summary>Gets what each list may still cost, for those that belong to a plan with a limit.</summary>
    /// <param name="lists">The lists a trip is for.</param>
    public IReadOnlyList<RunCap> Caps(IEnumerable<Guid?> lists) =>
    [
        .. from list in lists
           let use = PlanOf(list)
           where use is not null
           let left = Left(use)
           where left < long.MaxValue
           select new RunCap(list!.Value, CrossPage.TitleOf(use, work.Host.Names), left),
    ];

    /// <summary>
    /// Gets the plans a round shops for: those whose next stage is planted in one of its gardens today and lacks something. A
    /// harvest that's due there may still change what that takes, so it goes first, and so does what's gathered. A plan that has planted everything and only
    /// lacks the last things it buys needs no garden for them, so any round shops for it too.
    /// </summary>
    /// <param name="homes">The gardens of the round, or none for a trip by itself.</param>
    public IReadOnlyList<(CrossUse Use, Guid List, IReadOnlyList<Guid> Homes)> ForRound(IReadOnlyCollection<Guid> homes)
    {
        List<(CrossUse, Guid, IReadOnlyList<Guid>)> wanted = [];
        if (!work.Host.Configuration.GardeningChoices().Plant)
        {
            return wanted;
        }

        foreach (var use in work.Plans.All.Where(u => BuysFor(u) && NextSupplies.Goes(u)))
        {
            if (Of(use) is not { Lines.Count: > 0 } stage || ListOf(use) is not { } list || stage.Ripe.Any(homes.Contains) || work.Gathering.Ahead(use))
            {
                continue;
            }

            List<Guid> there = [.. stage.Lacking.Keys.Where(homes.Contains)];
            if (there.Count > 0 || stage is { Stage.Last: true, ToBuy: > 0 })
            {
                wanted.Add((use, list.Id, there));
            }
        }

        return wanted;
    }

    /// <summary>Gets whether a round is likely to shop for a plan once it has harvested what's ripe for it. What comes out decides what for.</summary>
    /// <param name="homes">The gardens of the round.</param>
    public bool AfterHarvest(IReadOnlyCollection<Guid> homes) =>
        work.Host.Configuration.GardeningChoices().Plant && work.Plans.All.Any(u => BuysFor(u) && NextSupplies.Goes(u) && Of(u) is { ToBuy: > 0 } stage && stage.Ripe.Any(homes.Contains));

    /// <summary>Gets in how many beds of a home a round plants something once it has gathered or shopped for it. Then it's one of its stops, even when there's nothing else to do.</summary>
    /// <param name="home">The home.</param>
    public int BringsTo(Guid home) =>
        ForRound([home]).Select(w => w.Use).Concat(work.Gathering.ForRound([home]).Select(w => w.Use).Where(u => work.Gathering.Missing is null || BuysFor(u))).Sum(u => Of(u).Lacking.GetValueOrDefault(home));

    /// <summary>Gets whether some of what's planted in a home once a round has its supplies is gathered, and not only bought.</summary>
    /// <param name="home">The home.</param>
    public bool GathersFor(Guid home) =>
        work.Gathering.Missing is null && (work.Gathering.ForRound([home]).Count > 0 || (work.Gathering.Going && work.Plans.All.Any(u => work.Gathering.IsFor(u) && Of(u).Lacking.ContainsKey(home))));

    /// <summary>Gets the limit a plan needs for a trip that costs more than it leaves. It covers what the plan still takes after that, so that the player isn't asked a second time.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="cap">What its limit leaves.</param>
    /// <param name="most">The most the trip may cost it.</param>
    /// <param name="buys">How many of an item the trip buys for it.</param>
    public long Covering(CrossUse use, RunCap cap, long most, Func<uint, int> buys) =>
        CrossLimits.Covering(use.Limits!.Gil - cap.Left + most + Of(use).Rest.Sum(r => Math.Max(0, r.Count - buys(r.Item)) * r.Each));

    /// <summary>The player allows a plan to spend more. Nothing else about it changes.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="gil">The new limit.</param>
    public void Raise(CrossUse use, long gil)
    {
        if (use.Limits is { } limits && gil > limits.Gil)
        {
            limits.Gil = gil;
            CrossLimits.Recheck(use);
            work.Host.Save();
        }
    }

    /// <summary>Gets what the next stage of a plan takes.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="shares">What there is for the plans, wherever it is.</param>
    /// <param name="now">The time now.</param>
    public PlanStage? StageOf(CrossUse use, CrossShares shares, DateTimeOffset now)
    {
        if (shares.Plans.FirstOrDefault(p => p.Use == use).Progress is not { } progress)
        {
            return null;
        }

        // A bed where a round broke off may have been planted. Nothing is bought for it before it has been looked at.
        var broken = work.Gardener.Working ? [] : work.Host.Homes.Select(work.Gardener.Broken).OfType<RoundCheck>().ToList();
        PlanToday says = new(use, progress, work.Host.Names, new(now, TimeZoneInfo.Local));
        var checks = work.Host.Homes.Select(h => h.Garden).OfType<Garden>().Where(g => g.Checking).SelectMany(g => g.Planters).SelectMany(p => p.Beds).ToHashSet();
        return says.Next(item => shares.Of(use, item), shares.For(use), broken.Count + checks.Count == 0 ? null : bed => checks.Contains(bed) || broken.Exists(b => b.Holds(bed)));
    }

    // In how many beds planting takes a seed or soil that there's too little of in the bags.
    private static int Lacks(IReadOnlyList<TendStep> plants, Func<uint, int> bags)
    {
        CrossTending takes = new(new HashSet<int>(), plants, 0);
        var lacks = plants.Where(s => s.Job is TendJob.Plant or TendJob.Lend).SelectMany(s => new[] { s.Crop!.Seed, s.Soil }).Distinct().Where(item => takes.Takes(item) > bags(item)).ToHashSet();
        return plants.Where(s => s.Job is TendJob.Plant or TendJob.Lend && (lacks.Contains(s.Crop!.Seed) || lacks.Contains(s.Soil))).Select(s => s.Bed).Distinct().Count();
    }

    /// <summary>Follows what was bought and planted, and writes the lists. Called every frame, after the plans.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="atOnce">Whether it can't wait for the next look.</param>
    public void Follow(DateTimeOffset now, bool atOnce = false)
    {
        if (!atOnce && now - lookedAt < LooksEvery && now >= lookedAt)
        {
            return;
        }

        lookedAt = now;
        if (work.Host.Character == 0)
        {
            return;
        }

        var data = work.Host.Data;
        var plans = work.Plans.All;
        var bought = false;
        foreach (var use in plans.Where(u => u.DoneAt is null))
        {
            bought |= data.ActiveRun is { } ledger && ListOf(use) is { } list && CrossTrip.Note(use, list.Id, ledger, now);
        }

        if (bought)
        {
            // What it cost may change how the plans go on.
            work.Plans.Follow(now, atOnce: true);
        }

        // A list stays as it is while Shopping buys from it.
        var wrote = !work.Host.Shops.Going && NextSupplies.Release(data);
        foreach (var use in plans.Where(u => u is { Away: true, DoneAt: null } && !work.Host.Shops.Going))
        {
            // Another character buys nothing for it.
            wrote |= NextSupplies.Write(data, use, [], work.Plans.Shares(now), CrossPage.TitleOf(use, work.Host.Names), work.Host.ItemName, now);
        }

        foreach (var gone in stages.Keys.Where(id => plans.All(u => u.Id != id || u.DoneAt is not null || u.Away)).ToList())
        {
            stages.Remove(gone);
        }

        if (plans.Any(u => u is { DoneAt: null, Away: false }) && !work.Plans.Thinking)
        {
            var (all, bags, course) = (work.Plans.Shares(now), work.Gardener.Plans(now), work.Plans.Course(now));
            foreach (var use in plans.Where(u => u is { DoneAt: null, Away: false } && (u.Paused || u.Late is not null)))
            {
                int Bags(uint item) => bags.Of(use, item) + Math.Max(0, bags.Free(item));
                var stage = StageOf(use, all, now);
                var lines = NextSupplies.Of(use, stage, all, Bags, i => work.Plans.Offer(i, 0));
                var gathers = NextSupplies.Gathers(use, stage, all, i => work.Plans.Offer(i, 0));
                var progress = all.Plans.First(p => p.Use == use).Progress;
                stages[use.Id] = new(stage, lines, work.Plans.Spent(use, course))
                {
                    Gathers = gathers,
                    Rest = [.. all.For(use).Where(l => l.Missing > 0).Select(l => (l.Item, l.Missing, work.Plans.Offer(l.Item, 0).For(use.Gathers).Costs ?? 0))],
                    Lacking = lines.Count + gathers.Count == 0 ? new Dictionary<Guid, int>() : work.Host.Homes.Where(h => h.Garden is not null).Select(h => (h.Id, Beds: Lacks(all.Wants(use, h), Bags))).Where(h => h.Beds > 0).ToDictionary(h => h.Id, h => h.Beds),
                    Ripe = [.. progress.Growing.Where(s => progress.ReadyAt(s) <= now && s.Parts.Any(p => !progress.Keeps(p) && progress.Standing(p).Count > 0)).Select(s => s.Home).Distinct()],
                };
                wrote |= !work.Host.Shops.Going && NextSupplies.Write(data, use, lines, all, CrossPage.TitleOf(use, work.Host.Names), work.Host.ItemName, now);
            }
        }

        if (wrote)
        {
            work.Host.Shops.Changed();
        }

        if (wrote || bought)
        {
            work.Host.Save();
        }
    }
}
