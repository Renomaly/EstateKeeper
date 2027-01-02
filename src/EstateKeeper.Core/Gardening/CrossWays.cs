using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>How a player can come by a seed or a soil, apart from crossing it.</summary>
/// <param name="Owned">How many they have.</param>
/// <param name="Price">What one costs, or null when none is known to be for sale.</param>
/// <param name="Findable">Whether it can be gathered, or bought from a merchant.</param>
/// <param name="CanGather">Whether it can be gathered.</param>
public sealed record SeedOffer(int Owned = 0, long? Price = null, bool Findable = false, bool CanGather = false)
{
    /// <summary>Gets a value indicating whether the player gathers it themselves, so that it costs them nothing.</summary>
    public bool Gathers { get; private init; }

    /// <summary>Gets what it costs to get one, or null when nobody knows. What can be gathered too counts at its price, unless the player says that they gather it.</summary>
    public long? Costs => Gathers ? 0 : Price ?? (CanGather || Trade is not null ? 0 : null);

    /// <summary>Gets whether more can be had than the player has.</summary>
    public bool CanGet => Findable || Price is not null || Trade is not null;

    /// <summary>Gets what a shop takes for one instead of gil, such as "15 Allied Seals", or null when none does.</summary>
    public string? Trade { get; init; }

    /// <summary>Gets a value indicating whether the player trades something else for it, because nobody sells it for gil.</summary>
    public bool Trades => !Gathers && !CanGather && Price is null && Trade is not null;

    /// <summary>Gets a value indicating whether the player gets it themselves, and Shopping doesn't.</summary>
    public bool ByHand => Gathers || Trades;

    /// <summary>Gets the same for a plan whose seeds and soils the player gathers where that's possible, or buys.</summary>
    /// <param name="gathers">Whether they gather them.</param>
    public SeedOffer For(bool gathers) => gathers && CanGather ? this with { Gathers = true } : this;
}

/// <summary>A crop of the player's own in some beds of a patch.</summary>
/// <param name="Crop">The crop.</param>
/// <param name="Soil">The soil item it stands in, or 0 when nobody saw it.</param>
/// <param name="Beds">Its beds.</param>
/// <param name="From">When the first of them was planted, or seen when nobody knows that.</param>
/// <param name="Ready">When the last of them is ready, at the latest.</param>
public sealed record CrossStanding(int Crop, uint Soil, BedSet Beds, DateTimeOffset From, DateTimeOffset Ready);

/// <summary>A garden patch that a plan may use.</summary>
/// <param name="Home">The home it belongs to, or null for a patch the player doesn't have yet.</param>
/// <param name="Kind">Its kind. Crops in flowerpots have no neighbours, so those can't cross.</param>
/// <param name="Number">Its number in the garden (<see cref="Planter.Place"/>).</param>
/// <param name="FreeAt">When its last crop is ready, or null when it's empty.</param>
public sealed record CrossPatch(Estate? Home, PlanterKind Kind, int Number = 1, DateTimeOffset? FreeAt = null)
{
    /// <summary>
    /// Gets the player's own crops that stand there and aren't a plan's. A plan that crosses one of them can plant the free beds
    /// beside it at once ("Crops in the ground can be partners", specification approved by Renomaly, 2026-12-26).
    /// </summary>
    public IReadOnlyList<CrossStanding> Standing { get; init; } = [];

    /// <summary>Gets the number of the patch it takes the place of, or null. That one is still harvested, and nothing new goes in.</summary>
    public int? Instead { get; init; }

    /// <summary>Gets how many beds it has.</summary>
    public int Beds => Garden.BedsIn(Kind);

    /// <summary>Gets the patches of homes, as they're planted now. Nobody knows when a crop that hasn't been recognised is ready, so those patches count as free. Nor when someone else harvests a crop of theirs: until then a patch comes free the day after tomorrow at the earliest.</summary>
    /// <param name="homes">The homes.</param>
    /// <param name="now">The time now.</param>
    /// <param name="own">Whether a bed's crop is one of the plan's own, so its patch isn't taken by it.</param>
    /// <param name="stored">Whether a patch in the storeroom is one of them, because it's the plan's, or null for none.</param>
    /// <param name="pots">Whether their flowerpots are among them. Only the crops of a plan that keeps growing go in those.</param>
    public static IReadOnlyList<CrossPatch> Of(IEnumerable<Estate> homes, DateTimeOffset now, Func<Estate, Planter, Bed, bool>? own = null, Func<Estate, Planter, bool>? stored = null, bool pots = false)
    {
        ArgumentNullException.ThrowIfNull(homes);
        return
        [
            .. from home in homes
               from planter in home.Garden is not { } garden ? [] : garden.Planters.Concat(garden.Stored.Where(p => stored?.Invoke(home, p) == true))
               where pots || planter.Kind != PlanterKind.Flowerpot
               let others = planter.Beds.Where(b => own?.Invoke(home, planter, b) != true).ToList()
               let theirs = others.Exists(b => b.ByOthers) ? new DateTimeOffset(now.UtcDateTime.Date.AddDays(2), TimeSpan.Zero) : (DateTimeOffset?)null
               let ready = others.Where(b => b.Look is not (BedLook.Empty or BedLook.Dead or BedLook.Ready)).Select(b => b.ReadyAt).Append(theirs).Max()
               select new CrossPatch(home, planter.Kind, planter.Place, ready > now ? ready : null) { Standing = StandingIn(planter, others.Count == planter.Beds.Count) },
        ];
    }

    // Only when all of them are known, and the player's own: otherwise nobody can say when their beds come free.
    private static IReadOnlyList<CrossStanding> StandingIn(Planter planter, bool free)
    {
        var there = planter.Beds.FindAll(b => b.Look != BedLook.Empty);
        return !free || there.Count == 0 || !there.TrueForAll(b => b is { ByOthers: false, Growing.PotOnly: false, ReadyAt: not null, Look: BedLook.Well or BedLook.Wilting or BedLook.Ready }) ? []
            : [.. there.GroupBy(b => b.Crop).Select(g => new CrossStanding(g.Key, g.First().Soil, BedSet.Of(g.Select(b => b.Number)), g.Min(b => b.PlantedAt ?? b.ReadyAt - b.Growing!.Grows)!.Value, g.Max(b => b.ReadyAt)!.Value))];
    }
}

/// <summary>A seed, a soil or a crop that a plan needs.</summary>
/// <param name="Crop">The crop of the seed, or null for a soil.</param>
/// <param name="Item">The item.</param>
/// <param name="Need">How many it takes.</param>
/// <param name="Offer">How the player can come by it.</param>
public sealed record CrossNeed(Crop? Crop, uint Item, int Need, SeedOffer Offer)
{
    /// <summary>Gets how many of them the player has, and never more than it takes.</summary>
    public int Have => Math.Min(Need, Offer.Owned);

    /// <summary>Gets how many are to be found or bought.</summary>
    public int ToGet => Need - Have;

    /// <summary>Gets a value indicating whether nobody is known to sell what's to be bought. A plan also gets there without Fish Meal, so that never holds it up.</summary>
    public bool Missing => ToGet > 0 && Offer.Costs is null && Item != TendPlan.Fertilizer;
}

/// <summary>One of the ways to what the player wants. Saved as a number: never renumber them.</summary>
public enum CrossWayKind
{
    /// <summary>The best of cost, time and visits together.</summary>
    Balanced = 0,

    /// <summary>The player spends the least.</summary>
    Cheapest = 1,

    /// <summary>It's done the soonest.</summary>
    Fastest = 2,

