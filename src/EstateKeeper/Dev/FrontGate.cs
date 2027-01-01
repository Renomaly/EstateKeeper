// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj.
#if DEV_BUILD
namespace EstateKeeper.Dev;

/// <summary>
/// "/estatedev frontgate": has Move to Front Gate count as refused, so leaving a yard on foot can be tried in the game. The game
/// refuses it too rarely to wait for (DalamudQA, 2026-12-31). It's allowed again when the plugin loads.
/// </summary>
internal static class FrontGate
{
    public const string Argument = "frontgate";

    /// <summary>Gets a value indicating whether it counts as refused.</summary>
    public static bool Refused { get; private set; }

    /// <summary>Turns it on or off.</summary>
    /// <returns>What to say in chat.</returns>
    public static string Toggle()
    {
        Refused = !Refused;
        Plugin.Log.Information($"Move to Front Gate {(Refused ? "counts as refused" : "is allowed again")}");
        return Refused
            ? "Move to Front Gate counts as refused now, so trips leave yards on foot. Type /estatedev frontgate again to allow it."
            : "Move to Front Gate is allowed again.";
    }
}
#endif
