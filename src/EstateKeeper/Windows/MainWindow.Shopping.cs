using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// The Shopping page (Renomaly approved the Daylight mock-ups, 2026-12-23): what is missing from Decorate's projects and
/// the player's own lists of any item, each alone or several in one trip, with what to buy, the plan and past runs. The
/// page shows for everyone; only the automatic run needs the beta.
/// </summary>
internal sealed partial class MainWindow
{
    // To buy, Plan and Past runs, for lists and Decorate's projects alike.
    private static readonly string[] ShoppingViews = ["To buy", "Plan", "Past runs"];
    private static readonly string[] ShoppingViewsShort = ["To buy", "Plan", "Past"];
    private static readonly string[] QualityNames = ["Any", "NQ only", "HQ only"];
    private const string AboutQuality = "NQ is normal quality, HQ is high quality.";

    // Amounts of Poetics and scrips (estatekeeper/currency-shopping-concept.png, 2026-12-18).
    private static Vector4 CurrencyBlue => Theme.Pending;

    // The source open in the Shopping tab: a shopping list or a Decorate project by id, or the unsorted wishlist.
    private ShoppingSource? shoppingOpen;
    private bool shoppingListRestored;

    // The list last open came from the settings, and nobody has asked for it since.
    private bool shoppingOpensByItself;
    private string newListName = string.Empty;
    private string renameListName = string.Empty;
    private string pastedList = string.Empty;

    // What a paste left to say, and the list it's about: it doesn't show on any other (DalamudQA, 2026-12-31).
    private (ShoppingSource? List, string Text)? pasteMessage;

    /// <summary>
    /// Opens the Shopping tab on a source (a list, a Decorate project or the unsorted wishlist), on a view when given
    /// (0 To buy, 1 Plan, 2 Past runs). Every way into the Shopping tab goes through here.
    /// </summary>
    private void OpenShoppingSource(ShoppingSource source, int? view = null)
    {
        OpenPage(MainTab.Shopping);
        SelectShoppingSource(source);
        (shoppingListRestored, shoppingOpensByItself) = (true, false);
        if (view is { } v)
        {
            ShowShoppingView(v);
        }
    }

    private void ShowShoppingView(int view)
    {
        if (plugin.Configuration.ShoppingListView != view)
        {
            plugin.Configuration.ShoppingListView = view;
            plugin.SaveConfiguration();
        }
    }

    /// <summary>Makes a source the open one in the Shopping tab, closing the previous one's open row.</summary>
    private void SelectShoppingSource(ShoppingSource source)
    {
        if (shoppingOpen != source)
        {
            shoppingOpenRow = null;
            buySearch = string.Empty;
        }

        shoppingOpen = source;
    }

    /// <summary>Reads the source last open in the Shopping tab from the settings, once.</summary>
    private void RestoreShoppingSource()
    {
        if (!shoppingListRestored)
        {
            (shoppingListRestored, shoppingOpensByItself) = (true, true);
            var config = plugin.Configuration;
            shoppingOpen = ShoppingSources.Restore(config.ShoppingLastList, config.ShoppingLastUnsorted, plugin.Store.Data.DecorProjects);
        }
    }

    /// <summary>Prepares the review for the Shopping tab list last open, without drawing this window.</summary>
    private void RefreshShoppingListPreview()
    {
        var data = plugin.Store.Data;
        RestoreShoppingSource();

        // A list, a Decorate project or the unsorted wishlist: whatever the Shopping tab has open.
        if (shoppingOpen is not { } open || ShoppingSources.Find(open.ProjectId, data.DecorProjects) != open)
        {
            return;
        }

        var source = open.ProjectId is { } id ? data.DecorProjects.FirstOrDefault(p => p.Id == id) : null;
        var items = DecorProjects.ItemsOf(data.Wishlist, open.ProjectId, data.DecorProjects).ToList();
        PrepareShoppingPreview(source, items, FurnishingInventory.Totals(data.Furnishings));
    }

    /// <summary>What there is to shop for, as it stands in the list beside the page.</summary>
    /// <param name="Homes">Projects for a home.</param>
    /// <param name="Future">Projects without one.</param>
    /// <param name="Own">The player's own lists, with the loose wishes.</param>
    /// <param name="Ticked">Those that shop together, in the order they stand in the list.</param>
    private readonly record struct ShoppingChoice(List<SourceItems> Homes, List<SourceItems> Future, List<SourceItems> Own, List<SourceItems> Ticked);

