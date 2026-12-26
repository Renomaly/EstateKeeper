using System.Globalization;
using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>What the last harvest of a plan gave, and what that changed. Saved.</summary>
public sealed class CrossNews
{
    /// <summary>Gets or sets when it was harvested.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets or sets the home.</summary>
    public Guid Home { get; set; }

    /// <summary>Gets or sets the crop the plan wanted from it.</summary>
    public int Gives { get; set; }

    /// <summary>Gets or sets a value indicating whether the wanted crop itself was harvested, and not seeds.</summary>
    public bool Crops { get; set; }

    /// <summary>Gets or sets how many of it came out, or null when nobody saw that.</summary>
    public int? Got { get; set; }

    /// <summary>Gets or sets how many it could give at most.</summary>
    public int UpTo { get; set; }

    /// <summary>Gets or sets how many it was likely to give.</summary>
    public double Likely { get; set; }

    /// <summary>Gets or sets how many more patches are planted than before, or fewer.</summary>
    public int More { get; set; }

    /// <summary>Gets or sets the home that grows the next patch of the same crop, or null when none is needed.</summary>
    public Guid? NextHome { get; set; }

    /// <summary>Gets or sets when that is.</summary>
    public DateTimeOffset? NextAt { get; set; }

    /// <summary>Gets or sets what the plan costs in all now.</summary>
    public long Gil { get; set; }

    /// <summary>Gets or sets when it was likely to be done at the latest before the harvest.</summary>
    public DateTimeOffset? LateBefore { get; set; }

    /// <summary>Gets or sets a value indicating whether the player has closed it.</summary>
    public bool Seen { get; set; }
}

/// <summary>Counts the steps of a plan: patches planted one beside the other share a step, and a patch that's planted again begins the next one.</summary>
public sealed class CrossSteps
{
    private readonly HashSet<(Guid?, int)> planted = [];

    /// <summary>Initializes a new instance of the <see cref="CrossSteps"/> class.</summary>
    /// <param name="before">What the plan has planted already.</param>
    public CrossSteps(IEnumerable<CrossPlanting>? before = null)
    {
        foreach (var planting in before ?? [])
        {
            if (planting.Step > Step)
            {
                planted.Clear();
                Step = planting.Step;
            }

            planted.Add((planting.Home, planting.Patch));
        }
    }

    /// <summary>Gets the step it's at, or 0 before the first patch.</summary>
    public int Step { get; private set; }

    /// <summary>Gets the step of the next patch.</summary>
    /// <param name="home">Its home.</param>
    /// <param name="patch">Its number there.</param>
    public int Next(Guid? home, int patch)
    {
        if (Step == 0 || !planted.Add((home, patch)))
        {
            planted.Clear();
            planted.Add((home, patch));
            Step++;
        }

        return Step;
    }
}

/// <summary>
/// How the plans in use go on from here. A cross doesn't always take, so what comes next is worked out again after every
/// harvest, from the seeds that really came out ("even when harvests don't go according to plan", Renomaly, 2026-12-26).
/// All it needs is read when it's made, so the dates can be worked out beside the game.
/// </summary>
public sealed class CrossCourse
{
    // Another garden is only worth a question when the plan is done this much sooner with it.
    private static readonly TimeSpan Matters = TimeSpan.FromDays(3);

    private readonly List<(CrossUse Use, CrossProgress Progress, CrossTurn? Turn)> plans = [];
    private readonly Dictionary<int, int> seeds = [];
    private readonly IReadOnlyCollection<Estate> homes;
    private readonly Func<uint, int> held;
    private readonly HarvestLog? log;
    private readonly DateTimeOffset now;

    /// <summary>Initializes a new instance of the <see cref="CrossCourse"/> class.</summary>
    /// <param name="uses">The plans, the one that goes first in front.</param>
    /// <param name="homes">The player's homes, and those shared with them.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    /// <param name="log">What the player's harvests gave, or null.</param>
    /// <param name="now">The time now.</param>
    public CrossCourse(IReadOnlyCollection<CrossUse> uses, IReadOnlyCollection<Estate> homes, Func<uint, int> held, HarvestLog? log, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(homes);
        ArgumentNullException.ThrowIfNull(held);
        (this.homes, this.held, this.log, this.now) = (homes, held, log, now);
        foreach (var use in uses)
        {
            CrossProgress progress = new(use, homes, now);
            plans.Add((use, progress, use.DoneAt is null ? TurnOf(use, progress, homes, log, now) : null));
            foreach (var crop in use.Route.Keys)
            {
                seeds.TryAdd(crop, held(Crops.Find(crop)!.Seed));
            }
        }

        // Beds that were left bare for want of a soil still get their seeds.
        foreach (var crop in plans.SelectMany(p => p.Progress.Growing.SelectMany(g => p.Progress.Bare(g).Select(b => g.CropOf(b.Number)!.Id))).Where(seeds.ContainsKey))
        {
            seeds[crop] = Math.Max(0, seeds[crop] - 1);
        }
    }

