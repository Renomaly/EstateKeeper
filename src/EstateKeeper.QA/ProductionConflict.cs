namespace EstateKeeper.QA;

/// <summary>The real plugin and the QA build must never run at the same time.</summary>
public static class ProductionConflict
{
    /// <summary>What the QA build shows when the real plugin is loaded.</summary>
    public const string Message = "The real EstateKeeper or EstateKeeper Dev is loaded. The QA build has stopped. Disable them to use the QA build.";

    /// <summary>The developer build's internal name. The QA build never runs beside it either.</summary>
    public const string DeveloperInternalName = "EstateKeeperDev";

    /// <summary>Gets whether the real plugin is loaded, from Dalamud's installed-plugin list.</summary>
    /// <param name="plugins">Each installed plugin's internal name and whether it is loaded.</param>
    /// <returns>True when the real EstateKeeper or EstateKeeper Dev is loaded.</returns>
    public static bool ProductionLoaded(IEnumerable<(string InternalName, bool IsLoaded)> plugins) =>
        plugins.Any(p => p.IsLoaded && (string.Equals(p.InternalName, QaIdentity.ProductionInternalName, StringComparison.OrdinalIgnoreCase)
                                       || string.Equals(p.InternalName, DeveloperInternalName, StringComparison.OrdinalIgnoreCase)));
}
