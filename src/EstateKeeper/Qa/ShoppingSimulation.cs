// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Globalization;
using System.Text.Json;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.QA;

namespace EstateKeeper.Qa;

/// <summary>
/// The QA build's simulated shopping (DalamudQA Phase 3c). The shopping run in this build only ever gets
/// <see cref="Game"/>, and automatic shopping counts as on only while a scenario is loaded, so the planner's
/// Start button drives the simulation and nothing else. Scenarios come from the QA folder's
/// simulation/*.shopping.json, loaded with the web fixtures.
/// </summary>
internal static class ShoppingSimulation
{
    /// <summary>The key of the simulated bags. While a scenario is loaded the QA build remembers them and its retainers.</summary>
    public const string StockKey = Simulated + "bags";

    private const string Simulated = "qa-simulation:";

    private static readonly Dictionary<string, ShoppingScenario> Loaded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The price answers a scenario replaced, by URL (null where there was none), to put back when it unloads.</summary>
    private static readonly Dictionary<string, SimulatedResponse?> ReplacedPrices = new(StringComparer.Ordinal);

    /// <summary>The QA store's remembered stocks, set aside while a scenario is loaded; null when none are.</summary>
    private static List<FurnishingStock>? setAside;

    /// <summary>Gets the simulated game the QA build's run uses.</summary>
    public static SimulatedShopping Game { get; } = new(() => Environment.TickCount64, Print);

    /// <summary>Gets a value indicating whether a scenario is loaded, which is when the QA build's run may start.</summary>
    public static bool Active => Game.Scenario is not null;

    /// <summary>
    /// Gets the loaded scenario's merchants, which stand in for every gil merchant while a scenario is loaded (none
    /// when it lists none), or null when no scenario is loaded and the game's own merchants count.
    /// </summary>
    public static IReadOnlyList<SimulatedMerchant>? Merchants => Game.Scenario?.Merchants;

    /// <summary>Gets a simulated merchant as the planner's merchant: standing in Limsa Lominsa Lower Decks, or the scenario's housing district or city.</summary>
    /// <param name="merchant">The scenario's merchant.</param>
    /// <returns>The merchant for the planner and the run.</returns>
    public static ItemSources.Vendor VendorOf(SimulatedMerchant merchant) =>
        new(merchant.Name, Game.Scenario switch { { District: not null } => "Housing district", { City: not null } => "City", _ => "Limsa Lominsa Lower Decks" }, Game.MerchantTerritory, 0, merchant.X, merchant.Z, "simulated", merchant.NpcId, merchant.Y);

