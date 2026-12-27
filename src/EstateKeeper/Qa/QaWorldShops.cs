// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using EstateKeeper.QA;

namespace EstateKeeper.Qa;

/// <summary>The shops of a pretend world, as the simulated game that the real shopping run buys in.</summary>
internal static class QaWorldShops
{
    /// <summary>What its shopping scenario is called.</summary>
    public const string Name = "world";

    private const string Menu = "Purchase seeds and soil";

    /// <summary>Gets the scenario for a shopping run: the world's prices, and the player's bags and gil as they are now.</summary>
    /// <param name="world">The world.</param>
    /// <param name="stock">How many the shops have of each item. What the world's shops don't sell is left out.</param>
    public static ShoppingScenario Open(GardenWorld world, IReadOnlyDictionary<uint, int> stock)
    {
        var sold = stock.Where(s => world.Shops.ContainsKey(s.Key)).Select(s => (Item: s.Key, Count: s.Value, Offer: world.Shops[s.Key])).ToList();
        var merchant = new SimulatedMerchant
        {
            Name = "Housing merchant", NpcId = 1, ShopId = 2, X = -90, Y = 20.77f, Z = 6,
            Menus = [new() { Entries = [Menu, "Cancel"], Opens = Menu }],
            Items = [.. sold.Where(s => s.Offer.Merchant).Select(s => new SimulatedShopItem { ItemId = s.Item, Price = (uint)s.Offer.Each })],
        };
        return new()
        {
            Name = Name,
            Description = "the shops of the pretend world",
            Gil = (uint)Math.Min(world.Gil, uint.MaxValue),
            Owned = new(world.Bags),
            Worlds = new(StringComparer.OrdinalIgnoreCase)
            {
                ["Adamantoise"] = new() { Listings = [.. sold.Where(s => !s.Offer.Merchant).SelectMany(s => Enumerable.Range(0, s.Count).Select(_ => new SimulatedListing { ItemId = s.Item, Quantity = 1, UnitPrice = (uint)s.Offer.Each }))] },
            },
            Merchants = merchant.Items.Count > 0 ? [merchant] : [],
            Retainers = world.Retainer.Count > 0 ? [new() { Name = QaWorldHost.Retainer, Items = new(world.Retainer) }] : [],
        };
    }
}
#endif