    /// <summary>The market board has it today.</summary>
    Buy = 3,

    /// <summary>The player made it.</summary>
    Own = 4,
}

/// <summary>A way to what the player wants, with what it costs and when it's done.</summary>
/// <param name="Kind">What it's best at.</param>
/// <param name="Strategy">How it gets there. It crosses nothing when the crops grow from bought seeds, or are bought.</param>
/// <param name="Dates">How it's likely to go, or null for buying it.</param>
/// <param name="Needs">What it takes, without the seeds it crosses itself.</param>
/// <param name="Spend">What the player spends.</param>
/// <param name="Supplies">What the seeds and soils are worth that they have already.</param>
/// <param name="Unpriced">How many of the things to buy nobody is known to sell.</param>
/// <param name="Steps">How many steps it has until only the wanted crops are left to grow.</param>
public sealed record CrossWay(CrossWayKind Kind, CrossStrategy Strategy, CrossDates? Dates, IReadOnlyList<CrossNeed> Needs, long Spend, long Supplies, int Unpriced, int Steps)
{
    /// <summary>Gets what it costs in all: "the ways must show gil to spend and full cost" (Renomaly, 2026-12-26).</summary>
    public long Full => Spend + Supplies;

    /// <summary>Gets when its first patch is planted.</summary>
    public DateTimeOffset From => Dates?.Growths is [var first, ..] ? first.From : DateTimeOffset.MinValue;

    /// <summary>Gets how many visits to a garden it takes.</summary>
    public int Visits => (int)Math.Round(Dates?.Visits ?? 0);

    /// <summary>Gets the seeds and soils to get that can be gathered.</summary>
    public IReadOnlyList<CrossNeed> CanGather => [.. Needs.Where(n => n.ToGet > 0 && n.Offer.CanGather)];

    /// <summary>Gets how many seeds and soils are to be found or bought.</summary>
    public int ToGet => Needs.Sum(n => n.ToGet);

    /// <summary>Gets how much Fish Meal it takes. Of a plan that keeps growing, that's for a year.</summary>
    public int Meals => Needs.Where(n => n.Item == TendPlan.Fertilizer).Sum(n => n.Need);

    /// <summary>Gets a value indicating whether it can be done: everything it takes can be had.</summary>
    public bool Works => Unpriced == 0 && (Dates is not null || Kind == CrossWayKind.Buy);
}

/// <summary>What there is to choose from.</summary>
/// <param name="All">The four ways, in the order they're shown.</param>
/// <param name="Best">The one to go for, or null when none of them works or the player can't pay for any.</param>
public sealed record CrossChoice(IReadOnlyList<CrossWay> All, CrossWay? Best)
{
    /// <summary>Gets what a day less is worth, in gil.</summary>
    public double Day { get; init; }

    /// <summary>Gets how much gil the player had.</summary>
    public long Purse { get; init; } = long.MaxValue;

    /// <summary>Gets how much of it they want to spend at the most, or null when they didn't say.</summary>
    public long? Limit { get; init; }

    /// <summary>Gets how the player had them fertilise (<see cref="CrossAsking.Feeds"/>).</summary>
    public CrossFeeding Feeds { get; init; }

    /// <summary>Gets each way that's really another one, with what else the same way is best at: often the balanced way is the cheapest too, and it's shown once.</summary>
    public IReadOnlyList<(CrossWay Way, IReadOnlyList<CrossWayKind> Also)> Shown =>
    [
        .. from way in All
           group way by way.Kind == CrossWayKind.Buy ? string.Empty : way.Strategy.Key into same
           select (same.First(), (IReadOnlyList<CrossWayKind>)[.. same.Skip(1).Select(w => w.Kind)]),
    ];

    /// <summary>Gets a value indicating whether two ways come to the same plan.</summary>
    /// <param name="one">One way.</param>
    /// <param name="other">The other.</param>
    public static bool Same(CrossWay? one, CrossWay? other) =>
        one is not null && other is not null && (one.Kind == CrossWayKind.Buy) == (other.Kind == CrossWayKind.Buy) && one.Strategy.Key == other.Strategy.Key;

    /// <summary>Gets one of the ways.</summary>
    /// <param name="kind">Which one.</param>
    public CrossWay this[CrossWayKind kind] => All.First(w => w.Kind == kind);
}

/// <summary>What the ways to a crop follow from.</summary>
/// <param name="Table">What crosses give.</param>
/// <param name="Aim">What the player wants.</param>
/// <param name="Patches">The patches it may use, after what other plans still grow there.</param>
/// <param name="Stand">What there is to start from, without the seeds that other plans need.</param>
/// <param name="Offers">What a seed, a soil or a crop costs, and how many of them no other plan needs.</param>
/// <param name="Odds">How often a cross gives a crop.</param>
public sealed record CrossAsking(CrossTable Table, CrossAim Aim, IReadOnlyList<CrossPatch> Patches, CrossStand Stand, Func<uint, SeedOffer> Offers, CrossOdds Odds)
{
    /// <summary>Gets how much gil the player has.</summary>
    public long Purse { get; init; } = long.MaxValue;

    /// <summary>Gets how much of it they want to spend at the most, or null when they didn't say.</summary>
    public long? Limit { get; init; }

    /// <summary>Gets how the player has it fertilise.</summary>
    public CrossFeeding Feeds { get; init; }

    /// <summary>Gets how much gil there is for it.</summary>
    public long Gil => Math.Min(Purse, Limit ?? long.MaxValue);
}

/// <summary>
/// Finds the ways to what a player wants and weighs them. Every way is a strategy that's played through, so all of them
/// come from the same calculation: which pairs to cross and in which soil and layout, which gardens to use, how many seeds
/// to start with and how many of the last crop to buy.
/// </summary>
public static class CrossWays
{
    /// <summary>What a visit to a garden is worth, in gil.</summary>
    public const double VisitWorth = 1000;

    /// <summary>A day is worth this part of what the cheapest way saves on each of its days against buying.</summary>
    public const double DayShare = 0.25;

    /// <summary>What a day is worth at the least, in gil, even to the cheapest way.</summary>
    public const double LeastDay = 50;

    // Nobody sees the difference between two figures that are closer than this.
    private const double AboutTheSame = 1.005;

    // To the cheapest way to keep growing, the crops are worth this part of what they cost to buy.
    private const double CheapShare = DayShare / 4;

    /// <summary>Gets the four ways, and the one to go for.</summary>
    /// <param name="asking">What they follow from.</param>
    public static CrossChoice Of(CrossAsking asking)
    {
        ArgumentNullException.ThrowIfNull(asking);
        return Of(new CrossSearch(asking));
    }

