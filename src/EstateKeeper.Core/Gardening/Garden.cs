using System.Text.Json.Serialization;

namespace EstateKeeper.Core.Gardening;

/// <summary>What crops are planted in. Saved as numbers: never renumber them.</summary>
public enum PlanterKind
{
    /// <summary>A round garden patch, with four beds.</summary>
    Round = 0,

    /// <summary>An oblong garden patch, with six beds.</summary>
    Oblong = 1,

    /// <summary>A deluxe garden patch, with eight beds.</summary>
    Deluxe = 2,

    /// <summary>A flowerpot indoors, which holds one plant.</summary>
    Flowerpot = 3,
}

/// <summary>What a bed looked like when it was last seen in the game. Saved as numbers: never renumber them.</summary>
public enum BedLook
{
    /// <summary>It hasn't been seen yet.</summary>
    Unseen = 0,

    /// <summary>Nothing grows in it.</summary>
    Empty = 1,

    /// <summary>"This crop is doing well."</summary>
    Well = 2,

    /// <summary>"This crop has seen better days..."</summary>
    Wilting = 3,

    /// <summary>"This crop is ready to be harvested."</summary>
    Ready = 4,

    /// <summary>"This crop is beyond hope."</summary>
    Dead = 5,
}

/// <summary>The garden of one home: its patches in the yard and its flowerpots.</summary>
public sealed class Garden
{
    /// <summary>Gets or sets the patches and flowerpots.</summary>
    public List<Planter> Planters { get; set; } = [];

    /// <summary>Gets or sets when the player was last told to water it, so that one round of watering is told once.</summary>
    public DateTimeOffset? WaterToldAt { get; set; }

    /// <summary>Gets or sets what automatic gardening does here, or null when the player hasn't said.</summary>
    public TendRule? Rule { get; set; }

    /// <summary>
    /// Gets or sets when the player turned automatic gardening on. What they did by hand may have been missed, so EstateKeeper
    /// looks at each bed before it first does anything there.
    /// </summary>
    public DateTimeOffset? LooksFrom { get; set; }

    /// <summary>Gets or sets a value indicating whether the rounds through all gardens leave it out. It can still be tended alone.</summary>
    public bool NotInRounds { get; set; }

    /// <summary>Gets or sets when the player left it out of that day's round, or null. The next day's round has it again by itself.</summary>
    public DateTimeOffset? SkippedAt { get; set; }

    /// <summary>Gets or sets a value indicating whether the player wants no reminders about it.</summary>
    public bool NoReminders { get; set; }

    /// <summary>Gets or sets the crop (<see cref="Crop.Id"/>) the player wants in the patches' free beds, or 0 for nothing.</summary>
    public int FreeBedsGet { get; set; }

    /// <summary>Gets or sets the soil item it's planted in. The better ones are only used up when the player picks them.</summary>
    public uint FreeBedsSoil { get; set; } = Soils.Potting;

    /// <summary>Gets or sets the soils worth more than the player's limit that may be used here since they were asked, or null (<see cref="SoilGuard"/>).</summary>
    public List<uint>? SoilsAllowed { get; set; }

    /// <summary>Gets or sets when the player chose it for the beds free at that time alone, or null when beds get it again after each harvest.</summary>
    public DateTimeOffset? FreeBedsOnce { get; set; }

    /// <summary>Gets the soils that its free beds get.</summary>
    [JsonIgnore]
    public IEnumerable<uint> SoilsUsed => Planters.SelectMany(p => p.Beds).Where(b => b.Then is > 0).Select(b => b.ThenSoil).Concat(FreeBedsGet > 0 ? [FreeBedsSoil] : []);

    /// <summary>Gets whether a bed has to be looked at before anything is used there, because automatic gardening has just been turned on.</summary>
    /// <param name="bed">The bed.</param>
    public bool Looks(Bed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        return LooksFrom is { } from && !(bed.LookedAt > from);
    }

    /// <summary>Gets whether the player left it out of today's round.</summary>
    /// <param name="clock">The time now.</param>
    public bool SkippedToday(GardenClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return SkippedAt is { } at && clock.Days(at) == 0;
    }

    /// <summary>Gets whether a free bed gets the garden's crop, or will once what grows in it is harvested.</summary>
    /// <param name="bed">The bed.</param>
    public bool Fills(Bed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        return FreeBedsOnce is not { } once || (bed.Look == BedLook.Empty && !(bed.EmptySince > once));
    }

