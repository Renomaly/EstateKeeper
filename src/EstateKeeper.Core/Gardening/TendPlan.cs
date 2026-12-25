using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>When automatic gardening starts. Saved as numbers: never renumber them.</summary>
public enum TendStart
{
    /// <summary>When the player presses Tend the garden.</summary>
    OnPress = 0,

    /// <summary>As soon as the player is in the yard.</summary>
    InYard = 1,
}

/// <summary>What is done to a bed.</summary>
public enum TendJob
{
    /// <summary>It's watered.</summary>
    Water,

    /// <summary>It's harvested.</summary>
    Harvest,

    /// <summary>A crop is planted in it.</summary>
    Plant,

    /// <summary>It gets fertilizer.</summary>
    Fertilize,
}

/// <summary>What the player lets EstateKeeper do in the garden.</summary>
/// <param name="Water">Water every crop that would wilt before it's ready.</param>
/// <param name="Harvest">Harvest every crop that's ready.</param>
/// <param name="Plant">Plant the crop they chose in free beds, with what's in their bags.</param>
/// <param name="Fertilize">Fertilize with what's in the player's bags.</param>
public sealed record TendChoices(bool Water, bool Harvest, bool Plant, bool Fertilize);

/// <summary>One thing to do to one bed.</summary>
/// <param name="Planter">Its patch or flowerpot.</param>
/// <param name="Bed">The bed.</param>
/// <param name="Job">What to do.</param>
/// <param name="Crop">The crop in it when the work was planned, or the one to plant. Null when it isn't known.</param>
/// <param name="Soil">The soil item to plant it in.</param>
public sealed record TendStep(Planter Planter, Bed Bed, TendJob Job, Crop? Crop, uint Soil = 0)
{
    /// <summary>Gets a value indicating whether it's a flowerpot.</summary>
    public bool Pot => Planter.Kind == PlanterKind.Flowerpot;
}

/// <summary>
/// What there is to do where the player stands, in the order it's done: the crop closest to dying first. It never removes
/// a crop (Renomaly approved the plan, 2026-12-24).
/// </summary>
public static class TendPlan
{
    /// <summary>The fertilizer it uses, as an item: Fish Meal.</summary>
    public const uint Fertilizer = 7767;

    // A crop that was watered a moment ago isn't watered again.
    private static readonly TimeSpan JustWatered = TimeSpan.FromHours(1);

    /// <summary>Plans the work.</summary>
    /// <param name="garden">The garden.</param>
    /// <param name="indoors">Whether the player is inside, with the flowerpots, and not in the yard with the patches.</param>
    /// <param name="choices">What the player allows.</param>
    /// <param name="fertilizer">How many fertilizers are in the player's bags.</param>
    /// <param name="now">The time now.</param>
    /// <param name="planting">What the free beds get, or null for nothing.</param>
    /// <param name="crosses">What a crossbreeding plan has planted there, or null when none uses the garden.</param>
    public static IReadOnlyList<TendStep> For(Garden garden, bool indoors, TendChoices choices, int fertilizer, DateTimeOffset now, Planting? planting = null, CrossTending? crosses = null)
    {
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(choices);
        var beds = garden.Planters
            .Where(p => p.Kind == PlanterKind.Flowerpot == indoors)
            .SelectMany(p => p.Beds.Select(b => (Planter: p, Bed: b, Reading: BedReading.Of(b, now))))
            .ToList();
        List<TendStep> steps = [];
        if (choices.Water)
        {
            // What wilts first, by when it dies. The rest patch by patch, to walk less.
            steps.AddRange(beds
                .Where(b => Thirsty(b.Bed, b.Reading, now))
                .OrderBy(b => b.Reading.State switch { BedState.Wilting => 0, BedState.WaterSoon => 1, BedState.Growing => 2, _ => 3 })
                .ThenBy(b => b.Reading.State == BedState.Wilting ? b.Reading.DiesAt ?? DateTimeOffset.MinValue : DateTimeOffset.MaxValue)
                .ThenBy(b => (b.Planter.Number, b.Bed.Number))
                .Select(b => Step(b, TendJob.Water)));
        }

        if (choices.Harvest)
        {
            steps.AddRange(beds.Where(b => b.Reading.State == BedState.Ready).Select(b => Step(b, TendJob.Harvest)));
        }

        // A bed that's harvested on the way is free by then. A crossbreeding plan has its patches to itself.
        if (choices.Plant && !indoors)
        {
            steps.AddRange(crosses?.Steps ?? []);
        }

        if (choices.Plant && !indoors && planting is not null)
        {
            steps.AddRange(beds
                .Where(b => crosses?.Patches.Contains(b.Planter.Number) != true)
                .Where(b => b.Reading.State == BedState.Empty || (choices.Harvest && b.Reading.State == BedState.Ready))
                .Take(planting.Beds)
                .Select(b => new TendStep(b.Planter, b.Bed, TendJob.Plant, planting.Crop, planting.Soil)));
        }

        // Flowerpots take pomace, which colours the flowers and saves no time.
        if (choices.Fertilize && !indoors)
        {
            steps.AddRange(beds
                .Where(b => b.Reading.State is BedState.Growing or BedState.WaterSoon or BedState.Wilting && b.Bed.TakesFertilizer(now))
                .Take(Math.Max(0, fertilizer))
                .Select(b => Step(b, TendJob.Fertilize)));
        }

        return steps;

        static TendStep Step((Planter Planter, Bed Bed, BedReading Reading) at, TendJob job) => new(at.Planter, at.Bed, job, at.Bed.Growing);
    }

    /// <summary>Whether something needs doing now. Crops that wilt tomorrow are watered on the way, but are no reason to start.</summary>
    /// <param name="steps">What there is to do.</param>
    /// <param name="now">The time now.</param>
    public static bool Due(IReadOnlyList<TendStep> steps, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return steps.Any(s => s.Job != TendJob.Water || BedReading.Of(s.Bed, now).State != BedState.Growing);
    }

    /// <summary>Says what will be done, such as "Waters 4, harvests 1, plants 2".</summary>
    public static string Promise(IReadOnlyList<TendStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var words = string.Join(", ", steps.GroupBy(s => s.Job).OrderBy(g => g.Key).Select(g => $"{Verb(g.Key)} {g.Count()}"));
        return words.Length == 0 ? string.Empty : HeaderWords.Capital(words);

        static string Verb(TendJob job) => job switch { TendJob.Water => "waters", TendJob.Harvest => "harvests", TendJob.Plant => "plants", _ => "fertilizes" };
    }

    // It would wilt before it's ready. One that should be dead by now may have been watered by someone else, so it's looked at.
    private static bool Thirsty(Bed bed, BedReading reading, DateTimeOffset now) => reading.State switch
    {
        BedState.Wilting or BedState.WaterSoon => true,
        BedState.Growing => reading.WaterBy is not null && !(now - bed.WateredAt < JustWatered),
        BedState.Dead => !reading.Seen,
        _ => false,
    };
}
