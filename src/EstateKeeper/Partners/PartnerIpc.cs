// Compiled only into Dev and QA builds (PARTNER_TRIPS). See EstateKeeper.csproj.
#if PARTNER_TRIPS
using System.Reflection;
using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Partners;

/// <summary>
/// The calls Relicarium shops with (<see cref="PartnerTrips"/>), over Dalamud IPC: <c>EstateKeeperDev.Shopping.Ready</c>,
/// <c>.Check</c>, <c>.Start</c>, <c>.Progress</c> and <c>.Stop</c>, with JSON in and out. Dalamud says which plugin a call
/// comes from, and any other than Relicarium is refused before its words are read.
/// </summary>
internal sealed class PartnerIpc : IDisposable
{
    private const string Prefix = ".Shopping.";

#if QA_BUILD
    private static readonly string[] Callers = ["RelicariumDev", "RelicariumQA"];
#else
    private static readonly string[] Callers = ["RelicariumDev"];
#endif

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    private readonly List<Action> undo = [];

    public PartnerIpc(IDalamudPluginInterface pi, PartnerTrips trips)
    {
        var ready = pi.GetIpcProvider<string>(pi.InternalName + Prefix + "Ready");
        ready.RegisterFunc(() => Answer(ready, trips.Ready));
        undo.Add(ready.UnregisterFunc);
        Take(pi, "Check", json => trips.Check(JsonSerializer.Deserialize<PartnerList>(json, Json)));
        Take(pi, "Start", trips.Start);
        Take(pi, "Progress", trips.Progress);
        Take(pi, "Stop", trips.Stop);
    }

    /// <summary>Gets a value indicating whether the player has Relicarium, so the setting for it means something.</summary>
    public static bool Installed => Plugin.PluginInterface.InstalledPlugins.Any(p => IsPartner(p.InternalName));

    public void Dispose()
    {
        foreach (var unregister in undo)
        {
            unregister();
        }

        undo.Clear();
    }

    /// <summary>Gets whether a plugin may use the calls.</summary>
    /// <param name="internalName">Its internal name, as Dalamud has it.</param>
    internal static bool IsPartner(string? internalName) => internalName is not null && Callers.Contains(internalName, StringComparer.Ordinal);

    /// <summary>Answers a call, or says why not. Nothing it does can throw into the other plugin.</summary>
    /// <param name="caller">The plugin that calls.</param>
    /// <param name="inGame">Whether the call came on the game's own thread.</param>
    /// <param name="answer">Works out the answer.</param>
    internal static string Answer<T>(string? caller, bool inGame, Func<T> answer)
    {
        if (!IsPartner(caller))
        {
            Plugin.Log.Information($"[partner] refused a call from {caller ?? "an unknown plugin"}");
            return Refusal("Only Relicarium may use this.");
        }

        if (!inGame)
        {
            return Refusal("Call this on the framework thread.");
        }

        try
        {
            return JsonSerializer.Serialize(answer(), Json);
        }
        catch (JsonException)
        {
            return Refusal("EstateKeeper couldn't read the list.");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "[partner] a call failed");
            return Refusal("Something went wrong in EstateKeeper. Its log says what.");
        }
    }

    private static string Refusal(string reason) => JsonSerializer.Serialize(new { refused = true, reason }, Json);

    private static string Answer<T>(ICallGateProvider call, Func<T> answer) =>
        Answer(call.GetContext()?.SourcePlugin?.InternalName, Plugin.Framework.IsInFrameworkUpdateThread, answer);

    private void Take<T>(IDalamudPluginInterface pi, string name, Func<string, T> answer)
    {
        var call = pi.GetIpcProvider<string, string>(pi.InternalName + Prefix + name);
        call.RegisterFunc(words => Answer(call, () => answer(words ?? string.Empty)));
        undo.Add(call.UnregisterFunc);
    }
}

/// <summary>The plugin and the game, for <see cref="PartnerTrips"/>.</summary>
internal sealed class PartnerShop(Plugin plugin) : IPartnerShop
{
    /// <inheritdoc/>
    public string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? string.Empty;

    /// <inheritdoc/>
    public bool Allowed => plugin.Configuration.RelicariumShopping;

    /// <inheritdoc/>
    public string? Away => Plugin.PlayerState.IsLoaded && Plugin.ObjectTable.LocalPlayer is not null ? null : "No character is logged in.";

    /// <inheritdoc/>
    public string? Busy =>
        plugin.Rounds.Going || plugin.Gathering.Going || plugin.Gardener.Working ? "EstateKeeper is busy in the garden."
        : LifestreamTravel.Travelling ? "EstateKeeper is travelling."
        : null;

    /// <inheritdoc/>
    public ulong Character => Plugin.PlayerState.ContentId;

    /// <inheritdoc/>
    public PartnerPlan Plan(IReadOnlyList<PartnerLine> lines) => plugin.Shopping.PlanFor(lines);

    /// <inheritdoc/>
    public string NameOf(uint item) => ItemSources.Name(item);

    /// <inheritdoc/>
    public long? Held(uint currency) => plugin.Shopping.PurseNow(currency);

    /// <inheritdoc/>
    public (int Needed, int? Free) Bags(ShoppingRun.RunPlan plan) => Windows.ShoppingWindow.InventorySpace(plan);

    /// <inheritdoc/>
    public TeleportFees Fees(ShoppingRun.RunPlan plan) => plugin.Shopping.FeesFor(plan);
}
#endif
