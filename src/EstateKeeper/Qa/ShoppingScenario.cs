// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EstateKeeper.Qa;

/// <summary>
/// A scripted world for the simulated shopping run (DalamudQA Phase 3c): where the character starts, what each
/// world's market board lists, how travel and each purchase turn out. Read from the QA folder's
/// simulation/*.shopping.json files; nothing here can reach the game.
/// </summary>
internal sealed class ShoppingScenario
{
    /// <summary>The file suffix scenarios are read from.</summary>
    public const string FileSuffix = ".shopping.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Gets or sets the scenario's name, used to pick it.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets what the scenario checks, for the report.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Gets or sets the Universalis region the planner asks for prices, which the scenario's listings answer.</summary>
    public string Region { get; set; } = "North-America";

    /// <summary>Gets or sets which character is logged in, so two scenarios can be one after the other's.</summary>
    public uint Character { get; set; } = 1;

    /// <summary>Gets or sets the character's home world.</summary>
    public string HomeWorld { get; set; } = "Adamantoise";

    /// <summary>Gets or sets the home world's data centre.</summary>
    public string DataCentre { get; set; } = "Aether";

    /// <summary>Gets or sets the world the character starts on; the home world when empty.</summary>
    public string? StartWorld { get; set; }

    /// <summary>Gets or sets whether the character starts in Limsa Lominsa Lower Decks by the aetheryte (else somewhere with no board).</summary>
    public bool StartInLimsa { get; set; } = true;

    /// <summary>Gets or sets how long a teleport's cast takes to start (server lag); nothing is casting until then.</summary>
    public long TeleportLagMs { get; set; }

    /// <summary>
    /// Gets or sets the game's teleport fees by aetheryte row (Limsa Lominsa is 8, Ul'dah 9). A teleport costs its fee
    /// here as in the game; one that isn't listed is free and the run doesn't know its fee.
    /// </summary>
    public Dictionary<uint, uint> TeleportFees { get; set; } = [];

    /// <summary>Gets or sets the gil on hand.</summary>
    public uint Gil { get; set; } = 1_000_000;

    /// <summary>Gets or sets the free bag slots.</summary>
    public uint FreeBagSlots { get; set; } = 100;

    /// <summary>
    /// Gets or sets what the character's bags hold when the scenario loads, by item id. While a scenario is loaded the
    /// QA build's planner counts only these (and what the simulated run buys), never the real character's inventory.
    /// </summary>
    public Dictionary<uint, int> Owned { get; set; } = [];

    /// <summary>
    /// Gets or sets the character's retainers, with what each held when last opened. Pieces with one who hasn't been
    /// opened for two weeks wait in Needs review, so nothing buys them. The run itself is told there are no retainers.
    /// </summary>
    public List<SimulatedRetainer> Retainers { get; set; } = [];

    /// <summary>Gets or sets whether world travel is available (Lifestream loaded).</summary>
    public bool CanChangeWorld { get; set; } = true;

    /// <summary>Gets or sets the worlds the character can see, by name.</summary>
    public Dictionary<string, SimulatedWorld> Worlds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets the merchants standing in Limsa Lominsa Lower Decks (general shopping step 2, 2026-12-18): how
    /// talking to each one goes and what their shop sells. The same on every world.
    /// </summary>
    public List<SimulatedMerchant> Merchants { get; set; } = [];

    /// <summary>
    /// Gets or sets the housing district the merchants stand in instead of Limsa, with its aethernet shards, or null.
    /// The character starts there, and only walks between places on the same floor.
    /// </summary>
    public SimulatedDistrict? District { get; set; }

    /// <summary>
    /// Gets or sets whether nothing leads to the merchants and the walk is taken on all the same, as MappingTheRealm does: the path
    /// is empty and the character never sets off.
    /// </summary>
    public bool NoWayToWalk { get; set; }

    /// <summary>
    /// Gets or sets the city the merchants stand in instead of Limsa, in a zone only its aethernet leads to, or null.
    /// </summary>
    public SimulatedCity? City { get; set; }

