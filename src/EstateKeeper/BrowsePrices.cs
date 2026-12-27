using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper;

/// <summary>
/// What the furnishings on screen in Browse furnishings cost to buy and to craft. Universalis is asked about a screenful at
/// a time, and only once the page stands still. What it says is kept for an hour and never saved.
/// </summary>
internal sealed class BrowsePrices(Plugin plugin) : IGardenPrices
{
    private const int RestMs = 500, KeptMs = 3_600_000, AgainMs = 60_000;

    // Three requests' worth: enough for what a screenful is made of.
    private const int MostAtOnce = 3 * UniversalisPrices.MaxIdsPerRequest;

    // The cheapest of each item in the region, or null when nobody sells it, and until when that holds.
    private readonly Dictionary<uint, (AggregatedEntry? Cheapest, double? SoldADay, long Until)> market = [];

    // What the materials for one of each furnishing cost, until more prices are in.
    private readonly Dictionary<uint, long?> crafted = [];

    // What is on screen and since when, and whether everything about it is known.
    private IReadOnlyList<uint> shown = [];
    private long shownSince;
    private bool settled;

    // Whether a request is under way, and when the next one may follow one that failed.
    private bool busy;
    private long notBefore;

    // The player's home world, and the region it's in: that's where they can buy.
    private uint homeWorld;
    private string region = string.Empty;

    /// <summary>Gets what a furnishing costs, as far as that was looked up.</summary>
    public BrowsePrice Of(uint itemId)
    {
        var known = market.TryGetValue(itemId, out var entry);
        var world = entry.Cheapest?.WorldId is { } id ? plugin.Worlds.NameOf(id) : null;
        return new BrowsePrice(known, entry.Cheapest is { } cheapest ? MarketRun.WithTax(cheapest.Price) : null, ToCraft(itemId), world, entry.SoldADay);
    }

    /// <summary>Says which furnishings are on screen, in every frame they are. Framework thread only.</summary>
    public void Want(IReadOnlyList<uint> items)
    {
        FollowHome();
        var now = Environment.TickCount64;
        if (!shown.SequenceEqual(items))
        {
            (shown, shownSince, settled) = (items, now, false);
        }

        if (settled || busy || now < notBefore || now - shownSince < RestMs || region.Length == 0)
        {
            return;
        }

        // The furnishings first, then what they're made of.
        var ask = NotKnown(items, now);
        ask = ask.Count > 0 ? ask : NotKnown(MaterialsOf(items), now);
        if (ask.Count == 0)
        {
            settled = true;
            return;
        }

        busy = true;
        var here = region;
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

    // A character from another region buys elsewhere, so nothing that is known holds for them.
    private void FollowHome()
    {
        var home = Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.HomeWorld : default;
        if (home.RowId == homeWorld)
        {
            return;
        }

        homeWorld = home.RowId;
        var here = homeWorld == 0 || !home.IsValid ? string.Empty : plugin.Worlds.RegionOf(home.Value.Name.ToString()) ?? string.Empty;
        if (here.Length > 0 && here != region)
        {
            market.Clear();
            crafted.Clear();
            (region, settled) = (here, false);
        }
    }

    private void Keep(string place, List<uint> asked, Dictionary<uint, AggregatedPrice> prices, bool failed)
    {
        busy = false;
        if (place != region)
        {
            return;
        }

        var now = Environment.TickCount64;
        notBefore = failed ? now + AgainMs : 0;
        foreach (var id in asked.Where(id => !failed || prices.ContainsKey(id)))
        {
            var found = prices.GetValueOrDefault(id);
            market[id] = (found?.Cheapest, found?.DailyVelocityRegion, now + KeptMs);
        }

        crafted.Clear();
    }

    private List<uint> NotKnown(IEnumerable<uint> items, long now) =>
        [.. items.Where(id => !(market.TryGetValue(id, out var known) && now < known.Until) && plugin.Furniture.IsMarketable(id)).Distinct().Take(MostAtOnce)];

    // Everything that goes into them, and into that.
    private HashSet<uint> MaterialsOf(IEnumerable<uint> items)
    {
        HashSet<uint> materials = [];
        var open = new Queue<uint>(items);
        while (open.TryDequeue(out var id))
        {
            foreach (var (material, _) in plugin.Sources.Recipe(id)?.Ingredients ?? [])
            {
                if (materials.Add(material))
                {
                    open.Enqueue(material);
                }
            }
        }

        return materials;
    }

    private long? ToCraft(uint itemId)
    {
        if (!crafted.TryGetValue(itemId, out var cost))
        {
            crafted[itemId] = cost = CraftingMaterials.CostOfOne(itemId, plugin.Sources.Recipe, id =>
            {
                long? onMarket = market.TryGetValue(id, out var known) && known.Cheapest is { } cheapest ? MarketRun.WithTax(cheapest.Price) : null;
                return plugin.Sources.GilPrice(id) is { } merchant && !(onMarket < merchant) ? merchant : onMarket;
            });
        }

        return cost;
    }
}
