namespace EstateKeeper.Core.Gardening;

/// <summary>
/// What the game keeps about one bed or flowerpot: five numbers. In an empty bed the first four are 0. Planting makes the first one
/// the crop's number in the game's own list and the second one 1, and removing the crop makes them 0 again (recorded in the game by
/// DalamudQA, 2026-12-27).
/// </summary>
/// <param name="First">The crop (<see cref="Crop.Id"/>).</param>
/// <param name="Second">How far the crop has grown: 1 once it's planted, and <see cref="Grown"/> when it's ripe.</param>
/// <param name="Third">Not known.</param>
/// <param name="Fourth">Whether the crop wilts: <see cref="Dry"/> while it does, and 0 before that and once it has been watered.</param>
/// <param name="Fifth">
/// Not the bed's own: every patch there has the same one for that bed, 0 for some of them, and it changes by itself (DalamudQA at a
/// real garden, 2026-12-27).
/// </param>
public readonly record struct BedNumbers(int First, int Second = 0, int Third = 0, int Fourth = 0, int Fifth = 0)
{
    /// <summary>
    /// The second number of a ripe crop. In two beds and a flowerpot it was 4 just before the game said that the crop is ready to be
    /// harvested (DalamudQA, 2026-12-29). Aetherphone's developers found the same.
    /// </summary>
    public const int Grown = 4;

    /// <summary>
    /// The fourth number of a wilting crop. In two beds it went from 0 to 1 when they began to wilt, and back to 0 when they were
    /// watered (DalamudQA, 2026-12-30).
    /// </summary>
    public const int Dry = 1;

    /// <summary>Gets a value indicating whether something grows in the bed, or grew there and wasn't removed.</summary>
    public bool Holds => (First, Second, Third, Fourth) != (0, 0, 0, 0);

    /// <summary>Gets what they say about the bed itself.</summary>
    public BedNumbers Own => this with { Fifth = 0 };

    /// <inheritdoc/>
    public override string ToString() => $"{First}/{Second}/{Third}/{Fourth}/{Fifth}";
}

/// <summary>
/// Names a bed's crop by its first number. An update of the game may change that one day, so a bed whose crop is known for sure is
/// held against it. Once they differ, the numbers only tell whether something grows there, and a click tells what.
/// </summary>
public sealed class CropNumber
{
    /// <summary>Gets a value indicating whether the numbers don't name the crop after all.</summary>
    public bool Wrong { get; private set; }

    /// <summary>Gets a value indicating whether the second number doesn't tell a ripe crop after all.</summary>
    public bool RipeWrong { get; private set; }

    /// <summary>Gets a value indicating whether the fourth number doesn't tell a wilting crop after all.</summary>
    public bool WiltWrong { get; private set; }

    /// <summary>Gets the crop that a bed's numbers name, or null when that can't be told.</summary>
    /// <param name="numbers">The numbers.</param>
    public Crop? Of(BedNumbers numbers) => Wrong ? null : Crops.Find(numbers.First);

    /// <summary>A bed holds this crop for sure, because the player has just planted it there or the game named it.</summary>
    /// <param name="numbers">Its numbers.</param>
    /// <param name="crop">The crop.</param>
    public void Check(BedNumbers numbers, Crop crop)
    {
        ArgumentNullException.ThrowIfNull(crop);
        Wrong |= numbers.Holds && numbers.First != crop.Id;
    }

    /// <summary>
    /// Whether a bed's numbers show that its crop is ripe. Any other number only means that the game hasn't said so yet: a flowerpot
    /// had a 3 until the second before its harvest.
    /// </summary>
    /// <param name="numbers">The numbers.</param>
    public bool Ripe(BedNumbers numbers) => !RipeWrong && numbers.Second == BedNumbers.Grown && Of(numbers) is not null;

    /// <summary>The game says that this bed's crop still grows. Numbers that call it ripe can't be trusted from then on.</summary>
    /// <param name="numbers">Its numbers.</param>
    /// <returns>Whether they call it ripe.</returns>
    public bool Grows(BedNumbers numbers)
    {
        var ripe = numbers.Second == BedNumbers.Grown;
        RipeWrong |= ripe;
        return ripe;
    }

