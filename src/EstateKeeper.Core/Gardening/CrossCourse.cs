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

    /// <summary>Gets or sets how many of its seeds are bought instead of crossed, because they got cheap. Then nothing was harvested.</summary>
    public int Buys { get; set; }

    /// <summary>Gets or sets what one of them costs.</summary>
    public long Each { get; set; }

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

    /// <summary>Gets a value indicating whether it gave fewer than was to be expected.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Poor => Got is { } got && got < Math.Floor(Likely);
}

/// <summary>What a plan gains by something the player could change.</summary>
/// <param name="Days">How many days sooner it's likely to be done.</param>
/// <param name="Weekly">How many more a week it's likely to give, when it keeps growing.</param>
public sealed record CrossGain(double Days, double Weekly);

/// <summary>
/// Counts the steps of a plan: patches planted one beside the other share a step, and beds that are planted again begin the
/// next one. The two halves of a patch belong to the same step.
/// </summary>
public sealed class CrossSteps
{
    // What was planted in each patch in this step: its beds, and how many goes it took.
    private readonly Dictionary<(Guid?, int), (BedSet Beds, int Goes)> planted = [];
    private (Guid?, int, int)? last;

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

            var (beds, goes) = planted.GetValueOrDefault((planting.Home, planting.Patch));
            planted[(planting.Home, planting.Patch)] = (beds | BedSet.Of(planting.Beds), Math.Max(goes, planting.Half + 1));
        }
    }

    /// <summary>Gets the step it's at, or 0 before the first patch.</summary>
    public int Step { get; private set; }

    /// <summary>Gets the step of the next planting, and which one it is in its patch in that step, from 0. The two crops of a cross that are planted together share both.</summary>
    /// <param name="growth">The planting.</param>
    public (int Step, int Half) Next(CrossGrowth growth)
    {
        ArgumentNullException.ThrowIfNull(growth);
        var place = (growth.Patch.Home?.Id, growth.Patch.Number);
        var (beds, goes) = planted.GetValueOrDefault(place);
        if (last == (place.Id, place.Number, growth.Go))
        {
            planted[place] = (beds | growth.Beds, goes);
            return (Step, goes - 1);
        }

        last = (place.Id, place.Number, growth.Go);
        if (Step == 0 || !(beds & growth.Beds).None)
        {
            planted.Clear();
            (beds, goes) = (default, 0);
            Step++;
        }

        planted[place] = (beds | growth.Beds, goes + 1);
        return (Step, goes);
    }
}

/// <summary>What a plan does next, as it was worked out from its last harvest. It's written into the plan on the game's own time (<see cref="Apply"/>).</summary>
/// <param name="Use">The plan.</param>
public sealed record CrossPlanned(CrossUse Use)
{
    /// <summary>Gets when it's done, or null while it isn't.</summary>
    public DateTimeOffset? DoneAt { get; init; }

    /// <summary>Gets how it goes on.</summary>
    public required CrossStrategy Strategy { get; init; }

    /// <summary>Gets what it plants next.</summary>
    public IReadOnlyList<CrossPlanting> Plantings { get; init; } = [];

    /// <summary>Gets the player's own crops that it plants beside from now on.</summary>
    public IReadOnlyList<CrossPlanting> Adopts { get; init; } = [];

    /// <summary>Gets until when the crops stay that are left standing for others.</summary>
    public IReadOnlyList<(CrossPlanting Planting, DateTimeOffset To)> Stays { get; init; } = [];

    /// <summary>Gets what the seeds of its own crosses cost when it was last weighed whether to buy them (<see cref="CrossUse.Weighed"/>).</summary>
    public Dictionary<int, long> Weighed { get; init; } = [];

    /// <summary>Gets when it's done at the earliest.</summary>
    public DateTimeOffset? Early { get; init; }

    /// <summary>Gets when it's done at the latest.</summary>
    public DateTimeOffset? Late { get; init; }

    /// <summary>Gets what it's likely to cost in all.</summary>
    public long? Costs { get; init; }

    /// <summary>Gets what the last harvest changed.</summary>
    public CrossNews? News { get; init; }

    /// <summary>Gets what it may do by itself.</summary>
    public CrossLimits? Limits { get; init; }

    /// <summary>Gets a change that waits for the player's OK, or null.</summary>
    public CrossAsked? Asks { get; init; }

    /// <summary>Gets the ways on that the player can choose from, or null.</summary>
    public CrossFork? Fork { get; init; }

