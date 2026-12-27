using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>
/// The month that a plan without an end is in. It may spend so much gil in each of them, and what it spends counts anew when
/// one begins (Renomaly approved the mock-ups, 2026-12-26). Saved.
/// </summary>
public sealed class CrossMonth
{
    /// <summary>For how long what it harvested is kept one by one. Before that only the number counts.</summary>
    public static readonly TimeSpan Keeps = TimeSpan.FromDays(7 * 14);

    /// <summary>Gets or sets from when on what's spent counts: when the month began, or the plan.</summary>
    public DateTimeOffset From { get; set; }

    /// <summary>Gets or sets when the next month begins.</summary>
    public DateTimeOffset To { get; set; }

    /// <summary>Gets or sets what was spent in the months before it.</summary>
    public long Before { get; set; }

    /// <summary>Gets the month a moment is in.</summary>
    /// <param name="now">The moment.</param>
    /// <param name="zone">The player's time zone.</param>
    public static CrossMonth At(DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = TimeZoneInfo.ConvertTime(now, zone);
        DateTime next = new DateTime(local.Year, local.Month, 1).AddMonths(1);
        return new() { From = now, To = new DateTimeOffset(next, zone.GetUtcOffset(next)).ToUniversalTime() };
    }

    /// <summary>
    /// Begins the next month for a plan when it's time. What the player has for it by then was paid for before, and harvests from
    /// long ago are only kept as a number.
    /// </summary>
    /// <param name="use">The plan.</param>
    /// <param name="spent">What has been spent for it in the month that's over.</param>
    /// <param name="has">How many of an item the player has for it.</param>
    /// <param name="buys">How many seeds of the crops it also crosses are still to be bought.</param>
    /// <param name="now">The time now.</param>
    /// <param name="zone">The player's time zone.</param>
    public static void Turn(CrossUse use, long spent, Func<uint, int> has, IReadOnlyDictionary<int, int> buys, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(has);
        ArgumentNullException.ThrowIfNull(buys);
        var before = (use.Month?.Before ?? 0) + spent;
        use.Month = At(now, zone);
        use.Month.Before = before;
        use.Had = use.Had.Keys.Concat(use.Plantings.SelectMany(p => new[] { Crops.Find(p.Crop)!.Seed, p.Soil })).Concat([Soils.Potting, TendPlan.Fertilizer]).Where(i => i != 0).Distinct()
            .Select(i => (Item: i, Has: has(i))).Where(i => i.Has > 0).ToDictionary(i => i.Item, i => i.Has);
        use.Strategy.Starts = buys.Where(b => b.Value > 0).ToDictionary(b => b.Key, b => b.Value);
        use.Plantings.RemoveAll(p => p.HarvestedAt < now - Keeps);
        use.Trips.RemoveAll(t => t.At < now - Keeps);
    }
}
