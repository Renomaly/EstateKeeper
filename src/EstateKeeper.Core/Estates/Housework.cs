namespace EstateKeeper.Core.Estates;

/// <summary>What EstateKeeper can see a player do for a home. Saved as a number, so keep the values.</summary>
[Flags]
public enum Housework
{
    /// <summary>Nothing it can see.</summary>
    None = 0,

    /// <summary>Tending or planting a crop, in a garden patch or a flowerpot.</summary>
    Garden = 1,

    /// <summary>Training or feeding a stabled chocobo.</summary>
    Chocobo = 2,

    /// <summary>Cleaning the chocobo stable.</summary>
    Stable = 4,

    /// <summary>Opening the letters at a mailbox or a delivery moogle.</summary>
    Mail = 8,

    /// <summary>Opening the retainers at a summoning bell.</summary>
    Retainers = 16,

    /// <summary>Going inside the home.</summary>
    Visit = 32,

    /// <summary>Finishing the day's roulettes. The game counts them for each character.</summary>
    Roulettes = 64,

    /// <summary>Doing the day's allied society quests, once called tribal quests. The game counts them too.</summary>
    SocietyQuests = 128,
}

/// <summary>Something the player was seen doing.</summary>
/// <param name="Work">What it was.</param>
/// <param name="Homes">The homes it was done for: the one they were at, or all of the character's, which may be none.</param>
/// <param name="At">When.</param>
public sealed record HouseworkSeen(Housework Work, IReadOnlyList<Estate> Homes, DateTimeOffset At);

/// <summary>
/// What the game shows of the work at a home (Renomaly, 2026-12-27: a detection system of its own, apart from the chores).
/// It knows nothing of chores, so anything else can listen to it as well.
/// </summary>
public static class HouseworkSigns
{
    /// <summary>Gets the work one of the game's messages stands for. The numbers are rows of its LogMessage sheet.</summary>
    /// <param name="logMessage">The message's number.</param>
    /// <returns>The work, or <see cref="Housework.None"/>.</returns>
    public static Housework OfMessage(uint logMessage) => logMessage switch
    {
        // Planted in a patch, tended; planted in a flowerpot, tended.
        4015 or 4017 or 3448 or 3450 => Housework.Garden,

        // The chocobo gained experience; it ate.
        4466 or 4495 => Housework.Chocobo,
        4474 => Housework.Stable,
        _ => Housework.None,
    };

    /// <summary>Gets a value indicating whether the work is done at one home. The mail and the retainers are the same everywhere.</summary>
    public static bool AtHome(Housework work) => (work & (Housework.Garden | Housework.Chocobo | Housework.Stable | Housework.Visit)) != 0;
}
