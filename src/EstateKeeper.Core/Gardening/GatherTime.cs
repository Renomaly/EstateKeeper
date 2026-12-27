using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Core.Gardening;

/// <summary>When a gathering spot is there. Those of the best soils and some seeds only appear for a few hours of the game's day.</summary>
/// <param name="From">The hour of the game's day.</param>
/// <param name="Hours">For how many of its hours.</param>
public sealed record GatherTime(int From, int Hours)
{
    /// <summary>How long an hour of the game's day takes.</summary>
    public static readonly TimeSpan Hour = TimeSpan.FromSeconds(175);

    /// <summary>Gets the hour of the game's day.</summary>
    /// <param name="now">The time now.</param>
    public static int HourAt(DateTimeOffset now) => (int)(now.ToUnixTimeSeconds() / (long)Hour.TotalSeconds % 24);

    /// <summary>Gets whether the spot is there.</summary>
    /// <param name="now">The time now.</param>
    public bool IsUp(DateTimeOffset now) => (HourAt(now) - From + 24) % 24 < Hours;

    /// <summary>Gets a spot's times from the game's table, or none for one that's always there.</summary>
    /// <param name="starts">When it appears, as in 1300, or 65535 for never.</param>
    /// <param name="lasts">For how long, as in 300. In that table 160 stands for two hours.</param>
    public static IReadOnlyList<GatherTime> Of(IEnumerable<ushort> starts, IEnumerable<ushort> lasts) =>
        [.. starts.Zip(lasts).Where(t => t.First <= 2400 && t.Second > 0).Select(t => new GatherTime(t.First / 100 % 24, t.Second == 160 ? 2 : t.Second / 100))];

    /// <summary>Gets what a player who has something gathered should know about when that's possible, or nothing.</summary>
    /// <param name="kinds">What's gathered: the item, what the game calls it, and its times.</param>
    public static string Say(IReadOnlyList<(uint Item, string Name, IReadOnlyList<GatherTime> Times)> kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        var rare = kinds.Where(k => k.Times.Count > 0).ToList();
        if (rare is not [var one])
        {
            return rare.Count == 0 ? string.Empty : $"{HeaderWords.Capital(HeaderWords.Spelled(rare.Count))} of them appear only for a few minutes at a time.";
        }

        var soil = Soils.All.Contains(one.Item);
        var (minutes, every) = (Math.Round(one.Times[0].Hours * Hour.TotalMinutes), Math.Round(24 * Hour.TotalMinutes / one.Times.Count));
        return $"{(soil ? "The topsoil appears" : $"{one.Name} appear")} for {minutes} minutes every {every}.";
    }
}
