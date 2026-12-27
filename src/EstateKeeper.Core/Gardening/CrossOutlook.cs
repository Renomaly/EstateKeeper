namespace EstateKeeper.Core.Gardening;

/// <summary>What a player wants to end up with.</summary>
/// <param name="Target">The crop.</param>
/// <param name="Wanted">How many.</param>
/// <param name="Crops">Whether they want the crops themselves, which grow once more, and not only their seeds.</param>
public sealed record CrossAim(int Target, int Wanted, bool Crops = false)
{
    /// <summary>The most seeds a plan can be for, and the most crops that come one a bed.</summary>
    public const int Most = 99;

    /// <summary>
    /// Gets a value indicating whether the plan has no end: it keeps growing the crop until the player stops it (Renomaly approved
    /// the mock-ups, 2026-12-26). Then it's for no number of them.
    /// </summary>
    public bool Keeps { get; init; }

    /// <summary>Gets the most crops, or seeds, that a plan is for: as many as 99 beds give, and never more than three digits.</summary>
    /// <param name="target">The crop.</param>
    /// <param name="crops">Whether it's for the crops, and not for their seeds.</param>
    public static int MostOf(Crop target, bool crops)
    {
        ArgumentNullException.ThrowIfNull(target);
        return crops ? Math.Min(999, Most * target.Yields[0]) : Most;
    }

    /// <summary>
    /// Gets the same goal for another plan after this one. Seeds the player still has count towards a goal of seeds, so it's
    /// for as many more.
    /// </summary>
    /// <param name="free">How many of the wanted seeds the player has that no plan needs.</param>
    public CrossAim Again(int free) => Crops || Keeps ? this : this with { Wanted = Math.Min(Most, Wanted + Math.Max(0, free)) };
}

/// <summary>One crop that's planted in some beds of a patch on one visit, from then until it's harvested.</summary>
/// <param name="Patch">The patch.</param>
/// <param name="Crop">The crop.</param>
/// <param name="Beside">The crop beside it that it's crossed with, or 0 when it's the wanted crop itself.</param>
/// <param name="Gives">The crop whose seeds the plan wants from it, or the wanted crop.</param>
/// <param name="Beds">Its beds.</param>
/// <param name="From">When it's planted.</param>
/// <param name="To">When it's harvested.</param>
/// <param name="Likely">How many seeds or crops it's likely to give.</param>
public sealed record CrossGrowth(CrossPatch Patch, int Crop, int Beside, int Gives, BedSet Beds, DateTimeOffset From, DateTimeOffset To, double Likely)
{
    /// <summary>Gets those of its beds that had nothing beside them when they were planted, so they're never crossed.</summary>
    public BedSet Alone { get; init; }

    /// <summary>Gets those of its beds that get a temporary seed first.</summary>
    public BedSet Temporary { get; init; }

    /// <summary>Gets a value indicating whether it stays in its beds once it's ripe, for the crops that are planted beside it.</summary>
    public bool Stays { get; init; }

    /// <summary>Gets how its patch is planted again (<see cref="CrossRule.Pace"/>).</summary>
    public CrossPace Pace { get; init; }

    /// <summary>Gets how many Fish Meals each of its beds gets until it's ripe.</summary>
    public int Meals { get; init; }

    /// <summary>Gets which planting of the plan it belongs to. The two halves of a patch are planted one after the other on the same visit.</summary>
    public int Go { get; init; }

    /// <summary>Gets a value indicating whether the wanted crop itself grows there, and nothing is crossed.</summary>
    public bool Grows => Beside == 0;

    /// <summary>Gets how many of its beds can cross.</summary>
    public int Crosses => Grows ? 0 : Beds.Count - Alone.Count;

    /// <summary>Gets how many seeds it takes.</summary>
    public int Seeds => Beds.Count + Temporary.Count;
}

/// <summary>What a plan starts from: a new one from what the player has, and one in use from what came out so far.</summary>
/// <param name="Now">The time now.</param>
/// <param name="Seeds">How many seeds of a crop the player has, with those they're about to buy.</param>
/// <param name="Growing">What the plan has planted already.</param>
/// <param name="Grown">How many of the wanted crops have been harvested, when it's the crops they want.</param>
public sealed record CrossStand(DateTimeOffset Now, Func<int, int> Seeds, IReadOnlyList<CrossGrowth> Growing, int Grown = 0);

/// <summary>How a plan is likely to go.</summary>
/// <param name="Growths">What grows where and when if every harvest gives about what it does on average, in order.</param>
/// <param name="Early">When it's done if the harvests are good: one plan in four is done by then. Without luck all three are the same.</param>
/// <param name="Middle">When it's as likely done as not.</param>
/// <param name="Late">When it's done if they're poor: three plans in four are done by then.</param>
public sealed record CrossDates(IReadOnlyList<CrossGrowth> Growths, DateTimeOffset Early, DateTimeOffset Middle, DateTimeOffset Late)
{
    /// <summary>Gets how many days it takes. On average when it was tried out with luck, and so are its visits and what it costs.</summary>
    public double Days { get; init; }

    /// <summary>Gets how many visits to a garden it takes.</summary>
    public double Visits { get; init; }

    /// <summary>Gets what's to be spent for it, when its prices are known.</summary>
    public double Spend { get; init; }

    /// <summary>
    /// Gets how it goes on, for a plan that keeps growing, or null for one that ends. Its three dates are those of the next harvest
    /// then, and its days, visits and gil are for as many as <see cref="CrossFlow.Batch"/> of what's wanted.
    /// </summary>
    public CrossFlow? Flow { get; init; }
}

/// <summary>What a plan that keeps growing gives and takes, once its first harvest is in.</summary>
/// <param name="Weekly">How many of what's wanted a week.</param>
/// <param name="Gil">What's to be spent in a week.</param>
/// <param name="Visits">How many visits to a garden in a week.</param>
public sealed record CrossFlow(double Weekly, double Gil, double Visits)
{
    /// <summary>For how many of what's wanted such plans are held against each other.</summary>
    public const int Batch = 10;

    /// <summary>Gets what each one costs.</summary>
    public double Each => Gil / Weekly;

    /// <summary>How many weeks a month has.</summary>
    internal const double Month = 365.25 / 12 / 7;

    /// <summary>Gets what's to be spent in a month.</summary>
    public double Monthly => Gil * Month;

    /// <summary>Gets what's to be spent in the first month. All beds are planted for the first time then, so it's often more than later on.</summary>
    public double First { get; init; }
}

/// <summary>What one go at a plan used up.</summary>
/// <param name="Seeds">How many seeds of each crop it doesn't cross itself.</param>
/// <param name="Soils">How many of each soil item, and how much Fish Meal.</param>
public sealed record CrossTakes(IReadOnlyDictionary<int, int> Seeds, IReadOnlyDictionary<uint, int> Soils)
{
    /// <summary>Gets how many more seeds it had to buy of crops that give themselves back, because no harvest gave one any more.</summary>
    public IReadOnlyDictionary<int, int> Lost { get; init; } = new Dictionary<int, int>();
}

