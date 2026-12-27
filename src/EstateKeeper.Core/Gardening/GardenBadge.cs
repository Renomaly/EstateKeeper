using System.Globalization;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Gardening;

/// <summary>
/// What stands on the garden button's corner (Renomaly approved the mock-up, 2026-12-25): the time that's left when a crop
/// is about to die, else how many are to be watered, else how many are ready. Nothing when all is well.
/// </summary>
/// <param name="Words">The words, such as "38m" or "4".</param>
/// <param name="Tone">What they mean: lost, attention or good.</param>
public sealed record GardenBadge(string Words, Tone Tone)
{
    /// <summary>Gets the badge for one or more gardens, or null.</summary>
    /// <param name="gardens">What there is to say about them.</param>
    /// <param name="now">The time now.</param>
    public static GardenBadge? Of(IEnumerable<GardenPage> gardens, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(gardens);
        var counts = gardens.Select(g => g.Counts).ToList();
        if (counts.Any(c => c.Wilting > 0))
        {
            var left = counts.Min(c => c.NextDiesAt) - now;
            return new(left > TimeSpan.Zero ? PlaceNotes.Left(left.Value) : "!", Tone.Lost);
        }

        var (water, ready) = (counts.Sum(c => c.ToWater), counts.Sum(c => c.Ready));
        return water > 0 ? new(Figure(water), Tone.Attention) : ready > 0 ? new(Figure(ready), Tone.Good) : null;
    }

    private static string Figure(int count) => count.ToString("N0", CultureInfo.InvariantCulture);
}
