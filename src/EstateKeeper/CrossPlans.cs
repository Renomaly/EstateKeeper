using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper;

/// <summary>What the player says they want to grow.</summary>
/// <param name="Aim">The crop, and how many of it.</param>
/// <param name="Gathers">Whether they gather the seeds and soils themselves where that's possible.</param>
/// <param name="Limit">The most they want to spend, in all or in a month when it keeps growing, or null when they didn't say.</param>
/// <param name="Feeds">How the plan fertilises its crops (<see cref="CrossAsking.Feeds"/>).</param>
/// <param name="Pots">Whether the crops of a plan that keeps growing also go in flowerpots.</param>
internal sealed record GrowWish(CrossAim Aim, bool Gathers = false, long? Limit = null, CrossFeeding Feeds = CrossFeeding.None, bool Pots = false);

/// <summary>
/// The player's crossbreeding plans. They follow what's planted and harvested, whoever does it, and are worked out again
/// from what came out ("even when harvests don't go according to plan", Renomaly, 2026-12-26).
/// </summary>
/// <param name="work">All that works in the gardens.</param>
internal sealed class CrossPlans(GardenWork work)
{
    // How often it's looked at how far they are, and how often while EstateKeeper is at work.
    private static readonly TimeSpan LooksEvery = TimeSpan.FromSeconds(1), LooksAtWork = TimeSpan.FromSeconds(0.25);

    // How long the ways on from a cross that failed are worth something: prices change. And how soon it's tried again after an error.
    private static readonly TimeSpan WaysLast = TimeSpan.FromHours(6), TriesAgain = TimeSpan.FromMinutes(1);

    private static readonly uint[] Supplies = [.. CropBook.Supplies];

    // Every crop, and the seeds that no plan takes: those of flowers.
    private static readonly uint[] Catalogue = [.. Crops.All.Select(c => c.Item), .. CropBook.Everything.Except(CropBook.Supplies)];

    // What the wanted crops of the plans cost.
    private readonly IGardenPrices planPrices = work.Host.NewPrices();

    // What was harvested for them since they were last worked out.
    private readonly List<(CrossUse Use, CrossSowing Sowing)> harvested = [];

    // Everything the plans were last worked out from.
    private string basis = string.Empty;
    private DateTimeOffset lookedAt, workedAt, failedAt;

    // What's worked out now, beside the game: from what, and with how many of the harvests. What the player changes in the
    // meantime counts, so then it's done again.
    private (string Basis, int Changes, int Harvests, Task<IReadOnlyList<CrossPlanned>> Work)? thinking;
    private int changes;

    /// <summary>Raised when a plan has given all that's wanted.</summary>
    public event Action<CrossUse>? Done;

    /// <summary>Gets what seeds and soils cost.</summary>
    public IGardenPrices Prices { get; } = work.Host.NewPrices();

    /// <summary>Gets what the wanted crops themselves cost. They're asked for apart, so that choosing another one doesn't ask about all seeds again.</summary>
    public IGardenPrices CropPrices { get; } = work.Host.NewPrices();

    /// <summary>Gets the plans, the one that goes first in front.</summary>
    public IReadOnlyList<CrossUse> All => work.Host.Data.Crossbreeding ?? [];

    /// <summary>Gets the player's homes, and those shared with them.</summary>
    public IReadOnlyCollection<Estate> Homes => work.Host.Homes;

    /// <summary>Gets how many of an item the player has, in their bags and where the homes' settings count them.</summary>
    public int Owned(uint item) => work.Host.Owned(item, work.Gardener.Held(item));

    /// <summary>Gets the name of a retainer that has some of an item, or null when none does.</summary>
    /// <param name="item">The item.</param>
    public string? KeeperOf(uint item) => work.Host.KeeperOf(item);

    /// <summary>Gets how the player can come by a seed, a soil or the crop a plan is for, and what it costs.</summary>
    /// <param name="item">The item.</param>
    /// <param name="owned">How many of them there are for the plan that asks.</param>
    public SeedOffer Offer(uint item, int owned)
    {
        var merchant = work.Host.MerchantPrice(item);
        var board = PriceOf(item).ToBuy;
        var gathered = work.Host.Gathered(item);
        return new(owned, merchant is { } gil && !(board < gil) ? gil : board, merchant is not null || gathered, gathered) { Trade = work.Host.TradedFor(item) };
    }

