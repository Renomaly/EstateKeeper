namespace EstateKeeper;

/// <summary>
/// Which optional plugins are installed and loaded (Lifestream, vnavmesh, MappingTheRealm, Artisan, Gather &amp; Chill).
/// One check for the whole plugin, remembered for a second so drawing and the shopping run don't scan the plugin list every frame.
/// </summary>
internal static class Integrations
{
    public const string Lifestream = "Lifestream";
    public const string Vnavmesh = "vnavmesh";
    public const string MappingTheRealm = "MappingTheRealm";
    public const string Artisan = "Artisan";
    public const string GatherChill = "GatherChill";

    private static readonly Dictionary<string, (bool Loaded, long Until)> Cache = new(StringComparer.Ordinal);

    /// <summary>Gets a value indicating whether the plugin with this internal name is installed and loaded.</summary>
    public static bool IsLoaded(string internalName)
    {
#if QA_BUILD
        // The QA build never calls other plugins (Lifestream travel, vnavmesh walking, Artisan, Gather & Chill).
        return false;
#endif
#pragma warning disable CS0162 // Unreachable in QA builds only.
        var now = Environment.TickCount64;
        if (Cache.TryGetValue(internalName, out var cached) && now < cached.Until)
        {
            return cached.Loaded;
        }

        var loaded = Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == internalName && p.IsLoaded);
        Cache[internalName] = (loaded, now + 1_000);
        return loaded;
#pragma warning restore CS0162
    }
}