    /// <summary>Gets the four ways, and the one to go for, by a search of one's own.</summary>
    /// <param name="search">The search.</param>
    public static CrossChoice Of(CrossSearch search)
    {
        ArgumentNullException.ThrowIfNull(search);
        var asking = search.Asking;
        if (asking.Aim.Keeps)
        {
            return Keeping(search);
        }

        var buy = Buying(asking);
        bool Payable(CrossRated way) => Math.Round(way.Spend) <= asking.Gil;
        if (search.Best(Costs) is not { } cheapest)
        {
            return new([buy], buy.Works && buy.Spend <= asking.Gil ? buy : null) { Purse = asking.Purse, Limit = asking.Limit, Feeds = asking.Feeds };
        }

        var day = Day(cheapest, buy);
        double Weighed(CrossRated way) => Score(way.Spend, way.Days, way.Visits, day);
        static double Days(CrossRated way) => way.Days + (way.Spend * 1e-9);

        // What a day is worth to the balanced way follows from the one that spends the least, however long that takes.
        static double Costs(CrossRated way) => (way.Spend * (1 + (way.Days / 250))) + (way.Days * 0.01);
        search.Best(Days);
        var balanced = search.Best(Weighed) ?? cheapest;

        // What's found for one of them can be good for another too.
        (cheapest, var fastest) = (search.Among(Costs) ?? cheapest, search.Among(Days) ?? cheapest);
        day = Day(cheapest, buy);
        balanced = search.Among(Weighed) ?? balanced;

        // What the player can't pay for is never the one to go for.
        if (!Payable(balanced))
        {
            search.Best(w => Payable(w) ? Weighed(w) : 1e12 + w.Spend);
            balanced = search.Among(w => Payable(w) ? Weighed(w) : 1e12 + w.Spend) is { } less && Payable(less) ? less : balanced;
        }

        // Of ways that are about as good, each is the one that grows from what the player has.
        balanced = search.FromBags(balanced, Weighed, w => Payable(w) || !Payable(balanced));

        fastest = search.FromBags(fastest, Days);

        // The cheapest way that's shown doesn't take weeks longer for a few gil, though. None of the others that grow costs less:
        // where nothing saves as much as a gil, it's the one of them that does.
        static double Cheaper(CrossRated way) => Cheap(way.Spend, way.Days);
        var least = fastest.Spend < balanced.Spend ? fastest : balanced;
        bool Saves(CrossRated way) => way.Spend <= least.Spend - 1;
        search.Best(Cheaper);
        cheapest = search.Among(w => Saves(w) ? Cheaper(w) : double.PositiveInfinity) is { } saving && Saves(saving) ? search.FromBags(saving, Cheaper, Saves) : least;
        var grown = search.Whole(balanced.Strategy, CrossWayKind.Balanced);
        var best = buy.Works && buy.Spend <= asking.Gil && !(Payable(balanced) && Weighed(balanced) < buy.Spend) ? buy : Payable(balanced) ? grown : null;
        return new([grown!, search.Whole(cheapest.Strategy, CrossWayKind.Cheapest)!, search.Whole(fastest.Strategy, CrossWayKind.Fastest)!, buy], best) { Day = day, Purse = asking.Purse, Limit = asking.Limit, Feeds = asking.Feeds };
    }

    /// <summary>
    /// Gets what a plan that keeps growing gains in a day, as a number that's the lower the more it is. So quick and dear ways
    /// can be held against slow and cheap ones, however long their first harvest takes. Where nothing is gained, it's the cheapest that
    /// counts, and the quicker one of two that cost about the same.
    /// </summary>
    /// <param name="worth">What <see cref="CrossFlow.Batch"/> of them are worth to the player.</param>
    /// <param name="costs">What they cost.</param>
    /// <param name="days">How many days they take.</param>
    public static double Gain(double worth, double costs, double days) => worth > costs ? (costs - worth) / days : (costs - worth) * (1 + (days / 50));

    /// <summary>Gets what a way to keep growing is weighed by, when it's to be one of the three. The lowest one is the best.</summary>
    /// <param name="kind">Which one.</param>
    /// <param name="buy">What <see cref="CrossFlow.Batch"/> of what's wanted cost to buy, or 0 when nobody sells them.</param>
    /// <param name="way">The way.</param>
    internal static double Keeping(CrossWayKind kind, double buy, CrossRated way) => kind switch
    {
        CrossWayKind.Cheapest => Gain(CheapShare * buy, way.Spend, way.Days),
        CrossWayKind.Fastest => way.Days + (way.Spend * 1e-9),
        _ => Gain(DayShare * buy, way.Spend + (way.Visits * VisitWorth), way.Days),
    };

    // The ways to keep growing. Buying is none of them, but it says what the crops are worth.
    private static CrossChoice Keeping(CrossSearch search)
    {
        var asking = search.Asking;
        var buy = Buying(asking) is { Works: true } offer ? offer.Spend : 0;
        bool Payable(CrossRated way) => Math.Round(way.Flow!.Monthly) <= asking.Gil;
        double Weighed(CrossRated way) => Keeping(CrossWayKind.Balanced, buy, way);
        double Costs(CrossRated way) => Keeping(CrossWayKind.Cheapest, buy, way);
        if (search.Best(Weighed) is not { } balanced)
        {
            return new([], null) { Purse = asking.Purse, Limit = asking.Limit, Feeds = asking.Feeds };
        }

        // More of them may cost more, but not more than they're worth, or than twice as much.
        var most = Math.Max(DayShare * buy, 2 * balanced.Spend);
        double Days(CrossRated way) => way.Spend <= most ? way.Days + (way.Spend * 1e-9) : 1e6 + way.Spend;
        search.Best(Costs);
        search.Best(Days);
        balanced = search.Among(Weighed) ?? balanced;
        if (!Payable(balanced))
        {
            double Within(CrossRated way) => Payable(way) ? Weighed(way) : 1e12 + way.Flow!.Monthly;
            search.Best(Within);
            balanced = search.Among(Within) is { } less && Payable(less) ? less : balanced;
        }

        // Of ways that are about as good, each is the one that grows from what the player has.
        balanced = search.FromBags(balanced, Weighed, w => Payable(w) || !Payable(balanced));

        // The cheapest way is no dearer than the balanced one, and the quickest one gives no fewer.
        double Cheaper(CrossRated way) => way.Flow!.Each <= balanced.Flow!.Each ? Costs(way) : double.PositiveInfinity;
        double Quicker(CrossRated way) => way.Flow!.Weekly >= balanced.Flow!.Weekly ? Days(way) : double.PositiveInfinity;
        var cheapest = search.FromBags(search.Among(Cheaper) ?? balanced, Costs, w => w.Flow!.Each <= balanced.Flow!.Each * AboutTheSame);
        cheapest = cheapest.Flow!.Each > balanced.Flow!.Each ? balanced : cheapest;
        var fastest = search.FromBags(search.Among(Quicker) ?? balanced, Days, w => w.Flow!.Weekly >= balanced.Flow!.Weekly / AboutTheSame);
        var grown = search.Whole(balanced.Strategy, CrossWayKind.Balanced)!;
        return new([grown, search.Whole(cheapest.Strategy, CrossWayKind.Cheapest)!, search.Whole(fastest.Strategy, CrossWayKind.Fastest)!], Payable(balanced) ? grown : null) { Purse = asking.Purse, Limit = asking.Limit, Feeds = asking.Feeds };
    }

    /// <summary>Gets what a way costs with its days and visits counted as gil. The lowest one is recommended.</summary>
    /// <param name="spend">What the player spends.</param>
    /// <param name="days">How many days it takes.</param>
    /// <param name="visits">How many visits.</param>
    /// <param name="day">What a day is worth.</param>
    public static double Score(double spend, double days, double visits, double day) => spend + (days * day) + (visits * VisitWorth);

    /// <summary>
    /// Gets what the cheapest way is the lowest in. A day adds a 250th of what's spent, so of ways that cost about
    /// the same it's the quick one, and none takes a month longer to save a tenth. It adds no less than <see cref="LeastDay"/>:
    /// where the player has nearly everything, no way takes weeks longer to save a few gil.
    /// </summary>
    /// <param name="spend">What the player spends.</param>
    /// <param name="days">How many days it takes.</param>
    public static double Cheap(double spend, double days) => spend + (days * Math.Max(spend / 250, LeastDay));

