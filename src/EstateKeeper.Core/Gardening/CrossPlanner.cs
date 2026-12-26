using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>What a crossbreeding plan is best at.</summary>
public enum CrossGoal
{
    /// <summary>The seeds are there the soonest.</summary>
    FewestDays,

    /// <summary>The seeds and soils to buy cost the least.</summary>
    LowestCost,

    /// <summary>The fewest seeds are to be found or bought.</summary>
    MostOwned,
}

/// <summary>How a player can come by a seed or a soil, apart from crossing it.</summary>
/// <param name="Owned">How many they have.</param>
/// <param name="Price">What one costs on the market board, or null when none is known to be for sale.</param>
/// <param name="Findable">Whether it can be gathered, or bought from a merchant.</param>
/// <param name="Gathered">Whether it can be gathered, which costs nothing.</param>
public sealed record SeedOffer(int Owned = 0, long? Price = null, bool Findable = false, bool Gathered = false)
{
    /// <summary>Gets what it costs to get one, or null when nobody knows.</summary>
    public long? Costs => Gathered ? 0 : Price;

    /// <summary>Gets whether more can be had than the player has.</summary>
    public bool CanGet => Findable || Price is not null;
}

/// <summary>A garden patch that a plan may use.</summary>
/// <param name="Home">The home it belongs to, or null for a patch the player doesn't have yet.</param>
/// <param name="Kind">Its kind. Crops in flowerpots have no neighbours, so those can't cross.</param>
/// <param name="Number">Its number in the garden.</param>
/// <param name="FreeAt">When its last crop is ready, or null when it's empty.</param>
public sealed record CrossPatch(Estate? Home, PlanterKind Kind, int Number = 1, DateTimeOffset? FreeAt = null)
{
    /// <summary>Gets how many beds it has.</summary>
    public int Beds => Garden.BedsIn(Kind);

    /// <summary>Gets the patches of homes, as they're planted now. Nobody knows when a crop that hasn't been recognised is ready, so those patches count as free. Nor when someone else harvests a crop of theirs: until then a patch comes free the day after tomorrow at the earliest.</summary>
    public static IReadOnlyList<CrossPatch> Of(IEnumerable<Estate> homes, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(homes);
        return
        [
            .. from home in homes
               from planter in home.Garden?.Planters ?? []
               where planter.Kind != PlanterKind.Flowerpot
               let theirs = planter.Beds.Exists(b => b.ByOthers) ? new DateTimeOffset(now.UtcDateTime.Date.AddDays(2), TimeSpan.Zero) : (DateTimeOffset?)null
               let ready = planter.Beds.Where(b => b.Look is not (BedLook.Empty or BedLook.Dead or BedLook.Ready)).Select(b => b.ReadyAt).Append(theirs).Max()
               select new CrossPatch(home, planter.Kind, planter.Number, ready > now ? ready : null),
        ];
    }

    /// <summary>Gets how many crosses it gives at most. The first bed planted has no neighbour yet, so it's never crossed.</summary>
    public int UpTo => Beds - 1;
}

/// <summary>What a crossbreeding plan is asked for.</summary>
/// <param name="Target">The crop whose seeds are wanted.</param>
/// <param name="Wanted">How many seeds.</param>
/// <param name="Goal">What the plan should be best at.</param>
/// <param name="Patches">The patches it may use.</param>
/// <param name="Seed">How the player can come by a crop's seeds.</param>
/// <param name="Soil">How the player can come by a soil item.</param>
/// <param name="Now">The time.</param>
public sealed record CrossRequest(int Target, int Wanted, CrossGoal Goal, IReadOnlyList<CrossPatch> Patches, Func<int, SeedOffer> Seed, Func<uint, SeedOffer> Soil, DateTimeOffset Now)
{
    /// <summary>Gets the soil to cross in.</summary>
    public Soil In { get; init; } = Soils.Best;

    /// <summary>Gets the patches the player chose for the crops that are crossed. The plan finds one for the others.</summary>
    public IReadOnlyDictionary<int, CrossPatch> Where { get; init; } = new Dictionary<int, CrossPatch>();
}