    /// <summary>Gets the beds, seeds and soils that are kept for each plan, with everything the player owns counted.</summary>
    /// <param name="now">The time now.</param>
    public CrossShares Shares(DateTimeOffset now) => new(All, Homes, Owned, now, work.Host.Data.Harvests);

    /// <summary>Gets how the plans go on from here.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="order">Another order for them, or null.</param>
    public CrossCourse Course(DateTimeOffset now, IReadOnlyList<CrossUse>? order = null) => new([.. order ?? All], Homes, Owned, work.Host.Data.Harvests, now, !work.Gardener.On);

    /// <summary>Gets what has been spent for a plan so far.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="now">The time now.</param>
    public long Spent(CrossUse use, DateTimeOffset now) => Spent(use, Course(now));

    /// <summary>Gets what has been spent for a plan so far.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="course">How the plans go on from here.</param>
    public long Spent(CrossUse use, CrossCourse course) => course.Spent(use, item => Offer(item, Owned(item)));

    /// <summary>Gets what to do for a plan today, with what was done already in front.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="says">What its page says.</param>
    /// <param name="shares">What there is for the plans.</param>
    /// <param name="homes">The homes with a garden, the one that needs the player first in front.</param>
    /// <param name="bags">How many of an item the player has with them for it.</param>
    /// <param name="now">The time now.</param>
    public IReadOnlyList<PlanTask> Today(CrossUse use, PlanToday says, CrossShares shares, IEnumerable<Estate> homes, Func<uint, int> bags, DateTimeOffset now)
    {
        if (use.DoneAt is not null)
        {
            return [];
        }

        var lacks = shares.For(use).ToDictionary(l => l.Item, l => l.Missing);
        return says.Tasks(
            homes,
            home => work.Gardener.All(home, null, now),
            home => home.Garden is { Checking: true } ? [] : shares.Wants(use, home),
            bags,
            item => shares.Of(use, item) + lacks.GetValueOrDefault(item),
            work.Host.Data.Harvests,
            together: work.Gardener.On);
    }

    /// <summary>Gets a value indicating whether something came out that the plans haven't been worked out with yet. Until then nothing is planted for them.</summary>
    public bool Thinking => thinking is not null || harvested.Count > 0 || All.Any(u => u.Changed);

    /// <summary>Gets what the player set right themselves, newest first.</summary>
    public IReadOnlyList<OwnRecord> Records => work.Host.Data.GardenRecords?.Latest ?? [];

    /// <summary>The player sets something right that EstateKeeper missed or got wrong. The plans follow it at once.</summary>
    /// <param name="what">What they set right.</param>
    /// <returns>Their record of it, or null when it was known already.</returns>
    public OwnRecord? Correct(Func<GardenCorrections, OwnRecord?> what)
    {
        ArgumentNullException.ThrowIfNull(what);
        var corrections = Corrections();
        var record = what(corrections);
        Followed(corrections);
        return record;
    }

    /// <summary>Gets what could be set right, for the questions that ask about it.</summary>
    public GardenCorrections Correcting => Corrections();

    /// <summary>The player takes one of their records back.</summary>
    /// <param name="record">The record.</param>
    /// <returns>Whether everything is again as it was. What the game has shown since stays.</returns>
    public bool Undo(OwnRecord record)
    {
        var corrections = Corrections();
        var all = corrections.Undo(record);
        Followed(corrections);
        return all;
    }

    /// <summary>A patch has been put into the outdoor storeroom, so its crops wait there and every date moves along.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch.</param>
    public void Store(Estate home, Planter planter)
    {
        Storeroom.Keep(Homes, Book, work.Host.Now);
        Storeroom.Put(home, planter, work.Host.Now);
        Stood();
    }

    /// <summary>A stored patch stands in the garden again.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch.</param>
    /// <param name="number">Its number there, or null for the one it had.</param>
    public void PutBack(Estate home, Planter planter, int? number = null)
    {
        Storeroom.Keep(Homes, Book, work.Host.Now);
        Storeroom.Back(home, planter, number ?? planter.Number, Book, work.Host.Now);
        Stood();
    }

    /// <summary>A stored patch won't come back.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch.</param>
    public void Forget(Estate home, Planter planter)
    {
        Storeroom.Forget(home, planter, Book, work.Host.Now);
        Stood();
    }

    /// <summary>A larger patch stands in the place of one, which went into the storeroom as it was.</summary>
    /// <param name="home">The home.</param>
    /// <param name="old">The patch that made way.</param>
    /// <returns>The new patch, or null when the old one didn't stand there.</returns>
    public Planter? Swap(Estate home, Planter old)
    {
        Storeroom.Keep(Homes, Book, work.Host.Now);
        var planter = Storeroom.Swap(home, old, PlanterKind.Deluxe, Book, work.Host.Now);
        Stood();
        return planter;
    }