    /// <summary>Plays a strategy with luck, and gets it as a way with its costs and dates, or null when it doesn't get there.</summary>
    /// <param name="asking">What it follows from.</param>
    /// <param name="strategy">The strategy.</param>
    /// <param name="kind">What it's called.</param>
    public static CrossWay? Of(CrossAsking asking, CrossStrategy strategy, CrossWayKind kind = CrossWayKind.Own) => new CrossSearch(asking).Whole(strategy, kind);

    /// <summary>Gets buying all of it.</summary>
    /// <param name="asking">What it follows from.</param>
    public static CrossWay Buying(CrossAsking asking)
    {
        ArgumentNullException.ThrowIfNull(asking);
        var crop = Crops.Find(asking.Aim.Target)!;
        var left = asking.Aim.Keeps ? CrossFlow.Batch : Math.Max(0, asking.Aim.Wanted - asking.Stand.Grown);
        var offer = asking.Offers(asking.Aim.Crops ? crop.Item : crop.Seed) with { Owned = 0 };
        return new(CrossWayKind.Buy, new() { BuysLast = left }, null, [new(asking.Aim.Crops ? null : crop, asking.Aim.Crops ? crop.Item : crop.Seed, left, offer)], (offer.Price ?? 0) * left, 0, offer.Price is null ? 1 : 0, 0);
    }

    // Without a price to hold it against, a day counts as much as a visit.
    private static double Day(CrossRated cheapest, CrossWay buy) =>
        buy.Works && buy.Spend > cheapest.Spend ? DayShare * (buy.Spend - cheapest.Spend) / Math.Max(1, cheapest.Days) : VisitWorth;
}

/// <summary>A strategy and how it goes.</summary>
/// <param name="Strategy">The strategy.</param>
/// <param name="Spend">What the player spends.</param>
/// <param name="Days">How many days it takes.</param>
/// <param name="Visits">How many visits to a garden.</param>
public sealed record CrossRated(CrossStrategy Strategy, double Spend, double Days, double Visits)
{
    /// <summary>Gets how a plan that keeps growing goes on, or null for one that ends. The rest is for as many as <see cref="CrossFlow.Batch"/> then.</summary>
    public CrossFlow? Flow { get; init; }

    /// <summary>Gets when its last harvest is, or the first one of a plan that keeps growing.</summary>
    public DateTimeOffset At { get; init; }

    /// <summary>Gets a strategy with how it's likely to go.</summary>
    /// <param name="strategy">The strategy.</param>
    /// <param name="dates">How it goes.</param>
    internal static CrossRated Of(CrossStrategy strategy, CrossDates dates) => new(strategy, dates.Spend, dates.Days, dates.Visits) { Flow = dates.Flow, At = dates.Middle };
}

/// <summary>
/// Looks for the strategy that's best at something. It begins with the routes that are cheapest when a bed's day costs
/// nothing, a little or a lot, and changes one thing after another for as long as that makes it better.
/// </summary>
/// <param name="asking">What the ways follow from.</param>
public sealed class CrossSearch(CrossAsking asking)
{
    // What a bed's day costs, in gil, to find routes from the slow and cheap to the fast and dear.
    private static readonly double[] BedDays = [0, 60, 250, 900, 3000, 12000];

    // How many of the best routes are changed once more with luck, how often each change is tried out, and how many of those
    // are tried out thoroughly.
    private const int Polishes = 2, QuickTries = 24, Finalists = 6;

    // How many pairs are worth a try for a crop that it bought until then.
    private const int FewPairs = 2;

    // For how much a way that grows from what the player has may score worse, which is about what luck moves it by, how many of
    // them are tried out, and how many seeds are enough not to go for more.
    private const double AboutAsGood = 0.03;
    private const int Exchanges = 6, SecondFrom = 12, SecondTo = 12, APatch = 8;

    private readonly Dictionary<string, CrossRated?> rated = [];
    private readonly Dictionary<(string, int), CrossRated?> lucky = [];

    // What it looked up or worked out once and needs again: what an item costs, the pairs that give a crop, the strategies it
    // begins with, and those beside one that differ from it in a single thing.
    private readonly Dictionary<uint, SeedOffer> offers = [];
    private readonly Dictionary<int, Cross[]> crosses = [];
    private readonly Dictionary<CrossStrategy, CrossRated[]> near = new(ReferenceEqualityComparer.Instance);
    private readonly CrossOutlook.Bench bench = new();
    private CrossRated[]? begins;
    private (uint Item, long Costs)[]? soils;

    // Nobody is sent for Allied Seals when gil would do: seeds that only come for those are for whoever wants that very crop.
    private readonly Dictionary<int, SeedOffer> seeds = Crops.All.ToDictionary(c => c.Id, c => OfferOf(asking, c.Seed) is { Trades: true } offer && c.Id != asking.Aim.Target ? offer with { Trade = null } : OfferOf(asking, c.Seed));
    private Worths[]? values;

    // What one seed of a crop comes to, and the pair that gives it, or null when it's bought.
    private sealed record Made(double Costs, CrossRule? Rule);

    // The same for every crop, when a bed's day has a price, and the pairs that give a crop for the least then.
    private sealed class Worths(double bedDay)
    {
        public double BedDay => bedDay;

        public Dictionary<int, Made> Of { get; } = [];

        public Dictionary<int, CrossRule[]> Pairs { get; } = [];
    }

    // A pair that gives a crop: whether that's one of the two itself, how many days the slower one grows, and how many seeds a bed
    // gives in each of the soils.
    private sealed record Cross(CrossPair Pair, bool Loops, double Days, double[] Gives);

    // What the player has goes into the first weeks of a plan that keeps growing, and doesn't make it any cheaper.
    private static SeedOffer OfferOf(CrossAsking asking, uint item) => asking.Aim.Keeps ? asking.Offers(item) with { Owned = 0 } : asking.Offers(item);

    /// <summary>Gets how many of the pairs that give a crop are worth a try. A plan that keeps growing takes longer to play, so it looks at fewer.</summary>
    public int Pairs { get; init; } = asking.Aim.Keeps ? 8 : 12;

    /// <summary>Gets from how many beginnings to look.</summary>
    public int Beginnings { get; init; } = asking.Aim.Keeps ? 20 : 60;

    /// <summary>Gets how many of the best ways are tried out with luck, and how often each.</summary>
    public IReadOnlyList<(int Ways, int Tries)> Rounds { get; init; } = asking.Aim.Keeps ? [(100, 40), (20, 120), (6, CrossOutlook.Tries)] : [(200, 40), (40, 120), (8, CrossOutlook.Tries)];

    /// <summary>Gets in which ways a patch may be planted again that's planted by turns. The first one is where it begins.</summary>
    public IReadOnlyList<CrossPace> Paces { get; init; } = [CrossPace.Each, CrossPace.Halves, CrossPace.Whole];

    /// <summary>Gets what it looks for ways to.</summary>
    public CrossAsking Asking => asking;

    /// <summary>Gets how many strategies were played.</summary>
    public int Played => rated.Count;

    /// <summary>Gets all that were played and that get there.</summary>
    public IEnumerable<CrossRated> All => rated.Values.OfType<CrossRated>();

    private Worths[] Values => values ??= [.. BedDays.Select(Worth)];

    // No more than one for each bed is kept on the way: with more than that the crops come in a few large harvests, and the first of them late.
    private int AtMost => asking.Patches.Sum(p => p.Beds);

    // How many patches there are that can cross.
    private int CrossedIn => asking.Patches.Count(p => p.Kind != PlanterKind.Flowerpot);

