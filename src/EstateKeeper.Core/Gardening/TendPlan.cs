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

/// <summary>What is done to a bed. Saved as numbers: never renumber them.</summary>
public enum TendJob
{
    /// <summary>It's watered.</summary>
    Water = 0,

    /// <summary>It's harvested.</summary>
    Harvest = 1,

    /// <summary>A crop is planted in it.</summary>
    Plant = 2,

    /// <summary>It gets fertilizer.</summary>
    Fertilize = 3,

    /// <summary>It's only looked at, because the last round there was interrupted.</summary>
    Look = 4,

    /// <summary>A temporary seed is planted in it, so that the seeds beside it have something to cross with.</summary>
    Lend = 5,

    /// <summary>The temporary seed is pulled out again. That's the only living crop EstateKeeper ever removes.</summary>
    Remove = 6,

    /// <summary>A dead crop is removed. Only the player does that.</summary>
    Clear = 7,
}

/// <summary>What the player lets EstateKeeper do in the garden.</summary>
/// <param name="Water">Water the whole patch, except crops with more than <see cref="TendPlan.WatersAlong"/> left.</param>
/// <param name="Harvest">Harvest every crop that's ready.</param>
/// <param name="Plant">Plant the crop they chose in free beds, with what's in their bags.</param>
/// <param name="Fertilize">Fertilize with what's in the player's bags.</param>
public sealed record TendChoices(bool Water, bool Harvest, bool Plant, bool Fertilize)
{
    /// <summary>
    /// Gets what the player does when they garden themselves: everything, but fertilizing only where a plan counts on it. What
    /// they said for automatic gardening in one garden or bed isn't about that.
    /// </summary>
    public static TendChoices ByHand { get; } = new(true, true, true, false) { Self = true };

    /// <summary>Gets a value indicating whether it's the player who does it.</summary>
    public bool Self { get; private init; }
}

/// <summary>One thing to do to one bed.</summary>
/// <param name="Planter">Its patch or flowerpot.</param>
/// <param name="Bed">The bed.</param>
/// <param name="Job">What to do.</param>
/// <param name="Crop">The crop in it when the work was planned, or the one to plant. Null when it isn't known.</param>
/// <param name="Soil">The soil item to plant it in.</param>
public sealed record TendStep(Planter Planter, Bed Bed, TendJob Job, Crop? Crop, uint Soil = 0)
{
    /// <summary>
    /// Gets a value indicating whether it may still change: it's what a growing plan would plant after a harvest that's only
    /// just coming, and what comes out decides.
    /// </summary>
    public bool Awaits { get; init; }

    /// <summary>Gets a value indicating whether it's no reason to go there by itself, and is done when something else is.</summary>
    public bool Along { get; init; }

    /// <summary>Gets a value indicating whether it's a flowerpot.</summary>
    public bool Pot => Planter.Kind == PlanterKind.Flowerpot;
}

/// <summary>
/// What there is to do where the player stands, in the order it's done: the crop closest to dying first. It never removes
/// a crop (Renomaly approved the plan, 2026-12-24), except the temporary seed it has just planted for a cross.
/// </summary>
public static class TendPlan
{
    /// <summary>The fertilizer it uses, as an item: Fish Meal.</summary>
    public const uint Fertilizer = 7767;

    /// <summary>
    /// How soon a crop has to wilt to be watered with its patch: "When watering, water the entire patch unless there's more
    /// than 24 hours left on the timer of the plant" (Renomaly, 2026-12-26).
    /// </summary>
    public static readonly TimeSpan WatersAlong = TimeSpan.FromHours(24);

    /// <summary>How often a crop of someone else's that a plan waits for is looked at, once it's ripe.</summary>
    internal static readonly TimeSpan LooksAgain = TimeSpan.FromHours(8);

    // A crop that was watered a moment ago isn't watered again.
    internal static readonly TimeSpan JustWatered = TimeSpan.FromHours(1);