    /// <summary>Gets a value indicating whether the player has as many now as a plan that keeps growing is to have.</summary>
    public bool Full { get; init; }

    /// <summary>Gets until when it's known what a plan that keeps growing plants.</summary>
    public DateTimeOffset? Until { get; init; }

    /// <summary>Gets how many a week it's likely to give.</summary>
    public double Weekly { get; init; }

    /// <summary>Writes it into the plan.</summary>
    public void Apply()
    {
        Use.Plantings.RemoveAll(p => p.PlantedAt is null);
        Use.Plantings.AddRange(Adopts);
        Use.Plantings.AddRange(Plantings);
        foreach (var (planting, to) in Stays)
        {
            planting.To = to;
        }

        (Use.Strategy, Use.DoneAt, Use.Early, Use.Late, Use.Costs, Use.News, Use.Limits, Use.Asks, Use.Fork) = (Strategy, DoneAt, Early, Late, Costs, News, Limits, Asks, Fork);
        (Use.Weighed, Use.Corrected, Use.Refed) = (Weighed, false, false);
        (Use.Full, Use.Until, Use.Weekly) = (Full, Until, Weekly);
    }
}

/// <summary>
/// How the plans in use go on from here. A cross doesn't always take, so what comes next is worked out again after every
/// harvest, from the seeds that really came out ("even when harvests don't go according to plan", Renomaly, 2026-12-26).
/// Everything it needs is read when it's made. So it can be worked out beside the game, and the game never waits for it.
/// </summary>
public sealed class CrossCourse
{
    // Another garden is only worth a question when the plan is done this much sooner with it.
    private static readonly TimeSpan Matters = TimeSpan.FromDays(3);

    private readonly List<Case> cases = [];
    private readonly Dictionary<int, int> seeds = [];
    private readonly Func<uint, int> held;
    private readonly CrossOdds odds;
    private readonly DateTimeOffset now;

    /// <summary>Initializes a new instance of the <see cref="CrossCourse"/> class.</summary>
    /// <param name="uses">The plans, the one that goes first in front.</param>
    /// <param name="homes">The player's homes, and those shared with them.</param>
    /// <param name="held">How many of an item are in the player's bags.</param>
    /// <param name="log">What the player's harvests gave, or null.</param>
    /// <param name="now">The time now.</param>
    /// <param name="byHand">Whether the player gardens themselves (<see cref="TendRules.Plants"/>).</param>
    public CrossCourse(IReadOnlyCollection<CrossUse> uses, IReadOnlyCollection<Estate> homes, Func<uint, int> held, HarvestLog? log, DateTimeOffset now, bool byHand = false)
    {
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(homes);
        ArgumentNullException.ThrowIfNull(held);
        (this.held, this.now) = (held, now);
        odds = (log ?? new()).Odds();
        foreach (var use in uses)
        {
            cases.Add(new(use, homes, held, log, odds, now, byHand));
            Knowing(use.Strategy.Crosses.Keys);
        }

        // Beds that were left bare for want of a soil still get their seeds.
        foreach (var crop in cases.SelectMany(c => c.Bare).Where(seeds.ContainsKey))
        {
            seeds[crop] = Math.Max(0, seeds[crop] - 1);
        }
    }

    /// <summary>Gets the turns of the plans that aren't done, in their order, for one more plan that comes after or before them.</summary>
    public IReadOnlyList<CrossTurn> Turns => [.. cases.Select(c => c.Turn).OfType<CrossTurn>()];

    /// <summary>Gets how often a cross gives a crop, with the player's own harvests counted.</summary>
    public CrossOdds Odds => odds;

