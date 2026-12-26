using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>
/// A plan the player uses to grow crossbred seeds, or the crops from them. Which two crops are crossed for each seed on the
/// way stays the same. What's planted next is worked out again after every harvest (<see cref="CrossCourse"/>), and Tend the
/// garden plants it. Saved.
/// </summary>
public sealed class CrossUse
{
    /// <summary>Gets or sets the crop that's wanted.</summary>
    public int Target { get; set; }

    /// <summary>Gets or sets how many are wanted.</summary>
    public int Wanted { get; set; }

    /// <summary>Gets or sets a value indicating whether the crops themselves are wanted, and not only their seeds.</summary>
    public bool Crops { get; set; }

    /// <summary>Gets or sets which way the player chose.</summary>
    public CrossWayKind Way { get; set; }

    /// <summary>Gets or sets when the player started to use it.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>Gets or sets which two crops are crossed for each crop on the way. The seeds of all others are bought or gathered.</summary>
    public Dictionary<int, CrossPair> Route { get; set; } = [];

    /// <summary>Gets or sets how many of its seeds and soils the player had when it started. Those don't count towards what they spend.</summary>
    public Dictionary<uint, int> Had { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the player paused it: its crops are still watered and harvested, and nothing new is planted.</summary>
    public bool Paused { get; set; }

    /// <summary>Gets or sets a value indicating whether its beds stay empty while it's paused. Otherwise the player's other plans use them until it goes on.</summary>
    public bool KeepsBeds { get; set; }

    /// <summary>Gets or sets what it may do by itself.</summary>
    public CrossLimits? Limits { get; set; }

    /// <summary>Gets or sets a change that waits for the player's OK, or null. Until then its crops are watered and harvested, and nothing new is planted.</summary>
    public CrossAsked? Asks { get; set; }

    /// <summary>Gets or sets what the last harvest changed, or null.</summary>
    public CrossNews? News { get; set; }

    /// <summary>Gets or sets when it was likely to be done at the earliest and at the latest, as it was last worked out.</summary>
    public DateTimeOffset? Early { get; set; }

    /// <summary>Gets or sets the latest of the two.</summary>
    public DateTimeOffset? Late { get; set; }

    /// <summary>Gets or sets how many of the wanted crops have been harvested, when it's the crops the player wants.</summary>
    public int Grown { get; set; }

    /// <summary>Gets or sets when the player had what they wanted, or null until then.</summary>
    public DateTimeOffset? DoneAt { get; set; }

    /// <summary>Gets or sets every patch it planted, in order, and then what it's likely to plant next.</summary>
    public List<CrossPlanting> Plantings { get; set; } = [];

    /// <summary>Gets what it's for.</summary>
    internal CrossAim Aim => new(Target, Wanted, Crops);
}

/// <summary>One patch of a plan in use, planted once with two crops by turns, or with the wanted crop itself. Saved.</summary>
public sealed class CrossPlanting
{
    /// <summary>Gets or sets its step, from 1. Patches that are planted one beside the other share it.</summary>
    public int Step { get; set; }

    /// <summary>Gets or sets the home the patch is at.</summary>
    public Guid Home { get; set; }

    /// <summary>Gets or sets the patch's number there.</summary>
    public int Patch { get; set; } = 1;

    /// <summary>Gets or sets the crop of the first bed and every second one after it.</summary>
    public int One { get; set; }

    /// <summary>Gets or sets the crop of the beds between them, or the same one when the wanted crop itself grows there.</summary>
    public int Other { get; set; }

    /// <summary>Gets or sets the crop the plan wants from it.</summary>
    public int Gives { get; set; }

    /// <summary>Gets or sets how many of its beds are planted, from the first one on, or 0 for all of them.</summary>
    public int Beds { get; set; }

    /// <summary>Gets or sets when it's to be planted. Until then the patch waits for something: other crops in it, or the seeds of another harvest.</summary>
    public DateTimeOffset From { get; set; }

    /// <summary>Gets or sets when it's likely to be harvested.</summary>
    public DateTimeOffset To { get; set; }

    /// <summary>Gets or sets how many of what the plan wants it's likely to give.</summary>
    public double Likely { get; set; }