/// <summary>How one go at a plan went.</summary>
/// <param name="Days">After how many days it was done.</param>
/// <param name="Takes">What it used up.</param>
/// <param name="Visits">How many visits to a garden it took.</param>
/// <param name="Harvests">What each of its crosses gave, in order: how many beds could cross, and how many of them gave what was wanted.</param>
public sealed record CrossGo(double Days, CrossTakes Takes, int Visits, IReadOnlyList<(int Gives, int Tried, int Got)> Harvests);

/// <summary>
/// Plays a strategy from one harvest to the next. A cross doesn't always take, and many can give either of two seeds, so
/// how many seeds come out is only known at the harvest. Whenever beds are free, this picks what helps most there with
/// the seeds that really are in the bags. A calendar follows from doing that with average harvests, and the dates from
/// doing it many times over with luck.
/// </summary>
public sealed class CrossOutlook
{
    /// <summary>How long a ripe crop waits for the player, on average. Few people stand there the moment it's ready.</summary>
    public static readonly TimeSpan Waits = TimeSpan.FromHours(12);

    /// <summary>How often a plan is tried out to see how far luck moves its end.</summary>
    public const int Tries = 400;

    /// <summary>Gets for how long a plan that keeps growing is tried out.</summary>
    public TimeSpan Goes { get; init; } = TimeSpan.FromDays(7 * 26);

    // Such a plan is tried out this much less often: it goes on for so long that luck evens out.
    private const int GoesFewer = 8;

    // More plantings than any sensible plan has, and more days.
    private const int PlantingsAtMost = 1000, DaysAtMost = 1500;

    // A seed that's lost this often isn't worth another try.
    private const int LostAtMost = 5;

    // Averages add up to a hair less than a whole seed.
    private const double Hair = 1e-6;

    private readonly CrossAim aim;
    private readonly CrossStrategy strategy;
    private readonly CrossPatch[] patches;
    private readonly CrossOdds odds;

    // The crops whose seeds are counted: those it crosses, the wanted one first.
    private readonly int[] counted;
    private readonly Rule?[] rules;

    // What the wanted crop gives in one bed, how it grows, and how many of what's wanted the garden has to give.
    private readonly int each;
    private readonly Fed ripens;
    private readonly int wanted;

    // Which patches grow nothing but the wanted crop.
    private readonly bool[] fields;

    // Which home each patch is at, by number: one visit does for all of a home's patches.
    private readonly int[] homes;

    /// <summary>Initializes a new instance of the <see cref="CrossOutlook"/> class.</summary>
    /// <param name="aim">What the player wants.</param>
    /// <param name="strategy">How the plan gets there.</param>
    /// <param name="patches">The patches it may use, the ones to fill first in front. Those in gardens the strategy leaves out are passed over.</param>
    /// <param name="odds">How often a cross gives a crop.</param>
    public CrossOutlook(CrossAim aim, CrossStrategy strategy, IReadOnlyList<CrossPatch> patches, CrossOdds odds)
    {
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(strategy);
        ArgumentNullException.ThrowIfNull(patches);
        ArgumentNullException.ThrowIfNull(odds);
        (this.aim, this.strategy, this.odds) = (aim, strategy, odds);
        this.patches = [.. patches.Where(p => (p.Kind != PlanterKind.Flowerpot || aim is { Keeps: true, Crops: true }) && (strategy.Homes.Count == 0 || p.Home is null || strategy.Homes.Contains(p.Home.Id)))];
        var target = Crops.Find(aim.Target) ?? throw new ArgumentException("There's no such crop.", nameof(aim));
        (each, ripens, wanted) = (aim.Crops ? target.YieldIn(strategy.LastSoil) : 1, new(target.Id, strategy.Feeds), Math.Max(0, aim.Wanted - strategy.BuysLast));
        counted = [aim.Target, .. strategy.Crosses.Keys.Where(c => c != aim.Target).Order()];
        rules = [.. counted.Select(c => strategy.Crosses.TryGetValue(c, out var rule) ? new Rule(rule, c, counted, odds, strategy.Feeds) : null)];
        fields = [.. this.patches.Select(p => p.Kind == PlanterKind.Flowerpot)];
        foreach (var (_, n) in this.patches.Select((p, n) => (Patch: p, n)).Where(p => !fields[p.n]).OrderBy(p => p.Patch.Beds).ThenByDescending(p => p.n).Take(aim is { Keeps: true, Crops: true } ? strategy.Fields : 0).ToList())
        {
            fields[n] = true;
        }

        var at = this.patches.Select(p => p.Home?.Id).Distinct().ToList();
        homes = [.. this.patches.Select(p => at.IndexOf(p.Home?.Id))];
    }

    /// <summary>Gets the strategy it plays.</summary>
    public CrossStrategy Strategy => strategy;

    /// <summary>Gets the patches it may use.</summary>
    public IReadOnlyList<CrossPatch> Patches => patches;

    /// <summary>Gets a value indicating whether the wanted crop also goes in beds that nothing else needs while the last crosses still grow. Off only to compare the two.</summary>
    public bool SpareBeds { get; init; } = true;

    /// <summary>Gets how often a crop of a cross gives what the plan wants from it, from 0 to 1.</summary>
    /// <param name="crop">The crop it grows as.</param>
    /// <param name="beside">The crop beside it.</param>
    /// <param name="gives">The crop whose seeds are wanted.</param>
    public double Chance(int crop, int beside, int gives) =>
        strategy.Crosses.TryGetValue(gives, out var rule) && rule.Crosses(crop, beside) ? odds(rule.Pair, rule.Soil, gives) : odds(new(crop, beside, [gives]), Soils.Best.Item, gives);

    /// <summary>Gets the odds by the game's own rule: in a soil it takes so often, and then it gives each seed so often (<see cref="CrossPair.Share"/>).</summary>
    public static CrossOdds Even { get; } = (pair, soil, gives) =>
    {
        foreach (var kind in Soils.ForCrossing)
        {
            if (kind.Item == soil)
            {
                return kind.CrossesIn100 / 100.0 * pair.Share(gives);
            }
        }

        return 0;
    };

    /// <summary>Gets the same plan when other plantings have its patches first.</summary>
    /// <param name="others">What grows there for other plans, or will before it's this one's turn.</param>
    public CrossOutlook After(IReadOnlyCollection<CrossGrowth> others)
    {
        ArgumentNullException.ThrowIfNull(others);
        return others.Count == 0 ? this : new(aim, strategy, Behind(patches, others), odds) { SpareBeds = SpareBeds };
    }

    /// <summary>Gets some patches as they are when other plantings have them first.</summary>
    /// <param name="patches">The patches.</param>
    /// <param name="others">What grows there for other plans, or will.</param>
    public static IReadOnlyList<CrossPatch> Behind(IEnumerable<CrossPatch> patches, IReadOnlyCollection<CrossGrowth> others)
    {
        ArgumentNullException.ThrowIfNull(patches);
        ArgumentNullException.ThrowIfNull(others);
        return [.. patches.Select(p => others.Where(o => Same(o.Patch, p)).Select(o => (DateTimeOffset?)o.To).Max() is { } done ? p with { FreeAt = p.FreeAt > done ? p.FreeAt : done, Standing = [] } : p)];
    }

