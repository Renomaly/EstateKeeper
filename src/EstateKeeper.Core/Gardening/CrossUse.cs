using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>A crossbreeding plan the player uses: Tend the garden plants each of its patches when its turn comes. Saved.</summary>
public sealed class CrossUse
{
    /// <summary>Gets or sets the crop whose seeds are wanted.</summary>
    public int Target { get; set; }

    /// <summary>Gets or sets how many seeds are wanted.</summary>
    public int Wanted { get; set; }

    /// <summary>Gets or sets what the plan was made to be best at.</summary>
    public CrossGoal Goal { get; set; }

    /// <summary>Gets or sets when the player started to use it.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>Gets or sets how many steps one round has.</summary>
    public int StepsInRound { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether the player paused it: its crops are still watered and harvested, and nothing new is planted.</summary>
    public bool Paused { get; set; }

    /// <summary>Gets or sets a value indicating whether its beds stay empty while it's paused. Otherwise the player's other plans use them until it goes on.</summary>
    public bool KeepsBeds { get; set; }

    /// <summary>Gets or sets what it may do by itself, or null for a plan that always stays as it was made.</summary>
    public CrossLimits? Limits { get; set; }

    /// <summary>Gets or sets a change that waits for the player's OK, or null. Until then its crops are watered and harvested, and nothing new is planted.</summary>
    public CrossChange? Asks { get; set; }

    /// <summary>Gets or sets every patch of every round, in order.</summary>
    public List<CrossPlanting> Plantings { get; set; } = [];

    /// <summary>Uses a plan, or returns null when it needs a patch the player doesn't have.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="goal">What it was made to be best at.</param>
    /// <param name="now">The time now.</param>
    public static CrossUse? Of(CrossPlan plan, CrossGoal goal, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Steps.Any(s => s.Beds.Any(b => b.Patch.Home is null)))
        {
            return null;
        }

        var steps = plan.Steps.Count;
        return new()
        {
            Target = plan.Target.Id,
            Wanted = plan.Wanted,
            Goal = goal,
            StartedAt = now,
            StepsInRound = steps,
            Plantings =
            [
                .. from round in Enumerable.Range(0, plan.Rounds)
                   from step in Enumerable.Range(0, steps)
                   from bed in plan.Steps[step].Beds
                   select new CrossPlanting { Step = (round * steps) + step + 1, Home = bed.Patch.Home!.Id, Patch = bed.Patch.Number, One = bed.Pair.One, Other = bed.Pair.Other, Gives = bed.Gives.Id },
            ],
        };
    }
}

/// <summary>One patch of a plan in use, planted once with two crops by turns. Saved.</summary>
public sealed class CrossPlanting
{
    /// <summary>Gets or sets its step, from 1 and counted on through the rounds. A step starts once the one before it is harvested.</summary>
    public int Step { get; set; }

    /// <summary>Gets or sets the home the patch is at.</summary>
    public Guid Home { get; set; }

    /// <summary>Gets or sets the patch's number there.</summary>
    public int Patch { get; set; } = 1;

    /// <summary>Gets or sets the crop of the first bed and every second one after it.</summary>
    public int One { get; set; }

    /// <summary>Gets or sets the crop of the beds between them.</summary>
    public int Other { get; set; }

    /// <summary>Gets or sets the crop whose seeds the plan wants from it.</summary>
    public int Gives { get; set; }

    /// <summary>Gets or sets when its first bed was planted, or null while it hasn't been.</summary>
    public DateTimeOffset? PlantedAt { get; set; }

    /// <summary>Gets or sets when nothing of it was left in the patch, or null until then.</summary>
    public DateTimeOffset? HarvestedAt { get; set; }

    /// <summary>Gets the crop of a bed.</summary>
    /// <param name="bed">The bed's number, from 1.</param>
    public int CropOf(int bed) => bed % 2 == 1 ? One : Other;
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

    /// <summary>Gets a value indicating whether every patch has been planted and harvested.</summary>
    public bool Done => use.Plantings.All(p => Over(p));

    /// <summary>Gets the step it's at, or the last one when it's done.</summary>
    public int Step => use.Plantings.FirstOrDefault(p => !Over(p))?.Step ?? Steps;

    /// <summary>Gets how many steps it has, with all rounds.</summary>
    public int Steps => use.Plantings.Count == 0 ? 1 : use.Plantings.Max(p => p.Step);

    /// <summary>Gets the home of the first patch that's still to be planted in that step, or null when all of it grows.</summary>
    public Estate? Next => use.Plantings.FirstOrDefault(p => p.Step == Step && p.PlantedAt is null) is { } next ? Home(next) : null;

