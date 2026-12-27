using System.Numerics;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Shopping;

/// <summary>
/// The plugin's own services that the shopping run uses while it runs: saved data, settings, the planner and item
/// sources (DalamudQA Phase 3c). <see cref="PluginShoppingHost"/> is the plugin; planning a run (ShoppingRun.Plan)
/// still uses the plugin directly.
/// </summary>
internal interface IShoppingHost
{
    /// <summary>Gets the saved data: the open run's ledger, run history and decorating lists.</summary>
    EstateData Data { get; }

    /// <summary>Gets the player's settings.</summary>
    Configuration Configuration { get; }

    /// <summary>Saves <see cref="Data"/>; false when saving failed.</summary>
    bool Save();

    /// <summary>Gets the shopping preferences for a list (null for the unsorted wishlist).</summary>
    ShoppingPreferences PreferencesFor(DecorProject? project);

    /// <summary>Tells the planner its plan is out of date.</summary>
    void InvalidatePlan();

    /// <summary>Tells the planner a world is turning visitors away.</summary>
    void NoteCongested(string world);

    /// <summary>
    /// Tells the price book what a world's market board listed for an item, so later plans use it instead of older
    /// Universalis data and don't send a run back to a world it found too dear.
    /// </summary>
    void NoteBoard(uint itemId, string world, IReadOnlyList<Core.Money.MarketListing> listings);

    /// <summary>Asks the live price feed to watch these items.</summary>
    void WantLivePrices(IEnumerable<uint> itemIds);

    /// <summary>Gets a world's data centre.</summary>
    string DataCenterOf(string world);

    /// <summary>Gets an item's name.</summary>
    string ItemName(uint itemId);

    /// <summary>Gets the spot nearest to a point where a merchant stands.</summary>
    Vector3? NearestSpot(ItemSources.Vendor vendor, Vector3 from);

    /// <summary>Gets every spot where a merchant stands in their territory (a housing district has two of each).</summary>
    IReadOnlyList<Vector3> MerchantSpots(ItemSources.Vendor vendor);

    /// <summary>Gets a housing district's aethernet shards, or none for any other territory.</summary>
    IReadOnlyList<HousingShardSpot> HousingShards(uint territory);

    /// <summary>Gets the menu lines that open a merchant's shop.</summary>
    IReadOnlyCollection<string> MenuLabels(uint shopId);

    /// <summary>Gets the lines of a merchant's shop.</summary>
    IReadOnlyList<(uint ItemId, string Name)> ShopLines(uint shopId);

    /// <summary>Opens the shopping run window.</summary>
    void ShowShoppingWindow();
}

/// <summary>The plugin, for the shopping run.</summary>
internal sealed class PluginShoppingHost(Plugin plugin) : IShoppingHost
{
    /// <inheritdoc/>
    public EstateData Data => plugin.Store.Data;

    /// <inheritdoc/>
    public Configuration Configuration => plugin.Configuration;

    /// <inheritdoc/>
    public bool Save() => plugin.Store.Save(patient: true);

    /// <inheritdoc/>
    public ShoppingPreferences PreferencesFor(DecorProject? project) => plugin.Planner.For(project);

    /// <inheritdoc/>
    public void InvalidatePlan() => plugin.Planner.Invalidate();

    /// <inheritdoc/>
    public void NoteCongested(string world) => plugin.Planner.NoteCongested(world);

    /// <inheritdoc/>
    public void NoteBoard(uint itemId, string world, IReadOnlyList<Core.Money.MarketListing> listings) =>
        plugin.Prices.Book.Observe(itemId, world, listings, DateTimeOffset.UtcNow);

    /// <inheritdoc/>
    public void WantLivePrices(IEnumerable<uint> itemIds) => plugin.Prices.Live.Want(itemIds);

    /// <inheritdoc/>
    public string DataCenterOf(string world) => plugin.Worlds.DataCenterOf(world);

    /// <inheritdoc/>
    public string ItemName(uint itemId) => ItemSources.Name(itemId);

    /// <inheritdoc/>
    public Vector3? NearestSpot(ItemSources.Vendor vendor, Vector3 from) => plugin.Sources.NearestSpot(vendor, from);

    /// <inheritdoc/>
    public IReadOnlyList<Vector3> MerchantSpots(ItemSources.Vendor vendor) => plugin.Sources.MerchantSpots(vendor);

    /// <inheritdoc/>
    public IReadOnlyList<HousingShardSpot> HousingShards(uint territory) => plugin.Sources.HousingShards(territory);

    /// <inheritdoc/>
    public IReadOnlyCollection<string> MenuLabels(uint shopId) => plugin.Sources.MenuLabels(shopId);

    /// <inheritdoc/>
    public IReadOnlyList<(uint ItemId, string Name)> ShopLines(uint shopId) => plugin.Sources.ShopLines(shopId);

    /// <inheritdoc/>
    public void ShowShoppingWindow() => plugin.ShowShoppingWindow();
}
