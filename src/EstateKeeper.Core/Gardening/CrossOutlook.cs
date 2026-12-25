namespace EstateKeeper.Core.Gardening;

/// <summary>What a player wants to end up with.</summary>
/// <param name="Target">The crop.</param>
/// <param name="Wanted">How many.</param>
/// <param name="Crops">Whether they want the crops themselves, which grow once more, and not only their seeds.</param>
public sealed record CrossAim(int Target, int Wanted, bool Crops = false);

/// <summary>What grows in a patch for a plan, from the moment it's planted until it's harvested.</summary>
/// <param name="Patch">The patch.</param>
/// <param name="Pair">The two crops that are planted by turns, or null when the wanted crop itself grows there.</param>
/// <param name="Gives">The crop whose seeds the plan wants from it, or the wanted crop.</param>
/// <param name="Beds">How many of its beds are planted.</param>
/// <param name="From">When it's planted.</param>
/// <param name="To">When it's harvested.</param>
/// <param name="Likely">How many seeds or crops it's likely to give.</param>
/// <param name="Lost">How many of its beds die while the player is away.</param>
public sealed record CrossGrowth(CrossPatch Patch, CrossPair? Pair, int Gives, int Beds, DateTimeOffset From, DateTimeOffset To, double Likely, int Lost = 0)
{
    /// <summary>Gets how many it gives at most. The first bed planted has no neighbour yet, so it's never crossed.</summary>
    public int UpTo => Math.Max(0, Beds - Lost - (Pair is null ? 0 : 1));
}

/// <summary>What a plan starts from: a new one from what the player has, and one in use from what came out so far.</summary>
/// <param name="Now">The time now.</param>
/// <param name="Seeds">How many seeds of a crop the player has.</param>
/// <param name="Growing">What the plan has planted already.</param>
/// <param name="Grown">How many of the wanted crops have been harvested, when it's the crops they want.</param>
/// <param name="Holiday">When the player is away, or null. The plan waits for them and goes on when they're back.</param>
public sealed record CrossStand(DateTimeOffset Now, Func<int, int> Seeds, IReadOnlyList<CrossGrowth> Growing, int Grown = 0, Holiday? Holiday = null);

/// <summary>How a plan is likely to go.</summary>
/// <param name="Growths">What grows where and when if every harvest gives about what it does on average, in order.</param>
/// <param name="Early">When it's done if the harvests are good: one plan in four is done by then.</param>
/// <param name="Middle">When it's as likely done as not.</param>
/// <param name="Late">When it's done if they're poor: three plans in four are done by then.</param>
public sealed record CrossDates(IReadOnlyList<CrossGrowth> Growths, DateTimeOffset Early, DateTimeOffset Middle, DateTimeOffset Late);

/// <summary>
/// Plans a cross from one harvest to the next. A cross doesn't always take, and many can give either of two seeds, so
/// how many seeds come out is only known at the harvest. Whenever a patch is free, this picks what helps most there with
/// the seeds that really are in the bags. A calendar follows from doing that with average harvests, and the dates from
/// doing it many times over with luck.
/// </summary>
public sealed class CrossOutlook
{
    /// <summary>How long a ripe patch waits for the player, on average. Few people stand there the moment it's ready.</summary>
    public static readonly TimeSpan Waits = TimeSpan.FromHours(12);

    // How often the plan is tried out to see how far luck moves its end.
    private const int Tries = 400;

    // More plantings than any sensible plan has.
    private const int PlantingsAtMost = 600;

    // Averages add up to a hair less than a whole seed.
    private const double Hair = 1e-6;

    private readonly CrossAim aim;
    private readonly IReadOnlyDictionary<int, CrossPair> route;
    private readonly IReadOnlyList<CrossPatch> patches;
    private readonly Func<CrossPair, int, double> chance;

    /// <summary>Initializes a new instance of the <see cref="CrossOutlook"/> class.</summary>
    /// <param name="aim">What the player wants.</param>
    /// <param name="route">Which two crops are crossed for each crop on the way. The seeds of all others are bought or found.</param>
    /// <param name="patches">The patches it may use, the ones to fill first in front.</param>
    /// <param name="chance">How often a cross gives a crop, from 0 to 1.</param>
    public CrossOutlook(CrossAim aim, IReadOnlyDictionary<int, CrossPair> route, IReadOnlyList<CrossPatch> patches, Func<CrossPair, int, double> chance)
    {
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(patches);
        ArgumentNullException.ThrowIfNull(chance);
        if (!route.ContainsKey(aim.Target))
        {
            throw new ArgumentException("The wanted crop has to be crossed.", nameof(route));
        }

        (this.aim, this.route, this.patches, this.chance) = (aim, route, [.. patches.Where(p => p.Kind != PlanterKind.Flowerpot)], chance);
    }

