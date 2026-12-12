namespace EstateKeeper;

/// <summary>
/// Features that can ship in testing builds only, until they have been tried in game. Stable builds are made without
/// TESTING_FEATURES. Visitor alerts were tried in game and ship everywhere from Release 12.
/// </summary>
internal static class Features
{
    /// <summary>Gets a value indicating whether visitor alerts are in this build.</summary>
    public static bool VisitorAlerts => true;
}