    /// <summary>Gets a patch or flowerpot, and adds it when it isn't known yet or is another kind than it was.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="number">Its number as the game counts them, from 1. Patches and flowerpots are counted apart.</param>
    public Planter Planter(PlanterKind kind, int number)
    {
        var pot = kind == PlanterKind.Flowerpot;
        var known = Planters.Find(p => p.Number == number && p.Kind == PlanterKind.Flowerpot == pot);
        if (known?.Kind == kind)
        {
            return known;
        }

        // A patch only goes when its beds are empty, so another kind in its place starts afresh.
        if (known is not null)
        {
            Planters.Remove(known);
        }

        var planter = new Planter { Kind = kind, Number = number, Beds = [.. Enumerable.Range(1, BedsIn(kind)).Select(n => new Bed { Number = n })] };
        Planters.Add(planter);
        Planters.Sort((a, b) => (a.Kind == PlanterKind.Flowerpot, a.Number).CompareTo((b.Kind == PlanterKind.Flowerpot, b.Number)));
        return planter;
    }

    /// <summary>Gets how many beds a kind has.</summary>
    public static int BedsIn(PlanterKind kind) => kind switch
    {
        PlanterKind.Round => 4,
        PlanterKind.Oblong => 6,
        PlanterKind.Deluxe => 8,
        _ => 1,
    };

    /// <summary>Gets the beds beside one, by their numbers. They're counted round the patch, and an oblong one has two that touch across it.</summary>
    /// <param name="kind">The kind of patch.</param>
    /// <param name="bed">The bed's number, from 1.</param>
    public static IReadOnlyList<int> Beside(PlanterKind kind, int bed)
    {
        var beds = BedsIn(kind);
        if (beds == 1 || bed < 1 || bed > beds)
        {
            return [];
        }

        int[] round = [bed == 1 ? beds : bed - 1, bed == beds ? 1 : bed + 1];
        return kind == PlanterKind.Oblong && bed is 2 or 5 ? [.. round, 7 - bed] : round;
    }
}

/// <summary>A garden patch or a flowerpot.</summary>
public sealed class Planter
{
    /// <summary>Gets or sets the kind.</summary>
    public PlanterKind Kind { get; set; }

    /// <summary>Gets or sets its number, as in the game's "1st Bed, 2nd Patch".</summary>
    public int Number { get; set; } = 1;

    /// <summary>Gets or sets its beds, in the game's order. A flowerpot has one.</summary>
    public List<Bed> Beds { get; set; } = [];

    /// <summary>A crop has been planted in one of its beds, beside what grows in the others.</summary>
    /// <param name="number">The bed's number.</param>
    /// <param name="crop">The crop.</param>
    /// <param name="soil">The soil item, or 0 when it isn't known.</param>
    /// <param name="now">When it was planted.</param>
    public void Plant(int number, Crop crop, uint soil, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(crop);
        if (Beds.Find(b => b.Number == number) is not { } bed)
        {
            return;
        }

        bed.Plant(crop, soil, now);
        bed.Beside = BesideOf(bed, now);
    }

    /// <summary>It turns out when the crop in one of its beds was planted, and in what. Nobody had seen that.</summary>
    /// <param name="number">The bed's number.</param>
    /// <param name="soil">The soil item.</param>
    /// <param name="planted">When it was planted.</param>
    public void PlantedAfterAll(int number, uint soil, DateTimeOffset planted)
    {
        if (Beds.Find(b => b.Number == number) is { } bed)
        {
            bed.PlantedAfterAll(soil, planted);
            bed.Beside = BesideOf(bed, planted);
        }
    }

    // The one other crop that stood beside a bed when it was planted, or 0 for none or more than one.
    private int BesideOf(Bed bed, DateTimeOffset planted)
    {
        var near = Garden.Beside(Kind, bed.Number);
        var others = Beds.Where(b => near.Contains(b.Number) && b.Crop != 0 && b.Crop != bed.Crop && b.Look is BedLook.Well or BedLook.Wilting or BedLook.Ready && !(b.PlantedAt > planted)).Select(b => b.Crop).Distinct().ToList();
        return others.Count == 1 ? others[0] : 0;
    }
}

/// <summary>
/// One bed, and what is known about the crop in it. Nobody tells EstateKeeper when a friend waters it, so it keeps what
/// it saw and when, and <see cref="BedReading"/> works out what that means now.
/// </summary>
public sealed class Bed
{
    /// <summary>What a fertilizer takes off the time that's left, as players measured it.</summary>
    public const double FertilizerShare = 0.01;

    /// <summary>How long the game refuses a second fertilizer.</summary>
    public static readonly TimeSpan FertilizerRest = TimeSpan.FromHours(1);

    /// <summary>About how often the game brings its crops up to date, as players measured it.</summary>
    public static readonly TimeSpan GameUpdate = TimeSpan.FromMinutes(63);

    // A crop that still grows this long after its time is a new one of the same kind.
    private static readonly TimeSpan LateAtMost = 3 * GameUpdate;