    /// <summary>Gets how many seeds of each crop it uses up of those it crosses itself, or keeps because they're what it's for.</summary>
    /// <param name="growths">What it plants.</param>
    public IReadOnlyDictionary<int, int> Uses(IReadOnlyCollection<CrossGrowth> growths)
    {
        ArgumentNullException.ThrowIfNull(growths);
        return strategy.Crosses.Keys.ToDictionary(crop => crop, crop => (crop == aim.Target && !aim.Crops ? wanted : 0) + growths.Where(g => g.Crop == crop).Sum(g => g.Seeds));
    }

    /// <summary>Gets the soil item of a planting's beds.</summary>
    /// <param name="growth">The planting.</param>
    public uint SoilOf(CrossGrowth growth)
    {
        ArgumentNullException.ThrowIfNull(growth);
        return growth.Grows ? strategy.LastSoil : strategy.Crosses.TryGetValue(growth.Gives, out var rule) ? rule.Soil : Soils.Best.Item;
    }

    /// <summary>Counts what some plantings take: the seeds of all crops, and the soils.</summary>
    /// <param name="growths">What's to be planted.</param>
    public CrossTakes Takes(IReadOnlyCollection<CrossGrowth> growths)
    {
        ArgumentNullException.ThrowIfNull(growths);
        Dictionary<uint, int> soils = [];
        foreach (var growth in growths)
        {
            // A bed that can't cross gets the plain soil, and so does a seed that's pulled out again.
            var plain = growth.Alone.Count + growth.Temporary.Count;
            Add(SoilOf(growth), growth.Beds.Count - growth.Alone.Count);
            Add(Soils.Potting, plain);
            Add(TendPlan.Fertilizer, growth.Meals * growth.Beds.Count);
        }

        return new(growths.GroupBy(g => g.Crop).ToDictionary(g => g.Key, g => g.Sum(s => s.Seeds)), soils);

        void Add(uint soil, int count)
        {
            if (count > 0)
            {
                soils[soil] = soils.GetValueOrDefault(soil) + count;
            }
        }
    }

    /// <summary>Gets the seeds and soils that some plantings take, seeds before soils. Of the seeds that the plan crosses itself only those it buys to start with are among them.</summary>
    /// <param name="growths">What's to be planted.</param>
    /// <param name="seed">How the player can come by a crop's seeds.</param>
    /// <param name="soil">How the player can come by a soil item.</param>
    /// <param name="starts">How many seeds of the crops it crosses are still to be bought.</param>
    public IReadOnlyList<CrossNeed> Needs(IReadOnlyCollection<CrossGrowth> growths, Func<int, SeedOffer> seed, Func<uint, SeedOffer> soil, IReadOnlyDictionary<int, int>? starts = null)
    {
        ArgumentNullException.ThrowIfNull(growths);
        ArgumentNullException.ThrowIfNull(seed);
        ArgumentNullException.ThrowIfNull(soil);
        var takes = Takes(growths);
        return
        [
            .. from start in starts ?? new Dictionary<int, int>()
               where start.Value > 0 && Crops.Find(start.Key) is not null
               select new CrossNeed(Crops.Find(start.Key), Crops.Find(start.Key)!.Seed, start.Value, seed(start.Key) with { Owned = 0 }),
            .. from crop in takes.Seeds
               where !strategy.Crosses.ContainsKey(crop.Key)
               select new CrossNeed(Crops.Find(crop.Key), Crops.Find(crop.Key)!.Seed, crop.Value, seed(crop.Key)),
            .. from kind in takes.Soils
               orderby kind.Key == TendPlan.Fertilizer, kind.Key == Soils.Potting
               select new CrossNeed(null, kind.Key, kind.Value, soil(kind.Key)),
        ];
    }

    /// <summary>
    /// Gets the crops of the player's own in a patch that the plan can go on beside, as if it had planted them: those of one of
    /// its crosses, in beds that leave room for the other crop. What they give themselves is the player's.
    /// </summary>
    /// <param name="patch">The patch.</param>
    /// <param name="now">The time now.</param>
    /// <returns>The crops, or none when the plan has to wait for their harvest.</returns>
    public IReadOnlyList<CrossGrowth> Partners(CrossPatch patch, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(patch);
        if (!strategy.Adopts || patch.Standing.Count == 0)
        {
            return [];
        }

        foreach (var rule in rules)
        {
            if (rule is not { Chance: > 0 } || (rule.Layout == CrossLayout.ByTurns && rule.Pace == CrossPace.Whole) || !patch.Standing.All(s => s.Crop == rule.One || s.Crop == rule.Other))
            {
                continue;
            }

            var (one, other) = (Of(rule.One), Of(rule.Other));
            if (CrossBeds.Fits(patch.Kind, rule.Layout, one, other))
            {
                return
                [
                    .. patch.Standing.Select(s => new CrossGrowth(patch, s.Crop, s.Crop == rule.One ? rule.Other : rule.One, rule.Gives, s.Beds, s.From, s.Ready <= now ? now : s.Ready + Waits, 0)
                    {
                        Alone = s.Beds,
                        Pace = rule.Pace,
                        Stays = rule.Layout == (s.Crop == rule.One ? CrossLayout.OneStays : CrossLayout.OtherStays),
                    }),
                ];
            }
        }

        return [];

        BedSet Of(int crop) => patch.Standing.FirstOrDefault(s => s.Crop == crop)?.Beds ?? default;
    }

    /// <summary>Gets what to plant now in the beds that are free, in the order of the patches.</summary>
    /// <param name="stand">What there is to start from.</param>
    /// <returns>The plantings, or none when it's better to wait for what grows.</returns>
    public IReadOnlyList<CrossGrowth> Next(CrossStand stand)
    {
        ArgumentNullException.ThrowIfNull(stand);
        State state = new(this, stand, null);
        state.Plant();
        return state.Growths();
    }

    /// <summary>Gets a value indicating whether the garden has given what it has to.</summary>
    /// <param name="stand">How it stands.</param>
    public bool Done(CrossStand stand)
    {
        ArgumentNullException.ThrowIfNull(stand);
        return new State(this, stand, null).Done;
    }

    /// <summary>Gets the same plan with more patches.</summary>
    /// <param name="more">The patches it also has. They may be in gardens that its strategy leaves out.</param>
    public CrossOutlook With(IReadOnlyList<CrossPatch> more)
    {
        ArgumentNullException.ThrowIfNull(more);
        var wider = strategy.Copy();
        wider.AlsoIn(more.Select(p => p.Home?.Id).OfType<Guid>());
        return new(aim, wider, [.. patches, .. more], odds) { SpareBeds = SpareBeds, Goes = Goes };
    }