    /// <summary>Gets the turns of the plans that aren't done, in their order, for one more plan that comes after or before them.</summary>
    public IReadOnlyList<CrossTurn> Turns => [.. plans.Select(p => p.Turn).OfType<CrossTurn>()];

    /// <summary>
    /// Gets everything the plans were worked out from, so that it's done again only when something of it has changed: the
    /// seeds, what grows, which patches are free and what the player chose.
    /// </summary>
    public string Basis => string.Join(";", plans.Where(p => p.Turn is not null).Select(p =>
    {
        // Seeds in the ground count as seeds, so planting them alone changes nothing.
        var ground = p.Progress.Growing.SelectMany(g => p.Progress.Standing(g)).ToLookup(b => b.Crop);
        return string.Join("|", new[]
        {
            string.Create(CultureInfo.InvariantCulture, $"{p.Use.Target}x{p.Use.Wanted}{(p.Use.Crops ? "c" : "s")}{p.Use.Grown}{(p.Use.Paused ? p.Use.KeepsBeds ? "k" : "p" : string.Empty)}"),
            string.Join(",", p.Use.Route.Keys.Order().Select(c => $"{c}:{seeds[c] + ground[c].Count()}")),
            string.Join(",", p.Progress.Growing.Select(g => $"{g.Home:N}{g.Patch}:{p.Progress.Standing(g).Count + p.Progress.Bare(g).Count}")),
            string.Join(",", p.Turn!.Plan.Patches.Select(f => $"{f.Home?.Id:N}{f.Number}:{f.FreeAt?.ToUnixTimeSeconds() / 3600}")),
        });
    }));

    /// <summary>Works out how each plan is likely to go, with null for one that's done, paused or can't get there.</summary>
    /// <param name="luck">For which plans to try out how far luck moves the end, or null for all of them. That takes a while.</param>
    public IReadOnlyList<CrossDates?> Dates(Func<CrossUse, bool>? luck = null)
    {
        var going = plans.Where(p => p.Turn is not null).ToList();
        var dates = CrossQueue.Dates([.. going.Select(p => p.Turn! with { Luck = luck?.Invoke(p.Use) != false })], now, SeedsOf);
        return [.. plans.Select(p => going.FindIndex(g => g.Use == p.Use) is >= 0 and var n ? dates[n] : null)];
    }

    /// <summary>Works out how one more plan would go.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="first">Whether it goes before all others, and not after them.</param>
    /// <param name="luck">Whether to try out how far luck moves the ends.</param>
    /// <returns>Its dates, and those of the others in their order.</returns>
    public (CrossDates? Dates, IReadOnlyList<CrossDates?> Others) With(CrossOutlook plan, bool first = false, bool luck = true)
    {
        CrossTurn turn = new(plan, []) { Luck = luck };
        var others = Turns.Select(t => t with { Luck = luck && first }).ToList();
        var dates = CrossQueue.Dates(first ? [turn, .. others] : [.. others, turn], now, SeedsOf);
        return first ? (dates[0], [.. dates.Skip(1)]) : (dates[^1], [.. dates.SkipLast(1)]);
    }

    /// <summary>Gets how many seeds of a crop there are for the plans.</summary>
    /// <param name="crop">The crop.</param>
    public int SeedsOf(int crop) => seeds.GetValueOrDefault(crop);

    /// <summary>Has the seeds of more crops counted, for a plan that isn't in use yet.</summary>
    /// <param name="crops">The crops.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    public CrossCourse Knowing(IEnumerable<int> crops, Func<uint, int> held)
    {
        ArgumentNullException.ThrowIfNull(crops);
        ArgumentNullException.ThrowIfNull(held);
        foreach (var crop in crops)
        {
            seeds.TryAdd(crop, held(Crops.Find(crop)!.Seed));
        }

        return this;
    }

