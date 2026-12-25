using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// Buying one item without making a list first (Renomaly, 2026-12-24: "Add all 6 of these shortcuts"): a search over
/// everything a trip can buy, above the lists. What's picked goes on a list of its own, made the first time.
/// </summary>
internal sealed partial class MainWindow
{
    private const string QuickList = "Shopping list";

    private string quickBuy = string.Empty;

    /// <summary>The search. While something is typed, what it finds takes the place of what usually stands under it.</summary>
    /// <param name="width">How wide it is, in pixels.</param>
    /// <returns>Whether what it found was drawn.</returns>
    private bool DrawQuickBuy(float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var left = ImGui.GetCursorPosX();
        var entered = DrawFindField("quick-buy", "Buy any item", ref quickBuy, width);
        ImGui.SetCursorPosX(left);
        ImGui.Dummy(new Vector2(0, 9 * scale));
        if (quickBuy.Trim().Length < 2)
        {
            return false;
        }

        var found = plugin.Market.Search(quickBuy, 8);
        if (entered && found.Count > 0)
        {
            BuyOne(found[0]);
            return true;
        }

        // The price stands under the name when a row has two lines, so the name has the first one to itself.
        var two = Theme.Display == DisplayOption.Immersive;
        browsePrices.Want([.. found.Select(i => i.ItemId)]);
        foreach (var item in found)
        {
            var (price, from) = OfferOf(item);
            var about = string.Join(", ", new[] { item.Category, from }.Where(w => w is { Length: > 0 }));
            var costs = price is { } gil ? Figure(gil) + Lettering.Coin : string.Empty;
            var row = new SideRow($"found-{item.ItemId}", item.Name, about, item.Category, two ? string.Empty : costs, two ? costs : null, false);
            if (DrawSideRow(row, (at, side) => Widgets.PiecePicture(item.Icon, at, side)).Opened)
            {
                BuyOne(item);
            }
        }

        ImGui.Dummy(new Vector2(0, 6 * scale));
        DrawSideNote(found.Count == 0 ? "Nothing for sale has that name." : $"Your pick goes on a list called {QuickList}.");
        return true;
    }

    // What one costs at the cheapest place, as far as that's known, and who sells it when that isn't the market board.
    private (long? Gil, string? From) OfferOf(MarketCatalog.MarketItem item)
    {
        var board = item.Marketable ? browsePrices.Of(item.ItemId).ToBuy : null;
        if (plugin.Sources.GilPrice(item.ItemId) is { } merchant && !(board < merchant))
        {
            return (merchant, "from a merchant");
        }

        return (board, board is null && plugin.Sources.ReachableCurrencyOffers(item.ItemId).FirstOrDefault() is { } trade ? $"{Figure(trade.Each)} {trade.Short}" : null);
    }

    /// <summary>Puts an item on the list for single items and opens it there.</summary>
    private void BuyOne(MarketCatalog.MarketItem item)
    {
        var data = plugin.Store.Data;
        var list = data.DecorProjects.Find(p => p.IsShoppingList && p.Name == QuickList) ?? NewShoppingList(QuickList);
        SelectShoppingAlone(ShoppingSource.Of(list));
        ShowShoppingView(0);
        var line = data.Wishlist.FirstOrDefault(w => w.ProjectId == list.Id && w.ItemId == item.ItemId) ?? AddLine(list, item, 1, ItemQuality.Any);
        BuyAmounts.AtLeastOne(line, MostOf(item.ItemId), () =>
        {
            plugin.Plans.Invalidate();
            return plugin.Plans.LineAlone(line).Availability.Missing;
        });
        if (LeftOutOf(list, item.ItemId))
        {
            LeaveOut([(list, item.ItemId)], false);
        }

        SaveListChange();
        OpenBuyRow(line.Id);
        quickBuy = string.Empty;
        sidePicked = true;
    }
}
