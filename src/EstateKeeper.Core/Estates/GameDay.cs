namespace EstateKeeper.Core.Estates;

/// <summary>What a character has done since the game's day began. The game forgets it when the next one does.</summary>
/// <param name="Character">Who.</param>
/// <param name="Roulettes">The roulettes that are done, as rows of the game's ContentRoulette sheet.</param>
/// <param name="Quests">How many society quests are finished.</param>
/// <param name="At">When this was read.</param>
public sealed record DayCount(ulong Character, IReadOnlyList<byte> Roulettes, int Quests, DateTimeOffset At);

/// <summary>The game's own day, which its roulettes and society quests go by.</summary>
public static class GameDay
{
    /// <summary>How many society quests a character can take in a day.</summary>
    public const int MostQuests = 12;

    // The daily reset, in UTC.
    private const int Hour = 15;

    /// <summary>Gets the roulettes a chore can be made of, in the Duty Finder's order, by their rows in the ContentRoulette sheet.</summary>
    public static IReadOnlyList<(byte Id, string Name)> Roulettes { get; } =
    [
        (5, "Expert"), (8, "Level Cap"), (2, "High-level"), (1, "Leveling"), (6, "Trials"), (3, "Main Scenario"),
        (4, "Guildhests"), (15, "Alliance Raids"), (17, "Normal Raids"), (9, "Mentor"), (7, "Frontline"),
    ];

    /// <summary>Gets a value indicating whether the game counts this work by the day.</summary>
    public static bool Counts(Housework work) => (work & (Housework.Roulettes | Housework.SocietyQuests)) != 0;

    /// <summary>Gets the first daily reset after a moment.</summary>
    public static DateTimeOffset After(DateTimeOffset at)
    {
        var reset = new DateTimeOffset(at.UtcDateTime.Date, TimeSpan.Zero).AddHours(Hour);
        return reset > at ? reset : reset.AddDays(1);
    }

    /// <summary>
    /// Decides whether a count is about today. Right after the daily reset the game may still hold yesterday's, so the same
    /// count as before it isn't believed until it changes. Nothing done is always believed.
    /// </summary>
    /// <param name="last">The count before, or null.</param>
    /// <param name="next">The one just read.</param>
    /// <returns>Whether it's about today.</returns>
    public static bool Trust(DayCount? last, DayCount next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return last is null || last.Character != next.Character || next.At < After(last.At)
            || next is { Roulettes.Count: 0, Quests: 0 } || next.Quests != last.Quests || !next.Roulettes.SequenceEqual(last.Roulettes);
    }

    /// <summary>Gets how far a chore the game counts is.</summary>
    /// <param name="chore">A chore of roulettes or society quests.</param>
    /// <param name="count">What the character has done, or null when it isn't known.</param>
    /// <param name="now">The time now.</param>
    /// <returns>How many are done and asked for, and the names of the roulettes that are left, or null when it isn't known.</returns>
    public static (int Done, int Of, IReadOnlyList<string> Left)? Progress(Chore chore, DayCount? count, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(chore);
        if (count is null || now >= After(count.At))
        {
            return null;
        }

        switch (ChoreTicks.WorkOf(chore))
        {
            case Housework.Roulettes when chore.Roulettes is { Count: > 0 } asked:
                var left = Roulettes.Where(r => asked.Contains(r.Id) && !count.Roulettes.Contains(r.Id)).Select(r => r.Name).ToList();
                return (asked.Count - left.Count, asked.Count, left);
            case Housework.SocietyQuests:
                var of = chore.Quests ?? MostQuests;
                return (Math.Min(of, count.Quests), of, []);
            default:
                return null;
        }
    }
}