    /// <summary>Gets when the last crop of that step is ready, as far as it's planted.</summary>
    public DateTimeOffset? GrowsUntil => use.Plantings.Where(p => p.Step == Step && p.PlantedAt is not null).SelectMany(p => PlanterOf(p)?.Beds ?? []).Max(b => b.ReadyAt);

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
                Add(Crops.Find(planting.CropOf(bed.Number))!.Seed, 1);
                Add(bed.Number == 1 ? Soils.Potting : Soils.Best.Item, 1);
            }

            if (!Done && Crops.Find(use.Target) is { } target)
            {
                Add(target.Seed, use.Wanted);
            }

            return takes;

            void Add(uint item, int count) => takes[item] = takes.GetValueOrDefault(item) + count;
        }
    }

    /// <summary>
    /// Gets what it plants next, for the week ahead: what's left of the step it's at, or the one after it once all of that
    /// grows. What a harvest gives can change the ones after that.
    /// </summary>
    public IReadOnlyList<PlannedPatch> Ahead
    {
        get
        {
            if (use.Paused || use.Asks is not null || Done)
            {
                return [];
            }

            var begun = use.Plantings.Where(p => p.Step == Step).All(p => p.PlantedAt is not null);
            var start = begun ? GrowsUntil is { } until && until > now ? until : now : now;
            return
            [
                .. from planting in use.Plantings
                   where planting.PlantedAt is null && planting.Step == (begun ? Step + 1 : Step)
                   let ready = PlanterOf(planting)?.Beds.Where(b => b.Look is not (BedLook.Empty or BedLook.Dead or BedLook.Ready)).Max(b => b.ReadyAt)
                   select new PlannedPatch(planting.Home, planting.Patch, ready > start ? ready.Value : start, planting.Step, b => Crops.Find(planting.CropOf(b)), b => b == 1 ? Soils.Potting : Soils.Best.Item),
            ];
        }
    }

    /// <summary>Notes which patches have been planted and harvested. Returns whether there was something new.</summary>
    /// <param name="mine">Whether a patch is this plan's now, when there are more plans, or null.</param>
    public bool Observe(Func<Guid, int, bool>? mine = null)
    {
        // First what's over: the next step may grow the same crops there.
        var found = false;
        foreach (var planting in use.Plantings.Where(p => p.HarvestedAt is null && Over(p)))
        {
            planting.HarvestedAt = now;
            found = true;
        }

        foreach (var planting in use.Plantings.Where(p => p.PlantedAt is null).DistinctBy(p => (p.Home, p.Patch)).Where(p => mine?.Invoke(p.Home, p.Patch) != false).ToList())
        {
            if (Turn(planting.Home, planting.Patch) != planting || PlanterOf(planting) is not { } planter)
            {
                continue;
            }

            // Crops of an earlier time, or others than the plan's, are none of it.
            var grown = planter.Beds.Where(b => b.Look != BedLook.Empty).ToList();
            var planted = grown.Where(b => b.Crop == planting.CropOf(b.Number) && b.PlantedAt >= use.StartedAt).ToList();
            if (planted.Count > 0 && planted.Count == grown.Count)
            {
                planting.PlantedAt = planted.Min(b => b.PlantedAt);
                found = true;
            }
        }

        return found;
    }

    /// <summary>Gets what there is to plant in a garden.</summary>
    /// <param name="home">The home.</param>
    /// <param name="harvests">Whether crops that are ready are harvested before that.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    /// <param name="away">When the player is away from the garden, or null. Crops that would die until they're back wait for them.</param>
    /// <param name="holds">Whether nothing may be used in a bed, because a round broke off there (<see cref="RoundCheck.Holds"/>), or null.</param>
    /// <param name="mine">Whether a patch is this plan's now, when there are more plans, or null.</param>
    public CrossTending In(Estate home, bool harvests, Func<uint, int> held, GardenBreak? away = null, Func<Bed, bool>? holds = null, Func<Guid, int, bool>? mine = null)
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

            // Both crops have to live, because they cross with each other.
            if (away is not null && !(away.Keeps(Crops.Find(planting.One)!, now) && away.Keeps(Crops.Find(planting.Other)!, now)))
            {
                continue;
            }

            List<TendStep> beds = [];
            foreach (var bed in planter.Beds.Where(b => holds?.Invoke(b) != true && Open(planting, b)))
            {
                // Every bed after the first has a crop beside it to cross with. Without the next seed the ones after it wait too.
                var crop = Crops.Find(planting.CropOf(bed.Number))!;
                uint[] soils = [.. bed.Number == 1 ? [Soils.Potting] : Array.Empty<uint>(), .. Soils.ForCrossing.Select(s => s.Item)];
                var soil = Array.Find(soils, s => Left(s) > 0);
                if (Left(crop.Seed) <= 0 || soil == 0)
                {
                    lacks = lacks != 0 ? lacks : Left(crop.Seed) <= 0 ? crop.Seed : Soils.Best.Item;
                    break;
                }

                beds.Add(new(planter, bed, TendJob.Plant, crop, soil));
            }

            if (begun is not null || beds.Count >= LeastBeds)
            {
                steps.AddRange(beds);
            }

            int Left(uint item) => held(item) - steps.Concat(beds).Count(s => s.Crop!.Seed == item || s.Soil == item);
        }

        return new(patches, steps, lacks);
    }

    /// <summary>Gets the plan as it stands: the steps of the round it's in, and what they still take.</summary>
    /// <param name="table">What crosses give.</param>
    /// <param name="seed">How the player can come by a crop's seeds.</param>
    /// <param name="soil">How the player can come by a soil item.</param>
    /// <returns>Null when one of its patches is gone.</returns>
    public CrossPlan? Plan(CrossTable table, Func<int, SeedOffer> seed, Func<uint, SeedOffer> soil)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(seed);
        ArgumentNullException.ThrowIfNull(soil);
        var length = Math.Max(1, use.StepsInRound);
        var round = (Step - 1) / length;
        var mine = use.Plantings.Where(p => (p.Step - 1) / length == round).ToList();
        if (mine.Count == 0 || Crops.Find(use.Target) is not { } target || mine.Any(p => PlanterOf(p) is null))
        {
            return null;
        }

        List<CrossStep> steps = [];
        var start = now;
        foreach (var step in mine.GroupBy(p => p.Step).OrderBy(g => g.Key))
        {
            var beds = step.Select(p => new CrossBed(PairOf(p), Crops.Find(p.Gives)!, new(Home(p), PlanterOf(p)!.Kind, p.Patch))).ToList();
            var planted = step.Where(p => p.PlantedAt is not null).ToList();
            var free = step.Where(p => p.PlantedAt is null).SelectMany(p => PlanterOf(p)!.Beds).Where(b => b.Look is not (BedLook.Empty or BedLook.Dead or BedLook.Ready)).Max(b => b.ReadyAt);
            var from = planted.Count > 0 ? planted.Min(p => p.PlantedAt)!.Value : free > start ? free.Value : start;
            var to = from + beds.Max(b => b.Grows);
            steps.Add(new(from, to, beds));
            start = to > now ? to : now;
        }

        var perRound = steps[^1].Beds.Where(b => b.Gives.Id == use.Target).Sum(b => b.Patch.UpTo);
        var rounds = ((Steps - 1) / length) + 1 - round;
        var ready = start + ((rounds - 1) * TimeSpan.FromTicks(steps.Sum(s => (s.To - s.From).Ticks)));

        // What's in the ground already needs no seeds any more, and what a step gives doesn't have to be bought for the next.
        var given = mine.Select(p => p.Gives).ToHashSet();
        var open = mine.Where(p => p.PlantedAt is null).Select(p => (Planting: p, Beds: PlanterOf(p)!.Beds.Count)).ToList();
        CrossNeed[] needs = open.Count == 0 ? [] :
        [
            .. open.SelectMany(o => new[] { o.Planting.One, o.Planting.Other }.Select(c => (Crop: c, Need: o.Beds / 2)))
                .Where(s => !given.Contains(s.Crop))
                .GroupBy(s => s.Crop)
                .Select(g => new CrossNeed(Crops.Find(g.Key), Crops.Find(g.Key)!.Seed, g.Sum(s => s.Need), seed(g.Key))),
            new(null, Soils.Best.Item, open.Sum(o => o.Beds - 1), soil(Soils.Best.Item)),
            new(null, Soils.Potting, open.Count, soil(Soils.Potting)),
        ];
        return new(target, use.Wanted, steps, rounds, perRound, ready, needs);

        CrossPair PairOf(CrossPlanting p) =>
            table.For(p.Gives).FirstOrDefault(t => (t.One, t.Other) == (Math.Min(p.One, p.Other), Math.Max(p.One, p.Other))) is { } known
                ? known with { One = p.One, Other = p.Other }
                : new(p.One, p.Other, [p.Gives]);
    }

    /// <summary>Gets the planting a patch is at: the one that grows there, or the next one once its step has come.</summary>
    /// <param name="home">The home.</param>
    /// <param name="patch">The patch's number.</param>
    /// <param name="harvests">Whether what's ready at that home counts as harvested.</param>
    private CrossPlanting? Turn(Guid home, int patch, bool harvests = false)
    {
        var harvested = harvests ? home : (Guid?)null;
        var next = use.Plantings.Find(p => p.Home == home && p.Patch == patch && !Over(p, harvested));
        return next is null || next.PlantedAt is not null || use.Plantings.Where(p => p.Step < next.Step).All(p => Over(p, harvested)) ? next : null;
    }

    // A planting that was begun goes on with the beds that haven't been planted since.
    private static bool Open(CrossPlanting planting, Bed bed) => planting.PlantedAt is not { } begun || (bed.Look == BedLook.Empty && bed.EmptySince < begun);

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

    private bool Ready(Bed bed) => BedReading.Of(bed, now).State == BedState.Ready;

    private Estate? Home(CrossPlanting planting) => homes.FirstOrDefault(h => h.Id == planting.Home);

    private Planter? PlanterOf(CrossPlanting planting) => Home(planting)?.Garden?.Planters.Find(p => p.Kind != PlanterKind.Flowerpot && p.Number == planting.Patch);
}
