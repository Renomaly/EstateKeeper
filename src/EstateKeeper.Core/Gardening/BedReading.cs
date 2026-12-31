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

    /// <summary>It's to be watered within <see cref="BedReading.WaterAhead"/>, or <see cref="BedReading.WaterAheadUnsure"/>.</summary>
    WaterSoon,

    /// <summary>It wilts, and dies if nobody waters it.</summary>
    Wilting,

    /// <summary>It can be harvested.</summary>
    Ready,

    /// <summary>It died and can only be removed.</summary>
    Dead,

    /// <summary>It's ripe, and a plan leaves it in its bed: more crops are crossed beside it. There's nothing to do.</summary>
    Stays,
}

/// <summary>
/// What is known about a bed at one moment. Water is orange only in the last six hours before a crop wilts, because some
/// crops need it every day and would always be orange otherwise (Renomaly, 2026-12-24).
/// </summary>
/// <param name="State">How it's doing.</param>
/// <param name="Seen">Whether the game itself showed that, rather than EstateKeeper working it out from the times.</param>
/// <param name="WiltsAt">
/// When the game is sure to show it wilting: its own time and <see cref="Bed.GameUpdate"/>, as for a ripe one, or when it was seen
/// wilting. Null when it's ready first or that can't be told.
/// </param>
/// <param name="DiesAt">The earliest it can die without water, or null when it's ready first or that can't be told.</param>
/// <param name="ReadyAt">When it's surely ready (<see cref="Bed.RipeBy"/>), or null when that can't be told.</param>
/// <param name="ReadyByThen">Whether <see cref="ReadyAt"/> is only the latest it can be, because nobody saw it planted.</param>
/// <param name="Grown">How far it has grown, from 0 to 1, or null when that can't be told.</param>
public sealed record BedReading(BedState State, bool Seen, DateTimeOffset? WiltsAt, DateTimeOffset? DiesAt, DateTimeOffset? ReadyAt, bool ReadyByThen, float? Grown)
{
    /// <summary>How long before a crop wilts it's time to water it.</summary>
    public static readonly TimeSpan WaterAhead = TimeSpan.FromHours(6);

    /// <summary>
    /// How long before a crop can die it's time to water it when nobody saw its last watering. It may be wilting already, so
    /// that's earlier than for the others.
    /// </summary>
    public static readonly TimeSpan WaterAheadUnsure = TimeSpan.FromHours(12);

    /// <summary>How long a wilting crop lives, as players tell it. The least tested number here.</summary>
    public static readonly TimeSpan DiesAfter = TimeSpan.FromHours(24);

    /// <summary>
    /// Gets when it's to be watered: before it wilts, or before it can die when nobody knows when it was last watered. Null
    /// when it's ready before that.
    /// </summary>
    public DateTimeOffset? WaterBy => WiltsAt ?? DiesAt;

