namespace EstateKeeper.Core.Gardening;

/// <summary>How a bed is doing.</summary>
public enum BedState
{
    /// <summary>EstateKeeper hasn't seen it yet.</summary>
    Unknown,

    /// <summary>Nothing grows in it.</summary>
    Empty,

    /// <summary>It grows and needs nothing for now.</summary>
    Growing,

    /// <summary>It wilts within <see cref="BedReading.WaterAhead"/>, or nobody knows when it was last watered.</summary>
    WaterSoon,

    /// <summary>It wilts, and dies if nobody waters it.</summary>
    Wilting,

    /// <summary>It can be harvested.</summary>
    Ready,

    /// <summary>It died and can only be removed.</summary>
    Dead,
}

/// <summary>
/// What is known about a bed at one moment. Water is orange only in the last six hours before a crop wilts, because some
/// crops need it every day and would always be orange otherwise (Renomaly, 2026-12-24).
/// </summary>
/// <param name="State">How it's doing.</param>
/// <param name="Seen">Whether the game itself showed that, rather than EstateKeeper working it out from the times.</param>
/// <param name="WiltsAt">When it wilts, or began to, or null when it's ready first or that can't be told.</param>
/// <param name="DiesAt">The earliest it can die without water, or null when it's ready first or that can't be told.</param>
/// <param name="ReadyAt">When it's ready, or null when that can't be told.</param>
/// <param name="ReadyByThen">Whether <see cref="ReadyAt"/> is only the latest it can be, because nobody saw it planted.</param>
/// <param name="Grown">How far it has grown, from 0 to 1, or null when that can't be told.</param>
public sealed record BedReading(BedState State, bool Seen, DateTimeOffset? WiltsAt, DateTimeOffset? DiesAt, DateTimeOffset? ReadyAt, bool ReadyByThen, float? Grown)
{
    /// <summary>How long before a crop wilts it's time to water it.</summary>
    public static readonly TimeSpan WaterAhead = TimeSpan.FromHours(6);

    /// <summary>How long a wilting crop lives, as players tell it. The least tested number here.</summary>
    public static readonly TimeSpan DiesAfter = TimeSpan.FromHours(24);

    /// <summary>Gets a value indicating whether it's time to water it.</summary>
    public bool ToWater => State is BedState.WaterSoon or BedState.Wilting;

    /// <summary>Works out how a bed is doing.</summary>
    public static BedReading Of(Bed bed, DateTimeOffset now)
    {
        switch (bed.Look)
        {
            case BedLook.Unseen:
                return new(BedState.Unknown, false, null, null, null, false, null);
            case BedLook.Empty:
                return new(BedState.Empty, true, null, null, null, false, null);
            case BedLook.Dead:
                return new(BedState.Dead, true, null, null, null, false, null);
            case BedLook.Ready:
                return new(BedState.Ready, true, null, null, bed.ReadyAt, bed.PlantedAt is null, 1);
        }

        var ready = bed.ReadyAt;
        var (from, by) = Wilt(bed);
        var early = from + DiesAfter;
        var late = by + DiesAfter;

        // Wilting doesn't stop a crop from growing, and one that got ready stays ready.
        if (ready <= now && !(late < ready))
        {
            return new(BedState.Ready, false, null, null, ready, bed.PlantedAt is null, 1);
        }

        if (late <= now)
        {
            return new(BedState.Dead, false, null, null, null, false, null);
        }

        var state = bed.Look == BedLook.Wilting || by <= now ? BedState.Wilting
            : from < ready && from - now <= WaterAhead ? BedState.WaterSoon
            : BedState.Growing;
        var before = from < ready || state == BedState.Wilting || ready is null;
        return new(
            state,
            bed.Look == BedLook.Wilting,
            before && from == by ? from : null,
            before && !(ready <= early) ? early : null,
            ready,
            bed.PlantedAt is null,
            bed.PlantedAt is { } planted && ready is { } end && end > planted ? (float)Math.Clamp((now - planted) / (end - planted), 0, 1) : null);
    }

    /// <summary>The earliest and the latest the crop starts to wilt. They're the same when its last watering is known.</summary>
    private static (DateTimeOffset? From, DateTimeOffset? By) Wilt(Bed bed)
    {
        if (bed.Look == BedLook.Wilting)
        {
            return (bed.WiltingFrom ?? bed.LookedAt, bed.LookedAt);
        }

        if (bed.Growing is { Wilts: null })
        {
            return (null, null);
        }

        // A crop EstateKeeper doesn't know may be one of the thirstiest.
        var lasts = bed.Growing?.Wilts ?? TimeSpan.FromHours(24);
        if (bed.WateredAt + lasts is { } known && !(bed.LookedAt > known))
        {
            return (known, known);
        }

        // Still well after it should have wilted: someone else watered it, at the latest when it was last seen.
        return (bed.LookedAt, bed.LookedAt + lasts);
    }
}

/// <summary>How many beds of a garden are in each state, and what comes next.</summary>
/// <param name="ToWater">To water now or within six hours, wilting ones with them.</param>
/// <param name="Wilting">Wilting already.</param>
/// <param name="Ready">Ready to harvest.</param>
/// <param name="Growing">Growing, and in need of nothing.</param>
/// <param name="Empty">Empty.</param>
/// <param name="Dead">Dead, to be removed.</param>
/// <param name="Unknown">Not seen yet.</param>
/// <param name="NextReadyAt">When the next crop is ready, or null when none is growing.</param>
/// <param name="NextWiltsAt">When the next crop wilts, or null when none will before it's ready.</param>
/// <param name="NextDiesAt">When the first of the wilting crops can die, or null when none is wilting.</param>
public sealed record GardenCounts(int ToWater, int Wilting, int Ready, int Growing, int Empty, int Dead, int Unknown, DateTimeOffset? NextReadyAt, DateTimeOffset? NextWiltsAt, DateTimeOffset? NextDiesAt)
{
    /// <summary>Counts the beds of a garden.</summary>
    public static GardenCounts Of(Garden garden, DateTimeOffset now)
    {
        var all = garden.Planters.SelectMany(p => p.Beds).Select(b => BedReading.Of(b, now)).ToList();
        return new(
            all.Count(b => b.ToWater),
            Count(BedState.Wilting),
            Count(BedState.Ready),
            Count(BedState.Growing),
            Count(BedState.Empty),
            Count(BedState.Dead),
            Count(BedState.Unknown),
            all.Where(b => b.State is BedState.Growing or BedState.WaterSoon or BedState.Wilting).Min(b => b.ReadyAt),
            all.Where(b => b.State is BedState.Growing or BedState.WaterSoon).Min(b => b.WiltsAt),
            all.Where(b => b.State == BedState.Wilting).Min(b => b.DiesAt));

        int Count(BedState state) => all.Count(b => b.State == state);
    }
}
