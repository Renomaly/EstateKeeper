using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>One bed of a planting guide.</summary>
/// <param name="Number">The bed's number.</param>
/// <param name="Crop">The crop it gets.</param>
/// <param name="Soil">The soil item it stays in.</param>
/// <param name="Twice">Whether a temporary seed goes in first, so that the others have something to cross with.</param>
public sealed record GuideBed(int Number, Crop Crop, uint Soil, bool Twice)
{
    /// <summary>Gets the flowerpot it's about, whose number it then has, or null for a bed of a patch.</summary>
    public Planter? Pot { get; init; }
}

/// <summary>A seed or a soil of a planting guide.</summary>
/// <param name="Item">The item.</param>
/// <param name="Crop">The crop, when it's a seed.</param>
/// <param name="Beds">Where it goes, such as "beds 1, 3, 5, 7".</param>
/// <param name="Takes">How many it takes.</param>
public sealed record GuideLine(uint Item, Crop? Crop, string Beds, int Takes);

/// <summary>
/// What goes into which bed of a patch, in the order it's planted, for players who plant themselves (Renomaly approved the
/// mock-up, 2026-12-26). Beds that are planted in another order may have nothing beside them to cross with. The flowerpots
/// of a home are in one guide.
/// </summary>
public sealed class PlantGuide
{
    private PlantGuide(Planter planter, IReadOnlyList<GuideBed> beds, IReadOnlyList<int> pulled) => (Planter, Beds, Pulls) = (planter, beds, pulled);

    /// <summary>Gets the patch, or the first of the flowerpots.</summary>
    public Planter Planter { get; }

    /// <summary>Gets a value indicating whether it's about flowerpots.</summary>
    public bool Pots => Planter.Kind == PlanterKind.Flowerpot;

    /// <summary>Gets the patch or the flowerpots that are planted.</summary>
    public IReadOnlyList<Planter> Planters => Pots ? [.. Beds.Select(b => b.Pot!)] : [Planter];

    /// <summary>Gets the beds that are planted.</summary>
    public IReadOnlyList<Bed> Places => Pots ? [.. Beds.Select(b => b.Pot!.Beds[0])] : [.. Planter.Beds.Where(b => Beds.Any(g => g.Number == b.Number))];

    /// <summary>Gets its beds, in the order they're planted.</summary>
    public IReadOnlyList<GuideBed> Beds { get; }

    /// <summary>Gets the beds with a seed in them that was only there for the others, and comes out first.</summary>
    public IReadOnlyList<int> Pulls { get; }

    /// <summary>Gets the line over it, such as "Plant in this order, 1 to 8".</summary>
    public string Title
    {
        get
        {
            List<int> order = [.. Beds.Select(b => b.Number)];
            return order.Count == 1 || Pots ? $"Plant {Named(order)}"
                : Beds.All(b => b.Crop == Beds[0].Crop) ? $"Plant {Named(order)}"
                : order.Count > 2 && Runs(order) ? $"Plant in this order, {order[0]} to {order[^1]}"
                : $"Plant in this order: {string.Join(", ", order)}";
        }
    }

    /// <summary>Gets the seeds, and then the soils, with the beds they go into.</summary>
    public IReadOnlyList<GuideLine> Lines =>
    [
        .. Beds.GroupBy(b => b.Crop).Select(g => new GuideLine(g.Key.Seed, g.Key, Named([.. g.Select(b => b.Number)]), g.Count() + g.Count(b => b.Twice))),
        .. Beds.Where(b => b.Twice).Select(b => (b.Number, Soil: Soils.Potting, First: true)).Concat(Beds.Select(b => (b.Number, b.Soil, First: false)))
            .GroupBy(b => b.Soil).OrderBy(g => g.Key == Soils.Potting ? 0 : 1)
            .Select(g => new GuideLine(g.Key, null, Named([.. g.Select(b => b.Number)]) + (g.All(b => b.First) ? " at first" : string.Empty), g.Count())),
    ];

    /// <summary>Gets what else there is to know, or nothing.</summary>
    public string Note
    {
        get
        {
            List<int> twice = [.. Beds.Where(b => b.Twice).Select(b => b.Number)];
            return Pulls.Count > 0 ? $"First pull out what's in {Listed(Pulls)}. It was only there for the beds beside it."
                : twice.Count == 0 ? string.Empty
                : $"{(twice.Count == 1 ? $"Bed {twice[0]} is" : $"Beds {GoalWords.Listed([.. twice.Select(b => $"{b}")])} are")} planted twice: once the others are done, pull {(twice.Count == 1 ? "its seed" : "their seeds")} out and plant {(twice.Count == 1 ? "it" : "them")} again.";
        }
    }

