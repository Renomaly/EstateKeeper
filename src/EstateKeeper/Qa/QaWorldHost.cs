// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Storage;
using EstateKeeper.QA;

namespace EstateKeeper.Qa;

/// <summary>
/// Stands in for the plugin while a pretend world is there. EstateKeeper's own code plans and tends in it; prices, bags,
/// travel and the time are the world's.
/// </summary>
/// <param name="world">The world.</param>
/// <param name="gardens">Which of EstateKeeper's homes stand for which of the world's.</param>
/// <param name="data">EstateKeeper's saved data.</param>
/// <param name="configuration">The settings.</param>
/// <param name="homes">EstateKeeper's homes, and those shared with the player.</param>
/// <param name="nameOf">What the game calls a crop.</param>
/// <param name="save">Saves the data.</param>
/// <param name="shops">Shopping, which buys in the world's shops.</param>
/// <param name="gatherer">What gathers for the player.</param>
internal sealed class QaWorldHost(GardenWorld world, QaWorldGardens gardens, EstateData data, Configuration configuration, Func<IReadOnlyCollection<Estate>> homes, Func<Crop, string> nameOf, Func<bool> save, IGardenShops shops, QaWorldGatherer gatherer) : IGardenHost
{
    /// <summary>What the player's retainer in a world is called.</summary>
    public const string Retainer = "Mimiko";

    // As long as a teleport and the walk to the plot take.
    private static readonly TimeSpan Way = TimeSpan.FromSeconds(30);

    private (Estate Home, DateTimeOffset At)? trip;
    private (Estate Home, bool Outside)? stands;

    /// <inheritdoc/>
    public DateTimeOffset Now => world.Now;

    /// <inheritdoc/>
    public EstateData Data => data;

    /// <inheritdoc/>
    public Configuration Configuration => configuration;

    /// <inheritdoc/>
    public ulong Character => (ulong)world.Character;

    /// <inheritdoc/>
    public IReadOnlyCollection<Estate> Homes => homes();

    /// <inheritdoc/>
    public CrossTable Crosses => CrossTable.Known;

    /// <summary>A house in a pretend world is as large as its patches need, so there's never room for another one.</summary>
    /// <param name="home">The home.</param>
    public PlotSize? SizeOf(Estate home) => home.Kind is not (EstateKind.PersonalHouse or EstateKind.FreeCompanyHouse) ? null
        : home.Garden?.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) switch { null or <= 1 => PlotSize.Small, 2 => PlotSize.Medium, _ => PlotSize.Large };

    /// <inheritdoc/>
    public (Estate Home, bool Outside)? Standing
    {
        get
        {
            Arrive();
            return stands;
        }
    }

    /// <inheritdoc/>
    public bool Travelling
    {
        get
        {
            Arrive();
            return trip is not null;
        }
    }

    /// <summary>Has the player stand at a home, or nowhere near one.</summary>
    /// <param name="home">The home, or null.</param>
    /// <param name="outside">Whether they're in its yard.</param>
    public void Stand(Estate? home, bool outside = true) => (trip, stands) = (null, home is null ? null : (home, outside));

    /// <summary>Gets or sets what the round does now. The player goes into the house or out into the yard when it waits for that.</summary>
    public Func<TourPhase?>? Round { get; set; }

    /// <inheritdoc/>
    public bool Waits => true;

    /// <inheritdoc/>
    public long? Gil => world.Gil;

    /// <inheritdoc/>
    public bool Save() => save();

    /// <inheritdoc/>
    public int Owned(uint item, int inBags) => inBags + world.Retainer.GetValueOrDefault(item);

    /// <inheritdoc/>
    public string? KeeperOf(uint item) => world.Retainer.GetValueOrDefault(item) > 0 ? Retainer : null;

    /// <inheritdoc/>
    public IGardenPrices NewPrices() => new Prices(world);

    /// <inheritdoc/>
    public bool Marketable(uint item) => !world.Shops.TryGetValue(item, out var offer) || offer.Each > 0;

    /// <inheritdoc/>
    public long? MerchantPrice(uint item) => world.Shops.TryGetValue(item, out var offer) && offer.Merchant ? offer.Each : null;

    /// <inheritdoc/>
    public bool Gathered(uint item) => world.Shops.TryGetValue(item, out var offer) && offer.Gathered;

    /// <inheritdoc/>
    public IReadOnlyList<GatherTime> AppearsAt(uint item) => QaWorldGatherer.Times(item);

    /// <inheritdoc/>
    public string? TradedFor(uint item) => world.Shops.TryGetValue(item, out var offer) ? offer.Trade : null;

    /// <inheritdoc/>
    public string NameOf(Crop crop) => nameOf(crop);

    /// <inheritdoc/>
    public string ItemName(uint item) => GardenBooks.Name(item);

    /// <inheritdoc/>
    public CropNames Names { get; } = new(nameOf, c => $"{nameOf(c)}s", c => $"{nameOf(c)} Seeds");

    /// <inheritdoc/>
    public IGardenShops Shops => shops;

    /// <inheritdoc/>
    public IGardenGatherer Gatherer => gatherer;

    /// <inheritdoc/>
    public bool GoTo(Estate home)
    {
        if (!gardens.Homes.Contains(home))
        {
            return false;
        }

        (trip, stands) = ((home, world.Now + Way), null);
        return true;
    }

    /// <inheritdoc/>
    public void StopTravel() => trip = null;

    private void Arrive()
    {
        if (trip is { } way && world.Now >= way.At)
        {
            (trip, stands) = (null, (way.Home, true));
        }
        else if (stands is { } at && Round?.Invoke() is { } waits && waits == (at.Outside ? TourPhase.Inside : TourPhase.Outside))
        {
            stands = (at.Home, !at.Outside);
        }
    }

    // As in the game, nobody knows a price they haven't asked for, or one of something that can't be sold.
    private sealed class Prices(GardenWorld world) : IGardenPrices
    {
        private HashSet<uint> wanted = [];

        public BrowsePrice Of(uint itemId) => !wanted.Contains(itemId) || world.Shops.GetValueOrDefault(itemId) is { Each: 0 } ? new(false, null, null)
            : new(true, world.Shops.TryGetValue(itemId, out var offer) && offer is { Merchant: false, Each: > 0 } ? MarketRun.WithTax(offer.Each) : null, null, null, offer?.SoldADay);

        public void Want(IReadOnlyList<uint> items) => wanted = [.. items];
    }
}
#endif