    /// <summary>
    /// Gets everything the plans were worked out from, so that it's done again only when something of it has changed: the
    /// seeds, what grows, which patches are free and what the player chose.
    /// </summary>
    public string Basis => string.Join(";", cases.Where(c => c.Turn is not null).Select(c => string.Join("|", new[]
    {
        string.Create(CultureInfo.InvariantCulture, $"{c.Aim.Target}x{c.Aim.Wanted}{(c.Aim.Crops ? "c" : "s")}{c.Turn!.Grown}{(c.Turn.Rests is null ? string.Empty : c.Use.Away ? "a" : c.Full ? "f" : c.Ends ? "e" : c.Turn.Rests.Patches.Count > 0 ? "k" : "p")}"),

        // One that keeps growing also goes on with time.
        c.Until is { } until ? $"{until.ToUnixTimeSeconds()}{(c.MonthTo is { } month ? $"-{month.ToUnixTimeSeconds()}" : string.Empty)}{(c.Use.Pots ? "o" : string.Empty)}" : string.Empty,
        c.Strategy.Key,

        // Seeds in the ground count as seeds, so planting them alone changes nothing.
        string.Join(",", c.Strategy.Crosses.Keys.Order().Select(s => $"{s}:{held(Crops.Find(s)!.Seed) + c.Ground.GetValueOrDefault(s)}")),
        string.Join(",", c.Buys.OrderBy(b => b.Key).Select(b => $"{b.Key}:{b.Value}")) + $"+{c.Last}",
        $"{c.Paid.Values.Sum(p => p.Gil)}",
        string.Join(",", c.Turn.Growing.Select(g => $"{g.Patch.Home?.Id:N}{g.Patch.Number}:{g.Crop}x{g.Beds.Count}")),
        string.Join(",", c.Turn.Plan.Patches.Select(f => $"{f.Home?.Id:N}{f.Number}:{f.FreeAt?.ToUnixTimeSeconds() / 3600}{string.Concat(f.Standing.Select(s => $"+{s.Crop}x{s.Beds.Count}"))}")),
    })));

    /// <summary>Works out how each plan is likely to go, with null for one that's done, paused or can't get there.</summary>
    /// <param name="luck">For which plans to try out how far luck moves the end, or null for all of them. That takes a while.</param>
    public IReadOnlyList<CrossDates?> Dates(Func<CrossUse, bool>? luck = null)
    {
        var going = cases.Where(c => c.Turn is not null).ToList();
        var dates = CrossQueue.Dates([.. going.Select(c => c.Turn! with { Tries = luck?.Invoke(c.Use) != false ? CrossOutlook.Tries : 0 })], now, SeedsOf);
        return [.. cases.Select(c => going.IndexOf(c) is >= 0 and var n ? dates[n] : null)];
    }

    /// <summary>Works out how one more plan would go.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="first">Whether it goes before all others, and not after them.</param>
    /// <param name="luck">Whether to try out how far luck moves the ends.</param>
    /// <returns>Its dates, and those of the others in their order.</returns>
    public (CrossDates? Dates, IReadOnlyList<CrossDates?> Others) With(CrossOutlook plan, bool first = false, bool luck = true)
    {
        ArgumentNullException.ThrowIfNull(plan);
        CrossTurn turn = new(plan, []) { Tries = luck ? CrossOutlook.Tries : 0, Buys = plan.Strategy.Starts };
        var others = Turns.Select(t => t with { Tries = luck && first ? CrossOutlook.Tries : 0 }).ToList();
        var dates = CrossQueue.Dates(first ? [turn, .. others] : [.. others, turn], now, SeedsOf);
        return first ? (dates[0], [.. dates.Skip(1)]) : (dates[^1], [.. dates.SkipLast(1)]);
    }

    /// <summary>Gets the patches of the player's other gardens that a plan could use if it may grow there too.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="home">The garden.</param>
    public IReadOnlyList<CrossPatch> PatchesAt(CrossUse use, Guid home) => cases.Find(c => c.Use == use)?.Elsewhere.Where(p => p.Home?.Id == home).ToList() ?? [];

    /// <summary>
    /// Works out what more patches would do for a plan that's under way, without changing it. It takes a while, and only reads
    /// what was there when the course was made, so it can run beside the game.
    /// </summary>
    /// <param name="use">The plan.</param>
    /// <param name="more">The patches it would also have.</param>
    /// <returns>What it gains, or null when nobody can tell.</returns>
    public CrossGain? GainOf(CrossUse use, IReadOnlyList<CrossPatch> more)
    {
        ArgumentNullException.ThrowIfNull(more);
        var going = cases.Where(c => c.Turn is not null).ToList();
        if (going.FindIndex(c => c.Use == use) is not (>= 0 and var at) || going[at].Turn is not { Rests: null } turn)
        {
            return null;
        }

        CrossDates? With(CrossOutlook plan) => CrossQueue.Dates([.. going.Select((c, n) => n == at ? turn with { Plan = plan } : c.Turn! with { Tries = 0 })], now, SeedsOf)[at];
        return (With(turn.Plan), With(turn.Plan.With(more))) is ({ } was, { } then)
            ? new((was.Middle - then.Middle).TotalDays, was.Flow is { } flow && then.Flow is { } faster ? faster.Weekly - flow.Weekly : 0)
            : null;
    }