    /// <summary>Gets the scenario names available, sorted.</summary>
    public static IReadOnlyList<string> Available => [.. Loaded.Keys.Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Gets the scenario files read last.</summary>
    public static IReadOnlyList<string> Files { get; private set; } = [];

    /// <summary>Replaces the scenarios with those in <paramref name="folder"/>. A file that fails to parse leaves none loaded.</summary>
    /// <param name="folder">The QA folder's simulation folder (already checked to be the QA build's own).</param>
    /// <returns>How many scenarios were read.</returns>
    public static int ReadFolder(string folder)
    {
        Loaded.Clear();
        Files = [];
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var files = Directory.GetFiles(folder, "*" + ShoppingScenario.FileSuffix).OrderBy(f => f, StringComparer.Ordinal).ToList();
        try
        {
            foreach (var file in files)
            {
                var scenario = ShoppingScenario.Parse(File.ReadAllText(file));
                Loaded[scenario.Name] = scenario;
            }
        }
        catch
        {
            Loaded.Clear();
            throw;
        }

        Files = [.. files.Select(Path.GetFileName)!];
        return Loaded.Count;
    }

    /// <summary>Loads a scenario afresh, or unloads with "off". Refused while a run is under way.</summary>
    /// <param name="name">The scenario's name, or "off".</param>
    /// <param name="running">Whether a run is under way.</param>
    /// <returns>What happened, for the chat log or the caller.</returns>
    public static string Use(string name, bool running)
    {
        if (running)
        {
            return "A shopping run is under way. Stop it before changing the simulation.";
        }

        if (name.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            Game.Load(null);
            ScriptPrices(null);
            Plugin.Log.Information("QA MODE: shopping simulation off.");
            return "Shopping simulation off. Automatic shopping is off again.";
        }

        return Loaded.TryGetValue(name, out var scenario) ? Use(scenario)
            : $"No shopping scenario called \"{name}\". Available: {(Loaded.Count == 0 ? "none (add simulation/*.shopping.json)" : string.Join(", ", Available))}.";
    }

    /// <summary>Loads a scenario that was made here, such as a pretend world's shops. Not while a run is under way.</summary>
    /// <param name="scenario">The scenario.</param>
    /// <returns>What happened.</returns>
    public static string Use(ShoppingScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        Game.Load(scenario);
        ScriptPrices(scenario);
        Plugin.Log.Information($"QA MODE: shopping simulation \"{scenario.Name}\" loaded. The run only acts on the simulated game.");
        return $"Shopping simulation \"{scenario.Name}\" loaded: {scenario.Description}";
    }

    /// <summary>The loaded shops are the same ones, with what they sell and what the character has as they are now. Not while a run is under way.</summary>
    /// <param name="scenario">The scenario.</param>
    public static void Restock(ShoppingScenario scenario)
    {
        Game.Restock(scenario);
        ScriptPrices(scenario);
    }

    /// <summary>
    /// Makes the QA store's remembered stocks match the simulation: while a scenario is loaded they hold only the
    /// simulated bags and retainers, so the planner never counts the real character's inventory, retainers or house; when
    /// the simulation is turned off the stocks set aside come back. Only the QA build's own store is ever passed here.
    /// </summary>
    /// <param name="stocks">The QA store's stocks, changed in place.</param>
    /// <param name="characterId">The logged-in character, for the planner's "your bags" grouping.</param>
    public static void IsolateStocks(List<FurnishingStock> stocks, ulong characterId)
    {
        ArgumentNullException.ThrowIfNull(stocks);
        if (Active)
        {
            setAside ??= [.. stocks];
            stocks.Clear();
            stocks.Add(SimulatedStock(characterId, DateTimeOffset.UtcNow));
            stocks.AddRange(SimulatedRetainers(characterId, DateTimeOffset.UtcNow));
        }
        else if (setAside is not null)
        {
            stocks.Clear();
            stocks.AddRange(setAside);
            setAside = null;
        }
    }

    /// <summary>Gets the simulated character's bags as a stock to remember.</summary>
    /// <param name="characterId">The character, for the planner's "your bags" grouping.</param>
    /// <param name="now">When it was seen.</param>
    /// <returns>The stock.</returns>
    public static FurnishingStock SimulatedStock(ulong characterId, DateTimeOffset now) => new()
    {
        Key = StockKey, Place = StockPlace.Bags, Label = "the simulated character", CharacterId = characterId, SeenAt = now, Items = Game.HeldItems(),
    };

    /// <summary>Gets whether a remembered stock belongs to the simulation.</summary>
    /// <param name="stock">The stock.</param>
    /// <returns>True for the simulated bags and retainers.</returns>
    public static bool IsSimulated(FurnishingStock stock) => stock.Key.StartsWith(Simulated, StringComparison.Ordinal);

    // The scenario's retainers, as they were when last opened.
    private static IEnumerable<FurnishingStock> SimulatedRetainers(ulong characterId, DateTimeOffset now) =>
        (Game.Scenario?.Retainers ?? []).Select((retainer, at) => new FurnishingStock
        {
            Key = $"{Simulated}retainer-{at}", Place = StockPlace.Retainer, Label = retainer.Name, CharacterId = characterId, SeenAt = now.AddDays(-retainer.DaysAgo), Items = new(retainer.Items),
        });

    /// <summary>
    /// Makes the simulated Universalis answer the planner's region lookup for each item the scenario lists with the
    /// scenario's own listings, so the plan is built from the scenario rather than a fixture or the real market. The
    /// answers replaced are put back when the scenario unloads. Prices refresh on the planner's Refresh prices, which asks
    /// for every list's items at once, so any such request is answered; items the scenario doesn't name have no listings.
    /// As on Universalis, only the cheapest come back, and a world or data centre can be asked for by itself.
    /// </summary>
    /// <param name="scenario">The scenario, or null to put the previous answers back.</param>
    public static void ScriptPrices(ShoppingScenario? scenario)
    {
        foreach (var (url, previous) in ReplacedPrices)
        {
            if (previous is null)
            {
                SimulatedNetwork.Handler.Unscript("GET", url);
            }
            else
            {
                SimulatedNetwork.Handler.Script("GET", url, previous);
            }
        }

        ReplacedPrices.Clear();
        SimulatedNetwork.Handler.Fallback = null;
        if (scenario is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var items = scenario.Worlds
            .SelectMany(w => w.Value.Listings.Select(l => (World: w.Key, Listing: l)))
            .ToLookup(x => x.Listing.ItemId);
        bool Within(string world, string scope) => scope.Equals(scenario.Region, StringComparison.OrdinalIgnoreCase)
            || scope.Equals(world, StringComparison.OrdinalIgnoreCase)
            || scope.Equals(scenario.Worlds[world].DataCentre is { Length: > 0 } dc ? dc : scenario.DataCentre, StringComparison.OrdinalIgnoreCase);
        object Market(uint itemId, string scope, int limit)
        {
            var listings = items[itemId].Where(x => Within(x.World, scope)).OrderBy(x => x.Listing.UnitPrice).Take(limit).ToList();
            return new
            {
                itemID = itemId,
                lastUploadTime = now.ToUnixTimeMilliseconds(),
                listingsCount = listings.Count,
                unitsForSale = listings.Sum(x => (long)x.Listing.Quantity),
                worldUploadTimes = new Dictionary<string, long>(),
                listings = listings.Select((x, i) => new
                {
                    pricePerUnit = x.Listing.UnitPrice,
                    quantity = x.Listing.Quantity,
                    hq = x.Listing.Hq,
                    tax = MarketListing.TaxOn((long)x.Listing.UnitPrice * x.Listing.Quantity),
                    lastReviewTime = now.ToUnixTimeSeconds(),
                    worldName = x.World,
                    listingID = $"qa-sim-{i}",
                }),
            };
        }

        static string Url(string scope, IReadOnlyCollection<uint> ids, int limit) => "https://universalis.app/api/v2/" + UniversalisMarket.ListingsPath(scope, ids, limit);
        var parts = scenario.Worlds.Keys.Concat(scenario.Worlds.Values.Select(w => w.DataCentre)).Append(scenario.HomeWorld).Append(scenario.DataCentre)
            .OfType<string>().Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var itemId in items.Select(g => g.Key))
        {
            var url = Url(scenario.Region, [itemId], PriceService.RegionListings);
            ReplacedPrices[url] = SimulatedNetwork.Handler.Scripted("GET", url);
            SimulatedNetwork.Handler.Script("GET", url, new SimulatedResponse(200, JsonSerializer.Serialize(Market(itemId, scenario.Region, PriceService.RegionListings))));
        }

        SimulatedNetwork.Handler.Fallback = url =>
        {
            var ids = url.Split('?')[0].Split('/')[^1].Split(',').Select(t => uint.TryParse(t, out var id) ? id : 0).ToList();
            var (scope, limit) = ids.Count > 1 && url == Url(scenario.Region, ids, PriceService.RegionListings) ? (scenario.Region, PriceService.RegionListings)
                : (parts.Find(p => url == Url(p, ids, PriceService.PartListings)), PriceService.PartListings);
            return scope is null ? null
                : new SimulatedResponse(200, JsonSerializer.Serialize(ids.Count == 1
                    ? Market(ids[0], scope, limit)
                    : new { items = ids.ToDictionary(id => id.ToString(CultureInfo.InvariantCulture), id => Market(id, scope, limit)) }));
        };
    }

    private static void Print(string text, bool error)
    {
        var line = $"[QA simulation] {text}";
        if (Plugin.ChatGui is null)
        {
            return;
        }

        if (error)
        {
            Plugin.ChatGui.PrintError(line, "EstateKeeperQA");
        }
        else
        {
            Plugin.ChatGui.Print(line, "EstateKeeperQA");
        }
    }
}
#endif
