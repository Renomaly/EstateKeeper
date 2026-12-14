namespace EstateKeeper.Core.Money;

/// <summary>How much gil a goal had on one day.</summary>
public sealed class GoalProgressPoint
{
    /// <summary>Gets or sets the day (UTC midnight).</summary>
    public DateTimeOffset Day { get; set; }

    /// <summary>Gets or sets the spendable gil the goal had that day.</summary>
    public long Available { get; set; }
}

/// <summary>
/// "At your last 30 days' pace, about 12 days" (Renomaly approved overview-round2-concept.png, 2026-12-14): how long a
/// goal takes at the rate its gil has grown. Only from real history: at least a week of it, and only while growing.
/// </summary>
public static class GoalPace
{
    /// <summary>The window the pace is measured over.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(30);

    /// <summary>The least history that gives a pace.</summary>
    public static readonly TimeSpan MinimumHistory = TimeSpan.FromDays(7);

    private const int Kept = 90;

    /// <summary>Records today's gil, replacing an earlier reading from the same day. Returns true when a day was added.</summary>
    public static bool Record(List<GoalProgressPoint> points, long available, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(points);
        var day = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        if (points.Count > 0 && points[^1].Day == day)
        {
            points[^1].Available = available;
            return false;
        }

        points.Add(new GoalProgressPoint { Day = day, Available = available });
        if (points.Count > Kept)
        {
            points.RemoveRange(0, points.Count - Kept);
        }

        return true;
    }

    /// <summary>
    /// Gets the days until <paramref name="shortfall"/> is covered at the last 30 days' pace, or null when it can't be
    /// told: nothing short, under a week of history, gil not growing, or more than ten years away.
    /// </summary>
    public static int? DaysToGo(IReadOnlyList<GoalProgressPoint> points, long shortfall, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (shortfall <= 0)
        {
            return null;
        }

        var recent = points.Where(p => p.Day >= now - Window).OrderBy(p => p.Day).ToList();
        if (recent.Count < 2)
        {
            return null;
        }

        var span = recent[^1].Day - recent[0].Day;
        if (span < MinimumHistory)
        {
            return null;
        }

        var perDay = (recent[^1].Available - recent[0].Available) / span.TotalDays;
        if (perDay <= 0)
        {
            return null;
        }

        var days = Math.Ceiling(shortfall / perDay);
        return days > 3650 ? null : (int)days;
    }
}