    /// <summary>Gets what the ways to a crop follow from, for one more plan that comes after all others: it gets the patches, seeds and soils that they leave.</summary>
    /// <param name="table">What crosses give.</param>
    /// <param name="aim">What the player wants.</param>
    /// <param name="patches">The patches it may use.</param>
    /// <param name="offers">What a seed, a soil or a crop costs, and how many of them no other plan needs.</param>
    /// <param name="purse">How much gil the player has.</param>
    /// <param name="limit">How much of it they want to spend at the most, or null when they didn't say.</param>
    public CrossAsking Asking(CrossTable table, CrossAim aim, IReadOnlyList<CrossPatch> patches, Func<uint, SeedOffer> offers, long purse = long.MaxValue, long? limit = null)
    {
        ArgumentNullException.ThrowIfNull(offers);
        var others = CrossQueue.Dates([.. Turns.Select(t => t with { Tries = 0 })], now, SeedsOf).SelectMany(d => d?.Growths ?? []).Concat(Turns.SelectMany(t => t.Growing)).ToList();
        return new(table, aim, CrossOutlook.Behind(patches, others), new(now, c => offers(Crops.Find(c)!.Seed).Owned, []), offers, odds) { Purse = purse, Limit = limit };
    }

    /// <summary>Gets what has been spent for a plan so far, as far as its beds and the bags say.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="offers">What seeds, soils and the crops themselves cost.</param>
    public long Spent(CrossUse use, Func<uint, SeedOffer> offers)
    {
        ArgumentNullException.ThrowIfNull(offers);
        return cases.Find(c => c.Use == use) is { } own ? new CrossSpending(own, item => offers(item).For(own.Gathers), SeedsOf).Spent : 0;
    }

    /// <summary>Gets how many seeds of a crop there are for the plans.</summary>
    /// <param name="crop">The crop.</param>
    public int SeedsOf(int crop) => seeds.GetValueOrDefault(crop);

    /// <summary>Has the seeds of more crops counted, for a plan that isn't in use yet or one that may go on in another way.</summary>
    /// <param name="crops">The crops.</param>
    public CrossCourse Knowing(IEnumerable<int> crops)
    {
        ArgumentNullException.ThrowIfNull(crops);
        foreach (var crop in crops.Where(c => !seeds.ContainsKey(c)))
        {
            seeds[crop] = held(Crops.Find(crop)!.Seed);
        }

        return this;
    }