    /// <summary>Gets how often a cross gives a crop as long as nobody knows better: in a soil it takes so often, and then each of the seeds it can give is as likely.</summary>
    /// <param name="soil">The soil.</param>
    public static Func<CrossPair, int, double> Even(Soil soil)
    {
        ArgumentNullException.ThrowIfNull(soil);
        return (pair, gives) => pair.Gives.Contains(gives) ? soil.CrossesIn100 / 100.0 / pair.Gives.Count : 0;
    }

    /// <summary>Gets the same plan when other plantings have its patches first.</summary>
    /// <param name="others">What grows there for other plans, or will before it's this one's turn.</param>
    public CrossOutlook After(IReadOnlyCollection<CrossGrowth> others)
    {
        ArgumentNullException.ThrowIfNull(others);
        return new(aim, route, [.. patches.Select(p => others.Where(o => State.Same(o.Patch, p)).Select(o => (DateTimeOffset?)o.To).Max() is { } done && !(p.FreeAt > done) ? p with { FreeAt = done } : p)], chance);
    }

    /// <summary>Gets how many seeds of each crop it uses up of those it crosses itself, or keeps because they're what it's for.</summary>
    /// <param name="growths">What it plants.</param>
    public IReadOnlyDictionary<int, int> Uses(IReadOnlyCollection<CrossGrowth> growths)
    {
        ArgumentNullException.ThrowIfNull(growths);
        return route.Keys.ToDictionary(crop => crop, crop => (crop == aim.Target && !aim.Crops ? aim.Wanted : 0) + growths.Sum(g =>
            g.Pair is null ? (g.Gives == crop ? g.Beds : 0) : (g.Pair.One == crop ? (g.Beds + 1) / 2 : 0) + (g.Pair.Other == crop ? g.Beds / 2 : 0)));
    }

    /// <summary>Gets the seeds and soils that some plantings take, seeds before soils. Seeds that the plan crosses itself aren't among them.</summary>
    /// <param name="growths">What's to be planted.</param>
    /// <param name="seed">How the player can come by a crop's seeds.</param>
    /// <param name="soil">How the player can come by a soil item.</param>
    /// <param name="crossesIn">The soil to cross in. Beds without a neighbour to cross with get the plain one.</param>
    public IReadOnlyList<CrossNeed> Needs(IReadOnlyCollection<CrossGrowth> growths, Func<int, SeedOffer> seed, Func<uint, SeedOffer> soil, Soil crossesIn)
    {
        ArgumentNullException.ThrowIfNull(growths);
        ArgumentNullException.ThrowIfNull(seed);
        ArgumentNullException.ThrowIfNull(soil);
        ArgumentNullException.ThrowIfNull(crossesIn);
        var crossed = growths.Where(g => g.Pair is not null).ToList();
        var seeds = crossed
            .SelectMany(g => new[] { (Crop: g.Pair!.One, Count: (g.Beds + 1) / 2), (Crop: g.Pair.Other, Count: g.Beds / 2) })
            .Where(s => !route.ContainsKey(s.Crop))
            .GroupBy(s => s.Crop)
            .Select(g => new CrossNeed(Crops.Find(g.Key), Crops.Find(g.Key)!.Seed, g.Sum(s => s.Count), seed(g.Key)));
        CrossNeed[] all =
        [
            .. seeds,
            new(null, crossesIn.Item, crossed.Sum(g => g.Beds - 1), soil(crossesIn.Item)),
            new(null, Soils.Potting, crossed.Count + growths.Where(g => g.Pair is null).Sum(g => g.Beds), soil(Soils.Potting)),
        ];
        return [.. all.Where(n => n.Need > 0)];
    }

    /// <summary>Gets what to plant now in the patches that are free, in the order of the patches.</summary>
    /// <param name="stand">What there is to start from.</param>
    /// <returns>The plantings, or none when it's better to wait for what grows.</returns>
    public IReadOnlyList<CrossGrowth> Next(CrossStand stand)
    {
        ArgumentNullException.ThrowIfNull(stand);
        var state = new State(this, stand, null);
        return state.Plant();
    }

    /// <summary>Gets a value indicating whether the player has what they wanted.</summary>
    /// <param name="stand">How it stands.</param>
    public bool Done(CrossStand stand)
    {
        ArgumentNullException.ThrowIfNull(stand);
        return new State(this, stand, null).Done;
    }