    /// <summary>Works out how it's likely to go from here, or returns null when it can't get there.</summary>
    /// <param name="stand">What there is to start from.</param>
    /// <param name="tries">How often to try out how far luck moves the end, or 0 to go by average harvests alone. What's planted when doesn't depend on it.</param>
    /// <param name="spend">What has to be spent for what one go uses up, or null when nobody asks.</param>
    public CrossDates? Dates(CrossStand stand, int tries = Tries, Func<CrossTakes, double>? spend = null)
    {
        ArgumentNullException.ThrowIfNull(stand);
        if (patches.Length == 0)
        {
            return null;
        }

        if (aim.Keeps)
        {
            return Flows(stand, tries, spend);
        }

        if (Run(null) is not { } average)
        {
            return null;
        }

        if (tries <= 0)
        {
            var end = Time(average.At);
            return new(average.Growths(), end, end, end) { Days = average.At / 24, Visits = average.Visits(), Spend = spend?.Invoke(average.Tally()) ?? 0 };
        }

        // The same plan has the same dates each time it's shown.
        Luck rolls = new((ulong)((aim.Target * 1009) + aim.Wanted));
        var ends = new double[tries];
        double visits = 0, gil = 0;
        for (var n = 0; n < tries; n++)
        {
            if (Run(rolls) is not { } run)
            {
                return null;
            }

            ends[n] = run.At;
            visits += run.Visits();
            gil += spend?.Invoke(run.Tally()) ?? 0;
        }

        Array.Sort(ends);
        return new(average.Growths(), Time(ends[tries / 4]), Time(ends[tries / 2]), Time(ends[tries * 3 / 4])) { Days = ends.Average() / 24, Visits = visits / tries, Spend = gil / tries };

        DateTimeOffset Time(double hours) => stand.Now + TimeSpan.FromHours(hours);

        State? Run(Luck? with)
        {
            State state = new(this, stand, with);
            while (!state.Done)
            {
                state.Plant();

                // The seeds of crops that stayed may have been the last ones it needed.
                if (!state.Done && (state.TooMuch || !(state.Wait() || (with is not null && state.Again()))))
                {
                    return null;
                }
            }

            return state;
        }
    }

    // How much a harvest counts at some part of the time that a plan that keeps growing is played for: the sooner it comes the more.
    // Otherwise a way would be the best one just because a large harvest comes in on the last day.
    private static double Counts(double part) => 1 - part;

    // What the time until some part of it comes to when it counts like that.
    private static double Counted(double part) => part - (part * part / 2);

    // Plays a plan that keeps growing for some time.
    private CrossDates? Flows(CrossStand stand, int tries, Func<CrossTakes, double>? spend)
    {
        if (Run(null, Goes) is not { First: { } begins } average)
        {
            return null;
        }

        List<State> goes = [average];
        List<double> firsts = [begins];
        if (tries > 0)
        {
            goes.Clear();
            firsts.Clear();
            Luck rolls = new((ulong)((aim.Target * 1009) + 1));
            for (var n = 0; n < tries; n++)
            {
                // The first harvest alone is soon tried out often enough to see how far luck moves it.
                var all = n % GoesFewer == 0;
                if (Run(rolls, all ? Goes : null) is not { First: { } first } go)
                {
                    return null;
                }

                firsts.Add(first);
                if (all)
                {
                    goes.Add(go);
                }
            }

            firsts.Sort();
        }

        // What it buys to begin with is bought once, and not every week.
        var once = spend?.Invoke(new(new Dictionary<int, int>(), new Dictionary<uint, int>())) ?? 0;
        double given = 0, sooner = 0, weeks = 0, gil = 0, visits = 0, total = 0, whole = 0, month = 0;
        foreach (var go in goes)
        {
            var first = go.First!.Value;
            (given, sooner, weeks) = (given + go.Given - (go.FirstGiven * Counts(first / Goes.TotalHours)), sooner + go.Given, weeks + ((Counted(1) - Counted(first / Goes.TotalHours)) * Goes.TotalDays / 7));
            gil += ((spend?.Invoke(go.Tally(first)) ?? 0) - once) / ((Goes.TotalHours - first) / (24 * 7));
            month += (spend?.Invoke(go.Tally()) ?? 0) - (spend?.Invoke(go.Tally(CrossFlow.Month * 24 * 7)) ?? 0) + once;
            visits += go.Visits();
            (total, whole) = (total + go.Total, whole + (spend?.Invoke(go.Tally()) ?? 0));
        }

        if (given <= Hair)
        {
            return null;
        }

        CrossFlow flow = new(given / weeks, gil / goes.Count, visits / goes.Count / (Goes.TotalDays / 7)) { First = month / goes.Count };
        return new(average.Growths(), Time(firsts[firsts.Count / 4]), Time(firsts[firsts.Count / 2]), Time(firsts[firsts.Count * 3 / 4]))
        {
            Flow = flow,

            // Until its first harvest it gives nothing and still takes something, and that counts too.
            Days = CrossFlow.Batch * Counted(1) * Goes.TotalDays * goes.Count / sooner,
            Visits = CrossFlow.Batch * visits / total,
            Spend = CrossFlow.Batch * whole / total,
        };

        DateTimeOffset Time(double hours) => stand.Now + TimeSpan.FromHours(hours);

        // Until all of the time has passed, or until its first harvest.
        State? Run(Luck? with, TimeSpan? until)
        {
            State state = new(this, stand, with) { Until = Goes.TotalHours };
            while (until is null ? state.First is null : state.At < state.Until)
            {
                state.Plant();
                if (state.TooMuch || !(state.Wait() || (with is not null && state.Again())))
                {
                    return null;
                }

                if (state.At >= state.Until)
                {
                    break;
                }
            }

            return state;
        }
    }

    /// <summary>Plays it once with some luck. For comparing two strategies with the same luck, and for trying out what a plan makes of it.</summary>
    /// <param name="stand">What there is to start from.</param>
    /// <param name="seed">Which luck.</param>
    public CrossGo? Try(CrossStand stand, int seed)
    {
        ArgumentNullException.ThrowIfNull(stand);
        State state = new(this, stand, new((ulong)seed * 7919) { Each = [] });
        while (!state.Done)
        {
            state.Plant();
            if (!state.Done && (state.TooMuch || !(state.Wait() || state.Again())))
            {
                return null;
            }
        }

        return new(state.At / 24, state.Tally(), state.Visits(), state.Harvests());
    }

    private static bool Same(CrossPatch one, CrossPatch other) => one.Home == other.Home && one.Kind == other.Kind && one.Number == other.Number;

    // How long a crop takes until the player comes for it, and how many Fish Meals each bed of it gets. Both follow from how often
    // they're there.
    private sealed class Fed
    {
        private readonly (double Hours, int Meals)[] visits;

        public Fed(int crop, CrossFeeding feeds)
        {
            var found = Crops.Find(crop);
            Every = FishMeal.WaterEvery(found);
            visits = [.. Enumerable.Range(1, Every).Select(days => FishMeal.Grows(found?.GrowHours ?? 0, feeds, days))];
        }

        // After how many days it needs water again.
        public int Every { get; }

        public (double Hours, int Meals) this[int every] => visits[Math.Min(every, Every) - 1];
    }