    /// <summary>Reads what there is to shop for, and keeps one of them open while there is any. The page and the mini window share it.</summary>
    private ShoppingChoice PickShoppingSources()
    {
        var data = plugin.Store.Data;
        var config = plugin.Configuration;
        RestoreShoppingSource();
#if DEV_BUILD || QA_BUILD
        var sourcesStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        var lists = ShoppingSources.Lists(data.DecorProjects, data.Wishlist);
        var keep = TickedSources();
        var fromDecorate = ShoppingSources.FromDecorate(data.DecorProjects, data.Wishlist, plugin.Plans.Left, keep);
#if DEV_BUILD || QA_BUILD
        // With the tab total ([perf] tab 7), splits the first-open hitch: owned counts for every project, then the plan.
        PerfNote("shopping sources (owned counts)", sourcesStarted);
#endif

        // Keeps the open source while it shows; else your lists first, as before, then the first project with something missing.
        if (ShoppingSources.Pick(shoppingOpen, fromDecorate, lists) is { } pick)
        {
            if (shoppingOpensByItself && !plugin.ShoppingBusy)
            {
                pick = ShoppingSources.WithSomethingToBuy(pick, keep, fromDecorate, lists, s => s.Items.Exists(i => PiecesToBuy(s.Project, i, plugin.Plans.Line(i)) > 0));
            }

            shoppingOpensByItself = false;
            SelectShoppingSource(pick);
        }
        else
        {
            shoppingOpen = null;
        }

        var lastList = shoppingOpen?.Id ?? Guid.Empty;
        var lastUnsorted = shoppingOpen == ShoppingSource.Unsorted;
        if (config.ShoppingLastList != lastList || config.ShoppingLastUnsorted != lastUnsorted)
        {
            config.ShoppingLastList = lastList;
            config.ShoppingLastUnsorted = lastUnsorted;
            plugin.SaveConfiguration();
        }

        // Projects for a home come first, then the ones without. Loose wishes stand with the player's own lists.
        var homes = fromDecorate.Where(s => s.Project is { } project && HomeOf(project) is not null).ToList();
        var future = fromDecorate.Where(s => s.Project is { } project && HomeOf(project) is null).ToList();
        List<SourceItems> own = [.. fromDecorate.Where(s => s.Project is null), .. lists];
        List<SourceItems> all = [.. homes, .. future, .. own];

        shoppingOrder = [.. all.Select(s => s.Source)];
        return new(homes, future, own, TickedSources().Select(t => all.FirstOrDefault(s => s.Source == t)).OfType<SourceItems>().ToList());
    }

    private void DrawShopping()
    {
        var (homes, future, own, ticked) = PickShoppingSources();
#if DEV_BUILD || QA_BUILD
        var mainStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        DrawBeside(
            "shopping",
            () => DrawShoppingSources(homes, future, own),
            "Tick several to shop in one trip.",
            () =>
            {
                if (ticked.Count > 0)
                {
                    DrawShoppingPage(ticked);
                }
                else
                {
                    DrawShoppingEmpty();
                }
            });
#if DEV_BUILD || QA_BUILD
        // Includes the planner call; "shopping plan (planner)" gives that part alone.
        PerfNote("shopping page (To buy / Plan / Past runs)", mainStarted);
#endif
        DrawDeleteModal();
    }

