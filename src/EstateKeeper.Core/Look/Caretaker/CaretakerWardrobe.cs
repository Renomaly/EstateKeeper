namespace EstateKeeper.Core.Look.Caretaker;

/// <summary>
/// Which outfit Caretaker wears. The game says that one of its events runs, but not which one, and every year's has a new
/// number. The time of the year tells them apart: each window here holds that event in every year from 2019 to 2026.
/// </summary>
public sealed class CaretakerWardrobe
{
    // The first day of each window, and the first day after it, in UTC. Heavensturn begins at midnight in Japan.
    private static readonly (CaretakerSeason Season, (int Month, int Day, int Hour) From, (int Month, int Day, int Hour) To)[] Windows =
    [
        (CaretakerSeason.Heavensturn, (1, 1, 0), (1, 21, 0)),
        (CaretakerSeason.Valentiones, (1, 29, 0), (2, 24, 0)),
        (CaretakerSeason.LittleLadies, (2, 24, 0), (3, 23, 0)),
        (CaretakerSeason.Hatching, (3, 23, 0), (4, 30, 0)),
        (CaretakerSeason.Moonfire, (8, 7, 0), (8, 27, 0)),
        (CaretakerSeason.Rising, (8, 27, 0), (9, 19, 0)),
        (CaretakerSeason.AllSaints, (10, 14, 0), (11, 15, 0)),
        (CaretakerSeason.Starlight, (12, 14, 0), (12, 31, 15)),
        (CaretakerSeason.Heavensturn, (12, 31, 15), (13, 1, 0)),
    ];

    private CaretakerSeason seen;

    /// <summary>Gets what to wear.</summary>
    /// <param name="now">What time it is.</param>
    /// <param name="runs">Whether the game says that an event runs. It doesn't say so everywhere, so once is enough for this event.</param>
    public CaretakerSeason At(DateTimeOffset now, bool runs)
    {
        var season = InSeason(now);
        if (runs)
        {
            seen = season;
        }

        return seen == season ? season : CaretakerSeason.None;
    }

    /// <summary>Gets the event that this time of the year belongs to.</summary>
    /// <param name="now">What time it is.</param>
    public static CaretakerSeason InSeason(DateTimeOffset now)
    {
        var (_, month, day) = now.UtcDateTime;
        var at = (month, day, now.UtcDateTime.Hour);
        return Array.Find(Windows, w => at.CompareTo(w.From) >= 0 && at.CompareTo(w.To) < 0).Season;
    }
}