/// <summary>One patch planted with two crops by turns.</summary>
/// <param name="Pair">The two crops.</param>
/// <param name="Gives">The crop that the plan wants from them.</param>
/// <param name="Patch">Where they grow.</param>
public sealed record CrossBed(CrossPair Pair, Crop Gives, CrossPatch Patch)
{
    /// <summary>Gets what else a cross of the two can give.</summary>
    public IReadOnlyList<int> Also => [.. Pair.Gives.Where(g => g != Gives.Id)];

    /// <summary>Gets the crop of each bed, in the order they're planted: by turns, so that every bed after the first has a neighbour to cross with.</summary>
    public IReadOnlyList<int> Order => [.. Enumerable.Range(0, Patch.Beds).Select(n => n % 2 == 0 ? Pair.One : Pair.Other)];

    /// <summary>Gets how long both crops grow.</summary>
    public TimeSpan Grows => CrossPlanner.Grows(Pair);

    /// <summary>Gets how often the patch is to be watered, or null when it's ready before a crop could wilt.</summary>
    public TimeSpan? Water => new[] { Crops.Find(Pair.One)?.Wilts, Crops.Find(Pair.Other)?.Wilts }.Min();
}

/// <summary>Patches that grow at the same time.</summary>
/// <param name="From">When they're planted.</param>
/// <param name="To">When the last of them is ready.</param>
/// <param name="Beds">The patches.</param>
public sealed record CrossStep(DateTimeOffset From, DateTimeOffset To, IReadOnlyList<CrossBed> Beds);

/// <summary>A seed or soil that a round of the plan needs.</summary>
/// <param name="Crop">The crop of the seed, or null for a soil.</param>
/// <param name="Item">The item.</param>
/// <param name="Need">How many one round takes.</param>
/// <param name="Offer">How the player can come by it.</param>
public sealed record CrossNeed(Crop? Crop, uint Item, int Need, SeedOffer Offer)
{
    /// <summary>Gets how many of them the player has, and never more than it takes.</summary>
    public int Have => Math.Min(Need, Offer.Owned);

    /// <summary>Gets how many are to be found or bought.</summary>
    public int ToGet => Need - Have;
}

/// <summary>How to grow the seeds a player wants.</summary>
/// <param name="Target">The crop whose seeds are wanted.</param>
/// <param name="Wanted">How many.</param>
/// <param name="Steps">The steps of the first round.</param>
/// <param name="Rounds">How often the steps are done, because one round gives <paramref name="PerRound"/> seeds at most.</param>
/// <param name="PerRound">How many seeds one round gives at most.</param>
/// <param name="ReadyAt">When the last round is ready.</param>
/// <param name="Needs">What the first round takes, seeds before soils.</param>
public sealed record CrossPlan(Crop Target, int Wanted, IReadOnlyList<CrossStep> Steps, int Rounds, int PerRound, DateTimeOffset ReadyAt, IReadOnlyList<CrossNeed> Needs)
{
    /// <summary>Gets how many seeds and soils are to be found or bought for the first round.</summary>
    public int ToGet => Needs.Sum(n => n.ToGet);

    /// <summary>Gets the patch whose crops the first step waits for, or null when it can start now.</summary>
    public CrossPatch? WaitsFor => Steps[0].Beds.Select(b => b.Patch).FirstOrDefault(p => p.FreeAt == Steps[0].From);
}

/// <summary>
/// Works out how to cross the seeds a player wants from seeds they can come by. A cross is decided the moment a crop is
/// planted beside another, so each patch grows two crops by turns, and what they give goes into the next step.
/// </summary>
public static class CrossPlanner
{
    // The most seeds of one crop a patch takes: half of a deluxe patch.
    private const int Share = 4;

    /// <summary>Gets how long a patch with two crops grows.</summary>
    public static TimeSpan Grows(CrossPair pair)
    {
        ArgumentNullException.ThrowIfNull(pair);
        var (one, other) = (Crops.Find(pair.One)?.Grows ?? TimeSpan.Zero, Crops.Find(pair.Other)?.Grows ?? TimeSpan.Zero);
        return one > other ? one : other;
    }

