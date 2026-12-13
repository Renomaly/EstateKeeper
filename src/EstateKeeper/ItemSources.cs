using EstateKeeper.Core.Decorating;
using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>
/// Where a furnishing comes from, read once from the game's data (Renomaly's approved Decorate concept, 2026-12-13):
/// its crafting recipe, the gil shops that sell it and special shops that trade it for scrips or tokens.
/// Everything else (events, achievements, quests, dungeons) shows as "other source".
/// </summary>
internal sealed class ItemSources
{
    private static readonly string[] Jobs = ["CRP", "BSM", "ARM", "GSM", "LTW", "WVR", "ALC", "CUL"];

    private readonly Dictionary<uint, CraftRecipe> recipes = [];
    private readonly Dictionary<uint, long> gilShops = [];
    private readonly Dictionary<uint, string> specialShops = [];

    public ItemSources(HashSet<uint> furnishings)
    {
        foreach (var recipe in Plugin.DataManager.GetExcelSheet<Recipe>())
        {
            var result = recipe.ItemResult.RowId;
            if (result == 0 || recipes.ContainsKey(result))
            {
                continue;
            }

            var ingredients = new List<(uint, int)>();
            for (var i = 0; i < recipe.Ingredient.Count && i < recipe.AmountIngredient.Count; i++)
            {
                var id = recipe.Ingredient[i].RowId;
                var amount = recipe.AmountIngredient[i];
                if (id != 0 && amount > 0)
                {
                    ingredients.Add((id, amount));
                }
            }

            if (ingredients.Count == 0)
            {
                continue;
            }

            var job = recipe.CraftType.RowId < Jobs.Length ? Jobs[recipe.CraftType.RowId] : "Crafter";
            var level = recipe.RecipeLevelTable.IsValid ? recipe.RecipeLevelTable.Value.ClassJobLevel : 0;
            recipes[result] = new CraftRecipe(recipe.RowId, result, Math.Max(1, (int)recipe.AmountResult), job, level, ingredients);
        }

        var items = Plugin.DataManager.GetExcelSheet<Item>();
        foreach (var shop in Plugin.DataManager.GetSubrowExcelSheet<GilShopItem>())
        {
            foreach (var entry in shop)
            {
                var id = entry.Item.RowId;
                if (furnishings.Contains(id) && !gilShops.ContainsKey(id) && items.GetRowOrDefault(id) is { } item && item.PriceMid > 0)
                {
                    gilShops[id] = item.PriceMid;
                }
            }
        }

        foreach (var shop in Plugin.DataManager.GetExcelSheet<SpecialShop>())
        {
            foreach (var entry in shop.Item)
            {
                foreach (var receive in entry.ReceiveItems)
                {
                    var id = receive.Item.RowId;
                    if (!furnishings.Contains(id) || specialShops.ContainsKey(id))
                    {
                        continue;
                    }

                    var cost = entry.ItemCosts.FirstOrDefault(c => c.ItemCost.RowId != 0 && c.CurrencyCost > 0);
                    var currency = cost.ItemCost.RowId >= 100 && items.GetRowOrDefault(cost.ItemCost.RowId) is { } c ? c.Name.ToString() : string.Empty;
                    specialShops[id] = currency.Length > 0 && cost.CurrencyCost > 0 ? $"{cost.CurrencyCost:N0} {currency}" : "special currency";
                }
            }
        }
    }

    /// <summary>Gets an item's recipe, or null when it isn't crafted.</summary>
    public CraftRecipe? Recipe(uint itemId) => recipes.GetValueOrDefault(itemId);

    /// <summary>Gets the price at gil shops, or null when no gil shop sells it.</summary>
    public long? GilPrice(uint itemId) => gilShops.TryGetValue(itemId, out var price) ? price : null;

    /// <summary>Gets what a special shop wants for it, such as "30 White Crafters' Scrip", or null.</summary>
    public string? SpecialCost(uint itemId) => specialShops.GetValueOrDefault(itemId);

    /// <summary>Gets any item's name.</summary>
    public static string Name(uint itemId) =>
        Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId) is { } item ? item.Name.ToString() : $"Item {itemId}";

    /// <summary>Gets any item's icon.</summary>
    public static uint Icon(uint itemId) =>
        Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId) is { } item ? (uint)item.Icon : 0u;
}