    /// <summary>Gets or sets when its first bed was planted, or null while it hasn't been.</summary>
    public DateTimeOffset? PlantedAt { get; set; }

    /// <summary>Gets or sets when nothing of it was left in the patch, or null until then.</summary>
    public DateTimeOffset? HarvestedAt { get; set; }

    /// <summary>Gets or sets how many of what the plan wants it gave, or null when nobody saw that.</summary>
    public int? Got { get; set; }

    /// <summary>Gets a value indicating whether the wanted crop itself grows there, and nothing is crossed.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Grows => One == Other;

    /// <summary>Gets the crop of a bed, or null for one it leaves empty.</summary>
    /// <param name="bed">The bed's number, from 1.</param>
    public Crop? CropOf(int bed) => Beds > 0 && bed > Beds ? null : Gardening.Crops.Find(bed % 2 == 1 ? One : Other);

    /// <summary>Gets the soil of a bed. The first one has nothing beside it yet to cross with, and gets the plain one. For the others any crossing soil will do.</summary>
    /// <param name="bed">The bed's number, from 1.</param>
    public uint SoilOf(int bed) => bed == 1 || Grows ? Soils.Potting : Soils.Best.Item;

    /// <summary>Gets how many beds of a patch it plants.</summary>
    /// <param name="kind">The patch's kind.</param>
    public int BedsOf(PlanterKind kind) => Beds > 0 ? Math.Min(Beds, Garden.BedsIn(kind)) : Garden.BedsIn(kind);

    /// <summary>Gets how many of what the plan wants a patch gives at most. The first bed has no neighbour yet, so it's never crossed.</summary>
    /// <param name="kind">The patch's kind.</param>
    public int UpTo(PlanterKind kind) => BedsOf(kind) - (Grows ? 0 : 1);
}

/// <summary>What a plan has Tend the garden do in one garden.</summary>
/// <param name="Patches">The numbers of the patches that are the plan's, until it's done with them.</param>
/// <param name="Steps">The beds to plant now, in order.</param>
/// <param name="Lacks">The first item that's missing for a patch whose turn it is, or 0.</param>
public sealed record CrossTending(IReadOnlySet<int> Patches, IReadOnlyList<TendStep> Steps, uint Lacks)
{
    /// <summary>Gets a garden that no plan uses.</summary>
    public static CrossTending None { get; } = new(new HashSet<int>(), [], 0);

    /// <summary>Gets how many of an item its beds take.</summary>
    public int Takes(uint item) => Steps.Count(s => s.Crop!.Seed == item) + Steps.Count(s => s.Soil == item);
}

/// <summary>How far a plan in use is. That follows from what grows in its patches, whoever planted and harvested it.</summary>
/// <param name="use">The plan.</param>
/// <param name="homes">The player's homes, and those shared with them.</param>
/// <param name="now">The time now.</param>
public sealed class CrossProgress(CrossUse use, IReadOnlyCollection<Estate> homes, DateTimeOffset now)
{
    // One bed alone can't be crossed.
    private const int LeastBeds = 2;

    /// <summary>Gets a value indicating whether the player has what they wanted.</summary>
    public bool Done => use.DoneAt is not null;

    /// <summary>Gets the plantings that are in the ground, the one that's ready first in front.</summary>
    public IReadOnlyList<CrossPlanting> Growing => [.. use.Plantings.Where(p => p.PlantedAt is not null && !Over(p)).OrderBy(ReadyAt)];

    /// <summary>Gets the plantings that come next, in order.</summary>
    public IReadOnlyList<CrossPlanting> Later => [.. use.Plantings.Where(p => p.PlantedAt is null)];

    /// <summary>Gets the step it's at: the one that grows, else the next one, or the last one when it's done.</summary>
    public int Step => (Growing.OrderByDescending(p => p.Step).FirstOrDefault() ?? Later.FirstOrDefault() ?? use.Plantings.LastOrDefault())?.Step ?? 1;

    /// <summary>Gets how many steps it's likely to have. Growing the wanted crops themselves comes after them.</summary>
    public int Steps => Math.Max(1, use.Plantings.Where(p => !p.Grows).Select(p => p.Step).DefaultIfEmpty(use.Plantings.Count == 0 ? 1 : use.Plantings.Max(p => p.Step)).Max());

