// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Qa;

/// <summary>
/// The QA build's simulated shopping (DalamudQA Phase 3c). The shopping run in this build only ever gets
/// <see cref="Game"/>, and automatic shopping counts as on only while a scenario is loaded, so the planner's
/// Start button drives the simulation and nothing else. Scenarios come from the QA folder's
/// simulation/*.shopping.json, loaded with the web fixtures.
/// </summary>
internal static class ShoppingSimulation
{
    /// <summary>The key of the one stock the QA build remembers while a scenario is loaded.</summary>
    public const string StockKey = "qa-simulation:bags";

    private static readonly Dictionary<string, ShoppingScenario> Loaded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The QA store's remembered stocks, set aside while a scenario is loaded; null when none are.</summary>
    private static List<FurnishingStock>? setAside;

    /// <summary>Gets the simulated game the QA build's run uses.</summary>
    public static SimulatedShopping Game { get; } = new(() => Environment.TickCount64, Print);

    /// <summary>Gets a value indicating whether a scenario is loaded, which is when the QA build's run may start.</summary>
    public static bool Active => Game.Scenario is not null;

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
            Plugin.Log.Information("QA MODE: shopping simulation off.");
            return "Shopping simulation off. Automatic shopping is off again.";
        }

        if (!Loaded.TryGetValue(name, out var scenario))
        {
            return $"No shopping scenario called \"{name}\". Available: {(Loaded.Count == 0 ? "none (add simulation/*.shopping.json)" : string.Join(", ", Available))}.";
        }

        Game.Load(scenario);
        Plugin.Log.Information($"QA MODE: shopping simulation \"{scenario.Name}\" loaded. The run only acts on the simulated game.");
        return $"Shopping simulation \"{scenario.Name}\" loaded: {scenario.Description}";
    }

    /// <summary>
    /// Makes the QA store's remembered stocks match the simulation: while a scenario is loaded they hold only the
    /// simulated bags, so the planner never counts the real character's inventory, retainers or house; when the
    /// simulation is turned off the stocks set aside come back. Only the QA build's own store is ever passed here.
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
