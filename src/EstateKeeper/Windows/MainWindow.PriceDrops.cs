using Dalamud.Bindings.ImGui;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// Price alerts in the lists: when an item shows as cheaper and what that says, the box for its own alert price, and
/// opening an item or the cheaper ones from an alert.
/// </summary>
internal sealed partial class MainWindow
{
    private const int MaxPriceAlertTarget = 999_999_999;

    /// <summary>Opens an item in its project or shopping list, with its details open.</summary>
    internal void ShowWishItem(Guid lineId)
    {
        if (plugin.Store.Data.Wishlist.FirstOrDefault(w => w.Id == lineId) is not { } item)
        {
            return;
        }

        if (plugin.ShoppingListOf(item) is { } list)
        {
            OpenShoppingSource(ShoppingSource.Of(list), 0);
            OpenBuyRow(lineId);
            return;
        }

        OpenFurnishings(item.ProjectId);
        OpenFurnishingRow(lineId);
    }

    /// <summary>"Show them": the first item's list, filtered to items that are cheaper now.</summary>
    internal void ShowPriceDrops(IReadOnlyList<Guid> lineIds)
    {
        var first = lineIds.Select(id => plugin.Store.Data.Wishlist.FirstOrDefault(w => w.Id == id)).FirstOrDefault(w => w is not null);
        if (first is null)
        {
            return;
        }

        if (plugin.ShoppingListOf(first) is { } list)
        {
            OpenShoppingSource(ShoppingSource.Of(list), 0);
            ShowBuyFilter(BuyFilter.Cheaper);
            return;
        }

        OpenFurnishings(first.ProjectId);
        LeaveRow();
        ShowFurnishings(new FurnishingFilter(Cheaper: true));
    }

    /// <summary>Opens what a project still has to get, or what's left of the furnishings that aren't in one.</summary>
    private void OpenFurnishings(Guid? project)
    {
        openSteps[project ?? UnsortedProject] = ProjectStep.Acquire;
        OpenProjectPage(project ?? UnsortedProject);
    }

    /// <summary>
    /// Gets whether an item shows the green tag: a drop is saved and it still needs pieces. A shopping list's drop must
    /// be on a world its "Shop in" choice visits.
    /// </summary>
    private bool IsCheaperNow(WishlistItem item) =>
        item.PriceDrop is { Price: > 0 } drop
        && plugin.Plans.Left(item) > 0
        && (drop.World is null || plugin.ShoppingListOf(item) is not { } list || plugin.Planner.ShopIn(list).Worlds is not { } worlds || worlds.Contains(drop.World));

    /// <summary>Gets what a cheaper item is called: "22% cheaper", or "at your price" when only its own alert price says so.</summary>
    private static string CheaperTag(WishlistItem item) =>
        item.PriceDrop is { PercentOff: > 0 and var off } ? $"{off}% cheaper" : "at your price";

    /// <summary>Gets where it's cheaper, for what it costs and when that was seen.</summary>
    private static string CheaperTip(WishlistItem item) => item.PriceDrop is { } drop
        ? $"{Figure(MarketRun.WithTax(drop.Price))} gil each{(drop.World is { } world ? $" on {world}" : string.Empty)}, with the market's 5% tax. Seen {Ago(DateTimeOffset.UtcNow - drop.SeenAt)}."
        : string.Empty;

    /// <summary>The same with the price in the list beside it, for Shopping, where the row can take the new one over.</summary>
    private static string AboutCheaper(WishlistItem item)
    {
        var listed = item.EstimatedPrice > 0
            ? $"\nThe price in your list is {Figure(MarketRun.WithTax(item.EstimatedPrice))} gil{(item.PriceWorld is { Length: > 0 } world ? $" on {world}" : string.Empty)}. Open the row to use the new one."
            : string.Empty;
        return CheaperTip(item) + listed;
    }

    /// <summary>The box for an item's own alert price. Pointed at, it says when it alerts.</summary>
    private void DrawPriceAlertBox(WishlistItem item, float width)
    {
        var value = (int)Math.Clamp(item.PriceAlertTarget ?? 0, 0, MaxPriceAlertTarget);
        ImGui.SetNextItemWidth(width);
        if (Widgets.NumberBox($"##price-alert-{item.Id}", ref value, 0, MaxPriceAlertTarget, $"{plugin.Configuration.PriceDropPercent}% rule"))
        {
            item.PriceAlertTarget = value > 0 ? value : null;
            plugin.Store.Save();
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip($"A price for one, with tax. {PriceAlertNote(item)}");
        }
    }

    private string PriceAlertNote(WishlistItem item)
    {
        var config = plugin.Configuration;
        return !config.PriceDropAlerts
            ? "Price drop alerts are off in Settings › Notifications › Homes."
            : item.PriceAlertTarget is null
                ? $"Empty: alerts at {config.PriceDropPercent}% below the price in your list. Set a price for items you'd only buy on a real bargain."
                : $"Alerts at this price or lower, and at {config.PriceDropPercent}% below the price in your list. Clear it to go back to the {config.PriceDropPercent}% rule only.";
    }
}
