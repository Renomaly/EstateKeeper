using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Storage;
using EstateKeeper.Core.Travel;
using EstateKeeper.Windows;

namespace EstateKeeper;

/// <summary>
/// The plugin's own services that tending the gardens and the growing plans use: saved data, settings, prices, travel and
/// the time. <see cref="PluginGardenHost"/> is the plugin. A test world stands in for it, so that a plan of many weeks can
/// be followed from its first seed to its last harvest without the game.
/// </summary>
internal interface IGardenHost
{
    /// <summary>Gets the time now. Gardening asks nobody else for it.</summary>
    DateTimeOffset Now { get; }

    /// <summary>Gets the saved data: the plans, the harvests and the rounds.</summary>
    EstateData Data { get; }

    /// <summary>Gets the player's settings.</summary>
    Configuration Configuration { get; }

    /// <summary>Gets the character the player is there with, or 0 while nobody is logged in.</summary>
    ulong Character { get; }

    /// <summary>Gets the player's homes, and those shared with them.</summary>
    IReadOnlyCollection<Estate> Homes { get; }

    /// <summary>Gets which crops give which when crossed.</summary>
    CrossTable Crosses { get; }

    /// <summary>Gets how large a house is, or null for a room or when nobody knows.</summary>
    /// <param name="home">The home.</param>
    PlotSize? SizeOf(Estate home);

    /// <summary>Gets the home with a garden the player stands at, and whether that's in its yard, or null.</summary>
    (Estate Home, bool Outside)? Standing { get; }

    /// <summary>Gets a value indicating whether the player is on the way somewhere.</summary>
    bool Travelling { get; }

    /// <summary>Gets a value indicating whether everything waits while the plans are worked out. Only a pretend world does, so that its days always end the same. The game never waits.</summary>
    bool Waits { get; }

    /// <summary>Gets the player's gil, or null when it isn't known.</summary>
    long? Gil { get; }

    /// <summary>Saves <see cref="Data"/>.</summary>
    /// <returns>Whether that worked.</returns>
    bool Save();

    /// <summary>Gets how many of an item the player has in all.</summary>
    /// <param name="item">The item.</param>
    /// <param name="inBags">How many of them are in their bags. The places EstateKeeper remembers come on top.</param>
    int Owned(uint item, int inBags);

    /// <summary>Gets the name of a retainer that has some of an item, or null when none does.</summary>
    /// <param name="item">The item.</param>
    string? KeeperOf(uint item);

    /// <summary>Gets what a trip to the market board is likely to pay, for one place that shows or needs it.</summary>
    IGardenPrices NewPrices();

    /// <summary>Gets whether players can sell an item on the market board. Where they can't, nobody ever knows its price.</summary>
    /// <param name="item">The item.</param>
    bool Marketable(uint item);

    /// <summary>Gets what a merchant takes for an item, or null when none sells it for gil.</summary>
    /// <param name="item">The item.</param>
    long? MerchantPrice(uint item);

    /// <summary>Gets whether botanists or miners gather a seed or a soil.</summary>
    /// <param name="item">The item.</param>
    bool Gathered(uint item);

    /// <summary>Gets when the spots of a seed or a soil are there, or none when they always are.</summary>
    /// <param name="item">The item.</param>
    IReadOnlyList<GatherTime> AppearsAt(uint item);

    /// <summary>Gets what a shop takes for a seed or a soil instead of gil, such as "15 Allied Seals", or null when none does.</summary>
    /// <param name="item">The item.</param>
    string? TradedFor(uint item);

    /// <summary>Gets what the game calls a crop.</summary>
    /// <param name="crop">The crop.</param>
    string NameOf(Crop crop);

    /// <summary>Gets what the game calls an item.</summary>
    /// <param name="item">The item.</param>
    string ItemName(uint item);

    /// <summary>Gets what the game calls the crops.</summary>
    CropNames Names { get; }

    /// <summary>Gets Shopping, which buys what the plans take.</summary>
    IGardenShops Shops { get; }

    /// <summary>Gets the plugin that gathers what the plans take.</summary>
    IGardenGatherer Gatherer { get; }

    /// <summary>Sets off to a home.</summary>
    /// <param name="home">The home.</param>
    /// <returns>Whether a way there is known.</returns>
    bool GoTo(Estate home);

    /// <summary>Stops wherever the player is on the way.</summary>
    void StopTravel();
}

/// <summary>Shopping, as far as the growing plans have to do with it. It decides on its own where, at what price and whether a trip starts.</summary>
internal interface IGardenShops
{
    /// <summary>Gets a value indicating whether the player lets Shopping buy for them. It has its own switch, with its own notice.</summary>
    bool On { get; }

    /// <summary>Gets a value indicating whether a shopping trip is going on.</summary>
    bool Going { get; }

    /// <summary>Its lists have changed, so it reads them again.</summary>
    void Changed();

    /// <summary>Opens its review of one trip for some lists. Nothing is bought before the player has ticked it and pressed Start shopping.</summary>
    /// <param name="lists">The lists, the one that goes first in front.</param>
    void Review(IReadOnlyList<Guid> lists);
}

/// <summary>
/// A plugin that gathers for the player. It decides where, when and how, and has its own settings. EstateKeeper gives it an
/// order, looks at how that stands, and stops nothing but that order.
/// </summary>
internal interface IGardenGatherer
{
    /// <summary>Gets what's missing before it can gather, such as "vnavmesh", or null when everything is there.</summary>
    string? Missing { get; }