    /// <summary>
    /// Writes down what each plan plants next. A plan whose patch was just harvested also says what came out and what that
    /// changes, and waits for the player when it's more than they allowed.
    /// </summary>
    /// <param name="harvested">What was harvested for which plan since the last time.</param>
    /// <param name="offers">What seeds and soils cost, and how many are kept for the plan.</param>
    public void Renew(IReadOnlyCollection<(CrossUse Use, CrossPlanting Planting)> harvested, Func<uint, SeedOffer> offers)
    {
        ArgumentNullException.ThrowIfNull(harvested);
        ArgumentNullException.ThrowIfNull(offers);
        var dates = Dates(use => harvested.Any(h => h.Use == use) || use.Late is null || use.Asks is not null);
        var kept = Kept();
        for (var n = 0; n < plans.Count; n++)
        {
            var (use, progress, turn) = plans[n];
            if (turn is null || turn.Rests is not null)
            {
                continue;
            }

            if (turn.Plan.Done(new(now, SeedsOf, turn.Growing, turn.Grown)))
            {
                (use.DoneAt, use.Asks) = (now, null);
                use.Plantings.RemoveAll(p => p.PlantedAt is null);
                continue;
            }

            var before = progress.Later;
            use.Plantings.RemoveAll(p => p.PlantedAt is null);
            CrossSteps steps = new(use.Plantings);
            use.Plantings.AddRange((dates[n]?.Growths ?? []).Select(g => new CrossPlanting
            {
                Step = steps.Next(g.Patch.Home?.Id, g.Patch.Number),
                Home = g.Patch.Home!.Id,
                Patch = g.Patch.Number,
                One = g.Pair?.One ?? g.Gives,
                Other = g.Pair?.Other ?? g.Gives,
                Gives = g.Gives,
                Beds = g.Beds == g.Patch.Beds ? 0 : g.Beds,
                From = g.From,
                To = g.To,
                Likely = Math.Round(g.Likely, 2),
            }));

            var late = use.Late;
            if (dates[n] is not { } found)
            {
                continue;
            }

            // The player has just started it, or changed something about it.
            if (late is null)
            {
                (use.Early, use.Late) = (found.Early, found.Late);
                continue;
            }

            // Whatever changed, it may not go beyond what they allowed. While a patch is only half harvested, nobody knows
            // yet whether it has to: the plan stays as it is until the rest is in.
            var last = harvested.LastOrDefault(h => h.Use == use).Planting;
            var change = Change(use, found, offers);
            change.Takes = Taken(use, kept, Kept());
            if (last is null && use.Asks is null)
            {
                if (use.Limits is not { } limits || limits.Beyond(change).Count == 0)
                {
                    continue;
                }

                if (progress.Growing.Any(progress.Halved))
                {
                    use.Plantings.RemoveAll(p => p.PlantedAt is null);
                    use.Plantings.AddRange(before);
                    continue;
                }
            }

            (use.Early, use.Late) = (found.Early, found.Late);
            use.News = last is null ? use.News : News(progress, last, before, late, change.Gil);
            CrossLimits.Try(use, change);
            if (use.Asks is not null && found.Late > use.Limits!.DoneBy)
            {
                use.Asks = Faster(use, change, offers) ?? change;
            }
        }
    }

    /// <summary>Gets what a plan costs, where it grows and when it's done.</summary>
    /// <param name="use">The plan, with what it plants next.</param>
    /// <param name="dates">How it's likely to go.</param>
    /// <param name="offers">What seeds and soils cost, and how many are kept for the plan.</param>
    public CrossAsked Change(CrossUse use, CrossDates dates, Func<uint, SeedOffer> offers)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(dates);
        ArgumentNullException.ThrowIfNull(offers);
        var (_, progress, turn) = plans.Find(p => p.Use == use);
        var outlook = turn!.Plan;

