namespace EstateKeeper.Reading;

/// <summary>What the game counts for a character each day, its notices about their homes, and what it says meanwhile. It only reads.</summary>
internal interface IDayGame : IDisposable
{
    /// <summary>Raised with the number of each message the game writes.</summary>
    event Action<uint>? Said;

    /// <summary>Raised when the player opens one of the windows in <see cref="DayWindow"/>.</summary>
    event Action<DayWindow>? Opened;

    /// <summary>Gets a value indicating whether the game has the day's counts.</summary>
    bool Counts { get; }

    /// <summary>Gets how many society quests were finished today.</summary>
    int SocietyQuests { get; }

    /// <summary>Gets a value indicating whether the Timers window is open.</summary>
    bool TimersOpen { get; }

    /// <summary>Gets the game's demolition notices for each slot, or null while they aren't loaded.</summary>
    (int[] Statuses, ulong[] Deadlines)? Notices { get; }

    /// <summary>Gets a value indicating whether a roulette was done today.</summary>
    /// <param name="id">The game's number for it.</param>
    bool RouletteDone(byte id);

    /// <summary>Describes what the notices hold and why they can't be read, for /estate timers.</summary>
    string DescribeNotices();
}

/// <summary>A window whose opening says something about a home.</summary>
internal enum DayWindow
{
    /// <summary>The letters.</summary>
    Mail,

    /// <summary>The retainers at a bell.</summary>
    Retainers,
}
