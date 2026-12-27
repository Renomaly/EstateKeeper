namespace EstateKeeper.Core.Gardening;

/// <summary>A cross that a seed gets in an empty bed, beside a crop that's already in the ground.</summary>
/// <param name="Planter">The patch.</param>
/// <param name="Bed">The empty bed.</param>
/// <param name="Beside">The bed beside it whose crop decides the cross.</param>
/// <param name="Pair">What the two give.</param>
public sealed record CrossSpot(Planter Planter, Bed Bed, Bed Beside, CrossPair Pair)
{
    /// <summary>Gets the crop beside it that it crosses with.</summary>
    public int Partner => Beside.Crop;
}

/// <summary>
/// What a seed crosses with in an empty bed (Renomaly, 2026-12-26: "Will EstateKeeper suggest other seeds to cross plant with the
/// existing Old World Seeds with the cross result shown?"). A cross is settled when a seed is planted. The game looks at the bed
/// on the right first, then below, above and on the left, and passes over a crop that gives nothing with the seed. A ripe crop
/// counts, a withered one doesn't.
/// </summary>
public static class CrossBeside
{
    /// <summary>Gets the beds beside one in the order the game looks at them, by their numbers.</summary>
    /// <param name="kind">The kind of patch.</param>
    /// <param name="bed">The bed's number, from 1.</param>
    public static IReadOnlyList<int> Order(PlanterKind kind, int bed)
    {
        var beds = Garden.BedsIn(kind);
        if (kind == PlanterKind.Flowerpot || bed < 1 || bed > beds)
        {
            return [];
        }

        var (x, y) = At(kind, bed);
        return [.. from at in new[] { (x + 1, y), (x, y + 1), (x, y - 1), (x - 1, y) }
                   from other in Enumerable.Range(1, beds)
                   where At(kind, other) == at
                   select other];
    }

    /// <summary>Gets whether a crop in a bed counts as a partner, however ripe it is.</summary>
    /// <param name="bed">The bed.</param>
    public static bool Lives(Bed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        return bed is { Look: BedLook.Well or BedLook.Wilting or BedLook.Ready, Crop: > 0 };
    }

    /// <summary>Gets what a seed would cross with in a bed, or null.</summary>
    /// <param name="kind">The kind of patch.</param>
    /// <param name="bed">The bed's number.</param>
    /// <param name="crop">The seed's crop.</param>
    /// <param name="stands">What lives in the patch's beds, by their numbers, or 0.</param>
    /// <param name="table">Which crops give which.</param>
    /// <returns>The bed beside it that decides it, and what the two give.</returns>
    public static (int Bed, CrossPair Pair)? With(PlanterKind kind, int bed, int crop, Func<int, int> stands, CrossTable table)
    {
        ArgumentNullException.ThrowIfNull(stands);
        ArgumentNullException.ThrowIfNull(table);
        foreach (var beside in Order(kind, bed))
        {
            if (stands(beside) is > 0 and var partner && table.Of(partner, crop) is { } pair)
            {
                return (beside, pair);
            }
        }

        return null;
    }

    /// <summary>Gets what a seed would cross with in a bed now, or null.</summary>
    /// <param name="planter">The patch.</param>
    /// <param name="bed">The bed.</param>
    /// <param name="crop">The seed's crop.</param>
    /// <param name="table">Which crops give which.</param>
    /// <param name="gone">Beds whose crops are harvested before that, or null.</param>
    public static CrossSpot? Of(Planter planter, Bed bed, int crop, CrossTable table, IReadOnlySet<Bed>? gone = null)
    {
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(bed);
        return With(planter.Kind, bed.Number, crop, n => Standing(n)?.Crop ?? 0, table) is var (beside, pair) ? new(planter, bed, Standing(beside)!, pair) : null;

        Bed? Standing(int number) => planter.Beds.Find(b => b.Number == number && Lives(b) && gone?.Contains(b) != true);
    }

    // The beds are counted round the patch from the top left: a square of nine without its middle, two rows of three, or a square of four.
    private static (int X, int Y) At(PlanterKind kind, int bed)
    {
        var wide = kind == PlanterKind.Round ? 2 : 3;
        var tall = kind == PlanterKind.Deluxe ? 3 : 2;
        return bed <= wide ? (bed - 1, 0)
            : bed < wide + tall ? (wide - 1, bed - wide)
            : bed < (2 * wide) + tall - 1 ? (wide - 1 - (bed - wide - tall + 1), tall - 1)
            : (0, (2 * wide) + (2 * tall) - 3 - bed);
    }
}
