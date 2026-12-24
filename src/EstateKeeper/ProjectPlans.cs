using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper;

/// <summary>
/// Builds each wishlist item's <see cref="AcquisitionLine"/> (plan, Phase 2): what is owned and where, and where the rest
/// comes from. Cost to finish, project gil left, goal budgets and the shopping card all read these lines, so the four
/// totals agree. Rebuilt at most once a second.
/// </summary>
internal sealed class ProjectPlans
{
    // A line older than this is rebuilt when next asked for, a few lines a frame (see Refreshes).
    private const long RefreshEveryMs = 1_000;

    // Lines rebuilt only because they aged may take this long a frame; the rest wait a frame, showing their last figures.
    private const double RefreshBudgetMs = 3;

    private readonly Plugin plugin;
    private readonly Dictionary<Guid, Entry> cache = [];
    private readonly Dictionary<Guid, Entry> alone = [];
    private readonly Dictionary<Guid, Entry> bought = [];
    private readonly Dictionary<Guid, Entry> trips = [];

    // Invalidate bumps this: every line built before it is rebuilt when next asked for, whatever the budget.
    private long generation;

    // Refresh sets this: lines built up to then count as aged, rebuilt within the budget like any aged line.
    private long agedBefore;

    // The frame the refresh budget was last reset in, and how much of it is spent.
    private long budgetFrame = -1;
    private double budgetSpent;
    private long prunedAt;

    public ProjectPlans(Plugin plugin) => this.plugin = plugin;

    private List<Guid?> together = [];
    private bool standingAlone;

    private sealed record Entry(AcquisitionLine Line, long Generation, long BuiltAt)
    {
        public long UsedAt { get; set; } = BuiltAt;
    }

    /// <summary>
    /// Says which lists are planned as one run, in picked order (follow-up review, 2026-12-15). Lists share owned
    /// pieces by default, so alone each may count the same piece; in one run that would leave the run short. A later
    /// list here doesn't count pieces an earlier one already counts. One list, or none, shares as usual.
    /// </summary>
    public void PlanTogether(IReadOnlyList<Guid?> lists)
    {
        if (!together.SequenceEqual(lists))
        {
            together = [.. lists];
            Invalidate();
        }
    }

    /// <summary>Gets a number that changes whenever <see cref="Invalidate"/> drops the lines, to tell figures made from older ones.</summary>
    public long Generation => Interlocked.Read(ref generation);

    /// <summary>Drops the cached lines, after prices or owned pieces change. The next ask rebuilds each one.</summary>
    public void Invalidate() => Interlocked.Increment(ref generation);

    /// <summary>
    /// Rebuilds the lines over the next frames, within the budget, after a change that can show a frame late, such as
    /// a live price from Universalis. Edits the player makes use <see cref="Invalidate"/>, so they show at once.
    /// </summary>
    public void Refresh() => Interlocked.Exchange(ref agedBefore, Environment.TickCount64);

    /// <summary>Gets an item's plan line.</summary>
    public AcquisitionLine Line(WishlistItem item) => Get(cache, item, Build);

    /// <summary>
    /// Gets an item's plan line for its list standing alone: what the project cards, goals and budgets show. Which
    /// lists are picked for one run doesn't change it (Renomaly's two-list test, 2026-12-15: a card's owned count
    /// and gil left moved when another list was opened).
    /// </summary>
    public AcquisitionLine LineAlone(WishlistItem item)
    {
        return together.Count <= 1 ? Line(item) : Get(alone, item, i => Alone(() => Build(i)));
    }

    /// <summary>
    /// Gets an item's plan line for the next trip: the same line, unless the player wants fewer pieces on it than are missing.
    /// </summary>
    public AcquisitionLine TripLine(WishlistItem item)
    {
        var line = Line(item);
        return HeldBack(item, line) > 0 ? Get(trips, item, i => Build(i, crafts: true, HeldBack(i, line))) : line;
    }

