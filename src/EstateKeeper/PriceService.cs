using System.Net.Http;
using System.Reflection;
using EstateKeeper.Core.Money;

namespace EstateKeeper;

/// <summary>Fetches lowest market board prices for wishlist items from Universalis, only when the player asks.</summary>
internal sealed class PriceService : IDisposable
{
    // Enough listings that another world's cheapest usually shows up even when the home world floods the top.
    private const int ElsewhereListings = 60;
    private const int ElsewhereBatch = 25;

    private readonly Plugin plugin;
    private readonly HttpClient http;

    public PriceService(Plugin plugin)
    {
        this.plugin = plugin;
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0";
        http = new HttpClient { BaseAddress = new Uri("https://universalis.app/api/v2/"), Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"EstateKeeper/{version} (+https://github.com/Renomaly/Renomaly-Plugins)");
    }

    public bool IsFetching { get; private set; }

    /// <summary>Gets a value indicating whether the fetch going on is "Cheapest in" a whole region, not one world.</summary>
    public bool FetchingRegion { get; private set; }

    public string? Status { get; private set; }

    /// <summary>
    /// Updates every wishlist item with the lowest price on <paramref name="world"/>, and the cheapest
    /// listing on any other world in <paramref name="region"/> (a Universalis region name) for comparison.
    /// </summary>
    public void Refresh(string world, string? region)
    {
        var ids = plugin.Store.Data.Wishlist.Where(w => w.ItemId != 0 && plugin.Furniture.IsMarketable(w.ItemId)).Select(w => w.ItemId).Distinct().ToList();
        if (IsFetching || ids.Count == 0 || world.Length == 0)
        {
            return;
        }

        IsFetching = true;
        FetchingRegion = false;
        Status = null;
        _ = Task.Run(async () =>
        {
            var home = new Dictionary<uint, long>();
            var elsewhere = new Dictionary<uint, IReadOnlyList<WorldPrice>>();
            string? error = null;

            // Region answers carry every listing, so they go in smaller batches.
            foreach (var batch in ids.Chunk(ElsewhereBatch))
            {
                try
                {
                    var json = await http.GetStringAsync($"{Uri.EscapeDataString(world)}/{string.Join(',', batch)}?listings=0&entries=0").ConfigureAwait(false);
                    foreach (var (id, price) in UniversalisPrices.Parse(json))
                    {
                        home[id] = price;
                    }

                    if (region is not null)
                    {
                        json = await http.GetStringAsync($"{Uri.EscapeDataString(region)}/{string.Join(',', batch)}?listings={ElsewhereListings}&entries=0").ConfigureAwait(false);
                        foreach (var (id, found) in UniversalisPrices.CheapestElsewhere(json, world, DateTimeOffset.UtcNow))
                        {
                            elsewhere[id] = found;
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    error = $"Universalis could not be reached ({ex.GetType().Name})";
                }
            }

            await Plugin.Framework.RunOnFrameworkThread(() => Apply(home, elsewhere, error, world)).ConfigureAwait(false);
        });
    }

    /// <summary>
    /// Updates every market item with the cheapest listing on any world of the physical data centre
    /// <paramref name="region"/> (a Universalis region name such as "North-America"), Renomaly 2026-12-13:
    /// the home world only wins when it is the cheapest.
    /// </summary>
    public void RefreshDataCentre(string region)
    {
        var ids = plugin.Store.Data.Wishlist.Where(w => w.ItemId != 0 && plugin.Furniture.IsMarketable(w.ItemId)).Select(w => w.ItemId).Distinct().ToList();
        if (IsFetching || ids.Count == 0 || region.Length == 0)
        {
            return;
        }

        IsFetching = true;
        FetchingRegion = true;
        Status = null;
        _ = Task.Run(async () =>
        {
            var place = region.Replace('-', ' ');
            var cheapest = new Dictionary<uint, IReadOnlyList<WorldPrice>>();
            string? error = null;
            foreach (var batch in ids.Chunk(ElsewhereBatch))
            {
                try
                {
                    var json = await http.GetStringAsync($"{Uri.EscapeDataString(region)}/{string.Join(',', batch)}?listings={ElsewhereListings}&entries=0").ConfigureAwait(false);
                    // The next cheapest worlds too, so a shopping run can move on when one runs out (Renomaly, 2026-12-13).
                    foreach (var (id, found) in UniversalisPrices.CheapestElsewhere(json, string.Empty, DateTimeOffset.UtcNow, 6))
                    {
                        if (found.Count > 0)
                        {
                            cheapest[id] = found;
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    error = $"Universalis could not be reached ({ex.GetType().Name})";
                }
            }

            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                var now = DateTimeOffset.UtcNow;
                foreach (var item in plugin.Store.Data.Wishlist)
                {
                    if (cheapest.TryGetValue(item.ItemId, out var found))
                    {
                        var best = found[0];
                        item.EstimatedPrice = best.Price;
                        item.PriceWorld = best.World;
                        item.Elsewhere = [.. found.Skip(1)];
                        item.PriceDataCentre = place;
                        item.PriceFetchedAt = now;
                    }
                }

                IsFetching = false;
                Status = error ?? $"Cheapest {place} prices for {cheapest.Count} of the items. Items nobody sells in {place} keep their old price.";
                plugin.Store.Save();
            }).ConfigureAwait(false);
        });
    }

    public void Dispose() => http.Dispose();

    private void Apply(Dictionary<uint, long> home, Dictionary<uint, IReadOnlyList<WorldPrice>> elsewhere, string? error, string world)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var item in plugin.Store.Data.Wishlist)
        {
            if (home.TryGetValue(item.ItemId, out var price))
            {
                item.EstimatedPrice = price;
                item.PriceFetchedAt = now;
                item.PriceWorld = world;
                item.PriceDataCentre = null;
            }
            else if (error is null)
            {
                // Nobody sells it on the chosen world: keep the old price, but it no longer belongs to a world.
                item.PriceWorld = null;
            }

            if (error is null)
            {
                item.CheckedWorld = world;
                item.Elsewhere = elsewhere.TryGetValue(item.ItemId, out var others) ? [.. others] : [];
            }
        }

        IsFetching = false;
        Status = error ?? $"Lowest {world} prices for {home.Count} of the items. Items nobody sells on {world} keep their old price.";
        plugin.Store.Save();
    }
}
