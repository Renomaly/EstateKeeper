using System.Net;
using System.Reflection;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper;

/// <summary>
/// Fetches market prices from Universalis, only when the player asks or a run needs them (Phase 2, Renomaly approved
/// the Universalis review 2026-12-14): the aggregated endpoint for one world's estimates, the listings endpoint with a
/// fields filter for "Cheapest in" and runs, at most 4 requests a second with back-off on 429. Answers go into
/// <see cref="Book"/>; the saved copy on each wishlist item is still EstimatedPrice/PriceWorld/Elsewhere.
/// </summary>
internal sealed partial class PriceService : IDisposable
{
    // Enough listings that another world's cheapest usually shows up even when one world floods the top.
    /// <summary>How many listings per item a region lookup asks for.</summary>
    internal const int RegionListings = 60;

    // Of a world or data centre asked for by itself: all that a world's market board shows.
    internal const int PartListings = 100;
    private const int RegionBatch = 50;
    private static readonly TimeSpan MinGap = TimeSpan.FromMilliseconds(250);

    private readonly Plugin plugin;
    private readonly HttpClient http;
    private readonly SemaphoreSlim gate = new(1, 1);
    private DateTimeOffset nextRequest = DateTimeOffset.MinValue;

    public PriceService(Plugin plugin)
    {
        this.plugin = plugin;
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0";
#if QA_BUILD
        http = QA.SimulatedNetwork.CreateClient(new Uri("https://universalis.app/api/v2/"));
#else
        http = new HttpClient { BaseAddress = new Uri("https://universalis.app/api/v2/"), Timeout = TimeSpan.FromSeconds(20) };
#endif
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"EstateKeeper/{version} (+https://github.com/Renomaly/Renomaly-Plugins)");
        Live = new UniversalisLive(plugin, this);
    }

    /// <summary>Gets what Universalis has said this session. Read and written on the framework thread only.</summary>
    public PriceBook Book { get; } = new();

    /// <summary>Gets the live feed that keeps <see cref="Book"/> current.</summary>
    public UniversalisLive Live { get; }

    public bool IsFetching { get; private set; }

    public string? Status { get; private set; }

    /// <summary>Gets why the last fetch failed, or null when it worked or one is running.</summary>
    public string? Failure { get; private set; }

    /// <summary>Gets when prices may be asked for again by themselves after a failed fetch, or null when the last one worked. Framework thread only.</summary>
    public DateTimeOffset? RetryAt { get; private set; }

    // How many fetches have failed since one last worked.
    private int failures;

    /// <summary>
    /// Says why an item has no listings to show: prices are on their way, couldn't be fetched, or nobody lists it.
    /// "No listings yet" after a failed fetch read as if nobody sold the item (DalamudQA on PR 101).
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <returns>A few words for its row.</returns>
    public string NoListings(uint itemId) =>
        IsFetching ? "Fetching prices"
        : CouldntFetch(itemId) ? "Couldn't fetch prices"
        : "No listings yet";

    /// <summary>Gets whether an item has no market data because the last fetch failed, not because nobody lists it.</summary>
    /// <param name="itemId">The item.</param>
    /// <returns>True after a failed fetch, while nothing is known about the item.</returns>
    public bool CouldntFetch(uint itemId) =>
        !IsFetching && Failure is not null && Book.Market(itemId, LastRegion) is null;

    /// <summary>Gets the region last asked for "Cheapest in" prices, or empty. Framework thread only.</summary>
    public string LastRegion { get; private set; } = string.Empty;

    /// <summary>Gets the freshness rules from Settings.</summary>
    public FreshnessRules Rules => new(
        TimeSpan.FromHours(Math.Max(0.1, plugin.Configuration.PriceWarnHours)),
        TimeSpan.FromHours(Math.Max(0.1, plugin.Configuration.PriceStaleHours)),
        TimeSpan.FromHours(Math.Max(0.1, plugin.Configuration.PriceHistoricalHours)));

    /// <summary>
    /// Fetches Universalis' cached summary prices for <paramref name="ids"/> as seen from <paramref name="world"/> (its
    /// world, data centre and region minimums), 100 items a request, for wishlist price drop alerts. Nothing is saved.
    /// </summary>
    /// <returns>The summaries by item id, and an error line when a request failed.</returns>
    public async Task<(Dictionary<uint, AggregatedPrice> Prices, string? Error)> FetchSummaries(string world, IReadOnlyCollection<uint> ids)
    {
        var found = new Dictionary<uint, AggregatedPrice>();
        string? error = null;
        foreach (var batch in ids.Chunk(UniversalisPrices.MaxIdsPerRequest))
        {
            try
            {
                var json = await Get(UniversalisMarket.AggregatedPath(world, batch)).ConfigureAwait(false);
                foreach (var (id, price) in UniversalisMarket.ParseAggregated(json).Prices)
                {
                    found[id] = price;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                Plugin.Log.Information($"[prices] summary fetch failed: {ex.GetType().Name}");
                error = "Universalis could not be reached";
            }
        }

        return (found, error);
    }

    /// <summary>
    /// Fetches live listings for <paramref name="ids"/> in <paramref name="scope"/> (a world, data centre or Universalis
    /// region), 50 items a request, so price drop alerts can confirm a drop before telling the player. Nothing is saved.
    /// </summary>
    /// <returns>Each item's listings, and an error line when a request failed.</returns>
    public async Task<(Dictionary<uint, ItemMarket> Markets, string? Error)> FetchListings(string scope, IReadOnlyCollection<uint> ids, Func<uint, string?> worldName)
    {
        var found = new Dictionary<uint, ItemMarket>();
        string? error = null;
        foreach (var batch in ids.Chunk(RegionBatch))
        {
            try
            {
                var json = await Get(UniversalisMarket.ListingsPath(scope, batch, RegionListings)).ConfigureAwait(false);
                foreach (var (id, market) in UniversalisMarket.ParseListings(json, scope, DateTimeOffset.UtcNow, worldName, RegionListings))
                {
                    found[id] = market;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                Plugin.Log.Information($"[prices] listings fetch failed: {ex.GetType().Name}");
                error = "Universalis could not be reached";
            }
        }

        return (found, error);
    }

    /// <summary>
    /// Updates every market item with the cheapest listings in the physical data centre <paramref name="region"/> (a
    /// Universalis region name such as "North-America"), Renomaly 2026-12-13: the home world only wins when it is the
    /// cheapest. Listings are kept in <see cref="Book"/> so plans can pick whole stacks.
    /// </summary>
    public void RefreshDataCentre(string region)
    {
        var ids = MarketIds();
        if (IsFetching || ids.Count == 0 || region.Length == 0)
        {
            return;
        }

        IsFetching = true;
        LastRegion = region;
        Status = null;
        Failure = null;
        var names = WorldNames();
        var materials = MaterialsToPrice();
        var parts = plugin.Planner.PartsToRead(ids);
        _ = Task.Run(async () =>
        {
            var found = new List<ItemMarket>();
            string? error = null;
            foreach (var batch in ids.Chunk(RegionBatch))
            {
                try
                {
                    var json = await Get(UniversalisMarket.ListingsPath(region, batch, RegionListings)).ConfigureAwait(false);
                    found.AddRange(UniversalisMarket.ParseListings(json, region, DateTimeOffset.UtcNow, id => names.GetValueOrDefault(id), RegionListings).Values);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    LogFailure(ex);
                    error = $"Universalis could not be reached ({ex.GetType().Name})";
                }
                catch (Exception ex)
                {
                    // Anything else must still end the fetch, or "Cheapest in" stays busy until a reload (release audit, 2026-12-16).
                    Plugin.Log.Warning(ex, "[prices] fetch failed");
                    error = $"Prices couldn't be read ({ex.GetType().Name}). Try again; details are in /xllog.";
                    break;
                }
            }

            // The cheapest of a region can leave out the very worlds a list shops on, so those are asked for by themselves.
            var cut = found.Where(m => m.Cut).Select(m => m.ItemId).ToHashSet();
            var (closer, closerError) = error is null
                ? await FetchParts([.. parts.Select(p => (p.Scope, p.Ids.Where(cut.Contains).ToList()))], names).ConfigureAwait(false)
                : ([], null);
            error ??= closerError;
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                Book.Add(found);
                AddParts(region, closer);
                var place = region.Replace('-', ' ');
                var priced = 0;
                foreach (var market in found)
                {
                    priced += SaveRegionPrice(market.ItemId, region) ? 1 : 0;
                }

                IsFetching = false;
                // Every region world is read; the plan still shops only where "Shop in" allows (DalamudQA on PR 45: "North America" read
                // as if the plan ignored Shop in = Aether).
                Ended(error);
                Status = error ?? $"Read listings on every {place} world for {priced} of the items. The plan uses the worlds in Shop in. Items with no recent listings keep their old price.";
                // The planner's figures (and its "Prices updated" stamp) are kept 2 s; drop them so the new prices show now.
                plugin.Planner.Invalidate();
                plugin.Store.Save();
                Live.Refresh();
            }).ConfigureAwait(false);
            await RefreshMaterials(region, materials).ConfigureAwait(false);
        });
    }

    /// <summary>
    /// Asks for worlds or data centres by themselves, for items whose cheapest listings in the region left them out, and
    /// adds what they answer to the region's prices.
    /// </summary>
    /// <param name="region">The region whose prices are known.</param>
    /// <param name="parts">What to ask for, a data centre before its worlds.</param>
    public void ReadParts(string region, IReadOnlyList<(string Scope, List<uint> Ids)> parts)
    {
        if (IsFetching || parts.Count == 0)
        {
            return;
        }

        IsFetching = true;
        Failure = null;
        var names = WorldNames();
        _ = Task.Run(async () =>
        {
            var (closer, error) = await FetchParts(parts, names).ConfigureAwait(false);
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                AddParts(region, closer);
                IsFetching = false;
                Ended(error);
                Status = error ?? Status;
                plugin.Planner.Invalidate();
            }).ConfigureAwait(false);
        });
    }

    private async Task<(List<ItemMarket> Found, string? Error)> FetchParts(IReadOnlyList<(string Scope, List<uint> Ids)> parts, Dictionary<uint, string> names)
    {
        var found = new List<ItemMarket>();
        foreach (var (scope, ids) in parts)
        {
            foreach (var batch in ids.Chunk(RegionBatch))
            {
                try
                {
                    var json = await Get(UniversalisMarket.ListingsPath(scope, batch, PartListings)).ConfigureAwait(false);
                    found.AddRange(UniversalisMarket.ParseListings(json, scope, DateTimeOffset.UtcNow, id => names.GetValueOrDefault(id), PartListings).Values);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    LogFailure(ex);
                    return (found, $"Universalis could not be reached ({ex.GetType().Name})");
                }
                catch (Exception ex)
                {
                    Plugin.Log.Warning(ex, "[prices] fetch failed");
                    return (found, $"Prices couldn't be read ({ex.GetType().Name}). Try again; details are in /xllog.");
                }
            }
        }

        return (found, null);
    }

    // Once, until a fetch works again. The kind of failure only: a message can hold more than a log should.
    private void LogFailure(Exception ex)
    {
        if (failures == 0)
        {
            var why = ex is not HttpRequestException web ? string.Empty : web.StatusCode is { } status ? $", status {(int)status}" : $", {web.HttpRequestError}";
            Plugin.Log.Information($"[prices] listings fetch failed: {ex.GetType().Name}{why}. Trying again by itself");
        }
    }

    // Keeps how a fetch ended, and when the next one may start by itself if it failed.
    private void Ended(string? error)
    {
        Failure = error;
        failures = error is null ? 0 : failures + 1;
        RetryAt = error is null ? null : DateTimeOffset.UtcNow + PriceRetry.Wait(failures);
    }

    private void AddParts(string region, List<ItemMarket> parts)
    {
        foreach (var part in parts)
        {
            Book.AddTo(region, part, world => (part.Scope.Equals(world, StringComparison.OrdinalIgnoreCase) && plugin.Worlds.IdOf(world) is not null) || part.Scope.Equals(plugin.Worlds.DataCenterOf(world), StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// Writes the saved copy of an item's region price from <see cref="Book"/>: the world and price of the cheapest whole
    /// stacks for what is still needed, and the next cheapest worlds for the run to fall back on. Framework thread only.
    /// </summary>
    /// <returns>True when the item got a price.</returns>
    public bool SaveRegionPrice(uint itemId, string region)
    {
        if (Book.Market(itemId, region) is not { } market)
        {
            return false;
        }

        Book.Rules = Rules;
        var now = DateTimeOffset.UtcNow;
        var priced = false;
        foreach (var item in plugin.Store.Data.Wishlist.Where(w => w.ItemId == itemId))
        {
            var need = Math.Max(1, plugin.Plans.Left(item));
            var quality = plugin.ShoppingQuality(item) ?? Core.Shopping.ItemQuality.Any;
            var quote = Book.QuoteListings(itemId, need, region, now, plugin.Configuration.ShoppingMaxExcess, quality: quality);
            if (quote.Cost is null || quote.World is null)
            {
                continue;
            }

            // Each other world's cheapest fresh listing, for the run's fallback (Renomaly, 2026-12-13).
            var usable = market.Listings.Where(l => quality.Accepts(l.Hq) && FreshnessRules.Actionable(Book.Rules.Of(market.UploadOf(l.World), now))).ToList();
            item.EstimatedPrice = quote.Picked.Max(l => l.Unit);
            item.PriceWorld = quote.World;
            item.PriceDataCentre = region.Replace('-', ' ');
            item.PriceFetchedAt = now;
            item.PriceUploadedAt = quote.Uploaded;
            item.Elsewhere = usable
                .Where(l => !l.World.Equals(quote.World, StringComparison.OrdinalIgnoreCase))
                .GroupBy(l => l.World, StringComparer.OrdinalIgnoreCase)
                .Select(g => new WorldPrice { World = g.Key, Price = g.Min(l => l.Unit) })
                .OrderBy(w => w.Price)
                .Take(5)
                .ToList();
            priced = true;
        }

        return priced;
    }

    public void Dispose()
    {
        Live.Dispose();
        http.Dispose();
        gate.Dispose();
    }

    // One request at a time, at most 4 a second; on 429 wait as told (else 5 s) and try again, up to 3 times.
    // A connection that drops is tried once more after a second: they're often over at once.
    private async Task<string> Get(string path)
    {
        var dropped = false;
        for (var attempt = 0; ; attempt++)
        {
            await gate.WaitAsync().ConfigureAwait(false);
            HttpResponseMessage response;
            try
            {
                var wait = nextRequest - DateTimeOffset.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait).ConfigureAwait(false);
                }

                response = await http.GetAsync(path).ConfigureAwait(false);
                nextRequest = DateTimeOffset.UtcNow + MinGap;
                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    var retry = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(5);
                    nextRequest = DateTimeOffset.UtcNow + retry;
                    response.Dispose();
                    if (attempt >= 2)
                    {
                        throw new HttpRequestException("Universalis is busy (429)", null, HttpStatusCode.TooManyRequests);
                    }

                    continue;
                }
            }
            catch (HttpRequestException ex) when (ex.StatusCode is null && !dropped)
            {
                dropped = true;
                nextRequest = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1);
                continue;
            }
            finally
            {
                gate.Release();
            }

            using (response)
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }
    }

    private List<uint> MarketIds() =>
        plugin.Store.Data.Wishlist.Where(w => w.ItemId != 0 && plugin.Furniture.IsMarketable(w.ItemId)).Select(w => w.ItemId).Distinct().ToList();

    private Dictionary<uint, string> WorldNames() => plugin.Worlds.Worlds.ToDictionary(w => w.Id, w => w.Name);
}
