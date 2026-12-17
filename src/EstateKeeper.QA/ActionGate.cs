namespace EstateKeeper.QA;

/// <summary>
/// Everything that would act in the game is off in the QA build. These are the answers the QA build gives in place
/// of doing it; the plugin's own checks (automatic shopping, Lifestream, vnavmesh) are forced off at compile time.
/// </summary>
public static class ActionGate
{
    /// <summary>Why automatic shopping (purchases, shopping travel, retainers) is refused.</summary>
    public const string Shopping = "QA build: automatic shopping is disabled. Nothing was bought and no travel happened.";

    /// <summary>Why travel (Lifestream, aethernet, teleports) and walking (vnavmesh) are refused.</summary>
    public const string Travel = "QA build: travel and walking are disabled. Nothing was sent to the game.";

    /// <summary>Why opening the game's estate-teleport list is refused.</summary>
    public const string Teleport = "QA build: opening the estate teleport list is disabled.";

    /// <summary>Gets the refusal for an action, by name. Every action is refused.</summary>
    /// <param name="action">What was asked for.</param>
    /// <returns>The text to log or show.</returns>
    public static string Refuse(string action) => $"QA build: '{action}' is disabled. Nothing was sent to the game.";
}