    /// <summary>The player takes back that they swapped a patch.</summary>
    /// <param name="home">The home.</param>
    /// <param name="old">The patch that was thought to have made way.</param>
    /// <param name="planter">The one that was thought to stand there.</param>
    public void SwapBack(Estate home, Planter old, Planter planter)
    {
        Storeroom.Keep(Homes, Book, work.Host.Now);
        Storeroom.SwapBack(home, old, planter, Book, work.Host.Now);
        Stood();
    }

    // Everything that was written down about patches by their numbers.
    private PatchBook Book => new(All, work.Host.Data.Harvests, work.Host.Data.GardenRecords);

    // What's worked out now was begun without it.
    private void Stood()
    {
        changes++;
        Follow(work.Host.Now, atOnce: true);
        work.Host.Save();
    }

    private GardenCorrections Corrections() => new(work.Host.Data.GardenRecords ??= new(), work.Host.Data.Harvests ??= new(), All, Homes, work.Host.Now);

    private void Followed(GardenCorrections corrections)
    {
        // What's worked out now was begun without it.
        changes++;
        harvested.AddRange(corrections.Counted);
        Follow(work.Host.Now, atOnce: true);
        work.Host.Save();
    }

    /// <summary>Follows what was planted and harvested. Called every frame.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="atOnce">Whether something is about to be planted, so it can't wait for the next look.</param>
    public void Follow(DateTimeOffset now, bool atOnce = false)
    {
        Storeroom.Keep(Homes, Book, now);
        if (work.Host.Character == 0)
        {
            // Without anybody's bags, it would all be worked out as if there were nothing in them.
            return;
        }

        atOnce |= Belong(work.Host.Character);
        if (All.Count == 0)
        {
            // Crops that stayed for a plan that's gone are harvested like all others.
            if (atOnce || basis.Length > 0 || Thinking)
            {
                (basis, thinking) = (string.Empty, null);
                harvested.Clear();
                CrossShares.Mark(Homes, []);
            }

            return;
        }

        Finish(now);
        if (!atOnce && now - lookedAt < (work.Gardener.Working ? LooksAtWork : LooksEvery) && now >= lookedAt)
        {
            return;
        }

        lookedAt = now;
        var going = All.Where(u => u.DoneAt is null).ToList();
        if (going.Count > 0)
        {
            Prices.Want(Supplies);
            planPrices.Want([.. going.Select(u => Crops.Find(u.Target)!.Item).Distinct().Order()]);
        }

        var (news, over) = Shares(now).Observe(work.Host.Data.Harvests);
        harvested.AddRange(over.Where(h => !h.Use.Away));
        foreach (var (use, _) in over.Where(h => h.Use.Away))
        {
            // What came out is known. How the plan goes on is worked out once its character is back, with their supplies.
            use.Corrected = true;
        }

        if (news)
        {
            work.Host.Save();
        }

        if (thinking is null && !(now - failedAt < TriesAgain && now >= failedAt))
        {
            Begin(now);
        }
    }

    // Says which plans are another character's, so they're left alone. Returns whether that has changed.
    private bool Belong(ulong character)
    {
        var changed = false;
        foreach (var use in All)
        {
            // Whoever is there first has the one that was started before anybody was known.
            use.Character = use.Character == 0 ? character : use.Character;
            changed |= use.Away != (use.Character != character);
            use.Away = use.Character != character;
        }

        if (changed)
        {
            changes++;
            foreach (var (use, _) in harvested.Where(h => h.Use.Away))
            {
                use.Corrected = true;
            }

            harvested.RemoveAll(h => h.Use.Away);
            (basis, failedAt) = (string.Empty, default);
        }

        return changed;
    }

    // Reads everything the plans follow from, on the game's own time, and has them worked out beside it.
    private void Begin(DateTimeOffset now)
    {
        Turn(now);
        var course = Course(now).Knowing(work.Host.Crosses.Crossed);
        var from = BasisOf(course);
        var old = now - workedAt > WaysLast && All.Any(u => u is { Rests: false, DoneAt: null, Fork.Stops: true });
        if (harvested.Count == 0 && from == basis && !old && !All.Any(u => u.Changed))
        {
            return;
        }

        workedAt = now;
        var offers = OffersFor(All);
        (var over, var purse, var table) = (harvested.ToList(), work.Host.Gil ?? long.MaxValue, work.Host.Crosses);
        var priced = Priced;
        IReadOnlyList<CrossPlanned> Work() => course.Work(over, item => offers.GetValueOrDefault(item) ?? new(), table, purse, priced);
        thinking = (from, changes, over.Count, work.Host.Waits ? Task.FromResult(Work()) : Task.Run(Work));
        Finish(now);
    }