    /// <summary>The page for what is ticked: its name with the three views on one line, then the open one.</summary>
    private void DrawShoppingPage(List<SourceItems> sources)
    {
        var data = plugin.Store.Data;
        var first = sources[0];
        shoppingPreparedFrame = ImGui.GetFrameCount();
        var (view, name) = PrepareShoppingPreview(first.Project, first.Items, FurnishingInventory.Totals(data.Furnishings));
        plugin.Planner.Viewed(view, name);
        CountBuyRows(sources, view);
        if (!GoesOn("shopping"))
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var small = SmallPage;
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var runs = data.ShoppingHistory.Count;
        var config = plugin.Configuration;
        var shown = Math.Clamp(config.ShoppingListView, 0, ShoppingViews.Length - 1);
        var labels = small ? ShoppingViewsShort : ShoppingViews;
        string?[] counts = [buyMissing.Buy > 0 ? Figure(buyMissing.Buy) : null, null, runs > 0 && !small ? runs.ToString(CultureInfo.InvariantCulture) : null];
        float gap = small ? 14 : 20;
        var tabs = Widgets.TabsWidth(labels, gap, counts);

        // Past runs are everyone's, so that view has no list's name.
        var room = ((width - tabs) / scale) - (small ? 14 : 24);
        var all = shown == 2;
        List<string> names = all ? ["Every list"] : [.. sources.Select(s => s.Name)];
        var tall = DrawOpenName(NamesOf(names), all ? room : room - 34, names.Count > 1 ? string.Join('\n', names) : null);
        if (!all)
        {
            DrawShoppingMenu(sources, view, tall);
        }

        // Why there's less to buy here than Homes says is missing.
        var explained = all ? 0 : DrawAcquireLine(sources, at, small ? width : width - tabs - (20 * scale), small, tall);

        ImGui.SetCursorScreenPos(at + new Vector2(width - tabs, (small ? -3 : -1) * scale));
        if (Widgets.UnderlineTabs("list-views", labels, ref shown, counts, between: gap))
        {
            ShowShoppingView(shown);
        }

        var plain = Theme.Display == DisplayOption.Immersive;
        ImGui.SetCursorScreenPos(at + new Vector2(0, ((small ? 25.25f + 9 : tall + (plain ? 11 : 8)) + explained) * scale));
        switch (shown)
        {
            case 1:
                DrawShoppingPlan(sources, view, name);
                break;
            case 2:
                DrawPastRuns(data.ShoppingHistory);
                break;
            default:
                DrawToBuy(sources, view);
                break;
        }
    }

    // Whether the page is a small window's: its rows have two lines, and the total stands in a bar of its own.
    private bool SmallPage => !listBeside && ImGui.GetWindowWidth() < 700 * ImGuiHelpers.GlobalScale;

    // "Alderwood S", "Alderwood S and Raid night", "Alderwood S, Raid night and 2 more". With less room, several are
    // "Alderwood S and 3 more", then "4 lists".
    private static string[] NamesOf(List<string> lists) => lists.Count < 2 ? [.. lists] :
    [
        lists.Count switch
        {
            2 => $"{lists[0]} and {lists[1]}",
            3 => $"{lists[0]}, {lists[1]} and {lists[2]}",
            _ => $"{lists[0]}, {lists[1]} and {lists.Count - 2} more",
        },
        $"{lists[0]} and {lists.Count - 1} more",
        $"{lists.Count} lists",
    ];

    /// <summary>The small button after the name: what can be done with the open list, or with everything on the trip.</summary>
    private void DrawShoppingMenu(List<SourceItems> sources, ShoppingPlanner.View view, float tall)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetCursorScreenPos(ImGui.GetCursorScreenPos() + new Vector2(0, ((tall * scale) - ImGui.GetFrameHeight()) / 2));
        var more = Widgets.IconButton("##shopping-more", FontAwesomeIcon.EllipsisH);
        LightAct("shopping-more");
#if TEST_COMMANDS
        Qa.TestHook.Press("shopping.more", ref more);
#endif
        if (more)
        {
            ImGui.OpenPopup("##shopping-more-menu");
        }

        using var popup = Widgets.Popup("##shopping-more-menu");
        if (!popup)
        {
            return;
        }

        var list = sources is [{ Project: { IsShoppingList: true } only }] ? only : null;
        foreach (var source in sources.Where(s => s.Source.FromDecorate))
        {
            if (ImGui.Selectable(sources.Count == 1 ? "Open in Homes" : $"Open {source.Name} in Homes"))
            {
                OpenFurnishings(source.Project?.Id);
            }
        }

        var plans = list is not null && DrawPlanItem(list);
        if (list is not null && !plans)
        {
            DrawRenameItem(list);
        }

