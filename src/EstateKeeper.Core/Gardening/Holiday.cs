using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>A time the player is away from their gardens. Saved.</summary>
public sealed class Holiday
{
    /// <summary>Gets or sets when they leave. The last round through the gardens is on the day before.</summary>
    public DateTimeOffset LeavesAt { get; set; }

    /// <summary>Gets or sets when they're back.</summary>
    public DateTimeOffset BackAt { get; set; }

    /// <summary>Gets or sets the homes whose gardens somebody else waters until then.</summary>
    public List<Guid> Watered { get; set; } = [];

    /// <summary>Gets a value indicating whether the player is away, so nothing reminds them of their gardens.</summary>
    /// <param name="now">The time now.</param>
    public bool Away(DateTimeOffset now) => now >= LeavesAt && now < BackAt;

    /// <summary>Gets what it means for the garden of a home, or null once the player is back.</summary>
    /// <param name="home">The home.</param>
    /// <param name="now">The time now.</param>
    public GardenBreak? At(Estate? home, DateTimeOffset now) => now < BackAt ? new(LeavesAt, BackAt, home is not null && Watered.Contains(home.Id)) : null;
}

/// <summary>A time in which the player doesn't come to a garden.</summary>
/// <param name="LeavesAt">When they leave.</param>
/// <param name="BackAt">When they're back.</param>
/// <param name="Watered">Whether somebody else waters it.</param>
public sealed record GardenBreak(DateTimeOffset LeavesAt, DateTimeOffset BackAt, bool Watered)
{
    /// <summary>
    /// How long before it can die a crop has to be ripe. How long a wilting crop lives is the least tested number here, and
    /// the game brings its crops up to date only about once an hour.
    /// </summary>
    public static readonly TimeSpan Spare = TimeSpan.FromHours(6);

    /// <summary>How long before the player leaves the last round begins.</summary>
    public static readonly TimeSpan LastRound = TimeSpan.FromHours(24);

    /// <summary>Gets a value indicating whether a crop that's planted now can be left alone: it's ripe before it can die, or the player is back by then.</summary>
    /// <param name="crop">The crop.</param>
    /// <param name="now">When it's planted. It's watered once more when the player leaves.</param>
    public bool Keeps(Crop crop, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(crop);
        return Lasts((now > LeavesAt ? now : LeavesAt) + crop.Wilts, now + crop.Grows);
    }

    /// <summary>Gets a value indicating whether a crop lives until it's ripe or the player is back.</summary>
    /// <param name="dry">When it begins to wilt, or null when it doesn't.</param>
    /// <param name="ready">When it's ripe, or null when nobody knows.</param>
    public bool Lasts(DateTimeOffset? dry, DateTimeOffset? ready) =>
        Watered || dry is not { } from || (ready < BackAt ? ready : BackAt) + Spare <= from + BedReading.DiesAfter;

    /// <summary>Gets a value indicating whether a crop has to be watered now, on the last round, to live until it's ripe or the player is back.</summary>
    /// <param name="bed">Its bed.</param>
    /// <param name="now">The time now.</param>
    public bool Saves(Bed bed, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(bed);
        return now < LeavesAt && LeavesAt - now <= LastRound && bed.Growing is { } crop && !Lasts(BedReading.DryAt(bed), bed.ReadyAt) && Lasts(now + crop.Wilts, bed.ReadyAt);
    }
}

/// <summary>What becomes of a crop while the player is away.</summary>
public enum HolidayFate
{
    /// <summary>It's ripe before they leave, so they can harvest it.</summary>
    Harvest,

    /// <summary>It lives until they're back.</summary>
    Keeps,

    /// <summary>It dies.</summary>
    Dies,
}

/// <summary>One crop, and what becomes of it while the player is away.</summary>
/// <param name="Home">The home.</param>
/// <param name="Planter">Its patch or flowerpot.</param>
/// <param name="Bed">Its bed.</param>
/// <param name="Fate">What becomes of it.</param>
/// <param name="ReadyAt">When it's ripe, or null when nobody knows.</param>
/// <param name="DiesAt">When it can die, or null when it doesn't.</param>
/// <param name="LastWater">Whether it only lives because it's watered on the last round.</param>
public sealed record HolidayBed(Estate Home, Planter Planter, Bed Bed, HolidayFate Fate, DateTimeOffset? ReadyAt, DateTimeOffset? DiesAt, bool LastWater);

/// <summary>
/// What becomes of all gardens while the player is away, if they water once more when they leave (Renomaly asked for it,
/// 2026-12-26). Wilting doesn't stop a crop from growing, and a ripe one stays ripe.
/// </summary>
/// <param name="Beds">Every crop that grows now, garden by garden.</param>
/// <param name="Better">A day soon after on which the player would lose fewer crops by leaving, or null when there is none.</param>
public sealed record HolidayPlan(IReadOnlyList<HolidayBed> Beds, HolidayLater? Better)
{
    // Nobody moves a holiday by more than this for some vegetables.
    private const int DaysLater = 3;

    /// <summary>Gets the crops with a fate, what happens first in front.</summary>
    /// <param name="fate">The fate.</param>
    public IReadOnlyList<HolidayBed> Of(HolidayFate fate) => [.. Beds.Where(b => b.Fate == fate).OrderBy(b => fate == HolidayFate.Dies ? b.DiesAt : b.ReadyAt)];

