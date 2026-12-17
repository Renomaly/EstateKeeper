namespace EstateKeeper.Shopping;

/// <summary>
/// Everything the shopping run reads from or does in the game, in one place (DalamudQA Phase 3c, Renomaly chose
/// "Full seam, two PRs" on 2026-12-18). The run's step machine only talks to the game through this, so a test or the
/// QA build can run the real steps against a stand-in. <see cref="GameShopping"/> is the game itself.
/// </summary>
internal interface IShoppingGame
{
    /// <summary>Gets the clock the run times its steps by, in milliseconds (the game's is Environment.TickCount64).</summary>
    long Now { get; }

    /// <summary>Raised with the plain text of each chat line, for messages the run watches for.</summary>
    event Action<string>? ChatLine;

    /// <summary>Prints a line in the player's own chat log (never sent to anyone).</summary>
    void Print(string text, string tag);

    /// <summary>Prints an error line in the player's own chat log (never sent to anyone).</summary>
    void PrintError(string text, string tag);
}
