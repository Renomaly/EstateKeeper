using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper;

/// <summary>
/// The player's crossbreeding plans. They follow what's planted and harvested, whoever does it, and are worked out again
/// from what came out ("even when harvests don't go according to plan", Renomaly, 2026-12-26).
/// </summary>
/// <param name="work">All that works in the gardens.</param>
internal sealed class CrossPlans(GardenWork work)
{
    // How often it's looked at how far they are, and how often while EstateKeeper is at work.
    private static readonly TimeSpan LooksEvery = TimeSpan.FromSeconds(1), LooksAtWork = TimeSpan.FromSeconds(0.25);

    // Everything the plans were last worked out from.
    private string basis = string.Empty;
    private DateTimeOffset lookedAt;

    /// <summary>Raised when a plan has given all that's wanted.</summary>
    public event Action<CrossUse>? Done;

    /// <summary>Gets what seeds and soils cost.</summary>
    public IGardenPrices Prices { get; } = work.Host.NewPrices();

    /// <summary>Gets what the wanted crops themselves cost. They're asked for apart, so that choosing another one doesn't ask about all seeds again.</summary>
    public IGardenPrices CropPrices { get; } = work.Host.NewPrices();

    /// <summary>Gets the plans, the one that goes first in front.</summary>
    public IReadOnlyList<CrossUse> All => work.Host.Data.Crossbreeding ?? [];

    /// <summary>Gets the player's homes, and those shared with them.</summary>
    public IReadOnlyCollection<Estate> Homes => work.Host.Homes;

    /// <summary>Gets how many of an item the player has, in their bags and where the homes' settings count them.</summary>
    public int Owned(uint item) => work.Host.Owned(item, work.Gardener.Held(item));

    /// <summary>Gets how the player can come by a seed or a soil, and what it costs.</summary>
    /// <param name="item">The item.</param>
    /// <param name="owned">How many of them there are for the plan that asks.</param>
    public SeedOffer Offer(uint item, int owned)
    {
        var merchant = work.Host.MerchantPrice(item);
        var board = Prices.Of(item).ToBuy;
        var gathered = work.Host.Gathered(item);
        return new(owned, merchant is { } gil && !(board < gil) ? gil : board, merchant is not null || gathered, gathered);
    }

    /// <summary>Gets the beds, seeds and soils that are kept for each plan, with everything the player owns counted.</summary>
    /// <param name="now">The time now.</param>
    public CrossShares Shares(DateTimeOffset now) => new(All, Homes, Owned, now);

    /// <summary>Gets how the plans go on from here.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="order">Another order for them, or null.</param>
    public CrossCourse Course(DateTimeOffset now, IReadOnlyList<CrossUse>? order = null) => new([.. order ?? All], Homes, Owned, work.Host.Data.Harvests, now);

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

        if (!atOnce && now - lookedAt < (work.Gardener.Working ? LooksAtWork : LooksEvery) && now >= lookedAt)
        {
            return;
        }

        lookedAt = now;
        var (planted, harvested) = Shares(now).Observe(work.Host.Data.Harvests);
        var course = Course(now);
        if (harvested.Count == 0 && course.Basis == basis)
        {
            if (planted)
            {
                work.Host.Save();
            }

            return;
        }

        var going = All.Where(u => u.DoneAt is null).ToList();
        course.Renew(harvested, item => Offer(item, Owned(item)));
        basis = Course(now).Basis;
        work.Host.Save();
        foreach (var use in going.Where(u => u.DoneAt is not null))
        {
            Done?.Invoke(use);
        }
    }

    /// <summary>Gets what every seed and soil costs, and how many of each no plan needs.</summary>
    /// <param name="now">The time now.</param>
    public IReadOnlyDictionary<uint, SeedOffer> Offers(DateTimeOffset now)
    {
        var shares = Shares(now);
        return CropBook.Supplies.ToDictionary(item => item, item => Offer(item, Spare(shares, item)));
    }

    /// <summary>Gets the patches a new plan may use: those of the gardens where EstateKeeper may plant. Without one it's worked out for a deluxe patch.</summary>
    /// <param name="now">The time now.</param>
    public IReadOnlyList<CrossPatch> Patches(DateTimeOffset now) => CrossPatch.Of(Homes.Where(TendRules.Plants), now) is { Count: > 0 } own ? own : [new(null, PlanterKind.Deluxe)];

    /// <summary>
    /// Gets what the ways to a crop follow from, and how to work them out. That takes a while, so it's done beside the
    /// game, and only again once something of it changed.
    /// </summary>
    /// <param name="aim">What the player wants.</param>
    /// <param name="now">The time now.</param>
    public (string From, Func<CrossChoice> Ways) Ask(CrossAim aim, DateTimeOffset now)
    {
        var (patches, offers, table) = (Patches(now), Offers(now), work.Host.Crosses);
        var course = Course(now).Knowing(table.Crossed, Owned);
        var price = CropPrices.Of(Crops.Find(aim.Target)!.Item).ToBuy;
        var chance = (work.Host.Data.Harvests ?? new()).Chance(Soils.Best);
        var from = string.Join(";", [$"{aim}", $"{now.Ticks / TimeSpan.TicksPerHour}", course.Basis, $"{price}", .. offers.Select(o => $"{o.Key}:{o.Value.Owned}:{o.Value.Price}"), .. patches.Select(p => $"{p.Home?.Id}{p.Number}{p.Kind}{p.FreeAt?.ToUnixTimeSeconds() / 3600}")]);
        return (from, () => CrossWays.Of(table, aim, patches, course, i => offers.GetValueOrDefault(i) ?? new(), price, chance, now));
    }

    /// <summary>Gets a plan as it starts. What it may do by itself is known once its dates are (<see cref="Start"/>).</summary>
    /// <param name="way">The way the player chose.</param>
    /// <param name="aim">What they want.</param>
    /// <param name="homes">The homes it may grow in.</param>
    /// <param name="now">The time now.</param>
    public CrossUse New(CrossWay way, CrossAim aim, IReadOnlyList<Estate> homes, DateTimeOffset now)
    {
        var shares = Shares(now);
        return new()
        {
            Target = aim.Target,
            Wanted = aim.Wanted,
            Crops = aim.Crops,
            Way = way.Kind,
            StartedAt = now,
            Route = new(way.Route),
            Had = CropBook.Supplies.Select(item => (Item: item, Spare: Spare(shares, item))).Where(s => s.Spare > 0).ToDictionary(s => s.Item, s => s.Spare),
            Limits = new() { Gil = long.MaxValue, Each = long.MaxValue, Homes = [.. homes.Select(h => h.Id)], DoneBy = DateTimeOffset.MaxValue },
        };
    }

    // Any of the crossing soils will do.
    private static int Spare(CrossShares shares, uint item) =>
        (item == Soils.Best.Item ? Soils.ForCrossing.Select(s => s.Item) : [item]).Sum(i => Math.Max(0, shares.Free(i)));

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
            work.Host.Save();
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
        work.Host.Data.Crossbreeding = uses.Count == 0 ? null : [.. uses];
        foreach (var use in uses)
        {
            use.Late = null;
        }

        basis = string.Empty;
        Follow(now, atOnce: true);
        work.Host.Save();
    }

    /// <summary>The player changed something about a plan.</summary>
    /// <param name="now">The time now.</param>
    public void Changed(DateTimeOffset now) => Put(All, now);
}
