using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>How much of the time something grew at one home.</summary>
/// <param name="Home">The home.</param>
/// <param name="Beds">How many beds its patches have.</param>
/// <param name="Pots">How many flowerpots stand there.</param>
/// <param name="Known">For how long its beds have been known, each one's time added up.</param>
/// <param name="Grew">For how much of that something was growing.</param>
public sealed record HomeSpace(Estate Home, int Beds, int Pots, TimeSpan Known, TimeSpan Grew)
{
    /// <summary>Gets how many harvests were seen.</summary>
    public int Harvests { get; init; }

    /// <summary>Gets how long ripe crops waited until they were harvested, all of them added up, with those that are still waiting.</summary>
    public TimeSpan Waited { get; init; }

    /// <summary>Gets how many crops those are.</summary>
    public int Waits { get; init; }

    /// <summary>Gets how many more crops could have grown in that time, had they been harvested within half a day. Flowers aren't counted: they're ready in a day, and wanted now and then.</summary>
    public double More { get; init; }

    /// <summary>Gets how much of the time something grew, from 0 to 1.</summary>
    public double Share => Known <= TimeSpan.Zero ? 0 : Grew / Known;

    /// <summary>Gets how long a ripe crop waited on average.</summary>
    public TimeSpan Wait => Waits == 0 ? TimeSpan.Zero : Waited / Waits;
}

/// <summary>
/// How well the player's beds and flowerpots were used of late (the Guide Renomaly approved, 2026-12-26). A bed counts while
/// something is growing in it. A ripe crop that waits doesn't: the bed could be growing the next one.
/// </summary>
/// <param name="Homes">The homes with a garden, the best used in front.</param>
/// <param name="Days">Over how many days that is.</param>
public sealed record GardenSpace(IReadOnlyList<HomeSpace> Homes, int Days)
{
    /// <summary>How far back it looks at the most.</summary>
    public const int DaysAtMost = 30;

    /// <summary>A home whose beds have been known for less than this says nothing yet.</summary>
    public const int DaysAtLeast = 3;

    // Nobody stands beside a crop when it gets ripe. Someone who's told comes by about this much later.
    private static readonly TimeSpan ComesBy = TimeSpan.FromHours(12);

    /// <summary>Gets how much of the time something grew in all of them, from 0 to 1.</summary>
    public double Share => Homes.Sum(h => h.Known.TotalHours) is > 0 and var known ? Homes.Sum(h => h.Grew.TotalHours) / known : 0;

    /// <summary>Works it out from what was harvested and what grows now.</summary>
    /// <param name="homes">The player's homes, and those shared with them.</param>
    /// <param name="log">What their harvests gave, or null.</param>
    /// <param name="now">The time now.</param>
    public static GardenSpace Of(IEnumerable<Estate> homes, HarvestLog? log, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(homes);
        var from = now.AddDays(-DaysAtMost);
        List<HomeSpace> all = [];
        var longest = TimeSpan.Zero;
        foreach (var home in homes)
        {
            if (home.Garden is not { Planters.Count: > 0 } garden)
            {
                continue;
            }

            var harvests = (log?.Latest ?? []).Where(h => h.Home == home.Id && h.At > from).ToList();
            HomeSpace space = new(home, garden.Planters.Where(p => p.Kind != PlanterKind.Flowerpot).Sum(p => p.Beds.Count), garden.Planters.Count(p => p.Kind == PlanterKind.Flowerpot), TimeSpan.Zero, TimeSpan.Zero);
            var known = TimeSpan.Zero;
            foreach (var (planter, bed) in garden.Planters.SelectMany(p => p.Beds.Select(b => (p, b))))
            {
                var gave = harvests.Where(h => h.Place == planter.Place).SelectMany(h => h.Each).Where(e => e.Bed == bed.Number).ToList();
                var grown = Grown(home.Id, planter, bed, gave, log, now);
                var since = grown.Select(g => (DateTimeOffset?)g.From).Append(bed.EmptySince).Append(bed.SeenAt).Append(bed.Had?.GoneAt).Min();
                if (since is not { } first || first >= now)
                {
                    continue;
                }

                first = first < from ? from : first;
                known = known < now - first ? now - first : known;
                space = space with { Known = space.Known + (now - first), Grew = space.Grew + Covered(grown, first, now) };
                List<(TimeSpan Waited, Crop Crop)> waits = [.. gave.Where(e => e.ReadyAt is not null && Crops.Find(e.Crop) is not null).Select(e => (e.At - e.ReadyAt!.Value, Crops.Find(e.Crop)!))];
                if (bed is { Stays: false, Growing: { } ripe, ReadyAt: { } ready, Look: not (BedLook.Dead or BedLook.Empty) } && ready < now)
                {
                    waits.Add((now - (ready < from ? from : ready), ripe));
                }

                waits.RemoveAll(w => w.Waited < TimeSpan.Zero);
                space = space with
                {
                    Harvests = space.Harvests + gave.Count,
                    Waits = space.Waits + waits.Count,
                    Waited = space.Waited + TimeSpan.FromHours(waits.Sum(w => w.Waited.TotalHours)),
                    More = space.More + waits.Where(w => !w.Crop.PotOnly && w.Waited > ComesBy).Sum(w => (w.Waited - ComesBy) / w.Crop.Grows),
                };
            }

            if (known.TotalDays >= DaysAtLeast)
            {
                all.Add(space);
                longest = longest < known ? known : longest;
            }
        }

        return new([.. all.OrderByDescending(h => Math.Round(h.Share, 2)).ThenByDescending(h => h.Beds + h.Pots)], (int)Math.Round(longest.TotalDays));
    }

    // When something was growing in a bed: until it was ripe, died or was gone.
    private static List<(DateTimeOffset From, DateTimeOffset To)> Grown(Guid home, Planter planter, Bed bed, List<BedHarvest> gave, HarvestLog? log, DateTimeOffset now)
    {
        List<(DateTimeOffset From, DateTimeOffset To)> all = [];
        foreach (var each in gave)
        {
            var ripe = each.ReadyAt is { } ready && ready < each.At ? ready : each.At;
            all.Add((each.PlantedAt ?? ripe - (Crops.Find(each.Crop)?.Grows ?? TimeSpan.Zero), ripe));
        }

        if (bed.Growing is { } crop && bed.Look != BedLook.Empty && (bed.PlantedAt ?? bed.ReadyAt - crop.Grows) is { } planted)
        {
            var gone = bed.Look == BedLook.Dead ? (bed.WiltingFrom + BedReading.DiesAfter) ?? bed.LookedAt : null;
            all.Add((planted, new[] { now, bed.ReadyAt, gone }.Min()!.Value));
        }

        // One that was removed or died grew as well. One that was harvested is among them already.
        if (bed.Had is { PlantedAt: { } had } past && log?.LastOf(home, planter, bed.Number) is var last && !(last is not null && (last.At - past.GoneAt).Duration() <= HarvestLog.SameVisit))
        {
            all.Add((had, past.GoneAt));
        }

        return all;
    }

    // How much of a time is covered. Two of them may overlap, when nobody knows exactly when one was planted.
    private static TimeSpan Covered(IEnumerable<(DateTimeOffset From, DateTimeOffset To)> parts, DateTimeOffset from, DateTimeOffset to)
    {
        var (sum, at) = (TimeSpan.Zero, from);
        foreach (var (start, end) in parts.OrderBy(p => p.From))
        {
            var (begin, over) = (start > at ? start : at, end < to ? end : to);
            if (over > begin)
            {
                (sum, at) = (sum + (over - begin), over);
            }
        }

        return sum;
    }
}