    // A cross of the strategy, with everything looked up that's asked for again and again.
    private sealed class Rule
    {
        public Rule(CrossRule rule, int gives, int[] counted, CrossOdds odds, CrossFeeding feeds)
        {
            (Gives, Layout, Temporary, Pace) = (gives, rule.Layout, rule.Temporary, rule.Layout == CrossLayout.ByTurns ? rule.Pace : CrossPace.Whole);
            (One, Other) = (rule.One, rule.Other);
            (OneAt, OtherAt) = (Array.IndexOf(counted, One), Array.IndexOf(counted, Other));
            Chance = odds(rule.Pair, rule.Soil, gives);
            All = [.. rule.Gives.Select(g => (Array.IndexOf(counted, g), odds(rule.Pair, rule.Soil, g)))];
            (OneGrows, OtherGrows) = (new(One, feeds), new(Other, feeds));
        }

        public int Gives { get; }

        public CrossLayout Layout { get; }

        public bool Temporary { get; }

        public CrossPace Pace { get; }

        public int One { get; }

        public int Other { get; }

        // Where its two crops stand among those that are counted, or below 0.
        public int OneAt { get; }

        public int OtherAt { get; }

        public Fed OneGrows { get; }

        public Fed OtherGrows { get; }

        // How often it gives what's wanted from it, and everything it can give.
        public double Chance { get; }

        public (int At, double Chance)[] All { get; }

        // A seed that gives itself back, such as Glazenut beside Apricot.
        public bool Loops => One == Gives || Other == Gives;

        public (int Crop, int At)[] Parents => [(One, OneAt), (Other, OtherAt)];
    }

    // One crop in some beds, in hours from the start.
    private sealed class Grown
    {
        public required int Patch { get; init; }

        public required int Crop { get; init; }

        public int Beside { get; init; }

        public int Gives { get; init; }

        public Rule? Rule { get; init; }

        public required BedSet Beds { get; init; }

        public BedSet Alone { get; init; }

        public BedSet Temporary { get; init; }

        public bool Stays { get; init; }

        // Which planting it belongs to, counted from the first one.
        public int Go { get; init; }

        public double From { get; init; }

        // After how many days it needs water again, when it's ripe, and how many Fish Meals each of its beds gets until then.
        public int Every { get; init; }

        public double Ripe { get; init; }

        public int Meals { get; init; }

        // When the player comes for it once it's ripe, and when it was harvested.
        public double Ready { get; init; }

        public double? Over { get; set; }

        // How many of the wanted seeds it gave.
        public double Got { get; set; }

        public int Crosses => Beside == 0 ? 0 : Beds.Count - Alone.Count;
    }

    // One go at the plan, from one moment to the next.
    private sealed class State
    {
        private readonly CrossOutlook plan;
        private readonly Luck? luck;
        private readonly double[] seeds;
        private readonly double[] frees;
        private readonly List<Grown>[] beds;
        private readonly List<Grown> planted = [];
        private readonly Dictionary<int, int> lost = [];
        private readonly DateTimeOffset start;
        private double grown;
        private double given;
        private int goes;

        public State(CrossOutlook plan, CrossStand stand, Luck? luck)
        {
            (this.plan, this.luck, start, grown) = (plan, luck, stand.Now, stand.Grown);
            seeds = [.. plan.counted.Select(c => (double)stand.Seeds(c))];
            frees = [.. plan.patches.Select(p => p.FreeAt is { } at && at > start ? (at - start).TotalHours : 0)];
            beds = [.. plan.patches.Select(_ => new List<Grown>(3))];
            foreach (var growth in stand.Growing)
            {
                var at = Array.FindIndex(plan.patches, p => Same(p, growth.Patch));

                // A patch that's no longer one of its own is still harvested.
                if (at < 0)
                {
                    Array.Resize(ref beds, beds.Length + 1);
                    Array.Resize(ref frees, frees.Length + 1);
                    (at, beds[^1], frees[^1]) = (beds.Length - 1, [], double.MaxValue);
                }

                var gives = Array.IndexOf(plan.counted, growth.Gives);
                var rule = growth.Grows ? null : gives >= 0 && plan.rules[gives] is { } known && (known.One, known.Other) is var pair && (pair == (growth.Crop, growth.Beside) || pair == (growth.Beside, growth.Crop)) ? known : plan.RuleOf(growth);
                beds[at].Add(new()
                {
                    Patch = at,
                    Crop = growth.Crop,
                    Beside = growth.Beside,
                    Gives = growth.Gives,
                    Rule = rule,
                    Beds = growth.Beds,
                    Alone = growth.Alone,
                    Stays = growth.Stays,
                    Every = FishMeal.WaterEvery(Crops.Find(growth.Crop)),
                    From = (growth.From - start).TotalHours,
                    Ripe = (growth.To - start - Waits).TotalHours,
                    Ready = Math.Max(0, (growth.To - start).TotalHours),
                });
            }

            // Crops of the player's own are there from the start as well.
            for (var at = 0; at < plan.patches.Length; at++)
            {
                foreach (var growth in beds[at].Count > 0 ? [] : plan.Partners(plan.patches[at], start))
                {
                    beds[at].Add(new()
                    {
                        Patch = at,
                        Crop = growth.Crop,
                        Beside = growth.Beside,
                        Gives = growth.Gives,
                        Rule = plan.rules[Array.IndexOf(plan.counted, growth.Gives)],
                        Beds = growth.Beds,
                        Alone = growth.Alone,
                        Stays = growth.Stays,
                        Every = FishMeal.WaterEvery(Crops.Find(growth.Crop)),
                        From = (growth.From - start).TotalHours,
                        Ripe = (growth.To - start - Waits).TotalHours,
                        Ready = (growth.To - start).TotalHours,
                    });
                    frees[at] = 0;
                }
            }
        }

        public double At { get; private set; }

        // For how long it's played, when it has no end of its own.
        public double Until { get; init; } = double.MaxValue;

        // When a plan that keeps growing had its first harvest, how many of what's wanted that one gave, and what all of them come to
        // with the later ones counting less.
        public double? First { get; private set; }

        public double FirstGiven { get; private set; }

        public double Given => given;

        // The same with each of them counting in full.
        public double Total { get; private set; }

        public bool Done => !plan.aim.Keeps && (plan.aim.Crops ? grown : seeds[0]) + Hair >= plan.wanted;

        public bool TooMuch => planted.Count > PlantingsAtMost * (plan.aim.Keeps ? 4 : 1) || At > DaysAtMost * 24;

        // Plants all beds that are free, as long as there's something useful for them.
        public void Plant()
        {
            for (var patch = 0; patch < plan.patches.Length; patch++)
            {
                if (frees[patch] > At)
                {
                    continue;
                }

                if (plan.fields[patch])
                {
                    Grow(patch, Math.Floor(seeds[0] - Kept() + Hair));
                    continue;
                }

                // Harvesting the crops that stayed gives more seeds, and then there may be something else to do.
                while (Tend(patch))
                {
                }
            }

            // Beds that nothing else needs any more take what's in the bags at once, after the crosses beside them. That's only once
            // poor harvests would still give enough, or those beds would be missing for another cross.
            for (var patch = 0; plan.aim is { Crops: true, Keeps: false } && plan.SpareBeds && patch < plan.patches.Length; patch++)
            {
                if (frees[patch] <= At && Short(out var needs) + Spread(0) <= Hair)
                {
                    Grow(patch, needs);
                }
            }
        }

