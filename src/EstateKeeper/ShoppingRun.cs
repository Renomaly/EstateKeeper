using System.Numerics;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Travel;
using EstateKeeper.Shopping;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper;

/// <summary>
/// The automatic shopping run (Renomaly, 2026-12-13: "automatically go and buy it from the merchant", fully automatic):
/// for each merchant on the route it teleports (the game's teleport, or Lifestream for housing districts and aethernet
/// shards), walks to the merchant with vnavmesh, talks to them, picks the shop in their menu and buys exactly what's
/// on the list, confirming the game's purchase prompt. It stops on combat, a duty, low gil, a full inventory or
/// anything it doesn't recognise, and says why in chat. Every step logs to /xllog with [shopping].
/// </summary>
internal sealed partial class ShoppingRun
{
    private const string Tag = "[shopping]";
    private const float InteractRange = 3.5f;

    private readonly Plugin plugin;
    private readonly IShoppingGame game;
    private readonly IShoppingHost host;
    private readonly ShoppingAutomation gate;
    private readonly IReadOnlyList<AetheryteRow> aetherytes;
    private readonly Dictionary<uint, uint> mainAetheryte = [];
    private readonly Dictionary<uint, (uint Shard, uint Main)> shardAetheryte = [];

    // Every aethernet shard by territory, with its place when the map shows it, to pick the one nearest a merchant.
    private readonly Dictionary<uint, List<AetheryteRow>> shardsIn = [];

    // Each city zone's aethernet group, to tell that a merchant is in the same city as the player.
    private readonly Dictionary<uint, uint> aethernetGroupOf = [];

    private ShoppingRoute<Merchant>? route;
    private int stopIndex;
    private int itemIndex;
    private int boughtOfItem;
    private Step step;
    private long stepStarted;
    private long nextTick;
    private bool travelStarted;
    private bool travelBusySeen;
    private bool walkStarted;
    private long purchaseSent;
    private long spentOfItem;
    private int merchantCount;
    private bool worldStarted;

    // The world a market trip left from, so a trip that lands somewhere else can say so (DalamudQA finding F7).
    private string travelFrom = string.Empty;
    private bool menuTried;

    // How far the run got picking the exchange's page in an InclusionShop window: 0 nothing yet, 1 the category, 2 the
    // subcategory, 3 the subcategory counted from 0 (the game's own numbering isn't certain).
    private int pageStep;

    // The menus picked from on the way to a merchant's shop: a merchant can ask twice (a topic, then the shop), so
    // the run picks again when a different menu opens, up to MostMenus times (general shopping step 2, 2026-12-18).
    private readonly List<string> menusPicked = [];

    // When the run reached a merchant's spot and found no such merchant there, and how long it waits for them.
    private long? noNpcSince;
    private const long MerchantMissingMs = 10_000;
    private long menuPickedAt;
    private const int MostMenus = 3;
    private int walkRefusals;
    private (Vector3 From, Vector3 Target, long At)? walkAsked;
    private int walksNotBegun;
    private uint lastTerritory;
    private long settledFrom;
    private readonly WalkWatch watch = new();
    private int walkStuck;
    private const string LoadingMap = "Loading this zone's map for walking";
    private readonly WayRoundSearch round;
    private List<MarketStop> market = [];
    private Dictionary<uint, IReadOnlyList<WorldPrice>> alternatives = [];
    private readonly Dictionary<uint, HashSet<string>> tried = [];
    private int marketIndex;
    private int capPercent = 10;
    private int maxExcess;
    private ShoppingPreferences runPrefs = new();
    private long originalLimit;
    private long spentBefore;
    private bool limitRaised;
    private IReadOnlyList<ShoppingPlanner.LeftOut> leftOut = [];
    private long spendLimit = long.MaxValue;
    private long keepGil;
    private bool returnHome = true;
    private bool wentHome;
    private string homeWorld = string.Empty;
    private long requestedAt;

    // Searches sent again for one item when the board didn't answer, and when to send one.
    private int searchRetries;
    private const int SearchRetries = 2;
    private const long SearchRetryMs = 3_500;
    private Vector3? boardSpot;
    private int boardSide;
    private int boardTries;
    private long boardSideSince;
    private bool boardAsked;
    private long limsaSentAt;
    private int limsaTries;
    private readonly StallWatch travel = new();
    private readonly List<ShoppingResult> results = [];

    // Limsa Lominsa Lower Decks: its market board stands next to the aetheryte (Renomaly, 2026-12-14: "Why not have it
    // go to Limsa where the mb is close"). Ul'dah's boards are out of reach from where a world change lands.
    private const uint LimsaLowerDecks = 129;

    public ShoppingRun(Plugin plugin, IShoppingGame game, IShoppingHost host, ShoppingAutomation gate)
    {
        this.plugin = plugin;
        this.game = game;
        this.host = host;
        this.gate = gate;
        yard = new WayOutOfYard(game, Tag);
        looking = new LookingWalk(game, Tag, WalkAlong);
        round = new WayRoundSearch(game.FindPath, WalkAlong, MerchantApproach.Reaches);
        game.ChatLine += OnChatLine;
        aetherytes = game.Aetherytes();
        foreach (var aetheryte in aetherytes)
        {
            var territory = aetheryte.Territory;
            if (territory == 0)
            {
                continue;
            }

            if (aetheryte.IsAetheryte)
            {
                mainAetheryte.TryAdd(territory, aetheryte.RowId);
            }
        }

        foreach (var aetheryte in aetherytes)
        {
            var territory = aetheryte.Territory;
            if (territory != 0 && aetheryte.AethernetGroup != 0)
            {
                aethernetGroupOf.TryAdd(territory, aetheryte.AethernetGroup);
            }

            if (territory == 0 || aetheryte.IsAetheryte || aetheryte.AethernetGroup == 0)
            {
                continue;
            }

            if (!shardsIn.TryGetValue(territory, out var inZone))
            {
                shardsIn[territory] = inZone = [];
            }

            inZone.Add(aetheryte);
            if (shardAetheryte.ContainsKey(territory))
            {
                continue;
            }

            var main = aetherytes.FirstOrDefault(a => a.IsAetheryte && a.AethernetGroup == aetheryte.AethernetGroup);
            if (main is { RowId: not 0 })
            {
                shardAetheryte[territory] = (aetheryte.RowId, main.RowId);
            }
        }
    }

    private enum Step
    {
        Idle,
        Travel,
        Shard,
        HousingShard,
        Walk,
        Talk,
        Menu,
        Buy,
        Confirm,
        World,
        Board,
        Search,
        Purchase,
        Home,
        Deposit,
    }

    /// <summary>Gets a value indicating whether a run is going.</summary>
    public bool Running => step != Step.Idle;

    /// <summary>
    /// Checks an action that would act in the game against the automatic shopping (beta) opt-in (Renomaly, 2026-12-16:
    /// off until turned on and the warning accepted). Refused: a run under way stops, otherwise the player is told.
    /// Every step that buys, travels, walks, talks or uses retainers asks first, so nothing gets round a hidden button.
    /// </summary>
    private bool Refused(AutomatedAction action)
    {
        if (gate.Refuse(action) is not { } why)
        {
            return false;
        }

        Plugin.Log.Warning($"{Tag} {action} refused: automatic shopping (beta) is off");
        if (Running)
        {
            Stop(why);
        }
        else
        {
            TellError(why, "EstateKeeper");
        }

        return true;
    }

    /// <summary>Gets what the run is doing now, for the Decorate tab.</summary>
    public string? Status { get; private set; }

    /// <summary>Gets a value indicating whether vnavmesh, which walks to the merchant, is loaded.</summary>
#if QA_BUILD
    public static bool CanWalk => Qa.ShoppingSimulation.Game.CanWalk; // The QA build's planner asks the simulation, never vnavmesh.
#else
    public static bool CanWalk => NavmeshWalker.IsAvailable;
#endif

    /// <summary>
    /// Gets the exchange a run would visit for a shop: the nearest one it can reach, else the first known, so a list row
    /// names the same town as the planner's stop (DalamudQA recheck of PR 30, 2026-12-18).
    /// </summary>
    public ItemSources.Vendor? NearestExchange(uint shopId) => Nearest(plugin.Sources.CurrencyVendors(shopId).Select(v => v.Vendor), Reach);

    // Those out of reach come last, in the order they're known. MinBy would throw when there's none within reach, which
    // took the whole window down (DalamudQA, 2026-12-27).
    internal static ItemSources.Vendor? Nearest(IEnumerable<ItemSources.Vendor> vendors, Func<ItemSources.Vendor, int?> reach) =>
        vendors.OrderBy(v => reach(v) ?? int.MaxValue).FirstOrDefault();

    /// <summary>
    /// Gets how hard EstateKeeper finds it to reach a merchant: 0 here already, 1 a housing district, 2 a zone
    /// with an aetheryte, 3 a zone reached by aethernet shard. Null when it can't get there by itself.
    /// </summary>
    public int? Reach(ItemSources.Vendor vendor)
    {
        // Lower is nearer (Renomaly, 2026-12-14: "go to the nearest available" merchant). Standing in the zone wins;
        // a housing district next to the city you're in comes next; otherwise the game's teleport fee to the zone's
        // aetheryte stands in for distance, with a little extra for the aethernet hop or the housing district trip.
        if (vendor.Territory == 0)
        {
            return null;
        }

        var here = game.Territory;
        if (vendor.Territory == here)
        {
            return 0;
        }

        // Elsewhere in the city you're in (Limsa's upper and lower decks): nearer than any teleport, whatever the
        // teleport list says the city costs from where you stand (Renomaly's scrip exchange run, 2026-12-19).
        if (aethernetGroupOf.TryGetValue(here, out var myCity) && aethernetGroupOf.TryGetValue(vendor.Territory, out var theirCity)
            && myCity == theirCity && (mainAetheryte.ContainsKey(vendor.Territory) || game.CanChangeWorld))
        {
            return 2;
        }

        if (PaissaMapping.DistrictWithId((int)vendor.Territory) is not null)
        {
            if (!game.CanChangeWorld)
            {
                return null;
            }

            var city = DistrictCity.GetValueOrDefault(vendor.Territory);
            return city == here ? 1 : 20 + TeleportFee(city) + 5;
        }

        if (mainAetheryte.TryGetValue(vendor.Territory, out var main))
        {
            return 20 + TeleportFee(vendor.Territory, main);
        }

        return shardAetheryte.TryGetValue(vendor.Territory, out var viaShard) && game.CanChangeWorld
            ? 20 + TeleportFee(0, viaShard.Main) + 5
            : null;
    }

    // The city next to each housing district: Mist, the Lavender Beds, the Goblet, Shirogane, Empyreum.
    private static readonly Dictionary<uint, uint> DistrictCity = new()
    {
        [339] = 129,
        [340] = 132,
        [341] = 130,
        [641] = 628,
        [979] = 418,
    };

    /// <summary>Gets the teleport fee to a territory's aetheryte from the game's teleport list; a high guess when unknown.</summary>
    private int TeleportFee(uint territory, uint aetheryte = 0)
    {
        if (aetheryte == 0 && !mainAetheryte.TryGetValue(territory, out aetheryte))
        {
            return 2_000;
        }

        try
        {
            if (game.TeleportCost(aetheryte) is { } cost)
            {
                return (int)cost;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, $"{Tag} teleport list");
        }

        return 2_000;
    }

    /// <summary>Estimates the teleport fees of a plan from where the player is now: merchants, exchanges, then market boards.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The teleports and their cost, which the run's spending limit doesn't include.</returns>
    public TeleportFees FeesFor(RunPlan plan)
    {
        var here = game.Territory;
        var legs = new List<RunLeg>();

        // The aethernet is free, but the run only takes it from beside the city's aetheryte, and teleports there first
        // from anywhere else (Travel). Later stops start at a merchant, so only the first can be free (DalamudQA on PR 120).
        bool Beside() => legs.Count == 0 && game.CanChangeWorld && NearAetheryte();
        foreach (var stop in plan.Merchants.Stops.Concat(plan.Exchanges.Stops))
        {
            var zone = stop.Vendor.Vendor.Territory;
            if (PaissaMapping.DistrictWithId((int)zone) is not null)
            {
                // A ward is reached through the city beside it.
                var city = DistrictCity.GetValueOrDefault(zone);
                legs.Add(new RunLeg(zone, mainAetheryte.GetValueOrDefault(city), here == city && Beside()));
                continue;
            }

            var aetheryte = mainAetheryte.TryGetValue(zone, out var main) ? main
                : shardAetheryte.TryGetValue(zone, out var shard) ? shard.Main : 0u;
            legs.Add(new RunLeg(zone, aetheryte, InShardsCity(stop.Vendor.Vendor, here) && Beside()));
        }

        // Worlds are changed from Limsa Lominsa, and the run goes there for a market board unless one is beside it.
        if (plan.Market.Count > 0)
        {
            var beside = legs.Count == 0 && Arrived(plan.Market[0].World) && FindBoard() is not null;
            if (!beside)
            {
                legs.Add(new RunLeg(LimsaLowerDecks, mainAetheryte.GetValueOrDefault(LimsaLowerDecks)));
            }
        }

        return TeleportFees.Of(here, legs, id => id == 0 ? null : game.TeleportCost(id));
    }

    /// <summary>Gets the last run's report: what it bought, and what it couldn't and why.</summary>
    public IReadOnlyList<ShoppingResult>? Report { get; private set; }

    /// <summary>Gets when the last run ended.</summary>
    public DateTimeOffset? ReportAt { get; private set; }

    /// <summary>Gets a value indicating whether Lifestream, which changes world, is loaded.</summary>
#if QA_BUILD
    public static bool CanChangeWorld => Qa.ShoppingSimulation.Game.CanChangeWorld; // The QA build's planner asks the simulation, never Lifestream.
#else
    public static bool CanChangeWorld => LifestreamTravel.IsAvailable;
#endif