    /// <summary>Gets or sets its number in the patch, from 1.</summary>
    public int Number { get; set; } = 1;

    /// <summary>Gets or sets the crop (<see cref="Gardening.Crop.Id"/>), or 0 when it's empty or the crop isn't known.</summary>
    public int Crop { get; set; }

    /// <summary>Gets or sets the soil item it was planted in, or 0 when that isn't known.</summary>
    public uint Soil { get; set; }

    /// <summary>Gets or sets the crop that grew beside it when it was planted, which decides what it crosses to. 0 when there was none, more than one kind, or nobody saw it.</summary>
    public int Beside { get; set; }

    /// <summary>Gets or sets what automatic gardening does with this bed, whatever grows in it, or null for the same as in the garden.</summary>
    public TendRule? Rule { get; set; }

    /// <summary>Gets or sets the crop the player wants in this bed when it's free, 0 for none, or null for the same as in the garden.</summary>
    public int? Then { get; set; }

    /// <summary>Gets or sets the soil item that crop is planted in.</summary>
    public uint ThenSoil { get; set; } = Soils.Potting;

    /// <summary>
    /// Gets or sets a value indicating whether another crop was found in it than the one EstateKeeper knew there. Whoever
    /// planted that may be someone else with a key, so it's watered, and never harvested without the player.
    /// </summary>
    public bool ByOthers { get; set; }

    /// <summary>Gets or sets when it was planted, or null when nobody saw that.</summary>
    public DateTimeOffset? PlantedAt { get; set; }

    /// <summary>Gets or sets when it's ready. Without <see cref="PlantedAt"/> it's the latest it can be.</summary>
    public DateTimeOffset? ReadyAt { get; set; }

    /// <summary>Gets or sets when it was last watered, as far as EstateKeeper knows. Planting counts.</summary>
    public DateTimeOffset? WateredAt { get; set; }

    /// <summary>Gets or sets when it was last fertilized, as far as EstateKeeper knows.</summary>
    public DateTimeOffset? FertilizedAt { get; set; }

    /// <summary>Gets or sets how often EstateKeeper saw it fertilized.</summary>
    public int Fertilized { get; set; }

    /// <summary>Gets or sets what it looked like when it was last seen.</summary>
    public BedLook Look { get; set; }

    /// <summary>Gets or sets when it was last seen.</summary>
    public DateTimeOffset? LookedAt { get; set; }

    /// <summary>Gets or sets the earliest it can have started to wilt, while it's seen wilting.</summary>
    public DateTimeOffset? WiltingFrom { get; set; }

    /// <summary>Gets or sets since when it's known to be empty, or null while something grows in it.</summary>
    public DateTimeOffset? EmptySince { get; set; }

    /// <summary>Gets or sets a value indicating whether a plan leaves its crop there once it's ripe, to cross more beside it (<see cref="CrossShares.Mark"/>).</summary>
    [JsonIgnore]
    public bool Stays { get; set; }

    /// <summary>Gets what the crop needs, or null when it's empty or the crop isn't known.</summary>
    [JsonIgnore]
    public Crop? Growing => Crops.Find(Crop);

    /// <summary>A crop has been planted.</summary>
    /// <param name="crop">The crop.</param>
    /// <param name="soil">The soil item, or 0 when it isn't known.</param>
    /// <param name="now">When it was planted. The game waters a new crop by itself.</param>
    public void Plant(Crop crop, uint soil, DateTimeOffset now)
    {
        Clear(now);
        (Crop, Soil, Look, EmptySince) = (crop.Id, soil, BedLook.Well, null);
        (PlantedAt, WateredAt, ReadyAt) = (now, now, now + crop.Grows);
    }

    /// <summary>It turns out when the crop in it was planted, and in what. Nobody had seen that.</summary>
    /// <param name="soil">The soil item.</param>
    /// <param name="planted">When it was planted.</param>
    internal void PlantedAfterAll(uint soil, DateTimeOffset planted)
    {
        (Soil, PlantedAt, WateredAt) = (soil, planted, WateredAt ?? planted);
        ReadyAt = Look == BedLook.Ready ? ReadyAt : planted + Growing?.Grows ?? ReadyAt;
    }

    /// <summary>The crop has been watered. A dead one can't be.</summary>
    public void Water(DateTimeOffset now)
    {
        if (Look is BedLook.Dead or BedLook.Empty)
        {
            return;
        }

        (WateredAt, WiltingFrom) = (now, null);
        if (Look == BedLook.Wilting)
        {
            (Look, LookedAt) = (BedLook.Well, now);
        }
    }