    // How many of an item's missing pieces the next trip leaves for later.
    private int HeldBack(WishlistItem item, AcquisitionLine line)
    {
        var project = ListOf(item) is { } id ? plugin.Store.Data.DecorProjects.Find(p => p.Id == id) : null;
        return plugin.Planner.OverridesOf(project)?.Amounts?.Find(a => a.ItemId == item.ItemId) is { } amount && amount.Left(LeftAlone(item)) is { } left
            ? Math.Max(0, line.Availability.Missing - left)
            : 0;
    }

    /// <summary>Gets what one piece of an item costs to buy, also while the player crafts it, or null when no price is known.</summary>
    public long? PriceToBuy(WishlistItem item)
    {
        var line = LineAlone(item);
        return (line.Way == GetBy.Craft ? Get(bought, item, i => Alone(() => Build(i, crafts: false))) : line).Each;
    }

    private AcquisitionLine Alone(Func<AcquisitionLine> build)
    {
        // Counting a line can count its neighbours first, so the flag is put back as it was, not cleared.
        var was = standingAlone;
        standingAlone = true;
        try
        {
            return build();
        }
        finally
        {
            standingAlone = was;
        }
    }

    /// <summary>
    /// Lines used to be dropped all at once every second, so whichever window asked next rebuilt every line in one
    /// frame: the Shopping tab's rail and plan stuttered by 50-60 ms each second (DalamudQA on PRs 50-51). Now a line
    /// that has only aged is rebuilt within a small budget a frame, and shows its last figures for a frame or two
    /// meanwhile. A new line, or one built before an Invalidate, is always rebuilt at once, so edits show straight away.
    /// </summary>
    private AcquisitionLine Get(Dictionary<Guid, Entry> lines, WishlistItem item, Func<WishlistItem, AcquisitionLine> build)
    {
        var now = Environment.TickCount64;
        var current = Interlocked.Read(ref generation);
        Prune(now);
        if (lines.TryGetValue(item.Id, out var entry) && entry.Generation == current
            && ((now - entry.BuiltAt < RefreshEveryMs && entry.BuiltAt > Interlocked.Read(ref agedBefore)) || !Refreshes()))
        {
            entry.UsedAt = now;
            return entry.Line;
        }

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var line = build(item);
        if (entry is not null && entry.Generation == current)
        {
            budgetSpent += System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }

        lines[item.Id] = new Entry(line, current, now);
        return line;
    }

    // Whether an aged line may be rebuilt this frame.
    private bool Refreshes()
    {
        var frame = Plugin.Framework.LastUpdateUTC.Ticks;
        if (frame != budgetFrame)
        {
            budgetFrame = frame;
            budgetSpent = 0;
        }

        return budgetSpent < RefreshBudgetMs;
    }

    // Lines of deleted or moved items are no longer asked for: forget them after a while.
    private void Prune(long now)
    {
        if (now - prunedAt < 10_000)
        {
            return;
        }

        prunedAt = now;
        foreach (var lines in new[] { cache, alone, bought, trips })
        {
            foreach (var id in lines.Where(p => now - p.Value.UsedAt > 10_000).Select(p => p.Key).ToList())
            {
                lines.Remove(id);
            }
        }
    }

    /// <summary>Gets how many pieces count as owned toward the item's list standing alone.</summary>
    public int HaveAlone(WishlistItem item) => LineAlone(item).Availability.Counted;

    /// <summary>Gets the gil the item still costs for its list standing alone: what is bought, and the materials for what is crafted.</summary>
    public long CostAlone(WishlistItem item)
    {
        var line = LineAlone(item);
        return line.Cost + (line.CraftCost ?? 0);
    }

    /// <summary>Gets how many pieces of an item count as owned toward its project.</summary>
    public int Have(WishlistItem item) => Line(item).Availability.Counted;

    /// <summary>Gets how many pieces are still to get.</summary>
    public int Left(WishlistItem item) => Line(item).Availability.Missing;