    /// <summary>
    /// Works out what each plan does next. A plan whose patch was just harvested also says what came out and what that changes,
    /// waits for the player when it's more than they allowed, and asks them when a cross keeps failing. This only reads what
    /// was there when the course was made, so it can run beside the game.
    /// </summary>
    /// <param name="harvested">What was harvested for which plan since the last time.</param>
    /// <param name="offers">What seeds and soils cost, and how many the player has. It must not ask the game.</param>
    /// <param name="table">What crosses give.</param>
    /// <param name="purse">How much gil the player has.</param>
    /// <param name="priced">Whether the prices have been looked up. Without them no way is held against another.</param>
    public IReadOnlyList<CrossPlanned> Work(IReadOnlyCollection<(CrossUse Use, CrossSowing Sowing)> harvested, Func<uint, SeedOffer> offers, CrossTable table, long purse = long.MaxValue, bool priced = true)
    {
        ArgumentNullException.ThrowIfNull(harvested);
        ArgumentNullException.ThrowIfNull(offers);
        ArgumentNullException.ThrowIfNull(table);
        List<CrossPlanned> all = [];
        List<CrossGrowth> before = [];
        Dictionary<uint, int> used = [];
        var needs = cases.ConvertAll(c => c.Takes);
        for (var n = 0; n < cases.Count; n++)
        {
            var own = cases[n];
            if (own.Turn is not { } turn)
            {
                continue;
            }

            if (turn.Rests is { } rests)
            {
                // Nobody knows when it goes on.
                before.AddRange(rests.Patches.Select(p => new CrossGrowth(p, 0, 0, 0, BedSet.All(p.Kind), now, DateTimeOffset.MaxValue, 0)));
                Use(needs[n]);
                if ((own.Full || own.Ends) && !own.Use.Away)
                {
                    // Nothing new is planted, and what grows is harvested.
                    all.Add(new(own.Use)
                    {
                        Strategy = own.Whole,
                        DoneAt = own.Ends && own.Standing.Count == 0 ? now : null,
                        Early = own.Early,
                        Late = own.Late ?? now,
                        Costs = own.Costs,
                        Limits = own.Limits,
                        Full = own.Full,
                        Weekly = own.Weekly,
                    });
                }

                continue;
            }

            // What the plans before it use up isn't there for this one, and it waits for what grows for the others.
            SeedOffer Offer(uint item) => offers(item) is var offer && used.TryGetValue(item, out var gone) ? offer.For(own.Gathers) with { Owned = Math.Max(0, offer.Owned - gone) } : offer.For(own.Gathers);
            IReadOnlyList<CrossGrowth> others = [.. before, .. cases.Where(c => c != own).SelectMany(c => c.Turn?.Growing ?? [])];
            CrossStand stand = new(now, c => Math.Max(0, SeedsOf(c) - used.GetValueOrDefault(Crops.Find(c)!.Seed)), turn.Growing, turn.Grown);
            CrossNext next = new(own, new(table, own.Aim, CrossOutlook.Behind(turn.Plan.Patches, others), stand, Offer, odds) { Feeds = own.Feeds }, CrossOutlook.Behind(own.Elsewhere, others), harvested.LastOrDefault(h => h.Use == own.Use).Sowing, SeedsOf, Taken) { Purse = purse, Priced = priced };
            var found = next.Work();
            all.Add(found);
            before.AddRange(next.Growths);
            needs[n] = own.TakesWith(found.Plantings);
            Use(needs[n]);

            // What the plans after this one lose, because it needs more than before and goes first.
            List<CrossTake> Taken(IReadOnlyList<CrossPlanting> plantings)
            {
                var after = needs.ToList();
                after[n] = own.TakesWith(plantings);
                var (was, then) = (Kept(needs), Kept(after));
                return
                [
                    .. from m in Enumerable.Range(n + 1, cases.Count - n - 1)

                       // One that keeps growing takes what the others leave.
                       where !cases[m].Aim.Keeps
                       from item in was[m]
                       let left = then[m].GetValueOrDefault(item.Key)
                       where left < item.Value
                       select new CrossTake { Item = item.Key, Count = item.Value - left, From = cases[m].Aim.Target },
                ];
            }
        }

        return all;

        void Use(IReadOnlyDictionary<uint, int> items)
        {
            foreach (var (item, count) in items)
            {
                used[item] = used.GetValueOrDefault(item) + count;
            }
        }

        List<Dictionary<uint, int>> Kept(IReadOnlyList<IReadOnlyDictionary<uint, int>> plans)
        {
            Dictionary<uint, int> left = [];
            List<Dictionary<uint, int>> kept = [];
            foreach (var plan in plans)
            {
                Dictionary<uint, int> mine = [];
                foreach (var (item, need) in plan)
                {
                    var have = left.TryGetValue(item, out var rest) ? rest : offers(item).Owned;
                    mine[item] = Math.Min(have, need);
                    left[item] = have - mine[item];
                }

                kept.Add(mine);
            }

            return kept;
        }
    }

    /// <summary>Works everything out and writes it into the plans at once.</summary>
    /// <param name="harvested">What was harvested for which plan since the last time.</param>
    /// <param name="offers">What seeds and soils cost, and how many the player has.</param>
    /// <param name="table">What crosses give.</param>
    public void Renew(IReadOnlyCollection<(CrossUse Use, CrossSowing Sowing)> harvested, Func<uint, SeedOffer> offers, CrossTable table)
    {
        foreach (var next in Work(harvested, offers, table))
        {
            next.Apply();
        }
    }

