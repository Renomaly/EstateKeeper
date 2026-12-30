namespace EstateKeeper.Core.Dashboard;

/// <summary>When the player was last in the game, and what their watched plots looked like then. It's kept, so EstateKeeper knows after a restart too.</summary>
public sealed class LastSeen
{
    /// <summary>Gets or sets when that was.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets or sets the watched plots, as they were.</summary>
    public List<WatchSnapshot> Watches { get; set; } = [];
}

/// <summary>A time the player wasn't in the game, for "What changed while I was away?" (Renomaly, 2026-12-27: "All of them!").</summary>
/// <param name="From">When they left.</param>
/// <param name="To">When they came back.</param>
/// <param name="Watches">The watched plots, as they were when the player left.</param>
public sealed record TimeAway(DateTimeOffset From, DateTimeOffset To, IReadOnlyList<WatchSnapshot> Watches)
{
    /// <summary>A shorter break isn't being away: another character, another data centre, or a crash.</summary>
    public static readonly TimeSpan AtLeast = TimeSpan.FromMinutes(15);

    /// <summary>Gets how long it was, as it's said: "40 minutes", "an hour", "14 hours", "three days".</summary>
    public string Words => (To - From) switch
    {
        { TotalMinutes: < 55 } short1 => $"{Math.Max(1, (int)Math.Round(short1.TotalMinutes / 5)) * 5} minutes",
        { TotalMinutes: < 90 } => "an hour",
        { TotalHours: < 47.5 } hours => $"{HeaderWords.Spelled((int)Math.Round(hours.TotalHours))} hours",
        { TotalDays: < 13.5 } days => $"{HeaderWords.Spelled((int)Math.Round(days.TotalDays))} days",
        { TotalDays: < 59.5 } weeks => $"{HeaderWords.Spelled((int)Math.Round(weeks.TotalDays / 7))} weeks",
        var long1 => $"{HeaderWords.Spelled((int)Math.Round(long1.TotalDays / 30.4))} months",
    };

    /// <summary>Gets the time the player was away when they come back, or what it was before when the break was a short one.</summary>
    /// <param name="seen">When they were last seen, or null for never.</param>
    /// <param name="now">Now.</param>
    /// <param name="before">The last time they were away, or null.</param>
    public static TimeAway? Returning(LastSeen? seen, DateTimeOffset now, TimeAway? before) =>
        seen is not null && now - seen.At >= AtLeast ? new(seen.At, now, [.. seen.Watches]) : before;
}
