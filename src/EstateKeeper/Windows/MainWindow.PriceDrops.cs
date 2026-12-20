using System.Globalization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// Wishlist price drop alerts in the lists (Renomaly approved estatekeeper/price-drop-alerts-concept.png, 2026-12-18):
/// the green "N% cheaper" tag, the "Cheaper now" line with Use it, the per-item "Alert me at or below" target, and
/// opening an item or the cheaper items from an alert.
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
            OpenShoppingList(list.Id, planner: false);
            if (plugin.Configuration.ShoppingListView != 0)
            {
                plugin.Configuration.ShoppingListView = 0;
                plugin.SaveConfiguration();
            }

            shoppingFilter = 0;
            shoppingCheaper = false;
            shoppingOpenRow = lineId;
            return;
        }

        OpenFurnishings(item.ProjectId);
        checklistFilter = 0;
        checklistRetrieval = false;
        checklistCheaper = false;
        decorItemSearch = string.Empty;
        checklistOpen.Add(lineId);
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
            OpenShoppingList(list.Id, planner: false);
            if (plugin.Configuration.ShoppingListView != 0)
            {
                plugin.Configuration.ShoppingListView = 0;
                plugin.SaveConfiguration();
            }

            shoppingFilter = 0;
            shoppingCheaper = true;
            return;
        }

        OpenFurnishings(first.ProjectId);
        checklistFilter = 0;
        checklistRetrieval = false;
        checklistCheaper = true;
        decorItemSearch = string.Empty;
    }

    private void OpenFurnishings(Guid? project)
    {
        OpenDecorate(project ?? UnsortedProject);
        if (plugin.Configuration.DecorProjectView != 0)
        {
            plugin.Configuration.DecorProjectView = 0;
            plugin.SaveConfiguration();
        }
    }

    /// <summary>
    /// Gets whether an item shows the green tag: a drop is saved and it still needs pieces. A shopping list's drop must
    /// be on a world its "Shop in" choice visits.
    /// </summary>
    private bool IsCheaperNow(WishlistItem item) =>
        item.PriceDrop is { Price: > 0 } drop
        && plugin.Plans.Left(item) > 0
        && (drop.World is null || plugin.ShoppingListOf(item) is not { } list || plugin.Planner.ShopIn(list).Worlds is not { } worlds || worlds.Contains(drop.World));

    /// <summary>The tag's text: "22% cheaper", or "at your price" when only the target says so.</summary>
    private static string CheaperTag(WishlistItem item, bool shortText = false) =>
        item.PriceDrop is { PercentOff: > 0 and var off } ? (shortText ? $"{off}% off" : $"{off}% cheaper") : (shortText ? "your price" : "at your price");

    /// <summary>The room the pill takes after a status, gap included, or 0 when it doesn't show.</summary>
    private float CheaperTagWidth(WishlistItem item, bool shortText) =>
        IsCheaperNow(item) && item.PriceDrop is not null
            ? ImGui.CalcTextSize(CheaperTag(item, shortText)).X + ((18 + 6) * ImGuiHelpers.GlobalScale)
            : 0;

    /// <summary>The green "22% cheaper" pill after a status, with a hover that says where.</summary>
    /// <param name="item">The furnishing.</param>
    /// <param name="shortText">Whether to use the short "N% off" text.</param>
    /// <param name="aloneStatus">The row's status when the pill shows alone (no status text before it), for its hover.</param>
    private void DrawCheaperTag(WishlistItem item, bool shortText = false, string? aloneStatus = null)
    {
        if (!IsCheaperNow(item) || item.PriceDrop is not { } drop)
        {
            return;
        }

        if (aloneStatus is null)
        {
            ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
        }

        // The status beside it sits on a frame-padded line; the pill's own padding is smaller, so it moves down by the
        // difference to centre on the status text, halfway between the row's lines (Renomaly, 2026-12-19).
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, ImGui.GetStyle().FramePadding.Y - (3 * ImGuiHelpers.GlobalScale)));
        Widgets.Pill(CheaperTag(item, shortText), Theme.Good);
        if (ImGui.IsItemHovered())
        {
            var where = drop.World is { } w ? $" on {w}" : string.Empty;
            var was = drop.Reference > 0 ? $", against {MarketRun.WithTax(drop.Reference).ToString("N0", CultureInfo.InvariantCulture)} in your list" : string.Empty;
            Widgets.Tooltip($"{(aloneStatus is null ? string.Empty : aloneStatus + "\n")}{MarketRun.WithTax(drop.Price).ToString("N0", CultureInfo.InvariantCulture)} gil each with tax{where}{was}. Seen {AlertToasts.Ago(DateTimeOffset.UtcNow - drop.SeenAt)}. Click the row to use this price.");
        }
    }

    /// <summary>"Cheaper now · Cactuar 14,350" with a Use it button, under the market line in an item's details.</summary>
    private void DrawCheaperNowLine(WishlistItem item)
    {
        if (!IsCheaperNow(item) || item.PriceDrop is not { } drop)
        {
            return;
        }

        var price = MarketRun.WithTax(drop.Price).ToString("N0", CultureInfo.InvariantCulture);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Good, drop.World is { } w ? $"Cheaper now · {w} {price}" : $"Cheaper now · {price}");
        ImGui.SameLine();
        if (ImGui.SmallButton($"Use it##use-drop-{item.Id}"))
        {
            plugin.PriceDrops.UsePrices([item.Id]);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Writes this price into your list, so the total and the Shopping Planner use it.");
        }
    }

    /// <summary>"Alert me at or below [ ] gil": the item's own target for price drop alerts; empty uses the percentage.</summary>
    private void DrawPriceAlertTarget(WishlistItem item, float width)
    {
        if (item.ItemId == 0 || !plugin.Furniture.IsMarketable(item.ItemId))
        {
            return;
        }

        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        ImGuiHelpers.ScaledDummy(2f);
        Widgets.Eyebrow("Price alert");
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(config.PriceDropAlerts ? Theme.Text : Theme.Faint, "Alert me at or below");
        ImGui.SameLine();
        var value = (int)Math.Clamp(item.PriceAlertTarget ?? 0, 0, MaxPriceAlertTarget);
        ImGui.SetNextItemWidth(Math.Min(110 * scale, Math.Max(60 * scale, width * 0.4f)));
        if (Widgets.NumberBox($"##price-alert-{item.Id}", ref value, 0, MaxPriceAlertTarget, $"{config.PriceDropPercent}% rule"))
        {
            item.PriceAlertTarget = value > 0 ? value : null;
            plugin.Store.Save();
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("A price for one, with tax. Leave it empty to use your percentage rule only.");
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "gil");
        var note = !config.PriceDropAlerts
            ? "Price drop alerts are off in Settings › Notifications › Property Management."
            : item.PriceAlertTarget is null
                ? $"Empty: alerts at {config.PriceDropPercent}% below the price in your list. Set a price for items you'd only buy on a real bargain."
                : $"Alerts at this price or lower, and at {config.PriceDropPercent}% below the price in your list. Clear it to go back to the {config.PriceDropPercent}% rule only.";
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        ImGui.TextColored(Theme.Faint, note);
        ImGui.PopTextWrapPos();
    }
}