    // Begins a new month for the plans that keep growing.
    private void Turn(DateTimeOffset now)
    {
        foreach (var use in All.Where(u => u is { Keeps: true, DoneAt: null, Away: false } && !(now < u.Month?.To)).ToList())
        {
            var (spent, shares) = (use.Month is null ? 0 : Spent(use, now), Shares(now));
            CrossMonth.Turn(use, spent, item => shares.Has(use, item), new CrossProgress(use, Homes, now).Buys(Owned, work.Host.Data.Harvests).Seeds, now, TimeZoneInfo.Local);
        }
    }

    // Writes what was worked out into the plans, unless something changed in the meantime.
    private void Finish(DateTimeOffset now)
    {
        if (thinking is not { Work.IsCompleted: true } done)
        {
            return;
        }

        thinking = null;
        if (!done.Work.IsCompletedSuccessfully)
        {
            failedAt = now;
            Troubles.Note(done.Work.Exception!);
            Plugin.Log.Error(done.Work.Exception!, "Couldn't work out how the growing plans go on");
            return;
        }

        if (done.Changes != changes || BasisOf(Course(now)) != done.Basis)
        {
            return;
        }

        harvested.RemoveRange(0, done.Harvests);
        var going = All.Where(u => u.DoneAt is null).ToList();
        foreach (var next in done.Work.Result)
        {
            next.Apply();
        }

        Shares(now).Mark();
        basis = BasisOf(Course(now));
        work.Host.Save();
        foreach (var use in going.Where(u => u.DoneAt is not null))
        {
            Done?.Invoke(use);
        }
    }

    // The ways on are only held against each other once the prices are there.
    private string BasisOf(CrossCourse course) => $"{course.Basis};{Priced};{string.Join(",", Cheap())}";

    // Seeds on the way that have become so cheap that it's weighed again whether to buy them.
    private IEnumerable<string> Cheap() =>
        from use in All
        where use is { DoneAt: null, Rests: false, Strategy.Custom: false }
        from seed in use.Weighed
        where CrossUse.Cheaper(seed.Value, Offer(Crops.Find(seed.Key)!.Seed, 0).Costs)
        select $"{use.Id}:{seed.Key}";

    // Some seeds only come for seals: there's no price to wait for.
    private bool Priced => Supplies.All(i => Prices.Of(i).Known || !work.Host.Marketable(i)) && All.All(u => Crops.Find(u.Target)!.Item is var crop && (planPrices.Of(crop).Known || !work.Host.Marketable(crop)));

    /// <summary>Asks for the prices of all seeds and soils, for as long as something shows them.</summary>
    public void WantPrices() => Prices.Want(Supplies);

    /// <summary>Asks for the prices of every crop as well, and of the seeds of flowers, for as long as Research shows them.</summary>
    public void WantCatalogue()
    {
        Prices.Want(Supplies);
        CropPrices.Want(Catalogue);
    }

    /// <summary>Gets what every seed and soil costs, and how many of each no plan needs.</summary>
    /// <param name="now">The time now.</param>
    public IReadOnlyDictionary<uint, SeedOffer> Offers(DateTimeOffset now)
    {
        var shares = Shares(now);
        return Supplies.ToDictionary(item => item, item => Offer(item, Math.Max(0, shares.Free(item))));
    }

    /// <summary>Gets whether a new plan may grow at a home.</summary>
    /// <param name="home">The home.</param>
    public bool Plants(Estate home) => TendRules.Plants(home, !work.Gardener.On);

    /// <summary>Gets the patches a new plan may use. Without one it's worked out for a deluxe patch.</summary>
    /// <param name="now">The time now.</param>
    /// <param name="pots">Whether it may use flowerpots as well.</param>
    public IReadOnlyList<CrossPatch> Patches(DateTimeOffset now, bool pots = false) => CrossPatch.Of(Homes.Where(Plants), now, pots: pots) is { Count: > 0 } own ? own : [new(null, PlanterKind.Deluxe)];

