namespace EstateKeeper.Core.Asking;

/// <summary>What a "What if?" supposes.</summary>
public enum SupposedKind
{
    /// <summary>More people enter for a plot, or nobody else does.</summary>
    MoreEntries,

    /// <summary>A plot gets so many entries in all.</summary>
    EntriesInAll,

    /// <summary>More of the player's characters enter: for one plot, or each for another one.</summary>
    Characters,

    /// <summary>The player goes for another plot.</summary>
    OtherPlot,

    /// <summary>Crops are fertilised more often, or less.</summary>
    Fertilise,

    /// <summary>The player stays away for some time.</summary>
    Away,

    /// <summary>Nobody waters the garden any more.</summary>
    NoWater,

    /// <summary>Something is crafted and not bought.</summary>
    Craft,

    /// <summary>What a plan grows is bought.</summary>
    BuyInstead,

    /// <summary>So much gil is put aside, again and again.</summary>
    Save,
}

/// <summary>What the player supposes in a "What if?" (Renomaly, 2026-12-27: "All of them!").</summary>
/// <param name="Kind">What it is.</param>
public sealed record Supposed(SupposedKind Kind)
{
    /// <summary>Gets how many there are of it: entries, characters or how often a day, or null when that isn't said.</summary>
    public int? Number { get; init; }

    /// <summary>Gets for how long, or how often: "for five days", "a million a week". Null when that isn't said.</summary>
    public TimeSpan? Time { get; init; }

    /// <summary>Gets the day it lasts until, as in "until Friday", or null.</summary>
    public DayOfWeek? Until { get; init; }

    /// <summary>Gets the date it lasts until, as in "until 15 January", or null.</summary>
    public (int Day, int Month)? UntilDate { get; init; }

    /// <summary>Gets a value indicating whether it's about all there is: every character, or everything on the lists.</summary>
    public bool All { get; init; }

    /// <summary>Gets whether several characters go for the same plot (true) or each for another one (false), or null when that isn't said.</summary>
    public bool? Together { get; init; }

    /// <summary>Gets how long it lasts from a moment on, or null when that isn't said.</summary>
    /// <param name="now">The moment, on the player's clock.</param>
    public TimeSpan? From(DateTime now)
    {
        if (Time is { } time)
        {
            return time;
        }

        if (Until is { } day)
        {
            // "Until Friday" on a Friday is the next one.
            var days = ((int)day - (int)now.DayOfWeek + 7) % 7;
            return TimeSpan.FromDays(days == 0 ? 7 : days);
        }

        if (UntilDate is { } date)
        {
            var year = (date.Month, date.Day).CompareTo((now.Month, now.Day)) > 0 ? now.Year : now.Year + 1;
            return new DateTime(year, date.Month, Math.Min(date.Day, DateTime.DaysInMonth(year, date.Month))) - now.Date;
        }

        return null;
    }
}