        // Goes on to the next harvest, or to the next patch that comes free, but no further than it's played for. Returns whether there is one.
        public bool Wait()
        {
            var next = double.MaxValue;
            foreach (var patch in beds)
            {
                foreach (var growth in patch)
                {
                    next = growth.Stays && growth.Ready <= At ? next : Math.Min(next, Comes(patch, growth));
                }
            }

            foreach (var free in frees)
            {
                next = free > At ? Math.Min(next, free) : next;
            }

            if (next == double.MaxValue)
            {
                return false;
            }

            if (next > Until)
            {
                At = Until;
                return true;
            }

            At = Math.Max(At, next);
            foreach (var patch in beds)
            {
                // Of two crops that are planted in halves only one goes at a time. Its beds are planted again beside the other.
                var first = HalfOf(patch);
                for (var n = patch.Count - 1; n >= 0; n--)
                {
                    if (!patch[n].Stays && Comes(patch, patch[n]) <= At && (first is null || patch[n] == first))
                    {
                        Harvest(patch[n]);
                    }
                }
            }

            if (First is null && given > Hair)
            {
                (First, FirstGiven) = (At, given / Counts(At / Until));
            }

            return true;
        }

        // When a crop is harvested. In halves the first one waits for the one that was planted with it.
        private static double Comes(List<Grown> here, Grown growth)
        {
            var comes = growth.Ready;
            if (growth.Rule is { Pace: CrossPace.Halves })
            {
                foreach (var other in here)
                {
                    comes = Math.Abs(other.From - growth.From) < Waits.TotalHours ? Math.Max(comes, other.Ready) : comes;
                }
            }

            return comes;
        }

        // The crop that's harvested first of two that are ripe at once, or null when they needn't be told apart: the one that can be planted again.
        private Grown? HalfOf(List<Grown> here)
        {
            Grown? first = null;
            var ripe = 0;
            foreach (var growth in here)
            {
                if (growth.Stays || Comes(here, growth) > At)
                {
                    continue;
                }

                if (growth.Rule is null or { Pace: CrossPace.Whole })
                {
                    return null;
                }

                ripe++;
                first = first is null || SeedsFor(growth) > SeedsFor(first) ? growth : first;
            }

            return ripe > 1 ? first : null;

            double SeedsFor(Grown growth) => Array.IndexOf(plan.counted, growth.Crop) is >= 0 and var at ? seeds[at] : double.MaxValue;
        }

        // A seed that gives itself back can be lost to bad luck, and then the player buys another one. Returns whether that helps.
        public bool Again()
        {
            var any = false;
            for (var crop = 0; crop < plan.counted.Length; crop++)
            {
                if (plan.rules[crop] is { Loops: true, Chance: > 0 } && seeds[crop] < 1 && lost.GetValueOrDefault(plan.counted[crop]) < LostAtMost)
                {
                    seeds[crop]++;
                    lost[plan.counted[crop]] = lost.GetValueOrDefault(plan.counted[crop]) + 1;
                    any = true;
                }
            }

            return any;
        }

        // Gets everything that was planted, in order.
        public IReadOnlyList<CrossGrowth> Growths() =>
        [
            .. from growth in planted
               select new CrossGrowth(
                   plan.patches[growth.Patch],
                   growth.Crop,
                   growth.Beside,
                   growth.Gives,
                   growth.Beds,
                   Time(growth.From),
                   Time(growth.Over ?? Math.Max(growth.Ready, At)),
                   growth.Beside == 0 ? growth.Beds.Count * plan.each : growth.Crosses * growth.Rule!.Chance)
               {
                   Alone = growth.Alone,
                   Temporary = growth.Temporary,
                   Stays = growth.Stays,
                   Pace = growth.Rule?.Pace ?? CrossPace.Whole,
                   Go = growth.Go,
                   Meals = growth.Meals,
               },
        ];

        // Counts what was harvested of what's wanted.
        private void Gave(double count) => (given, Total) = (given + (count * Counts(At / Until)), Total + count);

        // Counts what was used up from some time on.
        public CrossTakes Tally(double from = 0)
        {
            Dictionary<int, int> crops = [];
            Dictionary<uint, int> soils = [];
            foreach (var growth in planted)
            {
                if (growth.From < from)
                {
                    continue;
                }

                crops[growth.Crop] = crops.GetValueOrDefault(growth.Crop) + growth.Beds.Count + growth.Temporary.Count;
                var soil = growth.Beside == 0 ? plan.strategy.LastSoil : plan.strategy.Crosses[growth.Gives].Soil;
                soils[soil] = soils.GetValueOrDefault(soil) + growth.Beds.Count - growth.Alone.Count;
                soils[Soils.Potting] = soils.GetValueOrDefault(Soils.Potting) + growth.Alone.Count + growth.Temporary.Count;
                if (growth.Meals > 0)
                {
                    soils[TendPlan.Fertilizer] = soils.GetValueOrDefault(TendPlan.Fertilizer) + (growth.Meals * growth.Beds.Count);
                }
            }

            return new(crops, soils) { Lost = lost };
        }

        // Gets what each cross gave, with both of its crops together.
        public IReadOnlyList<(int Gives, int Tried, int Got)> Harvests() =>
        [
            .. from growth in planted
               where growth.Crosses > 0 && growth.Over is not null
               group growth by (growth.Patch, growth.From, growth.Gives) into sown
               orderby sown.Max(g => g.Over)
               select (sown.Key.Gives, sown.Sum(g => g.Crosses), (int)sown.Sum(g => g.Got)),
        ];

        // Counts the days on which the player has to be at each home: to plant, to harvest, and before something wilts.
        public int Visits()
        {
            var visits = 0;
            var days = (int)(At / 24);
            var there = new bool[days + 1];
            for (var home = 0; home <= plan.homes.Max(); home++)
            {
                Array.Clear(there);
                List<(int From, int Ripe, int Every)> waters = [];
                foreach (var growth in planted)
                {
                    if (plan.homes[growth.Patch] != home)
                    {
                        continue;
                    }

                    var (from, ripe, over) = ((int)(growth.From / 24), (int)(growth.Ripe / 24), (int)((growth.Over ?? growth.Ready) / 24));
                    there[Math.Min(from, days)] = true;
                    if (over <= days)
                    {
                        there[over] = true;
                    }

                    waters.Add((from, Math.Min(ripe, days), growth.Every));
                }

                // A visit waters everything, so each crop only counts from the last one on.
                var last = -1;
                for (var day = 0; day <= days; day++)
                {
                    if (!there[day])
                    {
                        foreach (var (from, ripe, every) in waters)
                        {
                            if (from < day && day < ripe && day - Math.Max(from, last) >= every)
                            {
                                there[day] = true;
                                break;
                            }
                        }
                    }

                    if (there[day])
                    {
                        (visits, last) = (visits + 1, day);
                    }
                }
            }

            return visits;
        }