    /// <summary>Works out how it's likely to go from here, or returns null when it can't get there.</summary>
    /// <param name="stand">What there is to start from.</param>
    public CrossDates? Dates(CrossStand stand)
    {
        ArgumentNullException.ThrowIfNull(stand);
        if (patches.Count == 0 || Run(null) is not { } average)
        {
            return null;
        }

        // The same plan has the same dates each time it's shown.
        var luck = new Luck((ulong)((aim.Target * 1009) + aim.Wanted));
        List<DateTimeOffset> ends = [];
        for (var n = 0; n < Tries; n++)
        {
            if (Run(luck) is { } run)
            {
                ends.Add(run.At);
            }
        }

        ends.Sort();
        return ends.Count < Tries ? null : new(average.Growths, ends[Tries / 4], ends[Tries / 2], ends[Tries * 3 / 4]);

        (IReadOnlyList<CrossGrowth> Growths, DateTimeOffset At)? Run(Luck? with)
        {
            var state = new State(this, stand, with);
            while (!state.Done)
            {
                state.Plant();
                if (state.Growths.Count > PlantingsAtMost || !state.Wait())
                {
                    return null;
                }
            }

            return (state.Growths, state.At);
        }
    }

    // One go at the plan, from one moment to the next.
    private sealed class State
    {
        private readonly CrossOutlook plan;
        private readonly Luck? luck;
        private readonly Dictionary<int, double> seeds = [];
        private readonly List<CrossGrowth> growing;
        private readonly Holiday? holiday;
        private double grown;

        public State(CrossOutlook plan, CrossStand stand, Luck? luck)
        {
            (this.plan, this.luck, At, growing, grown) = (plan, luck, stand.Now, [.. stand.Growing], stand.Grown);
            holiday = stand.Holiday?.BackAt > At ? stand.Holiday : null;
            for (var n = 0; n < growing.Count; n++)
            {
                growing[n] = Until(growing[n]);
            }

            foreach (var crop in plan.route.Keys)
            {
                seeds[crop] = stand.Seeds(crop);
            }
        }

        public DateTimeOffset At { get; private set; }

        /// <summary>Gets everything that was planted, in order.</summary>
        public List<CrossGrowth> Growths { get; } = [];

        public bool Done => plan.aim.Crops ? grown + Hair >= plan.aim.Wanted : seeds[plan.aim.Target] + Hair >= plan.aim.Wanted;

        // Plants every patch that's free, as long as there's something useful for it.
        public IReadOnlyList<CrossGrowth> Plant()
        {
            // The last round, at the moment the player leaves, still plants what can be left alone.
            List<CrossGrowth> planted = [];
            if (At > holiday?.LeavesAt && At < holiday.BackAt)
            {
                return planted;
            }

            foreach (var patch in plan.patches.Where(p => !(p.FreeAt > At) && growing.All(g => !Same(g.Patch, p))))
            {
                if (Pick(patch) is not { } pick || Until(pick) is not { Lost: 0 } next)
                {
                    continue;
                }

                if (next.Pair is { } pair)
                {
                    Take(pair.One, (next.Beds + 1) / 2);
                    Take(pair.Other, next.Beds / 2);
                }
                else
                {
                    Take(next.Gives, next.Beds);
                }

                growing.Add(next);
                Growths.Add(next);
                planted.Add(next);
            }

            return planted;

            void Take(int crop, int count)
            {
                if (seeds.TryGetValue(crop, out var have))
                {
                    seeds[crop] = have - count;
                }
            }
        }

        // Goes on to the next harvest, or to the next patch that comes free. Returns whether there is one.
        public bool Wait()
        {
            DateTimeOffset[] back = holiday?.BackAt is { } at && at > At ? [at] : [];
            var next = back.Concat(growing.Select(g => g.To)).Concat(plan.patches.Where(p => p.FreeAt > At).Select(p => p.FreeAt!.Value)).DefaultIfEmpty(DateTimeOffset.MaxValue).Min();
            if (next == DateTimeOffset.MaxValue)
            {
                return false;
            }

            At = next > At ? next : At;
            foreach (var growth in growing.Where(g => g.To <= At).ToList())
            {
                growing.Remove(growth);
                Harvest(growth);
            }

            return true;
        }

        // What becomes of a patch while the player is away: what's ripe waits for them, and what has to be watered dies.
        private CrossGrowth Until(CrossGrowth growth)
        {
            if (holiday?.At(growth.Patch.Home, At) is not { } away || growth.To <= away.LeavesAt)
            {
                return growth;
            }

            // The last round harvests what's ripe by then.
            if (growth.To - Waits <= away.LeavesAt)
            {
                return growth with { To = away.LeavesAt };
            }

            (Crop Crop, int Beds)[] crops = growth.Pair is { } pair
                ? [(Crops.Find(pair.One)!, (growth.Beds + 1) / 2), (Crops.Find(pair.Other)!, growth.Beds / 2)]
                : [(Crops.Find(growth.Gives)!, growth.Beds)];
            var watered = growth.From > away.LeavesAt ? growth.From : away.LeavesAt;
            var left = growth with { Lost = crops.Where(c => !away.Lasts(watered + c.Crop.Wilts, growth.From + c.Crop.Grows)).Sum(c => c.Beds) };
            return left with
            {
                To = left.Lost == growth.Beds || growth.To < away.BackAt ? away.BackAt : growth.To,
                Likely = growth.UpTo == 0 ? 0 : growth.Likely * left.UpTo / growth.UpTo,
            };
        }