    /// <summary>The crop has been fertilized, so a little of the time that's left is gone.</summary>
    public void Fertilize(DateTimeOffset now)
    {
        (FertilizedAt, Fertilized) = (now, Fertilized + 1);
        if (ReadyAt is { } ready && ready > now)
        {
            ReadyAt = ready - ((ready - now) * FertilizerShare);
        }
    }

    /// <summary>Whether the game takes a fertilizer now, as far as EstateKeeper knows.</summary>
    public bool TakesFertilizer(DateTimeOffset now) => Look is BedLook.Well or BedLook.Wilting && (FertilizedAt is not { } last || now - last >= FertilizerRest);

    /// <summary>The bed is empty: its crop was harvested or removed, or there was none.</summary>
    public void Clear(DateTimeOffset now)
    {
        EmptySince = Look == BedLook.Empty ? EmptySince ?? now : now;
        (Crop, Soil, Beside, Look, LookedAt, Fertilized, ByOthers) = (0, 0, 0, BedLook.Empty, now, 0, false);
        (PlantedAt, ReadyAt, WateredAt, FertilizedAt, WiltingFrom) = (null, null, null, null, null);
    }

    /// <summary>The player says what grows in it, and it does well as far as they know.</summary>
    /// <param name="crop">The crop.</param>
    /// <param name="planted">When it was planted, or null when they don't know that.</param>
    /// <param name="now">When they say so.</param>
    public void Tell(Crop crop, DateTimeOffset? planted, DateTimeOffset now)
    {
        if (Crop != crop.Id || Look is not (BedLook.Well or BedLook.Wilting))
        {
            Clear(now);
        }

        (Crop, Look, LookedAt, EmptySince, ByOthers) = (crop.Id, Look == BedLook.Wilting ? BedLook.Wilting : BedLook.Well, now, null, false);
        if (planted is { } at)
        {
            (PlantedAt, ReadyAt) = (at, at + crop.Grows);

            // A new crop is watered. It has been again since, if it's older than one watering lasts.
            WateredAt = at + crop.Wilts > now && !(WateredAt > at) ? at : WateredAt < at ? null : WateredAt;
        }
        else
        {
            PlantedAt = null;
            ReadyAt ??= now + crop.Grows;
        }
    }

    /// <summary>The bed has been seen in the game.</summary>
    /// <param name="look">What it looks like.</param>
    /// <param name="crop">The crop in it, or null when that can't be told.</param>
    /// <param name="now">When it was seen.</param>
    public void See(BedLook look, Crop? crop, DateTimeOffset now)
    {
        if (look == BedLook.Unseen)
        {
            return;
        }

        if (look == BedLook.Empty)
        {
            Clear(now);
            return;
        }

        // Another crop than before: someone cleared the bed and planted this one, no later than now. A ripe or dead crop
        // can't do well again either, nor can one still grow long after it should have been ready.
        var grows = look is BedLook.Well or BedLook.Wilting;
        if (Look == BedLook.Empty
            || (crop is not null && Crop != 0 && crop.Id != Crop)
            || (grows && (Look is BedLook.Ready or BedLook.Dead || now - ReadyAt > LateAtMost)))
        {
            ByOthers = Look is not (BedLook.Empty or BedLook.Unseen) && Crop != 0;
            Crop = crop?.Id ?? (Look is BedLook.Well or BedLook.Wilting ? Crop : 0);
            (Soil, Beside, PlantedAt, ReadyAt, WateredAt, FertilizedAt, Fertilized, WiltingFrom, Look, LookedAt) = (0, 0, null, null, null, null, 0, null, BedLook.Unseen, null);
        }

        // It was planted at the latest now, so this is the latest it can be ready.
        EmptySince = null;
        Crop = crop?.Id ?? Crop;
        ReadyAt ??= Growing is { } growing ? now + growing.Grows : null;
        if (look == BedLook.Ready)
        {
            ReadyAt = Earlier(ReadyAt, now);
        }
        else if (grows && ReadyAt <= now)
        {
            // It should be ready and isn't: the game gets to it at one of its next updates.
            ReadyAt = now + GameUpdate;
        }

        WiltingFrom = look != BedLook.Wilting ? null : WiltingFrom ?? EarliestWilt(now);
        (Look, LookedAt) = (look, now);
    }

    // It did well when it was last seen, and for its hours after a watering. Neither can be later than now.
    private DateTimeOffset EarliestWilt(DateTimeOffset now)
    {
        var watered = WateredAt + Growing?.Wilts;
        var well = Look == BedLook.Well ? LookedAt : null;
        return Earlier(watered is null || well > watered ? well : watered, now) ?? now - BedReading.DiesAfter;
    }

    private static DateTimeOffset? Earlier(DateTimeOffset? one, DateTimeOffset other) => one is null || one <= other ? one : other;
}