    /// <summary>Gets the first patch that can be planted now, or null when all of them have to wait for a harvest.</summary>
    public CrossPlanting? Next => Later.FirstOrDefault(p => Turn(p.Home, p.Patch) == p);

    /// <summary>Gets the patches it isn't done with yet, and whether something of it grows there.</summary>
    public IReadOnlyList<(Guid Home, int Patch, bool Grows)> Patches =>
        [.. use.Plantings.Where(p => !Over(p)).GroupBy(p => (p.Home, p.Patch)).Select(g => (g.Key.Home, g.Key.Patch, g.Any(p => p.PlantedAt is not null)))];

    /// <summary>
    /// Gets the beds of a patch that are its own: those its crops stand in, and the free ones. Where something else still
    /// grows, the plan waits for the harvest.
    /// </summary>
    /// <param name="home">The home.</param>
    /// <param name="patch">The patch's number.</param>
    public IReadOnlySet<int> BedsOf(Guid home, int patch)
    {
        if (use.Plantings.Find(p => p.Home == home && p.Patch == patch && !Over(p)) is not { } planting || PlanterOf(planting) is not { } planter)
        {
            return new HashSet<int>();
        }

        return planter.Beds.Where(b => b.Look is BedLook.Empty or BedLook.Unseen || b.PlantedAt >= planting.PlantedAt).Select(b => b.Number).ToHashSet();
    }

    /// <summary>Gets how many seeds and soils everything takes that it still plants, and the seeds it's for. What can be any of the crossing soils counts as the best one.</summary>
    public IReadOnlyDictionary<uint, int> Takes
    {
        get
        {
            Dictionary<uint, int> takes = [];
            foreach (var (planting, bed) in from planting in use.Plantings where !Over(planting) let planter = PlanterOf(planting) where planter is not null from bed in planter.Beds where Open(planting, bed) select (planting, bed))
            {
                Add(planting.CropOf(bed.Number)!.Seed, 1);
                Add(planting.SoilOf(bed.Number), 1);
            }

            if (!Done && !use.Crops && Crops.Find(use.Target) is { } target)
            {
                Add(target.Seed, use.Wanted);
            }

            return takes;

            void Add(uint item, int count) => takes[item] = takes.GetValueOrDefault(item) + count;
        }
    }

    /// <summary>Gets what it plants next in each of its patches, for the week ahead. What a harvest gives can still change that.</summary>
    public IReadOnlyList<PlannedPatch> Ahead => use.Paused || use.Asks is not null || Done ? [] :
    [
        .. from planting in Later.DistinctBy(p => (p.Home, p.Patch))
           select new PlannedPatch(planting.Home, planting.Patch, planting.From > now ? planting.From : now, planting.Step, planting.CropOf, planting.SoilOf),
    ];

    /// <summary>
    /// Gets how much later than expected it goes on, because something is ripe or could be planted and the player hasn't been
    /// there yet. Its dates move by that.
    /// </summary>
    public TimeSpan Behind
    {
        get
        {
            var due = Growing.Select(p => ReadyAt(p) + CrossOutlook.Waits).Append(Next?.From).OfType<DateTimeOffset>().DefaultIfEmpty(now).Min();
            return use.Paused || Done || due >= now ? TimeSpan.Zero : now - due;
        }
    }

    /// <summary>Gets when the last crop of a planting is ready, or null when nobody knows.</summary>
    /// <param name="planting">The planting, in the ground.</param>
    public DateTimeOffset? ReadyAt(CrossPlanting planting)
    {
        ArgumentNullException.ThrowIfNull(planting);
        return Standing(planting).Max(b => b.ReadyAt);
    }

    /// <summary>Gets the beds of a planting that haven't been harvested yet.</summary>
    /// <param name="planting">The planting, in the ground.</param>
    public IReadOnlyList<Bed> Standing(CrossPlanting planting)
    {
        ArgumentNullException.ThrowIfNull(planting);
        return planting.PlantedAt is { } planted && planting.HarvestedAt is null ? PlanterOf(planting)?.Beds.FindAll(b => b.Look != BedLook.Empty && b.PlantedAt >= planted) ?? [] : [];
    }

