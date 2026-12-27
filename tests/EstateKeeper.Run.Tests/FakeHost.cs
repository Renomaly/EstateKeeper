using System.Numerics;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Storage;
using EstateKeeper.Shopping;

namespace EstateKeeper.Run.Tests;

/// <summary>The plugin's services for the run, in memory.</summary>
internal sealed class FakeHost : IShoppingHost
{
    public EstateData Data { get; init; } = new();

    public Configuration Configuration { get; } = new() { ShoppingUseRetainers = false };

    public int Saves { get; private set; }

    public bool Save()
    {
        Saves++;
        return true;
    }

    public ShoppingPreferences PreferencesFor(DecorProject? project) => new();

    public void InvalidatePlan()
    {
    }

    public List<string> Congested { get; } = [];

    public void NoteCongested(string world) => Congested.Add(world);

    /// <summary>Gets each board the run read: item, world and what it listed.</summary>
    public List<(uint ItemId, string World, IReadOnlyList<Core.Money.MarketListing> Listings)> Boards { get; } = [];

    public void NoteBoard(uint itemId, string world, IReadOnlyList<Core.Money.MarketListing> listings) => Boards.Add((itemId, world, listings));

    public void WantLivePrices(IEnumerable<uint> itemIds)
    {
    }

    public string DataCenterOf(string world) => "Primal";

    public string ItemName(uint itemId) => $"Item {itemId}";

    /// <summary>Gets where each merchant stands, by NPC, when a test sets it.</summary>
    public Dictionary<uint, List<Vector3>> Spots { get; } = [];

    /// <summary>Gets the housing district's shards.</summary>
    public List<HousingShardSpot> Shards { get; } = [];

    public Vector3? NearestSpot(ItemSources.Vendor vendor, Vector3 from) =>
        Spots.GetValueOrDefault(vendor.NpcId) is { Count: > 0 } spots ? spots.MinBy(s => Vector3.Distance(s, from)) : null;

    public IReadOnlyList<Vector3> MerchantSpots(ItemSources.Vendor vendor) => Spots.GetValueOrDefault(vendor.NpcId) ?? [];

    public IReadOnlyList<HousingShardSpot> HousingShards(uint territory) => Shards;

    /// <summary>Gets the menu lines the game's data names for each shop, as a scenario's merchants set them.</summary>
    public Dictionary<uint, List<string>> Labels { get; } = [];

    /// <summary>Gets each shop's lines as the game's data lists them.</summary>
    public Dictionary<uint, List<(uint ItemId, string Name)>> Lines { get; } = [];

    public IReadOnlyCollection<string> MenuLabels(uint shopId) => Labels.GetValueOrDefault(shopId) ?? [];

    public IReadOnlyList<(uint ItemId, string Name)> ShopLines(uint shopId) => Lines.GetValueOrDefault(shopId) ?? [];

    public void ShowShoppingWindow()
    {
    }
}