    /// <summary>
    /// Gets what the ways to a crop follow from, and how to work them out. That takes a while, so it's done beside the
    /// game, and only again once something of it changed. How it's fertilised changes no way, so for that it isn't.
    /// </summary>
    /// <param name="wish">What the player wants.</param>
    /// <param name="now">The time now.</param>
    public (string From, Func<CrossFed> Ways) Ask(GrowWish wish, DateTimeOffset now)
    {
        var aim = wish.Aim;
        Prices.Want(Supplies);
        CropPrices.Want([Crops.Find(aim.Target)!.Item, GrowPage.DeluxePatch]);
        var (patches, offers) = (Patches(now, aim.Keeps && wish.Pots), Offers(now).ToDictionary(o => o.Key, o => o.Value.For(wish.Gathers)));
        var crop = Crops.Find(aim.Target)!.Item;
        offers[crop] = new(0, CropPrices.Of(crop).ToBuy);
        var (course, purse) = (Course(now), Rounded(work.Host.Gil));
        var asking = course.Asking(work.Host.Crosses, aim, patches, i => offers.GetValueOrDefault(i) ?? new(), purse, wish.Limit);
        var from = string.Join(";", [$"{wish with { Feeds = CrossFeeding.None }}", $"{now.Ticks / TimeSpan.TicksPerHour}", $"{purse}", course.Basis, .. offers.Select(o => $"{o.Key}:{o.Value.Owned}:{o.Value.Price}"), .. patches.Select(p => $"{p.Home?.Id}{p.Number}{p.Kind}{p.FreeAt?.ToUnixTimeSeconds() / 3600}{string.Concat(p.Standing.Select(s => $"+{s.Crop}x{s.Beds.Count}"))}")]);
        return (from, () =>
        {
            CrossFed ways = new(asking, CrossWays.Of(asking));
            ways.Work(wish.Feeds);
            return ways;
        });
    }

    // Every gil the player earns would have it all worked out again, so only the first two figures count.
    private static long Rounded(long? gil)
    {
        if (gil is not { } have)
        {
            return long.MaxValue;
        }

        long step = 1;
        while (have / step >= 100)
        {
            step *= 10;
        }

        return have / step * step;
    }

    /// <summary>Gets a plan as it starts. What it may do by itself is known once it has been worked out (<see cref="CrossUse.Limits"/>).</summary>
    /// <param name="way">The way the player chose.</param>
    /// <param name="day">What a day less was worth when they chose it (<see cref="CrossChoice.Day"/>).</param>
    /// <param name="wish">What they want, and the most they want to spend.</param>
    /// <param name="homes">The homes it may grow in.</param>
    /// <param name="now">The time now.</param>
    /// <param name="enough">How many the player has when one that keeps growing pauses by itself, or 0 when it never does.</param>
    public CrossUse New(CrossWay way, double day, GrowWish wish, IReadOnlyList<Estate> homes, DateTimeOffset now, int enough = 0)
    {
        var (shares, aim) = (Shares(now), wish.Aim);
        return new()
        {
            Target = aim.Target,
            Wanted = aim.Wanted,
            Crops = aim.Crops,
            Keeps = aim.Keeps,
            Pots = aim.Keeps && wish.Pots,
            Enough = aim.Keeps ? enough : 0,
            Month = aim.Keeps ? CrossMonth.At(now, TimeZoneInfo.Local) : null,
            Way = way.Kind,
            Gathers = wish.Gathers,
            Feeds = way.Strategy.Feeds,
            DayWorth = day,
            StartedAt = now,
            Character = work.Host.Character,
            Strategy = way.Strategy.Copy(),
            Had = Supplies.Append(Crops.Find(aim.Target)!.Item).Select(item => (Item: item, Spare: Math.Max(0, shares.Free(item)))).Where(s => s.Spare > 0).ToDictionary(s => s.Item, s => s.Spare),
            Limits = new() { Gil = wish.Limit ?? long.MaxValue, Each = long.MaxValue, Homes = [.. homes.Select(h => h.Id)], DoneBy = DateTimeOffset.MaxValue },
        };
    }

    /// <summary>
    /// Gets how a plan would begin behind the others, as it would be worked out if it were started now. Nothing of it is
    /// kept. That takes a moment, so it's done beside the game.
    /// </summary>
    /// <param name="use">The plan, which isn't one of the player's yet.</param>
    /// <param name="now">The time now.</param>
    public Func<CrossPlanned> Begins(CrossUse use, DateTimeOffset now)
    {
        var course = Course(now, [.. All, use]).Knowing(work.Host.Crosses.Crossed);
        var offers = OffersFor([.. All, use]);
        var (purse, table) = (work.Host.Gil ?? long.MaxValue, work.Host.Crosses);
        return () => course.Work([], item => offers.GetValueOrDefault(item) ?? new(), table, purse).First(p => p.Use == use);
    }