    /// <summary>Gets the beds of a planting that was begun and still lacks seeds or soils for them.</summary>
    /// <param name="planting">The planting, in the ground.</param>
    public IReadOnlyList<Bed> Bare(CrossPlanting planting)
    {
        ArgumentNullException.ThrowIfNull(planting);
        return planting.PlantedAt is not null && !Over(planting) ? PlanterOf(planting)?.Beds.FindAll(b => Open(planting, b)) ?? [] : [];
    }

    /// <summary>Gets whether some of a planting has been harvested, and the rest still stands.</summary>
    /// <param name="planting">The planting, in the ground.</param>
    public bool Halved(CrossPlanting planting)
    {
        ArgumentNullException.ThrowIfNull(planting);
        return PlanterOf(planting) is { } planter && Standing(planting).Count + Bare(planting).Count is > 0 and var left && left < planting.BedsOf(planter.Kind);
    }

    /// <summary>Gets the home a planting is at, or null when it's gone.</summary>
    /// <param name="planting">The planting.</param>
    public Estate? HomeOf(CrossPlanting planting)
    {
        ArgumentNullException.ThrowIfNull(planting);
        return homes.FirstOrDefault(h => h.Id == planting.Home);
    }

    /// <summary>Gets the patch a planting is in, or null when it's gone.</summary>
    /// <param name="planting">The planting.</param>
    public Planter? PlanterOf(CrossPlanting planting) => HomeOf(planting)?.Garden?.Planters.Find(p => p.Kind != PlanterKind.Flowerpot && p.Number == planting.Patch);

    /// <summary>Notes which patches have been planted and harvested.</summary>
    /// <param name="mine">Whether a patch is this plan's now, when there are more plans, or null.</param>
    /// <param name="log">What the player's harvests gave, or null.</param>
    /// <returns>Whether there was something new, and what was harvested.</returns>
    public (bool New, IReadOnlyList<CrossPlanting> Harvested) Observe(Func<Guid, int, bool>? mine = null, HarvestLog? log = null)
    {
        // First what's over: the next one may grow the same crops there.
        List<CrossPlanting> harvested = [];
        foreach (var planting in use.Plantings.Where(p => p.HarvestedAt is null && Over(p)))
        {
            planting.HarvestedAt = now;

            // Its two crops are seldom ripe on the same day, so it's often harvested on two visits.
            var gave = log?.Latest.FindAll(h => !h.Pot && h.Home == planting.Home && h.Patch == planting.Patch && h.At >= planting.PlantedAt) ?? [];
            planting.Got = gave.Count == 0 ? null : gave.Sum(h => (planting.Grows ? h.Crops : h.Seeds).GetValueOrDefault(planting.Gives));
            if (planting.Grows)
            {
                use.Grown += planting.Got ?? (PlanterOf(planting) is { } planter ? planting.UpTo(planter.Kind) : 0);
            }

            harvested.Add(planting);
        }

        var found = harvested.Count > 0;
        foreach (var planting in Later.DistinctBy(p => (p.Home, p.Patch)).Where(p => mine?.Invoke(p.Home, p.Patch) != false))
        {
            if (Turn(planting.Home, planting.Patch, begins: true) != planting || PlanterOf(planting) is not { } planter)
            {
                continue;
            }

            // Crops of an earlier time, or others than the plan's, are none of it.
            var grown = planter.Beds.Where(b => b.Look != BedLook.Empty).ToList();
            var planted = grown.Where(b => planting.CropOf(b.Number) is { } crop && b.Crop == crop.Id && b.PlantedAt >= use.StartedAt).ToList();
            if (planted.Count > 0 && planted.Count == grown.Count)
            {
                planting.PlantedAt = planted.Min(b => b.PlantedAt);
                found = true;
            }
        }

        return (found, harvested);
    }

