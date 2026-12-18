// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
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

    /// <summary>Gets or sets the character's home world.</summary>
    public string HomeWorld { get; set; } = "Adamantoise";

    /// <summary>Gets or sets the home world's data centre.</summary>
    public string DataCentre { get; set; } = "Aether";

    /// <summary>Gets or sets the world the character starts on; the home world when empty.</summary>
    public string? StartWorld { get; set; }

    /// <summary>Gets or sets whether the character starts in Limsa Lominsa Lower Decks by the aetheryte (else somewhere with no board).</summary>
    public bool StartInLimsa { get; set; } = true;

    /// <summary>Gets or sets the gil on hand.</summary>
    public uint Gil { get; set; } = 1_000_000;

    /// <summary>Gets or sets the free bag slots.</summary>
    public uint FreeBagSlots { get; set; } = 100;

    /// <summary>
    /// Gets or sets what the character's bags hold when the scenario loads, by item id. While a scenario is loaded the
    /// QA build's planner counts only these (and what the simulated run buys), never the real character's inventory.
    /// </summary>
    public Dictionary<uint, int> Owned { get; set; } = [];

    /// <summary>Gets or sets whether world travel is available (Lifestream loaded).</summary>
    public bool CanChangeWorld { get; set; } = true;

    /// <summary>Gets or sets the worlds the character can see, by name.</summary>
    public Dictionary<string, SimulatedWorld> Worlds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets how each purchase turns out, in order; purchases past the end are taken.</summary>
    public List<PurchaseOutcome> Purchases { get; set; } = [];

    /// <summary>Gets or sets when combat starts, in milliseconds after the scenario loads, or null for never.</summary>
    public long? CombatAtMs { get; set; }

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
        }

        return scenario;
    }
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

/// <summary>How a market purchase turns out.</summary>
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