    /// <summary>
    /// Gets or sets what stands in the way in the merchants' zone without vnavmesh knowing, such as a fence: a walk ends
    /// where it touches one, and has to go round.
    /// </summary>
    public List<SimulatedObstacle> InTheWay { get; set; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether vnavmesh ends a walk that touches one of those, as it does with "Stop pathing
    /// when stuck" turned on, instead of pushing on.
    /// </summary>
    public bool EndsWhenStuck { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether vnavmesh wants to take the same path again there, as it does with "Retry" turned
    /// on too, and is kept from it.
    /// </summary>
    public bool RetryHeldBack { get; set; }

    /// <summary>Gets or sets the currencies held (Poetics, scrips), by currency item id.</summary>
    public Dictionary<uint, long> Currencies { get; set; } = [];

    /// <summary>Gets or sets stack sizes by item id; items not listed stack to 999.</summary>
    public Dictionary<uint, int> StackSizes { get; set; } = [];

    /// <summary>Gets or sets how each purchase turns out (market board and merchants alike), in order; purchases past the end are taken.</summary>
    public List<PurchaseOutcome> Purchases { get; set; } = [];

    /// <summary>
    /// Gets or sets which market board searches the server ignores, counted from 1 over the whole run: the board shows
    /// nothing for them, as when a search comes too soon after a purchase (Renomaly's run 2026-12-22).
    /// </summary>
    public List<int> IgnoredSearches { get; set; } = [];

    /// <summary>
    /// Gets or sets how late a slow purchase lands, or null for the usual 12 seconds and nothing else bought until then.
    /// Given a time, other purchases go through meanwhile, so a slow one can land after the next.
    /// </summary>
    public long? SlowPurchaseMs { get; set; }

    /// <summary>
    /// Gets or sets the shopping lists of growing plans the trip is for, in their order, with what each plan's spending limit
    /// leaves. The offline tests shop for them. In the game a plan writes its own list: see the "world" command.
    /// </summary>
    public List<SimulatedPlanList> Lists { get; set; } = [];

    /// <summary>Gets or sets when combat starts, in milliseconds after the scenario loads, or null for never.</summary>
    public long? CombatAtMs { get; set; }

    /// <summary>Gets or sets after how many purchases sent combat starts and stays, or null for never.</summary>
    public int? CombatAfterPurchases { get; set; }

    /// <summary>Gets or sets how long combat lasts.</summary>
    public long CombatForMs { get; set; } = 10_000;

    /// <summary>Reads a scenario file.</summary>
    /// <param name="json">The file's text.</param>
    /// <returns>The scenario.</returns>
    /// <exception cref="InvalidDataException">When the file isn't a usable scenario.</exception>
    public static ShoppingScenario Parse(string json)
    {
        var scenario = JsonSerializer.Deserialize<ShoppingScenario>(json, Json) ?? throw new InvalidDataException("empty scenario");
        if (string.IsNullOrWhiteSpace(scenario.Name))
        {
            throw new InvalidDataException("a scenario needs a name");
        }

        scenario.Worlds = new Dictionary<string, SimulatedWorld>(scenario.Worlds, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, world) in scenario.Worlds)
        {
            if (world.Listings.Any(l => l.ItemId == 0 || l.Quantity == 0))
            {
                throw new InvalidDataException($"{name}: every listing needs an itemId and a quantity");
            }

            world.Listings = [.. world.Listings.SelectMany(l => Enumerable.Range(0, l.Copies)
                .Select(_ => new SimulatedListing { ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, Hq = l.Hq }))];
        }

        if (scenario.Lists.Any(l => l.Name.Length == 0 || l.Items.Count == 0 || l.Items.Any(i => i.Quantity <= 0 || i.Price == 0)))
        {
            throw new InvalidDataException("every list needs a name, and items with a quantity and the price the review showed");
        }

        foreach (var merchant in scenario.Merchants)
        {
            if (merchant.NpcId == 0 || merchant.ShopId == 0 || merchant.Items.Count == 0)
            {
                throw new InvalidDataException($"merchant \"{merchant.Name}\" needs an npcId, a shopId and items");
            }

            if (merchant.Items.Any(i => i.ItemId == 0 || i.Price == 0))
            {
                throw new InvalidDataException($"merchant \"{merchant.Name}\": every item needs an itemId and a price");
            }

            if (merchant.Menus.Any(m => m.Entries.Count == 0))
            {
                throw new InvalidDataException($"merchant \"{merchant.Name}\": every menu needs entries");
            }
        }

        return scenario;
    }
}

/// <summary>The shopping list of a growing plan in a scenario.</summary>
internal sealed class SimulatedPlanList
{
    /// <summary>Gets or sets the plan's name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets what the plan's spending limit leaves for the trip, or null when it has none.</summary>
    public long? Left { get; set; }

