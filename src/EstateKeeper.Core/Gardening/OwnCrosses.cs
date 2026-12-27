namespace EstateKeeper.Core.Gardening;

/// <summary>
/// The order in which a patch outside the plans is planted when the player chose crosses for its beds (<see cref="Bed.ThenGives"/>).
/// A cross needs its partner in the ground when the seed goes in. So a ripe crop is left standing until the beds beside it have
/// been planted, and of two crops that are ripe together one is harvested and planted again before the other.
/// </summary>
internal sealed class OwnCrosses
{
    private readonly Planter planter;
    private readonly Garden garden;
    private readonly CrossTable table;
    private readonly Dictionary<int, int> stands;
    private readonly HashSet<Bed> after = [];
    private readonly List<(Bed Bed, Crop Crop, uint Soil)> first = [];
    private readonly List<(Bed Bed, Crop Crop, uint Soil)> second = [];
    private readonly HashSet<Bed> crossing;

    private OwnCrosses(Planter planter, Garden garden, Func<Bed, bool> ripe, Func<Bed, bool> free, Func<uint, int> left, CrossTable table)
    {
        (this.planter, this.garden, this.table) = (planter, garden, table);
        stands = planter.Beds.ToDictionary(b => b.Number, b => CrossBeside.Lives(b) ? b.Crop : 0);

        // What there's enough for, in the order of the beds. The others wait for their supplies.
        Dictionary<uint, int> takes = [];
        crossing = [.. planter.Beds.Where(b => garden.NextIn(b) is { Crop: not null, Gives: > 0 } && (free(b) || ripe(b))).OrderBy(b => b.Number)];
        var wants = crossing.Where(b => garden.NextIn(b) is var next && Take(next.Crop!.Seed, next.Soil)).ToList();
        if (wants.Count == 0)
        {
            return;
        }

        // The empty beds come first, beside what stands there.
        var empty = wants.Where(b => !ripe(b)).ToList();
        Fill(empty, ripe);

        // Then one of the ripe crops. The other one stays for it, if it's what they cross with.
        if (wants.Find(b => ripe(b) && !after.Contains(b)) is { } lead)
        {
            var again = wants.Where(b => ripe(b) && !after.Contains(b) && b.Crop == lead.Crop).ToList();
            again.ForEach(b => stands[b.Number] = 0);
            Fill(again, ripe);
            empty.AddRange(again);
            after.UnionWith(wants.Where(b => ripe(b) && b.Crop != lead.Crop));
        }

        // With no partner left in the patch, one seed goes in alone, so that those after it have one.
        while (empty.Find(b => empty.Exists(o => o != b && Crosses(o, b))) is { } alone)
        {
            var next = garden.NextIn(alone);
            Plant(first, alone, left(Soils.Potting) - takes.GetValueOrDefault(Soils.Potting) > 0 ? Soils.Potting : next.Soil);
            empty.Remove(alone);
            Fill(empty, ripe);
        }

        // Last come those that stood by. What's beside them grows again by then.
        foreach (var bed in after)
        {
            stands[bed.Number] = 0;
        }

        foreach (var bed in wants.Where(after.Contains))
        {
            if (Partner(bed) is not null)
            {
                Plant(second, bed, garden.NextIn(bed).Soil);
            }
        }

        bool Take(uint seed, uint soil)
        {
            if (left(seed) <= takes.GetValueOrDefault(seed) || left(soil) <= takes.GetValueOrDefault(soil))
            {
                return false;
            }

            takes[seed] = takes.GetValueOrDefault(seed) + 1;
            takes[soil] = takes.GetValueOrDefault(soil) + 1;
            return true;
        }
    }

    /// <summary>Gets the ripe beds that are harvested once those beside them have been planted.</summary>
    public IReadOnlySet<Bed> After => after;

    /// <summary>Gets the beds that are planted for a cross before that, in order.</summary>
    public IReadOnlyList<(Bed Bed, Crop Crop, uint Soil)> First => first;

    /// <summary>Gets the beds that are planted for a cross after that.</summary>
    public IReadOnlyList<(Bed Bed, Crop Crop, uint Soil)> Second => second;

    /// <summary>Gets whether a bed is meant for a cross. When it's in neither list, it waits for its partner or its supplies.</summary>
    /// <param name="bed">The bed.</param>
    public bool Has(Bed bed) => crossing.Contains(bed);

    /// <summary>Works it out for one patch.</summary>
    /// <param name="planter">The patch.</param>
    /// <param name="garden">Its garden.</param>
    /// <param name="ripe">Whether a bed's crop is harvested now.</param>
    /// <param name="free">Whether a bed is empty and may be used.</param>
    /// <param name="left">How many of an item there are for these beds.</param>
    /// <param name="table">Which crops give which.</param>
    public static OwnCrosses Of(Planter planter, Garden garden, Func<Bed, bool> ripe, Func<Bed, bool> free, Func<uint, int> left, CrossTable table) => new(planter, garden, ripe, free, left, table);

    // Plants those of some beds that give what they're meant to, one after the other.
    private void Fill(List<Bed> beds, Func<Bed, bool> ripe)
    {
        foreach (var bed in beds.ToList())
        {
            if (Partner(bed) is not { } partner)
            {
                continue;
            }

            if (ripe(partner) && stands[partner.Number] == partner.Crop && first.TrueForAll(f => f.Bed != partner))
            {
                after.Add(partner);
            }

            Plant(first, bed, garden.NextIn(bed).Soil);
            beds.Remove(bed);
        }
    }

    // The bed whose crop gives with this one's what it's meant to give, as the game picks it.
    private Bed? Partner(Bed bed)
    {
        var next = garden.NextIn(bed);
        return CrossBeside.With(planter.Kind, bed.Number, next.Crop!.Id, n => stands.GetValueOrDefault(n), table) is var (beside, pair) && pair.Gives.Contains(next.Gives) ? planter.Beds.Find(b => b.Number == beside) : null;
    }

    // Whether a bed would get its cross if only another one had its crop.
    private bool Crosses(Bed bed, Bed other) =>
        Garden.Beside(planter.Kind, bed.Number).Contains(other.Number) && garden.NextIn(bed) is var next && table.Of(next.Crop!.Id, garden.NextIn(other).Crop!.Id)?.Gives.Contains(next.Gives) == true;

    private void Plant(List<(Bed, Crop, uint)> turn, Bed bed, uint soil)
    {
        var crop = garden.NextIn(bed).Crop!;
        turn.Add((bed, crop, soil));
        stands[bed.Number] = crop.Id;
    }
}