    /// <summary>Plans the work. What someone else planted is watered, and theirs to harvest.</summary>
    /// <param name="garden">The garden.</param>
    /// <param name="indoors">Whether the player is inside, with the flowerpots, and not in the yard with the patches.</param>
    /// <param name="choices">What the player allows.</param>
    /// <param name="fertilizer">How many fertilizers are in the player's bags and not kept for a plan.</param>
    /// <param name="now">The time now.</param>
    /// <param name="planting">What the free beds get, or null for nothing.</param>
    /// <param name="crosses">What a crossbreeding plan has planted there, or null when none uses the garden.</param>
    /// <param name="held">How many of an item are in the player's bags and not kept for a plan, for beds that get a crop of their own.</param>
    /// <param name="holds">Whether nothing may be used in a bed, because a round broke off there (<see cref="RoundCheck.Holds"/>), or null.</param>
    /// <param name="table">Which crops give which, for beds that the player wants to cross, or null for the known ones.</param>
    public static IReadOnlyList<TendStep> For(Garden garden, bool indoors, TendChoices choices, int fertilizer, DateTimeOffset now, Planting? planting = null, CrossTending? crosses = null, Func<uint, int>? held = null, Func<Bed, bool>? holds = null, CrossTable? table = null)
    {
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(choices);
        var beds = garden.Planters
            .Where(p => p.Kind == PlanterKind.Flowerpot == indoors)
            .SelectMany(p => p.Beds.Select(b => (Planter: p, Bed: b, Reading: BedReading.Of(b, now))))
            .ToList();

        // A patch that's watered is watered whole, with the crops that would be ready before they wilt.
        var watered = beds.Where(b => Allowed(b, TendJob.Water) && Thirsty(b.Bed, b.Reading, now)).Select(b => b.Planter).ToHashSet();

        // Beds that the player wants to cross, with the crops that have to stand beside them until then.
        var own = indoors ? [] : beds.Where(b => !InPlan(b.Planter)).Select(b => b.Planter).Distinct()
            .ToDictionary(p => p, p => OwnCrosses.Of(p, garden, Goes, b => b.Look == BedLook.Empty && !Held(b), Bags, table ?? CrossTable.Known));
        bool Goes(Bed bed) => beds.Find(b => b.Bed == bed) is var at && Ripe(at) && Allowed(at, TendJob.Harvest);
        bool After((Planter Planter, Bed Bed, BedReading Reading) at) => own.TryGetValue(at.Planter, out var turns) && turns.After.Contains(at.Bed);

        // What wilts first, by when it dies. The rest patch by patch, to walk less.
        List<TendStep> steps =
        [
            .. beds
                .Where(b => Allowed(b, TendJob.Water) && (Thirsty(b.Bed, b.Reading, now) || (watered.Contains(b.Planter) && Along(b.Bed, b.Reading, now))))
                .OrderBy(b => b.Reading.State switch { BedState.Wilting => 0, BedState.WaterSoon => 1, BedState.Growing => 2, _ => 3 })
                .ThenBy(b => b.Reading.State == BedState.Wilting ? b.Reading.DiesAt ?? DateTimeOffset.MinValue : DateTimeOffset.MaxValue)
                .ThenBy(b => (b.Planter.Number, b.Bed.Number))
                .Select(b => Step(b, TendJob.Water)),
            .. beds.Where(b => Ripe(b) && Allowed(b, TendJob.Harvest) && !After(b)).Select(b => Step(b, TendJob.Harvest) with { Awaits = !indoors && crosses?.After.Contains(b.Bed) == true }),
            .. beds.Where(b => b.Reading is { State: BedState.Dead, Seen: true } && Allowed(b, TendJob.Clear)).Select(b => Step(b, TendJob.Clear)),

            // Whether they've harvested it by now.
            .. beds.Where(b => b.Bed.ByOthers && b.Reading.State == BedState.Ready && InPlan(b.Planter) && !(now - b.Bed.LookedAt < LooksAgain)).Select(b => Step(b, TendJob.Look)),
        ];

        // A bed that's harvested on the way is free by then. A crossbreeding plan has its patches to itself. What grows in a
        // flowerpot is up to the player.
        steps.AddRange((indoors ? null : crosses)?.Steps.Where(s => !Held(s.Bed) && TendRules.Allow(s.Job, garden, s.Bed, inPlan: true, choices)) ?? []);
        foreach (var turns in own.Values)
        {
            steps.AddRange(turns.First.Where(f => Plants(f.Bed)).Select(f => new TendStep(PatchOf(f.Bed), f.Bed, TendJob.Plant, f.Crop, f.Soil)));
        }

        foreach (var at in beds.Where(b => !indoors && !InPlan(b.Planter) && Plants(b.Bed) && !After(b) && (b.Reading.State == BedState.Empty || (Ripe(b) && Allowed(b, TendJob.Harvest)))))
        {
            Fill(at.Planter, at.Bed, awaits: false);
        }

        // Those that stood by for a cross go last. What they get is decided once the beds beside them have been planted.
        steps.AddRange(beds.Where(After).Select(at => Step(at, TendJob.Harvest) with { Awaits = true }));
        foreach (var at in beds.Where(b => After(b) && Plants(b.Bed)))
        {
            if (own[at.Planter].Second.FirstOrDefault(p => p.Bed == at.Bed) is { Bed: not null } turn)
            {
                steps.Add(new(at.Planter, at.Bed, TendJob.Plant, turn.Crop, turn.Soil) { Awaits = true });
            }

            Fill(at.Planter, at.Bed, awaits: true);
        }

        // Fish Meal does the same in a flowerpot, and leaves the colour of flowers alone (patch 3.3). A plan says which of its
        // crops get some, and how soon after they're planted.
        var hungry = beds.Where(b => b.Reading.State is BedState.Growing or BedState.WaterSoon or BedState.Wilting && b.Bed.TakesFertilizer(now) && !Held(b.Bed) && Allowed(b, TendJob.Fertilize)).ToList();
        steps.AddRange(hungry.Where(b => InPlan(b.Planter) && crosses!.Feeds.ContainsKey(b.Bed)).Select(b => Step(b, TendJob.Fertilize) with { Along = !crosses!.Feeds[b.Bed] }));
        steps.AddRange(hungry.Where(b => !InPlan(b.Planter)).Take(Math.Max(0, fertilizer)).Select(b => Step(b, TendJob.Fertilize) with { Along = true }));
        return steps;

        bool Held(Bed bed) => holds?.Invoke(bed) == true;

        Planter PatchOf(Bed bed) => beds.Find(b => b.Bed == bed).Planter;

        bool Plants(Bed bed) => !Held(bed) && Allowed(beds.Find(b => b.Bed == bed), TendJob.Plant);

        // A bed gets what the player chose for it, or for all free beds. One that's meant for a cross has had its turn.
        void Fill(Planter planter, Bed bed, bool awaits)
        {
            var next = bed.Then is not null ? garden.NextIn(bed) : planting is not null && garden.Fills(bed) ? new(planting.Crop, planting.Soil, 0) : default;
            if (next.Crop is { PotOnly: false } crop && !own[planter].Has(bed) && Left(crop.Seed) > 0 && Left(next.Soil) > 0)
            {
                steps.Add(new(planter, bed, TendJob.Plant, crop, next.Soil) { Awaits = awaits });
            }
        }

        // Someone else's crop is theirs to harvest.
        static bool Ripe((Planter Planter, Bed Bed, BedReading Reading) at) => at.Reading.State == BedState.Ready && !at.Bed.ByOthers;

        bool InPlan(Planter planter) => planter.Kind != PlanterKind.Flowerpot && crosses?.Patches.Contains(planter.Number) == true;

        bool Allowed((Planter Planter, Bed Bed, BedReading Reading) at, TendJob job) => TendRules.Allow(job, garden, at.Bed, InPlan(at.Planter), choices);

        int Bags(uint item) => planting?.Crop.Seed == item ? planting.Seeds : planting?.Soil == item ? planting.Soils : held?.Invoke(item) ?? 0;

        // What the bags hold of an item after the beds before this one.
        int Left(uint item)
        {
            return Bags(item) - steps.Count(s => s.Job == TendJob.Plant && !InPlan(s.Planter) && (s.Crop!.Seed == item || s.Soil == item));
        }

        static TendStep Step((Planter Planter, Bed Bed, BedReading Reading) at, TendJob job) => new(at.Planter, at.Bed, job, at.Bed.Growing);
    }