    /// <summary>One plan as it was when the course was made. Nothing in it changes while it's worked with.</summary>
    internal sealed class Case
    {
        /// <summary>Initializes a new instance of the <see cref="Case"/> class.</summary>
        public Case(CrossUse use, IReadOnlyCollection<Estate> homes, Func<uint, int> held, HarvestLog? log, CrossOdds odds, DateTimeOffset now, bool byHand)
        {
            CrossProgress progress = new(use, homes, now);
            (Use, Aim, Now, Way, DayWorth, Gathers, Went) = (use, use.Aim, now, use.Way, use.DayWorth, use.Gathers, (now - use.StartedAt).TotalDays);
            (Early, Late, Costs, News, Asks, Fork) = (use.Early, use.Late, use.Costs, use.News, use.Asks, use.Fork);
            (Weighed, Corrected, Refed, Feeds) = (use.Weighed, use.Corrected, use.Refed, use.Feeds);
            if (use.Keeps)
            {
                var target = Crops.Find(use.Target)!;
                (Until, MonthTo, Known, Weekly) = (WeekOf(use.StartedAt, now), use.Month?.To, use.Until, use.Weekly);
                (Ends, Full) = (use.Ends, !use.Ends && use.Enough > 0 && held(use.Crops ? target.Item : target.Seed) >= use.Enough);
            }

            Limits = use.Limits is { } limits ? new() { Gil = limits.Gil, Each = limits.Each, Homes = [.. limits.Homes], DoneBy = limits.DoneBy } : null;
            Whole = use.Strategy.Copy();
            Paid = CrossTrip.Of(use);
            (Had, Planted, Later) = (new(use.Had), [.. use.Plantings.Where(p => p.PlantedAt is not null)], [.. use.Plantings.Where(p => p.PlantedAt is null)]);
            Halved = progress.Growing.Any(progress.Halved);
            Records = use.Strategy.Crosses.Keys.ToDictionary(c => c, c => CrossRecord.Of(use, c));
            (Buys, Last) = progress.Buys(held, log);
            Gave = progress.Gave(log);

            // The strategy from here on: with the seeds that are still to be bought, and not those that were.
            Strategy = use.Strategy.Copy();
            Strategy.Starts = Buys.Where(b => b.Value > 0).ToDictionary(b => b.Key, b => b.Value);
            Strategy.BuysLast = use.Crops ? use.Strategy.BuysLast : 0;
            Takes = progress.Takes;
            Owned = Takes.Keys.ToDictionary(i => i, held);
            var growing = use.Plantings.FindAll(p => p.PlantedAt is not null);
            Meals = progress.Meals;
            Bare = [.. growing.SelectMany(p => progress.Bare(p).Select(_ => p.Crop))];
            Ground = growing.GroupBy(p => p.Crop).ToDictionary(g => g.Key, g => g.Sum(p => progress.Standing(p).Count));
            IReadOnlyList<uint> Lacking(IEnumerable<CrossPlanting> some) => [.. some.SelectMany(p => progress.Bare(p).SelectMany(b => new[] { Crops.Find(p.Crop)!.Seed, p.SoilOf(b.Number) }))];
            Counted = [.. Planted.Where(p => p.PlantedAt >= use.CountsFrom)];
            (BareItems, BareOfCounted) = (Lacking(growing), Lacking(growing.Where(Counted.Contains)));
            if (use.DoneAt is not null)
            {
                return;
            }

            var places = progress.Patches.Select(p => (p.Home, p.Patch)).ToHashSet();
            bool Own(Estate home, Planter planter, Bed bed) => progress.Owns(home.Id, planter.Place, bed);
            CrossOutlook outlook = new(use.Aim, Strategy, CrossPatch.Of(homes.Where(h => use.Limits is null || use.Limits.Homes.Contains(h.Id)), now, Own, (h, p) => places.Contains((h.Id, p.Place)), use.Pots), odds);
            Elsewhere = use.Limits is null ? [] : CrossPatch.Of(homes.Where(h => !use.Limits.Homes.Contains(h.Id) && TendRules.Plants(h, byHand)), now, Own);
            var stands = growing.Select(p => (Planting: p, Growth: GrowthOf(p, progress, outlook))).Where(g => g.Growth is not null).ToList();
            Standing = [.. stands.Select(s => (s.Planting, s.Growth!))];
            CrossRest? rests = null;
            IReadOnlyList<CrossGrowth> growths = [.. stands.Select(s => s.Growth!)];
            if (use.Away)
            {
                // Nobody knows when its character comes back. Until then its patches are nobody else's, and its supplies aren't here.
                (Takes, rests) = (new Dictionary<uint, int>(), new(new Dictionary<int, int>(), []));
                growths =
                [
                    .. growths,
                    .. from place in progress.Patches
                       let planter = progress.PlanterOf(place.Home, place.Patch)
                       where planter is not null && (place.Grows || !use.Idle || use.KeepsBeds)
                       select new CrossGrowth(new(progress.HomeOf(place.Home), planter.Kind, place.Patch), 0, 0, 0, BedSet.All(planter.Kind), now, DateTimeOffset.MaxValue, 0),
                ];
            }
            else if (Full || Ends)
            {
                // It needs nothing more, and its beds are free once they're harvested.
                (Takes, rests) = (new Dictionary<uint, int>(), new(new Dictionary<int, int>(), []));
            }
            else if (use.Paused)
            {
                var later = progress.Later;
                rests = new(new Dictionary<int, int>(), use.KeepsBeds ? [.. later.Where(s => progress.PlanterOf(s.Home, s.Patch) is not null).DistinctBy(s => (s.Home, s.Patch)).Select(s => new CrossPatch(progress.HomeOf(s.Home), progress.PlanterOf(s.Home, s.Patch)!.Kind, s.Patch))] : []);
                rests = rests with { Seeds = Takes.Select(t => (Crop: Crops.All.FirstOrDefault(c => c.Seed == t.Key), t.Value)).Where(t => t.Crop is not null).ToDictionary(t => t.Crop!.Id, t => t.Value) };
            }

            Turn = new(outlook, growths, use.Ready) { Rests = rests, Buys = Buys };
        }

