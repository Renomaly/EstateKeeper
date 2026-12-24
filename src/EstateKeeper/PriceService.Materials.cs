using System.Net.Http;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper;

/// <summary>
/// What the materials of furnishings cost, for estimates of crafting them. They're looked up after the furnishings' own
/// prices, only when the player asks for those, and with the same summary: up to 100 materials a request.
/// </summary>
internal sealed partial class PriceService
{
    // What one of each furnishing costs to craft, until the materials' prices change.
    private readonly Dictionary<uint, long?> craftPrices = [];

    /// <summary>Gets what the materials to craft one piece cost, or null when it has no recipe or a material no price.</summary>
    public long? CraftPrice(uint itemId)
    {
        if (!craftPrices.TryGetValue(itemId, out var price))
        {
            var saved = plugin.Store.Data.MaterialPrices ?? [];
            craftPrices[itemId] = price = CraftingMaterials.CostOfOne(itemId, plugin.Sources.Recipe, id =>
            {
                var market = saved.Find(m => m.ItemId == id)?.Price;
                return plugin.Sources.GilPrice(id) is { } merchant && !(market < merchant) ? merchant : market;
            });
        }

        return price;
    }

    private List<uint> MaterialsToPrice() => [.. plugin.MaterialIds.Where(plugin.Furniture.IsMarketable)];

    private async Task RefreshMaterials(string scope, List<uint> materials)
    {
        if (materials.Count == 0)
        {
            return;
        }

        var (prices, _) = await FetchSummaries(scope, materials).ConfigureAwait(false);
        await Plugin.Framework.RunOnFrameworkThread(() =>
        {
            var now = DateTimeOffset.UtcNow;
            var wanted = plugin.MaterialIds;
            var kept = (plugin.Store.Data.MaterialPrices ?? []).Where(m => wanted.Contains(m.ItemId) && !prices.ContainsKey(m.ItemId));
            var found = prices.Values
                .Select(p => (p.ItemId, Cheapest: p.MinWorld ?? p.MinDataCentre ?? p.MinRegion))
                .Where(p => p.Cheapest is not null)
                .Select(p => new MaterialPrice { ItemId = p.ItemId, Price = MarketRun.WithTax(p.Cheapest!.Price), At = now });
            plugin.Store.Data.MaterialPrices = [.. kept, .. found];
            craftPrices.Clear();
            plugin.Planner.Invalidate();
            plugin.Store.Save();
        }).ConfigureAwait(false);
    }
}
