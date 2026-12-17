namespace EstateKeeper.QA;

/// <summary>The real plugin and the QA build must never run at the same time.</summary>
public static class ProductionConflict
{
    /// <summary>What the QA build shows when the real plugin is loaded.</summary>
    public const string Message = "The real EstateKeeper is loaded. The QA build has stopped. Disable one of them.";

    /// <summary>Gets whether the real plugin is loaded, from Dalamud's installed-plugin list.</summary>
    /// <param name="plugins">Each installed plugin's internal name and whether it is loaded.</param>
    /// <returns>True when the real EstateKeeper is loaded.</returns>
    public static bool ProductionLoaded(IEnumerable<(string InternalName, bool IsLoaded)> plugins) =>
        plugins.Any(p => p.IsLoaded && string.Equals(p.InternalName, QaIdentity.ProductionInternalName, StringComparison.OrdinalIgnoreCase));
}
