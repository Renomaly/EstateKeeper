using EstateKeeper.Core.Gardening;

namespace EstateKeeper;

/// <summary>
/// Has another plugin gather what the growing plans take, one stage at a time, for plans whose player chose that
/// (specification approved by Renomaly, 2026-12-26). EstateKeeper hands it a list, counts the bags itself and only ever stops
/// its own order. When gathering ends early the plan goes on with what's there, and the rest is bought if the plan may buy.
/// </summary>
/// <param name="work">All that works in the gardens.</param>
internal sealed class GardenGathering(GardenWork work)
{
    private static readonly TimeSpan LooksEvery = TimeSpan.FromSeconds(1);

    // How often a round may gather for a plan: once, and once more when everything came and the plan takes something else since.
    private const int Times = 2;

    // How often this round has gathered for each plan.
    private readonly Dictionary<Guid, int> tried = [];
    private List<CrossUse> uses = [];
    private Guid job;
    private DateTimeOffset lookedAt;

    /// <summary>Gets the order that's under way, or the last one.</summary>
    public GatherOrder? Order { get; private set; }

    /// <summary>Gets a value indicating whether something is being gathered for a plan.</summary>
    public bool Going => Order is { End: null };

    /// <summary>Gets why nothing was gathered when it was last asked for, or null.</summary>
    public string? Refused { get; private set; }

    /// <summary>Gets what's missing before anything can be gathered, or null when everything is there.</summary>
    public string? Missing => work.Host.Gatherer.Missing;

    /// <summary>Gets whether the order that's under way, or the last one, is for a plan.</summary>
    /// <param name="use">The plan.</param>
    public bool IsFor(CrossUse use) => uses.Contains(use);

    /// <summary>Gets what's still to be gathered for the next stage of a plan.</summary>
    /// <param name="use">The plan.</param>
    public IReadOnlyList<GatherLine> Lacks(CrossUse use) => use.GathersNext ? work.Supplies.Of(use).Gathers : [];

    /// <summary>Gets whether gathering for a plan's next stage ended early and some of that is still missing. Shopping's list has it now.</summary>
    /// <param name="use">The plan.</param>
    public bool Short(CrossUse use) => use.FellShort && work.Supplies.Of(use).Lines.Any(l => l.Buys > 0 && work.Plans.Offer(l.Item, 0).CanGather);

    /// <summary>Gets the plans a round gathers for: those whose next stage is planted in one of its gardens today, once what's ripe for them there has been harvested.</summary>
    /// <param name="homes">The gardens of the round.</param>
    public IReadOnlyList<(CrossUse Use, IReadOnlyList<Guid> Homes)> ForRound(IReadOnlyCollection<Guid> homes)
    {
        if (!work.Host.Configuration.GardeningChoices().Plant)
        {
            return [];
        }

        return
        [
            .. from use in work.Plans.All
               where Ahead(use) || Again(use)
               let stage = work.Supplies.Of(use)
               where !stage.Ripe.Any(homes.Contains)
               let there = stage.Lacking.Keys.Where(homes.Contains).ToList()
               where there.Count > 0
               select (use, (IReadOnlyList<Guid>)there),
        ];
    }

    /// <summary>Gets whether a round still gathers for a plan. What's bought for it is known after that.</summary>
    /// <param name="use">The plan.</param>
    public bool Ahead(CrossUse use) => !(work.Rounds.Going && tried.GetValueOrDefault(use.Id) >= Times) && Lacks(use).Count > 0;

    // Whether the next round gathers for a plan once more, because Shopping doesn't get what was missing when that ended early.
    private bool Again(CrossUse use) => !work.Rounds.Going && use.FellShort && !work.Supplies.BuysFor(use) && NextSupplies.Goes(use);

    /// <summary>A new round begins. What Shopping doesn't get for a plan is gathered again, although that ended early the last time.</summary>
    public void Fresh()
    {
        tried.Clear();
        foreach (var use in work.Plans.All.Where(u => u.FellShort && !work.Supplies.BuysFor(u)))
        {
            use.EndGathering(over: false);
        }
    }