        private DateTimeOffset Time(double hours) => start + TimeSpan.FromHours(hours);

        // Finds something to do in a patch. Returns whether there may be more after it.
        private bool Tend(int patch)
        {
            var here = beds[patch];
            var free = Free(patch);

            var need = Short(out var needs);
            if (need > Hair)
            {
                if (plan.rules[0] is null)
                {
                    return false;
                }

                return Cross(patch, free, 0, need) == Doing.Clears && Clear(here);
            }

            if (Clear(here))
            {
                return true;
            }

            Grow(patch, needs);
            return false;
        }

        // How many of the wanted seeds are neither there nor on the way, and how many are still to be planted.
        private double Short(out double needs)
        {
            if (plan.aim.Keeps)
            {
                // It always has so many of them on the way: as seeds, as crosses that are likely to give them, and in the ground.
                needs = plan.rules[0] is null ? double.MaxValue : plan.strategy.Ahead - (plan.aim.Crops ? Growing() / plan.each : 0);
                return plan.rules[0] is null ? 0 : plan.aim.Crops ? needs - seeds[0] - Coming(0, staying: true) : needs;
            }

            // Crops that are planted already need no seeds any more.
            var still = plan.aim.Crops ? plan.wanted - grown - Growing() : plan.wanted;
            needs = plan.aim.Crops ? Math.Max(0, Math.Ceiling((still / plan.each) - Hair)) : still;
            return needs - seeds[0] - Coming(0, staying: true);
        }

        // Plants the wanted crop in the patch's free beds.
        private void Grow(int patch, double needs)
        {
            var free = Free(patch);
            var count = plan.aim.Crops ? (int)Math.Min(Math.Min(free.Count, needs), Math.Floor(seeds[0] + Hair)) : 0;
            if (count <= 0)
            {
                return;
            }

            BedSet sown = default;
            for (; sown.Count < count; free -= free.Lowest())
            {
                sown |= free.Lowest();
            }

            seeds[0] -= count;
            var (ripe, meals) = plan.ripens[Every(patch, plan.ripens.Every)];
            Add(new() { Patch = patch, Crop = plan.aim.Target, Gives = plan.aim.Target, Beds = sown, Go = ++goes, Every = plan.ripens.Every, From = At, Ripe = At + ripe, Meals = meals, Ready = At + ripe + Waits.TotalHours });
        }

        // After how many days the player is at a patch's home again: when the first of what's planted there now, or grows there already, needs water.
        private int Every(int patch, int every)
        {
            for (var other = 0; plan.strategy.Feeds == CrossFeeding.Daily && every > 1 && other < plan.homes.Length; other++)
            {
                if (plan.homes[other] == plan.homes[patch])
                {
                    foreach (var growth in beds[other])
                    {
                        every = growth.Ripe > At ? Math.Min(every, growth.Every) : every;
                    }
                }
            }

            return every;
        }

        // Of a crop that gives itself back, so many seeds go into its next cross.
        private double Kept()
        {
            if (plan.rules[0] is not { Loops: true } rule)
            {
                return 0;
            }

            var most = 0;
            for (var patch = 0; patch < plan.patches.Length; patch++)
            {
                if (!plan.fields[patch] && (rule.Layout == CrossLayout.ByTurns || !beds[patch].Exists(g => g.Stays && g.Crop == rule.Gives)))
                {
                    var (one, other) = CrossBeds.Of(plan.patches[patch].Kind, rule.Layout);
                    most = Math.Max(most, rule.One == rule.Gives ? one.Count : other.Count);
                }
            }

            return most;
        }

        // How far off what's on the way usually is.
        private double Spread(int crop)
        {
            double spread = 0;
            foreach (var patch in beds)
            {
                foreach (var growth in patch)
                {
                    foreach (var (at, chance) in growth.Rule?.All ?? [])
                    {
                        spread += at == crop ? growth.Crosses * chance * (1 - chance) : 0;
                    }
                }
            }

            return Math.Sqrt(spread);
        }

        private BedSet Free(int patch)
        {
            var free = BedSet.All(plan.patches[patch].Kind);
            foreach (var growth in beds[patch])
            {
                free -= growth.Beds;
            }

            return free;
        }

