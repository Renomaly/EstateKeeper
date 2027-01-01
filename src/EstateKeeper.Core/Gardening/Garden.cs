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

    /// <summary>Gets or sets the patches that are in the outdoor storeroom (<see cref="Storeroom"/>).</summary>
    public List<Planter> Stored { get; set; } = [];

    /// <summary>Gets a value indicating whether it has any patch or flowerpot, also one that's stored.</summary>
    [JsonIgnore]
    public bool Any => Planters.Count + Stored.Count > 0;

    /// <summary>Gets or sets when the whole yard was last seen, or null when it never was. A patch that isn't known since then isn't there.</summary>
    public DateTimeOffset? YardSeenAt { get; set; }

    /// <summary>
    /// Gets whether something stands in a bed that nobody has clicked yet, as far as the game has shown it. In a yard that was seen
    /// an empty bed is known to be empty, so the others hold something, also where the game's numbers don't say yet which crop.
    /// </summary>
    /// <param name="planter">The bed's patch or flowerpot.</param>
    /// <param name="bed">The bed.</param>
    public bool Unclicked(Planter planter, Bed bed)
    {
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(bed);
        return bed.Look == BedLook.Unseen && (bed.Taken || (YardSeenAt is not null && planter.Kind != PlanterKind.Flowerpot));
    }

    /// <summary>Gets or sets when the player was last told to water it, so that one round of watering is told once.</summary>
    public DateTimeOffset? WaterToldAt { get; set; }

    /// <summary>Gets or sets what automatic gardening does here, or null when the player hasn't said.</summary>
    public TendRule? Rule { get; set; }

    /// <summary>
    /// Gets or sets when the player turned automatic gardening on. What they did by hand may have been missed, so EstateKeeper
    /// looks at each bed before it first does anything there.
    /// </summary>
    public DateTimeOffset? LooksFrom { get; set; }

    /// <summary>
    /// Gets or sets when the player asked to have it checked again, or null once every bed has been seen since. Until then
    /// nothing is bought or planted for it, whoever does the gardening.
    /// </summary>
    public DateTimeOffset? ChecksFrom { get; set; }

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
        return Checks(bed) || (LooksFrom is { } from && !(bed.SeenAt > from));
    }

    /// <summary>Gets whether a bed is still to be looked at because the player asked to have the garden checked again.</summary>
    /// <param name="bed">The bed.</param>
    public bool Checks(Bed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        return ChecksFrom is { } from && !(bed.SeenAt > from);
    }

    /// <summary>Gets a value indicating whether the player asked to have it checked again, and a bed hasn't been looked at since.</summary>
    [JsonIgnore]
    public bool Checking => ChecksFrom is not null && Planters.Exists(p => p.Beds.Exists(Checks));

    /// <summary>Ends the check once every bed has been seen, so a patch that's put up later isn't part of it.</summary>
    /// <returns>Whether it ended just now.</returns>
    public bool EndCheck()
    {
        if (ChecksFrom is null || Checking)
        {
            return false;
        }

        ChecksFrom = null;
        return true;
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

    /// <summary>Gets what a bed gets once it's free: what the player chose for it, or else what the garden's free beds get.</summary>
    /// <param name="bed">The bed.</param>
    public BedChoice NextIn(Bed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        var (crop, soil, gives) = bed.Then is { } own ? (own, bed.ThenSoil, bed.ThenGives) : Fills(bed) ? (FreeBedsGet, FreeBedsSoil, 0) : (0, 0u, 0);
        return Crops.Find(crop) is { PotOnly: false } known ? new(known, soil, gives) : default;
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
        Add(planter);
        return planter;
    }

    internal void Add(Planter planter)
    {
        Planters.Add(planter);
        Planters.Sort((a, b) => (a.Kind == PlanterKind.Flowerpot, a.Number).CompareTo((b.Kind == PlanterKind.Flowerpot, b.Number)));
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

/// <summary>What a bed gets once it's free.</summary>
/// <param name="Crop">The crop, or null for nothing.</param>
/// <param name="Soil">The soil item it's planted in.</param>
/// <param name="Gives">The crop whose seeds it's to give beside its neighbours, or 0.</param>
public readonly record struct BedChoice(Crop? Crop, uint Soil, int Gives);

/// <summary>A garden patch or a flowerpot.</summary>
public sealed class Planter
{
    /// <summary>Gets or sets the kind.</summary>
    public PlanterKind Kind { get; set; }

    /// <summary>Gets or sets its number, as in the game's "1st Bed, 2nd Patch".</summary>
    public int Number { get; set; } = 1;

    /// <summary>Gets the number that a growing plan knows it by. Patches and flowerpots are counted apart, so a flowerpot's is below zero.</summary>
    [JsonIgnore]
    public int Place => Kind == PlanterKind.Flowerpot ? -Number : Number;

    /// <summary>Gets or sets its beds, in the game's order. A flowerpot has one.</summary>
    public List<Bed> Beds { get; set; } = [];

    /// <summary>Gets or sets its place among the pieces of its yard or its rooms, by which it's known again, or null when it hasn't been seen there.</summary>
    public int? Slot { get; set; }

    /// <summary>Gets or sets the times it was in the outdoor storeroom, the last one while it's still there, or null for none (<see cref="Storeroom"/>).</summary>
    public List<PatchRest>? Rests { get; set; }

    /// <summary>
    /// Gets when something in it really was. The dates of a crop count without its time in the storeroom, so they are later than
    /// that when it has been there since.
    /// </summary>
    /// <param name="at">When it counts as done.</param>
    public DateTimeOffset Really(DateTimeOffset at)
    {
        for (var n = (Rests?.Count ?? 0) - 1; n >= 0; n--)
        {
            var rest = Rests![n];
            at -= at < rest.To ? rest.To - rest.From : TimeSpan.Zero;
        }

        return at;
    }

    /// <summary>Gets what a time counts as for its crops: the other way round from <see cref="Really"/>.</summary>
    /// <param name="at">When something was done.</param>
    public DateTimeOffset Counted(DateTimeOffset at)
    {
        foreach (var rest in Rests ?? [])
        {
            at += at <= rest.From ? rest.To - rest.From : at < rest.To ? rest.To - at : TimeSpan.Zero;
        }

        return at;
    }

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
    internal int BesideOf(Bed bed, DateTimeOffset planted)
    {
        var near = Garden.Beside(Kind, bed.Number);
        var others = Beds.Where(b => near.Contains(b.Number) && b.Crop != 0 && b.Crop != bed.Crop && b.Look is BedLook.Well or BedLook.Wilting or BedLook.Ready or BedLook.Unseen && !(b.PlantedAt > planted)).Select(b => b.Crop).Distinct().ToList();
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

    /// <summary>
    /// About how often the game brings its crops up to date, as players measured it. Each ward has its own minute for that, so
    /// a crop can show as ripe up to this long after its time (seen 54 minutes after it, Aetherphone's developers, 2026-12-22).
    /// </summary>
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
    /// Gets or sets the crop whose seeds that one is to give, beside a crop that grows there (<see cref="CrossBeside"/>), or 0 when
    /// it's not for a cross. It's only planted while it gives them (<see cref="OwnCrosses"/>).
    /// </summary>
    public int ThenGives { get; set; }

    /// <summary>Gets or sets a value indicating whether it gets that crop only the next time, and not again after each harvest.</summary>
    public bool ThenOnce { get; set; }

    /// <summary>Gets or sets a value indicating whether the player leaves its ripe crop there, as a partner for the next seeds beside it.</summary>
    public bool Kept { get; set; }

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

    /// <summary>
    /// Gets or sets a time after which whatever grows in it was watered by someone, though nobody saw that: the bed was still
    /// empty then, or the crop was wilting then and did well later. Planting counts. In an empty bed it's when the game last
    /// showed it as empty.
    /// </summary>
    public DateTimeOffset? WateredSince { get; set; }

    /// <summary>Gets when it was last watered, or null when that isn't known, because someone else has done it since too.</summary>
    [JsonIgnore]
    public DateTimeOffset? LastWatered => WateredSince > WateredAt ? null : WateredAt;

    /// <summary>Gets when the game is sure to show it as ripe: at its next update after <see cref="ReadyAt"/>, or that time itself once it does.</summary>
    [JsonIgnore]
    public DateTimeOffset? RipeBy => Look == BedLook.Ready ? ReadyAt : ReadyAt + GameUpdate;

    /// <summary>Gets or sets when it was last fertilized, as far as EstateKeeper knows.</summary>
    public DateTimeOffset? FertilizedAt { get; set; }

    /// <summary>Gets or sets how often EstateKeeper saw it fertilized.</summary>
    public int Fertilized { get; set; }

    /// <summary>Gets or sets what it looked like when it was last seen.</summary>
    public BedLook Look { get; set; }

    /// <summary>Gets or sets when it was last seen, or when the player last said how it does.</summary>
    public DateTimeOffset? LookedAt { get; set; }

    /// <summary>Gets or sets when the game showed its crop as ripe without a click, sooner than EstateKeeper had reckoned. The player may not have noticed.</summary>
    public DateTimeOffset? RipeSeenAt { get; set; }

    /// <summary>Gets or sets when the game last showed it, or what was done to it. What only the player says doesn't count.</summary>
    public DateTimeOffset? SeenAt { get; set; }

    /// <summary>Gets when anyone last saw it: the game showed it, something was done to it, or the player said how it does.</summary>
    [JsonIgnore]
    public DateTimeOffset? SeenLast => SeenAt > LookedAt ? SeenAt : LookedAt ?? SeenAt;

    /// <summary>Gets or sets what grew in it before, for a harvest that EstateKeeper missed, or null when nobody knows.</summary>
    public BedPast? Had { get; set; }

    /// <summary>Gets or sets the earliest it can have started to wilt, while it's seen wilting.</summary>
    public DateTimeOffset? WiltingFrom { get; set; }

    /// <summary>Gets or sets since when it's known to be empty, or null while something grows in it.</summary>
    public DateTimeOffset? EmptySince { get; set; }

    /// <summary>Gets or sets a value indicating whether a plan leaves its crop there once it's ripe, to cross more beside it (<see cref="CrossShares.Mark"/>).</summary>
    [JsonIgnore]
    public bool StaysForPlan { get; set; }

    /// <summary>Gets a value indicating whether its crop stays there once it's ripe, for a plan or because the player wants that.</summary>
    [JsonIgnore]
    public bool Stays => StaysForPlan || Kept;

    /// <summary>Gets a value indicating whether something stands in it, also when the game has only shown that and not how it does.</summary>
    [JsonIgnore]
    public bool Taken => Look is not (BedLook.Empty or BedLook.Unseen) || Crop != 0;

    /// <summary>Gets what the crop needs, or null when it's empty or the crop isn't known.</summary>
    [JsonIgnore]
    public Crop? Growing => Crops.Find(Crop);

    /// <summary>A crop has been planted.</summary>
    /// <param name="crop">The crop.</param>
    /// <param name="soil">The soil item, or 0 when it isn't known.</param>
    /// <param name="now">When it was planted. The game waters a new crop by itself.</param>
    public void Plant(Crop crop, uint soil, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(crop);
        Clear(now);
        ThenIsDone();
        (Crop, Soil, Look, EmptySince) = (crop.Id, soil, BedLook.Well, null);
        (PlantedAt, WateredAt, WateredSince, ReadyAt) = (now, now, null, now + crop.Grows);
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

        (WateredAt, WateredSince, WiltingFrom, SeenAt) = (now, null, null, now);
        if (Look == BedLook.Wilting)
        {
            (Look, LookedAt) = (BedLook.Well, now);
        }
    }

    /// <summary>The crop has been fertilized, so a little of the time that's left is gone.</summary>
    public void Fertilize(DateTimeOffset now)
    {
        (FertilizedAt, Fertilized, SeenAt) = (now, Fertilized + 1, now);
        if (ReadyAt is { } ready && ready > now)
        {
            ReadyAt = ready - ((ready - now) * FertilizerShare);
        }
    }

    /// <summary>Whether the game takes a fertilizer now, as far as EstateKeeper knows.</summary>
    public bool TakesFertilizer(DateTimeOffset now) => Look is BedLook.Well or BedLook.Wilting && (FertilizedAt is not { } last || now - last >= FertilizerRest);

    /// <summary>The bed is empty: its crop was harvested or removed, or there was none.</summary>
    /// <param name="now">When it was.</param>
    /// <param name="shown">Whether the game showed that for sure, and it isn't only what the player says.</param>
    public void Clear(DateTimeOffset now, bool shown = true)
    {
        Leaves(now);
        EmptySince = Look == BedLook.Empty ? EmptySince ?? now : now;
        (Crop, Soil, Beside, Look, LookedAt, SeenAt, Fertilized, ByOthers) = (0, 0, 0, BedLook.Empty, now, now, 0, false);
        (PlantedAt, ReadyAt, WateredAt, WateredSince, FertilizedAt, WiltingFrom) = (null, null, null, shown ? now : null, null, null);
        (Kept, RipeSeenAt) = (false, null);
    }

    /// <summary>The player chooses what it gets once it's free.</summary>
    /// <param name="crop">The crop, 0 for nothing, or null for what the garden's free beds get.</param>
    /// <param name="soil">The soil item it's planted in.</param>
    /// <param name="gives">The crop whose seeds it's to give beside its neighbours, or 0.</param>
    /// <param name="once">Whether it gets that only the next time.</param>
    public void Choose(int? crop, uint soil = Soils.Potting, int gives = 0, bool once = false) =>
        (Then, ThenSoil, ThenGives, ThenOnce) = (crop, crop > 0 ? soil : Soils.Potting, crop > 0 ? gives : 0, crop > 0 && once);

    /// <summary>The player says what grows in it, and it does well as far as they know.</summary>
    /// <param name="crop">The crop.</param>
    /// <param name="planted">When it was planted, or null when they don't know that.</param>
    /// <param name="now">When they say so.</param>
    public void Tell(Crop crop, DateTimeOffset? planted, DateTimeOffset now)
    {
        if (Crop != crop.Id || Look is not (BedLook.Well or BedLook.Wilting or BedLook.Unseen))
        {
            Clear(now, shown: false);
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
    /// <param name="sure">Whether an empty bed is empty for sure. The game may not have filled in yet what grows there.</param>
    public void See(BedLook look, Crop? crop, DateTimeOffset now, bool sure = true)
    {
        if (look == BedLook.Unseen)
        {
            return;
        }

        if (look == BedLook.Empty)
        {
            Clear(now, sure);
            return;
        }

        // Another crop than before: someone cleared the bed and planted this one, no later than now. A ripe or dead crop
        // can't do well again either, nor can one still grow long after it should have been ready.
        var grows = look is BedLook.Well or BedLook.Wilting;

        // Someone watered it since the game showed it wilting, or cleared the bed since and planted this one.
        var since = (Look == BedLook.Wilting && look == BedLook.Well) || (grows && Look is BedLook.Ready or BedLook.Dead) ? Earlier(SeenAt, LookedAt) : null;
        if (Look == BedLook.Empty
            || (crop is not null && Crop != 0 && crop.Id != Crop)
            || (grows && (Look is BedLook.Ready or BedLook.Dead || now - ReadyAt > LateAtMost)))
        {
            var was = Look is BedLook.Well or BedLook.Wilting ? Crop : 0;
            Another(now);
            Crop = crop?.Id ?? was;
        }

        // A clock that was set back would make it look watered later than it was.
        since ??= WateredSince;
        WateredSince = since > now ? null : since;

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
            // It should be ready and isn't: the game gets to it at its next update.
            ReadyAt = now;
        }

        WiltingFrom = look != BedLook.Wilting ? null : WiltingFrom ?? EarliestWilt(now);
        (Look, LookedAt, SeenAt, RipeSeenAt) = (look, now, now, null);
    }

    /// <summary>The game shows from afar that its crop is ripe.</summary>
    /// <param name="crop">The crop in it, or null when that's known.</param>
    /// <param name="now">When it was seen.</param>
    public void Ripens(Crop? crop, DateTimeOffset now)
    {
        var sooner = BedReading.Of(this, now).State is not (BedState.Ready or BedState.Stays);
        See(BedLook.Ready, crop, now);
        RipeSeenAt = sooner ? now : null;
    }

    /// <summary>
    /// The game shows that something grows in it, or what, and not how it does. That's worth nothing when EstateKeeper knows of
    /// such a crop there. Else it says so, until the bed is looked at.
    /// </summary>
    /// <param name="crop">The crop in it, or null when that can't be told.</param>
    /// <param name="now">When it was seen.</param>
    /// <returns>Whether that's news.</returns>
    public bool Notice(Crop? crop, DateTimeOffset now)
    {
        if (Look == BedLook.Unseen ? crop is null || Crop == crop.Id : Look != BedLook.Empty && (crop is null || Crop == 0 || Crop == crop.Id))
        {
            var knows = crop is null || Crop == crop.Id;
            Crop = crop?.Id ?? Crop;
            ReadyAt ??= now + Growing?.Grows;
            return !knows;
        }

        // It was planted at the latest now, so this is the latest it can be ready.
        Another(now);
        (Crop, EmptySince) = (crop?.Id ?? 0, null);
        ReadyAt = now + Growing?.Grows;
        return true;
    }

    /// <summary>Whether it's known to have been watered less than this long ago.</summary>
    internal bool WateredWithin(TimeSpan? time, DateTimeOffset now) => now - WateredAt < time || now - WateredSince < time;

    /// <summary>It was taken for ripe, and the game says that it still grows.</summary>
    internal void NotRipe() => (Look, RipeSeenAt) = (Look == BedLook.Ready ? BedLook.Well : Look, null);

    /// <summary>The game refuses a fertilizer: someone gave it one within the last hour.</summary>
    /// <param name="now">When it said so.</param>
    public void RefusesFertilizer(DateTimeOffset now) => FertilizedAt = TakesFertilizer(now) ? now : FertilizedAt;

    /// <summary>It was in the storeroom for a while, so everything its crop's time is reckoned from is later by that. When the bed was emptied and seen stays true.</summary>
    /// <param name="by">How long.</param>
    internal void Move(TimeSpan by) =>
        (PlantedAt, ReadyAt, WateredAt, WateredSince, FertilizedAt, WiltingFrom, LookedAt) = (PlantedAt + by, ReadyAt + by, WateredAt + by, WateredSince + by, FertilizedAt + by, WiltingFrom + by, LookedAt + by);

    /// <summary>Gets a copy of it, to put it back as it was.</summary>
    internal Bed Copy() => (Bed)MemberwiseClone();

    // Another crop stands in it than the one that was known, or one in a bed that was empty, and nobody saw it planted.
    private void Another(DateTimeOffset now)
    {
        Leaves(now);
        ThenIsDone();
        (Kept, RipeSeenAt) = (false, null);
        ByOthers = Look is not (BedLook.Empty or BedLook.Unseen) && Crop != 0;

        // It was planted since the bed was empty, and that waters it.
        WateredSince = Look == BedLook.Empty ? WateredSince : null;
        (Soil, Beside, PlantedAt, ReadyAt, WateredAt, FertilizedAt, Fertilized, WiltingFrom, Look, LookedAt) = (0, 0, null, null, null, null, 0, null, BedLook.Unseen, null);
    }

    // What was chosen for one planting alone is done with it.
    private void ThenIsDone()
    {
        if (ThenOnce)
        {
            Choose(null);
        }
    }

    // What grew in it is gone, whoever took it.
    private void Leaves(DateTimeOffset now) => Had = Growing is null || Look is BedLook.Empty or BedLook.Dead ? Had : new(Crop, Soil, Beside, PlantedAt, now);

    // It did well at the game's last update before it was last seen, and for its hours after a watering. Neither can be later than now.
    // Seen well a little after its time, the game only hadn't come to it yet.
    private DateTimeOffset EarliestWilt(DateTimeOffset now)
    {
        var dry = LastWatered + Growing?.Wilts;
        var well = Look == BedLook.Well && !(LookedAt <= dry + GameUpdate) ? LookedAt - GameUpdate : null;
        var latest = new[] { well, dry, WateredSince + Growing?.Wilts }.Max();
        return Earlier(latest, now) ?? now - BedReading.DiesAfter;
    }

    private static DateTimeOffset? Earlier(DateTimeOffset? one, DateTimeOffset? other) => one <= other ? one : one is null ? null : other;
}

/// <summary>What grew in a bed before. Saved.</summary>
/// <param name="Crop">The crop.</param>
/// <param name="Soil">The soil item, or 0 when that isn't known.</param>
/// <param name="Beside">The crop beside it when it was planted, or 0.</param>
/// <param name="PlantedAt">When it was planted, or null when nobody saw that.</param>
/// <param name="GoneAt">When it was gone at the latest.</param>
public sealed record BedPast(int Crop, uint Soil, int Beside, DateTimeOffset? PlantedAt, DateTimeOffset GoneAt);