    /// <summary>Gathers for some plans what their next stages lack.</summary>
    /// <param name="plans">The plans, the one that goes first in front.</param>
    /// <param name="now">The time now.</param>
    /// <param name="round">Whether a round asks for it. That goes on without what can't be gathered.</param>
    /// <returns>Whether it began.</returns>
    public bool Start(IEnumerable<CrossUse> plans, DateTimeOffset now, bool round = false)
    {
        if (Going)
        {
            return false;
        }

        List<CrossUse> wanted = [.. plans.Where(u => NextSupplies.Goes(u) && u.GathersForMe)];
        if (!round)
        {
            // Asked for once more, after it ended early.
            wanted.ForEach(u => u.EndGathering(over: false));
            work.Supplies.Follow(now, atOnce: true);
        }

        var gatherer = work.Host.Gatherer;
        (uses, Order, Refused) = (wanted, null, null);
        var lines = wanted.SelectMany(Lacks).GroupBy(l => l.Item).Select(g => new GatherLine(g.Key, g.Sum(l => l.Count))).ToList();
        if (work.Host.Shops.Going || work.Gardener.Working || work.Host.Travelling)
        {
            Refused = "Something else is under way.";
        }
        else if (gatherer.Missing is { } missing)
        {
            Refused = $"Needs {missing}.";
        }
        else if (lines.FindAll(l => gatherer.Can(l.Item)) is not { Count: > 0 } known)
        {
            Refused = $"{GatherPage.Name} knows no way to these.";
        }
        else if (gatherer.Start(known) is { Job: { } began })
        {
            (job, lookedAt, Order) = (began, now, new GatherOrder(known, work.Gardener.Held, now));
            Plugin.Log.Information($"[garden] gathering {Order.Wanted} of {known.Count} kinds");
        }
        else
        {
            Refused = $"{GatherPage.Name} couldn't start. It may be busy.";
        }

        if (round)
        {
            wanted.ForEach(u => tried[u.Id] = tried.GetValueOrDefault(u.Id) + 1);
        }

        if (Order is null)
        {
            Plugin.Log.Information($"[garden] nothing gathered: {Refused}");
            if (round)
            {
                Leave(now);
            }
        }

        work.Host.Save();
        return Order is not null;
    }

    /// <summary>Stops it. What was gathered stays in the player's bags.</summary>
    /// <param name="now">The time now.</param>
    public void Stop(DateTimeOffset now)
    {
        if (Order?.Stop(now) == true)
        {
            work.Host.Gatherer.Stop(job);
        }
    }

    /// <summary>The player left with this character, or the plugin closes. The order goes with them.</summary>
    public void LeaveOff()
    {
        if (Going)
        {
            work.Host.Gatherer.Stop(job);
        }

        (Order, uses, Refused) = (null, [], null);
        tried.Clear();
    }

    /// <summary>Looks at how it stands. Called every frame.</summary>
    /// <param name="now">The time now.</param>
    public void Follow(DateTimeOffset now)
    {
        if (Order is not { End: null } order || (now - lookedAt < LooksEvery && now >= lookedAt))
        {
            return;
        }

        lookedAt = now;
        if (uses.TrueForAll(u => u.Rests || !u.GathersForMe || !work.Plans.All.Contains(u)))
        {
            // Its plan was paused or given up, or the player gathers for it now.
            Stop(now);
        }

        var look = work.Host.Gatherer.Look(job);
        if (order.Follow(look?.State, look?.Says ?? string.Empty, work.Gardener.Held, now) || order.End is GatherEnd.Gone)
        {
            work.Host.Gatherer.Stop(job);
        }

        if (order.End is not { } end)
        {
            return;
        }

        Plugin.Log.Information($"[garden] gathered {order.Got} of {order.Wanted}: {end}{(order.Says.Length > 0 ? $" ({order.Says})" : string.Empty)}");
        work.Supplies.Follow(now, atOnce: true);
        if (end != GatherEnd.Done || (work.Rounds.Going && uses.Exists(u => tried.GetValueOrDefault(u.Id) >= Times)))
        {
            Leave(now);
        }
    }

    // What's still missing isn't gathered any more for this stage, so that Shopping can get it.
    private void Leave(DateTimeOffset now)
    {
        var some = uses.FindAll(u => work.Supplies.Of(u).Gathers.Count > 0);
        if (some.Count > 0)
        {
            some.ForEach(u => u.EndGathering(over: true));
            work.Supplies.Follow(now, atOnce: true);
            work.Host.Save();
        }
    }
}
