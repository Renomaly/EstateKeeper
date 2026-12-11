namespace EstateKeeper;

/// <summary>
/// Features that ship in testing builds only, until they have been tried in game. Stable builds are made without
/// TESTING_FEATURES, so these stay off and out of sight there.
/// </summary>
internal static class Features
{
#if TESTING_FEATURES
    /// <summary>Gets a value indicating whether visitor alerts are in this build (testing only until tested in game).</summary>
    public static bool VisitorAlerts => true;
#else
    /// <summary>Gets a value indicating whether visitor alerts are in this build (testing only until tested in game).</summary>
    public static bool VisitorAlerts => false;
#endif
}