    /// <summary>Gets how many pieces are still to get for the item's list standing alone.</summary>
    public int LeftAlone(WishlistItem item) => LineAlone(item).Availability.Missing;

    /// <summary>Gets the gil the item still costs: the plan's merchant and market lines.</summary>
    public long Cost(WishlistItem item) => Line(item).Cost;

    /// <summary>
    /// Gets how many pieces of an item would come from retainers or the storeroom if the list weren't buying it
    /// instead, so its row stays in the planner's Collect stop and the choice can be undone.
    /// </summary>
    public int Retrievable(WishlistItem item)
    {
        if (item.ItemId == 0)
        {
            return 0;
        }

        var project = item.ProjectId is { } pid ? plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == pid) : null;
        return AvailabilityOf(item, project, ignoreBuyInstead: true).ToRetrieve;
    }

    // How many of the project's pieces using this dye the player already owns in that colour (Renomaly, 2026-12-21).
    private int AlreadyDyed(WishlistItem item) =>
        item.ProjectId is { } pid && plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == pid) is { DyedPieces: { Count: > 0 } pieces }
            ? FurnishingInventory.AlreadyDyed(StocksFor(plugin.Store.Data.DecorProjects.Find(p => p.Id == pid)), pieces, item.ItemId)
            : 0;

    /// <summary>
    /// Gets the places whose pieces can count for a project: every place of the player's, and for a project of a home that
    /// someone shares with them, that home.
    /// </summary>
    public IReadOnlyList<FurnishingStock> StocksFor(DecorProject? project)
    {
        var data = plugin.Store.Data;
        return project?.EstateId is { } home && data.SharedFurnishings?.Exists(s => s.EstateId == home) == true
            ? [.. data.Furnishings, .. data.SharedFurnishings.Where(s => s.EstateId == home)]
            : data.Furnishings;
    }

    /// <summary>Gets which kinds of owned pieces count toward the item's list (for the Furnishings details).</summary>
    public AvailabilityOptions CountingOf(WishlistItem item) =>
        OptionsFor(item, item.ProjectId is { } pid ? plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == pid) : null, ignoreBuyInstead: false);

    private AvailabilityOptions OptionsFor(WishlistItem item, DecorProject? project, bool ignoreBuyInstead)
    {
        var config = plugin.Configuration;
        var overrides = plugin.Planner.OverridesOf(project);

        // A project's own run preferences win over the defaults (plan Phase 4). An item the list buys instead of
        // collecting doesn't count its retainer pieces.
        // Only Homes asks what to do about pieces it can't settle, so a Shopping list trusts every place it knows of and buys
        // what another project keeps.
        var list = project is { IsShoppingList: true };
        return new AvailabilityOptions
        {
            RetrievalCounts = (overrides?.CountRetrieval ?? config.DecorCountRetrieval)
                && (ignoreBuyInstead || overrides is null || !overrides.BuyInstead.Contains(item.ItemId)),
            PlacedElsewhereCounts = overrides?.CountPlacedElsewhere ?? config.DecorCountPlacedElsewhere,
            OtherCharactersCount = config.DecorCountOtherCharacters,
            SureSince = list ? null : DateTimeOffset.UtcNow - FurnishingInventory.SeenLately,
            GetsOwn = list || ItemChoices.Of(ChoicesOf(project), item.ItemId) is { GetsOwn: true },
        };
    }

    /// <summary>Gets the player's choices for the furnishings of a project, or of the ones in none; null when there are none.</summary>
    public IReadOnlyList<ItemOverride>? ChoicesOf(DecorProject? project) => project is null ? plugin.Store.Data.UnsortedChoices : project.Overrides;

    /// <summary>Changes the player's choice for a furnishing of a project, or of the ones in none.</summary>
    public void Choose(DecorProject? project, uint itemId, Action<ItemOverride> change)
    {
        var data = plugin.Store.Data;
        ItemChoices.Change(project is null ? data.UnsortedChoices ??= [] : project.Overrides, itemId, change);
        if (data.UnsortedChoices is { Count: 0 })
        {
            data.UnsortedChoices = null;
        }
    }

    /// <summary>Gives a project, or the furnishings that are in none, pieces that another one keeps.</summary>
    /// <param name="itemId">The furnishing.</param>
    /// <param name="from">Who keeps them; an empty id is the furnishings that are in none.</param>
    /// <param name="to">Who gets them.</param>
    /// <param name="pieces">How many.</param>
    /// <param name="need">How many the one who gets them needs in all.</param>
    public void Move(uint itemId, Guid from, DecorProject? to, int pieces, int need)
    {
        var data = plugin.Store.Data;
        var loose = data.UnsortedChoices ?? [];
        var giver = data.DecorProjects.Find(p => p.Id == from);
        Reservations.Move(data.DecorReservations, itemId, from, giver?.Overrides ?? loose, to?.Id, to?.Overrides ?? loose, pieces, need);
        data.UnsortedChoices = loose.Count > 0 ? loose : null;
    }

    private ItemAvailability AvailabilityOf(WishlistItem item, DecorProject? project, bool ignoreBuyInstead)
    {
        var options = OptionsFor(item, project, ignoreBuyInstead);
        var me = Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0;

        // Pieces other lines of this item count aren't there for this one. In a run of several lists that's every list
        // picked; standing alone, its own list. Lines that ask for one quality count first, each from its own quality;
        // "Any" and Decorate lines share what's left, in picked order (MixedQuality.CountsBefore; restructure phase 3,
        // Renomaly 2026-12-19). So no piece counts twice, and "NQ only" no longer holds back an "HQ only" line's piece.
        var alreadyDyed = AlreadyDyed(item);
        var before = new List<UsedPieces>();
        var doubted = 0;
        List<Guid?> lists = together.Count > 1 && !standingAlone ? together : [ListOf(item)];
        if (lists.Contains(ListOf(item)))
        {
            var lines = plugin.Store.Data.Wishlist
                .Select((w, i) => (Line: w, Index: i))
                .Where(x => x.Line.ItemId == item.ItemId && lists.Contains(ListOf(x.Line)))
                .OrderBy(x => lists.IndexOf(ListOf(x.Line)))
                .ThenBy(x => x.Index)
                .Select(x => x.Line)
                .ToList();
            var place = lines.FindIndex(w => w.Id == item.Id);
            var mine = plugin.ShoppingQuality(item);
            for (var j = 0; j < lines.Count; j++)
            {
                if (j != place && Core.Shopping.MixedQuality.CountsBefore(mine, place, plugin.ShoppingQuality(lines[j]), j))
                {
                    var other = (standingAlone ? LineAlone(lines[j]) : Line(lines[j])).Availability;
                    before.Add(new UsedPieces(ListOf(lines[j]) ?? Guid.Empty, other.Used));
                    doubted += other.InDoubt;

                    // A second line of the dye in the same project doesn't get the same dyed pieces again.
                    alreadyDyed -= ListOf(lines[j]) == ListOf(item) ? other.AlreadyDyed : 0;
                }
            }
        }

        // A Shopping tab line counts only the quality it asks for (general shopping, 2026-12-17).
        var stocks = project is { IsShoppingList: true }
            ? HeldQuality.Only(plugin.Store.Data.Furnishings, item.ItemId, item.Quality)
            : StocksFor(project);

        // What a run may have bought for a project waits for the player's answer. A list's page asks it as a whole.
        var inDoubt = project is { IsShoppingList: true } ? 0 : (plugin.Shopping.Ledger?.InDoubt(project?.Id, item.ItemId) ?? 0) - doubted;
        return Availability.ForDye(
            item.Quantity,
            alreadyDyed,
            need => Availability.For(item.ItemId, need, stocks, me, project?.Id, project?.EstateId, plugin.Store.Data.DecorReservations, options, 0, before, inDoubt, HomeOf));
    }

    private Guid? HomeOf(Guid project) => plugin.Store.Data.DecorProjects.Find(p => p.Id == project)?.EstateId;

    // The list an item belongs to: its project while that exists, else the unsorted wishlist.
    private Guid? ListOf(WishlistItem item) =>
        item.ProjectId is { } pid && plugin.Store.Data.DecorProjects.Any(p => p.Id == pid) ? pid : null;

    /// <summary>Gets whether the player chose the source or the world this item is bought from.</summary>
    public bool ChoosesSource(WishlistItem item) =>
        ItemChoices.Of(ChoicesOf(ListOf(item) is { } id ? plugin.Store.Data.DecorProjects.First(p => p.Id == id) : null), item.ItemId)
            is { ForceSource: not null } or { ForceWorld.Length: > 0 };

    private AcquisitionLine Build(WishlistItem item) => Build(item, crafts: true);

    /// <summary>Plans an item.</summary>
    /// <param name="item">The item.</param>
    /// <param name="crafts">Whether the player may have chosen to craft it. Without that, it says what buying it takes.</param>
    /// <param name="later">How many of the missing pieces it leaves out.</param>
    private AcquisitionLine Build(WishlistItem item, bool crafts, int later = 0)
    {
        var config = plugin.Configuration;
        var project = item.ProjectId is { } pid ? plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == pid) : null;
        var availability = item.ItemId == 0
            ? new ItemAvailability(0, Math.Max(0, item.Quantity), new Dictionary<OwnershipState, int>(), 0, 0, [])
            : AvailabilityOf(item, project, ignoreBuyInstead: false);

        // Pieces the player marked as got by hand still count, as they always have.
        availability = availability.AtLeast(item.Acquired);
        availability = later > 0 ? availability with { Required = availability.Required - later } : availability;

        var name = item.ItemId != 0 ? ItemSources.Name(item.ItemId) : item.Name;
        if (item.ItemId == 0)
        {
            return new AcquisitionLine(0, name, availability, [], availability.Missing > 0 ? new Unresolved(availability.Missing, UnresolvedReason.NoSource) : null);
        }

        var sources = plugin.Sources;
        var shoppingList = project is { IsShoppingList: true };
        ItemSourceInfo source;
        if (shoppingList)
        {
            // Shopping tab items come from the market board (step 1, 2026-12-17) or a merchant who sells them for gil
            // (step 2, 2026-12-18). Merchants only sell normal quality, so a high-quality-only line skips them, and
            // only merchants the run can find on a map count. Crafting and special currencies stay out of lists.
            // Exchanges for Poetics and scrips come in from step 3 (2026-12-18): used when nothing sells the item for
            // gil, or when the player picks the currency under Pay with (a forced source on the list).
            var merchant = item.Quality != Core.Shopping.ItemQuality.HqOnly && sources.GilOffers(item.ItemId).Count > 0;
            var exchange = item.Quality != Core.Shopping.ItemQuality.HqOnly ? sources.ReachableCurrencyOffers(item.ItemId).FirstOrDefault() : null;
            source = new ItemSourceInfo(
                merchant ? sources.GilPrice(item.ItemId) : null,
                merchant ? sources.GilVendors(item.ItemId).FirstOrDefault()?.Label ?? "Merchant" : "Merchant",
                plugin.Furniture.IsMarketable(item.ItemId),
                null,
                exchange is null ? null : $"{exchange.Each:N0} {exchange.Short}");
        }
        else
        {
            var vendor = sources.GilVendors(item.ItemId).FirstOrDefault();
            var recipe = sources.Recipe(item.ItemId);
            source = new ItemSourceInfo(
                sources.MerchantLockedBy(item.ItemId) is null ? sources.GilPrice(item.ItemId) : null,
                vendor?.Label ?? "Merchant",
                plugin.Furniture.IsMarketable(item.ItemId),
                recipe is null ? null : $"{recipe.Job} {recipe.Level}",
                sources.SpecialCost(item.ItemId))
            { CraftPrice = plugin.Prices.CraftPrice(item.ItemId) };
        }

        var acquisition = new AcquisitionOptions
        {
            Scope = PriceScope(item),
            MaxExcess = Math.Max(0, plugin.Planner.OverridesOf(project)?.MaxExcess ?? config.ShoppingMaxExcess),
            Quality = shoppingList ? item.Quality : Core.Shopping.ItemQuality.Any,
        };
        // A list only prices worlds its "Shop in" choice allows, like its planner (DalamudQA recheck of PR 30).
        if (shoppingList && plugin.Planner.ShopIn(project).Worlds is { } shopIn)
        {
            acquisition.AllowedWorlds = new HashSet<string>(shopIn, StringComparer.OrdinalIgnoreCase);
        }

        if (ItemChoices.Of(ChoicesOf(project), item.ItemId) is { } choice && (crafts || choice.ForceSource != SourceKind.Craft))
        {
            acquisition.Overrides[choice.ItemId] = choice;
        }

        var book = plugin.Prices.Book;

        // An item that has never had a price that fits (only bigger stacks listed, like Red Maggots) has no saved
        // price world, so its scope is empty; it still has the region's listings from the last "Cheapest in" fetch.
        if (book.Market(item.ItemId, acquisition.Scope) is null && plugin.Prices.LastRegion is { Length: > 0 } region && book.Market(item.ItemId, region) is not null)
        {
            acquisition.Scope = region;
        }

        if (book.Market(item.ItemId, acquisition.Scope) is null)
        {
            book = SavedPriceBook(item, acquisition.Scope, availability.Missing, dropCounts: !shoppingList);
        }

        // The list's own age limit for market prices applies to its plan lines too, so the planner and the
        // Furnishings table agree. The book is shared, so its rules go back afterwards.
        var rules = book.Rules;
        var shared = ReferenceEquals(book, plugin.Prices.Book);
        if (shared)
        {
            book.Rules = plugin.Planner.RulesFor(project);
        }

        try
        {
            return Acquisition.PlanItem(item.ItemId, name, availability, source, book, acquisition, DateTimeOffset.UtcNow);
        }
        finally
        {
            if (shared)
            {
                book.Rules = rules;
            }
        }
    }

    // The scope prices for this item were fetched in: the region for "Cheapest in", else the world.
    private string PriceScope(WishlistItem item) =>
        item.PriceDataCentre is { Length: > 0 } && item.PriceWorld is { Length: > 0 } world && plugin.Worlds.RegionOf(world) is { } region
            ? region
            : item.PriceWorld ?? item.CheckedWorld ?? string.Empty;

    // Before Universalis has been asked this session, the saved price stands in as one listing for what's missing, so
    // totals keep using it as an estimate. Its age doesn't hide it here: a run refreshes prices before it buys. A cheaper
    // price seen since then counts instead, for a project: a shopping list may not visit that world.
    private static PriceBook SavedPriceBook(WishlistItem item, string scope, int missing, bool dropCounts)
    {
        var book = new PriceBook { Rules = new FreshnessRules(TimeSpan.MaxValue, TimeSpan.MaxValue, TimeSpan.MaxValue) };
        var (price, on, seen) = dropCounts && item.PriceDrop is { Price: > 0, World.Length: > 0 } drop && !(item.EstimatedPrice > 0 && item.EstimatedPrice <= drop.Price)
            ? (drop.Price, drop.World, drop.SeenAt)
            : (item.EstimatedPrice, item.PriceWorld, item.PriceFetchedAt);
        if (price > 0 && on is { Length: > 0 } world && missing > 0)
        {
            var at = seen ?? DateTimeOffset.UtcNow;
            book.Add(
            [
                new ItemMarket
                {
                    ItemId = item.ItemId,
                    Scope = scope,
                    Listings = [new MarketListing(world, missing, price, false, 0, at)],
                    ListingsCount = 1,
                    LastUpload = at,
                    FetchedAt = at,
                },
            ]);
        }

        return book;
    }
}