        /// <summary>Gets the plan. Only to say which one it is.</summary>
        public CrossUse Use { get; }

        public CrossAim Aim { get; }

        public DateTimeOffset Now { get; }

        public CrossWayKind Way { get; }

        public double DayWorth { get; }

        /// <summary>Gets how many days it has been in use.</summary>
        public double Went { get; }

        public bool Gathers { get; }

        public CrossFeeding Feeds { get; }

        public DateTimeOffset? Early { get; }

        public DateTimeOffset? Late { get; }

        public long? Costs { get; }

        /// <summary>Gets until when it's worked out what a plan that keeps growing plants, or null for one with an end.</summary>
        public DateTimeOffset? Until { get; }

        /// <summary>Gets until when that was known before.</summary>
        public DateTimeOffset? Known { get; }

        /// <summary>Gets when the month ends whose spending counts.</summary>
        public DateTimeOffset? MonthTo { get; }

        /// <summary>Gets how many a week it was likely to give.</summary>
        public double Weekly { get; }

        /// <summary>Gets a value indicating whether the player has as many as it's to have.</summary>
        public bool Full { get; }

        /// <summary>Gets a value indicating whether the player is finishing it.</summary>
        public bool Ends { get; }

        public CrossNews? News { get; }

        public CrossAsked? Asks { get; }

        public CrossFork? Fork { get; }

        /// <summary>Gets a value indicating whether the player set something right that it goes by (<see cref="CrossUse.Corrected"/>).</summary>
        public bool Corrected { get; }

        /// <summary>Gets a value indicating whether the player has it fertilise otherwise (<see cref="CrossUse.Refed"/>).</summary>
        public bool Refed { get; }

        public Dictionary<int, long> Weighed { get; }

        public CrossLimits? Limits { get; }

        /// <summary>Gets the strategy as it's saved, from the start of the plan.</summary>
        public CrossStrategy Whole { get; }

        /// <summary>Gets what's left of it.</summary>
        public CrossStrategy Strategy { get; }

        /// <summary>Gets the seeds that are still to be bought of the crops it also crosses, and how many of the wanted crops.</summary>
        public IReadOnlyDictionary<int, int> Buys { get; }

        public int Last { get; }

        /// <summary>Gets how many seeds of each crop its harvests gave.</summary>
        public IReadOnlyDictionary<int, int> Gave { get; }

        public Dictionary<uint, int> Had { get; }

        /// <summary>Gets how many of each item its shopping trips bought, and for how much.</summary>
        public IReadOnlyDictionary<uint, (int Count, long Gil)> Paid { get; }

        /// <summary>Gets everything it has planted.</summary>
        public IReadOnlyList<CrossPlanting> Planted { get; }

        /// <summary>Gets what of that counts towards what it spends.</summary>
        public IReadOnlyList<CrossPlanting> Counted { get; }

        /// <summary>Gets what it was going to plant.</summary>
        public IReadOnlyList<CrossPlanting> Later { get; }

        /// <summary>Gets what grows for it.</summary>
        public IReadOnlyList<(CrossPlanting Planting, CrossGrowth Growth)> Standing { get; } = [];

        public bool Halved { get; }

        /// <summary>Gets how each of its crosses has done.</summary>
        public IReadOnlyDictionary<int, CrossRecord> Records { get; }

        /// <summary>Gets what it was going to take, and how much of that there is.</summary>
        public IReadOnlyDictionary<uint, int> Takes { get; }

        public IReadOnlyDictionary<uint, int> Owned { get; }

        /// <summary>Gets the crops of beds that still lack their seed or soil.</summary>
        public IReadOnlyList<int> Bare { get; }

        /// <summary>Gets how many of each crop stand in the ground.</summary>
        public IReadOnlyDictionary<int, int> Ground { get; }

        /// <summary>Gets the patches of the player's other gardens.</summary>
        public IReadOnlyList<CrossPatch> Elsewhere { get; } = [];

