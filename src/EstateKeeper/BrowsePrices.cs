using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper;

/// <summary>
/// What the furnishings on screen in Browse furnishings cost to buy and to craft. Universalis is asked about a screenful at
/// a time, and only once the page stands still. What it says is kept for an hour and never saved.
/// </summary>
/// <param name="plugin">The plugin.</param>
/// <param name="trips">
/// Whether it's what a shopping trip from the home world is likely to pay (<see cref="AggregatedPrice.Likely"/>), as plans
/// need it, and not the cheapest in the whole region.
/// </param>
internal sealed class BrowsePrices(Plugin plugin, bool trips = false) : IGardenPrices
{
    private const int RestMs = 500, KeptMs = 3_600_000, AgainMs = 60_000, QuestionMs = 250;

    // Three requests' worth: enough for what a screenful is made of.
    private const int MostAtOnce = 3 * UniversalisPrices.MaxIdsPerRequest;

    // The price of each item, or null when nobody in the region sells it, and until when that holds.
    private readonly Dictionary<uint, (AggregatedEntry? Offer, double? SoldADay, long Until)> market = [];

    // What one of each was sold for lately, where that's known.
    private readonly Dictionary<uint, long> soldFor = [];

    // What the materials for one of each furnishing cost, until more prices are in.
    private readonly Dictionary<uint, long?> crafted = [];

    // Whether the price of everything that a furnishing is made of was looked up, until more prices are in.
    private readonly Dictionary<uint, bool> complete = [];

    // What is on screen and since when, and whether everything about it is known.
    private IReadOnlyList<uint> shown = [];
    private long shownSince;
    private bool settled;

    // Whether a request is under way, and when the next one may follow one that failed.
    private bool busy;
    private long notBefore;

    // Until when a question of Caretaker's goes before what's on screen. Both ask in every frame, and neither would get anywhere.
    private long questionUntil;

    // The player's home world, and what Universalis is asked about: the region it's in, where they can buy, or the world itself.
    private uint homeWorld;
    private string asked = string.Empty;

    /// <summary>Gets what a furnishing costs, as far as that was looked up.</summary>
    public BrowsePrice Of(uint itemId)
    {
        var known = market.TryGetValue(itemId, out var entry);
        var world = entry.Offer?.WorldId is { } id ? plugin.Worlds.NameOf(id) : null;
        return new BrowsePrice(known, entry.Offer is { } offer ? MarketRun.WithTax(offer.Price) : null, ToCraft(itemId), world, entry.SoldADay, soldFor.TryGetValue(itemId, out var sold) ? sold : null);
    }

    /// <summary>Gets what a furnishing costs, without a cost to craft it while the price of one of its materials is still missing.</summary>
    public BrowsePrice Sure(uint itemId) => HasMaterials(itemId) ? Of(itemId) : Of(itemId) with { ToCraft = null };

    /// <summary>Looks up what a question is about, in every frame until it's answered. Framework thread only.</summary>
    /// <param name="items">What it's about.</param>
    /// <param name="late">Whether it has taken as long as it may.</param>
    /// <returns>Whether it can be answered.</returns>
    public PriceWait Ask(IReadOnlyList<uint> items, bool late)
    {
        questionUntil = 0;
        Want(items);
        var now = Environment.TickCount64;
        questionUntil = now + QuestionMs;
        return PriceWaits.For(items, IsKnown, HasMaterials, late || (!busy && now < notBefore));
    }

    /// <summary>Says which furnishings are on screen, in every frame they are. Framework thread only.</summary>
    public void Want(IReadOnlyList<uint> items)
    {
        FollowHome();
        var now = Environment.TickCount64;
        if (now < questionUntil)
        {
            return;
        }

        if (!shown.SequenceEqual(items))
        {
            (shown, shownSince, settled) = (items, now, false);
        }

        if (settled || busy || now < notBefore || now - shownSince < RestMs || asked.Length == 0)
        {
            return;
        }

        // The furnishings first, then what they're made of.
        var ask = NotKnown(items, now);
        ask = ask.Count > 0 ? ask : NotKnown(CraftingMaterials.AllOf(items, plugin.Sources.Recipe), now);
        if (ask.Count == 0)
        {
            settled = true;
            return;
        }

        busy = true;
        var here = asked;
        _ = Task.Run(async () =>
        {
            Dictionary<uint, AggregatedPrice> prices = [];
            string? error;
            try
            {
                (prices, error) = await plugin.Prices.FetchSummaries(here, ask).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Plugin.Log.Information($"[prices] browsing: {ex.GetType().Name}");
                error = ex.GetType().Name;
            }

            await Plugin.Framework.RunOnFrameworkThread(() => Keep(here, ask, prices, error is not null)).ConfigureAwait(false);
        });
    }

    // A character from another region or world buys elsewhere, so nothing that is known holds for them.
    private void FollowHome()
    {
        var home = Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.HomeWorld : default;
        if (home.RowId == homeWorld)
        {
            return;
        }

        homeWorld = home.RowId;
        var world = homeWorld == 0 || !home.IsValid ? string.Empty : home.Value.Name.ToString();
        var here = plugin.Worlds.RegionOf(world) is not { } region ? string.Empty : trips ? world : region;
        if (here.Length > 0 && here != asked)
        {
            market.Clear();
            crafted.Clear();
            complete.Clear();
            (asked, settled) = (here, false);
        }
    }

    private void Keep(string place, List<uint> items, Dictionary<uint, AggregatedPrice> prices, bool failed)
    {
        busy = false;
        if (place != asked)
        {
            return;
        }

        var now = Environment.TickCount64;
        notBefore = failed ? now + AgainMs : 0;
        foreach (var id in items.Where(id => !failed || prices.ContainsKey(id)))
        {
            var found = prices.GetValueOrDefault(id);
            market[id] = (trips ? found?.Likely : found?.Cheapest, found?.DailyVelocityRegion, now + KeptMs);
            if (found?.AverageSaleRegion is { } sold)
            {
                soldFor[id] = (long)sold;
            }
        }

        crafted.Clear();
        complete.Clear();
    }

    private List<uint> NotKnown(IEnumerable<uint> items, long now) =>
        [.. items.Where(id => !(market.TryGetValue(id, out var known) && now < known.Until) && plugin.Furniture.IsMarketable(id)).Distinct().Take(MostAtOnce)];

    private bool IsKnown(uint id) => market.ContainsKey(id) || !plugin.Furniture.IsMarketable(id);

    private bool HasMaterials(uint id)
    {
        if (!complete.TryGetValue(id, out var all))
        {
            complete[id] = all = CraftingMaterials.AllOf([id], plugin.Sources.Recipe).All(IsKnown);
        }

        return all;
    }

    private long? ToCraft(uint itemId)
    {
        if (!crafted.TryGetValue(itemId, out var cost))
        {
            crafted[itemId] = cost = CraftingMaterials.CostOfOne(itemId, plugin.Sources.Recipe, id =>
            {
                long? onMarket = market.TryGetValue(id, out var known) && known.Offer is { } offer ? MarketRun.WithTax(offer.Price) : null;
                return plugin.Sources.GilPrice(id) is { } merchant && !(onMarket < merchant) ? merchant : onMarket;
            });
        }

        return cost;
    }
}