    /// <summary>Makes the guide for a patch, or null when there's nothing to plant in it.</summary>
    /// <param name="planter">The patch.</param>
    /// <param name="steps">What there is to do.</param>
    public static PlantGuide? Of(Planter planter, IReadOnlyList<TendStep> steps)
    {
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(steps);
        List<TendStep> own = [.. steps.Where(s => s.Planter == planter)];
        var lent = own.Where(s => s.Job == TendJob.Lend).Select(s => s.Bed).ToHashSet();
        var plants = own.Where(s => s is { Job: TendJob.Plant, Crop: not null }).ToDictionary(s => s.Bed);
        List<GuideBed> beds = [.. own.Where(s => s.Job is TendJob.Plant or TendJob.Lend).Select(s => s.Bed).Distinct().Where(plants.ContainsKey).Select(b => new GuideBed(b.Number, plants[b].Crop!, plants[b].Soil, lent.Contains(b)))];
        return beds.Count == 0 ? null : new(planter, planter.Kind == PlanterKind.Flowerpot ? [.. beds.Select(b => b with { Number = planter.Number, Pot = planter })] : beds, [.. own.Where(s => s.Job == TendJob.Remove && !lent.Contains(s.Bed)).Select(s => s.Bed.Number)]);
    }

    /// <summary>Makes one guide of a home's flowerpots, as far as there are seeds and soils for them, or null.</summary>
    /// <param name="pots">The guides of the single flowerpots.</param>
    /// <param name="held">How many of an item the player has or gets.</param>
    public static PlantGuide? Of(IEnumerable<PlantGuide> pots, Func<uint, int> held)
    {
        ArgumentNullException.ThrowIfNull(pots);
        PlantGuide? all = null;
        foreach (var pot in pots.OrderBy(p => p.Planter.Number))
        {
            PlantGuide more = new((all ?? pot).Planter, [.. all?.Beds ?? [], .. pot.Beds], []);
            all = more.Missing(held).Count == 0 ? more : all;
        }

        return all;
    }

    /// <summary>Gets the seeds and soils that aren't there for it, and how many.</summary>
    /// <param name="held">How many of an item the player has.</param>
    public IReadOnlyList<(uint Item, int Count)> Missing(Func<uint, int> held)
    {
        ArgumentNullException.ThrowIfNull(held);
        return [.. Lines.Select(l => (l.Item, Count: l.Takes - held(l.Item))).Where(m => m.Count > 0)];
    }

    /// <summary>The player says that all of it is planted, because EstateKeeper didn't see it.</summary>
    /// <param name="now">The time now.</param>
    public void Mark(DateTimeOffset now)
    {
        foreach (var bed in Beds)
        {
            Plant(bed, bed.Twice ? Soils.Potting : bed.Soil);
        }

        foreach (var bed in Beds.Where(b => b.Twice))
        {
            Plant(bed, bed.Soil);
        }

        void Plant(GuideBed bed, uint soil)
        {
            var (planter, number) = bed.Pot is { } pot ? (pot, pot.Beds[0].Number) : (Planter, bed.Number);
            if (planter.Beds.Find(b => b.Number == number) is { Look: not BedLook.Empty } stands)
            {
                stands.Clear(now);
            }

            planter.Plant(number, bed.Crop, soil, now);
        }
    }

    // "bed 1", "beds 1, 3, 5, 7", "beds 2 to 8" or "flowerpots 1 to 4".
    private string Named(IReadOnlyList<int> beds)
    {
        List<int> order = [.. beds.Order()];
        var bed = Pots ? "flowerpot" : "bed";
        return order.Count == 1 ? $"{bed} {order[0]}" : order.Count > 2 && Runs(order) ? $"{bed}s {order[0]} to {order[^1]}" : $"{bed}s {string.Join(", ", order)}";
    }

    private static string Listed(IReadOnlyList<int> beds) => $"{(beds.Count == 1 ? "bed" : "beds")} {GoalWords.Listed([.. beds.Select(b => $"{b}")])}";

    private static bool Runs(IReadOnlyList<int> beds) => Enumerable.Range(1, beds.Count - 1).All(i => beds[i] == beds[i - 1] + 1);
}
