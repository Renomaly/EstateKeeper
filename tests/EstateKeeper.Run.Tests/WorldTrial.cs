#if QA_BUILD
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;
using EstateKeeper.Core.Storage;
using EstateKeeper.QA;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>What a player buys for their plans.</summary>
internal enum Buying
{
    /// <summary>What can be planted by their next visit takes it.</summary>
    WhatsNext,

    /// <summary>All that the plans still take, at once.</summary>
    Everything,

    /// <summary>What's on the plans' own shopping lists, on trips the plans and rounds ask for ("Buy them for me").</summary>
    ForThem,

    /// <summary>Nothing.</summary>
    Nothing,
}

/// <summary>Shopping, for a plan in a pretend world. It says which trips the player was asked to review.</summary>
internal sealed class TrialShops : IGardenShops
{
    public bool On { get; set; } = true;

    public bool Going { get; set; }

    /// <summary>Gets or sets the lists whose review is open.</summary>
    public IReadOnlyList<Guid>? Open { get; set; }

    public int Changes { get; private set; }

    public void Changed() => Changes++;

    public void Review(IReadOnlyList<Guid> lists) => Open = lists;
}

/// <summary>
/// EstateKeeper's own planner, gardener and shopping run in a pretend world, with someone who plays: they come by twice a
/// day, buy what the plans lack and start a round. Weeks pass in seconds.
/// </summary>
internal sealed class WorldTrial
{
    private static readonly ConcurrentDictionary<string, Lazy<CrossChoice>> Known = new();

    private readonly Func<GardenWorld, QaWorldGardens, EstateData, QaWorldHands> hands;
    private DateTimeOffset computer = Began;