    /// <summary>Gets whether it knows a way to an item that the character can gather.</summary>
    /// <param name="item">The item.</param>
    bool Can(uint item);

    /// <summary>Has it gather some items on top of those that are there.</summary>
    /// <param name="lines">What.</param>
    /// <returns>The job, or null when it didn't start, and what it says about it.</returns>
    (Guid? Job, string Says) Start(IReadOnlyList<GatherLine> lines);

    /// <summary>Gets how a job stands, or null when the plugin isn't there any more.</summary>
    /// <param name="job">The job.</param>
    (GathererState State, string Says)? Look(Guid job);

    /// <summary>Stops a job of EstateKeeper's.</summary>
    /// <param name="job">The job.</param>
    void Stop(Guid job);
}

/// <summary>The plugin's Shopping, for its gardening.</summary>
internal sealed class PluginGardenShops(Plugin plugin) : IGardenShops
{
    /// <inheritdoc/>
    public bool On => Features.AutomaticShopping;

    /// <inheritdoc/>
    public bool Going => plugin.ShoppingBusy;

    /// <inheritdoc/>
    public void Changed() => plugin.Planner.Invalidate();

    /// <inheritdoc/>
    public void Review(IReadOnlyList<Guid> lists) => plugin.ReviewLists(lists);
}

/// <summary>Prices on the market board, looked up a few at a time.</summary>
internal interface IGardenPrices
{
    /// <summary>Gets what an item costs, as far as that was looked up.</summary>
    /// <param name="itemId">The item.</param>
    BrowsePrice Of(uint itemId);

    /// <summary>Says which items are needed, for as long as they are.</summary>
    /// <param name="items">The items.</param>
    void Want(IReadOnlyList<uint> items);
}

/// <summary>The plugin, for its gardening.</summary>
internal sealed class PluginGardenHost(Plugin plugin) : IGardenHost
{
    /// <inheritdoc/>
    public DateTimeOffset Now => plugin.GardenTime.Now;

    /// <inheritdoc/>
    public EstateData Data => plugin.Store.Data;

    /// <inheritdoc/>
    public Configuration Configuration => plugin.Configuration;

    /// <inheritdoc/>
    public ulong Character => Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0;

    /// <inheritdoc/>
    public IReadOnlyCollection<Estate> Homes => [.. plugin.Store.Estates.All, .. plugin.Store.Estates.Shared];

    /// <inheritdoc/>
    public CrossTable Crosses => plugin.Crops.Crosses;

    /// <inheritdoc/>
    public PlotSize? SizeOf(Estate home) => MainWindow.HouseSize(home);

    /// <inheritdoc/>
    public (Estate Home, bool Outside)? Standing => plugin.GardenStanding;

    /// <inheritdoc/>
    public bool Travelling => LifestreamTravel.Travelling;

    /// <inheritdoc/>
    public bool Waits => false;

    /// <inheritdoc/>
    public long? Gil => Plugin.PlayerState.IsLoaded ? plugin.Store.Data.Gil.Find(g => g.CharacterId == Plugin.PlayerState.ContentId)?.Gil : null;

    /// <inheritdoc/>
    public bool Save() => plugin.Store.Save();

    /// <inheritdoc/>
    public int Owned(uint item, int inBags) => plugin.MaterialHave(item, inBags);

    /// <inheritdoc/>
    public string? KeeperOf(uint item) => Plugin.PlayerState.IsLoaded
        ? plugin.Store.Data.Furnishings.Find(s => s.Place == StockPlace.Retainer && s.CharacterId == Plugin.PlayerState.ContentId && s.Items.GetValueOrDefault(item) > 0)?.Label
        : null;

    /// <inheritdoc/>
    public IGardenPrices NewPrices() => new BrowsePrices(plugin, trips: true);

    /// <inheritdoc/>
    public bool Marketable(uint item) => plugin.Furniture.IsMarketable(item);

    /// <inheritdoc/>
    public long? MerchantPrice(uint item) => plugin.Sources.GilPrice(item);

    /// <inheritdoc/>
    public bool Gathered(uint item) => plugin.Crops.Gathered(item);

    /// <inheritdoc/>
    public IReadOnlyList<GatherTime> AppearsAt(uint item) => plugin.Crops.AppearsAt(item);

    /// <inheritdoc/>
    public string? TradedFor(uint item) => plugin.Sources.SpecialCost(item);

    /// <inheritdoc/>
    public string NameOf(Crop crop) => plugin.Crops.Name(crop);

    /// <inheritdoc/>
    public string ItemName(uint item) => plugin.Crops.Name(item);

    /// <inheritdoc/>
    public CropNames Names => plugin.Crops.Names;

    /// <inheritdoc/>
    public IGardenShops Shops { get; } = new PluginGardenShops(plugin);

    /// <inheritdoc/>
    public IGardenGatherer Gatherer { get; } = new GatherChillLink();

    /// <inheritdoc/>
    public bool GoTo(Estate home)
    {
        if (Trip.For(home) is not { } trip)
        {
            return false;
        }

        LifestreamTravel.Start(trip.Place);
        return true;
    }

    /// <inheritdoc/>
    public void StopTravel() => LifestreamTravel.Stop();
}
