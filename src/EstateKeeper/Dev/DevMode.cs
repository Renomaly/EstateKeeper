// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj and tools/dev-sync.
#if DEV_BUILD
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;

namespace EstateKeeper.Dev;

/// <summary>
/// The private developer build: same code as the published plugin, but its own name (EstateKeeperDev), its own settings
/// and data, its own command, and "[DEV]" on every window. Never published.
/// </summary>
internal static class DevMode
{
    /// <summary>The Dev build's command, so it never collides with the installed plugin's.</summary>
    public const string Command = "/estatedev";

    /// <summary>"/estatedev copy-real-data" copies the installed plugin's data into the Dev build's folders.</summary>
    public const string CopyArgument = "copy-real-data";

    /// <summary>Put in front of every window title.</summary>
    public const string TitlePrefix = "[DEV] ";

    /// <summary>Gets a value indicating whether a copy was asked for; the entry point does it with the plugin stopped.</summary>
    public static bool CopyRequested { get; private set; }

    /// <summary>Asks for a copy of the installed plugin's data.</summary>
    public static void RequestCopy()
    {
        CopyRequested = true;
        Plugin.ChatGui.Print("[EstateKeeper Dev] Copying your installed EstateKeeper's data into EstateKeeper Dev (read only; your installed copy's files are not changed). Dev restarts in a moment.");
    }

    /// <summary>Does the copy. Called by the entry point while the Dev plugin is stopped.</summary>
    /// <param name="pi">The plugin interface.</param>
    public static void CopyRealData(IDalamudPluginInterface pi)
    {
        CopyRequested = false;
        try
        {
            var pluginConfigs = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(pi.GetPluginConfigDirectory()))!;
            var result = DevDataCopy.Run(pluginConfigs, DateTimeOffset.Now);
            Plugin.ChatGui.Print($"[EstateKeeper Dev] Copied {result.Files} files ({result.Bytes / 1024} KB)."
                + (result.Backup is null ? string.Empty : $" Dev's previous data was moved to {result.Backup}."));
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Copying the installed EstateKeeper's data into Dev failed.");
            Plugin.ChatGui.PrintError($"[EstateKeeper Dev] Copy failed: {ex.Message}");
        }
    }

    /// <summary>Says which build just loaded, from the provenance.json the CI Dev build ships beside the DLL.</summary>
    /// <param name="pi">The plugin interface.</param>
    public static void AnnounceBuild(IDalamudPluginInterface pi)
    {
        var text = "EstateKeeper Dev loaded (local build).";
        try
        {
            var file = Path.Combine(pi.AssemblyLocation.DirectoryName ?? string.Empty, "provenance.json");
            if (File.Exists(file))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;
                string Get(string name) => root.TryGetProperty(name, out var v) ? v.ToString() : "?";
                var commit = Get("commit");
                var pr = Get("pullRequest");
                text = $"EstateKeeper Dev loaded: {Get("branch")}{(pr.Length > 0 && pr != "?" ? $" (PR {pr})" : string.Empty)} at {commit[..Math.Min(7, commit.Length)]}.";
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't read the Dev build's provenance.json.");
        }

        Plugin.Log.Information(text);
        Plugin.NotificationManager.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
        {
            Title = "EstateKeeper Dev",
            Content = text,
            Type = Dalamud.Interface.ImGuiNotification.NotificationType.Info,
        });
    }

    /// <summary>Marks one window. A window that sets its own title while drawing calls this straight after.</summary>
    /// <param name="window">The window.</param>
    public static void Mark(IWindow window)
    {
        // Own title prefix and own ImGui ID, so Dev windows never share state with another EstateKeeper's.
        var marked = Core.Instances.WindowIdentity.Mark(window.WindowName, TitlePrefix, "-dev");
        if (!string.Equals(marked, window.WindowName, StringComparison.Ordinal))
        {
            window.WindowName = marked;
        }
    }

    /// <summary>Puts the Dev prefix on every window title (run each frame so windows added later are marked too).</summary>
    /// <param name="windows">The plugin's windows.</param>
    public static void MarkWindows(WindowSystem windows)
    {
        foreach (var window in windows.Windows)
        {
            Mark(window);
        }
    }
}
#endif
