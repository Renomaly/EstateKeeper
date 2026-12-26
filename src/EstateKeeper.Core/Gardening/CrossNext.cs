namespace EstateKeeper.Core.Gardening;

/// <summary>
/// Works out how one plan goes on: with the same crosses, and the beds, dates and amounts that are best from here. Whether
/// that needs the player's OK follows from what they allowed, and a different cross is always their choice.
/// </summary>
/// <param name="own">The plan, as it was when the course was made.</param>
/// <param name="asking">What its ways follow from: its patches, seeds and what everything costs.</param>
/// <param name="elsewhere">The patches of the player's other gardens.</param>
/// <param name="harvested">What was harvested last, or null.</param>
/// <param name="seeds">How many seeds of a crop there are, whoever needs them.</param>
/// <param name="taken">Gets what other plans lose when it plants something.</param>
internal sealed class CrossNext(CrossCourse.Case own, CrossAsking asking, IReadOnlyList<CrossPatch> elsewhere, CrossSowing? harvested, Func<int, int> seeds, Func<IReadOnlyList<CrossPlanting>, List<CrossTake>> taken)
{
    // Another garden is only worth a question when the plan is done this much sooner with it.
    private static readonly TimeSpan Matters = TimeSpan.FromDays(3);

    // Another way is only worth a word when it's a tenth better, and by more than a few visits.
    private const double MuchBetter = 0.9, LeastGain = 3 * CrossWays.VisitWorth;

    // A change of beds or amounts has to be more than luck.
    private const double Better = 0.98;

    // Another way on has to be a good deal better, so it needn't be found to the last gil.
    private readonly CrossSearch search = new(asking) { Beginnings = 20, Rounds = [(60, 40), (10, 120), (2, CrossOutlook.Tries)] };

    /// <summary>Gets how much gil the player has.</summary>
    public long Purse { get; init; } = long.MaxValue;

    /// <summary>Gets a value indicating whether the prices have been looked up.</summary>
    public bool Priced { get; init; } = true;

    /// <summary>Gets what it's likely to grow from now on.</summary>
    public IReadOnlyList<CrossGrowth> Growths { get; private set; } = [];

    private DateTimeOffset Now => asking.Stand.Now;

    /// <summary>Works it out.</summary>
    public CrossPlanned Work()
    {
        // What it was going to do stands until there's something better.
        CrossPlanned before = new(own.Use)
        {
            Strategy = own.Whole,
            Plantings = own.Later,
            Early = own.Early,
            Late = own.Late,
            Costs = own.Costs,
            News = own.News,
            Limits = own.Limits,
            Asks = own.Asks,
            Fork = own.Fork,
        };
        var strategy = own.Strategy;
        if (own.Last == 0 && OutlookOf(strategy).Done(asking.Stand))
        {
            return before with { DoneAt = Now, Plantings = [], Asks = null, Fork = null };
        }

        var first = own.Late is null;
        if (harvested is null && own.Asks is null && !first && own.Fork is not { Stops: true } && DatesOf(strategy, 0) is { } quick)
        {
            // Nothing came out that was still in doubt, so its dates stay as they are. Whatever changed, it may not go beyond
            // what the player allowed. While a patch is only half harvested, nobody knows yet whether it has to: the plan
            // stays as it is until the rest is in.
            var same = PlantingsOf(strategy, quick.Growths);
            Growths = quick.Growths;
            var goes = ChangeOf(strategy, quick, same);
            var limits = LimitsFor(goes);
            if (limits.Beyond(goes).Count == 0)
            {
                return before with { Plantings = same, Stays = StaysOf(quick.Growths), Costs = goes.Gil, Limits = limits };
            }

            if (own.Halved)
            {
                return before;
            }
        }

        // The planner's own strategy may change its beds and amounts. The player's stays as they made it.
        strategy = own.Whole.Custom || (own.Planted.Count == 0 && DatesOf(strategy, 0) is not null) ? strategy : Settled(strategy);
        if (DatesOf(strategy, CrossOutlook.Tries) is not { } dates)
        {
            Growths = [];
            return before with { Plantings = [], Early = Now, Late = Now };
        }

        Growths = dates.Growths;
        var plantings = PlantingsOf(strategy, dates.Growths);
        var change = ChangeOf(strategy, dates, plantings);
        var found = before with
        {
            Strategy = WholeOf(strategy),
            Plantings = plantings,
            Stays = StaysOf(dates.Growths),
            Early = dates.Early,
            Late = dates.Late,
            Costs = change.Gil,
            Limits = LimitsFor(change),
        };

        // The player has just started it, or changed something about it.
        if (first)
        {
            return found with { Fork = ForkOf(strategy, change, null) };
        }

        found = harvested is null ? found : found with { News = NewsOf(harvested, plantings, change.Gil) };
        var beyond = found.Limits!.Beyond(change).Count > 0;
        var fork = ForkOf(strategy, change, harvested is null ? null : found.News, beyond);
        if (!beyond || fork is { Stops: true })
        {
            return found with { Asks = null, Fork = fork };
        }

        return found with { Asks = (change.DoneBy > found.Limits.DoneBy ? Faster(strategy, change) : null) ?? change, Fork = fork };
    }

