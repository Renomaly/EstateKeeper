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

    // How many of the best are looked at more closely.
    private const int Closer = 4;

    // Another way on has to be a good deal better, so it needn't be found to the last gil.
    private readonly CrossSearch search = new(asking) { Beginnings = 20, Rounds = [(60, 40), (10, 120), (2, CrossOutlook.Tries)] };

    private readonly CrossSpending spending = new(own, asking.Offers, seeds);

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
            Weighed = own.Weighed,
        };
        // A plan from before every cross went into Grade 3 goes on with it, as long as that's within what the player allowed.
        var strategy = own.Strategy;
        if (InBestSoil(strategy) is { } better)
        {
            (strategy, before) = (better, before with { Strategy = search.InBestSoil(own.Whole)! });
        }

        if (own.Aim.Keeps)
        {
            return Keep(before, strategy);
        }

        if (own.Last == 0 && OutlookOf(strategy).Done(asking.Stand))
        {
            return before with { DoneAt = Now, Plantings = [], Asks = null, Fork = null };
        }

        var first = own.Late is null;
        if (harvested is null && (!own.Corrected || own.Halved) && own.Asks is null && !first && own.Fork is not { Stops: true } && DatesOf(strategy, 0) is { } quick)
        {
            // Seeds it would cross itself may be cheap today. Then they're bought, and that cross is left out ("Buy them and
            // drop the stage", specification approved by Renomaly, 2026-12-26). What waits for the rest of a harvest is
            // weighed after it.
            if (Priced && !own.Halved && !own.Whole.Custom)
            {
                var prices = Weighed(strategy);
                var cheap = prices.Any(p => own.Weighed.TryGetValue(p.Key, out var then) && CrossUse.Cheaper(then, p.Value));
                if (cheap && Bought(before, strategy) is { } bought)
                {
                    return bought with { Weighed = prices };
                }

                before = before with { Weighed = cheap || prices.Keys.Any(c => !own.Weighed.ContainsKey(c)) ? prices : own.Weighed };
            }

            // Nothing came out that was still in doubt, so its dates stay as they are. Whatever changed, it may not go beyond
            // what the player allowed. While a patch is only half harvested, nobody knows yet whether it has to: the plan
            // stays as it is until the rest is in.
            var same = PlantingsOf(strategy, quick.Growths);
            Growths = quick.Growths;
            var likely = DatesOf(strategy, Tries);
            var goes = ChangeOf(strategy, quick with { Spend = likely?.Spend ?? quick.Spend }, same);
            before = own.Refed && likely is not null ? before with { Early = likely.Early, Late = likely.Late } : before;
            var limits = LimitsFor(goes);
            if (limits.Beyond(goes).Count == 0)
            {
                return before with { Adopts = AdoptsOf(strategy, quick.Growths), Plantings = same, Stays = StaysOf(quick.Growths), Costs = goes.Gil, Limits = limits };
            }

            if (own.Halved)
            {
                return before;
            }
        }

        // The planner's own strategy may change its beds and amounts. The player's stays as they made it.
        strategy = own.Whole.Custom || (own.Planted.Count == 0 && DatesOf(strategy, 0) is not null) ? strategy : Settled(strategy);
        if (DatesOf(strategy, CrossOutlook.Finely) is not { } dates)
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
            Adopts = AdoptsOf(strategy, dates.Growths),
            Plantings = plantings,
            Stays = StaysOf(dates.Growths),
            Early = dates.Early,
            Late = dates.Late,
            Costs = change.Gil,
            Limits = LimitsFor(change),
            Weighed = Priced ? Weighed(strategy) : own.Weighed,
        };

        // The player has just started it, or changed something about it.
        if (first)
        {
            return found with { Fork = ForkOf(strategy, change, null) };
        }

        // What the player's own crops gave says nothing about the plan.
        found = harvested is null or { UpTo: 0 } ? found : found with { News = NewsOf(harvested, plantings, change.Gil) };
        var beyond = found.Limits!.Beyond(change).Count > 0;
        var fork = ForkOf(strategy, change, harvested is null ? null : found.News, beyond);
        if (!beyond || fork is { Stops: true })
        {
            return found with { Asks = null, Fork = fork };
        }

        return found with { Asks = (change.DoneBy > found.Limits.DoneBy ? Faster(strategy, change) : null) ?? change, Fork = fork };
    }

    // One without an end is known for a week ahead, with one shopping list for that week. Which crosses it makes stays as the
    // player chose. How it makes them is looked at again each week, with the prices, gardens and supplies there are by then.
    private CrossPlanned Keep(CrossPlanned before, CrossStrategy strategy)
    {
        var weekly = own.Late is null || own.Known != own.Until || own.Corrected;
        if (DatesOf(strategy, 0) is null || (weekly && own.Planted.Count > 0 && !own.Whole.Custom))
        {
            strategy = Settled(strategy);
        }

        before = before with { Until = own.Until, News = null, Fork = null, Weighed = [] };
        if (DatesOf(strategy, Tries) is not { Flow: { } flow } dates)
        {
            // There's no bed for it now, or nobody sells what it takes.
            Growths = [];
            return before with { Plantings = [], Early = Now, Late = Now, Asks = null, Weekly = 0 };
        }

        // Plans that come after it get none of its beds, also beyond this week.
        Growths = dates.Growths;
        var (all, week) = (Prices(strategy, dates.Growths), Ahead(own.Until!.Value));
        var limits = own.Limits is { Known: true } known ? known : CrossLimits.Keeping(Math.Max(flow.Monthly, flow.First + strategy.Starts.Sum(s => s.Value * Price(Crops.Find(s.Key)!.Seed))), all, own.Limits?.Homes ?? [.. asking.Patches.Select(p => p.Home!.Id).Distinct()], own.Limits is { Gil: < long.MaxValue and var gil } ? gil : null);
        if (Costs(week) > limits.Gil && own.MonthTo < own.Until)
        {
            // What's planted next month is bought then.
            week = Ahead(own.MonthTo.Value);
        }

        var change = new CrossAsked { Gil = Costs(week), Dearest = Prices(strategy, week), Homes = [.. limits.Homes], Early = dates.Early, DoneBy = dates.Late };
        var found = before with
        {
            Strategy = WholeOf(strategy),
            Adopts = AdoptsOf(strategy, week),
            Plantings = PlantingsOf(strategy, week),
            Stays = StaysOf(dates.Growths),
            Early = dates.Early,
            Late = dates.Late,
            Costs = change.Gil,
            Limits = limits,
            Asks = null,
            Weekly = flow.Weekly,
        };
        if (limits.Beyond(change).Count == 0)
        {
            return found;
        }

        // Whoever agrees isn't asked again next week: it's what the rest of the month is likely to take.
        var left = own.MonthTo - Now is { Ticks: > 0 } rest ? rest.TotalDays / 7 : 0;
        change.Gil = change.Gil > limits.Gil ? Math.Max(change.Gil, Spent + (long)(flow.Gil * left)) : change.Gil;
        return found with { Asks = change };

        List<CrossGrowth> Ahead(DateTimeOffset until) => [.. dates.Growths.Where(g => g.From < until)];

        long Costs(List<CrossGrowth> some) => (long)Math.Round(GilOf(strategy, OutlookOf(strategy).Takes(some)));
    }

    // The same crosses in Grade 3, or null when they stay as they are. A patch that's half planted, or a plan that waits for the
    // player, first goes on as it is.
    private CrossStrategy? InBestSoil(CrossStrategy strategy)
    {
        if (!Priced || own.Whole.Custom || own.Halved || own.Asks is not null || own.Fork is { Stops: true } || search.InBestSoil(strategy) is not { } better)
        {
            return null;
        }

        if (own.Limits is not { Known: true } limits)
        {
            return better;
        }

        if (DatesOf(better, CrossOutlook.Tries) is not { } dates)
        {
            return null;
        }

        var within = own.Aim.Keeps ? dates.Flow is { } flow && flow.Monthly <= limits.Gil && Prices(better, dates.Growths) <= limits.Each
            : limits.Beyond(ChangeOf(better, dates, PlantingsOf(better, dates.Growths))).Count == 0;
        return within ? better : null;
    }

    // The price of the dearest thing that some plantings take and that has to be bought.
    private long Prices(CrossStrategy strategy, IReadOnlyList<CrossGrowth> growths) =>
        OutlookOf(strategy).Needs(growths, c => asking.Offers(Crops.Find(c)!.Seed), asking.Offers).Where(n => n.ToGet > 0).Select(n => n.Offer.Costs ?? 0)
            .Concat(strategy.Starts.Where(s => s.Value > 0).Select(s => Price(Crops.Find(s.Key)!.Seed))).DefaultIfEmpty(0).Max();

    // What it may do by itself. A new plan's limits follow from what it's likely to take.
    private CrossLimits LimitsFor(CrossChange change) => own.Limits is { Known: true } known ? known : CrossLimits.For(change, own.Limits is { Gil: < long.MaxValue and var gil } ? gil : null);

    // How often it's played. Dates that the player compares take more than the rest does.
    private int Tries => own.Refed || own.Late is null ? CrossOutlook.Finely : CrossOutlook.Tries;

    private CrossOutlook OutlookOf(CrossStrategy strategy) => new(asking.Aim, strategy, asking.Patches, asking.Odds);

    private CrossDates? DatesOf(CrossStrategy strategy, int tries) => OutlookOf(strategy).Dates(search.StandOf(strategy), tries, t => own.Aim.Keeps ? Plainly(strategy, t) : GilOf(strategy, t));

    // What one that keeps growing takes in the long run. What's in the bags today says nothing about that.
    private double Plainly(CrossStrategy strategy, CrossTakes takes) =>
        takes.Seeds.Where(s => !strategy.Crosses.ContainsKey(s.Key)).Concat(takes.Lost).Sum(s => s.Value * Price(Crops.Find(s.Key)!.Seed)) + takes.Soils.Sum(s => s.Value * Price(s.Key));

    // What a way is worth to the player, who chose one of them at the start. What they allowed goes first. Among ways that
    // all need their OK, it's the same balance as ever, or a few days too late would be bought off at any price.
    private double Weighed(CrossRated way) => own.Aim.Keeps
        ? CrossWays.Keeping(own.Way, CrossFlow.Batch * Price(Wanted), way) + (own.Limits is { Known: true } most && way.Flow!.Monthly > most.Gil ? 1e12 + way.Flow.Monthly : 0)
        : Plain(way.Spend, way.Days, way.Visits)
        + (own.Limits is { Known: true } limits && (way.Spend > limits.Gil - Spent || Now + TimeSpan.FromDays(way.Days) > limits.DoneBy) ? 1e9 : 0);

    // The cheapest way is that of the plan as a whole, or a day would be worth less the closer it gets to its end.
    private double Plain(double spend, double days, double visits) => own.Way switch
    {
        CrossWayKind.Cheapest => CrossWays.Cheap(Spent + spend, own.Went + days) - CrossWays.Cheap(Spent, own.Went),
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

        List<CrossRated> seen = [];
        for (CrossRated? next = at; next is not null;)
        {
            at = next;
            var others = search.Beside(at.Strategy).Where(Same).Select(search.Rate).OfType<CrossRated>().OrderBy(Weighed).Take(Closer).ToList();
            seen.AddRange(others);
            next = others is [var best, ..] && Weighed(best) < Weighed(at) - 1e-6 ? best : null;
        }

        // What's best on average can still be poor with bad luck, so the best few are played with luck.
        const int Tries = 120;
        return seen.Where(s => s.Strategy.Key != strategy.Key).OrderBy(Weighed).DistinctBy(s => s.Strategy.Key).Take(Closer).Select(s => search.Tried(s.Strategy, Tries)).OfType<CrossRated>().MinBy(Weighed) is { } then
            && search.Tried(strategy, Tries) is { } was && Weighed(then) < Weighed(was) * Better ? then.Strategy : strategy;
    }

    // What the seeds cost that it crosses itself on the way to what's wanted.
    private Dictionary<int, long> Weighed(CrossStrategy strategy) =>
        strategy.Crosses.Keys.Where(c => c != own.Aim.Target || own.Aim.Crops).Select(c => (Crop: c, asking.Offers(Crops.Find(c)!.Seed).Costs)).Where(c => c.Costs is not null).ToDictionary(c => c.Crop, c => c.Costs!.Value);

    // The plan with seeds bought that it was going to cross, when that's better at today's prices and within what the player allowed.
    private CrossPlanned? Bought(CrossPlanned before, CrossStrategy strategy)
    {
        var other = Settled(strategy);
        var more = other.Crosses.Keys.Select(c => (Crop: c, Count: other.Starts.GetValueOrDefault(c) - strategy.Starts.GetValueOrDefault(c))).MaxBy(c => c.Count);
        if (more.Count <= 0 || DatesOf(other, CrossOutlook.Tries) is not { } dates)
        {
            return null;
        }

        var plantings = PlantingsOf(other, dates.Growths);
        var change = ChangeOf(other, dates, plantings);
        var limits = LimitsFor(change);
        if (limits.Beyond(change).Count > 0)
        {
            return null;
        }

        Growths = dates.Growths;
        return before with
        {
            Strategy = WholeOf(other),
            Adopts = AdoptsOf(other, dates.Growths),
            Plantings = plantings,
            Stays = StaysOf(dates.Growths),
            Early = dates.Early,
            Late = dates.Late,
            Costs = change.Gil,
            Limits = limits,
            News = new()
            {
                At = Now,
                Gives = more.Crop,
                Buys = more.Count,
                Each = Price(Crops.Find(more.Crop)!.Seed),
                More = CrossSowing.Of(plantings).Count - CrossSowing.Of(own.Later).Count,
                Gil = change.Gil,
                LateBefore = own.Late,
            },
        };
    }

    // The strategy as it's saved: with the seeds that were bought already.
    private CrossStrategy WholeOf(CrossStrategy strategy)
    {
        var whole = strategy.Copy();
        (whole.Name, whole.Custom, whole.Starts) = (own.Whole.Name, own.Whole.Custom, []);
        foreach (var crop in strategy.Crosses.Keys)
        {
            var (left, bought) = (strategy.Starts.GetValueOrDefault(crop), own.Bought(crop, seeds(crop)));
            var count = left > 0 ? left + bought : Math.Min(bought, spending.StartsOf(crop));
            if (count > 0)
            {
                whole.Starts[crop] = count;
            }
        }

        return whole;
    }

    private List<CrossPlanting> PlantingsOf(CrossStrategy strategy, IEnumerable<CrossGrowth> growths)
    {
        CrossSteps steps = new(own.Planted);
        var outlook = OutlookOf(strategy);
        return
        [
            .. from growth in growths
               let at = steps.Next(growth)
               select new CrossPlanting
               {
                   Step = at.Step,
                   Half = at.Half,
                   Pace = growth.Pace,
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
                   Meals = growth.Meals,
               },
        ];
    }

    // The player's own crops in the ground that it plants something beside, before they're harvested.
    private List<CrossPlanting> AdoptsOf(CrossStrategy strategy, IReadOnlyList<CrossGrowth> growths)
    {
        var (outlook, step) = (OutlookOf(strategy), Math.Max(1, own.Planted.Select(p => p.Step).DefaultIfEmpty(1).Max()));
        return
        [
            .. from patch in outlook.Patches
               let first = growths.FirstOrDefault(g => g.Patch == patch)
               where first is not null && !own.Standing.Any(s => (s.Growth.Patch.Home?.Id, s.Growth.Patch.Number) == (patch.Home?.Id, patch.Number))
               let there = outlook.Partners(patch, Now)
               where there.Count > 0 && there.All(t => (t.Beds & first.Beds).None) && (first.From <= Now || there.Any(t => t.To > first.From))
               from growth in there
               select new CrossPlanting
               {
                   // Before the first planting of its step, so it's none of the plan's own halves.
                   Step = step,
                   Half = -1,
                   Adopted = true,
                   Pace = growth.Pace,
                   Home = patch.Home!.Id,
                   Patch = patch.Number,
                   Crop = growth.Crop,
                   Beside = growth.Beside,
                   Gives = growth.Gives,
                   Soil = patch.Standing.First(s => s.Crop == growth.Crop).Soil,
                   Beds = [.. growth.Beds.Numbers],
                   Alone = [.. growth.Beds.Numbers],
                   Stays = growth.Stays,
                   From = growth.From,
                   To = growth.To,
                   PlantedAt = growth.From,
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

    private long Price(uint item) => spending.Price(item);

    private uint Wanted => spending.Wanted;

    private long Spent => spending.Spent;

    // What a plan costs in all when it uses this up from now on. What was planted before counts too: a plan that goes wrong
    // again and again gets dearer each time.
    private double GilOf(CrossStrategy strategy, CrossTakes takes)
    {
        var last = own.Aim.Crops ? Math.Max(0, strategy.BuysLast - (own.Whole.BuysLast - own.Last)) : strategy.BuysLast;
        return spending.With(Items(strategy, takes)) + strategy.Starts.Concat(takes.Lost).Sum(s => s.Value * Price(Crops.Find(s.Key)!.Seed)) + (last * Price(Wanted));
    }

    // The seeds, soils and Fish Meals a plan still takes, without the seeds it crosses itself.
    private IEnumerable<(uint Item, int Count)> Items(CrossStrategy strategy, CrossTakes takes)
    {
        foreach (var (crop, count) in takes.Seeds)
        {
            if (!strategy.Crosses.ContainsKey(crop))
            {
                yield return (Crops.Find(crop)!.Seed, count);
            }
        }

        foreach (var (soil, count) in takes.Soils)
        {
            yield return (soil, count);
        }

        foreach (var item in own.BareItems)
        {
            yield return (item, 1);
        }

        yield return (TendPlan.Fertilizer, own.Meals);
    }

    // What a plan costs, where it grows and when it's done.
    private CrossAsked ChangeOf(CrossStrategy strategy, CrossDates dates, IReadOnlyList<CrossPlanting> plantings) => Filled(new CrossAsked(), strategy, dates, plantings);

    private T Filled<T>(T change, CrossStrategy strategy, CrossDates dates, IReadOnlyList<CrossPlanting> plantings)
        where T : CrossChange
    {
        var needs = OutlookOf(strategy).Needs(dates.Growths, c => asking.Offers(Crops.Find(c)!.Seed), asking.Offers);
        var last = own.Aim.Crops ? Math.Max(0, strategy.BuysLast - (own.Whole.BuysLast - own.Last)) : strategy.BuysLast;
        var extra = strategy.Starts.Where(s => s.Value > 0).Select(s => Crops.Find(s.Key)!.Seed).Concat(last > 0 ? [Wanted] : []);
        change.Gil = (long)Math.Round(dates.Spend);
        change.Dearest = needs.Where(n => n.ToGet > 0).Select(n => n.Offer.Costs ?? 0).Concat(extra.Select(Price)).DefaultIfEmpty(0).Max();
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
        if (outlook.Dates(search.StandOf(strategy), CrossOutlook.Tries, t => GilOf(wider, t)) is not { } dates || slower.DoneBy - dates.Late < Matters)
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
                if (search.Best(Weighed, s => KindOf(s) == kind) is { } best && KindOf(best.Strategy) == kind && OptionOf(kind, best.Strategy) is { } way)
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
        bool Allowed(CrossOption way) => way.Lacks == 0 && way.Left <= Purse && (own.Limits is not { Known: true } limits || limits.Beyond(way).Count == 0);
        var works = ways.Where(w => Allowed(w.Option)).OrderBy(w => w.Score).ToList();
        if (works is [var first, ..])
        {
            // A little better is no reason to change a plan that goes well.
            fork.Best = !stops && Allowed(same.Option) && !(first.Score < same.Score * MuchBetter && first.Score < same.Score - (own.Way == CrossWayKind.Fastest ? 1 : LeastGain)) ? CrossOnward.Same : first.Option.Kind;
        }

        fork.Ways = [.. ways.Select(w => w.Option)];
        return stops || fork.Best is not (null or CrossOnward.Same) ? fork : null;

        // How many of the missing seeds a strategy buys. Where those in the bags would do on average, luck can still need a few more.
        int BoughtBy(CrossStrategy other)
        {
            var had = asking.Offers(Crops.Find(gives)!.Seed).Owned;
            var last = gives == own.Aim.Target && !own.Aim.Crops ? other.BuysLast : 0;
            return DatesOf(other, 0)?.Growths.Where(g => g.Crop == gives).Sum(g => g.Seeds) - had + last is > 0 and var count ? count
                : (int)Math.Round(OutlookOf(other).Dates(search.StandOf(other), CrossOutlook.Tries, t => Math.Max(0, t.Seeds.GetValueOrDefault(gives) - had))?.Spend ?? 0);
        }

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
                CrossOption crops = Filled(new CrossOption { Kind = CrossOnward.Buy, Strategy = new() { Name = own.Whole.Name, Custom = own.Whole.Custom, BuysLast = all.Strategy.BuysLast } }, all.Strategy, new([], Now, Now, Now) { Spend = GilOf(all.Strategy, new(new Dictionary<int, int>(), new Dictionary<uint, int>())) }, []);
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
        if (search.Whole(strategy, CrossWayKind.Own, t => GilOf(strategy, t)) is not { Dates: { } dates } way)
        {
            return null;
        }

        CrossOption option = Filled(new CrossOption { Kind = kind, Strategy = WholeOf(strategy) }, strategy, dates, PlantingsOf(strategy, dates.Growths));
        option.Left = option.Gil - Spent;
        option.Lacks = way.Needs.FirstOrDefault(n => n.Missing)?.Item ?? 0;
        return (option, Plain(option.Left, dates.Days, dates.Visits));
    }
}
