using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper;

/// <summary>
/// The Shopping Planner's figures for a project (plan Phase 4; Renomaly approved estatekeeper/shopping-planner-concept.png,
/// 2026-12-14): the player's preferences with the project's changes, what still has to be bought, the three strategies
/// compared, and the run the chosen strategy gives. Strategies are planned off the game's thread and only again when
/// something they depend on changes.
/// </summary>
internal sealed class ShoppingPlanner
{
    private static readonly TimeSpan AutoFetchEvery = TimeSpan.FromMinutes(5);

    private readonly Plugin plugin;

    // What was worked out, per selection (the open list and the lists picked with it), so the main window and the run
    // window can show two selections without throwing each other's plans away (restructure, Renomaly 2026-12-18).
    private readonly SelectionSlots<Slot> slots = new(4);
    private DateTimeOffset lastAutoFetch = DateTimeOffset.MinValue;

    // Items that had no listings when prices last loaded by themselves: a new one (a new project) loads at once.
    private HashSet<uint> autoFetchedMissing = [];

    // When a world or data centre was last asked for by itself, so one that doesn't answer isn't asked over and over.
    private readonly Dictionary<(uint ItemId, string Scope), DateTimeOffset> partsAsked = [];

    // A retry or continued run belongs to the selection its run served. Opening another list leaves it waiting
    // instead of dropping it; it applies again when that selection is open.
    private (string Key, Guid? ProjectId, HashSet<uint> Items)? retry;
    private Dictionary<Guid, List<Guid>> Extras => plugin.Store.Data.ShoppingWith;
    private (string Key, string Name, int Frame)? viewed;

    public ShoppingPlanner(Plugin plugin) => this.plugin = plugin;

    /// <summary>The player's defaults, from Settings › Shopping.</summary>
    public ShoppingPreferences Defaults
    {
        get
        {
            var config = plugin.Configuration;
            return new ShoppingPreferences
            {
                Strategy = (RouteStrategy)Math.Clamp(config.ShoppingStrategy, 0, 2),
                Scope = (TravelScope)Math.Clamp(config.ShoppingScope, 0, 2),
                WorldThreshold = Math.Max(0, config.ShoppingWorldThreshold),
                TransferThreshold = Math.Max(0, config.ShoppingTransferThreshold),
                TolerancePercent = Math.Clamp(config.ShoppingPriceCap, 0, 500),
                KeepGil = Math.Max(0, config.ShoppingMinGil),
                MaxExcess = Math.Max(0, config.ShoppingMaxExcess),
                ReturnHome = config.ShoppingReturnHome,
                CountRetrieval = config.DecorCountRetrieval,
                CountPlacedElsewhere = config.DecorCountPlacedElsewhere,
                ExcludedWorlds = [.. config.ShoppingExcludedWorlds],
                MaxPriceAgeHours = Math.Max(1, config.PriceHistoricalHours),
                Fallback = (FallbackRule)Math.Clamp(config.ShoppingFallbackRule, 0, 2),
                FallbackPercent = Math.Clamp(config.ShoppingFallbackPercent, 0, 500),
            };
        }
    }

    /// <summary>
    /// Gets the worlds that refused a visit for congestion in the last hour (Renomaly, 2026-12-16): plans, retries
    /// and continued runs leave them out until then. Kept while the plugin runs.
    /// </summary>
    internal CongestedWorlds Congested { get; } = new();

    /// <summary>Notes that a world refused a visit for congestion, and plans again without it.</summary>
    internal void NoteCongested(string world)
    {
        Congested.Note(world, DateTimeOffset.UtcNow);
        Invalidate();
    }

    /// <summary>Lets plans use a world again that was left out as congested.</summary>
    internal void TryAgain(string world)
    {
        Congested.Forget(world);
        Invalidate();
    }