        private void Harvest(CrossGrowth growth)
        {
            if (growth.Pair is not { } pair)
            {
                grown += growth.UpTo;
                return;
            }

            foreach (var crop in pair.Gives.Where(seeds.ContainsKey).Where(_ => luck is null))
            {
                seeds[crop] += growth.UpTo * plan.chance(pair, crop);
            }

            for (var bed = 0; luck is not null && bed < growth.UpTo; bed++)
            {
                var roll = luck.Next();
                foreach (var crop in pair.Gives)
                {
                    roll -= plan.chance(pair, crop);
                    if (roll < 0)
                    {
                        if (seeds.TryGetValue(crop, out var have))
                        {
                            seeds[crop] = have + 1;
                        }

                        break;
                    }
                }
            }
        }

        private CrossGrowth? Pick(CrossPatch patch)
        {
            // Crops that are planted already need no seeds any more.
            var (target, crops) = (plan.aim.Target, plan.aim.Crops);
            var planted = crops ? grown + growing.Where(g => g.Pair is null).Sum(g => g.UpTo) : 0;
            var need = plan.aim.Wanted - planted - seeds[target] - Coming(target);
            if (need > Hair)
            {
                return Cross(patch, target, need);
            }

            var beds = crops ? (int)Math.Min(Math.Min(patch.Beds, plan.aim.Wanted - planted), Whole(target)) : 0;
            return beds <= 0 ? null : new(patch, null, target, beds, At, At + Crops.Find(target)!.Grows + Waits, beds);
        }

        // Crosses a crop in the patch, or one of the two it's crossed from when there are too few of those.
        private CrossGrowth? Cross(CrossPatch patch, int crop, double need)
        {
            var pair = plan.route[crop];
            var chance = plan.chance(pair, crop);
            if (chance <= 0)
            {
                return null;
            }

            // One bed in every patch isn't crossed.
            var wants = Math.Min(patch.Beds, 1 + (int)Math.Ceiling((need / chance) - Hair));
            var (one, other) = (Whole(pair.One), Whole(pair.Other));

            // Half of all harvests give less than the average, and another round takes days, so it plants for twice that.
            var most = Math.Min(patch.Beds, 1 + (int)Math.Ceiling((2 * need / chance) - Hair));
            var beds = Math.Min(most, (2 * Math.Min(one, other)) + (one == other ? 0 : 1));

            // A patch with one bed left over is worth its days. Until then the seeds that are missing the most come first.
            if (beds >= Math.Min(wants, patch.Beds - 1))
            {
                return Grow(beds);
            }

            var half = Math.Max(need / chance * patch.Beds / patch.UpTo / 2, wants / 2);
            var parents = new[] { pair.One, pair.Other }
                .Where(plan.route.ContainsKey)
                .Select(p => (Crop: p, Has: Coming(p) is > 0 and var coming ? seeds[p] + coming : Whole(p), Takes: 1 / Math.Max(Hair, plan.chance(plan.route[p], p))))
                .ToList();
            foreach (var (parent, has, _) in parents
                .OrderByDescending(p => Math.Max(0, ((wants + 1) / 2) - p.Has))
                .ThenByDescending(p => (half - p.Has) * p.Takes)
                .Where(p => half - p.Has > Hair))
            {
                if (Cross(patch, parent, half - has) is { } first)
                {
                    return first;
                }
            }

            // Better a few now than nothing when no more of them are on the way.
            return beds >= 2 && parents.All(p => Coming(p.Crop) <= 0) ? Grow(beds) : null;

            CrossGrowth Grow(int count)
            {
                // The crop there's more of gets the first bed.
                var order = one >= other ? pair : pair with { One = pair.Other, Other = pair.One };
                return new(patch, order, crop, count, At, At + CrossPlanner.Grows(pair) + Waits, (count - 1) * chance);
            }
        }

        // Seeds that can always be bought or found never run out.
        private int Whole(int crop) => seeds.TryGetValue(crop, out var have) ? (int)Math.Floor(have + Hair) : PlantingsAtMost;

        private double Coming(int crop) => growing.Where(g => g.Pair is not null).Sum(g => g.Pair!.Gives.Contains(crop) ? g.UpTo * plan.chance(g.Pair, crop) : 0);

        public static bool Same(CrossPatch one, CrossPatch other) => one.Home == other.Home && one.Kind == other.Kind && one.Number == other.Number;
    }

    // Numbers between 0 and 1 that come out the same on every computer (SplitMix64).
    private sealed class Luck(ulong state)
    {
        private ulong state = state;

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