    /// <summary>Makes the best plan, or returns null when no cross gives the crop, the player can't come by the seeds, or there's no patch.</summary>
    public static CrossPlan? Plan(CrossTable table, CrossRequest request)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(request);
        CrossPatch[] patches = [.. request.Patches.Where(p => p.Kind != PlanterKind.Flowerpot)];
        if (patches.Length == 0 || request.Wanted < 1)
        {
            return null;
        }

        // The largest patches give the most, those that are free first start the soonest, and with only the ones that
        // are free now there's nothing to wait for.
        CrossPatch[] large = [.. patches.OrderByDescending(p => p.Beds).ThenBy(p => Free(p, request))];
        CrossPatch[] soon = [.. large.OrderBy(p => Free(p, request))];
        CrossPatch[] now = [.. large.Where(p => Free(p, request) == request.Now)];
        CrossPatch[][] orders = now.Length == patches.Length ? [large] : now.Length > 0 ? [large, soon, now] : [large, soon];

        // Seeds that can only be crossed may be in the bags, but too few of them for every round.
        return Best(bags: true) ?? Best(bags: false);

        CrossPlan? Best(bool bags)
        {
            var ways = Ways(table, request, patches.Length, bags);
            (CrossPlan Plan, Score Score)? best = null;
            foreach (var pair in table.For(request.Target).Where(p => ways.ContainsKey(p.One) && ways.ContainsKey(p.Other)))
            {
                foreach (var order in orders)
                {
                    if (Draw(table, request, pair, ways, order) is { } drawn && (best is not { } known || drawn.Score.Before(known.Score, request.Goal)))
                    {
                        best = drawn;
                    }
                }
            }

            return best?.Plan;
        }
    }

    /// <summary>
    /// Gets which two crops the best plan crosses for each crop on the way, or null when there's no plan. Seeds in the bags
    /// may run out, so it says how to cross those too.
    /// </summary>
    public static IReadOnlyDictionary<int, CrossPair>? Route(CrossTable table, CrossRequest request)
    {
        if (Plan(table, request) is not { } plan)
        {
            return null;
        }

        var ways = Ways(table, request, request.Patches.Count(p => p.Kind != PlanterKind.Flowerpot), bags: false);
        var last = plan.Steps.SelectMany(s => s.Beds).First(b => b.Gives.Id == request.Target).Pair;
        if (!ways.ContainsKey(last.One) || !ways.ContainsKey(last.Other))
        {
            // It only works with what's in the bags. Another pair can be crossed for as long as it takes, if there's one.
            return Route(table, request with { Seed = c => request.Seed(c) is { CanGet: false } bagged && table.For(c).Count > 0 ? bagged with { Owned = 0 } : request.Seed(c) });
        }

        Dictionary<int, CrossPair> route = new() { [request.Target] = last };
        Queue<int> open = new(Parents(last));
        while (open.TryDequeue(out var crop))
        {
            if (ways[crop].Pair is { } pair && route.TryAdd(crop, pair))
            {
                Array.ForEach(Parents(pair), open.Enqueue);
            }
        }

        return route;
    }

    private static DateTimeOffset Free(CrossPatch patch, CrossRequest request) => patch.FreeAt > request.Now ? patch.FreeAt.Value : request.Now;

    // The best way to come by each crop's seeds, as many as a patch takes: they're there, are bought or found, or two
    // others are crossed. A better way to one can be a better way to the next, so this goes on until nothing changes.
    // Every cross adds days, so no crop ends up needing itself.
    private static Dictionary<int, Way> Ways(CrossTable table, CrossRequest request, int patches, bool bags)
    {
        Dictionary<int, Way> ways = [];
        var rounds = Rounds(request.Wanted, request.Patches.Max(p => p.UpTo));
        foreach (var crop in Crops.All.Select(c => c.Id).Where(c => c != request.Target))
        {
            if (Direct(request.Seed(crop), crossed: table.For(crop).Count > 0, bags ? rounds : 0) is { } score)
            {
                ways[crop] = new Way(score, null);
            }
        }

        var soil = Price(request.Soil(request.In.Item));
        for (var better = true; better;)
        {
            better = false;
            foreach (var crop in table.Crossed.Where(c => c != request.Target))
            {
                foreach (var pair in table.For(crop))
                {
                    if (!ways.TryGetValue(pair.One, out var one) || !ways.TryGetValue(pair.Other, out var other))
                    {
                        continue;
                    }

                    var score = one.Score.With(other.Score, sideBySide: patches > 1).Then(Grows(pair), soil, pair.Share(crop) < 1);
                    if (!ways.TryGetValue(crop, out var known) || score.Before(known.Score, request.Goal))
                    {
                        ways[crop] = new Way(score, pair);
                        better = true;
                    }
                }
            }
        }

        return ways;
    }

    // Seeds that no cross gives have to come from somewhere, even when nobody knows from where.
    private static Score? Direct(SeedOffer offer, bool crossed, int rounds)
    {
        var missing = Math.Max(0, Share - offer.Owned);
        return offer.CanGet || !crossed ? new Score(0, missing * Price(offer), offer.Price is null ? missing : 0, missing, 0)
            : rounds > 0 && offer.Owned / rounds >= Share ? default(Score)
            : null;
    }

    // How often a patch has to grow for so many seeds.
    private static int Rounds(int seeds, int upTo) => (seeds + upTo - 1) / upTo;

    private static long Price(SeedOffer offer) => offer.Price ?? 0;

    // Puts the crosses of one plan into the patches, step by step.
    private static (CrossPlan Plan, Score Score)? Draw(CrossTable table, CrossRequest request, CrossPair last, Dictionary<int, Way> ways, CrossPatch[] patches)
    {
        // The patch the player chose for a crop, or else the first one.
        CrossPatch In(int crop) => request.Where.TryGetValue(crop, out var chosen) ? chosen : patches[0];

        // What is crossed on the way, and in how many steps it can be there.
        Dictionary<int, CrossPair> crossed = new() { [request.Target] = last };
        Dictionary<int, int> level = [];
        var levels = Level(request.Target);

        // How many seeds of each are still needed in a round. The last cross gets one patch, or as many as it takes when
        // it's the only one. The others may be in the bags, which have to last for all rounds.
        var rounds = Rounds(request.Wanted, In(request.Target).UpTo);
        Dictionary<int, int> left = new() { [request.Target] = levels == 1 ? request.Wanted : 1 };
        foreach (var crop in level.Keys.OrderByDescending(c => level[c]).ThenBy(c => c).ToArray())
        {
            left[crop] = left.GetValueOrDefault(crop) - (crop == request.Target ? 0 : request.Seed(crop).Owned / rounds);
            if (left[crop] <= 0)
            {
                crossed.Remove(crop);
                continue;
            }

            var times = crop == request.Target ? 1 : Rounds(left[crop], In(crop).UpTo);
            foreach (var parent in Parents(crossed[crop]).Where(level.ContainsKey))
            {
                left[parent] = left.GetValueOrDefault(parent) + (times * In(crop).Beds / 2);
            }
        }

        List<CrossStep> steps = [];
        var start = request.Now;
        while (steps.Count == 0 || steps[^1].Beds.All(b => b.Gives.Id != request.Target))
        {
            // First a patch for every crop whose turn it is, then more for those that need more.
            var turn = left.Where(c => c.Value > 0 && Parents(crossed[c.Key]).All(p => left.GetValueOrDefault(p) <= 0)).Select(c => c.Key).OrderBy(c => level[c]).ThenBy(c => c).ToArray();
            List<CrossBed> beds = [];
            List<CrossPatch> free = [.. patches.Except(turn.Where(request.Where.ContainsKey).Select(In))];
            for (var n = 0; Next(n) is { } crop; n++)
            {
                // Two crops the player wants in the same patch take turns.
                var patch = n < turn.Length && request.Where.ContainsKey(crop) ? In(crop) : free.FirstOrDefault();
                if (patch is null || beds.Any(b => b.Patch == patch))
                {
                    if (n < turn.Length)
                    {
                        continue;
                    }

                    break;
                }

                free.Remove(patch);
                beds.Add(new CrossBed(crossed[crop], Crops.Find(crop)!, patch));
                left[crop] -= patch.UpTo;
            }

            var from = beds.Max(b => Free(b.Patch, request));
            from = from > start ? from : start;
            start = from + beds.Max(b => b.Grows);
            steps.Add(new CrossStep(from, start, beds));

            int? Next(int n) => n < turn.Length ? turn[n] : turn.Where(c => left[c] > 0).Select(c => (int?)c).FirstOrDefault();
        }

        var perRound = steps[^1].Beds.Where(b => b.Gives.Id == request.Target).Sum(b => b.Patch.UpTo);
        rounds = Rounds(request.Wanted, perRound);
        var ready = start + ((rounds - 1) * TimeSpan.FromTicks(steps.Sum(s => (s.To - s.From).Ticks)));

        var all = steps.SelectMany(s => s.Beds).ToArray();
        var seeds = all
            .SelectMany(b => Parents(b.Pair).Select(p => (Crop: p, Need: b.Patch.Beds / 2)))
            .Where(s => !crossed.ContainsKey(s.Crop))
            .GroupBy(s => s.Crop)
            .Select(g => new CrossNeed(Crops.Find(g.Key), Crops.Find(g.Key)!.Seed, g.Sum(s => s.Need), request.Seed(g.Key)));
        CrossNeed[] needs =
        [
            .. seeds,
            new(null, request.In.Item, all.Sum(b => b.Patch.UpTo), request.Soil(request.In.Item)),
            new(null, Soils.Potting, all.Length, request.Soil(Soils.Potting)),
        ];

        // The bags may hold seeds enough for one patch, and not for all of them.
        if (needs.Any(n => n is { Crop: { } crop, Offer.CanGet: false } && n.Need * rounds > n.Offer.Owned && table.For(crop.Id).Count > 0))
        {
            return null;
        }

        var missing = needs.Select(n => (Need: n, Missing: Math.Max(0, (n.Need * rounds) - n.Offer.Owned))).ToArray();
        var score = new Score(
            (ready - request.Now).TotalDays,
            missing.Sum(m => m.Missing * Price(m.Need.Offer)),
            missing.Where(m => m.Need.Crop is not null && m.Need.Offer.Price is null).Sum(m => m.Missing),
            missing.Where(m => m.Need.Crop is not null).Sum(m => m.Missing),
            all.Count(b => b.Pair.Share(b.Gives.Id) < 1));
        return (new CrossPlan(Crops.Find(request.Target)!, request.Wanted, steps, rounds, perRound, ready, needs), score);

        int Level(int crop)
        {
            if (level.TryGetValue(crop, out var known))
            {
                return known;
            }

            if (crop != request.Target)
            {
                if (ways[crop].Pair is not { } pair)
                {
                    return 0;
                }

                crossed[crop] = pair;
            }

            return level[crop] = 1 + Parents(crossed[crop]).Max(Level);
        }
    }

    private static int[] Parents(CrossPair pair) => [pair.One, pair.Other];

    // How to come by a crop's seeds: by crossing the pair, or without one when it's null.
    private sealed record Way(Score Score, CrossPair? Pair);

    // What a plan takes. Unsure counts the patches whose crosses give what's wanted only half of the time.
    private readonly record struct Score(double Days, long Gil, int Unpriced, int ToGet, int Unsure)
    {
        public Score With(Score other, bool sideBySide) => new(
            sideBySide ? Math.Max(Days, other.Days) : Days + other.Days,
            Gil + other.Gil,
            Unpriced + other.Unpriced,
            ToGet + other.ToGet,
            Unsure + other.Unsure);

        public Score Then(TimeSpan grows, long soil, bool unsure) => this with { Days = Days + grows.TotalDays, Gil = Gil + ((GardenBeds - 1) * soil), Unsure = Unsure + (unsure ? 1 : 0) };

        // Seeds without a known price could cost anything, so the cheapest plan has the fewest of them. A cross of
        // two kinds gives half as many of the seed that's wanted, for the same money.
        public bool Before(Score other, CrossGoal goal) => Key(goal).CompareTo(other.Key(goal)) < 0;

        private const int GardenBeds = 8;

        private (double, double, double, double, double) Key(CrossGoal goal) => goal switch
        {
            CrossGoal.LowestCost => (Unpriced, Gil * (1.0 + Unsure), Unsure, Days, ToGet),
            CrossGoal.MostOwned => (ToGet, Unsure, Days, Unpriced, Gil),
            _ => (Days, Unsure, Unpriced, Gil, ToGet),
        };
    }
}