    static WorldTrial() => typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());

    /// <summary>Initializes a new instance of the <see cref="WorldTrial"/> class.</summary>
    /// <param name="homes">The patches of each home.</param>
    /// <param name="hands">Other hands than the usual, that make a mistake on purpose.</param>
    /// <param name="gil">The player's gil.</param>
    /// <param name="before">What there is before EstateKeeper sees the gardens for the first time.</param>
    public WorldTrial(IReadOnlyList<IReadOnlyList<WorldPatchKind>> homes, Func<GardenWorld, QaWorldGardens, EstateData, QaWorldHands>? hands = null, long gil = 10_000_000, Action<GardenWorld>? before = null)
    {
        this.hands = hands ?? ((world, gardens, data) => new QaWorldHands(world, gardens, data));
        Time = new GardenTime { Computer = () => computer };
        World = new GardenWorld(() => Time.Now, [.. homes.Select((patches, n) => new WorldHome($"Home {n + 1}", patches))], gil);

        World.OpenShops();
        Gatherer = new QaWorldGatherer(World);
        for (var n = 0; n < homes.Count; n++)
        {
            // The ways that several tests share name their homes, so those are the same in each of them.
            Data.Estates.Add(new Estate { Id = new Guid(n + 1, 0, 0, new byte[8]), World = "Gilgamesh", District = ResidentialDistrict.Mist, Ward = 3, Plot = n + 1, OwnerCharacterId = 1 });
        }

        before?.Invoke(World);
        (Gardens, Work, Host, Hands) = Load(Data, keep: false);
    }

    /// <summary>Gets when the world begins: Monday 4 January 2027, at eight in the morning.</summary>
    public static DateTimeOffset Began { get; } = new(2027, 1, 4, 8, 0, 0, TimeSpan.Zero);

    /// <summary>Gets the Thavnairian Onion.</summary>
    public static Crop Onion { get; } = Crops.Find(50)!;

    public GardenTime Time { get; }

    public GardenWorld World { get; }

    public EstateData Data { get; private set; } = new();

    public QaWorldGardens Gardens { get; private set; }

    public GardenWork Work { get; private set; }

    public QaWorldHost Host { get; private set; }

    public QaWorldHands Hands { get; private set; }

    /// <summary>Gets the pretend Gather &amp; Chill. It's another plugin, so it goes on when EstateKeeper is restarted.</summary>
    public QaWorldGatherer Gatherer { get; }

    /// <summary>Gets the player who gardens by hand (<see cref="VisitByHand"/>).</summary>
    public QaWorldPlayer Player => new(World, Gardens, Data);

    /// <summary>Gets what the player has agreed to in EstateKeeper's notice, and has it do.</summary>
    public Configuration Settings { get; } = new() { AutomaticGardening = true, ShoppingUseRetainers = false };

    /// <summary>Gets Shopping as the plans know it.</summary>
    public TrialShops Shopping { get; } = new();

    /// <summary>Gets what each trip's review said.</summary>
    public List<string> Reviews { get; } = [];

    /// <summary>Gets how often a trip couldn't start, because the player didn't raise the plan's limit.</summary>
    public int Refused { get; private set; }

    /// <summary>Gets or sets a value indicating whether they raise a plan's limit when a trip costs more than it leaves.</summary>
    public bool Raises { get; set; } = true;

    /// <summary>Gets or sets what happens on the way of every trip, or null.</summary>
    public Action<ShoppingRun>? OnTheWay { get; set; }

    /// <summary>Gets the last trip's report.</summary>
    public IReadOnlyList<ShoppingResult> LastReport { get; private set; } = [];

    /// <summary>Gets how often the player went shopping.</summary>
    public int Trips { get; private set; }

    /// <summary>Gets what the plans asked the player before they went on.</summary>
    public List<string> Asked { get; } = [];

    /// <summary>Gets which crosses kept failing, and how the player went on.</summary>
    public List<string> Forked { get; } = [];

    /// <summary>Gets or sets a value indicating whether they agree when a plan would go beyond what they allowed.</summary>
    public bool Agrees { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether they answer when a plan has stopped.</summary>
    public bool Answers { get; set; } = true;

    /// <summary>Gets or sets which way on they take, or null for the recommended one.</summary>
    public Func<CrossFork, CrossOption>? OnwardFrom { get; set; }

    /// <summary>Gets how many days have passed.</summary>
    public double Days => (Time.Now - Began).TotalDays;

    public IReadOnlyList<Estate> Homes => Data.Estates;

    /// <summary>Gets or sets what the player buys when they come by.</summary>
    public Buying Buys { get; set; } = Buying.WhatsNext;

    /// <summary>Gets or sets a value indicating whether the plans they start count on what they gather.</summary>
    public bool Gathers { get; set; }

    /// <summary>Gets or sets a value indicating whether the plans they start have Gather &amp; Chill gather that.</summary>
    public bool ForMe { get; set; }

    /// <summary>Gets what was gathered for the plans, one line for each time.</summary>
    public List<string> Gathered { get; } = [];

    /// <summary>Gets or sets what happens while something is gathered for the plans, or null.</summary>
    public Action? OnTheHunt { get; set; }

    /// <summary>Gets or sets the most a plan they start may cost, or null for what follows from the plan.</summary>
    public long? Limit { get; set; }

    /// <summary>Gets or sets how the plans they start may fertilise.</summary>
    public CrossFeeding Feeds { get; set; }

    /// <summary>Gets or sets whether the player goes on without the trip whose review a round has opened, or null when they never do.</summary>
    public Func<bool>? GoesWithout { get; set; }

    /// <summary>Gets or sets what's checked at the end of every visit.</summary>
    public Action? Always { get; set; }

    /// <summary>The player pauses a plan or goes on with it, as on its page.</summary>
    public void Turn(CrossUse use, bool keepsBeds = false)
    {
        (use.Paused, use.KeepsBeds) = (!use.Paused, keepsBeds);
        Work.Plans.Changed(Time.Now);
    }

    /// <summary>The player logs in with one of their characters, who stands nowhere near a garden at first.</summary>
    /// <param name="character">Its number, or 0 to log out.</param>
    /// <param name="gil">What it has when it's a new one.</param>
    public void LogIn(int character, long gil = 1_000_000)
    {
        Host.Stand(null);
        World.LogIn(character, gil);
        Tick();
    }

    /// <summary>The player stops a plan, as on its page.</summary>
    public void Stop(CrossUse use) => Work.Plans.Put([.. Work.Plans.All.Where(u => u != use)], Time.Now);

    /// <summary>Gets a bed of the world.</summary>
    public WorldBed Bed(int home, int bed, int patch = 1) => World.Homes[home - 1].Patches[patch - 1].Beds[bed - 1];

    /// <summary>Gets what was planted, in order: which seed, where and when.</summary>
    public IReadOnlyList<(DateTimeOffset At, string Who, string Where, uint Seed)> Planted =>
        [.. World.Books.Lines.Where(l => l.Deed == WorldDeed.Planted).Select(l => (l.At, l.Who, l.Where, l.Took.Keys.FirstOrDefault(i => GardenRules.Of(i) is not null)))];

    /// <summary>Starts a plan on the way EstateKeeper recommends, or on another.</summary>
    public CrossUse Start(Crop target, int wanted, CrossWayKind? way = null, bool crops = true, int? place = null, IReadOnlyList<Estate>? homes = null)
    {
        var choice = Ways(target, wanted, crops);
        return Start(target, wanted, way is { } kind ? choice[kind] : choice.Best ?? throw new InvalidOperationException("no way is recommended"), choice.Day, crops, place, homes);
    }

    /// <summary>Starts a plan that keeps growing a crop, on the way EstateKeeper recommends.</summary>
    /// <param name="target">The crop.</param>
    /// <param name="enough">How many there are when it pauses by itself, or 0 for never.</param>
    /// <param name="pots">Whether it grows in the flowerpots too.</param>
    public CrossUse Keep(Crop target, int enough = 0, bool pots = true)
    {
        GrowWish wish = new(new(target.Id, 0, Crops: true) { Keeps = true }, Gathers, Limit, Feeds, pots);
        var choice = Ways(wish);
        var use = Work.Plans.New(choice.Best ?? throw new InvalidOperationException("no way is recommended"), choice.Day, wish, Homes, Time.Now, enough);
        (use.GathersForMe, use.Shops) = (Gathers && ForMe, Buys == Buying.ForThem);
        Work.Plans.Start(use, Work.Plans.All.Count, Time.Now);
        return use;
    }

    /// <summary>Starts a plan on a certain way.</summary>
    public CrossUse Start(Crop target, int wanted, CrossWay way, double day, bool crops = true, int? place = null, IReadOnlyList<Estate>? homes = null)
    {
        var use = Work.Plans.New(way, day, new(new(target.Id, wanted, crops), Gathers, Limit, Feeds), homes ?? Homes, Time.Now);
        use.GathersForMe = Gathers && ForMe;
        use.Shops = Buys == Buying.ForThem;
        Work.Plans.Start(use, place ?? Work.Plans.All.Count, Time.Now);
        return use;
    }

    /// <summary>
    /// Gets the ways to a crop. Several tests start from the same gardens, prices and supplies, and the same ways follow from
    /// those, so they're only worked out once.
    /// </summary>
    public CrossChoice Ways(Crop target, int wanted, bool crops = true) => Ways(new(new(target.Id, wanted, crops), Gathers, Limit, Feeds));

    private CrossChoice Ways(GrowWish wish)
    {
        // Asking is also what makes the prices known.
        var ask = Work.Plans.Ask(wish, Time.Now);
        if (Homes.Any(h => h.Garden!.Planters.Exists(p => p.Beds.Exists(b => b.Look != BedLook.Empty))) || Data.Crossbreeding is { Count: > 0 })
        {
            return ask.Ways().With(wish.Feeds)!;
        }

        var from = $"{wish} {string.Join(" ", World.Homes.Select(h => string.Join("+", h.Patches.Select(p => p.Kind))))} {World.Gil} {string.Join(" ", World.Everything.OrderBy(i => i.Key))} {string.Join(" ", World.Shops.OrderBy(i => i.Key))} {Time.Now.Ticks}";
        return Known.GetOrAdd(from, _ => new(() => ask.Ways().With(wish.Feeds)!)).Value;
    }

    /// <summary>Lets the clock run for a moment.</summary>
    public void Tick(double seconds = 1)
    {
        Time.MoveOn(TimeSpan.FromSeconds(seconds));
        Work.Tick();
    }

    /// <summary>The player answers what the plans ask before they go on.</summary>
    private void Answer()
    {
        foreach (var use in Work.Plans.All.Where(u => Agrees && u is { Asks: not null, Away: false }))
        {
            Asked.Add($"{Time.Now:d MMM HH:mm}: {string.Join(", ", use.Limits!.Beyond(use.Asks!))} ({use.Asks!.Gil} of {use.Limits.Gil} gil, {use.Asks.DoneBy:d MMM} of {use.Limits.DoneBy:d MMM}{string.Concat(use.Asks.Takes.Select(t => $", {t.Count} {GardenBooks.Name(t.Item)}"))})");
            CrossLimits.Allow(use, behind: new CrossProgress(use, Host.Homes, Time.Now).Behind);
            Work.Plans.Changed(Time.Now);
        }

        // They go the way that's recommended, or on as before.
        foreach (var use in Work.Plans.All.Where(u => Answers && u is { Away: false, Fork.Stops: true }))
        {
            var fork = use.Fork!;
            var way = OnwardFrom?.Invoke(fork) ?? fork.Ways.Find(w => w.Kind == fork.Best) ?? fork.Ways.First(w => w.Lacks == 0);
            Forked.Add($"{Time.Now:d MMM HH:mm}: {fork.Got} of {fork.Tried} {GardenBooks.Name(Crops.Find(fork.Gives)!.Seed)}, {fork.Spent} spent, went on with {way.Kind} for {way.Left}, done by {way.DoneBy:d MMM} ({string.Join(", ", fork.Ways.Select(w => $"{w.Kind} {w.Left} {w.DoneBy:d MMM}{(w.Lacks == 0 ? string.Empty : " impossible")}"))})");
            Work.Plans.GoOn(use, way, Time.Now);
        }
    }

    /// <summary>The player comes by: they buy what's missing, and have every garden tended that needs it.</summary>
    public void Visit()
    {
        Tick();
        Answer();
        Assert.True(Player.Gather(Work), Story());
        if (Buys == Buying.ForThem)
        {
            // The round itself says when to shop.
            Tend();
            Always?.Invoke();
            return;
        }

        // After a round that broke off, nobody knows what's missing before its beds have been looked at.
        World.Fetch();
        if (Homes.Any(h => Work.Gardener.Broken(h) is not null))
        {
            Tend();
        }

        Shop();
        Tend();
        Always?.Invoke();
    }

    /// <summary>
    /// The player comes by and gardens themselves: they buy what the plans' pages say the next stage lacks, and do today's
    /// tasks as they're written there.
    /// </summary>
    /// <param name="leaves">What they leave alone, or null.</param>
    /// <returns>What they did.</returns>
    public IReadOnlyList<string> VisitByHand(Func<PlanTask, bool>? leaves = null)
    {
        Tick();
        Answer();
        World.Fetch();
        Assert.True(Player.Gather(Work), Story());
        if (Buys != Buying.ForThem)
        {
            Shop(Stage());
        }

        var did = Player.Follow(Work, leaves: leaves);
        Always?.Invoke();
        return did;
    }

    /// <summary>Gets what the plans' pages say is to be bought for the next stage.</summary>
    public Dictionary<uint, int> Stage() => Player.Stage(Work, byHand: false);

    /// <summary>The player has every garden tended that needs it.</summary>
    public void Tend()
    {
        List<Guid> stops = [.. Homes.Where(h => Work.Gardener.Any(h, Time.Now) || Work.Supplies.BringsTo(h.Id) > 0).Select(h => h.Id)];
        if (stops.Count == 0 && Work.Supplies.ForRound([]) is { Count: > 0 } last)
        {
            // Nothing to do in any garden, but a plan lacks the last things it buys: "Shop now" on its page.
            Trip([.. last.Select(l => l.List)], OnTheWay);
        }

        Work.Rounds.Start(stops, Time.Now);
        var again = 0;
        Until(() =>
        {
            // Something went wrong there. They look at it once more, and go on.
            if (Work.Rounds.Tour?.Phase == TourPhase.Holds)
            {
                (again++ == 0 ? Work.Rounds.Again : (Action<DateTimeOffset>)Work.Rounds.GoOn)(Time.Now);
            }

            // The review of a trip is open. They tick it and start, once: what a second trip can't get isn't there.
            if (Work.Rounds.Tour?.Phase == TourPhase.Shops && Shopping.Open is { } lists)
            {
                Shopping.Open = null;
                if (GoesWithout?.Invoke() != true)
                {
                    Trip(lists, OnTheWay);
                }

                Work.Tick();
                if (Work.Rounds.Tour?.Phase == TourPhase.Shops)
                {
                    Work.Rounds.GoOn(Time.Now);
                }
            }

            Hunt();
            return !Work.Rounds.Going;
        });
        Work.Rounds.Clear();
    }

    /// <summary>What's gathered for the plans comes in. That can take hours, so the clock runs faster until it's over.</summary>
    public void Hunt()
    {
        if (Work.Gathering is not { Going: true, Order: { } order })
        {
            return;
        }

        for (var n = 0; Work.Gathering.Going; n++)
        {
            Assert.True(n < 20_000, $"gathering never ended: {order.Got} of {order.Wanted}");
            Tick(5);
            OnTheHunt?.Invoke();
        }

        Gathered.Add($"{Time.Now:d MMM HH:mm}: {order.Got} of {order.Wanted} in {(Time.Now - order.StartedAt).TotalMinutes:0} min, {order.End}: {string.Join(", ", order.Lines.Select(l => $"{l.Count} {GardenBooks.Name(l.Item)}"))}");
    }

    /// <summary>Lets the clock run until something is so.</summary>
    public void Until(Func<bool> so, int secondsAtMost = 3_600)
    {
        for (var n = 0; !so(); n++)
        {
            Assert.True(n < secondsAtMost, $"still waiting after {n} seconds: {Work.Rounds.Tour?.Phase}, lost {Work.Rounds.Lost}, {Work.Gardener.Last?.Run.End}, {string.Join(" ", Work.Gardener.Last?.Run.Items.Select(i => $"{i.Step.Job} {i.Step.Bed.Number} {i.Stand}") ?? [])}\n{Story(12)}");
            Tick();
        }
    }

    /// <summary>Gets or sets how many times a day the player comes by, evenly apart and once at eight in the morning.</summary>
    public int VisitsADay { get; set; } = 2;

    /// <summary>Comes by as often as the player does (<see cref="VisitsADay"/>) until something is so.</summary>
    /// <param name="until">What.</param>
    /// <param name="daysAtMost">The most days that may take.</param>
    /// <param name="visit">What the player does each time, or null when they start a round.</param>
    /// <returns>How many days that took.</returns>
    public double Play(Func<bool> until, int daysAtMost = 200, Action? visit = null)
    {
        var began = Time.Now;
        while (!until())
        {
            Assert.True((Time.Now - began).TotalDays < daysAtMost, $"not there after {daysAtMost} days, stopped {Forked.Count} times\n{string.Join("\n", Forked)}\n{Story(30)}\n{string.Join("\n", Work.Plans.All.Select(Standing))}");
            (visit ?? Visit)();
            if (until())
            {
                break;
            }

            // Twice a day is at eight in the morning and eight in the evening.
            var (day, apart) = (Time.Now.DateTime.AddHours(-8).Date.AddHours(8), 24.0 / VisitsADay);
            Tick((day.AddHours((Math.Floor((Time.Now.DateTime - day).TotalHours / apart) + 1) * apart) - Time.Now.DateTime).TotalSeconds);
        }

        return (Time.Now - began).TotalDays;
    }

    /// <summary>The real shopping run buys what the plans lack, in shops that have the world's prices.</summary>
    /// <param name="lacks">What it buys, or null for what the player usually buys (<see cref="Buys"/>).</param>
    public void Shop(Dictionary<uint, int>? lacks = null)
    {
        Buy(lacks ?? Lacks(), new FakeHost());
        Assert.All(LastReport, line => Assert.True(line.Problem is null, $"{line.Name}: {line.Problem}"));
    }

    /// <summary>
    /// A trip for the plans' own shopping lists. Shopping counts what the player owns, less what other lists keep, and buys
    /// the rest. The player has read the review and pressed Start shopping.
    /// </summary>
    /// <param name="lists">The lists.</param>
    /// <param name="during">What happens on the way, looked at four times a second, or null.</param>
    public void Trip(IReadOnlyList<Guid> lists, Action<ShoppingRun>? during = null)
    {
        List<RunShare> shares = [];
        Dictionary<uint, int> used = [];
        foreach (var list in lists)
        {
            foreach (var line in Data.Wishlist.Where(w => w.ProjectId == list).ToList())
            {
                var kept = Data.DecorReservations.Where(r => r.ItemId == line.ItemId && r.ProjectId != list).Sum(r => r.Count);
                var there = Math.Max(0, World.Held(line.ItemId) + World.Retainer.GetValueOrDefault(line.ItemId) - kept - used.GetValueOrDefault(line.ItemId));
                used[line.ItemId] = used.GetValueOrDefault(line.ItemId) + Math.Min(there, line.Quantity);
                if (line.Quantity > there)
                {
                    shares.Add(new(list, line.ItemId, line.Quantity - there));
                }
            }
        }

        World.Fetch();
        var lacks = shares.GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => g.Sum(s => s.Quantity));
        var parts = RunCosts.Of(shares, lists[0], [.. lacks.Where(l => World.Shops.ContainsKey(l.Key)).Select(l => (l.Key, l.Value, Cost(l.Key, l.Value)))]).SelectMany(p => p).ToLookup(p => p.ProjectId, p => p.Gil);
        RunAuthorisation Says() => new(lacks.Where(l => World.Shops.ContainsKey(l.Key)).Sum(l => Cost(l.Key, l.Value)), 10, 0) { Capped = [.. Work.Supplies.Caps(lists.Select(l => (Guid?)l)).Select(c => (c, parts[c.ListId].Sum()))] };
        var says = Says();
        if (says.Short.Count > 0 && !Raises)
        {
            Refused++;
            return;
        }

        foreach (var (cap, part) in says.Short)
        {
            var use = Work.Supplies.PlanOf(cap.ListId)!;
            Work.Supplies.Raise(use, Work.Supplies.Covering(use, cap, says.WithTolerance(part), i => shares.Where(s => s.ProjectId == cap.ListId && s.ItemId == i).Sum(s => s.Quantity)));
        }

        // The review shows the new limit before the player presses Start.
        says = Says();

        Reviews.Add($"{Time.Now:d MMM HH:mm}: {string.Join(", ", lacks.Select(l => $"{l.Value} {GardenBooks.Name(l.Key)}"))}, at most {says.Limit}{string.Concat(says.Capped.Select(c => $", {c.Cap.Left} left for {c.Cap.Name}"))}");
        Buy(lacks, new FakeHost { Data = Data }, new ShoppingRun.RunContext(lists[0], "Balanced", "Region", null, 0, null!)
        {
            Lists = lists.Count == 1 ? [] : [.. lists.Select(l => new ShoppingRun.RunList(l, Data.DecorProjects.Find(p => p.Id == l)!.Name, () => (0, 0)))],
            Shares = lists.Count == 1 ? [] : shares,
            Limit = says.Limit,
            Caps = [.. Work.Supplies.Caps(lists.Select(l => (Guid?)l))],
        }, during);
        Work.Supplies.Follow(Time.Now, atOnce: true);

        long Cost(uint item, int count) => World.Shops[item] is var offer && offer.Merchant ? offer.Each * count : MarketRun.WithTax(offer.Each) * count;
    }

    private void Buy(Dictionary<uint, int> lacks, FakeHost host, ShoppingRun.RunContext? about = null, Action<ShoppingRun>? during = null)
    {
        LastReport = [];
        var sold = lacks.Where(k => World.Shops.ContainsKey(k.Key)).ToDictionary(k => k.Key, k => (Missing: k.Value, Offer: World.Shops[k.Key]));
        if (sold.Count == 0)
        {
            return;
        }

        Trips++;
        var shops = QaWorldShops.Open(World, sold.ToDictionary(k => k.Key, k => k.Value.Missing + 5));
        var game = new SimulatedShopping(() => Time.Now.ToUnixTimeMilliseconds(), (_, _) => { });
        game.Load(shops);
        game.Bought += (item, count, gil) => Assert.Equal(WorldReply.Done, World.Buy(QaWorldHands.Who, item, count, gil));
        if (shops.Merchants is [var merchant])
        {
            host.Spots[1] = merchant.AllSpots;
            host.Labels[2] = ["Purchase seeds and soil"];
            host.Lines[2] = [.. merchant.Items.Select(i => (i.ItemId, $"Item {i.ItemId}"))];
        }

        List<ShoppingNeed> there = [.. sold.Where(s => s.Value.Offer.Merchant).Select(s => new ShoppingNeed(s.Key, $"Item {s.Key}", s.Value.Missing, s.Value.Offer.Each))];
        List<MarketNeed> board = [.. sold.Where(s => !s.Value.Offer.Merchant).Select(s => new MarketNeed(s.Key, $"Item {s.Key}", s.Value.Missing, s.Value.Offer.Each, "Adamantoise"))];
        var vendor = new ItemSources.Vendor("Housing merchant", "Limsa Lominsa Lower Decks", game.MerchantTerritory, 0, -90, 6, string.Empty, 1, 20.77f);
        var run = new ShoppingRun(null!, game, host, new ShoppingAutomation(true));
        Shopping.Going = true;
        run.Start(
            new ShoppingRun.RunPlan(
                new Dictionary<uint, IReadOnlyList<WorldPrice>>(),
                new ShoppingRoute<ShoppingRun.Merchant>(there.Count == 0 ? [] : [new ShoppingStop<ShoppingRun.Merchant>(new ShoppingRun.Merchant(vendor, 2), there)], []),
                board.Count == 0 ? [] : [new MarketStop("Adamantoise", "Aether", board)],
                [],
                false,
                [],
                [],
                sold.Values.Sum(s => MarketRun.WithTax(s.Offer.Each) * s.Missing)),
            cap: 10,
            goHome: false,
            keepAtLeast: 0,
            about: about);
        for (var n = 0; run.Running && !run.Paused; n++)
        {
            Assert.True(n < 40_000, $"the shopping run never ended: {run.Status}");
            Time.MoveOn(TimeSpan.FromMilliseconds(250));
            run.Tick();
            during?.Invoke(run);
            if (about is not null)
            {
                Work.Tick();
            }
        }

        Assert.Equal(World.Gil, game.Gil);
        (Shopping.Going, LastReport) = (false, run.Report ?? []);
    }

    // What the plans lack, for all that's still to come or only for what can be planted by the next visit.
    private Dictionary<uint, int> Lacks()
    {
        var shares = Work.Plans.Shares(Time.Now);
        if (Buys != Buying.WhatsNext)
        {
            return Buys is Buying.Nothing or Buying.ForThem ? [] : shares.ToGet.Where(k => !ByHand(k.Item)).ToDictionary(k => k.Item, k => k.Missing);
        }

        // One stage at a time: what's planted by the next visit, and the seeds and crops a plan starts or ends with.
        var parts = shares.Plans.Where(p => p.Use is { DoneAt: null, Paused: false, Asks: null, Fork: not { Stops: true } }).SelectMany(p => p.Progress.Later).SelectMany(s => s.Parts).Where(p => p.From <= Time.Now.AddHours(12)).ToList();
        Dictionary<uint, int> lacks = [];
        foreach (var (item, _, missing) in shares.ToGet)
        {
            var own = Work.Plans.All.Any(u => u.Strategy.Crosses.Keys.Append(u.Target).Any(c => Crops.Find(c)!.Seed == item || Crops.Find(c)!.Item == item));
            var stage = parts.Sum(p => (Crops.Find(p.Crop)!.Seed == item ? p.Beds.Count + p.Temporary.Count : 0)
                + (p.Soil == item ? p.Beds.Count - p.Alone.Count : 0) + (item == Soils.Potting ? p.Alone.Count + p.Temporary.Count : 0) + (item == TendPlan.Fertilizer ? p.Meals * p.Beds.Count : 0))
                + (item == TendPlan.Fertilizer ? shares.Plans.Sum(p => p.Progress.Meals) : 0);
            lacks[item] = own ? missing : Math.Clamp(stage - World.Held(item), 0, missing);
        }

        return lacks.Where(l => l.Value > 0 && !ByHand(l.Key)).ToDictionary(l => l.Key, l => l.Value);
    }

    // Whether no plan has an item bought.
    private bool ByHand(uint item) => Work.Plans.All.Where(u => u.DoneAt is null).All(u => Work.Plans.Offer(item, 0).For(u.GathersNext).ByHand);

    /// <summary>EstateKeeper is started afresh, with nothing but what it saved.</summary>
    public void Restart()
    {
        Data = JsonSerializer.Deserialize<EstateData>(JsonSerializer.Serialize(Data))!;
        (Gardens, Work, Host, Hands) = Load(Data, keep: true);
    }

    /// <summary>Gets the last lines of the world's books.</summary>
    public string Story(int last = 60) => string.Join("\n", World.Books.Lines.Where(l => l.Deed != WorldDeed.Watered).TakeLast(last));

    /// <summary>Gets how a plan stands: its patches, what's to do and what it lacks. For a trial that gets stuck.</summary>
    public string Standing(CrossUse use)
    {
        var shares = Work.Plans.Shares(Time.Now);
        var progress = shares.Plans.First(p => p.Use == use).Progress;
        return string.Join("\n",
        [
            $"{Time.Now:d MMM HH:mm}: {use.Ready} of {use.Wanted}, asks {use.Asks is not null}, stops {use.Fork?.Stops}, thinks {Work.Plans.Thinking}",
            .. progress.Sowings.Where(s => s.HarvestedAt is null).Select(s => $"step {s.Step} at {Homes.ToList().FindIndex(h => h.Id == s.Home) + 1}.{s.Patch} gives {GardenBooks.Name(Crops.Find(s.Gives)!.Seed)}, from {s.From:d MMM}, planted {s.PlantedAt:d MMM}: {string.Join("; ", s.Parts.Select(p => $"{GardenBooks.Name(Crops.Find(p.Crop)!.Seed)} in {string.Join(",", p.Beds)}{(p.Alone.Count + p.Temporary.Count > 0 ? $" alone {string.Join(",", p.Alone)} temporary {string.Join(",", p.Temporary)}" : string.Empty)}{(p.Stays ? " stays" : string.Empty)}"))}"),
            .. World.Homes.SelectMany(h => h.Patches).Select(p => $"{p.Home.Name}: {string.Join(" ", p.Beds.Select(b => $"{b.Number} {World.LookAt(b)} {b.Seed}"))}"),
            .. Player.Tasks(Work).Select(t => $"{t.Task.Title}, {t.Task.Where}: {t.Task.When.Words}{string.Concat(t.Task.Guide?.Missing(World.Held).Select(m => $", lacks {m.Count} {GardenBooks.Name(m.Item)}") ?? [])}"),
            $"to buy {string.Join(", ", Stage().Select(s => $"{s.Value} {GardenBooks.Name(s.Key)}"))}; lacks {string.Join(", ", shares.ToGet.Select(g => $"{g.Missing} {GardenBooks.Name(g.Item)}"))}",
            $"list {string.Join(", ", Work.Supplies.Of(use).Lines.Select(l => $"{l.Buys} of {l.Quantity} {GardenBooks.Name(l.Item)}"))}; shops {Work.Supplies.BuysFor(use)}, lacks in {Work.Supplies.Of(use).Lacking.Count} gardens, ripe in {Work.Supplies.Of(use).Ripe.Count}",
            $"bags {string.Join(", ", World.Bags.Select(b => $"{b.Value} {GardenBooks.Name(b.Key)}"))}",
        ]);
    }

    /// <summary>Checks that the world's books find nothing wrong.</summary>
    /// <param name="terms">What the player agreed to and is to end up with, or null.</param>
    /// <param name="who">Who gardened: EstateKeeper, or the player themselves.</param>
    /// <param name="before">Who did before that, or null.</param>
    public void Fine(WorldTerms? terms = null, string who = QaWorldHands.Who, string? before = null)
    {
        var wrong = World.Books.Judge(World, who, terms, before);
        Assert.True(wrong.Count == 0, $"{string.Join("\n", wrong)}\n\n{Story()}");
    }

    private (QaWorldGardens, GardenWork, QaWorldHost, QaWorldHands) Load(EstateData data, bool keep)
    {
        var gardens = new QaWorldGardens(World, data.Estates, keep);
        var host = new QaWorldHost(World, gardens, data, Settings, () => data.Estates, c => GardenRules.Of(c.Seed)?.Name ?? $"Crop {c.Id}", () => true, Shopping, Gatherer);
        var work = new GardenWork(host);
        var tends = hands(World, gardens, data);
        (work.Gardener.Hands, work.Gardener.Held, host.Round) = (tends, World.Held, () => work.Rounds.Tour?.Phase);
        return (gardens, work, host, tends);
    }
}
#endif
