using EstateKeeper.Core.Decorating;

namespace EstateKeeper;

/// <summary>
/// Features that can ship in testing builds only, until they have been tried in game. Stable builds are made without
/// TESTING_FEATURES. Visitor alerts were tried in game and ship everywhere from Release 12.
/// </summary>
internal static class Features
{
    /// <summary>Gets a value indicating whether visitor alerts are in this build.</summary>
    public static bool VisitorAlerts => true;

    /// <summary>
    /// Gets a value indicating whether this build may shop automatically: buy, travel for shopping and use retainers
    /// (Renomaly, 2026-12-16: testing only until checked in game). Stable keeps the planner and manual help.
    /// </summary>
#if TESTING_FEATURES
    public static bool AutomaticShopping => true;
#else
    public static bool AutomaticShopping => false;
#endif

    /// <summary>Gets the check every automated shopping action goes through.</summary>
    public static ShoppingAutomation Shopping { get; } = new(AutomaticShopping);
}