    /// <summary>Whether something needs doing now. Crops that wilt within a day are watered along, and others fertilized, but those are no reason to start.</summary>
    /// <param name="steps">What there is to do.</param>
    /// <param name="now">The time now.</param>
    public static bool Due(IReadOnlyList<TendStep> steps, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return steps.Any(s => s.Job == TendJob.Fertilize ? !s.Along : s.Job != TendJob.Water || BedReading.Of(s.Bed, now).State != BedState.Growing);
    }

    /// <summary>Says what automatic gardening may do, such as "waters, fertilises, harvests and plants".</summary>
    /// <param name="choices">What the player lets it do.</param>
    public static string Does(TendChoices choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return GoalWords.Listed([.. new[] { (choices.Water, "waters"), (choices.Fertilize, "fertilises"), (choices.Harvest, "harvests"), (choices.Plant, "plants") }.Where(d => d.Item1).Select(d => d.Item2)]);
    }

    /// <summary>Says what will be done, such as "Waters 4, harvests 1, plants 2".</summary>
    public static string Promise(IReadOnlyList<TendStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        // A temporary seed is part of planting its bed.
        var words = string.Join(", ", steps.Where(s => s.Job is not (TendJob.Lend or TendJob.Remove)).GroupBy(s => s.Job).OrderBy(g => g.Key).Select(g => $"{Verb(g.Key)} {g.Count()}"));
        return words.Length == 0 ? string.Empty : HeaderWords.Capital(words);

        static string Verb(TendJob job) => job switch { TendJob.Water => "waters", TendJob.Harvest => "harvests", TendJob.Plant => "plants", TendJob.Look => "looks at", TendJob.Clear => "clears", _ => "fertilises" };
    }

    // One that should be dead by now may have been watered by someone else, so it's looked at.
    private static bool Thirsty(Bed bed, BedReading reading, DateTimeOffset now) => reading.State switch
    {
        BedState.Wilting or BedState.WaterSoon => true,
        BedState.Growing => reading.WaterBy is not null && Along(bed, reading, now),
        BedState.Dead => !reading.Seen,
        _ => false,
    };

    // It can wilt within a day, whether or not it's ready before that.
    private static bool Along(Bed bed, BedReading reading, DateTimeOffset now) =>
        reading.State == BedState.Growing && BedReading.DryAt(bed) - now <= WatersAlong && !(now - bed.WateredAt < JustWatered);
}
