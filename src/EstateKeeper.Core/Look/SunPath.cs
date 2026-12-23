using System.Numerics;

namespace EstateKeeper.Core.Look;

/// <summary>
/// Where the sun stands over the sea: it rises on the left when a lottery period starts and sets on the right when it
/// ends. The moon does the same while results are out.
/// </summary>
public static class SunPath
{
    /// <summary>Gets the days marked on the path, as shares of the whole.</summary>
    public static IReadOnlyList<float> Marks(TimeSpan period)
    {
        var days = Math.Max(1, (int)Math.Round(period.TotalDays));
        return [.. Enumerable.Range(0, days + 1).Select(d => d / (float)days)];
    }

    /// <summary>Gets a point on the arc.</summary>
    /// <param name="share">How much of the period has gone, 0 to 1.</param>
    /// <param name="width">The picture's width.</param>
    /// <param name="top">Where the arc is highest.</param>
    /// <param name="foot">Where it starts and ends.</param>
    /// <param name="inset">The room left beside it.</param>
    public static Vector2 Point(float share, float width, float top, float foot, float inset) =>
        new(inset + ((width - (2 * inset)) * share), foot - (4 * (foot - top) * share * (1 - share)));
}

/// <summary>The light on a home's picture. Saved as a number, so new choices go at the end.</summary>
public enum PictureLight
{
    /// <summary>Day and night as they come and go in Eorzea.</summary>
    EorzeaTime,

    /// <summary>Always by day.</summary>
    Day,

    /// <summary>Always by night.</summary>
    Night,
}

/// <summary>Eorzea's clock: a day there takes 70 minutes here.</summary>
public static class EorzeaTime
{
    private const double SecondsPerHour = 175;

    /// <summary>Gets the hour in Eorzea, from 0 up to 24.</summary>
    public static double HourAt(DateTimeOffset now) => now.ToUnixTimeMilliseconds() / 1000d / SecondsPerHour % 24;

    /// <summary>Gets whether it's night in Eorzea, from six in the evening until six in the morning.</summary>
    public static bool IsNight(DateTimeOffset now) => HourAt(now) is < 6 or >= 18;

    /// <summary>Gets whether a home's picture shows it by night.</summary>
    public static bool IsNight(PictureLight light, DateTimeOffset now) => light switch
    {
        PictureLight.Day => false,
        PictureLight.Night => true,
        _ => IsNight(now),
    };
}