    /// <summary>Works out what becomes of the crops.</summary>
    /// <param name="homes">The homes.</param>
    /// <param name="holiday">When the player is away.</param>
    /// <param name="now">The time now.</param>
    public static HolidayPlan For(IReadOnlyCollection<Estate> homes, Holiday holiday, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(homes);
        ArgumentNullException.ThrowIfNull(holiday);
        var beds = Fates(homes, holiday, now);
        var lost = Lost(beds);
        if (lost == 0 || now >= holiday.LeavesAt)
        {
            return new(beds, null);
        }

        var better = Enumerable.Range(1, DaysLater)
            .Select(d => holiday.LeavesAt.AddDays(d))
            .Where(at => at < holiday.BackAt)
            .Select(at => new HolidayLater(at, Lost(Fates(homes, new() { LeavesAt = at, BackAt = holiday.BackAt, Watered = holiday.Watered }, now))))
            .Where(l => l.Lost < lost)
            .OrderBy(l => l.Lost)
            .ThenBy(l => l.LeavesAt)
            .FirstOrDefault();
        return new(beds, better);

        static int Lost(IReadOnlyList<HolidayBed> all) => all.Count(b => b.Fate == HolidayFate.Dies);
    }

    private static List<HolidayBed> Fates(IReadOnlyCollection<Estate> homes, Holiday holiday, DateTimeOffset now) =>
    [
        .. from home in homes
           let away = holiday.At(home, now)
           where away is not null
           from planter in home.Garden?.Planters ?? []
           from bed in planter.Beds
           let reading = BedReading.Of(bed, now)
           where reading.State is not (BedState.Unknown or BedState.Empty) && (reading.State != BedState.Dead || (!reading.Seen && now >= holiday.LeavesAt))
           select Fate(home, planter, bed, reading, away, now),
    ];

    private static HolidayBed Fate(Estate home, Planter planter, Bed bed, BedReading reading, GardenBreak away, DateTimeOffset now)
    {
        var leaves = now < away.LeavesAt;
        if (reading.State == BedState.Ready || (leaves && reading.ReadyAt <= away.LeavesAt))
        {
            return new(home, planter, bed, leaves ? HolidayFate.Harvest : HolidayFate.Keeps, reading.ReadyAt, null, false);
        }

        // Until they leave, the player waters it as always. A crop nobody recognised may be one of the thirstiest.
        var asItIs = BedReading.DryAt(bed);
        var lasts = bed.Growing is { } crop ? crop.Wilts : TimeSpan.FromHours(24);
        var dry = leaves ? away.LeavesAt + lasts : asItIs;
        var lives = away.Lasts(dry, bed.ReadyAt);
        return new(home, planter, bed, lives ? HolidayFate.Keeps : HolidayFate.Dies, bed.ReadyAt, lives ? null : dry + BedReading.DiesAfter, leaves && lives && !away.Lasts(asItIs, bed.ReadyAt));
    }
}

/// <summary>A later day to leave on.</summary>
/// <param name="LeavesAt">When the player would leave.</param>
/// <param name="Lost">How many crops they'd lose then.</param>
public sealed record HolidayLater(DateTimeOffset LeavesAt, int Lost);

/// <summary>A house the game may demolish while the player is away, because nobody goes inside for 45 days.</summary>
/// <param name="House">The house.</param>
/// <param name="DemolishedAt">The earliest it can be demolished if nobody goes there from now on.</param>
/// <param name="VisitFirst">Whether going inside on the day the player leaves helps: they're back in time then, or it gives the house at least another week.</param>
/// <param name="OthersCount">Whether a visit by another member of the Free Company counts too.</param>
public sealed record HolidayHouse(Estate House, DateTimeOffset DemolishedAt, bool VisitFirst, bool OthersCount)
{
    /// <summary>How long before that the player should be back. A holiday that ends closer to it than this is worth a warning.</summary>
    public static readonly TimeSpan Spare = TimeSpan.FromDays(5);

    private static readonly TimeSpan WorthAVisit = TimeSpan.FromDays(7);

    /// <summary>Gets when the player should be back at the latest if they don't go there before.</summary>
    public DateTimeOffset BackBy => DemolishedAt - Spare;

    /// <summary>
    /// Gets the houses in danger, the first to go in front. Homes without a garden are among them, because losing a house is
    /// worse than losing a crop (Renomaly approved it, 2026-12-26).
    /// </summary>
    /// <param name="homes">The player's own homes.</param>
    /// <param name="pauses">When the game doesn't demolish houses.</param>
    /// <param name="holiday">When the player is away.</param>
    /// <param name="now">The time now.</param>
    public static IReadOnlyList<HolidayHouse> InDanger(IEnumerable<Estate> homes, IReadOnlyList<DemolitionPause> pauses, Holiday holiday, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(homes);
        ArgumentNullException.ThrowIfNull(pauses);
        ArgumentNullException.ThrowIfNull(holiday);
        if (now >= holiday.BackAt)
        {
            return [];
        }

        // One that's gone from the game's list, or that none of the player's characters can visit, has a warning of its own.
        var safeFrom = holiday.BackAt + Spare;
        return
        [
            .. from home in homes
               let status = DemolitionClock.StatusOf(home, pauses, now)
               where status.State is not (DemolitionState.Exempt or DemolitionState.NotListed or DemolitionState.NoMembers) && status.EarliestAt < safeFrom
               let gone = status.EarliestAt!.Value
               let visited = DemolitionClock.WhenCounted(holiday.LeavesAt, pauses.Where(p => p.Covers(home.DataCentre)), Estate.DemolitionAfter)
               let helps = now < holiday.LeavesAt && (visited is null || visited >= safeFrom || visited - gone >= WorthAVisit)
               orderby gone
               select new HolidayHouse(home, gone, helps, home.Kind == EstateKind.FreeCompanyHouse),
        ];
    }
}