    // What it may do by itself. A new plan's limits follow from what it's likely to take.
    private CrossLimits LimitsFor(CrossChange change) => own.Limits is { Gil: < long.MaxValue } known ? known : CrossLimits.For(change);

    private CrossOutlook OutlookOf(CrossStrategy strategy) => new(asking.Aim, strategy, asking.Patches, asking.Odds);

    private CrossDates? DatesOf(CrossStrategy strategy, int tries) => OutlookOf(strategy).Dates(search.StandOf(strategy), tries);

    // What a way is worth to the player, who chose one of them at the start. What they allowed goes first. Among ways that
    // all need their OK, it's the same balance as ever, or a few days too late would be bought off at any price.
    private double Weighed(CrossRated way) => Plain(way.Spend, way.Days, way.Visits)
        + (own.Limits is { Gil: < long.MaxValue } limits && (way.Spend > limits.Gil - Spent || Now + TimeSpan.FromDays(way.Days) > limits.DoneBy) ? 1e9 : 0);

    private double Plain(double spend, double days, double visits) => own.Way switch
    {
        CrossWayKind.Cheapest => spend + (days * 0.01),
        CrossWayKind.Fastest => days + (spend * 1e-9),
        _ => CrossWays.Score(spend, days, visits, own.DayWorth),
    };

    // The same crosses in other beds, with more or fewer seeds or crops bought, when that's better from here.
    private CrossStrategy Settled(CrossStrategy strategy)
    {
        bool Same(CrossStrategy other) => other.Crosses.Count == strategy.Crosses.Count
            && other.Crosses.All(c => strategy.Crosses.TryGetValue(c.Key, out var rule) && rule.Soil == c.Value.Soil && rule.Crosses(c.Value.One, c.Value.Other));
        if (search.Rate(strategy) is not { } at)
        {
            // It can't get there any more, such as when the last seed that gives itself back is gone: then it takes another one.
            return search.Beside(strategy).Where(Same).Select(search.Rate).OfType<CrossRated>().MinBy(Weighed)?.Strategy ?? strategy;
        }

        while (search.Beside(at.Strategy).Where(Same).Select(search.Rate).OfType<CrossRated>().MinBy(Weighed) is { } next && Weighed(next) < Weighed(at) - 1e-6)
        {
            at = next;
        }

        const int Tries = 120;
        return at.Strategy != strategy && search.Tried(strategy, Tries) is { } was && search.Tried(at.Strategy, Tries) is { } then && Weighed(then) < Weighed(was) * Better ? at.Strategy : strategy;
    }

    // The strategy as it's saved: with the seeds that were bought already.
    private CrossStrategy WholeOf(CrossStrategy strategy)
    {
        var whole = strategy.Copy();
        (whole.Name, whole.Custom, whole.Starts) = (own.Whole.Name, own.Whole.Custom, []);
        foreach (var crop in strategy.Crosses.Keys)
        {
            var (left, bought) = (strategy.Starts.GetValueOrDefault(crop), own.Bought(crop, seeds(crop)));
            var count = left > 0 ? left + bought : Math.Min(bought, StartsOf(crop));
            if (count > 0)
            {
                whole.Starts[crop] = count;
            }
        }

        return whole;
    }

    // How many seeds of a crop it was to buy from the start, with the last ones when it's seeds the player wants.
    private int StartsOf(int crop) => own.Whole.Starts.GetValueOrDefault(crop) + (crop == own.Aim.Target && !own.Aim.Crops ? own.Whole.BuysLast : 0);

