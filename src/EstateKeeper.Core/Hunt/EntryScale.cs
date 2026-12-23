using System.Globalization;

namespace EstateKeeper.Core.Hunt;

/// <summary>A day along the foot of the entry graph.</summary>
/// <param name="Name">Its name, such as "Sat".</param>
/// <param name="From">Where it starts, from 0 at the left to 1 at the right.</param>
/// <param name="To">Where it ends.</param>
public readonly record struct GraphDay(string Name, double From, double To)
{
    /// <summary>Gets the middle of it, where its name stands.</summary>
    public double Middle => (From + To) / 2;
}

/// <summary>The scales of a plot's entry graph: how many entries at the left, and the days of the entry period at the foot.</summary>
/// <param name="Top">The number at the graph's upper edge.</param>
/// <param name="Lines">The numbers that get a line, from 0 up.</param>
public sealed record EntryScale(double Top, IReadOnlyList<int> Lines)
{
    /// <summary>Works out the lines for a graph that reaches up to a number: every 1, 2, 5, 10, 20 and so on, and never more than four.</summary>
    /// <param name="highest">The highest number on the graph.</param>
    public static EntryScale For(double highest)
    {
        // A plot with a single entry shouldn't look as if it were full.
        var top = Math.Max(highest, 4);
        var step = 1;
        for (var i = 0; top / step >= 4; i++)
        {
            step = (i % 3) switch { 0 => 2, 1 => 5, _ => 10 } * (int)Math.Pow(10, i / 3);
        }

        List<int> lines = [];
        for (var line = 0; line <= top; line += step)
        {
            lines.Add(line);
        }

        return new EntryScale(top, lines);
    }

    /// <summary>Gets the player's own days between two times.</summary>
    /// <param name="start">The left end of the graph.</param>
    /// <param name="end">The right end.</param>
    /// <param name="zone">The player's time zone.</param>
    public static IReadOnlyList<GraphDay> Days(DateTimeOffset start, DateTimeOffset end, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        List<GraphDay> days = [];
        var length = (end - start).TotalSeconds;
        for (var from = start; from < end;)
        {
            var local = TimeZoneInfo.ConvertTime(from, zone);
            var midnight = local.Date.AddDays(1);
            var to = new DateTimeOffset(midnight, zone.GetUtcOffset(midnight));

            // A night when the clocks change can put midnight where it was; never stand still.
            to = to <= from ? from.AddDays(1) : to;
            to = to < end ? to : end;
            days.Add(new GraphDay(local.ToString("ddd", CultureInfo.InvariantCulture), (from - start).TotalSeconds / length, (to - start).TotalSeconds / length));
            from = to;
        }

        return days;
    }
}