        DrawExportItems(sources[0].Project, view.Run);
        if (list is not null && !plans)
        {
            DrawDeleteItem(list);
        }
    }

    /// <summary>The page with nothing to show yet (estatekeeper/restructure/B-empty-states.png, B3).</summary>
    private void DrawShoppingEmpty()
    {
        ImGuiHelpers.ScaledDummy(40f);
        using (plugin.Fonts.Heading.Push())
        {
            Widgets.CentredText(Theme.Pale, "Plan a shopping trip");
        }

        ImGuiHelpers.ScaledDummy(4f);
        Widgets.CentredText(Theme.Muted, "Make a list of anything from the market board, a merchant or an exchange, or start a project in Homes. EstateKeeper compares prices across worlds and plans the route.");
        ImGuiHelpers.ScaledDummy(10f);
        var field = Math.Min(ImGui.GetContentRegionAvail().X, 380 * ImGuiHelpers.GlobalScale);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ((ImGui.GetContentRegionAvail().X - field) / 2));
        using (var middle = ImRaii.Child("##quick-buy", new Vector2(field, quickBuy.Trim().Length < 2 ? 42 * ImGuiHelpers.GlobalScale : ImGui.GetContentRegionAvail().Y), false))
        {
            using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            if (middle)
            {
                if (DrawQuickBuy(field))
                {
                    return;
                }
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        const string go = "Go to Homes";
        var gap = 18 * ImGuiHelpers.GlobalScale;
        var width = ListLinksWidth + gap + Widgets.LinkWidth(go);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (ImGui.GetContentRegionAvail().X - width) / 2));
        DrawListLinks();
        ImGui.SameLine(0, gap);
        if (Widgets.LinkText(go))
        {
            OpenPage(Core.Dashboard.MainTab.Estates);
        }

        DrawFootView();
    }

    // "467k", "1.24M": the mock-up's short gil figures.
    private static string ShortGil(long gil) => gil >= 999_500 ? Gil.Short(Math.Max(gil, 1_000_000))
        : gil >= 10_000 ? $"{Math.Round(gil / 1000d).ToString(CultureInfo.InvariantCulture)}k"
        : gil.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>Why a line has no price, in a few words, with more for when they're pointed at.</summary>
    private (string Text, string? More) NoPriceReason(WishlistItem item)
    {
        var line = plugin.Plans.Line(item);
        if (plugin.Furniture.IsMarketable(item.ItemId))
        {
            // Listed in the region but not where the list shops: say so, rather than "No listings yet" (DalamudQA
            // recheck of PR 30: the row priced Seraph while the Aether planner had nothing).
            var list = DecorProjectOf(item);
            var (worlds, label) = plugin.Planner.ShopIn(list);
            var market = plugin.Prices.LastRegion is { Length: > 0 } region ? plugin.Prices.Book.Market(item.ItemId, region) : null;
            if (market is not null && !market.Listings.Any(l => item.Quality.Accepts(l.Hq) && worlds?.Contains(l.World) != false) && plugin.Planner.Unread(list, market))
            {
                return plugin.Prices.IsFetching ? ("Fetching prices", null) : ("Couldn't fetch prices", plugin.Prices.Failure);
            }

            if (worlds is not null && label.Length > 0 && market is not null
                && market.Listings.Any(l => item.Quality.Accepts(l.Hq)) && !market.Listings.Any(l => item.Quality.Accepts(l.Hq) && worlds.Contains(l.World))
                && line.Unresolved is { Reason: not UnresolvedReason.Excluded })
            {
                return ($"None listed in {label}", "Shop in more places under Plan to buy it elsewhere.");
            }

            // Listed where the list shops, but longer ago than it goes by: that isn't "No listings yet" either.
            if (market is not null && line.Unresolved is { Reason: UnresolvedReason.Unpriced }
                && PriceAge.OnlyOld(market, plugin.Planner.RulesFor(list), DateTimeOffset.UtcNow, l => item.Quality.Accepts(l.Hq) && worlds?.Contains(l.World) != false) is { } old)
            {
                return ("Only old prices", $"Last seen at {Figure(MarketRun.WithTax(old.Unit))}{Lettering.Coin} on {old.World}, {PriceAge.Ago(old.Uploaded, DateTimeOffset.UtcNow)}. Prices this old are often gone. To use older ones, raise \"Ignore market prices older than\" under Plan, More.");
            }

            // Bait and materials are often listed only in big stacks; the run doesn't buy pieces beyond the extra
            // pieces allowed (Renomaly's Red Maggots, 2026-12-18).
            return line.Unresolved?.Reason switch
            {
                UnresolvedReason.OnlyLargerStacks => ("Only in bigger stacks", "Every stack for sale is bigger than you need. Allow extra pieces under Plan, More, to buy one."),
                UnresolvedReason.NotEnoughListings => ("Not enough for sale", null),
                UnresolvedReason.Excluded => ("Left out of this project", null),
                _ => (plugin.Prices.NoListings(item.ItemId), market is null ? plugin.Prices.Failure : null),
            };
        }

        if (plugin.Sources.CurrencyOffers(item.ItemId).Count > 0)
        {
            return item.Quality == ItemQuality.HqOnly ? ("Exchanges sell normal quality", null)
                : plugin.Sources.ExchangeLockedBy(item.ItemId) is { } locked ? (locked.Short, $"An exchange has it, but only {locked.When}.{(locked.Hint is { } hint ? " " + hint : string.Empty)}")
                : ("Get it by hand", "EstateKeeper found no exchange that trades it to this character now.");
        }

        return plugin.Sources.GilPrice(item.ItemId) is not null && item.Quality == ItemQuality.HqOnly
            ? ("Merchants sell normal quality", null)
            : plugin.Sources.MerchantLockedBy(item.ItemId) is { } needed ? (needed.Short, $"A merchant sells it, but only {needed.When}.")
            : ("Nobody sells it", "No market board, merchant or exchange that EstateKeeper knows does. You get it yourself.");
    }

    /// <summary>The cheapest exchange a merchant on a map runs for the item, or null.</summary>
    private ItemSources.CurrencyOffer? ExchangeOffer(WishlistItem item) =>
        item.ItemId == 0 ? null : plugin.Sources.ReachableCurrencyOffers(item.ItemId).FirstOrDefault();

    /// <summary>The pieces the plan pays for with a currency, and the exchange, or null when it pays gil.</summary>
    private (ItemSources.CurrencyOffer Offer, int Pieces, long Cost)? ExchangePart(WishlistItem item)
    {
        var pieces = plugin.Plans.Line(item).Lines.Where(l => l.Kind == SourceKind.SpecialCurrency).Sum(l => l.Quantity);
        return pieces > 0 && ExchangeOffer(item) is { } offer ? (offer, pieces, offer.Each * pieces) : null;
    }

    /// <summary>Whether the player picked the currency under Pay with for this line (a forced source on the list).</summary>
    private static bool PaysWithCurrency(DecorProject list, WishlistItem item) =>
        list.Overrides.Any(o => o.ItemId == item.ItemId && o.ForceSource == SourceKind.SpecialCurrency);

    /// <summary>Pay with: the cheapest gil source (null), or the item's exchange currency.</summary>
    private void SetPayWith(DecorProject list, WishlistItem item, bool currency)
    {
        var choice = list.Overrides.FirstOrDefault(o => o.ItemId == item.ItemId);
        if (currency)
        {
            if (choice is null)
            {
                list.Overrides.Add(choice = new ItemOverride { ItemId = item.ItemId });
            }

            choice.ForceSource = SourceKind.SpecialCurrency;
        }
        else if (choice is not null)
        {
            choice.ForceSource = null;
            if (!choice.Exclude && !choice.Manual && choice.ForceWorld is null)
            {
                list.Overrides.Remove(choice);
            }
        }

        plugin.Store.Save();
        plugin.Plans.Invalidate();
        plugin.Planner.Invalidate();
    }

    // One word, such as "scrips": short enough for the Cost to finish column.
    private static string TinyCurrency(ItemSources.CurrencyOffer offer) => ExchangeCurrencies.Tiny(offer.Currency);

    /// <summary>What the list's exchanges cost in each currency, with what the player holds.</summary>
    private List<(ItemSources.CurrencyOffer Offer, long Cost, long? Held)> CurrencyTotals(IEnumerable<WishlistItem> items) =>
        [.. items.Select(ExchangePart).OfType<(ItemSources.CurrencyOffer Offer, int Pieces, long Cost)>()
            .GroupBy(p => p.Offer.Currency)
            .Select(g => (g.First().Offer, g.Sum(p => p.Cost), ShoppingWindow.CurrencyHeld(g.Key)))];
}