    private List<CrossPlanting> PlantingsOf(CrossStrategy strategy, IEnumerable<CrossGrowth> growths)
    {
        CrossSteps steps = new(own.Planted);
        var outlook = OutlookOf(strategy);
        return
        [
            .. from growth in growths
               select new CrossPlanting
               {
                   Step = steps.Next(growth.Patch.Home?.Id, growth.Patch.Number, growth.From),
                   Home = growth.Patch.Home!.Id,
                   Patch = growth.Patch.Number,
                   Crop = growth.Crop,
                   Beside = growth.Beside,
                   Gives = growth.Gives,
                   Soil = outlook.SoilOf(growth),
                   Beds = [.. growth.Beds.Numbers],
                   Alone = [.. growth.Alone.Numbers],
                   Temporary = [.. growth.Temporary.Numbers],
                   Stays = growth.Stays,
                   Crossed = strategy.Crosses.ContainsKey(growth.Crop),
                   From = growth.From,
                   To = growth.To,
                   Likely = Math.Round(growth.Likely, 2),
               },
        ];
    }

    // What stays is harvested when its beds are needed, or with the last crop beside it.
    private List<(CrossPlanting Planting, DateTimeOffset To)> StaysOf(IReadOnlyList<CrossGrowth> growths) =>
    [
        .. from stand in own.Standing
           where stand.Planting.Stays
           let there = growths.Concat(own.Standing.Select(s => s.Growth)).Where(g => (g.Patch.Home?.Id, g.Patch.Number) == (stand.Planting.Home, stand.Planting.Patch)).ToList()
           let needed = growths.FirstOrDefault(g => there.Contains(g) && !(g.Beds & stand.Growth.Beds).None)
           select (stand.Planting, needed?.From ?? there.Where(g => g.Beside == stand.Planting.Crop).Select(g => g.To).Append(stand.Growth.To).Max()),
    ];

    private CrossNews NewsOf(CrossSowing last, IReadOnlyList<CrossPlanting> plantings, long gil)
    {
        var later = CrossSowing.Of(plantings);
        var next = later.FirstOrDefault(s => s.Gives == last.Gives && s.Grows == last.Grows);
        return new()
        {
            At = last.HarvestedAt ?? Now,
            Home = last.Home,
            Gives = last.Gives,
            Crops = last.Grows,
            Got = last.Got,
            UpTo = last.UpTo,
            Likely = last.Likely,
            More = later.Count - CrossSowing.Of(own.Later).Count,
            NextHome = next?.Home,
            NextAt = next?.From,
            Gil = gil,
            LateBefore = own.Late,
        };
    }

    // What something costs, however it's paid for.
    private long Price(uint item) => asking.Offers(item).Costs ?? 0;

    private uint Wanted => Crops.Find(own.Aim.Target) is { } crop ? own.Aim.Crops ? crop.Item : crop.Seed : 0;

    // The seeds and soils that were planted, apart from the seeds it crossed itself.
    private Dictionary<uint, int> Planted => planted ??= Count(own.Planted.SelectMany(p => new[]
    {
        (p.Crossed ? 0 : Crops.Find(p.Crop)!.Seed, p.Beds.Count + p.Temporary.Count),
        (p.Soil, p.Beds.Count - p.Alone.Count),
        (Soils.Potting, p.Alone.Count + p.Temporary.Count),
    }));

    private Dictionary<uint, int>? planted;

    // Those that are in the bags for what it was going to plant.
    private Dictionary<uint, int> Ready => ready ??= Count(own.Takes
        .Where(t => !own.Whole.Crosses.Keys.Any(c => Crops.Find(c)!.Seed == t.Key))
        .Select(t => (t.Key, Math.Min(t.Value, own.Owned.GetValueOrDefault(t.Key)))));

    private Dictionary<uint, int>? ready;

    private static Dictionary<uint, int> Count(IEnumerable<(uint Item, int Count)> items) => items.Where(i => i.Item != 0 && i.Count > 0).GroupBy(i => i.Item).ToDictionary(g => g.Key, g => g.Sum(i => i.Count));

    // What was bought although the plan also grows it: seeds to start with, and the last crops.
    private long Extras => own.Whole.Crosses.Keys.Sum(c => Math.Min(StartsOf(c), own.Bought(c, seeds(c))) * Price(Crops.Find(c)!.Seed))
        + (own.Aim.Crops ? (own.Whole.BuysLast - own.Last) * Price(Wanted) : 0);

    // What has been spent for it so far. What the player had at the start doesn't count.
    private long Spent => spent ??= Sum(new Dictionary<uint, int>()) + Extras;

    private long? spent;

    // What it costs in all when it still takes this. What's in the bags for it and is no longer needed was spent all the same.
    private long Sum(IReadOnlyDictionary<uint, int> takes) =>
        Planted.Keys.Union(Ready.Keys).Union(takes.Keys).Sum(i => Math.Max(0, Planted.GetValueOrDefault(i) + Math.Max(takes.GetValueOrDefault(i), Ready.GetValueOrDefault(i)) - own.Had.GetValueOrDefault(i)) * Price(i));