        // What was planted before counts too: a plan that goes wrong again and again gets dearer each time.
        var planted = use.Plantings.Where(p => p.PlantedAt is not null).Select(p => GrowthOf(p, progress, outlook, whole: true)).OfType<CrossGrowth>();
        SeedOffer Of(int crop) => offers(Crops.Find(crop)!.Seed);
        var all = outlook.Needs([.. planted, .. dates.Growths], Of, offers, Soils.Best);
        var next = outlook.Needs(dates.Growths, Of, offers, Soils.Best);
        return new()
        {
            Gil = all.Sum(n => Math.Max(0, n.Need - use.Had.GetValueOrDefault(n.Item)) * (n.Offer.Costs ?? 0)),
            Dearest = next.Where(n => n.ToGet > 0).Select(n => n.Offer.Costs ?? 0).DefaultIfEmpty(0).Max(),
            Homes = [.. use.Plantings.Select(p => p.Home).Distinct()],
            Early = dates.Early,
            DoneBy = dates.Late,
        };
    }

    // The same plan with a garden that isn't its own yet, when that makes it a good deal faster.
    private CrossAsked? Faster(CrossUse use, CrossAsked slower, Func<uint, SeedOffer> offers)
    {
        var own = use.Limits!.Homes;
        var more = homes.Where(h => !own.Contains(h.Id) && TendRules.Plants(h)).Select(h => h.Id).ToList();
        if (more.Count == 0)
        {
            return null;
        }

        try
        {
            use.Limits.Homes = [.. own, .. more];
            CrossCourse wider = new([.. plans.Select(p => p.Use)], homes, held, log, now);
            if (wider.Dates(u => u == use)[plans.FindIndex(p => p.Use == use)] is not { } dates || slower.DoneBy - dates.Late < Matters)
            {
                return null;
            }

            var change = wider.Change(use, dates, offers);
            change.Homes = [.. own.Union(dates.Growths.Select(g => g.Patch.Home!.Id))];
            (change.Takes, change.Slower) = (slower.Takes, slower);
            return change;
        }
        finally
        {
            use.Limits.Homes = own;
        }
    }

    private IReadOnlyList<CrossKept> Kept() => new CrossShares([.. plans.Select(p => p.Use)], homes, held, now).Kept;

    // What the plans after this one lose, because it needs more than before and goes first.
    private List<CrossTake> Taken(CrossUse use, IReadOnlyList<CrossKept> before, IReadOnlyList<CrossKept> after)
    {
        List<CrossTake> taken = [];
        for (var n = plans.FindIndex(p => p.Use == use) + 1; n < plans.Count; n++)
        {
            taken.AddRange(
                from was in before
                let left = after.FirstOrDefault(k => k.Item == was.Item)?.Plans[n].Kept ?? 0
                where left < was.Plans[n].Kept
                select new CrossTake { Item = was.Item, Count = was.Plans[n].Kept - left, From = plans[n].Use.Target });
        }

        return taken;
    }

    private static CrossNews News(CrossProgress progress, CrossPlanting last, IReadOnlyList<CrossPlanting> before, DateTimeOffset? late, long gil)
    {
        var next = progress.Later.FirstOrDefault(p => p.Gives == last.Gives && p.Grows == last.Grows);
        var upTo = progress.PlanterOf(last) is { } planter ? last.UpTo(planter.Kind) : 0;
        return new()
        {
            At = last.HarvestedAt!.Value,
            Home = last.Home,
            Gives = last.Gives,
            Crops = last.Grows,
            Got = last.Got,
            UpTo = upTo,
            Likely = last.Likely,
            More = progress.Later.Count - before.Count,
            NextHome = next?.Home,
            NextAt = next?.From,
            Gil = gil,
            LateBefore = late,
        };
    }

    private static CrossTurn TurnOf(CrossUse use, CrossProgress progress, IReadOnlyCollection<Estate> homes, HarvestLog? log, DateTimeOffset now)
    {
        // The odds are read now: a harvest may change them while the dates are worked out.
        var odds = (log ?? new()).Chance(Soils.Best);
        var known = use.Route.Values.SelectMany(p => p.Gives.Select(g => (Pair: p, Gives: g))).ToDictionary(c => (Key(c.Pair), c.Gives), c => odds(c.Pair, c.Gives));
        CrossOutlook outlook = new(
            use.Aim,
            new Dictionary<int, CrossPair>(use.Route),
            CrossPatch.Of(homes.Where(h => use.Limits is null || use.Limits.Homes.Contains(h.Id)), now),
            (pair, gives) => known.GetValueOrDefault((Key(pair), gives)));
        var growing = progress.Growing.Select(p => GrowthOf(p, progress, outlook, whole: false)).OfType<CrossGrowth>().Select(g => g with { To = g.To > now ? g.To : now }).ToList();
        CrossRest? rests = null;
        if (use.Paused)
        {
            var later = progress.Later.Select(p => GrowthOf(p, progress, outlook, whole: true)).OfType<CrossGrowth>().ToList();
            rests = new(outlook.Uses(later), use.KeepsBeds ? [.. later.Select(g => g.Patch).DistinctBy(p => (p.Home?.Id, p.Number))] : []);
        }

        return new(outlook, growing, use.Grown) { Rests = rests };

        static (int, int) Key(CrossPair pair) => (Math.Min(pair.One, pair.Other), Math.Max(pair.One, pair.Other));
    }

    // What grows in a patch, as the outlook knows it: all of its beds, or only those that still stand.
    private static CrossGrowth? GrowthOf(CrossPlanting planting, CrossProgress progress, CrossOutlook outlook, bool whole)
    {
        if (progress.PlanterOf(planting) is not { } planter || Crops.Find(planting.One) is not { } one || Crops.Find(planting.Other) is not { } other)
        {
            return null;
        }

        var from = planting.PlantedAt ?? planting.From;
        List<Bed> left = whole ? [] : [.. progress.Standing(planting), .. progress.Bare(planting)];
        var beds = whole ? planting.BedsOf(planter.Kind) : left.Count;
        var to = progress.ReadyAt(planting) ?? (from + (one.Grows > other.Grows ? one.Grows : other.Grows));
        CrossPatch patch = new(progress.HomeOf(planting), planter.Kind, planter.Number);
        CrossGrowth growth = new(patch, planting.Grows ? null : outlook.PairOf(planting), planting.Gives, beds, from, to + CrossOutlook.Waits, 0) { First = whole || left.Exists(b => b.Number == 1) };
        return growth with { Likely = growth.Pair is { } pair ? growth.UpTo * outlook.Chance(pair, planting.Gives) : beds };
    }
}