    /// <summary>
    /// Plans the run for a project's items: merchants for what they sell, then the market board on the world where
    /// each other item was cheapest (Renomaly approved the mock-up, 2026-12-13).
    /// </summary>
    public RunPlan Plan(IEnumerable<WishlistItem> items, IReadOnlyDictionary<uint, int> owned)
    {
        // Phase 2: the run buys what each item's acquisition plan says (merchant, market lines per world), so the
        // card's total is the same figure as Cost to finish and the project's gil left.
        var sources = plugin.Sources;
        var list = items.ToList();
        var needs = new List<ShoppingNeed>();
        var exchangeNeeds = new List<ShoppingNeed>();
        var exchangeOf = new Dictionary<uint, ItemSources.CurrencyOffer>();
        var marketNeeds = new List<MarketNeed>();
        var marketCost = new Dictionary<MarketNeed, long>();
        var unpriced = new List<string>();
        var notBuyable = new List<NotBuyable>();
        var stale = false;
        foreach (var item in list)
        {
            if (item.ItemId == 0)
            {
                continue;
            }

            var line = plugin.Plans.TripLine(item);
            var name = ItemSources.Name(item.ItemId);
            foreach (var part in line.Lines)
            {
                switch (part.Kind)
                {
                    case SourceKind.Merchant when sources.GilPrice(item.ItemId) is { } price:
                        needs.Add(new ShoppingNeed(item.ItemId, name, part.Quantity, price));
                        break;
                    case SourceKind.Market when part.Listings.Count > 0:
                        // The cap applies to the dearest stack the plan picked, so every planned stack is within it.
                        var need = new MarketNeed(item.ItemId, name, part.Quantity, part.Listings.Max(l => l.Unit), part.Where)
                        {
                            Quality = plugin.ShoppingQuality(item) ?? Core.Shopping.ItemQuality.NqOnly,
                        };
                        marketNeeds.Add(need);
                        marketCost[need] = part.Cost ?? 0;
                        stale |= item.PriceFetchedAt is not { } at || DateTimeOffset.UtcNow - at > TimeSpan.FromHours(1);
                        break;
                    // Shopping tab lists pay at exchanges (general shopping step 3); Decorate keeps them by hand.
                    case SourceKind.SpecialCurrency when plugin.ShoppingQuality(item) is not null
                        && sources.ReachableCurrencyOffers(item.ItemId).FirstOrDefault() is { } offer:
                        // No stop for an exchange the balance can't pay for one piece at (owner, 2026-12-18).
                        if (game.CurrencyCount(offer.Currency) is var held && held < offer.Each)
                        {
                            notBuyable.Add(new NotBuyable(name, part.Quantity, $"exchange for {offer.Each:N0} {offer.Short} each, you have {held:N0}", ShortOf: offer.Short));
                            break;
                        }

                        exchangeOf[item.ItemId] = offer;
                        exchangeNeeds.Add(new ShoppingNeed(item.ItemId, name, part.Quantity, offer.Each));
                        break;
                    case SourceKind.Craft or SourceKind.SpecialCurrency:
                        notBuyable.Add(new NotBuyable(name, part.Quantity, HowToGet(item.ItemId)));
                        break;
                }
            }

            switch (line.Unresolved)
            {
                case null or { Reason: UnresolvedReason.Excluded }:
                    break;
                case { Reason: UnresolvedReason.NoSource } u:
                    notBuyable.Add(new NotBuyable(name, u.Quantity, HowToGet(item.ItemId), Lock: sources.MerchantLockedBy(item.ItemId)));
                    break;
                case { } when plugin.Furniture.IsMarketable(item.ItemId):
                    unpriced.Add(name);
                    break;
                case { } u:
                    notBuyable.Add(new NotBuyable(name, u.Quantity, HowToGet(item.ItemId)));
                    break;
            }
        }

        var merchants = MerchantStops(needs);
        var exchanges = ExchangeStops(exchangeNeeds, exchangeOf);

        var world = CurrentWorld();
        var stops = MarketRun.ByWorld(marketNeeds, world, w => plugin.Worlds.DataCenterOf(w));
        if (!game.CanChangeWorld)
        {
            stops = stops.Where(s => s.World.Equals(world, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        var others = list
            .Where(i => i.ItemId != 0 && i.Elsewhere is { Count: > 0 })
            .GroupBy(i => i.ItemId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<WorldPrice>)g.First().Elsewhere.Where(w => w.Price > 0).OrderBy(w => w.Price).ToList());
        var planned = stops.SelectMany(s => s.Items).Sum(n => marketCost.GetValueOrDefault(n));
        return new RunPlan(others, merchants, stops, unpriced, stale, marketNeeds.Where(n => !stops.Any(s => s.Items.Contains(n))).ToList(), notBuyable, planned) { Exchanges = exchanges };
    }

    /// <summary>Gets what a gil merchant the run can reach charges for one of an item, or null when none sells it.</summary>
    public long? ReachableMerchantPrice(uint itemId) =>
        plugin.Sources.GilPrice(itemId) is { } price && plugin.Sources.GilOffers(itemId).Any(o => Reach(o.Vendor) is not null) ? price : null;

    /// <summary>Adds the pieces a route buys from merchants to a plan's merchant stops, planned again as one trip.</summary>
    /// <param name="merchants">The plan's merchants so far.</param>
    /// <param name="extra">What the route moved from the market board to a merchant.</param>
    /// <returns>The merchants to visit.</returns>
    public ShoppingRoute<Merchant> WithMerchants(ShoppingRoute<Merchant> merchants, IReadOnlyList<RouteMerchantLine> extra)
    {
        if (extra.Count == 0)
        {
            return merchants;
        }

        var needs = merchants.Stops.SelectMany(s => s.Items).Concat(merchants.Unreachable).ToList();
        foreach (var line in extra)
        {
            // An item partly bought from the merchant already stays one line.
            var at = needs.FindIndex(n => n.ItemId == line.ItemId);
            if (at >= 0)
            {
                needs[at] = needs[at] with { Quantity = needs[at].Quantity + line.Quantity };
            }
            else
            {
                needs.Add(new ShoppingNeed(line.ItemId, ItemSources.Name(line.ItemId), line.Quantity, line.UnitPrice));
            }
        }

        return MerchantStops(needs);
    }

    private ShoppingRoute<Merchant> MerchantStops(IReadOnlyList<ShoppingNeed> needs)
    {
        var merchants = ShoppingPlan.Plan(
            needs,
            id => plugin.Sources.GilOffers(id).Select(o => new Merchant(o.Vendor, o.ShopId)),
            stop => Reach(stop.Vendor));

        // A merchant with several shops (the Housing merchant) is one visit: keep their stops together.
        return merchants with
        {
            Stops = merchants.Stops
                .OrderBy(st => Reach(st.Vendor.Vendor) ?? int.MaxValue)
                .ThenBy(st => st.Vendor.Vendor.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(st => st.Vendor.ShopId)
                .ToList(),
        };
    }

    private ShoppingRoute<Merchant> ExchangeStops(IReadOnlyList<ShoppingNeed> needs, IReadOnlyDictionary<uint, ItemSources.CurrencyOffer> offers)
    {
        var sources = plugin.Sources;
        var exchanges = ShoppingPlan.Plan(
            needs,
            id => offers.TryGetValue(id, out var offer)
                ? sources.CurrencyVendors(offer.ShopId).Select(o => new Merchant(o.Vendor, o.ShopId, offer.Currency, offer.Short, sources.ExchangePage(o.ShopId, o.Vendor.NpcId)))
                : [],
            stop => Reach(stop.Vendor));
        return exchanges with
        {
            Stops = exchanges.Stops
                .OrderBy(st => Reach(st.Vendor.Vendor) ?? int.MaxValue)
                .ThenBy(st => st.Vendor.Vendor.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(st => st.Vendor.ShopId)
                .ToList(),
        };
    }

    /// <summary>Says how to get an item the run can't buy: special currency, crafting, or nothing known.</summary>
    private string HowToGet(uint itemId)
    {
        if (plugin.Sources.ExchangeLockedBy(itemId) is { } locked)
        {
            return $"an exchange has it {locked.When}";
        }

        if (plugin.Sources.SpecialCost(itemId) is { Length: > 0 } cost)
        {
            return $"trade {cost} at a scrip or token merchant";
        }

        if (plugin.Sources.Recipe(itemId) is { } recipe)
        {
            return $"craft it ({recipe.Job} lv {recipe.Level})";
        }

        if (plugin.Sources.MerchantLockedBy(itemId) is { } needed)
        {
            return $"a merchant sells it {needed.When}";
        }

        return "no shop or market board sells it";
    }

    /// <summary>Starts a run.</summary>
    /// <summary>Gets a value indicating whether the run is paused (Renomaly approved shopping-window-concept.png, 2026-12-13).</summary>
    public bool Paused { get; private set; }

    /// <summary>Gets a value indicating whether a pause was asked for and waits for the purchase in progress.</summary>
    public bool PausePending { get; private set; }

    /// <summary>Gets the project the run is for.</summary>
    public string ProjectName { get; private set; } = string.Empty;

    /// <summary>Gets what's been bought or given up on so far, in order.</summary>
    public IReadOnlyList<ShoppingResult> Results => results;

    /// <summary>Gets how many pieces and how much gil the run set out to buy.</summary>
    public (int Pieces, long Gil) Planned { get; private set; }

    /// <summary>Gets what the run's exchanges cost in each currency (Poetics, scrips), by short name; empty for a gil-only run.</summary>
    public IReadOnlyDictionary<string, long> PlannedCurrency { get; private set; } = new Dictionary<string, long>();

    /// <summary>Gets the cheapest listing seen for the item being bought on the market board, or null.</summary>
    public long? CheapestSeen { get; private set; }

    /// <summary>Pauses once the purchase in progress has finished.</summary>
    public void Pause()
    {
        if (Running && !Paused)
        {
            PausePending = true;
        }
    }

    /// <summary>Carries on from where the run paused.</summary>
    public void Resume()
    {
        if (Refused(AutomatedAction.ResumeRun))
        {
            return;
        }

        if (!Paused)
        {
            PausePending = false;
            return;
        }

        if (ledger is { Blocked: true })
        {
            Note("A purchase is still in doubt. Answer the question in the shopping run window before the run carries on.", sticky: true);
            return;
        }

        Paused = false;
        PausePending = false;
        walkStarted = false;
        walkAsked = null;
        shardAsked = false;
        stepStarted = game.Now;
        if (Status is { } status && status.StartsWith("Paused · ", StringComparison.Ordinal))
        {
            Status = status["Paused · ".Length..];
        }
        Plugin.Log.Information($"{Tag} resumed");
        if (afterReplan is { } carryOn)
        {
            // Resume was the player's OK for the stops the run asked about.
            foreach (var replan in pendingReplans)
            {
                Apply(replan);
            }

            pendingReplans.Clear();
            afterReplan = null;
            carryOn();
            return;
        }

        if (step == Step.Search && marketIndex < market.Count && itemIndex < market[marketIndex].Items.Count)
        {
            RequestListings(market[marketIndex].Items[itemIndex]);
        }
    }

    /// <summary>Gets the step count and which step the run is on, counting merchants, worlds and the trip home.</summary>
    public (int Current, int Total) Steps
    {
        get
        {
            var total = merchantCount + market.Count + (GoesHome ? 1 : 0);
            var current = IsMerchantStep(step) ? stopIndex + 1 : step == Step.Home ? total : merchantCount + Math.Min(marketIndex, market.Count - 1) + 1;
            return (Math.Clamp(current, 0, Math.Max(1, total)), Math.Max(1, total));
        }
    }

    // The trip home is a stop only when the run means to leave the home world: a run of merchants and exchanges on it
    // stays where it ends, as the review says (DalamudQA recheck of PR 25, 2026-12-18). So does one started while
    // visiting another world: the run didn't take the player there (DalamudQA check of PR 91, 2026-12-23).
    private bool GoesHome => returnHome && homeWorld.Length > 0 && (wentHome || market.Any(m => !m.World.Equals(homeWorld, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Gets every stop of the run in order: merchants, market worlds, then "Home" when the run returns.</summary>
    public IReadOnlyList<string> StopNames
    {
        get
        {
            var names = new List<string>();
            if (route is not null)
            {
                names.AddRange(route.Stops.Select(s => s.Vendor.Vendor.Name));
            }

            names.AddRange(market.Select(m => m.World));
            if (GoesHome)
            {
                names.Add("Home");
            }

            return names;
        }
    }

    /// <summary>Gets the most the run may spend in all.</summary>
    public long SpendLimit => spendLimit;

    /// <summary>Gets what the run is doing right now, in a few plain words.</summary>
    public string Headline
    {
        get
        {
            if (!Running)
            {
                return CutOff ? "Run interrupted" : "Run finished";
            }

            if (step == Step.Deposit)
            {
                return collecting ? "Collecting from your retainers" : "Taking purchases to your retainers";
            }

            if (step == Step.Home)
            {
                return $"Going home to {homeWorld}";
            }

            if (IsMerchantStep(step) && route is not null && stopIndex < route.Stops.Count)
            {
                var vendor = route.Stops[stopIndex].Vendor.Vendor.Name;
                return step is Step.Talk or Step.Menu or Step.Buy or Step.Confirm ? $"Buying from {vendor}" : $"Going to {vendor}";
            }

            if (marketIndex < market.Count)
            {
                var world = market[marketIndex].World;
                return step == Step.World ? $"Travelling to {world}" : $"Buying on {world}";
            }

            return "Shopping";
        }
    }

    /// <summary>Gets something worth telling the player for a short while: a retried trip, a skipped world.</summary>
    public string? Notice => notice is not null && ((noticeSticky && Paused) || game.Now - noticeAt < 30_000) ? notice : null;

    private string? notice;
    private long noticeAt;
    private bool noticeSticky;

    private void Note(string text, bool sticky = false)
    {
        notice = text;
        noticeAt = game.Now;
        noticeSticky = sticky;
    }

    /// <summary>Gets the item being bought now: name, id, pieces bought, pieces wanted, most it pays, where, and the currency (null for gil).</summary>
    public (string Name, uint ItemId, int Bought, int Wanted, long? Cap, string Where, string? Currency)? Now
    {
        get
        {
            if (!Running)
            {
                return null;
            }

            if (IsMerchantStep(step) && route is not null && stopIndex < route.Stops.Count && itemIndex < route.Stops[stopIndex].Items.Count)
            {
                var stop = route.Stops[stopIndex];
                var need = stop.Items[itemIndex];
                return (need.Name, need.ItemId, boughtOfItem, need.Quantity, need.UnitPrice, stop.Vendor.Vendor.Name, stop.Vendor.CurrencyName);
            }

            if (!IsMerchantStep(step) && step != Step.Home && marketIndex < market.Count && itemIndex < market[marketIndex].Items.Count)
            {
                var need = market[marketIndex].Items[itemIndex];
                return (need.Name, need.ItemId, boughtOfItem, need.Quantity, MarketRun.WithTax(need.CapFor(capPercent)), need.World, null);
            }

            return null;
        }
    }

    /// <summary>Gets whether the run is at a merchant or exchange now, not the market board.</summary>
    public bool AtMerchant => Running && IsMerchantStep(step);

    /// <summary>Gets whether the run is at the counter, talking to a merchant or going through listings, not on its way there.</summary>
    public bool AtCounter => step is Step.Talk or Step.Menu or Step.Buy or Step.Confirm or Step.Search or Step.Purchase;

    /// <summary>Gets whether the run is with the player's retainers, collecting pieces or handing them over.</summary>
    public bool AtRetainers => step == Step.Deposit;

    /// <summary>Gets whether the run is on its way back to the home world.</summary>
    public bool GoingHome => step == Step.Home;

    /// <summary>Gets the home world of the character the run shops with.</summary>
    public string HomeWorld => homeWorld;

    /// <summary>Gets the item a line of the results is about, or 0 when it isn't known.</summary>
    public uint ItemOf(ShoppingResult line) => Core.Shopping.MixedQuality.ItemOf(itemIds.GetValueOrDefault(line.Name));

    /// <summary>Gets the items the run buys on the market board.</summary>
    public IReadOnlySet<uint> MarketItemIds => market.SelectMany(s => s.Items).Select(i => i.ItemId).ToHashSet();

    /// <summary>Gets what comes after the item being bought: name, id, how many, where, the most it pays for one, what they should cost together and the currency (null for gil).</summary>
    public IReadOnlyList<(string Name, uint ItemId, int Quantity, string Where, long Cap, long Cost, string? Currency)> Upcoming
    {
        get
        {
            var list = new List<(string, uint, int, string, long, long, string?)>();
            if (!Running)
            {
                return list;
            }

            var merchantPhase = IsMerchantStep(step);
            if (merchantPhase && route is not null)
            {
                for (var s = stopIndex; s < route.Stops.Count; s++)
                {
                    var stop = route.Stops[s];
                    for (var i = s == stopIndex ? itemIndex + 1 : 0; i < stop.Items.Count; i++)
                    {
                        var item = stop.Items[i];
                        list.Add((item.Name, item.ItemId, item.Quantity, stop.Vendor.Vendor.Name, item.UnitPrice, item.UnitPrice * item.Quantity, stop.Vendor.CurrencyName));
                    }
                }
            }

            for (var w = merchantPhase ? 0 : marketIndex; w < market.Count; w++)
            {
                var stop = market[w];
                for (var i = !merchantPhase && w == marketIndex ? itemIndex + 1 : 0; i < stop.Items.Count; i++)
                {
                    var item = stop.Items[i];
                    list.Add((item.Name, item.ItemId, item.Quantity, stop.World, MarketRun.WithTax(item.CapFor(capPercent)), item.TotalWithTax, null));
                }
            }

            return list;
        }
    }

    /// <summary>Gets the home world the run returns to at the end, or null when it won't.</summary>
    public string? ReturnsTo => Running && GoesHome && step != Step.Home ? homeWorld : null;

    /// <summary>Raised when a run starts, so the run window can open.</summary>
    public event Action? Started;

    /// <summary>Raised when a run finishes or stops, so a main window the run hid can come back.</summary>
    public event Action? Finished;

    public void Start(RunPlan planned, int cap, bool goHome, string projectName = "", long? keepAtLeast = null, RunContext? about = null, IReadOnlyList<CollectNeed>? collect = null, ShoppingPlanner.Carry? carry = null)
    {
        if (!Running)
        {
            Quiet = about?.Quiet == true;
            Unsaid = null;
            Asks = null;
        }

        // Gil merchants first, then the exchanges, as one route.
        var stops = new ShoppingRoute<Merchant>([.. planned.Merchants.Stops, .. planned.Exchanges.Stops], [.. planned.Merchants.Unreachable, .. planned.Exchanges.Unreachable]);
        if (!Running && Refused(stops.Stops.Count == 0 && planned.Market.Count == 0 ? AutomatedAction.CollectNow : AutomatedAction.StartRun))
        {
            return;
        }

        if (Running || (stops.Stops.Count == 0 && planned.Market.Count == 0 && collect is not { Count: > 0 }))
        {
            return;
        }

        // Normally done right after the login. A run that starts must never write over another one's ledger.
        RecoverLedger();
        Quiet = about?.Quiet == true;
        if (WatchLateArrival())
        {
            TellError("The run didn't start: a purchase of the last run has just arrived, so the plan has changed. Check the plan and start again.", "EstateKeeper");
            return;
        }

        if (host.Data.ActiveRun is { Blocked: true } open && open.ContentId == game.ContentId)
        {
            TellError("An earlier shopping run left a purchase in doubt. Open the shopping run window (/estate shop) and answer whether it was bought, then start again.", "EstateKeeper");
            return;
        }

        if (!game.IsLoggedIn || game.Position is null)
        {
            // Gil and bags read as nothing on the login screen.
            TellError("Log in with your character before starting a shopping run.", "EstateKeeper");
            return;
        }

        var gil = game.Gil;
        var cheapest = planned.Total;
        var keep = Math.Max(0, keepAtLeast ?? host.Configuration.ShoppingMinGil);
        if (cheapest > 0 && SpendGuard.RefuseStart(cheapest, gil, keep) is { } refused)
        {
            Plugin.Log.Information($"{Tag} not started: {refused}");
            TellError(keep > 0 ? $"{refused} You can lower \"Keep\" in Shopping, under Plan." : refused, "EstateKeeper");
            return;
        }

#if DEV_BUILD
        if (TestLimit?.Begin(cheapest, carry?.SpentBefore ?? 0, gil) is { } overLimit)
        {
            Plugin.Log.Information($"{Tag} not started: {overLimit}");
            TellError($"Test run not started: {overLimit}.", "EstateKeeper");
            return;
        }

#endif
        route = stops;
        merchantCount = stops.Stops.Count;
        ProjectName = projectName;
        Paused = false;
        PausePending = false;
        CheapestSeen = null;
        Planned = (stops.Stops.Sum(st => st.Pieces) + planned.Market.Sum(m => m.Items.Sum(i => i.Quantity)), planned.Total);
        PlannedCurrency = planned.CurrencyCosts;
        market = [.. planned.Market];
        alternatives = planned.Alternatives.ToDictionary(p => p.Key, p => p.Value);
        tried.Clear();
        foreach (var need in market.SelectMany(m => m.Items))
        {
            Tried(need.Key).Add(need.World);
        }
        capPercent = cap;

        // The extra pieces the plan allowed, so the run picks listings the way the planner did.
        var runList = about?.ProjectId is { } listId ? host.Data.DecorProjects.FirstOrDefault(p => p.Id == listId) : null;
        runPrefs = host.PreferencesFor(runList) with { TolerancePercent = cap };
        fallbackNoted.Clear();
        maxExcess = Math.Max(0, runPrefs.MaxExcess);

        // A run that continues an interrupted one may spend what that run left of its limit, and no more.
        // Its price ceilings count from the prices first authorised, so they can't climb from run to run.
        spendLimit = carry is not null ? Math.Max(0, carry.Limit) : Math.Min(SpendGuard.Limit(cheapest, cap), about?.Limit ?? long.MaxValue);
#if DEV_BUILD
        spendLimit = TestLimit?.Lower(spendLimit) ?? spendLimit;
#endif
        originalLimit = carry?.FirstLimit ?? 0;
        spentBefore = carry?.SpentBefore ?? 0;
        limitRaised = carry?.Raised ?? false;
        leftOut = carry?.Declined ?? [];
        if (carry?.FirstPrices is { Count: > 0 } firstPrices)
        {
            market = [.. market.Select(m => m with
            {
                Items = [.. m.Items.Select(i => firstPrices.TryGetValue(i.Key, out var was) && was > 0
                    ? i with { Planned = was, Ceiling = runPrefs.FallbackCeilingFor(was) ?? 0 }
                    : i)],
            })];
        }

        keepGil = keep;
        returnHome = goHome;
        wentHome = false;
        homeWorld = game.HomeWorld;
        results.Clear();
        ResetDropOff();
        notice = null;
        context = about;
        stopReason = null;
        seenWorlds.Clear();
        itemIds.Clear();
        plannedPieces.Clear();
        LastRecord = null;
        foreach (var (name, quantity) in stops.Stops.SelectMany(st => st.Items.Select(i => (i.Name, i.Quantity)))
                     .Concat(planned.Market.SelectMany(m => m.Items.Select(i => (i.Name, i.Quantity)))))
        {
            plannedPieces[name] = plannedPieces.GetValueOrDefault(name) + quantity;
        }

        foreach (var need in stops.Stops.SelectMany(st => st.Items))
        {
            itemIds[need.Name] = need.ItemId;
        }

        foreach (var need in planned.Market.SelectMany(m => m.Items))
        {
            itemIds[need.Name] = need.Key;
        }

        // Pieces the player declined in the review are in the report from the start, with why.
        foreach (var piece in leftOut)
        {
            itemIds[piece.Name] = piece.ItemId;
            results.Add(new ShoppingResult(piece.Name, piece.Quantity, 0, 0, piece.Where, piece.Reason));
        }

        haveBefore = about?.Completion?.Invoke();
        listsBefore.Clear();
        listsBefore.AddRange(about?.Lists.Select(l => l.Completion()) ?? []);
        BeginLedger(cheapest);
        pendingReplans.Clear();
        afterReplan = null;
        stopIndex = 0;
        marketIndex = 0;
        ForgetReach();
        Report = null;
        Plugin.Log.Information($"{Tag} start: {route.Stops.Count(s => !s.Vendor.Exchange)} merchants, {route.Stops.Count(s => s.Vendor.Exchange)} exchanges, {market.Count} worlds, about {cheapest:N0} gil with tax, limit {spendLimit:N0}, keeping {keepGil:N0}, cap {cap}%");
        if (route.Stops.Count == 0 && market.Count == 0)
        {
            Tell($"Collecting {collect?.Sum(c => c.Quantity) ?? 0} pieces from your retainers. Click Stop in the shopping run window to stop.", "EstateKeeper");
        }
        else
        {
            // Exchanges are named apart, with what they cost in their currency (DalamudQA recheck of PR 25).
            var gilShops = route.Stops.Count(s => !s.Vendor.Exchange);
            var exchangeStops = route.Stops.Count - gilShops;
            var parts = new List<string>();
            if (gilShops > 0)
            {
                parts.Add($"{gilShops} merchant{(gilShops == 1 ? string.Empty : "s")}");
            }

            if (exchangeStops > 0)
            {
                parts.Add($"{exchangeStops} exchange{(exchangeStops == 1 ? string.Empty : "s")}");
            }

            if (market.Count > 0 || parts.Count == 0)
            {
                parts.Add($"{market.Count} market board{(market.Count == 1 ? string.Empty : "s")}");
            }

            var costs = new List<string>();
            if (cheapest > 0 || planned.CurrencyCosts.Count == 0)
            {
                costs.Add($"{cheapest:N0} gil");
            }

            costs.AddRange(planned.CurrencyCosts.Select(c => $"{c.Value:N0} {c.Key}"));
            var joined = parts.Count > 1 ? $"{string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}" : parts[0];
            Tell($"Shopping run started: {joined}, about {string.Join(" and ", costs)}. Click Stop in the shopping run window to stop.", "EstateKeeper");
        }
        if (!BeginCollect(collect))
        {
            BeginStops();
        }

        Started?.Invoke();
    }

    /// <summary>Stops the run, with an optional reason for chat.</summary>
    public void Stop(string? reason = null)
    {
        if (step == Step.Idle)
        {
            return;
        }

        StopWalking();
        if (game.TravelBusy)
        {
            game.AbortTravel();
        }

        CountLanded();
        RecordUnfinished(reason ?? "you stopped the run");
        stopReason = reason ?? "you stopped the run";
        Plugin.Log.Information($"{Tag} stopped: {reason ?? "by the player"}");
        // Some reasons begin with "stopped before" an item, and then that is said once.
        var status = reason is null ? "Shopping run stopped." : reason.StartsWith("stopped ", StringComparison.Ordinal) ? $"Shopping run {reason}" : $"Shopping run stopped: {reason}";
        if (reason is not null)
        {
            TellError(status, "EstateKeeper");
        }

        Finish(status, said: reason is not null);
    }

    /// <summary>Writes "not bought" lines for everything the run hadn't got to.</summary>
    private void RecordUnfinished(string why)
    {
        var at = route is not null && IsMerchantStep(step) && stopIndex < route.Stops.Count
            ? route.Stops[stopIndex].Vendor.Vendor.Name
            : marketIndex < market.Count ? market[marketIndex].World : null;
        var later = at is null ? why : $"not reached: the run stopped at {at} ({why.TrimEnd('.')})";
        if (route is not null && (IsMerchantStep(step) || (step == Step.Deposit && dropFromMerchant)))
        {
            for (var s = stopIndex; s < route.Stops.Count; s++)
            {
                var stop = route.Stops[s];
                for (var i = s == stopIndex ? itemIndex : 0; i < stop.Items.Count; i++)
                {
                    var need = stop.Items[i];
                    var bought = s == stopIndex && i == itemIndex ? boughtOfItem : 0;
                    results.Add(MerchantResult(stop, need, bought, bought >= need.Quantity ? null : s == stopIndex ? why : later));
                }
            }
        }

        var firstWorld = IsMerchantStep(step) ? 0 : marketIndex;
        for (var w = firstWorld; w < market.Count; w++)
        {
            var stop = market[w];
            for (var i = w == marketIndex && !IsMerchantStep(step) ? itemIndex : 0; i < stop.Items.Count; i++)
            {
                var need = stop.Items[i];
                var current = w == marketIndex && i == itemIndex && !IsMerchantStep(step);
                var here = w == marketIndex && !IsMerchantStep(step);
                var bought = current ? boughtOfItem : 0;
                results.Add(new ShoppingResult(need.Name, need.Quantity, bought, current ? spentOfItem : 0, stop.World, bought >= need.Quantity ? null : here ? why : later));
            }
        }
    }

    private static bool IsMerchantStep(Step s) => s is Step.Travel or Step.Shard or Step.HousingShard or Step.Walk or Step.Talk or Step.Menu or Step.Buy or Step.Confirm;

    // "said" is whether chat has just told the player that the run stopped, and why.
    private void Finish(string status, bool said = false)
    {
        CloseCollect("the run stopped before collecting it");
        SaveRecord();
        CloseLedger();
        Paused = false;
        PausePending = false;
        step = Step.Idle;
        route = null;
        market = [];
        Status = status;
        Report = results.ToList();
        ReportAt = DateTimeOffset.UtcNow;
        // Counted per item from the record: a fallback world repeats an item's line, so the lines would count it twice.
        var wanted = LastRecord?.Wanted ?? results.Sum(r => r.Wanted);
        var bought = results.Sum(r => r.Bought);
        var spent = results.Where(r => r.Currency is null).Sum(r => r.Spent);
        var missed = LastRecord?.Unresolved().Count ?? results.Count(r => r.Bought < r.Wanted);
        Plugin.Log.Information($"{Tag} report: bought {bought} of {wanted} for {spent:N0} gil, {missed} lines short");
        // What it cost: gil, the currencies, or both (PR 37 QA: an exchange-only run said "for 0 gil").
        var currencies = results.Where(r => r.Currency is not null && r.Spent > 0).GroupBy(r => r.Currency!).Select(g => $"{g.Sum(r => r.Spent):N0} {g.Key}").ToList();
        var cost = currencies.Count == 0 ? $"{spent:N0} gil" : spent == 0 ? string.Join(" and ", currencies) : $"{spent:N0} gil and {string.Join(" and ", currencies)}";
        cost += LastRecord?.TeleportFees is > 0 and var trips ? $", plus {trips:N0} gil in teleport fees" : string.Empty;
        // A run the player or a problem stopped says so, not "finished" (DalamudQA, 2026-12-19).
        var ended = said ? "The shopping run" : LastRecord?.StoppedBecause is { Length: > 0 } ? "Shopping run stopped:" : "Shopping run finished:";
        if (wanted > 0 || Collected.Count == 0)
        Tell(missed == 0
            ? $"{ended} bought {(bought == 1 ? "the 1 piece" : $"all {bought} pieces")} for {cost}."
            : $"{ended} bought {bought} of {wanted} pieces for {cost}. {missed} item{(missed == 1 ? " wasn't" : "s weren't")} fully bought: the report is in the shopping run window.", "EstateKeeper");
        if (Unresolved.Count is > 0 and var open)
        {
            TellError($"{(open == 1 ? "1 purchase is" : $"{open} purchases are")} in doubt and not counted yet. Open the shopping run window (/estate shop) and answer whether {(open == 1 ? "it was" : "they were")} bought.", "EstateKeeper");
        }

        if (HandedToRetainers > 0)
        {
            Tell($"{HandedToRetainers} of those pieces {(HandedToRetainers == 1 ? "is" : "are")} with your retainers.", "EstateKeeper");
        }

#if DEV_BUILD
        TestLimit?.End();
#endif
        Finished?.Invoke();
    }

    private string CurrentWorld() =>
        game.CurrentWorld;

    /// <summary>
    /// Gets a value indicating whether a logout right now is the run's own: Lifestream is moving the character, and
    /// a trip to another data centre goes through the login screen.
    /// </summary>
    public bool TravelLogout => Running && game.TravelBusy;

    private long loggedOutIdleSince;

    /// <summary>
    /// Moves the run on. Called every frame; works a few times a second. Nothing that goes wrong in here may leave the
    /// character walking or travelling with no run in charge: an unexpected error stops the run and keeps its purchases.
    /// </summary>
    public void Tick()
    {
        try
        {
            TickRun();
        }
        catch (Exception ex)
        {
            FailSafely(ex);
        }
    }

    /// <summary>Gets the last unexpected error, as its type and where it happened (no message: it can hold paths), for bug reports.</summary>
    public string? LastFailure { get; private set; }

    private long failureLoggedAt;

    // An error outside the steps' own catch (Renomaly, 2026-12-16: unexpected failures must stop safely and keep the
    // records). Stop writes the report and closes the ledger; if even that fails, the run is cut off like an unload, so
    // the ledger stays open and the next start reports it as interrupted with every purchase in it.
    private void FailSafely(Exception ex)
    {
        LastFailure = Troubles.Describe(ex);
        Troubles.Note(ex);
        if (game.Now - failureLoggedAt > 60_000 || Running)
        {
            failureLoggedAt = game.Now;
            Plugin.Log.Error(ex, $"{Tag} unexpected error");
        }

        if (!Running)
        {
            return;
        }

        try
        {
            Stop($"something unexpected went wrong ({ex.GetType().Name}). Everything bought so far is {(Quiet ? "counted" : "in the report; \"Copy details for a bug report\" in the run window helps us fix it")}.");
        }
        catch (Exception inner)
        {
            Plugin.Log.Error(inner, $"{Tag} couldn't stop cleanly; cutting the run off");
            try
            {
                Unload($"an unexpected error ({ex.GetType().Name})");
            }
            catch (Exception last)
            {
                Plugin.Log.Error(last, $"{Tag} couldn't cut the run off either");
                step = Step.Idle;
            }
        }
    }

    private void TickRun()
    {
        RecoverLedger();
        WatchLateArrival();

        // The beta was turned off (or never accepted) while a run is under way: it ends before any more steps run.
        if (gate.MustStop(Running))
        {
            Stop(ShoppingAutomation.TurnedOff);
            return;
        }

        // Logged out with no trip under way for a minute: the transfer didn't finish. The run ends as interrupted,
        // so the next login reports it and Continue run can pick it up.
        if (Running && !game.IsLoggedIn)
        {
            if (game.TravelBusy)
            {
                loggedOutIdleSince = 0;
            }
            else if (loggedOutIdleSince == 0)
            {
                loggedOutIdleSince = game.Now;
            }
            else if (game.Now - loggedOutIdleSince > 60_000)
            {
                loggedOutIdleSince = 0;
                Unload("the data centre transfer didn't finish and left the character logged out");
                return;
            }
        }
        else
        {
            loggedOutIdleSince = 0;
        }

        if (Running)
        {
            host.WantLivePrices(market.SelectMany(m => m.Items).Select(i => i.ItemId));
        }

        var territory = game.Territory;
        if (territory != lastTerritory || Busy)
        {
            lastTerritory = territory;
            settledFrom = game.Now;
        }

        // What the player spends while the run is paused isn't a teleport's.
        if (Paused)
        {
            fees.Stop();
        }
        else
        {
            CountFee();
        }

        if (step == Step.Idle || Paused || game.Now < nextTick)
        {
            return;
        }

        // A pause waits for a purchase in progress and any teleport, then holds where the player is.
        if (PausePending && step is not (Step.Purchase or Step.Confirm) && !Busy)
        {
            PausePending = false;
            Paused = true;
            StopWalking();
            Status = $"Paused · {Status}";
            Plugin.Log.Information($"{Tag} paused");
            return;
        }

        if (HeldForDanger())
        {
            return;
        }

        nextTick = game.Now + 250;
        try
        {
            if (game.InCombat)
            {
                Stop("you're in combat.");
                return;
            }

            if (game.InDuty)
            {
                Stop("you're in a duty.");
                return;
            }

            switch (step)
            {
                case Step.World:
                    ChangeWorld();
                    return;
                case Step.Board:
                    WalkToBoard();
                    return;
                case Step.Search:
                    Search();
                    return;
                case Step.Purchase:
                    AwaitPurchase();
                    return;
                case Step.Home:
                    GoHome();
                    return;
                case Step.Deposit:
                    DropOff();
                    return;
            }

            if (route is null)
            {
                return;
            }

            var stop = route.Stops[stopIndex];
            switch (step)
            {
                case Step.Travel:
                    Travel(stop);
                    break;
                case Step.Shard:
                    TakeShard(stop);
                    break;
                case Step.HousingShard:
                    TakeHousingShard(stop);
                    break;
                case Step.Walk:
                    Walk(stop);
                    break;
                case Step.Talk:
                    Talk(stop);
                    break;
                case Step.Menu:
                    PickMenu(stop);
                    break;
                case Step.Buy:
                    Buy(stop);
                    break;
                case Step.Confirm:
                    Confirm(stop);
                    break;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, $"{Tag} failed");
            LastFailure = Troubles.Describe(ex);
        Troubles.Note(ex);
            Stop($"something unexpected went wrong ({ex.GetType().Name}). Everything bought so far is {(Quiet ? "counted" : "in the report; \"Copy details for a bug report\" in the run window helps us fix it")}.");
        }
    }

    private bool Busy =>
        game.BetweenAreasOrCasting
        || game.TravelBusy;

    internal static string Clean(string text) => new string(text.Where(c => !char.IsControl(c) && c != '￼').ToArray()).Trim();

    private long Elapsed => game.Now - stepStarted;

    private void Go(Step next, string? status = null)
    {
        if (next != step)
        {
            noNpcSince = null;
            watch.Begin(game.Now);
            walkStuck = 0;
            walkAsked = null;
            round.Forget();
            looking.Forget();
            mountTried = false;
        }

        // A merchant whose shop has to be opened by hand is still waited for in the menu step.
        if (next is not Step.Menu)
        {
            Asks = null;
        }

        step = next;
        stepStarted = game.Now;
        if (status is not null)
        {
            Status = status;
        }

        Plugin.Log.Information($"{Tag} {next}: {Status}");
    }

    private void BeginStop()
    {
        var stop = route!.Stops[stopIndex];
        itemIndex = 0;
        boughtOfItem = 0;
        travelStarted = false;
        travelBusySeen = false;
        walkStarted = false;
        shardAsked = false;
        shardAsks = 0;
        menuTried = false;
        pageStep = 0;
        menusPicked.Clear();
        menuPickedAt = 0;
        housingShardSent = false;
        housingShardRow = 0;
        shardHops = 0;
        mustHop = false;
        ForgetWayOut();
        cityHop = null;
        hoppedInTown = false;
        hopChecked = false;
        nextTalk = 0;
        talkTries = 0;
        loggedAetheryte = false;

        // An exchange the balance can't pay for even one piece at is skipped before travelling there, so the run
        // doesn't go to Mor Dhona to buy nothing (DalamudQA recheck of PR 30, 2026-12-18).
        if (stop.Vendor.Exchange && stop.Items.Count > 0 && game.CurrencyCount(stop.Vendor.Currency) is var held && stop.Items.All(i => i.UnitPrice > held))
        {
            SkipMerchant($"not enough {stop.Vendor.CurrencyName ?? "currency"}: you have {held:N0}, one costs {stop.Items.Min(i => i.UnitPrice):N0}");
            return;
        }

        Go(Step.Travel, $"Going to {stop.Vendor.Vendor.Label} ({stopIndex + 1} of {route.Stops.Count})");
    }

    /// <summary>
    /// Gives up on the current merchant only: their lines go in the report with the reason, and the run carries on
    /// with the next stop (DalamudQA real run, 2026-12-18: one merchant whose shop never opened stopped the whole run,
    /// and the next merchant's line blamed the first).
    /// </summary>
    private void SkipMerchant(string why)
    {
        var stop = route!.Stops[stopIndex];
        for (var i = itemIndex; i < stop.Items.Count; i++)
        {
            var need = stop.Items[i];
            var bought = i == itemIndex ? boughtOfItem : 0;
            results.Add(MerchantResult(stop, need, bought, why));
        }

        Plugin.Log.Information($"{Tag} skip {stop.Vendor.Vendor.Name}: {why}");
        Note($"Skipped {stop.Vendor.Vendor.Name}: {why}");
        Tell($"Skipped {stop.Vendor.Vendor.Name}: {why}", "EstateKeeper");
        StopWalking();
        game.Close("Talk");
        game.Close("SelectString");
        game.Close("SelectIconString");
        NextStop();
    }

    private void NextStop()
    {
        game.Close("Shop");
        game.Close("ShopExchangeCurrency");
        game.Close("InclusionShop");

        stopIndex++;
        if (stopIndex >= route!.Stops.Count)
        {
            route = null;
            BeginWorld();
            return;
        }

        BeginStop();
    }

    private void Travel(ShoppingStop<Merchant> stop)
    {
        if (Refused(AutomatedAction.Travel))
        {
            return;
        }

        var territory = game.Territory;
        if (territory == stop.Vendor.Vendor.Territory)
        {
            if (!Busy)
            {
                if (travelStarted)
                {
                    WardTripLanded(territory);
                }

                // In a housing district, always hop to the shard nearest the merchant first (Renomaly, 2026-12-14).
                if (PaissaMapping.DistrictWithId((int)territory) is not null && game.CanChangeWorld)
                {
                    Go(Step.HousingShard, $"Taking the aethernet to {stop.Vendor.Vendor.Name}");
                }
                else if (CityShardHop(stop.Vendor.Vendor) is { } hop)
                {
                    hopChecked = true;
                    cityHop = hop;
                    Go(Step.Shard, $"Taking the aethernet to {stop.Vendor.Vendor.Name}");
                }
                else
                {
                    Go(Step.Walk, $"Walking to {stop.Vendor.Vendor.Name}");
                }
            }

            return;
        }

        if (Busy)
        {
            travelBusySeen |= travelStarted;
            if (Elapsed > 120_000)
            {
                Stop($"the trip to {stop.Vendor.Vendor.Place} took too long.");
            }

            return;
        }

        if (travelStarted)
        {
            // Arrived at the shard's city: take the aethernet the rest of the way.
            // A teleport inside that city starts and ends in the same zone, so the zone alone doesn't say it's over: wait
            // for the cast and the load to be seen and settled, or for the cast to never have started.
            if (InShardsCity(stop.Vendor.Vendor, territory)
                && (travelBusySeen ? game.Now - settledFrom >= AethernetSettleMs : Elapsed > 10_000))
            {
                Go(Step.Shard, $"Taking the aethernet to {stop.Vendor.Vendor.Name}");
                return;
            }

            if (Elapsed > 30_000)
            {
                Stop($"couldn't get to {stop.Vendor.Vendor.Place}. Is its aetheryte attuned?");
            }

            return;
        }

        // Already by the aetheryte the teleport would land at: take the aethernet from here and save the fee.
        if (InShardsCity(stop.Vendor.Vendor, territory) && game.CanChangeWorld && NearAetheryte())
        {
            Go(Step.Shard, $"Taking the aethernet to {stop.Vendor.Vendor.Name}");
            return;
        }

        travelStarted = true;
        stepStarted = game.Now;
        if (PaissaMapping.DistrictWithId((int)stop.Vendor.Vendor.Territory) is { } district)
        {
            var world = game.CurrentWorld;
            Plugin.Log.Information($"{Tag} Lifestream to {district} ward 1, {world}");
            if (world.Length == 0 || !StartWardTrip(world, district, stop.Vendor.Vendor.Territory))
            {
                Stop($"couldn't start the trip to {stop.Vendor.Vendor.Place}.");
            }

            return;
        }

        var aetheryte = mainAetheryte.TryGetValue(stop.Vendor.Vendor.Territory, out var id) ? id
            : shardAetheryte.TryGetValue(stop.Vendor.Vendor.Territory, out var viaShard) ? viaShard.Main : 0u;
        if (aetheryte == 0)
        {
            Stop($"EstateKeeper can't travel to {stop.Vendor.Vendor.Place} by itself.");
            return;
        }

        Plugin.Log.Information($"{Tag} teleport to aetheryte {aetheryte}");
        if (!StartTeleport(aetheryte))
        {
            Stop($"the teleport to {stop.Vendor.Vendor.Place} didn't start.");
        }
    }

    // Whether a zone holds the main aetheryte of the city whose shards lead to the merchant.
    private bool InShardsCity(ItemSources.Vendor vendor, uint territory) =>
        shardAetheryte.TryGetValue(vendor.Territory, out var shard)
        && aetherytes.FirstOrDefault(a => a.RowId == shard.Main) is { } main && main.Territory == territory;

    // Near enough for Lifestream to take the aethernet from here. It walks up to a main aetheryte from 30 yalms (as
    // WalkingToWorldAetheryte uses; a teleport lands further out than 12, Renomaly, 2026-12-19), but uses a shard only
    // from within 11. From further it answers "Destination could not be found" (DalamudQA on PR 103).
    private bool NearAetheryte() =>
        game.Position is { } me
        && game.TargetableObjects().Any(o => o.Kind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Aetheryte
            && Vector3.Distance(o.Position, me) < (mainAetheryte.TryGetValue(game.Territory, out var main) && o.BaseId == main ? 30f : 11f));

    /// <summary>
    /// Gets the aethernet shard in the merchant's zone nearest to them, so the run doesn't take the zone's first shard and
    /// walk across town (Renomaly's scrip exchange run went to the far end of Ul'dah, 2026-12-19). Shards without a
    /// map marker come last; null when the zone has none.
    /// </summary>
    internal uint? NearestShard(ItemSources.Vendor vendor)
    {
        if (!shardsIn.TryGetValue(vendor.Territory, out var shards) || shards.Count == 0)
        {
            return null;
        }

        var at = new Vector2(vendor.X, vendor.Z);
        return shards.MinBy(s => s.Position is { } p ? Vector2.DistanceSquared(p, at) : float.MaxValue)!.RowId;
    }

    // The shard of a hop inside the zone you're already in, or null; and whether one just landed.
    private uint? cityHop;
    private bool hoppedInTown;
    private bool hopChecked;

    /// <summary>
    /// Gets the shard to hop to when the merchant is across the zone you're standing in and you're next to an aetheryte
    /// or shard: Lifestream's aethernet is quicker than the walk (Renomaly's scrip exchange run from the Lower Decks
    /// aetheryte walked to the exchange, 2026-12-19). Null when walking is as good, or Lifestream can't hop from here.
    /// </summary>
    internal uint? CityShardHop(ItemSources.Vendor vendor)
    {
        if (!game.CanChangeWorld || game.Position is not { } me || vendor.Territory != game.Territory
            || NearestShard(vendor) is not { } shard
            || shardsIn.GetValueOrDefault(vendor.Territory)?.FirstOrDefault(a => a.RowId == shard)?.Position is not { } shardAt)
        {
            return null;
        }

        if (!NearAetheryte())
        {
            return null;
        }

        var at = new Vector2(vendor.X, vendor.Z);
        var walk = Vector2.Distance(new Vector2(me.X, me.Z), at);
        return Vector2.Distance(shardAt, at) + 40f < walk ? shard : null;
    }

    // How long nothing must have been casting or loading before the aethernet is asked for. A teleport has a gap between
    // its cast and its loading screen: Lifestream, asked in it, set off for the aetheryte, lost its way in the load and
    // timed out 30 s later (DalamudQA's two runs at Ul'dah, 2026-12-23).
    private const long AethernetSettleMs = 1_500;

    // How long Lifestream must have been idle, with the player still in the old zone, before a hop counts as failed.
    private const long AethernetFailedMs = 4_000;

    private const int MostShardAsks = 3;
    private bool shardAsked;
    private int shardAsks;

    private void TakeShard(ShoppingStop<Merchant> stop)
    {
        if (Refused(AutomatedAction.Travel))
        {
            return;
        }

        if (cityHop is { } hop)
        {
            HopInCity(stop, hop);
            return;
        }

        if (game.Territory == stop.Vendor.Vendor.Territory && !Busy)
        {
            walkStarted = false;
            Go(Step.Walk, $"Walking to {stop.Vendor.Vendor.Name}");
            return;
        }

        if (Busy)
        {
            return;
        }

        var idle = game.Now - settledFrom;
        if (idle < AethernetSettleMs)
        {
            return;
        }

        if (shardAsked)
        {
            if (idle < AethernetFailedMs || Elapsed < AethernetFailedMs)
            {
                return;
            }

            // Lifestream gave up. Ask again, from right beside the aetheryte.
            Plugin.Log.Information($"{Tag} the aethernet hop didn't happen (try {shardAsks} of {MostShardAsks})");
            if (shardAsks >= MostShardAsks)
            {
                Stop($"the aethernet to {stop.Vendor.Vendor.Place} didn't work. Take it yourself, then start the run again.");
                return;
            }

            shardAsked = false;
            stepStarted = game.Now;
        }

        if (shardAsks > 0 && WalkingUpToAetheryte())
        {
            return;
        }

        if (GettingOffMount())
        {
            return;
        }

        if (NearestShard(stop.Vendor.Vendor) is not { } shard)
        {
            Stop($"EstateKeeper can't travel to {stop.Vendor.Vendor.Place} by itself.");
            return;
        }

        shardAsked = true;
        shardAsks++;
        stepStarted = game.Now;
        Status = $"Taking the aethernet to {stop.Vendor.Vendor.Name}";
        Plugin.Log.Information($"{Tag} aethernet shard {shard}");
        if (!game.AethernetTeleport(shard))
        {
            Stop($"Lifestream couldn't take the aethernet to {stop.Vendor.Vendor.Place}. It needs you next to an aetheryte.");
        }
    }

    // Walks right up to this zone's main aetheryte, near enough that Lifestream needn't walk at all (it uses one from
    // within 11 yalms). Returns true while walking; gives up after 20 s and lets Lifestream try from where the player is.
    private bool WalkingUpToAetheryte()
    {
        if (!game.CanWalk || game.Position is not { } me || !mainAetheryte.TryGetValue(game.Territory, out var row)
            || game.TargetableObjects().FirstOrDefault(o => o.Kind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Aetheryte && o.BaseId == row) is not { } stone)
        {
            return false;
        }

        if (Vector3.Distance(me, stone.Position) <= 9f || Elapsed > 20_000)
        {
            StopWalking();
            return false;
        }

        Status = "Walking to the aetheryte";
        WalkWithNavmesh(stone.Position, "the aetheryte", 6f);
        return true;
    }

    // Hops to a shard in the zone you're in, then walks; if the hop doesn't happen, the run walks instead.
    private void HopInCity(ShoppingStop<Merchant> stop, uint hop)
    {
        if (Busy)
        {
            return;
        }

        var shardAt = shardsIn.GetValueOrDefault(stop.Vendor.Vendor.Territory)?.FirstOrDefault(a => a.RowId == hop)?.Position;
        var arrived = walkStarted && shardAt is { } p && game.Position is { } me && Vector2.Distance(new Vector2(me.X, me.Z), p) <= 25f;
        // Lifestream says yes to a hop it then can't make, so once it has sat idle for a few seconds the run walks
        // (DalamudQA on PR 103 and PR 105: it stood there for 20).
        if (arrived || (walkStarted && Elapsed > AethernetFailedMs && game.Now - settledFrom > AethernetFailedMs))
        {
            Plugin.Log.Information($"{Tag} aethernet in town: {(arrived ? "arrived" : "no hop, walking")}");
            hoppedInTown = arrived;
            hopChecked = true;
            cityHop = null;
            walkStarted = false;
            Go(Step.Walk, $"Walking to {stop.Vendor.Vendor.Name}");
            return;
        }

        if (!walkStarted)
        {
            walkStarted = true;
            Plugin.Log.Information($"{Tag} aethernet shard {hop} in town");
            if (!game.AethernetTeleport(hop))
            {
                cityHop = null;
                walkStarted = false;
                Go(Step.Walk, $"Walking to {stop.Vendor.Vendor.Name}");
            }
        }
    }

    private bool housingShardSent;
    private bool housingShardBusySeen;
    private bool loggedAetheryte;
    private Vector2 housingShardAt;

    /// <summary>
    /// Hops to the residential aethernet shard nearest the merchant, then walks. Skipped when the player already stands
    /// closer to the merchant than that shard; when Lifestream can't hop from here, the run walks instead.
    /// </summary>
    private void TakeHousingShard(ShoppingStop<Merchant> stop)
    {
        if (Refused(AutomatedAction.Travel))
        {
            return;
        }

        if (Busy)
        {
            // Lifestream is walking to the aetheryte, using it, or the hop is loading.
            housingShardBusySeen |= housingShardSent;
            wardTripBusySeen |= wardTripOn;
            if (wardTripOn && Elapsed > 120_000)
            {
                Stop($"the trip to {stop.Vendor.Vendor.Place} took too long.");
            }

            return;
        }

        if (game.Position is not { } me || WayOutUnderWay(me))
        {
            return;
        }

        // Only as it sets off: the way to a shard can cross the edge of somebody's plot.
        if (!housingShardSent && !yardLooked)
        {
            yardLooked = true;
            if (LeavingYard(me))
            {
                return;
            }
        }

        if (housingShardSent)
        {
            // Lifestream accepts the hop at once but may take a few seconds to start it (Renomaly's log, 2026-12-14:
            // the run walked off 3 s after the request, before the hop happened). Walk only once the hop is over:
            // a load was seen and the zone settled, or the player stands by the shard; give up after 30 s.
            var nearShard = Vector2.Distance(new Vector2(me.X, me.Z), housingShardAt) < 25f;
            var hopped = (housingShardBusySeen && game.Now - settledFrom > 1_500) || nearShard;
            if (!hopped)
            {
                if (Elapsed > 30_000)
                {
                    Plugin.Log.Information($"{Tag} shard hop didn't happen in 30 s, walking");
                    Go(Step.Walk, $"Walking to {stop.Vendor.Vendor.Name}");
                }

                return;
            }

            // The nearest shard can be on a terrace with no way up to the merchant (the Goblet's subdivision,
            // Renomaly's log, 2026-12-22): ask before walking, and take the next shard when there's none.
            var here = stop.Vendor.Vendor;
            var reach = CanReach(me, host.NearestSpot(here, me) ?? new Vector3(here.X, here.Y, here.Z));
            if (reach == WayThere.Waiting)
            {
                return;
            }

            if (reach == WayThere.No && housingShardRow != 0)
            {
                DeadEnds(here).Add(housingShardRow);
                if (shardHops < MostShardHops && BestShard(here) is not null)
                {
                    Plugin.Log.Information($"{Tag} no way to walk to the merchant from shard {housingShardRow}; trying another");
                    shardHops++;
                    mustHop = true;
                    housingShardSent = false;
                    loggedAetheryte = false;
                    stepStarted = game.Now;
                    return;
                }
            }

            Plugin.Log.Information($"{Tag} shard hop done, walking (way there: {reach})");
            Go(Step.Walk, $"Walking to {here.Name}");
            return;
        }

        var vendor = stop.Vendor.Vendor;
        var target = host.NearestSpot(vendor, me) ?? new Vector3(vendor.X, vendor.Y, vendor.Z);
        var shard = BestShard(vendor);
        var mine = Vector2.Distance(new Vector2(me.X, me.Z), new Vector2(target.X, target.Z));
        if (shard is not { } found || (!mustHop && mine <= found.Distance + 5f))
        {
            var reach = shard is null || Vector3.Distance(me, target) <= InteractRange ? WayThere.Yes : CanReach(me, target);
            if (reach == WayThere.Waiting)
            {
                return;
            }

            if (reach != WayThere.No)
            {
                Plugin.Log.Information($"{Tag} no shard hop: {mine:0.0} yalms from the merchant{(shard is { } s ? $", nearest shard {s.Shard.Name} is {s.Distance:0.0}" : ", no shard found")}");
                Go(Step.Walk, $"Walking to {vendor.Name}");
                return;
            }

            Plugin.Log.Information($"{Tag} {mine:0.0} yalms from the merchant, but no way to walk there from here");
            mustHop = true;
            stepStarted = game.Now;
            return;
        }

        var nearest = found.Shard;

        // Lifestream only hops from within 4.6 yalms of an aetheryte or shard in a housing district ("Destination could
        // not be found (3)" otherwise, Renomaly's test 2026-12-14). Walk to one first.
        // The shortest walk counts, not the straight line, and there's no distance limit when there is a way: from a
        // house 74 yalms from the nearest shard the run walked right round the ward instead (Renomaly, 2026-12-22).
        if (!loggedAetheryte)
        {
            if (!PickShardToWalkTo(me))
            {
                return;
            }

            loggedAetheryte = true;
            stepStarted = game.Now;
        }

        if (noWayToAnyShard)
        {
            FindWayOut(me, vendor);
            return;
        }

        var aetheryte = shardToWalkTo;
        if (aetheryte is { } stone && Vector3.Distance(me, stone) > 4f)
        {
            if (Elapsed > 90_000)
            {
                Plugin.Log.Information($"{Tag} no shard hop: still {Vector3.Distance(me, stone):0.0} yalms from the aetheryte");
                Go(Step.Walk, $"Walking to {vendor.Name}");
                return;
            }

            Status = "Walking to the aetheryte";
            WalkWithNavmesh(stone, "the aetheryte", 3f);
            return;
        }

        StopWalking();
        if (GettingOffMount())
        {
            return;
        }

        if (aetheryte is null)
        {
            Plugin.Log.Information($"{Tag} no aetheryte to walk to; walking to the merchant");
            Go(Step.Walk, $"Walking to {vendor.Name}");
            return;
        }

        housingShardSent = true;
        housingShardBusySeen = false;
        housingShardAt = nearest.Position;
        housingShardRow = nearest.Row;
        stepStarted = game.Now;
        Plugin.Log.Information($"{Tag} housing shard {nearest.Row} {nearest.Name}, {found.Distance:0.0} yalms from the merchant (player {mine:0.0})");
        if (!game.HousingShard(nearest.Row))
        {
            Plugin.Log.Information($"{Tag} Lifestream refused the shard hop; walking");
            Go(Step.Walk, $"Walking to {vendor.Name}");
        }
    }

    private IEnumerable<Vector3> AetheryteObjects()
    {
        var shards = game.ShardObjectIds();
        return game.TargetableObjects()
            .Where(o => o.Kind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Aetheryte || shards.Contains(o.BaseId))
            .Select(o => o.Position);
    }

    private NpcSpot? FindNpc(ShoppingStop<Merchant> stop)
    {
        foreach (var obj in game.TargetableObjects())
        {
            if (obj.BaseId == stop.Vendor.Vendor.NpcId)
            {
                return new NpcSpot(obj.Handle, obj.Position);
            }
        }

        return null;
    }

    private void Walk(ShoppingStop<Merchant> stop)
    {
        if (game.Position is not { } me)
        {
            return;
        }

        // Right after a teleport the aetheryte isn't in the object list yet, so the hop check on arrival found none
        // and the run walked across the Lower Decks (Renomaly, 2026-12-19). Check again once the zone has settled,
        // before the first step, and only once per stop.
        if (!walkStarted && !hopChecked && game.Now - settledFrom >= 1_500 && !Busy)
        {
            hopChecked = true;
            if (CityShardHop(stop.Vendor.Vendor) is { } hop)
            {
                cityHop = hop;
                Go(Step.Shard, $"Taking the aethernet to {stop.Vendor.Vendor.Name}");
                return;
            }
        }

        var npc = FindNpc(stop);
        var target = npc?.Position
            ?? host.NearestSpot(stop.Vendor.Vendor, me)
            ?? new Vector3(stop.Vendor.Vendor.X, stop.Vendor.Vendor.Y, stop.Vendor.Vendor.Z);
        if (npc is not null && Vector3.Distance(me, target) <= InteractRange)
        {
            StopWalking();
            if (GettingOffMount())
            {
                return;
            }

            Go(Step.Talk, $"Talking to {stop.Vendor.Vendor.Name}");
            return;
        }

        // At the spot the game's data gives and no such merchant around: give up after a short wait for them to
        // appear, instead of walking in place until the 4-minute limit (DalamudQA check, 2026-12-18).
        if (npc is null && Vector3.Distance(me, target) <= InteractRange)
        {
            StopWalking();
            noNpcSince ??= game.Now;
            if (game.Now - noNpcSince > MerchantMissingMs)
            {
                var where = stop.Vendor.Vendor.Coords.Length > 0 ? $" ({stop.Vendor.Vendor.Coords})" : string.Empty;
                SkipMerchant($"{stop.Vendor.Vendor.Name} isn't where the game's data puts them{where}. Buy these from them yourself once you find them.");
                return;
            }

            Status = $"Looking for {stop.Vendor.Vendor.Name}";
            return;
        }

        noNpcSince = null;

        if (Elapsed > 240_000)
        {
            Stop($"couldn't reach {stop.Vendor.Vendor.Name}.");
            return;
        }

        if (!game.CanWalk)
        {
            if (!walkStarted)
            {
                walkStarted = true;
                game.OpenMap(stop.Vendor.Vendor.Territory, stop.Vendor.Vendor.Map, (int)(stop.Vendor.Vendor.X * 1000), (int)(stop.Vendor.Vendor.Z * 1000));
                AskFor($"Walk to {stop.Vendor.Vendor.Name} ({stop.Vendor.Vendor.Coords}). {game.HowToWalk} and EstateKeeper walks there for you.");
            }

            return;
        }

        WalkWithNavmesh(target, "the merchant");
    }

    private void StopWalking()
    {
        watch.Stopped();
        looking.Forget();
        game.StopWalking();
    }

    /// <summary>
    /// Keeps vnavmesh walking towards a point. vnavmesh answers false when it can't start a path; three refusals in a
    /// row stop the run with the reason instead of waiting for the step's time limit. MappingTheRealm says yes first and
    /// finds out later that there's no way, so three walks that never begin count as none.
    /// </summary>
    private void WalkWithNavmesh(Vector3 target, string what, float range = 2.5f)
    {
        if (Refused(AutomatedAction.Walk))
        {
            return;
        }

        // Right after a zone change vnavmesh can still answer with the previous zone's mesh, and a path planned on it
        // runs into a wall (Renomaly's log, 2026-12-14: walking began 0.25 s after arriving in Mist). Wait until the
        // zone has been settled for 4 seconds so vnavmesh has started loading the new one.
        if (game.Now - settledFrom < 4_000)
        {
            // An aethernet hop inside the zone has a loading screen too, but the zone stays (PR 36 QA).
            Status = hoppedInTown ? "Arriving at the shard" : "Waiting for the zone to load";
            watch.Wait(game.Now);
            return;
        }

        if (!game.NavReady)
        {
            if (game.NavBuildProgress is { } progress && progress >= 0 && progress < 1)
            {
                Status = $"{LoadingMap} ({progress:P0})";
            }

            return;
        }

        // The wait above changed the status: say where it's going again (DalamudQA: "Waiting for the zone to load"
        // stayed for 20 s while walking through Limsa).
        if (Status is "Waiting for the zone to load" or "Arriving at the shard" || Status?.StartsWith(LoadingMap, StringComparison.Ordinal) == true)
        {
            Status = $"Walking to {what}";
        }

        var distance = game.Position is { } me ? Vector3.Distance(me, target) : float.MaxValue;
        var now = game.Now;
        if (game.LooksAhead && game.Position is { } here)
        {
            WalkLooking(here, target, what, range, distance);
            return;
        }

        if (round.Looking)
        {
            watch.Wait(now);
            var onWay = round.Tick(now);
            if (onWay == true && game.Position is { } off)
            {
                watch.Sent(off, target, wayRound: true);
            }
            else if (onWay == false)
            {
                NoWayRound(what, distance);
            }

            return;
        }

        if (game.NavMoving)
        {
            // Not getting on while vnavmesh says it's moving: stuck on something its mesh doesn't know. Asked again it
            // answers with the same path, so look for a way round it, as plot travel does (Renomaly, 2026-12-25).
            if (game.Position is { } at && (game.NavHeld || watch.Stuck(at, distance, now, game.NavSearching)))
            {
                GoRound(at);
            }

            return;
        }

        // Or it ended the walk there by itself.
        if (game.Position is { } end && watch.EndedEarly(end, target, distance, range))
        {
            GoRound(end);
            return;
        }

        if (MountingUp(distance))
        {
            return;
        }

        if (!MayAskAgain(target, what, distance, range))
        {
            return;
        }

        round.Rejoin();
        Plugin.Log.Information($"{Tag} walk to {what} at {target} ({distance:0.0} yalms, territory {game.Territory}, navmesh ready {game.NavReady})");
        if (game.WalkTo(target, range))
        {
            walkStarted = true;
            walkRefusals = 0;
            watch.Wait(now);
            walkAsked = game.Position is { } from ? (from, target, now) : null;
            if (game.Position is { } start)
            {
                watch.Sent(start, target);
            }

            return;
        }

        if (++walkRefusals >= 3)
        {
            Stop($"couldn't find a way to walk to {what}. Check that vnavmesh or MappingTheRealm is up to date.");
        }

        void GoRound(Vector3 here)
        {
            StopWalking();
            watch.Wait(now);
            walkAsked = null;
            Plugin.Log.Information($"{Tag} stuck {distance:0.0} yalms from {what}, at {here}");
            if (!round.Look(here, target, now))
            {
                NoWayRound(what, distance);
            }
        }
    }

    // In a housing district it stops before it touches something, and doesn't go on without a way round.
    private void WalkLooking(Vector3 me, Vector3 target, string what, float range, float distance)
    {
        if (looking.Tick(me, target, range, what, mounting: () => MountingUp(distance)))
        {
            return;
        }

        if (!TryAnotherShardToWalkTo() && !TryAnotherShard() && !TryAnotherBell())
        {
            Stop($"found no free way to {what}, {distance:0} yalms away. Walk there yourself, then start the run again.");
        }
    }

    // Whether to ask for the same walk again. When the last one ended with the character still where it was, well short of
    // where it's going, it's asked again after a second. The third time there's no way: it takes another shard or bell, or
    // stops, instead of asking until the step's time limit.
    private bool MayAskAgain(Vector3 target, string what, float distance, float range)
    {
        if (walkAsked is not { } asked || game.Position is not { } me || distance <= range + 3f
            || Vector3.Distance(asked.From, me) > 1f || Vector3.Distance(asked.Target, target) > 1f)
        {
            walksNotBegun = 0;
            return true;
        }

        if (game.Now - asked.At < 1_000)
        {
            return false;
        }

        if (++walksNotBegun < 3)
        {
            return true;
        }

        Plugin.Log.Information($"{Tag} no way to {what} from {me}: three walks never began");
        walksNotBegun = 0;
        walkAsked = null;
        if (TryAnotherShardToWalkTo() || TryAnotherShard() || TryAnotherBell())
        {
            round.Forget();
        }
        else
        {
            Stop($"found no way to walk to {what}, {distance:0} yalms away. Walk there yourself, then start the run again.");
        }

        return false;
    }

    private bool WalkAlong(List<Vector3> points)
    {
        if (Refused(AutomatedAction.Walk) || !game.WalkAlong(points))
        {
            return false;
        }

        walkStarted = true;
        return true;
    }

    // It's stuck and there's no way round. When every way was tried, it takes another shard or bell at once, and stops when
    // there is none. When vnavmesh didn't answer, it walks the same path again first, three times at most.
    private void NoWayRound(string what, float distance)
    {
        walkStuck++;
        if (!round.GaveUp && walkStuck < 3)
        {
            return;
        }

        if (TryAnotherShardToWalkTo() || TryAnotherShard() || TryAnotherBell())
        {
            round.Forget();
        }
        else
        {
            Stop($"got stuck on the way to {what}, {distance:0} yalms away. Walk there yourself, then start the run again.");
        }
    }

    // When the run next tries to talk to the merchant, and how many tries it has made at this stop.
    private long nextTalk;
    private int talkTries;

    private void Talk(ShoppingStop<Merchant> stop)
    {
        if (Refused(AutomatedAction.Interact))
        {
            return;
        }

        if (game.IsOpen(stop.Vendor.Window))
        {
            Go(Step.Buy, $"Buying from {stop.Vendor.Vendor.Name}");
            return;
        }

        if (game.IsOpen("SelectString") || game.IsOpen("SelectIconString"))
        {
            Go(Step.Menu);
            return;
        }

        // Some merchants greet you first: click through what they say until their menu or shop opens.
        if (game.IsOpen("Talk"))
        {
            game.AdvanceTalk();
            return;
        }

        // Talk right away, then every 2 s until something opens: targeting the merchant, and every other try without
        // the line-of-sight check, as the market board and summoning bell do (DalamudQA, 2026-12-19: at the Limsa
        // scrip exchange, arrived facing away with the merchant half behind a pillar, the one line-of-sight try never
        // opened the shop). Too far away, it walks closer first.
        if (game.Now >= nextTalk)
        {
            nextTalk = game.Now + 2_000;
            if (FindNpc(stop) is { } npc)
            {
                var distance = game.Position is { } me ? Vector3.Distance(me, npc.Position) : float.MaxValue;
                if (distance > InteractRange && talkTries < 6)
                {
                    Plugin.Log.Information($"{Tag} {stop.Vendor.Vendor.Name} is {distance:0.0} yalms away: stepping closer");
                    walkStarted = false;
                    Go(Step.Walk, $"Walking to {stop.Vendor.Vendor.Name}");
                    talkTries++;
                    return;
                }

                var answer = game.Interact(npc.Handle, talkTries % 2 == 0, setTarget: true);
                Plugin.Log.Information($"{Tag} interact with {stop.Vendor.Vendor.Name} (try {talkTries + 1}, {distance:0.0} yalms, line of sight {talkTries % 2 == 0}): {answer}");
                talkTries++;
            }
            else
            {
                Plugin.Log.Information($"{Tag} {stop.Vendor.Vendor.Name} isn't in sight to talk to");
            }
        }

        if (Elapsed > 15_000)
        {
            AskFor($"Open {stop.Vendor.Vendor.Name}'s shop and EstateKeeper buys the list.");
            Go(Step.Menu);
        }
    }

    private void PickMenu(ShoppingStop<Merchant> stop)
    {
        if (Refused(AutomatedAction.Interact))
        {
            return;
        }

        if (game.IsOpen(stop.Vendor.Window))
        {
            Go(Step.Buy, $"Buying from {stop.Vendor.Vendor.Name}");
            return;
        }

        if (Elapsed > 60_000)
        {
            SkipMerchant($"{stop.Vendor.Vendor.Name}'s shop didn't open.");
            return;
        }

        if (game.IsOpen("Talk") && !game.IsOpen("SelectString") && !game.IsOpen("SelectIconString"))
        {
            game.AdvanceTalk();
            return;
        }

        // Left for the player (no line matched, or too many menus): wait for them to open the shop.
        if (menuTried)
        {
            return;
        }

        // Give a picked line a moment to close its menu before reading the next one.
        if (menusPicked.Count > 0 && game.Now - menuPickedAt < 800)
        {
            return;
        }

        var menuName = "SelectString";
        var entries = game.MenuEntries(menuName);
        if (entries is null)
        {
            menuName = "SelectIconString";
            entries = game.MenuEntries(menuName);
        }

        if (entries is null)
        {
            return;
        }

        // The same menu still showing after a pick: the game hasn't moved on yet.
        var key = menuName + ":" + string.Join("|", entries);
        if (menusPicked.Count > 0 && menusPicked[^1] == key)
        {
            return;
        }

        Plugin.Log.Information($"{Tag} menu: {string.Join(" | ", entries)}");
        var labels = host.MenuLabels(stop.Vendor.ShopId).Select(Clean).ToList();
        Plugin.Log.Information($"{Tag} looking for: {string.Join(" | ", labels)}");
        var index = Core.Shopping.MerchantMenu.Pick(entries, labels);
        if (index < 0 || menusPicked.Count >= MostMenus)
        {
            menuTried = true;
            Plugin.Log.Information($"{Tag} no menu line matches: {string.Join(" | ", labels)}");
            AskFor($"Pick the shop in {stop.Vendor.Vendor.Name}'s menu and EstateKeeper buys the list.");
            return;
        }

        menusPicked.Add(key);
        menuPickedAt = game.Now;
        Plugin.Log.Information($"{Tag} pick menu line {index}: {entries[index]}");
        game.FireCallbackInt(menuName, index);
    }

    private void Buy(ShoppingStop<Merchant> stop)
    {
        if (Refused(AutomatedAction.Purchase))
        {
            return;
        }

        if (stop.Vendor.Exchange)
        {
            Exchange(stop);
            return;
        }

        if (!game.IsOpen("Shop"))
        {
            if (Elapsed > 5_000)
            {
                Stop($"{stop.Vendor.Vendor.Name}'s shop closed.");
            }

            return;
        }

        var items = stop.Items;
        if (itemIndex >= items.Count)
        {
            NextStop();
            return;
        }

        var need = items[itemIndex];
        var left = need.Quantity - boughtOfItem;
        if (left <= 0)
        {
            results.Add(MerchantResult(stop, need, boughtOfItem, null));
            itemIndex++;
            boughtOfItem = 0;
            return;
        }
        var spent = SpentSoFar(boughtOfItem * need.UnitPrice);
        var stack = game.StackSize(need.ItemId) ?? 1;
        var decision = MerchantDecision.Decide(left, need.UnitPrice, stack, spent, spendLimit, game.Gil, keepGil);
        if (decision.Amount <= 0)
        {
            Stop($"stopped before {need.Name}: {decision.Reason}.");
            return;
        }

        // The list it's for may have less left than the run. Its other pieces, and the other lists, go on.
        var amount = decision.Amount;
        while (amount > 0 && ledger?.OverCap(need.ItemId, false, amount, amount * need.UnitPrice) is not null)
        {
            amount--;
        }

        if (amount == 0)
        {
            var over = ledger!.OverCap(need.ItemId, false, 1, need.UnitPrice)!;
            results.Add(MerchantResult(stop, need, boughtOfItem, OverCap(over, need.UnitPrice)));
            Plugin.Log.Information($"{Tag} {need.Name}: {OverCap(over, need.UnitPrice)}");
            itemIndex++;
            boughtOfItem = 0;
            return;
        }

        // A full bag still takes pieces that fit the stacks already carried (merchants sell normal quality only).
        if (!FitsBags(need.ItemId, amount, false))
        {
            if (!TryDropOff(true))
            {
                Stop(FullReason());
            }

            return;
        }

        var index = ShopIndex(stop.Vendor.ShopId, need.ItemId, need.Name);
        if (index < 0)
        {
            Stop($"couldn't find {need.Name} in {stop.Vendor.Vendor.Name}'s shop.");
            return;
        }

        if (Authorise(need.ItemId, need.Name, stop.Vendor.Vendor.Name, false, amount, amount * need.UnitPrice) is { } refusedBuy)
        {
            Stop($"stopped before {need.Name}: {refusedBuy}.");
            return;
        }

        var argCount = host.Configuration.ShopCallbackArgs == 3 ? 3 : 4;
        Plugin.Log.Information($"{Tag} buy {amount}x {need.Name} (shop line {index}, {argCount} callback values)");
        game.BuyFromShop(index, amount, argCount);
        purchaseSent = game.Now;
        Go(Step.Confirm, $"Buying {need.Name} from {stop.Vendor.Vendor.Name}");
    }

    /// <summary>
    /// Buys the stop's lines at an exchange for Poetics or scrips (general shopping step 3, Renomaly approved
    /// estatekeeper/currency-shopping-concept.png, 2026-12-18). The balance is read before every exchange, and a line
    /// the balance can't cover is reported and skipped, so the run never asks for more than the player holds. The
    /// window's own price must match the plan's, or the line is skipped: a cost read wrongly from the game data
    /// can't spend the wrong amount.
    /// </summary>
    private void Exchange(ShoppingStop<Merchant> stop)
    {
        var window = stop.Vendor.Window;
        if (!game.IsOpen(window))
        {
            if (Elapsed > 5_000)
            {
                Stop($"{stop.Vendor.Vendor.Name}'s exchange closed.");
            }

            return;
        }

        var items = stop.Items;
        if (itemIndex >= items.Count)
        {
            NextStop();
            return;
        }

        var need = items[itemIndex];
        var left = need.Quantity - boughtOfItem;
        var currency = stop.Vendor.CurrencyName ?? "currency";
        void Skip(string problem)
        {
            Plugin.Log.Information($"{Tag} exchange: skip {need.Name}: {problem}");
            results.Add(MerchantResult(stop, need, boughtOfItem, problem));
            itemIndex++;
            boughtOfItem = 0;
        }

        if (left <= 0)
        {
            results.Add(MerchantResult(stop, need, boughtOfItem, null));
            itemIndex++;
            boughtOfItem = 0;
            return;
        }

        var held = game.CurrencyCount(stop.Vendor.Currency);
        var amount = Core.Shopping.ExchangeCurrencies.Amount(left, need.UnitPrice, game.StackSize(need.ItemId) ?? 1, held);
        if (amount <= 0)
        {
            Skip($"not enough {currency}: you have {held:N0}, one costs {need.UnitPrice:N0}");
            return;
        }

        if (!FitsBags(need.ItemId, amount, false))
        {
            if (!TryDropOff(true))
            {
                Stop(FullReason());
            }

            return;
        }

        // An InclusionShop window shows one page at a time: open the exchange's category, then its subcategory.
        if (stop.Vendor.Page is { } page && pageStep < 2)
        {
            pageStep++;
            Plugin.Log.Information($"{Tag} exchange page: {(pageStep == 1 ? $"category {page.Category}" : $"subcategory {page.Subcategory + 1}")}");
            game.ShowExchangePage(pageStep == 1 ? 12 : 13, pageStep == 1 ? page.Category : page.Subcategory + 1);
            nextTick = game.Now + 800;
            return;
        }

        if (game.ExchangeLine(need.ItemId) is not { } line)
        {
            // The subcategory may be counted from 0 rather than 1: try that once before giving up on the line.
            if (stop.Vendor.Page is { } again && pageStep == 2)
            {
                pageStep = 3;
                Plugin.Log.Information($"{Tag} exchange page: {need.Name} not listed, subcategory {again.Subcategory}");
                game.ShowExchangePage(13, again.Subcategory);
                nextTick = game.Now + 800;
                return;
            }

            Skip($"couldn't find it in {stop.Vendor.Vendor.Name}'s exchange");
            return;
        }

        if (line.Cost != need.UnitPrice)
        {
            Skip($"the exchange asks {line.Cost:N0} {currency}, not the {need.UnitPrice:N0} EstateKeeper planned");
            return;
        }

        if (Authorise(need.ItemId, need.Name, stop.Vendor.Vendor.Name, false, amount, amount * need.UnitPrice, stop.Vendor.Currency, currency) is { } refused)
        {
            Stop($"stopped before {need.Name}: {refused}.");
            return;
        }

        Plugin.Log.Information($"{Tag} exchange {amount}x {need.Name} for {amount * need.UnitPrice:N0} {currency} (line {line.Index}, held {held:N0})");
        game.BuyFromExchange(line.Index, amount);
        purchaseSent = game.Now;
        Go(Step.Confirm, $"Exchanging {currency} for {need.Name} at {stop.Vendor.Vendor.Name}");
    }

    private void Confirm(ShoppingStop<Merchant> stop)
    {
        if (Refused(AutomatedAction.Purchase))
        {
            return;
        }

        var need = stop.Items[itemIndex];
        var state = Observe(game.Now - purchaseSent > 8_000);
        if (state == PurchaseState.Confirmed && pending is { } done)
        {
            boughtOfItem += done.Got;
            NoteBought(need.ItemId, done.Got);
            Plugin.Log.Information($"{Tag} bought {done.Got}x {need.Name}");
            Go(Step.Buy);
            nextTick = game.Now + 400;
            return;
        }

        // Some exchanges ask for the amount again in a small window of their own: the run already authorised it.
        if (stop.Vendor.Exchange && (game.IsOpen("ShopExchangeCurrencyDialog") || game.IsOpen("ShopExchangeItemDialog")))
        {
            Plugin.Log.Information($"{Tag} exchange dialog: confirm");
            game.ConfirmExchangeDialog();
            return;
        }

        var yesno = game.TextValues("SelectYesno");
        if (yesno is { Count: > 0 })
        {
            var text = yesno[0] ?? string.Empty;
            Plugin.Log.Information($"{Tag} prompt: {text}");

            // Gear the current job can't wear asks again, with a Proceed box to tick first (DalamudQA live check of
            // PR 25, 2026-12-18). The player put the item on the list, so the run proceeds.
            if (Core.Shopping.ShopPrompts.IsCannotEquip(text))
            {
                var ticked = game.TickYesnoCheckbox();
                Plugin.Log.Information($"{Tag} prompt: can't equip, proceed (box ticked: {ticked})");
                game.FireCallbackInt("SelectYesno", 0);
                return;
            }

            if (text.Contains(need.Name, StringComparison.OrdinalIgnoreCase) || text.Contains("gil", StringComparison.OrdinalIgnoreCase)
                || (stop.Vendor.CurrencyName is { } paidIn && (text.Contains(paidIn, StringComparison.OrdinalIgnoreCase) || text.Contains(paidIn.TrimEnd('s'), StringComparison.OrdinalIgnoreCase))))
            {
                game.FireCallbackInt("SelectYesno", 0);
                return;
            }

            Stop($"the game asked something EstateKeeper doesn't recognise: \"{text}\"");
            return;
        }

        if (state == PurchaseState.Uncertain)
        {
            Go(Step.Buy);
            Hold(DoubtWords(need.Name));
            return;
        }

        if (state == PurchaseState.Failed)
        {
            Stop($"buying {need.Name} didn't go through.");
        }
    }

    /// <summary>
    /// Finds the item's line in the shop window. The window lists item names as a run of text values, so the line
    /// is the name's place in that run. Logs the window's values the first time, for checking against the game.
    /// </summary>
    private int ShopIndex(uint shopId, uint itemId, string name)
    {
        var values = game.TextValues("Shop") ?? [];
        if (itemIndex == 0 && boughtOfItem == 0)
        {
            var logged = new List<string>();
            for (var i = 0; i < values.Count; i++)
            {
                if (values[i] is { Length: > 0 } t)
                {
                    logged.Add($"{i}={t}");
                }
            }

            Plugin.Log.Information($"{Tag} shop values: {string.Join(" | ", logged)}");
        }

        if (!host.Configuration.ShopLookupByName)
        {
            // ECommons' AddonMaster.Shop reads the line count at value 2 and item ids from value 441 on.
            var index = game.ShopLineById(itemId);
            Plugin.Log.Information($"{Tag} shop line by id for {itemId}: {index}");
            if (index >= 0)
            {
                return index;
            }
        }

        var shopNames = host.ShopLines(shopId).Select(l => Clean(l.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var texts = values.ToArray();

        for (var p = 0; p < texts.Length; p++)
        {
            if (texts[p] is { } text && text.Equals(Clean(name), StringComparison.OrdinalIgnoreCase))
            {
                var q = p;
                while (q > 0 && texts[q - 1] is { } before && shopNames.Contains(before))
                {
                    q--;
                }

                return p - q;
            }
        }

        return -1;
    }

    private void BeginWorld()
    {
        if (marketIndex >= market.Count)
        {
            var here = CurrentWorld();
            if (GoesHome && !here.Equals(homeWorld, StringComparison.OrdinalIgnoreCase) && game.CanChangeWorld)
            {
                worldStarted = false;
                travel.Reset();
                travel.Sent();
                wentHome = true;
                Go(Step.Home, $"Going home to {homeWorld}");
                return;
            }

            Finish("Shopping run finished.");
            return;
        }

        var stop = market[marketIndex];
        itemIndex = 0;
        boughtOfItem = 0;
        spentOfItem = 0;
        if (DropOffBeforeLeaving())
        {
            return;
        }

        worldStarted = false;
        walkStarted = false;
        boardSpot = null;
        boardSide = 0;
        boardTries = 0;
        boardSideSince = 0;
        boardAsked = false;
        limsaSentAt = 0;
        limsaTries = 0;
        ForgetWayOut();
        travel.Reset();
        travel.Sent();
        travelFrom = CurrentWorld();

        worldRefused = false;
        Go(Step.World, $"Going to {stop.World} for the market board ({marketIndex + 1} of {market.Count})");
    }

    private volatile bool worldRefused;

    /// <summary>Stops listening to the chat log, when the plugin unloads.</summary>
    public void Dispose()
    {
        game.ChatLine -= OnChatLine;
        (game as IDisposable)?.Dispose();
    }

    /// <summary>
    /// A congested world turns visitors away with "This World is experiencing congestion. Character movement is
    /// limited at this time." (Renomaly's run kept trying to travel there, 2026-12-15). Nothing else changes on screen,
    /// so the run reads it from the chat log while it's on its way to a world. English wording only for now.
    /// </summary>
    private void OnChatLine(string text)
    {
        if (step == Step.World && text.Contains("experiencing congestion", StringComparison.OrdinalIgnoreCase))
        {
            worldRefused = true;
        }
    }

    private bool Arrived(string world) =>
        CurrentWorld().Equals(world, StringComparison.OrdinalIgnoreCase) && !Busy && game.Position is not null;

    private void ChangeWorld()
    {
        if (Refused(AutomatedAction.Travel))
        {
            return;
        }

        var stop = market[marketIndex];
        if (Arrived(stop.World))
        {
            // Only a world the run reached counts as visited; one it set out for and never got to doesn't (DalamudQA finding F6).
            if (!seenWorlds.Contains(stop.World, StringComparer.OrdinalIgnoreCase))
            {
                seenWorlds.Add(stop.World);
            }

            Go(Step.Board, $"Walking to the market board on {stop.World}");
            return;
        }

        if (worldRefused)
        {
            // No point trying again: the world stays closed to visitors for a while.
            worldRefused = false;
            if (game.TravelBusy)
            {
                game.AbortTravel();
            }

            // Remembered for an hour, so Retry remaining and Continue run plan around it too.
            host.NoteCongested(stop.World);
            SkipWorld($"{stop.World} is congested and isn't letting visitors in right now.");
            return;
        }

        if (Elapsed > 360_000)
        {
            SkipWorld($"couldn't get to {stop.World}.");
            return;
        }

        if (worldStarted && TravelStalled())
        {
            // The trip was sent, nothing is happening and we aren't there: the teleport was cancelled (Renomaly, 2026-12-14).
            // Landing on a world other than the one it left from and the one it wanted is not an interruption: say where it went.
            var here = CurrentWorld();
            var landedInstead = here.Length > 0 && !here.Equals(stop.World, StringComparison.OrdinalIgnoreCase) && !here.Equals(travelFrom, StringComparison.OrdinalIgnoreCase) ? here : null;
            if (!travel.Retry())
            {
                SkipWorld(landedInstead is { } wrong
                    ? $"the trip to {stop.World} kept landing on {wrong} instead ({travel.Retries} tries)."
                    : $"the trip to {stop.World} was interrupted {travel.Retries} times.");
                return;
            }

            if (landedInstead is { } other)
            {
                Plugin.Log.Information($"{Tag} the trip to {stop.World} landed on {other}; trying again ({travel.Retries} of 3)");
                Status = $"Landed on {other} instead of {stop.World} · trying again";
                Note($"The trip to {stop.World} landed on {other} instead. Trying again ({travel.Retries} of 3).");
            }
            else
            {
                Plugin.Log.Information($"{Tag} the trip to {stop.World} stalled (teleport cancelled?); trying again ({travel.Retries} of 3)");
                Status = $"The trip to {stop.World} was interrupted · trying again";
                Note($"The trip to {stop.World} was interrupted. Trying again ({travel.Retries} of 3).");
            }

            worldStarted = false;
            limsaSentAt = 0;
            limsaTries = 0;
        }

        if (!worldStarted && !Busy && TeleportToLimsa())
        {
            return;
        }

        if (!worldStarted && !Busy && WalkingToWorldAetheryte())
        {
            return;
        }

        if (!worldStarted && !Busy)
        {
            worldStarted = true;
            travel.Sent();
            Status = $"Travelling to {stop.World} for the market board ({marketIndex + 1} of {market.Count})";
            limsaSentAt = 0; // One more try after arriving, in case the world change lands somewhere else.
            var (sameDc, crossDc) = game.CanVisitParts(stop.World);
            Plugin.Log.Information($"{Tag} Lifestream to {stop.World} (can visit: same DC {sameDc?.ToString() ?? "n/a"}, other DC {crossDc?.ToString() ?? "n/a"})");
            if (sameDc == false && crossDc == false)
            {
                SkipWorld($"Lifestream says it can't travel to {stop.World} from here.");
                return;
            }

            if (!TravelReady(true))
            {
                worldStarted = false;
                return;
            }

            if (!StartWorldChange(stop.World))
            {
                SkipWorld($"Lifestream couldn't go to {stop.World} (busy, or travel there isn't allowed right now).");
            }
        }
    }

    /// <summary>True once a trip that was sent has had nothing casting, loading or travelling for ten seconds.</summary>
    private bool TravelStalled() => travel.Stalled(Busy, game.Now);

    private void SkipWorld(string why)
    {
        var stop = market[marketIndex];
        for (var i = itemIndex; i < stop.Items.Count; i++)
        {
            var need = stop.Items[i];
            var bought = i == itemIndex ? boughtOfItem : 0;
            var problem = TryNextWorld(need, need.Quantity - bought, out var asked) is { } nextWorld
                ? asked ? $"{why.TrimEnd('.')}. {nextWorld} is cheaper but on another data centre, so the run asked first" : $"{why.TrimEnd('.')}. Trying {nextWorld} next"
                : why;
            results.Add(new ShoppingResult(need.Name, need.Quantity, bought, i == itemIndex ? spentOfItem : 0, stop.World, problem));
        }

        Plugin.Log.Information($"{Tag} skip {stop.World}: {why}");
        Note($"Skipped {stop.World}: {why}");
        CloseMarket();
        marketIndex++;
        if (pendingReplans.Count > 0)
        {
            AskReplan(BeginWorld);
            return;
        }

        BeginWorld();
    }

    /// <summary>
    /// Teleports to Limsa Lominsa Lower Decks once per world when the player isn't there. Returns true while that trip
    /// is under way (sent and not yet arrived), false when already there or the teleport couldn't start.
    /// </summary>
    private bool TeleportToLimsa()
    {
        if (Refused(AutomatedAction.Travel))
        {
            return false;
        }

        var here = game.Territory;
        if (here == LimsaLowerDecks)
        {
            return false;
        }

        if (limsaSentAt != 0)
        {
            // Sent, and this is only reached when nothing is casting or loading. A few seconds on and still not in Limsa
            // means the cast was cancelled: send it again, twice at most, then carry on from wherever we are. 10 s, not
            // 4: with lag the cast can start late, and a resend then only gets "Another teleport is already underway"
            // (open live checks, 2026-12-19).
            if (game.Now - limsaSentAt < 10_000)
            {
                return true;
            }

            if (++limsaTries > 2)
            {
                return false;
            }

            Plugin.Log.Information($"{Tag} the teleport to Limsa Lominsa didn't happen (cancelled?); sending it again");
        }

        if (!mainAetheryte.TryGetValue(LimsaLowerDecks, out var aetheryte))
        {
            return false;
        }

        limsaSentAt = game.Now;
        Plugin.Log.Information($"{Tag} teleport to Limsa Lominsa (aetheryte {aetheryte}) for the market board, from territory {here}");
        if (!StartTeleport(aetheryte))
        {
            Plugin.Log.Information($"{Tag} the teleport to Limsa Lominsa didn't start");
            limsaSentAt = game.Now - 30_000;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Walks towards this zone's main aetheryte when it's in sight but further than Lifestream walks by itself (30 yalms);
    /// otherwise Lifestream teleports there, paying for a trip of 45 yalms from Limsa's board (Renomaly, 2026-12-14).
    /// Returns true while walking.
    /// </summary>
    private bool WalkingToWorldAetheryte()
    {
        if (game.Position is not { } me || !game.CanWalk
            || !mainAetheryte.TryGetValue(game.Territory, out var row))
        {
            return false;
        }

        var stone = game.TargetableObjects().FirstOrDefault(o => o.Kind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Aetheryte && o.BaseId == row);
        if (stone is null)
        {
            return false;
        }

        var away = Vector3.Distance(me, stone.Position);
        if (away <= 20f || away > 120f || Elapsed > 60_000)
        {
            StopWalking();
            return false;
        }

        Status = "Walking to the aetheryte";
        WalkWithNavmesh(stone.Position, "the aetheryte", 12f);
        return true;
    }

    private NpcSpot? FindBoard()
    {
        if (game.Position is not { } me)
        {
            return null;
        }

        NpcSpot? best = null;
        var bestDistance = float.MaxValue;
        foreach (var obj in game.TargetableObjects())
        {
            if (!obj.Name.Equals("Market Board", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var distance = Vector3.Distance(me, obj.Position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = new NpcSpot(obj.Handle, obj.Position);
            }
        }

        return best;
    }

    private void WalkToBoard()
    {
        if (Refused(AutomatedAction.Walk))
        {
            return;
        }

        var stop = market[marketIndex];
        if (game.IsOpen("ItemSearch"))
        {
            StopWalking();
            NextMarketItem(first: true);
            return;
        }

        if (game.Position is not { } me)
        {
            return;
        }

        var board = FindBoard();
        if (board is null)
        {
            if (Busy || game.Now - settledFrom < 3_000)
            {
                return;
            }

            var wasSent = limsaSentAt != 0;
            if (TeleportToLimsa())
            {
                if (!wasSent)
                {
                    Go(Step.Board, $"Going to Limsa Lominsa for the market board on {stop.World}");
                }

                return;
            }

            if (Elapsed > 8_000 && game.Now - settledFrom > 8_000)
            {
                SkipWorld($"no market board near where you arrived on {stop.World}.");
            }

            return;
        }

        if (LeavingYardForBoard(me, board.Position))
        {
            return;
        }

        // Some spots next to a board can't target it (Renomaly's test 2026-12-14: standing at an angle). Try twice from
        // where we stand, then walk round to the next side of the board and try again, up to four sides.
        var goal = boardSpot ?? board.Position;
        var reach = boardSpot is null ? InteractRange : 1f;
        if (Vector3.Distance(me, goal) <= reach && Vector3.Distance(me, board.Position) <= InteractRange + 1.5f)
        {
            StopWalking();
            var now = game.Now;
            if (boardSideSince == 0)
            {
                boardSideSince = now;
            }

            if (GettingOffMount())
            {
                return;
            }

            if (now - requestedAt > 4_000)
            {
                requestedAt = now;
                boardTries++;
                var result = game.Interact(board.Handle, boardTries % 2 == 1, setTarget: true);
                Plugin.Log.Information($"{Tag} open the market board ({Vector3.Distance(me, board.Position):0.0} yalms, side {boardSide + 1}, try {boardTries}, result {result})");
            }

            if (now - boardSideSince > 9_000)
            {
                if (boardSide < 4)
                {
                    var angle = boardSide * MathF.PI / 2f;
                    boardSpot = board.Position + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * 2.8f;
                    boardSide++;
                    boardSideSince = 0;
                    Plugin.Log.Information($"{Tag} can't open the board from here; trying side {boardSide + 1}");
                }
                else if (!boardAsked)
                {
                    boardAsked = true;
                    Tell("Open the market board and EstateKeeper carries on buying.", "EstateKeeper");
                }
            }

            return;
        }

        if (Elapsed > 180_000)
        {
            SkipWorld($"couldn't reach the market board on {stop.World}.");
            return;
        }

        if (!game.CanWalk)
        {
            if (!walkStarted)
            {
                walkStarted = true;
                Tell($"Walk to the market board. {game.HowToWalk} and EstateKeeper walks there for you.", "EstateKeeper");
            }

            return;
        }

        WalkWithNavmesh(goal, "the market board", boardSpot is null ? 2.5f : 0.8f);
    }

    /// <summary>Moves to the next item on this world (or the first), and asks the market board for its listings.</summary>
    private void NextMarketItem(bool first = false)
    {
        var stop = market[marketIndex];
        CheapestSeen = null;
        if (!first)
        {
            itemIndex++;
            boughtOfItem = 0;
            spentOfItem = 0;
        }

        if (itemIndex >= stop.Items.Count)
        {
            CloseMarket();
            marketIndex++;
            BeginWorld();
            return;
        }

        RequestListings(stop.Items[itemIndex]);
    }

    private void RequestListings(MarketNeed need)
    {
        if (Refused(AutomatedAction.Interact))
        {
            return;
        }

        game.RequestListings(need.ItemId);
        requestedAt = game.Now;
        Go(Step.Search, $"{market[marketIndex].World} · looking up {need.Name}");
        nextTick = game.Now + 800;
    }

    private HashSet<string> Tried(uint itemId)
    {
        if (!tried.TryGetValue(itemId, out var worlds))
        {
            tried[itemId] = worlds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        return worlds;
    }

    /// <summary>
    /// Queues what's still needed of an item on the next cheapest world not yet tried (Renomaly, 2026-12-13: "go to
    /// the next cheapest world"). Up to three more worlds per item. Returns that world, or null.
    /// </summary>
    private string? TryNextWorld(MarketNeed need, int left, out bool asked)
    {
        asked = false;
        var worlds = Tried(need.Key);
        if (!alternatives.TryGetValue(need.Key, out var options))
        {
            return null;
        }

        // Only what's outstanding, only within what the run may still spend (plan Phase 5). The limit also keeps the
        // run from travelling to a world it then can't buy on (Renomaly's run 2026-12-14: Rafflesia at 333, limit 185).
        var choice = NextWorld(need, left);
        if (choice.Kind == ReplanKind.None)
        {
            if (choice.Note is not null)
            {
                nextWorldNote = choice.Note;
                Plugin.Log.Information($"{Tag} {need.Name}: {choice.Note}");
            }

            return null;
        }

        worlds.Add(choice.World);
        var replan = new PendingReplan(need, left, choice, marketIndex + 1);
        if (choice.Kind == ReplanKind.NewTransfer || (AskBeforeNewWorld && choice.Kind == ReplanKind.NewWorld))
        {
            // A bigger change than the player agreed to: ask first.
            pendingReplans.Add(replan);
            asked = true;
            Plugin.Log.Information($"{Tag} {need.Name}: {left} more could come from {choice.World} ({choice.Kind}); asking first");
            return choice.World;
        }

        Apply(replan);
        return choice.World;
    }

    /// <summary>Where an item's outstanding pieces would go next, without changing anything.</summary>
    private ReplanChoice NextWorld(MarketNeed need, int left)
    {
        if (!alternatives.TryGetValue(need.Key, out var options))
        {
            return new ReplanChoice(ReplanKind.None, string.Empty, 0, 0, null);
        }

        var room = ledger?.RoomFor(need.ItemId, need.SplitHq, left) ?? (spendLimit - SpentSoFar(spentOfItem));
        var ahead = market.Skip(marketIndex + 1).Select(m => m.World).ToList();
        var (worldMustSave, transferMustSave) = runPrefs.DetourMustSave;
        return Replanner.Decide(
            [.. options.Select(o => (o.World, o.Price))],
            Tried(need.Key),
            left,
            room,
            CurrentWorld(),
            ahead,
            w => host.DataCenterOf(w),
            _ => game.CanChangeWorld,
            runPrefs.FallbackCeilingFor(need.FirstPlanned),
            worldMustSave,
            transferMustSave);
    }

    /// <summary>Whether a new stop on a data centre the run visits anyway also needs the player's OK. A new transfer always does.</summary>
    private const bool AskBeforeNewWorld = false;

    private readonly List<PendingReplan> pendingReplans = [];
    private Action? afterReplan;

    private sealed record PendingReplan(MarketNeed Need, int Left, ReplanChoice Choice, int From);

    private void Apply(PendingReplan replan)
    {
        // The ceiling is always counted from the price first planned, never from an earlier fallback (Renomaly, 2026-12-15).
        var first = replan.Need.FirstPlanned;
        var line = new MarketNeed(replan.Need.ItemId, replan.Need.Name, replan.Left, replan.Choice.UnitPrice, replan.Choice.World)
        {
            Planned = first,
            Ceiling = runPrefs.FallbackCeilingFor(first) ?? 0,
            Quality = replan.Need.Quality,
            Key = replan.Need.Key,
        };
        var later = market.FindIndex(Math.Min(replan.From, market.Count), m => m.World.Equals(replan.Choice.World, StringComparison.OrdinalIgnoreCase));
        if (later >= 0)
        {
            market[later] = market[later] with { Items = [.. market[later].Items, line] };
        }
        else
        {
            market.Add(new MarketStop(replan.Choice.World, host.DataCenterOf(replan.Choice.World), [line]));
        }

        Plugin.Log.Information($"{Tag} replan ({replan.Choice.Kind}): {replan.Left}x {replan.Need.Name} on {replan.Choice.World} at {replan.Choice.UnitPrice:N0} (planned {replan.Need.Price:N0}), about {replan.Choice.Cost:N0} with tax");

        // The fallback world's price becomes this line's price, held under the fallback ceiling. The run's total
        // limit lives in the ledger and never moves. Say so when the new price is above the one first planned.
        if (replan.Choice.UnitPrice > first)
        {
            Note($"{replan.Need.Name} costs more on {replan.Choice.World}: {MarketRun.WithTax(replan.Choice.UnitPrice):N0} each instead of {MarketRun.WithTax(first):N0}. The run's limit of {spendLimit:N0} gil still applies.");
        }
    }

    /// <summary>Pauses for the player's OK on the stops waiting in <see cref="pendingReplans"/>, then carries on with <paramref name="then"/>.</summary>
    private void AskReplan(Action then)
    {
        afterReplan = then;
        var first = pendingReplans[0];
        var cost = pendingReplans.Sum(r => r.Choice.Cost);
        var what = pendingReplans.Count == 1
            ? $"{first.Need.Name} wasn't available as planned. The next cheapest is on {first.Choice.World}, on a data centre this run wasn't going to (about {cost:N0} gil with tax)."
            : $"{pendingReplans.Count} items weren't available as planned. The next cheapest are on {string.Join(", ", pendingReplans.Select(r => r.Choice.World).Distinct())}, on a data centre this run wasn't going to (about {cost:N0} gil with tax).";
        Hold($"{what} Press Resume to add the stop, or Stop to end the run here.");
    }

    private void MarketResult(MarketNeed need, string? problem)
    {
        searchRetries = 0;
        nextWorldNote = null;
        var asked = false;
        if (problem is not null && TryNextWorld(need, need.Quantity - boughtOfItem, out asked) is { } nextWorld)
        {
            problem += asked ? $". {nextWorld} is cheaper but on another data centre, so the run asked first" : $". Trying {nextWorld} next";
        }
        else if (problem is not null && nextWorldNote is not null)
        {
            problem += $"; {nextWorldNote}";
        }

        results.Add(new ShoppingResult(need.Name, need.Quantity, boughtOfItem, spentOfItem, market[marketIndex].World, problem));
        if (problem is not null)
        {
            Plugin.Log.Information($"{Tag} {need.Name}: {problem}");
        }

        if (pendingReplans.Count > 0)
        {
            AskReplan(() => NextMarketItem());
            return;
        }

        NextMarketItem();
    }

    // Whether a market purchase can go ahead. With a free slot it always could; with none, it still fits when the
    // stacks of the item already carried, in the listing's quality, have room for it, and crystals go to the crystal
    // bag (general shopping, 2026-12-17: a full bag no longer stops a run whose item still fits a stack).
    private bool FitsBags(uint itemId, int quantity, bool hq)
    {
        var free = (int)game.FreeBagSlots;
        if (InventoryCapacity.IsCrystal(itemId))
        {
            var held = game.ItemCount(itemId);
            return InventoryCapacity.Fits(quantity, InventoryCapacity.CrystalBagLimit, InventoryCapacity.CrystalBagLimit - held, 0);
        }

        if (free > 0)
        {
            return true;
        }

        var stack = game.StackSize(itemId) is { } size ? Math.Max(1, size) : 1;
        var room = 0;
        foreach (var type in BagTypes)
        {
            var container = game.Container(type);
            if (container is null)
            {
                continue;
            }

            for (var i = 0; i < container.Count; i++)
            {
                var slot = container[i];
                if (slot is not null && slot.BaseItemId == itemId && slot.Hq == hq)
                {
                    room += Math.Max(0, stack - slot.StackQuantity);
                }
            }
        }

        return InventoryCapacity.Fits(quantity, stack, room, 0);
    }

    // What the board really listed goes to the price book, so the next plan doesn't send a run back to a world whose
    // cheap listings were gone or too dear (Renomaly, 2026-12-21: a redone run went back to the worlds already tried).
    private void NoteBoard(uint itemId, string world, IReadOnlyList<Shopping.MarketListing> listings)
    {
        var at = DateTimeOffset.UtcNow;
        host.NoteBoard(itemId, world, [.. listings
            .Where(l => l.ItemId == itemId && l.Quantity > 0)
            .Select(l => new Core.Money.MarketListing(world, (int)l.Quantity, l.UnitPrice, l.IsHqItem, l.TotalTax, at))]);
    }

    // The board without the listing the run just bought. The last purchase of an item isn't followed by another look at
    // the board, so its listing stayed in the price book and the next plan counted on it (DalamudQA, 2026-12-23: 3 pieces
    // to buy at "about 210 gil", the price of the 2 the run before had bought).
    private void NoteBoardBought(uint itemId)
    {
        if (buying is { } sent && sent.ItemId == itemId)
        {
            NoteBoard(itemId, sent.World, [.. sent.Listings.Where((_, i) => i != sent.Index)]);
        }

        buying = null;
    }

    // The board as it was when the run asked to buy one of its listings.
    private (uint ItemId, string World, IReadOnlyList<Shopping.MarketListing> Listings, int Index)? buying;

    private static readonly InventoryType[] BagTypes = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    private void Search()
    {
        var stop = market[marketIndex];
        var need = stop.Items[itemIndex];
        if (!game.IsOpen("ItemSearch") && !game.IsOpen("ItemSearchResult"))
        {
            SkipWorld("the market board closed.");
            return;
        }

        var listings = game.Listings();
        var count = listings.Count;
        var ready = count > 0 && listings[0].ItemId == need.ItemId;
        if (!ready)
        {
            // A search sent too soon after a purchase can go unanswered while the board itself still lists plenty
            // (Renomaly's run 2026-12-22: "no listings on Excalibur" beside 33 listings). Ask again before believing it.
            if (count == 0 && game.Now - requestedAt > SearchRetryMs && searchRetries < SearchRetries)
            {
                searchRetries++;
                Plugin.Log.Information($"{Tag} {need.Name}: no answer from the board on {stop.World}; searching again ({searchRetries} of {SearchRetries})");
                RequestListings(need);
                return;
            }

            if (game.Now - requestedAt > 7_000)
            {
                MarketResult(need, $"no listings on {stop.World}");
            }

            return;
        }

        searchRetries = 0;
        NoteBoard(need.ItemId, stop.World, listings);

        var options = new List<(int Quantity, long Unit, long Paid)>();
        for (var i = 0; i < count; i++)
        {
            var listing = listings[i];
            var quantity = (int)listing.Quantity;
            var usable = listing.ItemId == need.ItemId && Core.Shopping.ItemQualities.Accepts(need.Quality, listing.IsHqItem) && quantity > 0;
            options.Add(usable ? (quantity, (long)listing.UnitPrice, MarketRun.PaidWithTax(listing.UnitPrice, quantity, listing.TotalTax)) : (0, long.MaxValue, long.MaxValue));
        }

        var left = need.Quantity - boughtOfItem;
        CheapestSeen = options.Where(o => o.Quantity > 0).Select(o => (long?)MarketRun.WithTax(o.Unit)).Min(); // Shown with tax.

        // Another seller's dearer listing on this board is a fallback like another world is: the same ceiling from
        // the price first planned, and not so much dearer than the next world that the strategy would travel for it
        // (Renomaly, 2026-12-15).
        var elsewhere = NextWorld(need, left);
        var reach = Replanner.Reach(runPrefs.FallbackCeilingFor(need.FirstPlanned), elsewhere, left, runPrefs.DetourMustSave.World, runPrefs.DetourMustSave.Transfer);
        var decision = MarketDecision.Decide(options, left, need.Price, capPercent, SpentSoFar(spentOfItem), spendLimit, game.Gil, keepGil, maxExcess, need.Ceiling, reach);
        if (decision.Fallback && fallbackNoted.Add(need.Key))
        {
            Note($"{need.Name}: the planned listing was gone. Buying from another seller on {stop.World} at {MarketRun.WithTax(options[decision.Index].Unit):N0} each instead of {MarketRun.WithTax(need.FirstPlanned):N0}.");
        }
        if (decision.Action == MarketAction.SkipItem)
        {
            MarketResult(need, decision.Reason);
            return;
        }

        if (decision.Action == MarketAction.StopRun)
        {
            Stop($"stopped before {need.Name}: {decision.Reason}.");
            return;
        }

        var pick = decision.Index;
        var price = decision.Price;
        if (ledger?.OverCap(need.ItemId, need.SplitHq, options[pick].Quantity, price) is { } over)
        {
            // No more of this item on this trip. The run goes on with the next one.
            MarketResult(need, OverCap(over, price));
            return;
        }

        if (!FitsBags(need.ItemId, options[pick].Quantity, listings[pick].IsHqItem))
        {
            if (!TryDropOff(false))
            {
                Stop(FullReason());
            }

            return;
        }

        if (Authorise(need.ItemId, need.Name, stop.World, true, options[pick].Quantity, price, hq: need.SplitHq) is { } refusedBuy)
        {
            Stop($"stopped before {need.Name}: {refusedBuy}.");
            return;
        }

        buying = (need.ItemId, stop.World, [.. listings], pick);
        Plugin.Log.Information($"{Tag} buy {options[pick].Quantity}x {need.Name} at {options[pick].Unit:N0} each ({price:N0} with tax) on {stop.World}");
        if (!game.BuyListing(pick))
        {
            // The game took nothing, so this one reliably didn't happen.
            if (pending is { } unsent)
            {
                unsent.State = PurchaseState.Failed;
                unsent.Reason = "the game refused the purchase";
                SaveLedger();
            }

            MarketResult(need, "the game refused the purchase");
            return;
        }

        purchaseSent = game.Now;
        Go(Step.Purchase, $"{stop.World} · buying {need.Name} {boughtOfItem + 1} of {need.Quantity}");
    }

    /// <summary>Gets what the run has spent: finished lines plus <paramref name="current"/> for the line in progress.</summary>
    private string? nextWorldNote;
    private readonly HashSet<uint> fallbackNoted = [];

    private long SpentSoFar(long current) => results.Where(r => r.Currency is null).Sum(r => r.Spent) + current;

    private void AwaitPurchase()
    {
        var need = market[marketIndex].Items[itemIndex];
        var state = Observe(game.Now - purchaseSent > 8_000);
        if (state == PurchaseState.Confirmed && pending is { } done)
        {
            boughtOfItem += done.Got;
            NoteBought(need.ItemId, done.Got);
            spentOfItem += done.Paid;
            NoteBoardBought(need.ItemId);
            Plugin.Log.Information($"{Tag} bought {done.Got}x {need.Name} for {done.Paid:N0}");
            if (boughtOfItem >= need.Quantity)
            {
                MarketResult(need, null);
            }
            else
            {
                // Ask again: the bought listing is gone and prices may have moved. A pause keeps within the game's limits.
                nextTick = game.Now + 1_500;
                RequestListings(need);
            }

            return;
        }

        if (state == PurchaseState.Uncertain)
        {
            // Back to the listings once the player has answered and pressed Resume.
            Go(Step.Search);
            Hold(DoubtWords(need.Name));
            return;
        }

        if (state == PurchaseState.Failed)
        {
            MarketResult(need, "a purchase didn't go through (someone may have bought it first)");
        }
    }

    private void CloseMarket()
    {
        foreach (var name in new[] { "ItemSearchResult", "ItemSearch" })
        {
            game.Close(name);
        }
    }

    private void GoHome()
    {
        if (Refused(AutomatedAction.Travel))
        {
            return;
        }

        if (Arrived(homeWorld))
        {
            Finish("Shopping run finished.");
            return;
        }

        if (Elapsed > 360_000)
        {
            Finish($"Shopping run finished, but the trip home to {homeWorld} didn't work.");
            return;
        }

        if (worldStarted && TravelStalled())
        {
            if (!travel.Retry())
            {
                Finish($"Shopping run finished, but the trip home to {homeWorld} kept being interrupted.");
                return;
            }

            Plugin.Log.Information($"{Tag} the trip home stalled (teleport cancelled?); trying again ({travel.Retries} of 3)");
            Status = $"The trip home to {homeWorld} was interrupted · trying again";
            Note($"The trip home to {homeWorld} was interrupted. Trying again ({travel.Retries} of 3).");
            worldStarted = false;
        }

        if (!worldStarted && !Busy && WalkingToWorldAetheryte())
        {
            return;
        }

        if (!worldStarted && !Busy)
        {
            worldStarted = true;
            travel.Sent();
            Status = $"Travelling home to {homeWorld}";
            if (!StartWorldChange(homeWorld))
            {
                Finish($"Shopping run finished, but Lifestream couldn't start the trip home to {homeWorld}.");
            }
        }
    }

    /// <summary>What a run will do: merchants, then market boards by world.</summary>
    /// <param name="Alternatives">The next cheapest worlds for each item, cheapest first.</param>
    /// <param name="Merchants">The merchant route.</param>
    /// <param name="Market">The worlds to visit, in order.</param>
    /// <param name="Unpriced">Market items with no price yet.</param>
    /// <param name="PricesStale">Whether any market price is over an hour old.</param>
    /// <param name="Unreachable">Market items on worlds EstateKeeper can't travel to (no Lifestream).</param>
    /// <param name="NotBuyable">Items no gil merchant or market board sells, with how to get them instead.</param>
    /// <param name="MarketCost">The plan's cost of the market lines, tax included.</param>
    internal sealed record RunPlan(IReadOnlyDictionary<uint, IReadOnlyList<WorldPrice>> Alternatives, ShoppingRoute<Merchant> Merchants, IReadOnlyList<MarketStop> Market, IReadOnlyList<string> Unpriced, bool PricesStale, IReadOnlyList<MarketNeed> Unreachable, IReadOnlyList<NotBuyable> NotBuyable, long MarketCost)
    {
        /// <summary>
        /// Gets the exchange stops (Poetics and scrips, general shopping step 3), visited after the gil merchants.
        /// Their prices are in each stop's currency, so they are in none of the gil totals.
        /// </summary>
        public ShoppingRoute<Merchant> Exchanges { get; init; } = new([], []);

        /// <summary>Gets the names in <see cref="Unpriced"/> that Universalis has no answer for yet, not even an empty one.</summary>
        public IReadOnlyList<string> NeverPriced { get; init; } = [];

        /// <summary>Gets what the exchanges cost in each currency, by its short name.</summary>
        public IReadOnlyDictionary<string, long> CurrencyCosts => Exchanges.Stops
            .GroupBy(s => s.Vendor.CurrencyName ?? string.Empty)
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Items.Sum(i => i.UnitPrice * i.Quantity)));

        /// <summary>Gets the same by the currency's item, to compare with what the player holds.</summary>
        public IReadOnlyList<CurrencyNeed> CurrencyNeeds => [.. Exchanges.Stops
            .GroupBy(s => (s.Vendor.Currency, Name: s.Vendor.CurrencyName ?? "currency"))
            .Select(g => new CurrencyNeed(g.Key.Currency, g.Key.Name, g.Sum(s => s.Items.Sum(i => i.UnitPrice * i.Quantity))))];

        /// <summary>Gets the run's estimate: merchants plus the plan's market lines with tax, the same figure as Cost to finish.</summary>
        public long Total => Merchants.Total + MarketCost;

        /// <summary>Gets a value indicating whether it has something for a market board, or would with a price for it.</summary>
        public bool NeedsBoard => Market.Count > 0 || Unpriced.Count > 0 || Unreachable.Count > 0;

        /// <summary>Gets a value indicating whether all it buys is paid at exchanges, so that nothing about gil or prices matters to it.</summary>
        public bool PaysNoGil => !NeedsBoard && Total == 0 && Merchants.Unreachable.Count == 0 && (Exchanges.Stops.Count > 0 || NotBuyable.Any(n => n.ShortOfCurrency));

        /// <summary>Gets the lines for Copy list.</summary>
        public IEnumerable<(string Where, string Item, int Quantity, long Price)> ExportLines() =>
            Merchants.Stops.SelectMany(s => s.Items.Select(i => (Where: s.Vendor.Vendor.Coords.Length > 0 ? $"{s.Vendor.Vendor.Label} ({s.Vendor.Vendor.Coords})" : s.Vendor.Vendor.Label, Item: i.Name, i.Quantity, Price: i.UnitPrice)))
                .Concat(Market.SelectMany(m => m.Items.Select(i => (Where: $"Market board, {m.World}", Item: i.Name, i.Quantity, i.Price))))
                .Concat(Unreachable.Select(i => (Where: $"Market board, {i.World}", Item: i.Name, i.Quantity, i.Price)))
                .Concat(Merchants.Unreachable.Select(i => (Where: "Merchant (travel there yourself)", Item: i.Name, i.Quantity, Price: i.UnitPrice)))
                .Concat(Exchanges.Stops.SelectMany(s => s.Items.Select(i => (Where: $"{s.Vendor.Vendor.Label}, {i.UnitPrice:N0} {s.Vendor.CurrencyName} each", Item: i.Name, i.Quantity, Price: 0L))))
                .Concat(Exchanges.Unreachable.Select(i => (Where: "Exchange (travel there yourself)", Item: i.Name, i.Quantity, Price: 0L)))
                .Concat(NotBuyable.Select(i => (Where: i.ShortOfCurrency ? $"Not enough to {i.How}" : $"Not sold for gil: {i.How}", Item: i.Name, i.Quantity, Price: 0L)));
    }

    /// <summary>What a trip pays in one currency.</summary>
    /// <param name="Currency">The currency's item.</param>
    /// <param name="Name">Its short name.</param>
    /// <param name="Cost">How much of it.</param>
    internal sealed record CurrencyNeed(uint Currency, string Name, long Cost);

    /// <summary>An item the run can't buy for gil.</summary>
    /// <param name="Name">The item's name.</param>
    /// <param name="Quantity">How many are still needed.</param>
    /// <param name="How">How to get it instead, in plain words.</param>
    /// <param name="ShortOf">The currency the balance is short of, when that is why.</param>
    /// <param name="Lock">The quest or achievement its merchant needs first, when that is why.</param>
    internal sealed record NotBuyable(string Name, int Quantity, string How, string? ShortOf = null, Core.Shopping.MerchantLock? Lock = null)
    {
        /// <summary>Gets whether it's left out because the balance can't pay for one piece at its exchange.</summary>
        public bool ShortOfCurrency => ShortOf is not null;
    }

    /// <summary>
    /// A merchant and the shop of theirs that sells the items: a gil shop, or an exchange that takes
    /// <paramref name="Currency"/> (an Item row: Poetics or scrips, general shopping step 3), whose prices are then in it.
    /// </summary>
    internal sealed record Merchant(ItemSources.Vendor Vendor, uint ShopId, uint Currency = 0, string? CurrencyName = null, (int Category, int Subcategory)? Page = null)
    {
        /// <summary>Gets whether this stop is an exchange for Poetics or scrips rather than a gil shop.</summary>
        public bool Exchange => Currency != 0;

        /// <summary>
        /// Gets the game window the shop opens in. An exchange with a page sits in an InclusionShop window (the Agora
        /// merchant, scrip exchanges), the rest in their own.
        /// </summary>
        public string Window => !Exchange ? "Shop" : Page is null ? "ShopExchangeCurrency" : "InclusionShop";
    }

    // A report line for a merchant or exchange stop: an exchange's spend is in its currency, not gil.
    private static ShoppingResult MerchantResult(ShoppingStop<Merchant> stop, ShoppingNeed need, int bought, string? problem) =>
        new(need.Name, need.Quantity, bought, bought * need.UnitPrice, stop.Vendor.Vendor.Label, problem) { Currency = stop.Vendor.CurrencyName };

    private sealed record NpcSpot(nint Handle, Vector3 Position);
}