    /// <summary>
    /// Gets how a plan that's under way would go on if it were fertilised otherwise from now on. Nothing of it is kept. That takes a
    /// moment, so it's done beside the game.
    /// </summary>
    /// <param name="use">The plan.</param>
    /// <param name="feeds">How it's fertilised.</param>
    /// <param name="now">The time now.</param>
    public Func<CrossPlanned> Fed(CrossUse use, CrossFeeding feeds, DateTimeOffset now)
    {
        // The course keeps its own copy of what it's made from, so the plan itself is as it was before anyone sees it.
        var was = (use.Feeds, use.Strategy.Feeds, use.Refed);
        CrossCourse course;
        try
        {
            use.Feed(feeds);
            use.Refed = true;
            course = Course(now, [.. All]).Knowing(work.Host.Crosses.Crossed);
        }
        finally
        {
            (use.Feeds, use.Strategy.Feeds, use.Refed) = was;
        }

        var offers = OffersFor([.. All]);
        var (purse, table) = (work.Host.Gil ?? long.MaxValue, work.Host.Crosses);
        return () => course.Work([], item => offers.GetValueOrDefault(item) ?? new(), table, purse).First(p => p.Use == use);
    }

    // The wanted crops of the plans aren't among the supplies, and a plan that isn't started yet has its own on Create growing plan.
    private BrowsePrice PriceOf(uint item) => CropBook.Supplies.Contains(item) ? Prices.Of(item) : planPrices.Of(item) is { Known: true } known ? known : CropPrices.Of(item);

    // What everything costs that the plans take. The game is only asked once.
    private Dictionary<uint, SeedOffer> OffersFor(IEnumerable<CrossUse> uses) =>
        Supplies.Concat(uses.Select(u => Crops.Find(u.Target)!.Item)).Distinct().ToDictionary(item => item, item => Offer(item, Owned(item)));

    /// <summary>Starts a plan. What it may do by itself follows from how it's likely to go, until the player says something else.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="place">Where it stands among the others, from 0.</param>
    /// <param name="now">The time now.</param>
    public void Start(CrossUse use, int place, DateTimeOffset now)
    {
        List<CrossUse> uses = [.. All];
        uses.Insert(Math.Clamp(place, 0, uses.Count), use);
        Put(uses, now);
    }

    /// <summary>Gets a plan's goal for another plan after it ("Repeat plan").</summary>
    /// <param name="use">The plan.</param>
    /// <param name="now">The time now.</param>
    public CrossAim Again(CrossUse use, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(use);
        return use.Aim.Again(Crops.Find(use.Target) is { } target ? Shares(now).Free(target.Seed) : 0);
    }

    /// <summary>Has other plans, or the same ones in another order. Those that keep growing come after all others. When they're done is worked out again.</summary>
    /// <param name="uses">The plans.</param>
    /// <param name="now">The time now.</param>
    public void Put(IReadOnlyList<CrossUse> uses, DateTimeOffset now)
    {
        work.Host.Data.Crossbreeding = uses.Count == 0 ? null : [.. uses.OrderBy(u => u.Keeps)];
        foreach (var use in uses)
        {
            use.Late = null;
        }

        // What's worked out right now doesn't know of it.
        changes++;
        (basis, failedAt) = (string.Empty, default);
        harvested.RemoveAll(h => !uses.Contains(h.Use));
        Follow(now, atOnce: true);
        work.Host.Save();
    }

    /// <summary>The player says how a plan goes on whose cross keeps failing, or for which there's a better way now.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="way">The way on they chose.</param>
    /// <param name="now">The time now.</param>
    public void GoOn(CrossUse use, CrossOption way, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(way);
        if (use.Fork is { Stops: false } fork && way.Kind == CrossOnward.Same)
        {
            // It never stopped, so nothing has to be worked out again.
            fork.Seen = true;
            work.Host.Save();
            return;
        }

        CrossFork.Choose(use, way, now, new CrossProgress(use, Homes, now).Behind);
        Changed(now);
    }

    /// <summary>The player changed something about a plan.</summary>
    /// <param name="now">The time now.</param>
    public void Changed(DateTimeOffset now) => Put(All, now);
}