        // Crosses a crop in the patch, or one of the two it's crossed from when there are too few of those.
        private Doing Cross(int patch, BedSet free, int crop, double need)
        {
            var rule = plan.rules[crop]!;
            if (rule.Chance <= 0)
            {
                return Doing.Nothing;
            }

            // What stands in the patch either belongs to this cross, or has to be harvested first.
            BedSet one = default, other = default;
            var kind = plan.patches[patch].Kind;
            var (fits, ripe) = (true, true);
            foreach (var growth in beds[patch])
            {
                ripe &= growth.Stays && growth.Ready <= At;
                if (growth.Crop == rule.One)
                {
                    one |= growth.Beds;
                }
                else if (growth.Crop == rule.Other)
                {
                    other |= growth.Beds;
                }
                else
                {
                    fits = false;
                }
            }

            fits &= (one | other).None || ((rule.Layout != CrossLayout.ByTurns || rule.Pace != CrossPace.Whole) && CrossBeds.Fits(kind, rule.Layout, one, other));

            // Then it's worked out as if that was done, with the seeds it's likely to give.
            var open = fits ? free : ripe ? BedSet.All(kind) : default;
            (one, other) = fits ? (one, other) : (default, default);
            if (free.None && !ripe)
            {
                return Doing.Nothing;
            }

            var most = CrossBeds.Fill(kind, rule.Layout, one, other, open, (99, 99), 99, rule.Temporary);
            var (have, haveOther) = (Whole(rule.OneAt, !fits), Whole(rule.OtherAt, !fits));

            // Half of all harvests give less than the average, and another round takes days, so it plants for twice that.
            var fill = Pick(need);

            // A seed that gives itself back is one less until then.
            if (rule.Loops)
            {
                need += rule.One == rule.Gives ? fill.TakesOne : fill.TakesOther;
                fill = Pick(need);
            }

            // The other half is ripe as well. When what it's likely to give leaves less to do than these beds, it's harvested first,
            // or the next cross would wait for a few beds that turn out not to be needed.
            if (rule.Layout == CrossLayout.ByTurns && !(one | other).None && need / rule.Chance < free.Count && beds[patch].TrueForAll(g => g.Ready <= At))
            {
                return Doing.Nothing;
            }

            // A patch with one bed left over is worth its days. Until then the seeds that are missing the most come first.
            var wants = (int)Math.Ceiling((need / rule.Chance) - Hair);
            if (most.Crosses > 0 && fill.Crosses >= Math.Min(wants, Math.Max(1, most.Crosses - 1)))
            {
                return fits ? Grow(fill) : Doing.Clears;
            }

            // What it takes of each: those that stay are planted once, and the others again for every round.
            var whole = most.Crosses > 0 ? most : CrossBeds.Fill(kind, rule.Layout, default, default, BedSet.All(kind), (99, 99), 99, rule.Temporary);
            var full = CrossBeds.Fill(kind, rule.Layout, one, other, most.Crosses > 0 ? open : BedSet.All(kind), (99, 99), Math.Min(wants, whole.Crosses), rule.Temporary);
            var rounds = Math.Max(1, need / rule.Chance / whole.Crosses);
            Span<(int Crop, double Short, double Takes)> parents = stackalloc (int, double, double)[2];
            var count = 0;
            var coming = false;
            foreach (var (parent, takes, first, stays) in new[] { (rule.OneAt, whole.TakesOne, full.TakesOne, rule.Layout == CrossLayout.OneStays), (rule.OtherAt, whole.TakesOther, full.TakesOther, rule.Layout == CrossLayout.OtherStays) })
            {
                if (parent < 0 || parent == crop || plan.rules[parent] is not { } made)
                {
                    continue;
                }

                var comes = Coming(parent, staying: false);
                coming |= comes > 0;
                var has = comes > 0 ? seeds[parent] + comes : Whole(parent);
                var takesAll = stays ? first : Math.Max(first, takes * rounds);
                if (takesAll - has > Hair)
                {
                    parents[count++] = (parent, takesAll - has, ((takesAll - has) / Math.Max(Hair, made.Chance)) + (Math.Max(0, first - has) * 1000));
                }
            }

            // Those that are missing for this very patch first, and then those that take the longest.
            if (count == 2 && parents[1].Takes > parents[0].Takes)
            {
                (parents[0], parents[1]) = (parents[1], parents[0]);
            }

            for (var n = 0; n < count; n++)
            {
                if (Cross(patch, free, parents[n].Crop, parents[n].Short) is not Doing.Nothing and var done)
                {
                    return done;
                }
            }

            // Better a few now than nothing when no more of them are on the way.
            return fill.Crosses == 0 || coming ? Doing.Nothing : fits ? Grow(fill) : Doing.Clears;

            CrossFill Pick(double wanted) => CrossBeds.Fill(kind, rule.Layout, one, other, open, (have, haveOther), (int)Math.Ceiling((2 * wanted / rule.Chance) - Hair), rule.Temporary);

            Doing Grow(CrossFill beds)
            {
                goes++;
                var every = Every(patch, Math.Min(rule.OneGrows.Every, rule.OtherGrows.Every));
                Sow(rule.One, rule.Other, rule.OneAt, beds.One, beds.TakesOne, rule.OneGrows, rule.Layout == CrossLayout.OneStays);
                Sow(rule.Other, rule.One, rule.OtherAt, beds.Other, beds.TakesOther, rule.OtherGrows, rule.Layout == CrossLayout.OtherStays);
                return Doing.Plants;

                void Sow(int sown, int beside, int at, BedSet its, int takes, Fed grows, bool stays)
                {
                    if (its.None)
                    {
                        return;
                    }

                    if (at >= 0)
                    {
                        seeds[at] -= takes;
                    }

                    var (ripe, meals) = grows[every];
                    Add(new() { Patch = patch, Crop = sown, Beside = beside, Gives = rule.Gives, Rule = rule, Beds = its, Alone = beds.Alone & its, Temporary = beds.Temporary & its, Stays = stays, Go = goes, Every = grows.Every, From = At, Ripe = At + ripe, Meals = meals, Ready = At + ripe + Waits.TotalHours });
                }
            }
        }

        // Harvests the crops that stayed, when all of them are ripe. Returns whether there were any.
        private bool Clear(List<Grown> here)
        {
            var any = false;
            for (var n = here.Count - 1; n >= 0; n--)
            {
                if (here[n].Stays && here[n].Ready <= At)
                {
                    Harvest(here[n]);
                    any = true;
                }
            }

            return any;
        }

        private void Add(Grown growth)
        {
            beds[growth.Patch].Add(growth);
            planted.Add(growth);
        }

        private void Harvest(Grown growth)
        {
            beds[growth.Patch].Remove(growth);
            growth.Over = At;
            if (growth.Rule is not { } rule)
            {
                var crops = growth.Beside == 0 ? growth.Beds.Count * plan.each : 0;
                grown += crops;
                Gave(crops);
                return;
            }

            foreach (var (at, chance) in rule.All)
            {
                if (luck is null && at >= 0)
                {
                    seeds[at] += growth.Crosses * chance;
                    Gave(at == 0 && !plan.aim.Crops ? growth.Crosses * chance : 0);
                }
            }

            for (var bed = 0; luck is not null && bed < growth.Crosses; bed++)
            {
                var roll = luck.For(growth.Gives).Next();
                foreach (var (at, chance) in rule.All)
                {
                    roll -= chance;
                    if (roll < 0)
                    {
                        growth.Got += at >= 0 && plan.counted[at] == growth.Gives ? 1 : 0;
                        if (at >= 0)
                        {
                            seeds[at]++;
                            Gave(at == 0 && !plan.aim.Crops ? 1 : 0);
                        }

                        break;
                    }
                }
            }
        }

        private double Growing()
        {
            var count = 0;
            foreach (var patch in beds)
            {
                foreach (var growth in patch)
                {
                    count += growth.Beside == 0 ? growth.Beds.Count * plan.each : 0;
                }
            }

            return count;
        }

        // Seeds that can always be bought or found never run out.
        private int Whole(int at, bool staying = false) => at < 0 ? 99 : (int)Math.Floor(seeds[at] + (staying ? Coming(at, staying: true) - Coming(at, staying: false) : 0) + Hair);

        // How many seeds are likely to come from what grows. Crops that stay keep theirs until they're no longer needed.
        private double Coming(int crop, bool staying)
        {
            double coming = 0;
            foreach (var patch in beds)
            {
                foreach (var growth in patch)
                {
                    if (growth.Rule is not { } rule || (growth.Stays && !staying))
                    {
                        continue;
                    }

                    foreach (var (at, chance) in rule.All)
                    {
                        coming += at == crop ? growth.Crosses * chance : 0;
                    }
                }
            }

            return coming;
        }

        private enum Doing
        {
            Nothing,
            Plants,
            Clears,
        }
    }

    // What a planting of an earlier strategy gives.
    private Rule RuleOf(CrossGrowth growth) => new(new() { One = growth.Crop, Other = growth.Beside, Gives = [growth.Gives] }, growth.Gives, counted, odds, strategy.Feeds);

    // Numbers between 0 and 1 that come out the same on every computer (SplitMix64).
    private sealed class Luck(ulong state)
    {
        private readonly ulong first = state;
        private ulong state = state;

        // With luck of its own for each cross, two strategies get the same results from the same number of beds, whatever they plant first.
        public Dictionary<int, Luck>? Each { get; init; }

        public Luck For(int gives) =>
            Each is null ? this : Each.TryGetValue(gives, out var own) ? own : Each[gives] = new(first ^ ((ulong)gives * 0xD6E8FEB86659FD93));

        public double Next()
        {
            unchecked
            {
                state += 0x9E3779B97F4A7C15;
                var mixed = (state ^ (state >> 30)) * 0xBF58476D1CE4E5B9;
                mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EB;
                return ((mixed ^ (mixed >> 31)) >> 11) * (1.0 / (1UL << 53));
            }
        }
    }
}