    /// <summary>Gets the earliest it can wilt, up to an hour before <see cref="WiltsAt"/>. The player is told in time for this one.</summary>
    public DateTimeOffset? WiltsFrom { get; init; }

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
                return new(bed.Stays ? BedState.Stays : BedState.Ready, true, null, null, bed.ReadyAt, bed.PlantedAt is null, 1);
        }

        var ready = bed.ReadyAt;
        var (from, by) = Wilt(bed);

        // It dies a day after the earliest it can wilt, which is the safe side. Nobody calls it wilting or dead before the game
        // is sure to have brought it up to date.
        var sure = bed.Look == BedLook.Wilting ? by : by + Bed.GameUpdate;
        var early = from + DiesAfter;
        var late = sure + DiesAfter;

        // Wilting doesn't stop a crop from growing, and one that got ready stays ready. It needs no more water then, but nobody
        // is sent to harvest it before the game is sure to show it.
        if (ready <= now && !(late < ready))
        {
            return new(bed.RipeBy > now ? BedState.Growing : bed.Stays ? BedState.Stays : BedState.Ready, false, null, null, bed.RipeBy, bed.PlantedAt is null, 1);
        }

        if (late <= now)
        {
            return new(BedState.Dead, false, null, null, null, false, null);
        }

        var wilting = bed.Look == BedLook.Wilting || sure <= now;
        var before = from < ready || wilting || ready is null;
        var wilts = before && from == by ? sure : null;
        var dies = before && !(ready <= early) ? early : null;
        return new(
            wilting ? BedState.Wilting : (wilts is not null && from - now <= WaterAhead) || (wilts is null && dies - now <= WaterAheadUnsure) ? BedState.WaterSoon : BedState.Growing,
            bed.Look == BedLook.Wilting,
            wilts,
            dies,
            bed.RipeBy,
            bed.PlantedAt is null,
            bed.PlantedAt is { } planted && ready is { } end && end > planted ? (float)Math.Clamp((now - planted) / (end - planted), 0, 1) : null) { WiltsFrom = wilts is null ? null : from };
    }

    /// <summary>
    /// The earliest the crop in a bed can start to wilt, also when it's ready before that. Null when nothing in it can wilt.
    /// </summary>
    public static DateTimeOffset? DryAt(Bed bed) => bed.Look is BedLook.Unseen or BedLook.Empty or BedLook.Dead or BedLook.Ready ? null : Wilt(bed).From;

    /// <summary>The earliest and the latest the crop's time to wilt is. They're the same when its last watering is known.</summary>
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
        // One that's seen well a little after its time says nothing yet: the game is up to an hour late.
        if (bed.LastWatered + lasts is { } known && !(bed.LookedAt > known + Bed.GameUpdate))
        {
            return (known, known);
        }

        // Still well after it should have wilted: someone else watered it, at the latest when it was last seen. What was seen
        // before that can say that it wasn't long ago. Its time can have come just before that look all the same, and the game not have
        // got to it yet.
        var by = bed.LookedAt + lasts;
        var since = bed.WateredSince + lasts;
        var well = bed.LookedAt - Bed.GameUpdate;
        return (since > by ? by : since > well ? since : well, by);
    }
}

/// <summary>How sure EstateKeeper is of something in a garden that others can water too.</summary>
public enum Certainty
{
    /// <summary>It knows too little, or what it knows doesn't fit together.</summary>
    Unknown,

    /// <summary>It worked it out from what it saw before.</summary>
    Estimated,

    /// <summary>It saw it happen.</summary>
    Seen,
}

/// <summary>When a crop was last watered. The game never tells who did it when it wasn't the player, so nothing here does either.</summary>
/// <param name="How">How sure that is.</param>
/// <param name="At">When it was, or the earliest it can have been when that's only worked out. Null when it isn't known.</param>
public sealed record LastWatering(Certainty How, DateTimeOffset? At)
{
    /// <summary>Works it out for the crop in a bed.</summary>
    public static LastWatering Of(Bed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        var lasts = bed.Growing?.Wilts;
        if (bed.LastWatered is { } at)
        {
            var dry = at + lasts;

            // It can't wilt that soon after a watering, so one of the two is wrong.
            if (bed.Look == BedLook.Wilting && bed.LookedAt < dry)
            {
                return new(Certainty.Unknown, null);
            }

            // The game is up to an hour late, so one that's seen well a little after its time says nothing yet.
            if (bed.Look != BedLook.Well || !(bed.LookedAt > dry + Bed.GameUpdate))
            {
                return new(Certainty.Seen, at);
            }
        }

        // It did well when it was last seen, so its last watering was no longer before that than one lasts, and the hour that the game
        // can be late. A look before that may have shown that it was later.
        var since = bed.Look is BedLook.Well or BedLook.Wilting ? new[] { bed.Look == BedLook.Well ? bed.LookedAt - lasts - Bed.GameUpdate : null, bed.WateredSince }.Max() : null;
        return since is null ? new(Certainty.Unknown, null) : new(Certainty.Estimated, since);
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
/// <param name="NextWaterAt">When the next crop is to be watered, or null when none has to be before it's ready.</param>
/// <param name="NextDiesAt">When the first of the wilting crops can die, or null when none is wilting.</param>
public sealed record GardenCounts(int ToWater, int Wilting, int Ready, int Growing, int Empty, int Dead, int Unknown, DateTimeOffset? NextReadyAt, DateTimeOffset? NextWaterAt, DateTimeOffset? NextDiesAt)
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
            all.Where(b => b.State is BedState.Growing or BedState.WaterSoon).Min(b => b.WaterBy),
            all.Where(b => b.State == BedState.Wilting).Min(b => b.DiesAt));

        int Count(BedState state) => all.Count(b => b.State == state);
    }
}