    /// <summary>Gets the strategy that's best at something, or null when there's no way at all.</summary>
    /// <param name="score">What it's to be low in.</param>
    /// <param name="only">Which strategies are looked for, or null for all. The others only lead to them, and one of those is what's found when there's none.</param>
    public CrossRated? Best(Func<CrossRated, double> score, Func<CrossStrategy, bool>? only = null)
    {
        ArgumentNullException.ThrowIfNull(score);
        Dictionary<CrossStrategy, bool> looked = new(ReferenceEqualityComparer.Instance);
        bool Counts(CrossRated way) => only is null || (looked.TryGetValue(way.Strategy, out var counts) ? counts : looked[way.Strategy] = only(way.Strategy));
        double Score(CrossRated way) => Counts(way) ? score(way) : double.PositiveInfinity;
        begins ??= [.. First().Select(Rate).OfType<CrossRated>()];

        // Each strategy is only played once with average harvests, so it's always the same object.
        var ways = begins.Concat(All).Distinct(ReferenceEqualityComparer.Instance).Cast<CrossRated>().OrderBy(Score).ToList();
        HashSet<CrossRated> passed = new(ReferenceEqualityComparer.Instance);
        foreach (var begin in ways.DistinctBy(RouteOf).Take(Beginnings).ToList())
        {
            // From one that it has come by before, it would go the same way again.
            for (var at = begin; at is not null && passed.Add(at);)
            {
                var next = RatedBeside(at.Strategy).MinBy(Score);
                at = next is not null && Score(next) < Score(at) - 1e-6 ? next : null;
            }
        }

        // Average harvests flatter some ways by a seed that just makes it, so the best ones are tried out with luck, and
        // the fewer are left the more often.
        var left = All.OrderBy(Score).ToList();
        for (var round = 0; round < Rounds.Count; round++)
        {
            // Those that aren't looked for come last, and no more of them are tried out than the next round has room for.
            var ((count, tries), room) = (Rounds[round], round + 1 < Rounds.Count ? Rounds[round + 1].Ways : int.MaxValue);
            List<CrossRated> stay = [];
            foreach (var way in left.Take(count).TakeWhile(w => stay.Count < room || Counts(w)))
            {
                if (Tried(way.Strategy, tries) is { } tried)
                {
                    stay.Add(tried);
                }
            }

            left = [.. stay.OrderBy(Score)];
        }

        // Average harvests mislead about some ways by a few parts in a hundred. So the best ones are changed a thing at a time
        // once more, now with luck, and what comes out best is tried out thoroughly.
        var best = left.FirstOrDefault();
        foreach (var way in left.DistinctBy(RouteOf).Take(Polishes).ToList())
        {
            var at = way.Strategy;
            var beside = Beside(at).ToList();
            while (beside.MinBy(Quick) is { } next && Quick(next) < Quick(at) - 1)
            {
                at = next;
                beside = [.. Beside(at)];
            }

            foreach (var tried in beside.Append(at).DistinctBy(s => s.Key).OrderBy(Quick).Take(Finalists).ToList().Select(s => Tried(s, CrossOutlook.Tries)).OfType<CrossRated>())
            {
                best = Score(tried) < Score(best!) - 1e-6 ? tried : best;
            }
        }

        return best;

        static string RouteOf(CrossRated way) => string.Join(" ", way.Strategy.Crosses.OrderBy(c => c.Key).Select(c => $"{c.Key}:{c.Value.One}+{c.Value.Other}"));

        double Quick(CrossStrategy strategy) =>
            Rate(strategy) is { } average && Score(average) < double.PositiveInfinity && Tried(strategy, QuickTries) is { } way ? Score(way) : double.PositiveInfinity;
    }

    /// <summary>Gets the best of all that were tried out thoroughly, whatever they were found for.</summary>
    /// <param name="score">What it's to be low in.</param>
    internal CrossRated? Among(Func<CrossRated, double> score) => lucky.Where(w => w.Key.Item2 == CrossOutlook.Tries).Select(w => w.Value).OfType<CrossRated>().MinBy(score);

    /// <summary>
    /// Gets a way that's about as good as one and grows from more of the seeds that the player has, or that one itself. What's
    /// gathered costs as little as what's in the bags, and to a plan that keeps growing the bags make nothing cheaper, so
    /// the figures alone would send the player for other seeds than those they have.
    /// </summary>
    /// <param name="best">The best way.</param>
    /// <param name="score">What it's the lowest in.</param>
    /// <param name="allowed">Which ways can take its place, or null for all.</param>
    internal CrossRated FromBags(CrossRated best, Func<CrossRated, double> score, Func<CrossRated, bool>? allowed = null)
    {
        ArgumentNullException.ThrowIfNull(best);
        ArgumentNullException.ThrowIfNull(score);
        var (most, dearest) = (score(best) + (Math.Abs(score(best)) * AboutAsGood), (best.Spend * 1.05) + 500);
        bool Good(CrossRated way) => way.Spend <= dearest && score(way) <= most && allowed?.Invoke(way) != false;
        for (var at = best; ;)
        {
            var less = Lacking(at.Strategy) - 0.01;

            // Those that are clearly worse with average harvests already would only take the places of ones that do as well.
            var plain = Rate(at.Strategy) is { } average ? score(average) : most;
            var near = Math.Max(plain, most) + (Math.Abs(plain) * 2 * AboutAsGood);

            // Two crosses that take the same seed share its beds. So changing one alone can look worse where changing both is as
            // good (Renomaly's Mirror Apples and Old World Figs, 2027-01-03).
            var once = Exchanged(at.Strategy).DistinctBy(s => s.Key).Select(s => (Strategy: s, Lacks: Lacking(s))).Where(s => s.Lacks < less).OrderBy(s => s.Lacks).ToList();
            var twice = once.Take(SecondFrom).SelectMany(s => Exchanged(s.Strategy).DistinctBy(t => t.Key).Select(t => (Strategy: t, Lacks: Lacking(t))).Where(t => t.Lacks < s.Lacks - 0.01).OrderBy(t => t.Lacks).Take(SecondTo));
            var next = once.Concat(twice)
                .DistinctBy(s => s.Strategy.Key)
                .Where(s => Rate(s.Strategy) is { } way && score(way) <= near)
                .OrderBy(s => s.Lacks)
                .ThenBy(s => score(Rate(s.Strategy)!))
                .Take(Exchanges)
                .Select(s => Tried(s.Strategy, CrossOutlook.Tries))
                .OfType<CrossRated>()
                .FirstOrDefault(Good);
            if (next is null)
            {
                return at;
            }

            at = next;
        }
    }

    // How many kinds of seeds the player has to get for a strategy, less half a one for each that they have, so one they'd go for
    // is never added to use up another. Some of a patch's worth count for a part.
    private double Lacking(CrossStrategy strategy) =>
        strategy.Crosses.Values.SelectMany(r => new[] { r.One, r.Other }).Distinct().Where(c => !strategy.Crosses.ContainsKey(c)).Sum(c => (1.5 * Lacks(c)) - 0.5);

    private double Lacks(int crop) => 1 - (Math.Min(APatch, asking.Offers(Crops.Find(crop)!.Seed).Owned) / (double)APatch);