    // What a plan costs, where it grows and when it's done.
    private CrossAsked ChangeOf(CrossStrategy strategy, CrossDates dates, IReadOnlyList<CrossPlanting> plantings) => Filled(new CrossAsked(), strategy, dates, plantings);

    private T Filled<T>(T change, CrossStrategy strategy, CrossDates dates, IReadOnlyList<CrossPlanting> plantings)
        where T : CrossChange
    {
        // What was planted before counts too: a plan that goes wrong again and again gets dearer each time.
        var needs = OutlookOf(strategy).Needs(dates.Growths, c => asking.Offers(Crops.Find(c)!.Seed), asking.Offers);
        var last = own.Aim.Crops ? Math.Max(0, strategy.BuysLast - (own.Whole.BuysLast - own.Last)) : strategy.BuysLast;
        var extra = strategy.Starts.Where(s => s.Value > 0).Select(s => (Item: Crops.Find(s.Key)!.Seed, Count: s.Value)).Append((Item: Wanted, Count: last)).Where(e => e.Count > 0).ToList();
        change.Gil = Sum(Count(needs.Select(n => (n.Item, n.Need)))) + Extras + extra.Sum(e => e.Count * Price(e.Item));
        change.Dearest = needs.Where(n => n.ToGet > 0).Select(n => n.Offer.Costs ?? 0).Concat(extra.Select(e => Price(e.Item))).DefaultIfEmpty(0).Max();
        change.Homes = [.. own.Planted.Concat(plantings).Select(p => p.Home).Distinct()];
        (change.Early, change.DoneBy) = (dates.Early, dates.Late);
        change.Takes = taken(plantings);
        return change;
    }

    // The same plan with a garden that isn't its own yet, when that makes it a good deal faster.
    private CrossAsked? Faster(CrossStrategy strategy, CrossAsked slower)
    {
        if (elsewhere.Count == 0)
        {
            return null;
        }

        var wider = strategy.Copy();
        wider.Homes = strategy.Homes.Count == 0 ? [] : [.. strategy.Homes, .. elsewhere.Select(p => p.Home!.Id).Distinct()];
        CrossOutlook outlook = new(asking.Aim, wider, [.. asking.Patches, .. elsewhere], asking.Odds);
        if (outlook.Dates(search.StandOf(strategy)) is not { } dates || slower.DoneBy - dates.Late < Matters)
        {
            return null;
        }

        var change = ChangeOf(wider, dates, PlantingsOf(wider, dates.Growths));
        change.Homes = [.. own.Limits!.Homes.Union(change.Homes)];
        (change.Takes, change.Slower) = (slower.Takes, slower);
        return change;
    }