    /// <summary>Whether a bed's numbers show that its crop is wilting.</summary>
    /// <param name="numbers">The numbers.</param>
    public bool Wilts(BedNumbers numbers) =>
        !WiltWrong && numbers is { Second: > 0 and < BedNumbers.Grown, Third: 0, Fourth: BedNumbers.Dry } && Of(numbers) is { Wilts: not null };

    /// <summary>
    /// Whether a bed's numbers are those of a growing crop that doesn't wilt. What a dead crop's are hasn't been recorded yet, so this
    /// only counts for one that can't be dead.
    /// </summary>
    /// <param name="numbers">The numbers.</param>
    public bool Thrives(BedNumbers numbers) => !WiltWrong && numbers is { Second: > 0 and < BedNumbers.Grown, Third: 0, Fourth: 0 } && Of(numbers) is not null;

    /// <summary>The game says how this bed's crop does. Numbers that say otherwise can't be trusted from then on.</summary>
    /// <param name="numbers">Its numbers.</param>
    /// <param name="look">What the game says.</param>
    public void Says(BedNumbers numbers, BedLook look) => WiltWrong |= look == BedLook.Well ? Wilts(numbers) : look == BedLook.Wilting && Thrives(numbers);
}

/// <summary>
/// Which bed a thing in the yard is. All of a patch's beds stand at the same place, and only the number that the game keeps for each
/// of them tells them apart (recorded in the game by DalamudQA, 2026-12-27). It also says which plot that is, so it's never written
/// to the log.
/// </summary>
/// <param name="Plot">The plot, from 1.</param>
/// <param name="Slot">The patch's place among the pieces of that plot's yard.</param>
/// <param name="Bed">The bed, from 1.</param>
public readonly record struct BedMark(int Plot, int Slot, int Bed)
{
    /// <summary>Reads that number: from the highest byte on the bed, the plot, both counted from 0, and the patch's place.</summary>
    /// <param name="gimmick">The number.</param>
    public static BedMark Of(uint gimmick) => new((int)((gimmick >> 8) & 0xFFFF) + 1, (int)(gimmick & 0xFF), (int)(gimmick >> 24) + 1);
}

/// <summary>A patch or flowerpot as the game has it.</summary>
/// <param name="Slot">Its place among the pieces of its yard or its rooms. It keeps that as long as it stands there.</param>
/// <param name="Kind">The kind.</param>
/// <param name="Beds">What the game keeps about its beds, in their order, or nothing when it says nothing yet.</param>
public sealed record PatchSeen(int Slot, PlanterKind Kind, IReadOnlyList<BedNumbers> Beds)
{
    /// <summary>Gets a value indicating whether the game has filled the numbers in. While all of them are 0, it may not have.</summary>
    public bool Told => Beds.Any(b => b != default);

    /// <summary>Gets what can be planted in a piece, or null when nothing can.</summary>
    /// <param name="row">The piece in the game's tables (HousingYardObject and HousingFurniture).</param>
    public static PlanterKind? KindOf(uint row) => row switch
    {
        0x20036 => PlanterKind.Round,
        0x20037 => PlanterKind.Oblong,
        0x20038 => PlanterKind.Deluxe,

        // The Riviera, Glade and Oasis flowerpots.
        0x301BB or 0x301BC or 0x301BD => PlanterKind.Flowerpot,
        _ => null,
    };

    /// <summary>Finds the patches or flowerpots among the pieces of a yard or of rooms.</summary>
    /// <param name="pieces">The pieces that the game lists or draws, with their rows in its tables. One can be there twice.</param>
    /// <param name="garden">The garden as EstateKeeper knows it.</param>
    /// <param name="pots">Whether these are rooms, with flowerpots.</param>
    /// <param name="numbers">Gets what the game keeps about the beds of the piece in a place, or null when it keeps nothing.</param>
    public static List<PatchSeen> Among(IEnumerable<(int Slot, uint Row)> pieces, Garden garden, bool pots, Func<int, IReadOnlyList<BedNumbers>?> numbers)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(numbers);
        var all = pieces.DistinctBy(p => p.Slot).ToDictionary(p => p.Slot, p => p.Row);
        List<PatchSeen> found = [.. all.Where(p => Of(p.Value)).Select(p => new PatchSeen(p.Key, KindOf(p.Value)!.Value, numbers(p.Key) ?? []))];