        public CrossTurn? Turn { get; }

        /// <summary>Gets the seeds and soils that those beds lack.</summary>
        public IReadOnlyList<uint> BareItems { get; }

        /// <summary>Gets the same of what counts towards what it spends.</summary>
        public IReadOnlyList<uint> BareOfCounted { get; }

        /// <summary>Gets how many Fish Meals what grows is still to get.</summary>
        public int Meals { get; }

        /// <summary>Gets how many seeds of a crop were bought or found for it by now.</summary>
        /// <param name="crop">The crop.</param>
        /// <param name="left">How many there are, without those that bare beds are about to get.</param>
        public int Bought(int crop, int left) =>
            Math.Max(0, left + Counted.Where(p => p.Crop == crop && !p.Adopted).Sum(p => p.Beds.Count + p.Temporary.Count) - Had.GetValueOrDefault(Crops.Find(crop)!.Seed) - Gave.GetValueOrDefault(crop));

        /// <summary>Gets what it takes when these are its next plantings.</summary>
        public IReadOnlyDictionary<uint, int> TakesWith(IReadOnlyList<CrossPlanting> plantings)
        {
            Dictionary<uint, int> takes = [];
            foreach (var item in BareItems)
            {
                Add(item, 1);
            }

            foreach (var planting in plantings)
            {
                Add(Crops.Find(planting.Crop)!.Seed, planting.Beds.Count + planting.Temporary.Count);
                Add(planting.Soil, planting.Beds.Count - planting.Alone.Count);
                Add(Soils.Potting, planting.Alone.Count + planting.Temporary.Count);
                Add(TendPlan.Fertilizer, planting.Meals * planting.Beds.Count);
            }

            Add(TendPlan.Fertilizer, Meals);
            if (!Aim.Crops)
            {
                Add(Crops.Find(Aim.Target)!.Seed, Aim.Wanted);
            }

            return takes;

            void Add(uint item, int count)
            {
                if (count > 0)
                {
                    takes[item] = takes.GetValueOrDefault(item) + count;
                }
            }
        }

        // Weeks are counted from the day it was started. On the last day of one it's time to get what the next one takes.
        private static DateTimeOffset WeekOf(DateTimeOffset start, DateTimeOffset now) => start + TimeSpan.FromDays(7 * (Math.Floor((now - start + TimeSpan.FromDays(1)).TotalDays / 7) + 1));

        // What grows in a patch, as the outlook knows it: only the beds that still stand, and those that get their seeds later.
        private static CrossGrowth? GrowthOf(CrossPlanting planting, CrossProgress progress, CrossOutlook outlook)
        {
            if (progress.PlanterOf(planting.Home, planting.Patch) is not { } planter || Crops.Find(planting.Crop) is not { } crop)
            {
                return null;
            }

            var (stands, bare) = (progress.Standing(planting), progress.Bare(planting));
            if (stands.Count + bare.Count == 0)
            {
                return null;
            }

            // The soil and what stood beside a bed say whether it can cross. When nobody saw that, it's as it was planned.
            var alone = stands.Where(b => planting.Adopted || (b.Soil != 0 ? b.Beside == 0 || b.Soil == Soils.Potting : planting.Alone.Contains(b.Number))).Concat(bare.Where(b => planting.Alone.Contains(b.Number)));
            // Crops that stay wait for nobody once they're ripe: whoever harvests those beside them can clear them too. The other
            // half of a patch is harvested on the same visit as well.
            var ripe = stands.Max(b => progress.Feeding(planting, b).Ready) ?? (planting.PlantedAt + crop.Grows);
            var to = (planting.Stays || planting.Pace != CrossPace.Whole) && ripe <= progress.Now ? progress.Now : ripe + CrossOutlook.Waits;
            CrossGrowth growth = new(new(progress.HomeOf(planting.Home), planter.Kind, planter.Place), planting.Crop, planting.Beside, planting.Gives, BedSet.Of(stands.Concat(bare).Select(b => b.Number)), planting.PlantedAt!.Value, to > progress.Now ? to.Value : progress.Now, 0)
            {
                Alone = planting.Grows ? default : BedSet.Of(alone.Select(b => b.Number)),
                Stays = planting.Stays,
                Pace = planting.Pace,
            };
            return growth with { Likely = planting.Grows ? growth.Beds.Count * crop.YieldIn(planting.Soil) : growth.Crosses * outlook.Chance(planting.Crop, planting.Beside, planting.Gives) };
        }
    }
}