    // The strategies with something else in one place that the player has seeds of, or that's crossed from such seeds.
    private IEnumerable<CrossStrategy> Exchanged(CrossStrategy strategy)
    {
        foreach (var (crop, rule) in strategy.Crosses)
        {
            foreach (var pair in CrossesFor(crop).Where(c => !c.Loops).Select(c => c.Pair))
            {
                // One of the two stays, in its place.
                foreach (var (from, to, first) in new[] { (rule.One, Partner(pair, rule.Other), true), (rule.Other, Partner(pair, rule.One), false) })
                {
                    if (to == 0 || to == from || to == crop)
                    {
                        continue;
                    }

                    var changed = strategy.Copy();
                    var next = changed.Crosses[crop];
                    (next.One, next.Other, next.Gives) = (first ? to : rule.One, first ? rule.Other : to, [.. pair.Gives]);
                    if (Lacks(to) < 1 || strategy.Crosses.ContainsKey(to))
                    {
                        if (Finish(changed.Copy(), null) is { } done)
                        {
                            yield return done;
                        }
                    }
                    else
                    {
                        foreach (var made in CrossesFor(to).Where(c => !c.Loops && Lacks(c.Pair.One) + Lacks(c.Pair.Other) < 2).OrderBy(c => Lacks(c.Pair.One) + Lacks(c.Pair.Other)).ThenBy(c => c.Days).Take(Exchanges))
                        {
                            var crossed = changed.Copy();
                            var own = strategy.Crosses.TryGetValue(from, out var was) ? was.Copy() : new() { Soil = rule.Soil, Pace = Paces[0] };
                            (own.One, own.Other, own.Gives) = (made.Pair.One, made.Pair.Other, [.. made.Pair.Gives]);
                            crossed.Crosses[to] = own;
                            if (Finish(crossed, null) is { } done)
                            {
                                yield return done;
                            }
                        }
                    }
                }
            }
        }

        static int Partner(CrossPair pair, int of) => pair.One == of ? pair.Other : pair.Other == of ? pair.One : 0;
    }

    /// <summary>Plays a strategy so often with luck, and gets how it goes on average. Null when it doesn't get there.</summary>
    /// <param name="strategy">The strategy.</param>
    /// <param name="tries">How often.</param>
    public CrossRated? Tried(CrossStrategy strategy, int tries)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        if (lucky.TryGetValue((strategy.Key, tries), out var known))
        {
            return known;
        }