        // The game draws only as many pieces as the player lets it, and its list can leave some out. A patch that it still keeps
        // the beds of stands there all the same.
        foreach (var planter in garden.Planters.Where(p => p.Kind == PlanterKind.Flowerpot == pots))
        {
            if (planter.Slot is { } slot && !all.ContainsKey(slot) && numbers(slot) is { Count: > 0 } beds)
            {
                found.Add(new(slot, planter.Kind, beds));
            }
        }

        return found;

        bool Of(uint row) => KindOf(row) is { } kind && kind == PlanterKind.Flowerpot == pots;
    }
}

/// <summary>Which of the patches that stand there are which of the ones EstateKeeper knows.</summary>
/// <param name="Same">Those that stood there before.</param>
/// <param name="Back">Those that are back from the storeroom.</param>
/// <param name="Swapped">Larger ones in the place of one that EstateKeeper knew there.</param>
/// <param name="New">Those it didn't know.</param>
/// <param name="Gone">What it knew there and doesn't stand there any more.</param>
public sealed record PatchMatch(
    IReadOnlyList<(PatchSeen Seen, Planter Planter)> Same,
    IReadOnlyList<(PatchSeen Seen, Planter Planter)> Back,
    IReadOnlyList<(PatchSeen Seen, Planter Planter)> Swapped,
    IReadOnlyList<PatchSeen> New,
    IReadOnlyList<Planter> Gone)
{
    /// <summary>Finds out.</summary>
    /// <param name="garden">The garden as EstateKeeper knows it.</param>
    /// <param name="seen">What stands there: all of the yard's patches, or all of the rooms' flowerpots.</param>
    /// <param name="pots">Whether they're the flowerpots.</param>
    /// <param name="names">Names a bed's crop by its numbers.</param>
    public static PatchMatch Of(Garden garden, IReadOnlyList<PatchSeen> seen, bool pots, CropNumber names)
    {
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(seen);
        ArgumentNullException.ThrowIfNull(names);
        var left = seen.OrderBy(s => s.Slot).ToList();
        var known = garden.Planters.Where(p => p.Kind == PlanterKind.Flowerpot == pots).ToList();
        List<(PatchSeen, Planter)> same = [], back = [], swapped = [];

        // One in the same place is the same one. One that EstateKeeper only knows from the player has no place yet, and one
        // that was picked up and placed again has another.
        Take(known, same, (s, p) => p.Slot == s.Slot);
        Take(known, same, (s, p) => p.Slot is null && Fits(s, p));
        Take(known, same, (_, p) => p.Slot is null);
        Take(known, same, Fits);

        // Only patches are kept in the storeroom with their crops.
        var stored = pots ? [] : garden.Stored.ToList();
        Take(stored, back, (s, p) => p.Beds.Exists(b => b.Crop != 0) && Fits(s, p));
        Take(known, same, (_, _) => true);
        Take(known, swapped, (s, p) => s.Kind == PlanterKind.Deluxe && p.Kind is PlanterKind.Round or PlanterKind.Oblong, kinds: false);
        Take(stored, back, Fits);

        return new(same, back, swapped, left, known);

        bool Fits(PatchSeen patch, Planter planter) => Grows(patch, planter, names);

        void Take(List<Planter> from, List<(PatchSeen, Planter)> to, Func<PatchSeen, Planter, bool> is_, bool kinds = true)
        {
            foreach (var patch in left.ToList())
            {
                if (from.Find(p => (!kinds || p.Kind == patch.Kind) && is_(patch, p)) is { } planter)
                {
                    to.Add((patch, planter));
                    from.Remove(planter);
                    left.Remove(patch);
                }
            }
        }
    }

    // The same crops grow in it, as far as anybody knows.
    private static bool Grows(PatchSeen seen, Planter planter, CropNumber names) =>
        seen.Beds.Count >= planter.Beds.Count
        && planter.Beds.TrueForAll(b => b.Look == BedLook.Unseen || (b.Look == BedLook.Empty) != seen.Beds[b.Number - 1].Holds
            && (b.Look == BedLook.Empty || b.Crop == 0 || names.Of(seen.Beds[b.Number - 1]) is not { } crop || b.Crop == crop.Id));
}