    /// <summary>Gets or sets what its next stage still needs.</summary>
    public List<SimulatedNeed> Items { get; set; } = [];
}

/// <summary>Something a list needs.</summary>
internal sealed class SimulatedNeed
{
    /// <summary>Gets or sets the item.</summary>
    public uint ItemId { get; set; }

    /// <summary>Gets or sets how many of it.</summary>
    public int Quantity { get; set; }

    /// <summary>Gets or sets what one cost when the player read the review, before tax.</summary>
    public uint Price { get; set; }
}

/// <summary>A retainer in a scenario, as EstateKeeper remembers them.</summary>
internal sealed class SimulatedRetainer
{
    /// <summary>Gets or sets the retainer's name.</summary>
    public string Name { get; set; } = "Retainer";

    /// <summary>Gets or sets how many days ago the retainer was last opened.</summary>
    public int DaysAgo { get; set; }

    /// <summary>Gets or sets what the retainer held then, by item id.</summary>
    public Dictionary<uint, int> Items { get; set; } = [];
}

/// <summary>A housing district in a scenario.</summary>
internal sealed class SimulatedDistrict
{
    /// <summary>Gets or sets the district's territory; the Goblet by default.</summary>
    public uint Territory { get; set; } = 341;

    /// <summary>Gets or sets where the character starts.</summary>
    public SimulatedPlace Start { get; set; } = new();

