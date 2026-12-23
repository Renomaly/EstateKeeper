// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using EstateKeeper.QA;

namespace EstateKeeper.Qa;

/// <summary>
/// Starts and polices the QA build: proves its data is isolated before anything is read, refuses to run beside the
/// real plugin, loads simulated network answers, marks every window, and draws the QA MODE banner.
/// </summary>
internal static class QaMode
{
    private const string SimulationFolder = "simulation";
    private static long nextConflictCheck;

    /// <summary>Gets the checked QA folders.</summary>
    public static QaPaths Paths { get; private set; } = null!;

    /// <summary>Gets why the QA build stopped, or null while it runs.</summary>
    public static string? Halted { get; private set; }

    /// <summary>
    /// Runs before anything else in the plugin. Throws (so Dalamud does not load the plugin) unless isolation holds and
    /// the real EstateKeeper is not loaded.
    /// </summary>
    public static void Start(IDalamudPluginInterface pi)
    {
        Paths = IsolationGuard.Verify(pi.InternalName, pi.GetPluginConfigDirectory(), pi.ConfigFile.FullName);
        if (ProductionConflict.ProductionLoaded(pi.InstalledPlugins.Select(p => (p.InternalName, p.IsLoaded))))
        {
            throw new QaIsolationException(ProductionConflict.Message);
        }

        var loaded = LoadFixtures();
        Plugin.Log.Warning($"QA MODE: data in {Paths.ConfigFolder}; {loaded} simulated web answers; real shopping, travel and live feeds disabled (the shopping run only acts on the simulated game).");
    }

    /// <summary>Gets the fixture files loaded last, by file name.</summary>
    public static IReadOnlyList<string> FixtureFiles { get; private set; } = [];

    /// <summary>
    /// Replaces the simulated web answers with those in the QA folder's simulation/*.http.json files. Only ever reads the
    /// QA build's own folder; a file that fails to parse leaves no answers loaded at all.
    /// </summary>
    /// <returns>How many answers were loaded.</returns>
    public static int LoadFixtures()
    {
        var simulation = Path.Combine(Paths.ConfigFolder, SimulationFolder);
        Paths.RequireQaPath(simulation);
        SimulatedNetwork.Handler.ClearScripts();
        FixtureFiles = [];
        LoadShoppingScenarios(simulation);
        if (!Directory.Exists(simulation))
        {
            return 0;
        }

        var files = Directory.GetFiles(simulation, "*.http.json").OrderBy(f => f, StringComparer.Ordinal).ToList();
        var loaded = 0;
        try
        {
            foreach (var file in files)
            {
                loaded += SimulatedNetwork.Handler.LoadFixture(file);
            }
        }
        catch
        {
            SimulatedNetwork.Handler.ClearScripts();
            throw;
        }

        FixtureFiles = [.. files.Select(Path.GetFileName)!];
        return loaded;
    }

    /// <summary>Gets why the shopping scenarios didn't load last time, or null.</summary>
    public static string? ScenarioError { get; private set; }

    // The simulated shopping run's scenarios (simulation/*.shopping.json). A bad file leaves none loaded, so the
    // simulation can't start; it never stops the QA build loading.
    private static void LoadShoppingScenarios(string simulation)
    {
        try
        {
            ScenarioError = null;
            var count = ShoppingSimulation.ReadFolder(simulation);
            Plugin.Log.Information($"QA MODE: {count} shopping scenario(s) available.");
        }
        catch (Exception e)
        {
            ScenarioError = $"{e.GetType().Name}: {e.Message}";
            Plugin.Log.Warning($"QA MODE: shopping scenarios not loaded ({ScenarioError}).");
        }
    }

    /// <summary>Checks once a second that the real plugin has not been loaded since. Returns true while halted.</summary>
    public static bool CheckHalted(IDalamudPluginInterface pi)
    {
        if (Halted is not null)
        {
            return true;
        }

        var now = Environment.TickCount64;
        if (now < nextConflictCheck)
        {
            return false;
        }

        nextConflictCheck = now + 1_000;
        if (ProductionConflict.ProductionLoaded(pi.InstalledPlugins.Select(p => (p.InternalName, p.IsLoaded))))
        {
            Halted = ProductionConflict.Message;
            Plugin.Log.Error($"QA MODE halted: {Halted}");
        }

        return Halted is not null;
    }

    /// <summary>Marks one window. A window that sets its own title while drawing calls this straight after.</summary>
    /// <param name="window">The window.</param>
    public static void Mark(IWindow window)
    {
        // Own title prefix and own ImGui ID, so the QA windows never share state with another EstateKeeper's.
        var marked = Core.Instances.WindowIdentity.Mark(window.WindowName, QaIdentity.TitlePrefix, "-qa");
        if (!string.Equals(marked, window.WindowName, StringComparison.Ordinal))
        {
            window.WindowName = marked;
        }
    }

    /// <summary>Puts the QA prefix on every window title (run each frame so windows added later are marked too).</summary>
    public static void MarkWindows(WindowSystem windows)
    {
        foreach (var window in windows.Windows)
        {
            Mark(window);

            if (Halted is not null)
            {
                window.IsOpen = false;
            }
        }
    }

    /// <summary>Draws the QA MODE banner at the top of the game window. It takes no input, so it never blocks a click.</summary>
    public static void DrawBanner()
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new Vector2(viewport.WorkPos.X + (viewport.WorkSize.X / 2), viewport.WorkPos.Y + 4), ImGuiCond.Always, new Vector2(0.5f, 0));
        ImGui.SetNextWindowBgAlpha(0.92f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Halted is null ? new Vector4(0.55f, 0.05f, 0.45f, 1) : new Vector4(0.7f, 0.1f, 0.1f, 1));
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.AlwaysAutoResize
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking;
        if (ImGui.Begin("##EstateKeeperQaBanner", flags))
        {
            ImGui.TextUnformatted(Halted is null
                ? $"ESTATEKEEPER {QaIdentity.Banner}: test data only, simulated network, no purchases or travel"
                : $"ESTATEKEEPER {QaIdentity.Banner} HALTED: {Halted}");
        }

        ImGui.End();
        ImGui.PopStyleColor();
    }
}
#endif