    // Looks at the other ways when a cross does poorly, when a harvest did, and when the plan would go beyond its limits.
    private CrossFork? ForkOf(CrossStrategy strategy, CrossChange change, CrossNews? news, bool beyond = false)
    {
        var doubt = own.Records
            .Where(r => r.Value.Doubtful && strategy.Crosses.ContainsKey(r.Key) && Growths.Any(g => !g.Grows && g.Gives == r.Key))
            .OrderBy(r => r.Value.Tail)
            .Select(r => (int?)r.Key)
            .FirstOrDefault();
        var stops = doubt is { } failing && own.Records[failing].Fails;
        if ((doubt ?? (news is { Poor: true } || beyond ? news is { Crops: false } ? news.Gives : own.Aim.Target : null)) is not { } gives || (!Priced && !stops))
        {
            return null;
        }

        if (!strategy.Crosses.TryGetValue(gives, out var rule))
        {
            return null;
        }

        var record = own.Records.GetValueOrDefault(gives) ?? new(0, 0, 0, 1);
        CrossFork fork = new()
        {
            At = Now,
            Gives = gives,
            One = rule.One,
            Other = rule.Other,
            Soil = rule.Soil,
            Tried = record.Tried,
            Got = record.Got,
            Harvests = record.Harvests,
            Stops = stops,
            Spent = Spent,
        };
        List<(CrossOption Option, double Score)> ways = [];
        if (Priced)
        {
            // Everything that differs in one thing first. That's where another pair for the same seed is found.
            foreach (var other in search.Beside(strategy))
            {
                search.Rate(other);
            }

            foreach (var kind in new[] { CrossOnward.Pair, CrossOnward.Route, CrossOnward.Buy })
            {
                if (search.Best(w => KindOf(w.Strategy) == kind ? Weighed(w) : double.PositiveInfinity) is { } best && KindOf(best.Strategy) == kind && OptionOf(kind, best.Strategy) is { } way)
                {
                    way.Option.Buys = kind == CrossOnward.Buy ? BoughtBy(best.Strategy) : 0;
                    ways.Add(way);
                }
            }

            Bought();
        }

        if (OptionOf(CrossOnward.Same, strategy) is not { } same)
        {
            return null;
        }

        ways.Add(same);
        bool Allowed(CrossOption way) => way.Lacks == 0 && way.Left <= Purse && (own.Limits is not { Gil: < long.MaxValue } limits || limits.Beyond(way).Count == 0);
        var works = ways.Where(w => Allowed(w.Option)).OrderBy(w => w.Score).ToList();
        if (works is [var first, ..])
        {
            // A little better is no reason to change a plan that goes well.
            fork.Best = !stops && Allowed(same.Option) && !(first.Score < same.Score * MuchBetter && first.Score < same.Score - (own.Way == CrossWayKind.Fastest ? 1 : LeastGain)) ? CrossOnward.Same : first.Option.Kind;
        }

        fork.Ways = [.. ways.Select(w => w.Option)];
        return stops || fork.Best is not (null or CrossOnward.Same) ? fork : null;

        // How many of the missing seeds a strategy buys.
        int BoughtBy(CrossStrategy other) => DatesOf(other, 0)?.Growths.Where(g => g.Crop == gives).Sum(g => g.Seeds) - asking.Offers(Crops.Find(gives)!.Seed).Owned is > 0 and var count ? count : 0;

        // What another strategy changes.
        CrossOnward KindOf(CrossStrategy other)
        {
            var target = own.Aim.Target;
            var crosses = other.Crosses.TryGetValue(gives, out var its);
            if (crosses && rule.Crosses(its!.One, its.Other))
            {
                return CrossOnward.Same;
            }

            if (gives == target)
            {
                return crosses ? CrossOnward.Pair : CrossOnward.Buy;
            }

            var alike = other.Crosses.ContainsKey(target) == strategy.Crosses.ContainsKey(target)
                && other.Crosses.All(c => c.Key == gives || !strategy.Crosses.TryGetValue(c.Key, out var known) || known.Crosses(c.Value.One, c.Value.Other))
                && other.Crosses.Values.Any(r => r.One == gives || r.Other == gives);
            return !alike ? CrossOnward.Route : crosses ? CrossOnward.Pair : CrossOnward.Buy;
        }

        // Buying the crops themselves, or saying that nobody sells what's missing.
        void Bought()
        {
            var at = ways.FindIndex(w => w.Option.Kind == CrossOnward.Buy);
            if (gives == own.Aim.Target)
            {
                var all = CrossWays.Buying(asking);
                CrossOption crops = Filled(new CrossOption { Kind = CrossOnward.Buy, Strategy = new() { Name = own.Whole.Name, Custom = own.Whole.Custom, BuysLast = all.Strategy.BuysLast } }, all.Strategy, new([], Now, Now, Now), []);
                (crops.Left, crops.Lacks, crops.Buys) = (crops.Gil - Spent, all.Works ? 0 : Wanted, all.Strategy.BuysLast);
                var score = Plain(crops.Left, 0, 0);
                if (at < 0 || (all.Works && score < ways[at].Score))
                {
                    ways = [.. ways.Where(w => w.Option.Kind != CrossOnward.Buy), (crops, score)];
                }
            }
            else if (at < 0)
            {
                ways.Add((new() { Kind = CrossOnward.Buy, Strategy = own.Whole, Early = change.Early, DoneBy = change.DoneBy, Lacks = Crops.Find(gives)!.Seed }, double.MaxValue));
            }
        }
    }

    // A way on, with its cost and dates from here.
    private (CrossOption Option, double Score)? OptionOf(CrossOnward kind, CrossStrategy strategy)
    {
        if (search.Whole(strategy, CrossWayKind.Own) is not { Dates: { } dates } way)
        {
            return null;
        }

        CrossOption option = Filled(new CrossOption { Kind = kind, Strategy = WholeOf(strategy) }, strategy, dates, PlantingsOf(strategy, dates.Growths));
        option.Left = option.Gil - Spent;
        option.Lacks = way.Needs.FirstOrDefault(n => n.ToGet > 0 && n.Offer.Costs is null)?.Item ?? 0;
        return (option, Plain(option.Left, dates.Days, dates.Visits));
    }
}