    // The worlds a plan leaves out: the player's own, and those found congested within the hour.
    private HashSet<string> Avoided(ShoppingPreferences prefs) =>
        prefs.ExcludedWorlds.Concat(Congested.Current(DateTimeOffset.UtcNow).Select(c => c.World)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the worlds a list's "Shop in" choice lets it buy on and their name ("Aether"), or null worlds when it
    /// isn't known yet (logged out). The list's plan lines and rows use it too, so a row never prices an item on a
    /// world the planner won't visit (DalamudQA recheck of PR 30, 2026-12-18).
    /// </summary>
    public (IReadOnlySet<string>? Worlds, string Label) ShopIn(DecorProject? project)
    {
        // Rows ask every frame: the answer is kept for half a second (PR 30 QA code note).
        var now = Environment.TickCount64;
        if (shopInCache.TryGetValue(project?.Id ?? Guid.Empty, out var kept) && now - kept.At < 500)
        {
            return kept.Value;
        }

        var value = WorkOutShopIn(project);
        shopInCache[project?.Id ?? Guid.Empty] = (now, value);
        return value;
    }

    // The worlds and data centre a plan needs whole prices of: where it may shop, and where it weighs staying against
    // travelling. A data centre comes before its worlds.
    private List<string> PartsOf(ShoppingPreferences prefs, string home, string current)
    {
        string[] parts = !ShoppingRun.CanChangeWorld ? [current]
            : prefs.Scope == TravelScope.HomeWorld ? [home]
            : [prefs.Scope == TravelScope.DataCentre && home.Length > 0 ? plugin.Worlds.DataCenterOf(home) : string.Empty, home, current];
        return [.. parts.Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Gets the worlds and data centres to ask for by themselves when prices are read, for the lists that want each item.</summary>
    /// <param name="ids">The items prices are read for.</param>
    /// <returns>Each world or data centre with its items, data centres first.</returns>
    public IReadOnlyList<(string Scope, List<uint> Ids)> PartsToRead(IReadOnlyCollection<uint> ids)
    {
        var (home, current) = Where();
        var wanted = ids.ToHashSet();
        var projects = plugin.Store.Data.DecorProjects.ToDictionary(p => p.Id);
        var parts = plugin.Store.Data.Wishlist.Where(w => wanted.Contains(w.ItemId))
            .GroupBy(w => w.ProjectId is { } id ? projects.GetValueOrDefault(id) : null)
            .SelectMany(list => PartsOf(For(list.Key), home, current).SelectMany(p => list.Select(w => (Scope: p, w.ItemId))))
            .Distinct()
            .ToList();
        var now = DateTimeOffset.UtcNow;
        foreach (var (scope, item) in parts)
        {
            partsAsked[(item, scope)] = now;
        }

        return [.. parts.GroupBy(p => p.Scope, p => p.ItemId).OrderBy(g => plugin.Worlds.IdOf(g.Key) is not null).Select(g => (g.Key, g.ToList()))];
    }

    private static (string Home, string Current) Where()
    {
        var me = Plugin.ObjectTable.LocalPlayer;
        var home = me is not null && me.HomeWorld.IsValid ? me.HomeWorld.Value.Name.ToString() : string.Empty;
        return (home, me is not null && me.CurrentWorld.IsValid ? me.CurrentWorld.Value.Name.ToString() : home);
    }

    /// <summary>Gets whether prices where a list shops are still to be read for an item, so nothing can be said about them yet.</summary>
    /// <param name="project">The list; null for the unsorted wishlist.</param>
    /// <param name="market">The item's prices in the region.</param>
    /// <returns>True while they are.</returns>
    public bool Unread(DecorProject? project, ItemMarket market)
    {
        var (home, current) = Where();
        return PartsOf(For(project), home, current) is [var first, ..] && market.Misses(first);
    }

    // Shared by every caller, so handed out read-only.
    private readonly Dictionary<Guid, (long At, (IReadOnlySet<string>? Worlds, string Label) Value)> shopInCache = [];

    private (IReadOnlySet<string>? Worlds, string Label) WorkOutShopIn(DecorProject? project)
    {
        var prefs = For(project);
        var me = Plugin.ObjectTable.LocalPlayer;
        var home = me is not null && me.HomeWorld.IsValid ? me.HomeWorld.Value.Name.ToString() : string.Empty;
        var current = me is not null && me.CurrentWorld.IsValid ? me.CurrentWorld.Value.Name.ToString() : home;
        var region = home.Length > 0 ? plugin.Worlds.RegionOf(home) ?? string.Empty : string.Empty;
        var worlds = AllowedWorlds(prefs.Scope, home, current, region);
        worlds?.ExceptWith(prefs.ExcludedWorlds);
        var label = !ShoppingRun.CanChangeWorld ? current
            : prefs.Scope switch
            {
                TravelScope.HomeWorld => home,
                TravelScope.DataCentre => home.Length > 0 ? plugin.Worlds.DataCenterOf(home) : string.Empty,
                _ => region.Replace('-', ' '),
            };
        return (worlds, label);
    }

    /// <summary>Gets the preferences a project's runs use.</summary>
    public ShoppingPreferences For(DecorProject? project) => Defaults.With(OverridesOf(project));

    /// <summary>Gets the freshness rules a list is planned with: Settings', with the list's own age limit.</summary>
    public FreshnessRules RulesFor(DecorProject? project) => PriceAge.With(plugin.Prices.Rules, For(project).MaxPriceAgeHours);

    /// <summary>Gets what a list changed for its own runs: a project's, or the unsorted wishlist's when there is no project.</summary>
    public RunOverrides? OverridesOf(DecorProject? project) => project is null ? plugin.Store.Data.UnsortedShopping : project.Shopping;

    /// <summary>
    /// Gets the other lists a list's run also shops for (plan Phase 7; Renomaly approved
    /// estatekeeper/multi-project-concept.png, 2026-12-15), in the order they were picked. Guid.Empty stands for the
    /// unsorted wishlist. Saved with the plugin's data.
    /// </summary>
    /// <param name="open">The open list; null for the unsorted wishlist.</param>
    /// <returns>The picked lists.</returns>
    public IReadOnlyList<Guid> ExtrasOf(Guid? open) => Extras.TryGetValue(open ?? Guid.Empty, out var list) ? list : [];

    /// <summary>Sets the other lists of the open list's run, as "Retry remaining" does for a run of several lists.</summary>
    /// <param name="open">The open list; null for the unsorted wishlist.</param>
    /// <param name="others">The other lists; Guid.Empty for the unsorted wishlist.</param>
    public void SetExtras(Guid? open, IEnumerable<Guid> others)
    {
        var key = open ?? Guid.Empty;
        List<Guid> picked = [.. others.Where(o => o != key).Distinct()];
        if (picked.SequenceEqual(ExtrasOf(open)))
        {
            return;
        }

        if (picked.Count == 0)
        {
            Extras.Remove(key);
        }
        else
        {
            Extras[key] = picked;
        }

        plugin.Store.Save();
        Repin(open);
        Invalidate();
    }

    /// <summary>
    /// Gets a value indicating whether a retry or continued run is waiting, for whichever selection it belongs to. The
    /// open plan's own flag is <see cref="View.Retrying"/>.
    /// </summary>
    public bool Retrying => retry is not null;

    /// <summary>Gets the selection the shopping run window's review is for, or null when it follows the open list.</summary>
    public (string Key, Guid? ProjectId)? Pinned { get; private set; }

    /// <summary>Gets the selection key of a list and the lists picked to shop with it.</summary>
    /// <param name="open">The list; null for the unsorted wishlist.</param>
    /// <returns>The key.</returns>
    public string SelectionOf(Guid? open) => PlanSelection.Key(open, ExtrasOf(open));

    /// <summary>
    /// Ties the review to a list's selection, so opening another list, project or tab while the review is open doesn't
    /// swap the run it would start.
    /// </summary>
    /// <param name="open">The list; null for the unsorted wishlist.</param>
    public void Pin(Guid? open) => Pinned = (SelectionOf(open), open);

    /// <summary>Lets the review follow the open list again. A waiting retry or continued run stays with its selection.</summary>
    public void Unpin() => Pinned = null;

    /// <summary>Notes the selection the main window is drawing this frame, for the review's "you're viewing" line.</summary>
    /// <param name="view">The plan drawn.</param>
    /// <param name="name">Its name.</param>
    public void Viewed(View view, string name) => viewed = (view.Key, name, Dalamud.Bindings.ImGui.ImGui.GetFrameCount());

    /// <summary>Gets the name of the selection the main window drew in the last frame or two, when it isn't the given one.</summary>
    /// <param name="key">The selection the review is for.</param>
    /// <returns>The other selection's name, or null.</returns>
    public string? ViewingOther(string key) =>
        viewed is { } v && v.Key != key && Dalamud.Bindings.ImGui.ImGui.GetFrameCount() - v.Frame <= 2 ? v.Name : null;

    /// <summary>Gets whether a plan is the one the review shows.</summary>
    /// <param name="view">The plan.</param>
    /// <returns>True when nothing is pinned or the plan is the pinned selection.</returns>
    public bool ShowsInReview(View view) => Pinned is not { } pin || pin.Key == view.Key;

    // Picking lists for the pinned list's run keeps the review on that list.
    private void Repin(Guid? open)
    {
        if (Pinned is { } pin && pin.ProjectId == open)
        {
            Pin(open);
        }
    }

    /// <summary>
    /// "Retry remaining" on a run's report (plan Phase 6; Renomaly approved estatekeeper/run-report-concept.png,
    /// 2026-12-15): the list's plan covers only the items that run missed, with prices fetched again, until the retry
    /// starts or is left.
    /// </summary>
    /// <param name="projectId">The list; null for the unsorted wishlist.</param>
    /// <param name="items">The items that run didn't fully buy.</param>
    public void Retry(Guid? projectId, IEnumerable<uint> items)
    {
        // Both lead only to an automatic run, which stable builds don't have.
        if (Features.Shopping.Refuse(AutomatedAction.RetryRun) is { } testingOnly)
        {
            Plugin.ChatGui.PrintError(testingOnly, "EstateKeeper");
            return;
        }

        // A plain retry isn't a continued run; Continue sets its own after this.
        Continuing = null;
        retry = (SelectionOf(projectId), projectId, [.. items.Where(i => i != 0)]);
        Pin(projectId);
        Invalidate();
        var me = Plugin.ObjectTable.LocalPlayer;
        var home = me is not null && me.HomeWorld.IsValid ? me.HomeWorld.Value.Name.ToString() : string.Empty;
        if (home.Length > 0 && plugin.Worlds.RegionOf(home) is { Length: > 0 } region && !plugin.Prices.IsFetching)
        {
            lastAutoFetch = DateTimeOffset.UtcNow;
            plugin.Prices.RefreshDataCentre(region);
        }
    }

    /// <summary>The interrupted run a review continues: when it ended, what it left of its limit, and that limit.</summary>
    /// <param name="RunId">The interrupted run.</param>
    /// <param name="Ended">When it ended.</param>
    /// <param name="Left">What it left of its limit.</param>
    /// <param name="FirstLimit">The limit it started with.</param>
    /// <param name="FirstPrices">The price for one each missing item was first authorised at.</param>
    /// <param name="SpentBefore">What that run and the runs before it spent.</param>
    /// <param name="LastLimit">That run's own limit.</param>
    internal sealed record Continuation(Guid RunId, DateTimeOffset Ended, long Left, long FirstLimit, IReadOnlyDictionary<uint, long> FirstPrices, long SpentBefore, long LastLimit)
    {
        /// <summary>Gets the selection the interrupted run served.</summary>
        public string Key { get; init; } = string.Empty;
    }

    /// <summary>Gets the interrupted run waiting to be continued, for whichever selection it served, or null.</summary>
    internal Continuation? Continuing { get; private set; }

    /// <summary>Gets the interrupted run a plan continues: only the one its own selection served.</summary>
    /// <param name="view">The plan.</param>
    /// <returns>The continuation, or null.</returns>
    internal Continuation? ContinuationFor(View view) => Continuing is { } from && from.Key == view.Key ? from : null;

    /// <summary>A piece a continued run leaves out because the player didn't accept today's price for it.</summary>
    /// <param name="ItemId">The item.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Quantity">How many.</param>
    /// <param name="Where">Where it would have been bought.</param>
    /// <param name="First">The price for one it was first authorised at.</param>
    /// <param name="Reason">Why, for the report.</param>
    internal sealed record LeftOut(uint ItemId, string Name, int Quantity, string Where, long First, string Reason);

    /// <summary>What a continued run takes over from the first one.</summary>
    /// <param name="Limit">The most the continued run may spend.</param>
    /// <param name="FirstLimit">The limit first agreed to, kept also when this run's limit was raised.</param>
    /// <param name="SpentBefore">What the runs before it spent.</param>
    /// <param name="Raised">Whether the player raised this run's limit in the review.</param>
    /// <param name="FirstPrices">The first price per item; only an item whose higher price the player accepted is left out.</param>
    /// <param name="Declined">The pieces left out because their higher price wasn't accepted.</param>
    internal sealed record Carry(long Limit, long FirstLimit, long SpentBefore, bool Raised, IReadOnlyDictionary<uint, long> FirstPrices, IReadOnlyList<LeftOut> Declined);

    // What the player ticked in the review of a continued run. Two separate things (Renomaly, 2026-12-15): a higher
    // limit, held as the figure it was given for, and a higher price per item, held as that item's price.
    private long acceptedLimit = -1;
    private readonly Dictionary<uint, long> acceptedPrices = [];

    /// <summary>Gets the pieces of a continued run that cost more today than the ceiling first agreed to.</summary>
    internal IReadOnlyList<(uint ItemId, long Now, long Ceiling)> OverCeiling(View view) => ContinuationFor(view) is not { } from
        ? []
        : FallbackCeiling.Over(
            view.Run.Market.SelectMany(m => m.Items.Select(i => (i.Key, i.Price, true)))
                .Concat(view.Run.Merchants.Stops.SelectMany(s => s.Items.Select(i => (i.ItemId, i.UnitPrice, false)))),
            from.FirstPrices,
            view.Preferences.FallbackCeilingFor);

    /// <summary>Gets whether the player accepted today's price for one item over its ceiling.</summary>
    internal bool PriceAccepted(uint itemId, long now) => acceptedPrices.TryGetValue(itemId, out var price) && price == now;

    /// <summary>Accepts or declines today's price for one item. Other items are untouched.</summary>
    internal void AcceptPrice(uint itemId, long now, bool accepted)
    {
        if (accepted)
        {
            acceptedPrices[itemId] = now;
        }
        else
        {
            acceptedPrices.Remove(itemId);
        }
    }

    /// <summary>Gets the pieces the continued run leaves out: over their ceiling and not accepted.</summary>
    internal IReadOnlyList<LeftOut> Declined(View view)
    {
        if (ContinuationFor(view) is not { } from)
        {
            return [];
        }

        var list = new List<LeftOut>();
        foreach (var (itemId, now, ceiling) in OverCeiling(view).Where(o => !PriceAccepted(o.ItemId, o.Now)))
        {
            var reason = $"left out: today's price of {now:N0} gil is above its ceiling of {ceiling:N0} and wasn't accepted in the review";
            list.AddRange(view.Run.Market.SelectMany(m => m.Items.Where(i => i.Key == itemId)
                .Select(i => new LeftOut(itemId, i.Name, i.Quantity, m.World, from.FirstPrices.GetValueOrDefault(itemId), reason))));

            // A merchant's piece is left out the same way (Renomaly, 2026-12-15).
            list.AddRange(view.Run.Merchants.Stops.SelectMany(s => s.Items.Where(i => i.ItemId == itemId)
                .Select(i => new LeftOut(itemId, i.Name, i.Quantity, s.Vendor.Vendor.Name, from.FirstPrices.GetValueOrDefault(itemId), reason))));
        }

        return list;
    }

    /// <summary>Gets the estimate of what the review's run buys: the plan without the pieces left out.</summary>
    internal long EstimateOf(View view)
    {
        var declined = Declined(view).Select(d => d.ItemId).ToHashSet();
        return declined.Count == 0
            ? view.Run.Total
            : Math.Max(0, view.Run.Total
                - view.Run.Market.SelectMany(m => m.Items).Where(i => declined.Contains(i.Key)).Sum(i => i.TotalWithTax)
                - view.Run.Merchants.Stops.SelectMany(s => s.Items).Where(i => declined.Contains(i.ItemId)).Sum(i => i.Total));
    }

    /// <summary>Gets a value indicating whether the review's run still has something to buy once the declined pieces are left out.</summary>
    internal bool AnythingToBuy(View view)
    {
        var declined = Declined(view).Select(d => d.ItemId).ToHashSet();
        return view.Run.Market.SelectMany(m => m.Items).Any(i => !declined.Contains(i.Key))
            || view.Run.Merchants.Stops.SelectMany(s => s.Items).Any(i => !declined.Contains(i.ItemId));
    }

    /// <summary>Gets whether the player ticked a limit of its own for the continued run, for the figure it has now.</summary>
    internal bool LimitAccepted(View view) => ContinuationFor(view) is not null && acceptedLimit == SpendGuard.Limit(EstimateOf(view), Math.Max(0, view.Preferences.TolerancePercent));

    /// <summary>Ticks or unticks the continued run's higher limit. Price ceilings are untouched.</summary>
    internal void AcceptLimit(View view, bool accepted) => acceptedLimit = accepted ? SpendGuard.Limit(EstimateOf(view), Math.Max(0, view.Preferences.TolerancePercent)) : -1;

    /// <summary>Gets what the run started from this review takes over from the interrupted one; null for a run of its own.</summary>
    internal Carry? CarryFor(View view)
    {
        if (ContinuationFor(view) is not { } from)
        {
            return null;
        }

        var auth = Authorise(view);
        var accepted = OverCeiling(view).Where(o => PriceAccepted(o.ItemId, o.Now)).Select(o => o.ItemId).ToHashSet();
        return new Carry(
            auth.Limit,
            from.FirstLimit,
            from.SpentBefore,
            auth.IsRaised,
            from.FirstPrices.Where(p => !accepted.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value),
            Declined(view));
    }

    /// <summary>
    /// "Continue run" on an interrupted run's report (Renomaly approved estatekeeper/continue-run-concept.png,
    /// 2026-12-15): the plan covers only what that run was planned to buy and didn't, at fresh prices, and the new
    /// run may spend what the first one left of its limit.
    /// </summary>
    /// <param name="record">The interrupted run.</param>
    /// <param name="open">The source it reopened on: its first list, or the next one when that was deleted.</param>
    public void Continue(ShoppingRunRecord record, Guid? open)
    {
        // Both lead only to an automatic run, which stable builds don't have.
        if (Features.Shopping.Refuse(AutomatedAction.ContinueRun) is { } testingOnly)
        {
            Plugin.ChatGui.PrintError(testingOnly, "EstateKeeper");
            return;
        }

        Retry(open, record.Unresolved().Select(m => m.ItemId));
        acceptedLimit = -1;
        acceptedPrices.Clear();
        Continuing = new Continuation(
            record.Id,
            record.Ended,
            record.LimitLeft,
            record.FirstLimit,
            record.Lines.Where(l => l.ItemId != 0 && l.Bought == 0 && l.Planned > 0).GroupBy(l => Core.Shopping.MixedQuality.Of(l.ItemId, l.Hq)).ToDictionary(g => g.Key, g => g.Max(l => l.Planned)),
            record.SpentInAll,
            record.Limit)
        {
            Key = retry?.Key ?? SelectionOf(open),
        };
    }

    /// <summary>Notes on the interrupted run that its continuation started, so its unspent limit is handed on once.</summary>
    public void Continued()
    {
        if (Continuing is { } from && plugin.Store.Data.ShoppingHistory.FirstOrDefault(r => r.Id == from.RunId) is { } record)
        {
            record.ContinuedAt = DateTimeOffset.UtcNow;
            plugin.Store.Save();
        }
    }

    /// <summary>Goes back to planning the whole list, and lets the review follow the open list again.</summary>
    public void ClearRetry()
    {
        Pinned = null;
        Continuing = null;
        if (retry is not null)
        {
            retry = null;
            Invalidate();
        }
    }

    /// <summary>Drops what was worked out, after a preference or a tick changes.</summary>
    public void Invalidate()
    {
        foreach (var slot in slots.All)
        {
            slot.Until = 0;
        }

        plugin.Plans.Invalidate();
    }

    /// <summary>Gets the planner's figures for a project. Framework thread; cheap to call every frame.</summary>
    public View Get(DecorProject? project, List<WishlistItem> items, IReadOnlyDictionary<uint, int> owned, IReadOnlyList<(DecorProject? Project, List<WishlistItem> Items)>? others = null)
    {
        var now = Environment.TickCount64;
        var listsKey = others is { Count: > 0 } ? string.Join('|', others.Select(o => o.Project?.Id ?? Guid.Empty)) : string.Empty;
        var selection = SelectionOf(project?.Id);
        var slot = slots.Get(selection, () => new Slot());
        if (slot.View is not null && listsKey == slot.ListsKey && now < slot.Until)
        {
            return slot.View;
        }

        slot.ListsKey = listsKey;
        slot.Until = now + 2_000;
        var prefs = For(project);
        var skipped = OverridesOf(project)?.SkippedItems.ToHashSet() ?? [];

        // A retry for another selection waits for it (it used to be dropped as soon as another list was opened).
        var only = retry is { } waiting && waiting.Key == selection ? waiting.Items : null;
        var included = items.Where(i => i.ItemId != 0 && !skipped.Contains(i.ItemId) && (only is null || only.Contains(i.ItemId))).ToList();

        // The other lists picked for this run join the plan; each keeps its own left-out items.
        var lists = new List<Guid?> { project?.Id };
        var perList = new List<(Guid? Id, List<WishlistItem> Items)> { (project?.Id, included) };
        foreach (var (otherProject, otherItems) in others ?? [])
        {
            var left = OverridesOf(otherProject)?.SkippedItems.ToHashSet() ?? [];
            var theirs = otherItems.Where(i => i.ItemId != 0 && !left.Contains(i.ItemId) && (only is null || only.Contains(i.ItemId))).ToList();
            lists.Add(otherProject?.Id);
            perList.Add((otherProject?.Id, theirs));
        }

        if (perList.Count > 1)
        {
            included = [.. perList.SelectMany(l => l.Items)];
        }

        // Lists planned as one run don't both count the same owned piece.
        plugin.Plans.PlanTogether(lists);

        // What the lists count as "needs retrieval" and a retainer was seen holding.
        var notCollected = OverridesOf(project)?.NotCollected.ToHashSet() ?? [];
        var buyInstead = new HashSet<uint>(OverridesOf(project)?.BuyInstead ?? []);
        foreach (var (otherProject, _) in others ?? [])
        {
            buyInstead.UnionWith(OverridesOf(otherProject)?.BuyInstead ?? []);
        }

        var collectAll = RetainerCollection.Plan(
            items.Concat((others ?? []).SelectMany(o => o.Items)).Where(i => i.ItemId != 0).Select(i =>
            {
                var line = plugin.Plans.Line(i);

                // An item bought instead keeps its row, so the choice can be undone.
                return (i.ItemId, line.Name, buyInstead.Contains(i.ItemId) ? plugin.Plans.Retrievable(i) : line.Availability.ToRetrieve, line.Availability.Places);
            }));

        // What a list crafts isn't bought for it, so another list's purchases don't count towards it.
        int ToBring(WishlistItem w)
        {
            var line = plugin.Plans.TripLine(w);
            return line.Availability.Missing - line.Split().Craft;
        }

        var shares = perList.Count > 1
            ? perList.SelectMany(l => l.Items.Select(i => new RunShare(l.Id, i.ItemId, ToBring(i)))).Where(s => s.Quantity > 0).ToList()
            : [];
        var listOf = perList.SelectMany(l => l.Items.Select(i => (i.Id, l.Id))).GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.First().Item2);
        var basePlan = plugin.Shopping.Plan(included, owned);

        var me = Plugin.ObjectTable.LocalPlayer;
        var home = me is not null && me.HomeWorld.IsValid ? me.HomeWorld.Value.Name.ToString() : string.Empty;
        var current = me is not null && me.CurrentWorld.IsValid ? me.CurrentWorld.Value.Name.ToString() : home;
        var region = home.Length > 0 ? plugin.Worlds.RegionOf(home) ?? string.Empty : string.Empty;
        var time = DateTimeOffset.UtcNow;
        var book = plugin.Prices.Book;
        var needs = new List<RouteNeed>();
        var rules = RulesFor(project);
        var scopeWorlds = AllowedWorlds(prefs.Scope, home, current, region);
        var avoided = Avoided(prefs);
        var skippedOld = new Dictionary<uint, SkippedPrice>();
        var oldPrices = new Dictionary<(string World, uint ItemId), DateTimeOffset>();
        var noListings = new List<string>();
        var missingIds = new HashSet<uint>();
        var parts = PartsOf(prefs, home, current);
        var partIds = parts.ConvertAll(p => (Scope: p, Ids: new List<uint>()));

        // Sooner after a failed fetch: one dropped connection shouldn't leave a list without prices for five minutes.
        bool AskAgain(DateTimeOffset asked) => plugin.Prices.RetryAt is { } retryAt ? time >= retryAt : time - asked > AutoFetchEvery;
        void Look(uint id, ItemMarket market)
        {
            foreach (var (scope, ids) in partIds)
            {
                // Prices read since then (a price drop check) are the region's cheapest alone again.
                if (market.Misses(scope) && !(partsAsked.TryGetValue((id, scope), out var asked) && asked >= market.FetchedAt && !AskAgain(asked)))
                {
                    ids.Add(id);
                }
            }
        }

        DateTimeOffset? oldest = null;
        var wantFetch = false;
        var qualities = new Dictionary<uint, Core.Shopping.ItemQuality>();
        var split = new Dictionary<uint, (int Nq, int Hq)>();
        var splitShort = new Dictionary<uint, (int Nq, int Hq)>();
        var splitAlternatives = new Dictionary<uint, IReadOnlyList<WorldPrice>>();
        var keyedShares = new List<RunShare>();
        foreach (var group in included.GroupBy(w => w.ItemId))
        {
            // Shopping tab lines buy only the quality they ask for; Decorate items keep every listing in the plan.
            var lineQualities = group.Select(plugin.ShoppingQuality).Where(q => q is not null).Select(q => q!.Value).ToList();
            Core.Shopping.ItemQuality? quality = lineQualities.Count > 0 ? Core.Shopping.ShoppingLists.Combine(lineQualities) : null;
            if (quality is { } q)
            {
                qualities[group.Key] = q;
            }

            int MarketPieces(WishlistItem w)
            {
                var line = plugin.Plans.TripLine(w);
                return line.Lines.Where(l => l.Kind == SourceKind.Market).Sum(l => l.Quantity)
                    + (line.Unresolved is { Reason: UnresolvedReason.Unpriced } gap && plugin.Furniture.IsMarketable(w.ItemId) ? gap.Quantity : 0);
            }

            var quantity = group.Sum(MarketPieces);
            if (quantity <= 0)
            {
                // A merchant has it, but the market may be cheaper: its prices load by themselves like the rest, or a new
                // list of only merchant items never had any (DalamudQA on PR 100).
                if (region.Length > 0 && plugin.Furniture.IsMarketable(group.Key) && group.Any(w => plugin.Plans.Left(w) > 0))
                {
                    if (book.Market(group.Key, region) is not { } priced)
                    {
                        missingIds.Add(group.Key);
                        wantFetch = true;
                    }
                    else
                    {
                        wantFetch |= time - priced.FetchedAt > TimeSpan.FromHours(1);
                        Look(group.Key, priced);
                    }
                }

                continue;
            }

            // "NQ only" and "HQ only" in one run: each quality is its own need, keyed apart (MixedQuality), with "Any"
            // pieces going where they're cheaper (Renomaly chose "buy each quality separately", 2026-12-19).
            var strictNq = group.Where(w => plugin.ShoppingQuality(w) == Core.Shopping.ItemQuality.NqOnly).Sum(MarketPieces);
            var strictHq = group.Where(w => plugin.ShoppingQuality(w) == Core.Shopping.ItemQuality.HqOnly).Sum(MarketPieces);
            // Only lines still missing pieces count: an HQ only line that's done doesn't split the item (DalamudQA recheck on PR 39).
            var mixed = group.Any(w => plugin.ShoppingQuality(w) == Core.Shopping.ItemQuality.HqOnly && plugin.Plans.Left(w) > 0)
                && group.Any(w => plugin.ShoppingQuality(w) != Core.Shopping.ItemQuality.HqOnly && plugin.Plans.Left(w) > 0);

            if (region.Length == 0 || book.Market(group.Key, region) is not { } market)
            {
                noListings.Add(ItemSources.Name(group.Key));
                missingIds.Add(group.Key);
                wantFetch = true;
                continue;
            }

            // A merchant who sells it for a little more than a distant board does can save the travel. Not for HQ, which
            // merchants don't sell, nor when the player chose where a line is bought.
            var merchantUnit = quality != Core.Shopping.ItemQuality.HqOnly && !group.Any(w => MarketPieces(w) > 0 && plugin.Plans.ChoosesSource(w))
                ? plugin.Shopping.ReachableMerchantPrice(group.Key)
                : null;

            oldest = oldest is null || market.FetchedAt < oldest ? market.FetchedAt : oldest;
            wantFetch |= time - market.FetchedAt > TimeSpan.FromHours(1);
            Look(group.Key, market);
            var usable = market.Listings
                .Where(l => quality is not { } wanted || Core.Shopping.ItemQualities.Accepts(wanted, l.Hq))
                .Where(l => FreshnessRules.Actionable(rules.Of(market.UploadOf(l.World), time)))
                .ToList();

            // A list with an age limit of its own keeps to it.
            var older = OverridesOf(project)?.MaxPriceAgeHours is null ? PriceAge.Older(market, rules, time) : [];
            var homeFresh = rules.Of(market.UploadOf(home), time) is PriceFreshness.Fresh or PriceFreshness.Warning;

            // What was left out for its age though cheaper, and what is used though over a day old, for the stops' rows.
            if (PriceAge.Skipped(market, rules, time, w => !avoided.Contains(w) && (scopeWorlds is null || scopeWorlds.Contains(w))) is { } left)
            {
                skippedOld[group.Key] = left;
            }

            foreach (var world in usable.Concat(older).Select(l => l.World).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (market.UploadOf(world) is { } seen && time - seen > PriceAge.Marked)
                {
                    oldPrices[(world, group.Key)] = seen;
                }
            }

            if (mixed)
            {
                var all = market.Listings.Where(l => FreshnessRules.Actionable(rules.Of(market.UploadOf(l.World), time))).ToList();
                var (nqPieces, hqPieces) = Core.Shopping.MixedQuality.Split(strictNq, strictHq, quantity - strictNq - strictHq, all);
                split[group.Key] = (nqPieces, hqPieces);

                // Pieces a strict line wants that no listing of its quality covers: still wanted, just not buyable on
                // this trip (DalamudQA on PR 39: an HQ need with no HQ listings read as "HQ 0").
                int Short(Core.Shopping.ItemQuality q) => group.Where(w => plugin.ShoppingQuality(w) == q).Sum(w => Math.Max(0, plugin.Plans.Left(w) - MarketPieces(w)));
                splitShort[group.Key] = (Short(Core.Shopping.ItemQuality.NqOnly), Short(Core.Shopping.ItemQuality.HqOnly));
                var hqKey = Core.Shopping.MixedQuality.Of(group.Key, true);
                var name = ItemSources.Name(group.Key);

                // The quality goes in the name only when the plan has a row of each (DalamudQA on PR 39).
                var both = nqPieces > 0 && hqPieces > 0;
                qualities[group.Key] = Core.Shopping.ItemQuality.NqOnly;
                qualities[hqKey] = Core.Shopping.ItemQuality.HqOnly;
                if (nqPieces > 0)
                {
                    needs.Add(new RouteNeed(group.Key, both ? $"{name} (NQ)" : name, nqPieces, [.. all.Where(l => !l.Hq)], homeFresh) { MerchantUnit = merchantUnit, OlderListings = [.. older.Where(l => !l.Hq)] });
                }

                if (hqPieces > 0)
                {
                    needs.Add(new RouteNeed(hqKey, $"{name} (HQ)", hqPieces, [.. all.Where(l => l.Hq)], homeFresh) { OlderListings = [.. older.Where(l => l.Hq)] });
                }

                // Each quality falls back to the next cheapest world that lists that quality.
                splitAlternatives[group.Key] = Cheapest(all.Where(l => !l.Hq));
                splitAlternatives[hqKey] = Cheapest(all.Where(l => l.Hq));

                // Purchases go to "NQ only" and "HQ only" lines of their own quality first, then to "Any" lines.
                keyedShares.AddRange(Core.Shopping.MixedQuality.Shares(
                    [.. group.Select(w => (listOf.GetValueOrDefault(w.Id), plugin.ShoppingQuality(w), ToBring(w)))],
                    group.Key,
                    nqPieces - strictNq));
                continue;
            }

            // An HQ only item says so in the plan and the report, as a split one does (DalamudQA recheck on PR 39).
            var plain = ItemSources.Name(group.Key);
            needs.Add(new RouteNeed(group.Key, quality == Core.Shopping.ItemQuality.HqOnly ? $"{plain} (HQ)" : plain, quantity, usable, homeFresh)
            {
                MerchantUnit = merchantUnit,
                OlderListings = [.. older.Where(l => quality is not { } wanted || Core.Shopping.ItemQualities.Accepts(wanted, l.Hq))],
            });
        }

        // Items bought in both qualities share out by quality; the rest as before.
        if (split.Count > 0 && perList.Count > 1)
        {
            shares = [.. shares.Where(s => !split.ContainsKey(s.ItemId)), .. keyedShares];
        }

        // Prices load by themselves when the planner is open and they're missing or over an hour old.
        // Items never priced before don't wait for the five minutes (DalamudQA on PR 35: a new project said "No listings yet").
        var known = autoFetchedMissing;
        var newItems = missingIds.Any(id => !known.Contains(id));
        if (wantFetch && region.Length > 0 && !plugin.Prices.IsFetching && (AskAgain(lastAutoFetch) || newItems) && !plugin.Shopping.Running)
        {
            lastAutoFetch = time;
            autoFetchedMissing = [.. known, .. missingIds];
            plugin.Prices.RefreshDataCentre(region);
        }
        else if (partIds.Any(p => p.Ids.Count > 0) && !plugin.Prices.IsFetching && !plugin.Shopping.Running)
        {
            // Another choice of where to shop, or another world to be on, since the prices were read.
            foreach (var (scope, ids) in partIds)
            {
                ids.ForEach(id => partsAsked[(id, scope)] = time);
            }

            plugin.Prices.ReadParts(region, partIds.FindAll(p => p.Ids.Count > 0));
        }

        var allowed = AllowedWorlds(prefs.Scope, home, current, region);
        var options = new RouteOptions
        {
            CurrentWorld = current,
            HomeWorld = home,
            DataCentreOf = plugin.Worlds.DataCenterOf,
            AllowedWorlds = allowed,
            ExcludedWorlds = Avoided(prefs),
            WorldThreshold = prefs.WorldThreshold,
            TransferThreshold = prefs.TransferThreshold,
            MaxExcess = prefs.MaxExcess,
            ReturnHome = prefs.ReturnHome,
        };

        var signature = Signature(project?.Id, prefs, current, home, needs) + listsKey + '|' + string.Join(',', Avoided(prefs).Order(StringComparer.OrdinalIgnoreCase));
        if (signature != slot.PlannedFor)
        {
            if (needs.Count == 0)
            {
#if DEV_BUILD || QA_BUILD
                // Traces strategy cards saying "Nothing to buy on the market board" while the tiles show a market plan (DalamudQA on PR 50).
                if (basePlan.Market.Count > 0)
                {
                    Plugin.Log.Information($"[planner] no route needs but {basePlan.Market.Sum(m => m.Items.Count)} market line(s) in the base plan; prices for {string.Join(", ", basePlan.Market.SelectMany(m => m.Items).Select(i => i.Name).Distinct().Take(5))}");
                }
#endif
                slot.Comparison = null;
                slot.PlannedFor = signature;

                // Forget the plan last started: if the same needs come back (the list was done, then isn't), their
                // signature must start a new plan. Otherwise it matches planningFor, no plan starts, and the planner
                // shows "working out the route" until a price or preference changes.
                slot.PlanningFor = string.Empty;
            }
            else if (slot.PlanningFor != signature)
            {
                slot.PlanningFor = signature;
                _ = Task.Run(() => StrategyComparison.Compare(needs, options)).ContinueWith(
                    done => Plugin.Framework.RunOnFrameworkThread(() =>
                    {
                        if (slot.PlanningFor != signature)
                        {
                            return;
                        }

                        if (done.IsFaulted)
                        {
                            Plugin.Log.Warning(done.Exception, "[planner] planning failed");
                            slot.Comparison = null;
                        }
                        else
                        {
                            slot.Comparison = done.Result;
                        }

                        slot.PlannedFor = signature;
                        slot.Until = 0;
                    }),
                    TaskScheduler.Default);
            }
        }

        var ready = signature == slot.PlannedFor;
        var comparison = slot.Comparison;
        var route = ready ? comparison?.Of(prefs.Strategy).Plan : null;

        // Set with or without a route: when nothing on the list has a price there is none (DalamudQA on PR 105).
        var runPlan = basePlan with { NeverPriced = noListings };
        if (route is not null)
        {
            var stops = route.Stops
                .Select(s => new MarketStop(s.World, s.DataCentre, s.Lines.Select(l => new MarketNeed(Core.Shopping.MixedQuality.ItemOf(l.ItemId), l.Name, l.Quantity, l.Listings.Max(x => x.Unit), s.World) { Quality = QualityFor(qualities, l.ItemId), Key = l.ItemId }).ToList()))
                .ToList();
            // A world the run falls back to has to be one the preferences allow, too.
            var skip = options.ExcludedWorlds;
            runPlan = runPlan with
            {
                Alternatives = basePlan.Alternatives.Where(p => !split.ContainsKey(p.Key)).Concat(splitAlternatives).ToDictionary(
                    p => p.Key,
                    p => (IReadOnlyList<WorldPrice>)p.Value.Where(w => !skip.Contains(w.World) && (allowed is null || allowed.Contains(w.World))).ToList()),
                Merchants = plugin.Shopping.WithMerchants(basePlan.Merchants, route.Merchant),
                Market = stops,
                MarketCost = route.MarketCost,
                Unreachable = [],
                Unpriced = [.. noListings, .. route.Gaps.Select(g => g.Name)],
            };
        }

        // Only what the run can buy is shared out between the lists.
        // Exchanges for Poetics and scrips count as bought by the run too (DalamudQA recheck of PR 25, 2026-12-18).
        var shops = runPlan.Merchants.Stops.Concat(runPlan.Exchanges.Stops).ToList();
        var buyable = shops.SelectMany(st => st.Items).Select(i => i.ItemId).Concat(runPlan.Market.SelectMany(m => m.Items).Select(i => i.Key)).ToHashSet();
        shares = [.. shares.Where(s => buyable.Contains(s.ItemId))];
        var merchantPieces = shops.Sum(st => st.Items.Sum(i => i.Quantity));
        var marketPieces = runPlan.Market.Sum(m => m.Items.Sum(i => i.Quantity));
        var view = new View(
            project?.Id,
            prefs,
            runPlan,
            ready ? comparison : null,
            route,
            !ready && needs.Count > 0,
            region,
            home,
            current,
            merchantPieces + marketPieces,
            buyable.Count,
            oldest,
            skipped)
        {
            Lists = lists,
            Shares = shares,
            CollectAll = collectAll,
            NotCollected = notCollected,
            BuyInstead = buyInstead,
            SkippedOld = skippedOld,
            OldPrices = oldPrices,
            Key = selection,
            Retried = only,
            Split = split,
            SplitShort = splitShort,
        };
        slot.View = view;
        return view;
    }

    // Each world's cheapest price per piece, cheapest world first: an item's fallback worlds for one quality.
    private static IReadOnlyList<WorldPrice> Cheapest(IEnumerable<MarketListing> listings) =>
        [.. listings.GroupBy(l => l.World, StringComparer.OrdinalIgnoreCase)
            .Select(g => new WorldPrice { World = g.Key, Price = g.Min(l => l.Unit) })
            .OrderBy(w => w.Price)];

    // The quality a run line buys: a Shopping tab line's own, else NQ, as Decorate runs always bought.
    private static Core.Shopping.ItemQuality QualityFor(Dictionary<uint, Core.Shopping.ItemQuality> qualities, uint itemId) =>
        qualities.TryGetValue(itemId, out var quality) ? quality : Core.Shopping.ItemQuality.NqOnly;

    /// <summary>Gets what the review shows and the run enforces.</summary>
    public RunAuthorisation Authorise(View view) => new(EstimateOf(view), view.Preferences.TolerancePercent, view.Preferences.KeepGil)
    {
        Carried = ContinuationFor(view)?.Left,
        Raised = LimitAccepted(view),
        Capped = [.. PlanCaps(view).Select(c => (c.Cap, c.Part))],
    };

    /// <summary>A growing plan a trip shops for, and what its spending limit leaves for that.</summary>
    /// <param name="Use">The plan.</param>
    /// <param name="Cap">Its list, and what the trip may spend for it: with the limit the player has just raised, when they did.</param>
    /// <param name="Part">What its part of the trip should cost.</param>
    /// <param name="Raise">The limit that would cover the trip, or null while the plan's own does.</param>
    /// <param name="Raised">Whether the player ticked that limit.</param>
    internal sealed record PlanCap(Core.Gardening.CrossUse Use, RunCap Cap, long Part, long? Raise, bool Raised);

    // The limits ticked in the review, by plan. They count only for the figure they were given for.
    private readonly Dictionary<Guid, long> acceptedPlanLimits = [];

    /// <summary>
    /// Gets the growing plans a trip shops for: "the most a trip may spend is the smaller of Shopping's limit and what's
    /// left for the plan" (specification approved by Renomaly, 2026-12-26).
    /// </summary>
    /// <param name="view">The plan of the trip.</param>
    internal IReadOnlyList<PlanCap> PlanCaps(View view)
    {
        var caps = plugin.Supplies.Caps(view.Lists);
        if (caps.Count == 0)
        {
            return [];
        }

        var declined = Declined(view).Select(d => d.ItemId).ToHashSet();
        var buys = view.Run.Merchants.Stops.SelectMany(s => s.Items).Select(i => (Key: i.ItemId, i.Quantity, i.Total))
            .Concat(view.Run.Market.SelectMany(m => m.Items).Select(i => (i.Key, i.Quantity, Total: i.TotalWithTax)))
            .Where(i => !declined.Contains(i.Key)).ToList();
        var parts = RunCosts.Of(view.Shares, view.Lists[0], buys).SelectMany(p => p).ToLookup(p => p.ProjectId, p => p.Gil);
        return
        [
            .. from cap in caps
               let use = plugin.Supplies.PlanOf(cap.ListId)!
               let part = parts[cap.ListId].Sum()
               let raise = part > cap.Left ? plugin.Supplies.Covering(use, cap, SpendGuard.Limit(part, Math.Max(0, view.Preferences.TolerancePercent)), i => Buys(cap.ListId, i)) : (long?)null
               let raised = raise is { } to && acceptedPlanLimits.GetValueOrDefault(use.Id) == to
               select new PlanCap(use, raised ? cap with { Left = cap.Left + raise!.Value - use.Limits!.Gil } : cap, part, raise, raised),
        ];

        int Buys(Guid list, uint item) => view.Shares.Count == 0 ? buys.Where(b => b.Key == item).Sum(b => b.Quantity) : view.Shares.Where(s => s.ProjectId == list && s.ItemId == item).Sum(s => s.Quantity);
    }

    /// <summary>Ticks or unticks a plan's higher spending limit. It's written into the plan when the trip starts.</summary>
    internal void AcceptPlanLimit(PlanCap cap, bool accepted)
    {
        acceptedPlanLimits.Remove(cap.Use.Id);
        if (accepted && cap.Raise is { } to)
        {
            acceptedPlanLimits[cap.Use.Id] = to;
        }
    }

    /// <summary>Raises the limits the player ticked, because the trip starts now.</summary>
    internal void RaisePlans(View view)
    {
        foreach (var cap in PlanCaps(view).Where(c => c.Raised))
        {
            plugin.Supplies.Raise(cap.Use, cap.Raise!.Value);
        }

        acceptedPlanLimits.Clear();
    }

    private HashSet<string>? AllowedWorlds(TravelScope scope, string home, string current, string region)
    {
        var compare = StringComparer.OrdinalIgnoreCase;
        if (!ShoppingRun.CanChangeWorld)
        {
            return new HashSet<string>(compare) { current };
        }

        if (home.Length == 0)
        {
            return null;
        }

        var centre = plugin.Worlds.DataCenterOf(home);
        return scope switch
        {
            TravelScope.HomeWorld => new HashSet<string>(compare) { home },
            TravelScope.DataCentre => plugin.Worlds.Worlds.Select(w => w.Name).Where(w => compare.Equals(plugin.Worlds.DataCenterOf(w), centre)).ToHashSet(compare),
            _ => plugin.Worlds.Worlds.Select(w => w.Name).Where(w => compare.Equals(plugin.Worlds.RegionOf(w), region)).ToHashSet(compare),
        };
    }

    private static string Signature(Guid? project, ShoppingPreferences prefs, string current, string home, List<RouteNeed> needs)
    {
        var hash = default(HashCode);
        hash.Add(project);
        hash.Add(prefs.Scope);
        hash.Add(prefs.WorldThreshold);
        hash.Add(prefs.TransferThreshold);
        hash.Add(prefs.MaxExcess);
        hash.Add(prefs.ReturnHome);
        hash.Add(prefs.MaxPriceAgeHours);
        hash.Add(string.Join('|', prefs.ExcludedWorlds));
        hash.Add(current);
        hash.Add(home);
        hash.Add(ShoppingRun.CanChangeWorld);
        long listings = 0;
        foreach (var need in needs)
        {
            hash.Add(need.ItemId);
            hash.Add(need.Quantity);
            hash.Add(need.HomeReliable);
            hash.Add(need.MerchantUnit);
            hash.Add(need.Listings.Count);
            hash.Add(need.OlderListings.Count);
            foreach (var listing in need.Listings.Concat(need.OlderListings))
            {
                listings += listing.Cost + (listing.Quantity * 31L) + listing.World.Length;
            }
        }

        hash.Add(listings);
        return $"{needs.Count}:{hash.ToHashCode():X8}";
    }

    /// <summary>What the Shopping Planner shows.</summary>
    /// <param name="ProjectId">The project, or null for the unsorted wishlist.</param>
    /// <param name="Preferences">The preferences in force.</param>
    /// <param name="Run">The run the chosen strategy gives: merchants first, then the route's worlds.</param>
    /// <param name="Comparison">The three strategies, or null while planning or with nothing to buy on the market.</param>
    /// <param name="Route">The chosen strategy's route, or null.</param>
    /// <param name="Planning">Whether strategies are being planned.</param>
    /// <param name="Region">The home world's region.</param>
    /// <param name="Home">The home world.</param>
    /// <param name="Current">The world the player is on.</param>
    /// <param name="Pieces">Pieces the run buys.</param>
    /// <param name="Items">Items the run buys.</param>
    /// <param name="PricesFrom">When the oldest price was fetched, or null.</param>
    /// <param name="Skipped">Items left out of the run.</param>
    internal sealed record View(
        Guid? ProjectId,
        ShoppingPreferences Preferences,
        ShoppingRun.RunPlan Run,
        StrategyComparison? Comparison,
        RoutePlan? Route,
        bool Planning,
        string Region,
        string Home,
        string Current,
        int Pieces,
        int Items,
        DateTimeOffset? PricesFrom,
        HashSet<uint> Skipped)
    {
        /// <summary>Gets the lists the plan shops for, the open one first; one entry when it's only that list.</summary>
        public IReadOnlyList<Guid?> Lists { get; init; } = [];

        /// <summary>Gets everything the run's lists could collect from retainers, ticked or not (plan Phase 7).</summary>
        public IReadOnlyList<CollectNeed> CollectAll { get; init; } = [];

        /// <summary>Gets the items unticked in the Collect stop.</summary>
        public IReadOnlySet<uint> NotCollected { get; init; } = new HashSet<uint>();

        /// <summary>Gets the pieces to collect: the ticked ones.</summary>
        public IReadOnlyList<CollectNeed> Collect => [.. CollectAll.Where(c => !NotCollected.Contains(c.ItemId) && !BuyInstead.Contains(c.ItemId))];

        /// <summary>Gets, per item, the cheaper listing left out because its world's prices are too old.</summary>
        public IReadOnlyDictionary<uint, SkippedPrice> SkippedOld { get; init; } = new Dictionary<uint, SkippedPrice>();

        /// <summary>Gets when a world's prices for an item were seen, where the plan may use prices over a day old.</summary>
        public IReadOnlyDictionary<(string World, uint ItemId), DateTimeOffset> OldPrices { get; init; } = new Dictionary<(string World, uint ItemId), DateTimeOffset>();

        /// <summary>Gets the items bought although a retainer holds them ("Buy instead").</summary>
        public IReadOnlySet<uint> BuyInstead { get; init; } = new HashSet<uint>();

        /// <summary>Gets what each list wants of each item, lists in picked order.</summary>
        public IReadOnlyList<RunShare> Shares { get; init; } = [];

        /// <summary>
        /// Gets, for each item bought as NQ and HQ separately, the pieces planned of each (restructure phase 3). Items
        /// bought in one quality aren't here.
        /// </summary>
        public IReadOnlyDictionary<uint, (int Nq, int Hq)> Split { get; init; } = new Dictionary<uint, (int Nq, int Hq)>();

        /// <summary>
        /// Gets, for the same items, the pieces "NQ only" and "HQ only" lines want that no listing of their quality
        /// covers: still wanted, but this trip can't buy them.
        /// </summary>
        public IReadOnlyDictionary<uint, (int Nq, int Hq)> SplitShort { get; init; } = new Dictionary<uint, (int Nq, int Hq)>();

        /// <summary>Gets the selection the plan is for (<see cref="PlanSelection.Key"/>).</summary>
        public string Key { get; init; } = string.Empty;

        /// <summary>Gets a value indicating whether the plan covers only what a past run missed (a retry or continued run).</summary>
        public bool Retrying => Retried is not null;

        /// <summary>Gets the items a retry or continued run is for, or null when the plan is for everything on its lists.</summary>
        public IReadOnlySet<uint>? Retried { get; init; }
    }

    // One selection's worked-out plan: the view, how long it's good for, and the strategies planned for it.
    private sealed class Slot
    {
        public View? View { get; set; }

        public long Until { get; set; }

        public string ListsKey { get; set; } = string.Empty;

        public string PlannedFor { get; set; } = string.Empty;

        public string PlanningFor { get; set; } = string.Empty;

        public StrategyComparison? Comparison { get; set; }
    }
}
