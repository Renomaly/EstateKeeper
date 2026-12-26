using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper;

/// <summary>
/// The player's crossbreeding plans. They follow what's planted and harvested, whoever does it, and are worked out again
/// from what came out ("even when harvests don't go according to plan", Renomaly, 2026-12-26).
/// </summary>
/// <param name="plugin">The plugin.</param>
internal sealed class CrossPlans(Plugin plugin)
{
    // How often it's looked at how far they are, and how often while EstateKeeper is at work.
    private static readonly TimeSpan LooksEvery = TimeSpan.FromSeconds(1), LooksAtWork = TimeSpan.FromSeconds(0.25);

    // Everything the plans were last worked out from.
    private string basis = string.Empty;
    private DateTimeOffset lookedAt;

    /// <summary>Raised when a plan has given all that's wanted.</summary>
    public event Action<CrossUse>? Done;

    /// <summary>Gets what seeds, soils and crops cost.</summary>
    public BrowsePrices Prices { get; } = new(plugin);

    /// <summary>Gets the plans, the one that goes first in front.</summary>
    public IReadOnlyList<CrossUse> All => plugin.Store.Data.Crossbreeding ?? [];

    /// <summary>Gets the player's homes, and those shared with them.</summary>
    public IReadOnlyCollection<Estate> Homes => [.. plugin.Store.Estates.All, .. plugin.Store.Estates.Shared];

    /// <summary>Gets how many of an item the player has, in their bags and where the homes' settings count them.</summary>
    public int Owned(uint item) => plugin.MaterialHave(item, plugin.Gardener.Held(item));

    /// <summary>Gets how the player can come by a seed or a soil, and what it costs.</summary>
    /// <param name="item">The item.</param>
    /// <param name="owned">How many of them there are for the plan that asks.</param>
    public SeedOffer Offer(uint item, int owned)
    {
        var merchant = plugin.Sources.GilPrice(item);
        var board = Prices.Of(item).ToBuy;
        var gathered = plugin.Crops.Gathered(item);
        return new(owned, merchant is { } gil && !(board < gil) ? gil : board, merchant is not null || gathered, gathered);
    }

    /// <summary>Gets the beds, seeds and soils that are kept for each plan, with everything the player owns counted.</summary>
    /// <param name="now">The time now.</param>
    public CrossShares Shares(DateTimeOffset now) => new(All, Homes, Owned, now);

    /// <summary>Gets how the plans go on from here.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="order">Another order for them, or null.</param>
    public CrossCourse Course(DateTimeOffset now, IReadOnlyList<CrossUse>? order = null) => new([.. order ?? All], Homes, Owned, plugin.Store.Data.Harvests, now);

    /// <summary>Follows what was planted and harvested. Called every frame.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="atOnce">Whether something is about to be planted, so it can't wait.</param>
    public void Follow(DateTimeOffset now, bool atOnce = false)
    {
        if (All.Count == 0)
        {
            basis = string.Empty;
            return;
        }

        if (!atOnce && now - lookedAt < (plugin.Gardener.Working ? LooksAtWork : LooksEvery) && now >= lookedAt)
        {
            return;
        }

        lookedAt = now;
        var (planted, harvested) = Shares(now).Observe(plugin.Store.Data.Harvests);
        var course = Course(now);
        if (harvested.Count == 0 && course.Basis == basis)
        {
            if (planted)
            {
                plugin.Store.Save();
            }

            return;
        }

        var going = All.Where(u => u.DoneAt is null).ToList();
        course.Renew(harvested, item => Offer(item, Owned(item)));
        basis = Course(now).Basis;
        plugin.Store.Save();
        foreach (var use in going.Where(u => u.DoneAt is not null))
        {
            Done?.Invoke(use);
        }
    }

    /// <summary>Starts a plan.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="place">Where it stands among the others, from 0.</param>
    /// <param name="now">The time now.</param>
    public void Start(CrossUse use, int place, DateTimeOffset now)
    {
        List<CrossUse> uses = [.. All];
        var at = Math.Clamp(place, 0, uses.Count);
        uses.Insert(at, use);
        Put(uses, now);

        // What it may do by itself follows from how it's likely to go, until the player says something else.
        var course = Course(now);
        if (use is { Early: { } early, Late: { } late } && course.Dates(_ => false)[at] is { } dates)
        {
            use.Limits = CrossLimits.For(course.Change(use, dates with { Early = early, Late = late }, item => Offer(item, Owned(item))));
            plugin.Store.Save();
        }
    }

    /// <summary>Gets what a plan is likely to cost in all, or null when it can't go on.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="now">The time now.</param>
    public long? Costs(CrossUse use, DateTimeOffset now)
    {
        var course = Course(now);
        var at = All.ToList().IndexOf(use);
        return at >= 0 && course.Dates(_ => false)[at] is { } dates ? course.Change(use, dates, item => Offer(item, Owned(item))).Gil : null;
    }

    /// <summary>Has other plans, or the same ones in another order. When they're done is worked out again.</summary>
    /// <param name="uses">The plans.</param>
    /// <param name="now">The time now.</param>
    public void Put(IReadOnlyList<CrossUse> uses, DateTimeOffset now)
    {
        plugin.Store.Data.Crossbreeding = uses.Count == 0 ? null : [.. uses];
        foreach (var use in uses)
        {
            use.Late = null;
        }

        basis = string.Empty;
        Follow(now, atOnce: true);
        plugin.Store.Save();
    }

    /// <summary>The player changed something about a plan.</summary>
    /// <param name="now">The time now.</param>
    public void Changed(DateTimeOffset now) => Put(All, now);
}