    /// <summary>Gets or sets the road in front of the plot the character starts on; null when they aren't on one.</summary>
    public SimulatedPlace? Gate { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the game puts the character at the gate when asked (Move to Front Gate).
    /// Never on a mount.
    /// </summary>
    public bool MoveToGate { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the character sees what stands around it. When it doesn't, it doesn't walk out of
    /// a yard.
    /// </summary>
    public bool Sees { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a fence stops the way straight from the start to the gate.</summary>
    public bool GateBlocked { get; set; }

    /// <summary>Gets or sets a value indicating whether Lifestream refuses a trip to the district's ward.</summary>
    public bool WardTripRefused { get; set; }

    /// <summary>Gets or sets where the ward's own market board stands; null for none.</summary>
    public SimulatedPlace? Board { get; set; }

    /// <summary>Gets or sets where a trip to the district's ward ends; null for beside the first shard.</summary>
    public SimulatedPlace? WardEntrance { get; set; }

    /// <summary>Gets or sets the district's aethernet shards.</summary>
    public List<SimulatedShard> Shards { get; set; } = [];
}

/// <summary>
/// A city in two zones: the aetheryte in one, the merchants and shards in the other (Ul'dah's Steps of Nald and Thal).
/// </summary>
internal sealed class SimulatedCity
{
    /// <summary>Gets or sets the main aetheryte's row.</summary>
    public uint Aetheryte { get; set; } = 9;

    /// <summary>Gets or sets the zone the aetheryte stands in, at 0, 0, 0.</summary>
    public uint Territory { get; set; } = 130;

    /// <summary>Gets or sets the zone the merchants stand in.</summary>
    public uint MerchantTerritory { get; set; } = 131;

    /// <summary>Gets or sets where in the aetheryte's zone the character starts; null to start in another zone.</summary>
    public SimulatedPlace? Start { get; set; }

    /// <summary>Gets or sets how long nothing is casting or loading between a teleport's cast and its loading screen.</summary>
    public long LoadGapMs { get; set; } = 500;

    /// <summary>Gets or sets how many aethernet hops Lifestream gives up on before one works.</summary>
    public int FailedHops { get; set; }

    /// <summary>Gets or sets a value indicating whether Lifestream takes every aethernet request and does nothing with it.</summary>
    public bool IgnoresHops { get; set; }

    /// <summary>Gets or sets the shards in the merchants' zone; the row is the shard's Aetheryte row.</summary>
    public List<SimulatedShard> Shards { get; set; } = [];
}

/// <summary>Something round that a walk can't go through and vnavmesh knows nothing about.</summary>
internal sealed class SimulatedObstacle
{
    /// <summary>Gets or sets where its middle is.</summary>
    public float X { get; set; }

    /// <summary>Gets or sets where its middle is.</summary>
    public float Z { get; set; }

    /// <summary>Gets or sets how far it reaches from there, in yalms.</summary>
    public float Radius { get; set; } = 1.5f;

    /// <summary>Whether something that wide on its way from one place to another touches it.</summary>
    /// <param name="from">Where it starts.</param>
    /// <param name="to">Where it goes.</param>
    /// <param name="room">Its room to both sides.</param>
    public bool Reaches(Vector3 from, Vector3 to, float room)
    {
        var (way, off) = (new Vector2(to.X - from.X, to.Z - from.Z), new Vector2(X - from.X, Z - from.Z));
        var part = way.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(off, way) / way.LengthSquared(), 0, 1) : 0;
        return Vector2.Distance(off, way * part) < Radius + Math.Max(room, 0) + 0.05f;
    }

    /// <summary>Gets how much of a straight walk leads up to it: 1 when the walk goes past.</summary>
    /// <param name="from">Where the walk begins.</param>
    /// <param name="to">Where it goes.</param>
    public float PartUpTo(Vector3 from, Vector3 to)
    {
        var (way, off) = (new Vector2(to.X - from.X, to.Z - from.Z), new Vector2(from.X - X, from.Z - Z));
        var (length, towards) = (way.LengthSquared(), Vector2.Dot(off, way));
        var root = (towards * towards) - (length * (off.LengthSquared() - (Radius * Radius)));
        return towards >= 0 || root <= 0.001f * length ? 1 : Math.Clamp((-towards - MathF.Sqrt(root)) / length, 0, 1);
    }
}

/// <summary>A place in a scenario's housing district. There is no way to walk between two floors.</summary>
internal class SimulatedPlace
{
    /// <summary>Gets or sets where it is.</summary>
    public float X { get; set; }

    /// <summary>Gets or sets its height.</summary>
    public float Y { get; set; }

    /// <summary>Gets or sets where it is.</summary>
    public float Z { get; set; }

    /// <summary>Gets or sets the floor's name.</summary>
    public string Floor { get; set; } = string.Empty;

    /// <summary>Gets the place as a point.</summary>
    [JsonIgnore]
    public System.Numerics.Vector3 At => new(X, Y, Z);
}

/// <summary>A residential aethernet shard in a scenario.</summary>
internal sealed class SimulatedShard : SimulatedPlace
{
    /// <summary>Gets or sets the shard's HousingAethernet row.</summary>
    public uint Row { get; set; }

    /// <summary>Gets or sets the shard's name.</summary>
    public string Name { get; set; } = string.Empty;
}

/// <summary>
/// A merchant in a scenario. Talking to them shows a greeting when <see cref="Greets"/> is set, then each of
/// <see cref="Menus"/> in turn (picking a menu's <see cref="SimulatedMenu.Opens"/> line goes on, any other line
/// closes it), then the shop.
/// </summary>
internal sealed class SimulatedMerchant
{
    /// <summary>Gets or sets the merchant's name.</summary>
    public string Name { get; set; } = "Merchant";

    /// <summary>Gets or sets the NPC's base id, as the run finds them.</summary>
    public uint NpcId { get; set; }

    /// <summary>Gets or sets the gil shop (or exchange) the run buys from.</summary>
    public uint ShopId { get; set; }

    /// <summary>
    /// Gets or sets the currency item an exchange takes (Poetics, scrips), or 0 for a gil shop. An exchange opens the
    /// ShopExchangeCurrency window and its item prices are in this currency.
    /// </summary>
    public uint Currency { get; set; }

    /// <summary>Gets or sets the price an exchange's window shows instead, by item id, to check the run refuses a price it didn't plan.</summary>
    public Dictionary<uint, uint> WindowPrices { get; set; } = [];

    /// <summary>Gets or sets whether an exchange asks for the amount again in ShopExchangeCurrencyDialog (ShopExchangeItemDialog in an InclusionShop).</summary>
    public bool AmountDialog { get; set; }

    /// <summary>
    /// Gets or sets where an exchange sits in an InclusionShop window, as [category, subcategory] counted from 0, or
    /// null when it opens its own ShopExchangeCurrency window. Its lines show only once that page is picked.
    /// </summary>
    public int[]? Inclusion { get; set; }

    /// <summary>
    /// Gets or sets whether an exchange warns that the current job can't equip the item: a SelectYesno with a Proceed
    /// box that must be ticked before Yes goes through.
    /// </summary>
    public bool EquipWarning { get; set; }

    /// <summary>
    /// Gets or sets the number the InclusionShop window gives its first subcategory: 1 as community scripts use it, 0
    /// to check the run's second try, or another number for a page the run can't find.
    /// </summary>
    public int SubcategoryBase { get; set; } = 1;

    /// <summary>Gets the window the merchant's shop opens in.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Window => Currency == 0 ? "Shop" : Inclusion is { Length: 2 } ? "InclusionShop" : "ShopExchangeCurrency";

    /// <summary>Gets or sets the quest the merchant needs before selling anything, not done yet; null for none.</summary>
    public string? NeedsQuest { get; set; }

    /// <summary>Gets or sets the achievement the merchant needs before selling anything, not earned yet; null for none.</summary>
    public string? NeedsAchievement { get; set; }

    /// <summary>Gets what stops the merchant from selling to the character, or null.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Core.Shopping.MerchantLock? Lock => Core.Shopping.MerchantLock.Of(NeedsQuest, NeedsAchievement, earned: false);

    /// <summary>Gets or sets where the merchant stands in Limsa Lominsa Lower Decks.</summary>
    public float X { get; set; }

    /// <summary>Gets or sets the merchant's height.</summary>
    public float Y { get; set; }

    /// <summary>Gets or sets where the merchant stands in Limsa Lominsa Lower Decks.</summary>
    public float Z { get; set; }

    /// <summary>Gets or sets the floor the merchant stands on, in a housing district.</summary>
    public string Floor { get; set; } = string.Empty;

    /// <summary>Gets or sets the merchant's other spots: a housing district has one of each in both divisions.</summary>
    public List<SimulatedPlace> AlsoAt { get; set; } = [];

    /// <summary>Gets every place the merchant stands.</summary>
    [JsonIgnore]
    public List<SimulatedPlace> Places => [new SimulatedPlace { X = X, Y = Y, Z = Z, Floor = Floor }, .. AlsoAt];

    /// <summary>Gets every spot the merchant stands at.</summary>
    [JsonIgnore]
    public List<System.Numerics.Vector3> AllSpots => [.. Places.Select(p => p.At)];

    /// <summary>Gets or sets whether the merchant says something first (the game's Talk window).</summary>
    public bool Greets { get; set; }

    /// <summary>Gets or sets whether talking to the merchant opens nothing at all, so their shop never opens.</summary>
    public bool Unresponsive { get; set; }

    /// <summary>
    /// Gets or sets whether the merchant stands out of line of sight (half behind the Limsa scrip exchange's pillar,
    /// DalamudQA 2026-12-19): talking with the line-of-sight check does nothing.
    /// </summary>
    public bool OutOfSight { get; set; }

    /// <summary>Gets or sets the menus shown before the shop, in order; none opens the shop at once.</summary>
    public List<SimulatedMenu> Menus { get; set; } = [];

    /// <summary>
    /// Gets or sets the menu lines the game's data says lead to the shop, for the offline tests' host (the QA build in
    /// game reads the real ones). Empty means the lines each menu opens with.
    /// </summary>
    public List<string> Labels { get; set; } = [];

    /// <summary>Gets or sets what the shop sells, in the shop window's order.</summary>
    public List<SimulatedShopItem> Items { get; set; } = [];
}

/// <summary>One menu a merchant shows.</summary>
internal sealed class SimulatedMenu
{
    /// <summary>Gets or sets the game window: SelectString or SelectIconString.</summary>
    public string Addon { get; set; } = "SelectString";

    /// <summary>Gets or sets the menu's lines, top first.</summary>
    public List<string> Entries { get; set; } = [];

    /// <summary>Gets or sets the line that goes on towards the shop.</summary>
    public string Opens { get; set; } = string.Empty;
}

/// <summary>One line of a merchant's shop.</summary>
internal sealed class SimulatedShopItem
{
    /// <summary>Gets or sets the item.</summary>
    public uint ItemId { get; set; }

    /// <summary>Gets or sets the name the shop window shows; "Item {id}" when empty.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the price of one.</summary>
    public uint Price { get; set; }
}

/// <summary>One world in a scenario.</summary>
internal sealed class SimulatedWorld
{
    /// <summary>Gets or sets the world's data centre; the home data centre when empty.</summary>
    public string? DataCentre { get; set; }

    /// <summary>Gets or sets what the market board lists there.</summary>
    public List<SimulatedListing> Listings { get; set; } = [];

    /// <summary>Gets or sets how a trip to this world goes.</summary>
    public TravelOutcome Travel { get; set; } = TravelOutcome.Arrive;

    /// <summary>Gets or sets, for <see cref="TravelOutcome.Stall"/>, how many trips stall before one arrives.</summary>
    public int Stalls { get; set; } = 1;

    /// <summary>Gets or sets, for <see cref="TravelOutcome.WrongWorld"/>, where the trip lands instead.</summary>
    public string? LandsOn { get; set; }
}

/// <summary>A market board listing.</summary>
internal sealed class SimulatedListing
{
    /// <summary>Gets or sets the item.</summary>
    public uint ItemId { get; set; }

    /// <summary>Gets or sets how many are in the listing (sold together).</summary>
    public uint Quantity { get; set; }

    /// <summary>Gets or sets the price of one, before tax.</summary>
    public uint UnitPrice { get; set; }

    /// <summary>Gets or sets whether it's high quality.</summary>
    public bool Hq { get; set; }

    /// <summary>Gets or sets how many listings like this one there are, for boards too full to write out.</summary>
    public int Copies { get; set; } = 1;
}

/// <summary>How a trip to a world goes.</summary>
internal enum TravelOutcome
{
    /// <summary>Arrives after the usual wait.</summary>
    Arrive,

    /// <summary>Lifestream won't start it.</summary>
    Refuse,

    /// <summary>It starts, then nothing happens (a cancelled teleport), <see cref="SimulatedWorld.Stalls"/> times.</summary>
    Stall,

    /// <summary>The world turns visitors away with the congestion message.</summary>
    Congested,

    /// <summary>It lands on <see cref="SimulatedWorld.LandsOn"/> instead.</summary>
    WrongWorld,
}

/// <summary>How a purchase (market board or merchant) turns out.</summary>
internal enum PurchaseOutcome
{
    /// <summary>Bought: the gil goes and the pieces arrive.</summary>
    Taken,

    /// <summary>The game won't send it.</summary>
    Refused,

    /// <summary>Someone bought it first: nothing changes and the listing is gone.</summary>
    Gone,

    /// <summary>The gil goes but no pieces arrive, so the bags and gil disagree.</summary>
    Uncertain,

    /// <summary>Bought, but the pieces and gil only change after 12 seconds (past the run's 8-second wait).</summary>
    Slow,
}
#endif