        var outlook = Figures(strategy);
        return lucky[(strategy.Key, tries)] = outlook.Dates(StandOf(strategy), tries, t => Spend(strategy, t, out _)) is { } dates ? CrossRated.Of(strategy, dates) : null;
    }

    /// <summary>Plays a strategy with average harvests, or gets how it went before. Null when it doesn't get there, or takes something nobody sells.</summary>
    /// <param name="strategy">The strategy.</param>
    public CrossRated? Rate(CrossStrategy strategy)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        var key = strategy.Key;
        if (rated.TryGetValue(key, out var known))
        {
            return known;
        }

        CrossRated? found = null;
        if ((asking.Aim.Crops || strategy.Crosses.ContainsKey(asking.Aim.Target)) && strategy.BuysLast < Math.Max(1, asking.Aim.Wanted - asking.Stand.Grown))
        {
            var outlook = Figures(strategy);
            var unpriced = false;
            if (outlook.Dates(StandOf(strategy), 0, t => Spend(strategy, t, out unpriced)) is { } dates && !unpriced)
            {
                found = CrossRated.Of(strategy, dates);
            }
        }

        return rated[key] = found;
    }

    /// <summary>Plays a strategy with luck, and gets it with all it takes, or null when it doesn't get there.</summary>
    /// <param name="strategy">The strategy.</param>
    /// <param name="kind">What it's best at.</param>
    /// <param name="spend">What one go at it costs in all, for a plan that has begun, or null for what's still to be spent.</param>
    /// <param name="tries">How often it's played.</param>
    public CrossWay? Whole(CrossStrategy strategy, CrossWayKind kind, Func<CrossTakes, double>? spend = null, int tries = CrossOutlook.Tries)
    {
        ArgumentNullException.ThrowIfNull(strategy);

        // What it says of one that keeps growing holds for a whole year.
        CrossOutlook outlook = new(asking.Aim, strategy, asking.Patches, asking.Odds, bench) { Goes = Year };
        if (outlook.Dates(StandOf(strategy), tries, spend ?? (t => Spend(strategy, t, out _))) is not { } dates)
        {
            return null;
        }

        var needs = outlook.Needs(dates.Growths, c => seeds[c], asking.Offers, strategy.Starts);
        var crop = Crops.Find(asking.Aim.Target)!;
        if (strategy.BuysLast > 0)
        {
            var item = asking.Aim.Crops ? crop.Item : crop.Seed;
            needs = [.. needs, new(asking.Aim.Crops ? null : crop, item, strategy.BuysLast, asking.Offers(item) with { Owned = 0 })];
        }

        // Seeds that are crossed on the way may be in the bags already.
        var own = outlook.Uses(dates.Growths).Sum(u => Math.Min(u.Value, asking.Stand.Seeds(u.Key)) * (seeds[u.Key].Price ?? 0));
        CrossSteps steps = new();
        var last = asking.Aim.Keeps ? 0 : dates.Growths.Where(g => !g.Grows).Select(g => steps.Next(g).Step).DefaultIfEmpty(1).Max();
        return new(kind, strategy, dates, needs, (long)Math.Round(dates.Spend), needs.Sum(n => n.Have * (n.Offer.Price ?? 0)) + own, needs.Count(n => n.Missing), last);
    }

    private static readonly TimeSpan Year = TimeSpan.FromDays(364);

    // To find the best one, half a year of a plan that keeps growing is enough. But a cross that takes its own seeds can live off
    // those in the bags for that long and then run out of them, so it's played for the whole year that the page tells of.
    private CrossOutlook Figures(CrossStrategy strategy) =>
        asking.Aim.Keeps && strategy.Crosses.Any(c => c.Value.One == c.Key || c.Value.Other == c.Key)
            ? new(asking.Aim, strategy, asking.Patches, asking.Odds, bench) { OnlyFigures = true, Goes = Year }
            : new(asking.Aim, strategy, asking.Patches, asking.Odds, bench) { OnlyFigures = true };

    // Gets those of the strategies beside one that get there, played with average harvests.
    private CrossRated[] RatedBeside(CrossStrategy strategy) =>
        near.TryGetValue(strategy, out var known) ? known : near[strategy] = [.. Beside(strategy).Select(Rate).OfType<CrossRated>()];

    /// <summary>Gets a strategy with every cross in Grade 3, or null when they all are or when nobody sells it.</summary>
    /// <param name="strategy">The strategy.</param>
    public CrossStrategy? InBestSoil(CrossStrategy strategy)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        if (Offer(Soils.Best.Item).Costs is null || strategy.Crosses.Values.All(r => r.Soil == Soils.Best.Item))
        {
            return null;
        }

        var better = strategy.Copy();
        foreach (var rule in better.Crosses.Values)
        {
            rule.Soil = Soils.Best.Item;
        }

        return better;
    }

    /// <summary>Gets every strategy that differs from one in a single thing.</summary>
    /// <param name="strategy">The strategy.</param>
    public IEnumerable<CrossStrategy> Beside(CrossStrategy strategy)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        foreach (var (crop, rule) in strategy.Crosses)
        {
            foreach (var soil in SoilsToCross.Where(s => s.Item != rule.Soil))
            {
                yield return With(crop, r => r.Soil = soil.Item);
            }

            foreach (var layout in Enum.GetValues<CrossLayout>().Where(l => l != rule.Layout))
            {
                yield return With(crop, r => r.Layout = layout);
            }

            foreach (var pace in Paces.Where(p => rule.Layout == CrossLayout.ByTurns && p != rule.Pace))
            {
                yield return With(crop, r => r.Pace = pace);
            }

            yield return With(crop, r => r.Temporary = !r.Temporary);
            foreach (var values in Values)
            {
                foreach (var other in PairsFor(crop, values, Pairs))
                {
                    if (!rule.Crosses(other.One, other.Other))
                    {
                        var changed = strategy.Copy();
                        var next = other.Copy();
                        (next.Layout, next.Temporary, next.Pace) = (rule.Layout, rule.Temporary, rule.Pace);
                        changed.Crosses[crop] = next;
                        if (Finish(changed, values) is { } done)
                        {
                            yield return done;
                        }
                    }
                }
            }

            if (crop != asking.Aim.Target && seeds[crop].CanGet)
            {
                var bought = strategy.Copy();
                bought.Crosses.Remove(crop);
                if (Finish(bought, null) is { } done)
                {
                    yield return done;
                }
            }

            // Seeds to start with, of what's crossed on the way or gives itself back.
            if ((crop != asking.Aim.Target || rule.One == crop || rule.Other == crop) && seeds[crop].CanGet)
            {
                foreach (var count in new[] { 0, 1, 2, 3, 4, 5, 8 }.Where(n => n != strategy.Starts.GetValueOrDefault(crop)))
                {
                    var starts = strategy.Copy();
                    starts.Starts[crop] = count;
                    yield return starts;
                }
            }
        }

        // Crossing what it buys.
        foreach (var crop in strategy.Crosses.Values.SelectMany(r => new[] { r.One, r.Other }).Append(asking.Aim.Target).Distinct().Where(c => !strategy.Crosses.ContainsKey(c)).ToList())
        {
            foreach (var values in Values)
            {
                foreach (var rule in PairsFor(crop, values, FewPairs))
                {
                    var crossed = strategy.Copy();
                    crossed.Crosses[crop] = rule.Copy();
                    if (Finish(crossed, values) is { } done)
                    {
                        yield return done;
                    }
                }
            }
        }

        var homes = asking.Patches.Where(p => p.Home is not null).Select(p => p.Home!.Id).Distinct().ToList();
        foreach (var home in homes.Count > 1 ? homes : [])
        {
            var used = strategy.Homes.Count == 0 ? homes : strategy.Homes;
            List<Guid> others = used.Contains(home) ? [.. used.Where(h => h != home)] : [.. used, home];
            if (others.Count > 0)
            {
                var elsewhere = strategy.Copy();
                elsewhere.Homes = others.Count == homes.Count ? [] : others;
                yield return elsewhere;
            }
        }

        // How many it keeps on the way, and which patches do nothing but grow them.
        if (asking.Aim.Keeps && strategy.Crosses.ContainsKey(asking.Aim.Target))
        {
            foreach (var ahead in new[] { strategy.Ahead / 2, strategy.Ahead - 4, strategy.Ahead - 1, strategy.Ahead + 1, strategy.Ahead + 4 }.Distinct().Where(n => n > 0 && n <= AtMost && n != strategy.Ahead))
            {
                var changed = strategy.Copy();
                changed.Ahead = ahead;
                yield return changed;
            }

            foreach (var fields in new[] { strategy.Fields - 1, strategy.Fields + 1 }.Where(n => asking.Aim.Crops && n >= 0 && n < CrossedIn))
            {
                var changed = strategy.Copy();
                changed.Fields = fields;
                yield return changed;
            }
        }

        var target = Crops.Find(asking.Aim.Target)!;
        if (!asking.Aim.Keeps && asking.Offers(asking.Aim.Crops ? target.Item : target.Seed).Price is not null)
        {
            // Where buying is the better way anyhow, one that grows still grows at least half of them.
            var most = asking.Aim.Wanted / 2;
            foreach (var last in new[] { 0, 1, strategy.BuysLast - 1, strategy.BuysLast + 1, strategy.BuysLast + 3, most }.Distinct().Where(n => n >= 0 && n <= most && n != strategy.BuysLast))
            {
                var bought = strategy.Copy();
                bought.BuysLast = last;
                yield return bought;
            }
        }

        foreach (var soil in asking.Aim.Crops && target.Yields[^1] > target.Yields[0] ? Soils.ForCrops.Prepend(Soils.Potting) : [])
        {
            if (soil != strategy.LastSoil)
            {
                var richer = strategy.Copy();
                richer.LastSoil = soil;
                yield return richer;
            }
        }

        // Beside crops of the player's own that grow there already, or after their harvest.
        if (asking.Patches.Any(p => p.Standing.Count > 0))
        {
            var waits = strategy.Copy();
            waits.Adopts = !strategy.Adopts;
            yield return waits;
        }

        // Some things only help together.
        foreach (var temporary in new[] { true, false })
        {
            yield return All(r => r.Temporary = temporary);
        }

        foreach (var pace in Paces)
        {
            yield return All(r => r.Pace = pace);
        }

        foreach (var soil in SoilsToCross)
        {
            yield return All(r => r.Soil = soil.Item);
        }

        CrossStrategy With(int crop, Action<CrossRule> change)
        {
            var other = strategy.Copy();
            change(other.Crosses[crop]);
            return other;
        }

        CrossStrategy All(Action<CrossRule> change)
        {
            var other = strategy.Copy();
            foreach (var rule in other.Crosses.Values)
            {
                change(rule);
            }

            return other;
        }
    }

    /// <summary>Gets what one go at a strategy costs.</summary>
    /// <param name="strategy">The strategy.</param>
    /// <param name="takes">What it used up.</param>
    /// <param name="unpriced">Whether it takes something nobody sells.</param>
    private double Spend(CrossStrategy strategy, CrossTakes takes, out bool unpriced)
    {
        double gil = 0;
        var missing = false;
        foreach (var (crop, count) in takes.Seeds)
        {
            if (!strategy.Crosses.ContainsKey(crop) && crop != asking.Aim.Target)
            {
                Pay(seeds[crop], count);
            }
        }

        // Without a cross for it, the wanted crop grows from bought seeds.
        if (!strategy.Crosses.ContainsKey(asking.Aim.Target) && takes.Seeds.TryGetValue(asking.Aim.Target, out var sown))
        {
            Pay(seeds[asking.Aim.Target], sown);
        }

        foreach (var (crop, count) in strategy.Starts.Concat(takes.Lost))
        {
            Pay(seeds[crop] with { Owned = 0 }, count);
        }

        foreach (var (soil, count) in takes.Soils)
        {
            Pay(Offer(soil) is var offer && soil == TendPlan.Fertilizer && offer.Costs is null ? offer with { Price = 0 } : offer, count);
        }

        if (strategy.BuysLast > 0)
        {
            var crop = Crops.Find(asking.Aim.Target)!;
            Pay(asking.Offers(asking.Aim.Crops ? crop.Item : crop.Seed) with { Owned = 0 }, strategy.BuysLast);
        }

        unpriced = missing;
        return gil;

        void Pay(SeedOffer offer, int count)
        {
            var buys = Math.Max(0, count - offer.Owned);
            missing |= buys > 0 && offer.Costs is null;
            gil += buys * (offer.Costs ?? 0);
        }
    }

    /// <summary>Gets what there is to start from, with the seeds that are bought for it.</summary>
    /// <param name="strategy">The strategy.</param>
    internal CrossStand StandOf(CrossStrategy strategy) =>
        asking.Stand with { Seeds = c => strategy.Crosses.ContainsKey(c) ? asking.Stand.Seeds(c) + strategy.Starts.GetValueOrDefault(c) : 9999 };

    // The strategies to begin with.
    private IEnumerable<CrossStrategy> First()
    {
        if (asking.Aim.Crops && (seeds[asking.Aim.Target].CanGet || seeds[asking.Aim.Target].Owned > 0))
        {
            yield return new() { Feeds = asking.Feeds };
        }

        foreach (var values in Values)
        {
            foreach (var rule in PairsFor(asking.Aim.Target, values, Pairs))
            {
                CrossStrategy strategy = new() { Crosses = { [asking.Aim.Target] = rule.Copy() }, Feeds = asking.Feeds };
                if (rule.One == asking.Aim.Target || rule.Other == asking.Aim.Target)
                {
                    strategy.Starts[asking.Aim.Target] = asking.Stand.Seeds(asking.Aim.Target) > 0 ? 0 : 1;
                }

                if (Finish(strategy, values) is not { } done)
                {
                    continue;
                }

                if (!asking.Aim.Keeps)
                {
                    yield return done;
                    continue;
                }

                for (var fields = 0; fields == 0 || (asking.Aim.Crops && fields < Math.Min(3, CrossedIn)); fields++)
                {
                    foreach (var ahead in new[] { Math.Max(1, AtMost / 2), AtMost })
                    {
                        var kept = done.Copy();
                        (kept.Ahead, kept.Fields) = (ahead, fields);
                        yield return kept;
                    }
                }
            }
        }
    }

    // Adds how to cross what it needs, and leaves out what it no longer does. Gets null when it would need itself, or something that can't be had.
    private CrossStrategy? Finish(CrossStrategy strategy, Worths? values)
    {
        HashSet<int> used = [];
        List<int> way = [];
        if (!Use(asking.Aim.Target))
        {
            return null;
        }

        foreach (var crop in strategy.Crosses.Keys.Where(c => !used.Contains(c)).ToList())
        {
            strategy.Crosses.Remove(crop);
        }

        foreach (var crop in strategy.Starts.Keys.Where(c => !strategy.Crosses.ContainsKey(c)).ToList())
        {
            strategy.Starts.Remove(crop);
        }

        return strategy;

        bool Use(int crop)
        {
            if (!strategy.Crosses.TryGetValue(crop, out var rule))
            {
                if (values?.Of.GetValueOrDefault(crop)?.Rule is not { } made)
                {
                    return seeds[crop].CanGet || seeds[crop].Owned > 0 || (crop == asking.Aim.Target && asking.Aim.Crops);
                }

                strategy.Crosses[crop] = rule = made.Copy();
            }

            if (!used.Add(crop))
            {
                return !way.Contains(crop);
            }

            way.Add(crop);
            foreach (var parent in new[] { rule.One, rule.Other })
            {
                if (parent != crop && !Use(parent))
                {
                    return false;
                }
            }

            way.Remove(crop);
            return true;
        }
    }

    private SeedOffer Offer(uint item) => offers.TryGetValue(item, out var known) ? known : offers[item] = OfferOf(asking, item);

    // Every cross goes into Grade 3, also where a lower grade would come out cheaper: it works the most often (Renomaly,
    // 2027-01-02). Only when nobody sells it is another one better than no plan.
    private (uint Item, long Costs)[] SoilsToCross => soils ??= Offer(Soils.Best.Item).Costs is { } gil ? [(Soils.Best.Item, gil)] : [.. Soils.ForCrossing.Where(s => Offer(s.Item) is { Costs: not null } or { Owned: not 0 }).Select(s => (s.Item, Offer(s.Item).Costs ?? 0))];

    // The pairs that give a crop. One that gives itself back needs a seed of it to start with.
    private Cross[] CrossesFor(int crop)
    {
        if (crosses.TryGetValue(crop, out var known))
        {
            return known;
        }

        return crosses[crop] =
        [
            .. from pair in asking.Table.For(crop)
               let loops = pair.One == crop || pair.Other == crop
               where !loops || seeds[crop].CanGet || asking.Stand.Seeds(crop) != 0

               // Every bed takes a seed, on average half of each kind. A pair that gives itself back takes some of what it gives.
               select new Cross(pair, loops, Math.Max(Crops.Find(pair.One)!.GrowHours, Crops.Find(pair.Other)!.GrowHours) / 24, [.. SoilsToCross.Select(s => asking.Odds(pair, s.Item, crop) - (loops ? 0.5 : 0))]),
        ];
    }

    // The pairs that give a crop for the least.
    private IEnumerable<CrossRule> PairsFor(int crop, Worths values, int count)
    {
        if (!values.Pairs.TryGetValue(crop, out var known))
        {
            values.Pairs[crop] = known =
            [
                .. CrossesFor(crop)
                    .Select(c => (Cross: c, Best: Costs(c, crop, values)))
                    .Where(c => c.Best is not null)
                    .OrderBy(c => c.Best!.Value.Costs)
                    .Take(Math.Max(Pairs, FewPairs))
                    .Select(c => RuleOf(c.Cross, c.Best!.Value)),
            ];
        }

        return known.Take(count);
    }

    // What a seed of a crop comes to when a pair is crossed for it, in the soil that's best for that, and whether the second of the
    // two goes first: the cheaper one goes into the bed that may not cross. Null when it can't be done.
    private (double Costs, uint Soil, bool Turned)? Costs(Cross cross, int crop, Worths values)
    {
        var (pair, loops) = (cross.Pair, cross.Loops);
        if (!values.Of.TryGetValue(pair.One == crop ? pair.Other : pair.One, out var one) || !values.Of.TryGetValue(pair.Other == crop ? pair.One : pair.Other, out var other))
        {
            return null;
        }

        (double Costs, uint Soil, bool Turned)? best = null;
        for (var n = 0; n < SoilsToCross.Length; n++)
        {
            var (soil, gives) = (SoilsToCross[n], cross.Gives[n]);
            var costs = ((loops ? one.Costs / 2 : (one.Costs + other.Costs) / 2) + soil.Costs + (values.BedDay * (cross.Days + 0.5))) / gives;
            if (gives > 0 && (best is null || costs < best.Value.Costs))
            {
                best = (costs, soil.Item, one.Costs > other.Costs && !loops);
            }
        }

        return best;
    }

    private CrossRule RuleOf(Cross cross, (double Costs, uint Soil, bool Turned) best)
    {
        var rule = CrossRule.Of(best.Turned ? new(cross.Pair.Other, cross.Pair.One, cross.Pair.Gives) : cross.Pair);
        (rule.Soil, rule.Pace) = (best.Soil, Paces[0]);
        return rule;
    }

    // What every seed comes to at the least, bought or crossed, when a bed's day has this price.
    private Worths Worth(double bedDay)
    {
        Worths values = new(bedDay);
        var all = asking.Table.Crossed.Select(c => (Crop: c, From: CrossesFor(c))).ToList();
        foreach (var crop in Crops.All.Where(c => !c.PotOnly))
        {
            if (seeds[crop.Id].Costs is { } price)
            {
                values.Of[crop.Id] = new(price, null);
            }
            else if (seeds[crop.Id] is { CanGet: true } or { Owned: >= 4 })
            {
                values.Of[crop.Id] = new(0, null);
            }
        }

        for (var better = true; better;)
        {
            better = false;
            foreach (var (crop, from) in all)
            {
                foreach (var cross in from)
                {
                    if (!cross.Loops && Costs(cross, crop, values) is { } made && (!values.Of.TryGetValue(crop, out var known) || made.Costs < known.Costs - 1e-6))
                    {
                        values.Of[crop] = new(made.Costs, RuleOf(cross, made));
                        better = true;
                    }
                }
            }
        }

        return values;
    }
}
