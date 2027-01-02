using EstateKeeper.Core.Decorating;

namespace EstateKeeper;

/// <summary>
/// Features that differ between builds or need the player's opt-in. Testing builds are made with TESTING_FEATURES, which
/// is kept for features that must wait for an in-game test. Visitor alerts were tried in game and ship everywhere from
/// Release 12. Automatic shopping ships in every build from Release 13 as an opt-in beta (Renomaly, 2026-12-16).
/// Gardening waited for its tests in the game, and ships everywhere too. Automatic gardening still waits: see
/// <see cref="Gardening"/> and <see cref="AutomaticGardening"/>.
/// </summary>
internal static class Features
{
    /// <summary>Gets a value indicating whether visitor alerts are in this build.</summary>
    public static bool VisitorAlerts => true;

    /// <summary>
    /// Gets a value indicating whether Gardening is in this build. It stayed out of stable until it had been tested
    /// (Renomaly, 2026-12-28), and now ships in every build. A QA or Dev build made with -p:AsStable=true still leaves it
    /// out, and what's saved about gardens then stays as it is (<see cref="Core.Gardening.PlanLists"/>): that way it can be
    /// held back again if it has to be.
    /// </summary>
#if AS_STABLE
    public static bool Gardening => false;
#else
    public static bool Gardening => true;
#endif

    /// <summary>
    /// Gets a value indicating whether automatic gardening is in this build. It's released on its own, later than the rest of
    /// Gardening (Renomaly, 2026-12-28), so it has its own answer: a stable build that has Gardening still goes without it, and
    /// the player does the gardening. Their settings for it stay as they are.
    /// </summary>
#if (TESTING_FEATURES || QA_BUILD) && !AS_STABLE
    public static bool AutomaticGardening => Gardening;
#else
    public static bool AutomaticGardening => false;
#endif

    /// <summary>Gets a value indicating whether this is a testing build, for bug reports.</summary>
#if TESTING_FEATURES
    public static bool TestingBuild => true;
#else
    public static bool TestingBuild => false;
#endif

    /// <summary>Gets the channel this build belongs to, as Settings › Help and about shows it.</summary>
#if QA_BUILD
    public static string Channel => "QA";
#elif DEV_BUILD
    public static string Channel => "Dev";
#elif TESTING_FEATURES
    public static string Channel => "Testing";
#else
    public static string Channel => "Stable";
#endif

    /// <summary>Gets a short note on this build's channel, or null for stable.</summary>
    // Kept behind the same symbols so stable and testing DLLs carry no QA or Dev wording (the package check looks).
#if QA_BUILD
    public static string? ChannelNote => "Test build, never published.";
#elif DEV_BUILD
    public static string? ChannelNote => "Private developer build of main. Never published.";
#elif TESTING_FEATURES
    public static string? ChannelNote => "Testing builds get changes first, before they go to everyone.";
#else
    public static string? ChannelNote => null;
#endif

    /// <summary>Gets or sets the player's settings, which hold the automatic shopping opt-in. Set when the plugin loads.</summary>
    public static Configuration? Settings { get; set; }

    /// <summary>
    /// Gets a value indicating whether the shopping run may act in the game: buy, travel for shopping and use retainers.
    /// Off until the player turns the beta on in Settings › Shopping and accepts its one-time warning.
    /// </summary>
#if QA_BUILD
    // The QA build never acts in the game, whatever the settings say. Its run only has the simulated game
    // (Qa.SimulatedShopping; GameShopping isn't compiled in), and counts as on only while a scenario is loaded.
    public static bool AutomaticShopping => Qa.ShoppingSimulation.Active;
#else
    public static bool AutomaticShopping => Settings is { } s && ShoppingAutomation.IsOn(s.AutomaticShoppingOn, s.AutomaticShoppingAcknowledgedAt);
#endif

    /// <summary>Gets the check every automated shopping action goes through.</summary>
    public static ShoppingAutomation Shopping { get; } = new(() => AutomaticShopping);
}