    /// <summary>Gets what there is to plant in a garden.</summary>
    /// <param name="home">The home.</param>
    /// <param name="harvests">Whether crops that are ready are harvested before that.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    /// <param name="holds">Whether nothing may be used in a bed, because a round broke off there (<see cref="RoundCheck.Holds"/>), or null.</param>
    /// <param name="mine">Whether a patch is this plan's now, when there are more plans, or null.</param>
    public CrossTending In(Estate home, bool harvests, Func<uint, int> held, Func<Bed, bool>? holds = null, Func<Guid, int, bool>? mine = null)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(held);
        var patches = use.Plantings.Where(p => p.Home == home.Id && !Over(p)).Select(p => p.Patch).ToHashSet();
        if (patches.Count == 0)
        {
            return CrossTending.None;
        }

        List<TendStep> steps = [];
        var lacks = 0u;
        foreach (var number in patches.Order().Where(p => !use.Paused && use.Asks is null && mine?.Invoke(home.Id, p) != false))
        {
            if (Turn(home.Id, number, harvests) is not { } planting || PlanterOf(planting) is not { } planter)
            {
                continue;
            }

            // A new step takes the whole patch. One that was begun goes on with the beds that haven't been planted since.
            var begun = planting.PlantedAt;
            if (begun is null && !planter.Beds.All(b => b.Look == BedLook.Empty || (harvests && Ready(b))))
            {
                continue;
            }

            List<TendStep> beds = [];
            foreach (var bed in planter.Beds.Where(b => holds?.Invoke(b) != true && Open(planting, b)))
            {
                // Every bed after the first has a crop beside it to cross with. Without the next seed the ones after it wait too.
                var crop = planting.CropOf(bed.Number)!;
                uint[] soils = [.. planting.SoilOf(bed.Number) == Soils.Potting ? [Soils.Potting] : Array.Empty<uint>(), .. Soils.ForCrossing.Select(s => s.Item)];
                var soil = Array.Find(soils, s => Left(s) > 0);
                if (Left(crop.Seed) <= 0 || soil == 0)
                {
                    lacks = lacks != 0 ? lacks : Left(crop.Seed) > 0 ? soils[0] : Comes(crop) ? 0 : crop.Seed;
                    break;
                }

                beds.Add(new(planter, bed, TendJob.Plant, crop, soil));
            }

            if (begun is not null || planting.Grows || beds.Count >= LeastBeds)
            {
                steps.AddRange(beds);
            }

            int Left(uint item) => held(item) - steps.Concat(beds).Count(s => s.Crop!.Seed == item || s.Soil == item);
        }

        return new(patches, steps, lacks);
    }

    // Seeds that a harvest is about to give don't have to be bought.
    private bool Comes(Crop crop) => Growing.Any(p => !p.Grows && p.Gives == crop.Id);

    // The planting a patch is at: the one that grows there, or the next one once it's time for it. What's ready at that home
    // can count as harvested, and what the player plants early counts too.
    private CrossPlanting? Turn(Guid home, int patch, bool harvests = false, bool begins = false)
    {
        var there = use.Plantings.Where(p => p.Home == home && p.Patch == patch).ToList();
        var next = there.Find(p => !Over(p, harvests ? home : null));
        return next is null || next.PlantedAt is not null || next.From <= now || begins || (harvests && there.Exists(p => !Over(p) && Over(p, home))) ? next : null;
    }

    // A planting that was begun goes on with the beds that haven't been planted since.
    private static bool Open(CrossPlanting planting, Bed bed) =>
        planting.CropOf(bed.Number) is not null && (planting.PlantedAt is not { } begun || (bed.Look == BedLook.Empty && bed.EmptySince < begun));

    // It has been planted, and nothing of it is left in the patch.
    private bool Over(CrossPlanting planting, Guid? harvested = null)
    {
        if (planting.PlantedAt is not { } planted)
        {
            return false;
        }

        return planting.HarvestedAt is not null
            || (PlanterOf(planting) is { } planter && !planter.Beds.Any(b => b.Look != BedLook.Empty && b.PlantedAt >= planted && !(harvested == planting.Home && Ready(b))));
    }

    // Someone else's crop is theirs to harvest, and the plan waits for that.
    private bool Ready(Bed bed) => !bed.ByOthers && BedReading.Of(bed, now).State == BedState.Ready;
}
