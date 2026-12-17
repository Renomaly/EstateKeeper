using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Money;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using System.Runtime.CompilerServices;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Aetheryte = Lumina.Excel.Sheets.Aetheryte;
using GilShopItem = Lumina.Excel.Sheets.GilShopItem;
using Item = Lumina.Excel.Sheets.Item;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace EstateKeeper;

/// <summary>
/// The automatic shopping run (Renomaly, 2026-12-13: "automatically go and buy it from the merchant", fully automatic):
/// for each merchant on the route it teleports (the game's teleport, or Lifestream for housing districts and aethernet
/// shards), walks to the merchant with vnavmesh, talks to them, picks the shop in their menu and buys exactly what's
/// on the list, confirming the game's purchase prompt. It stops on combat, a duty, low gil, a full inventory or
/// anything it doesn't recognise, and says why in chat. Every step logs to /xllog with [shopping].
/// </summary>
internal sealed unsafe partial class ShoppingRun
{
    private const string Tag = "[shopping]";
    private const float InteractRange = 3.5f;

    private readonly Plugin plugin;
    private readonly Dictionary<uint, uint> mainAetheryte = [];
    private readonly Dictionary<uint, (uint Shard, uint Main)> shardAetheryte = [];

    private ShoppingRoute<Merchant>? route;
    private int stopIndex;
    private int itemIndex;
    private int boughtOfItem;
    private Step step;
    private long stepStarted;
    private long nextTick;
    private bool travelStarted;
    private bool walkStarted;
    private long purchaseSent;
    private long spentOfItem;
    private int merchantCount;
    private bool worldStarted;
    private bool menuTried;
    private int walkRefusals;
    private uint lastTerritory;
    private long settledFrom;
    private float walkBest = float.MaxValue;
    private long walkBestAt;
    private int walkStuck;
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
    private string homeWorld = string.Empty;
    private long requestedAt;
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

    public ShoppingRun(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.ChatGui.ChatMessage += OnChatMessage;
        foreach (var aetheryte in Plugin.DataManager.GetExcelSheet<Aetheryte>())
        {
            var territory = aetheryte.Territory.RowId;
            if (territory == 0)
            {
                continue;
            }

            if (aetheryte.IsAetheryte)
            {
                mainAetheryte.TryAdd(territory, aetheryte.RowId);
            }
        }

        foreach (var aetheryte in Plugin.DataManager.GetExcelSheet<Aetheryte>())
        {
            var territory = aetheryte.Territory.RowId;
            if (territory == 0 || aetheryte.IsAetheryte || aetheryte.AethernetGroup == 0 || shardAetheryte.ContainsKey(territory))
            {
                continue;
            }

            var main = Plugin.DataManager.GetExcelSheet<Aetheryte>()
                .FirstOrDefault(a => a.IsAetheryte && a.AethernetGroup == aetheryte.AethernetGroup);
            if (main.RowId != 0)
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
        if (Features.Shopping.Refuse(action) is not { } why)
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
            Plugin.ChatGui.PrintError(why, "EstateKeeper");
        }

        return true;
    }

    /// <summary>Gets what the run is doing now, for the Decorate tab.</summary>
    public string? Status { get; private set; }

    /// <summary>Gets a value indicating whether vnavmesh, which walks to the merchant, is loaded.</summary>
    public static bool CanWalk => NavmeshWalker.IsAvailable;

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

        var here = Plugin.ClientState.TerritoryType;
        if (vendor.Territory == here)
        {
            return 0;
        }

        if (PaissaMapping.DistrictWithId((int)vendor.Territory) is not null)
        {
            if (!LifestreamTravel.IsAvailable)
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

        return shardAetheryte.TryGetValue(vendor.Territory, out var viaShard) && LifestreamTravel.IsAvailable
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
            foreach (var entry in Plugin.AetheryteList)
            {
                if (entry.AetheryteId == aetheryte)
                {
                    return (int)entry.GilCost;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, $"{Tag} teleport list");
        }

        return 2_000;
    }

    /// <summary>Gets the last run's report: what it bought, and what it couldn't and why.</summary>
    public IReadOnlyList<ShoppingResult>? Report { get; private set; }

    /// <summary>Gets when the last run ended.</summary>
    public DateTimeOffset? ReportAt { get; private set; }

    /// <summary>Gets a value indicating whether Lifestream, which changes world, is loaded.</summary>
    public static bool CanChangeWorld => LifestreamTravel.IsAvailable;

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

            var line = plugin.Plans.Line(item);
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
                    notBuyable.Add(new NotBuyable(name, u.Quantity, HowToGet(item.ItemId)));
                    break;
                case { } when plugin.Furniture.IsMarketable(item.ItemId):
                    unpriced.Add(name);
                    break;
                case { } u:
                    notBuyable.Add(new NotBuyable(name, u.Quantity, HowToGet(item.ItemId)));
                    break;
            }
        }

        var merchants = ShoppingPlan.Plan(
            needs,
            id => sources.GilOffers(id).Select(o => new Merchant(o.Vendor, o.ShopId)),
            stop => Reach(stop.Vendor));
        // A merchant with several shops (the Housing merchant) is one visit: keep their stops together.
        merchants = merchants with
        {
            Stops = merchants.Stops
                .OrderBy(st => Reach(st.Vendor.Vendor) ?? int.MaxValue)
                .ThenBy(st => st.Vendor.Vendor.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(st => st.Vendor.ShopId)
                .ToList(),
        };

        var world = CurrentWorld();
        var stops = MarketRun.ByWorld(marketNeeds, world, w => plugin.Worlds.DataCenterOf(w));
        if (!CanChangeWorld)
        {
            stops = stops.Where(s => s.World.Equals(world, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        var others = list
            .Where(i => i.ItemId != 0 && i.Elsewhere is { Count: > 0 })
            .GroupBy(i => i.ItemId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<WorldPrice>)g.First().Elsewhere.Where(w => w.Price > 0).OrderBy(w => w.Price).ToList());
        var planned = stops.SelectMany(s => s.Items).Sum(n => marketCost.GetValueOrDefault(n));
        return new RunPlan(others, merchants, stops, unpriced, stale, marketNeeds.Where(n => !stops.Any(s => s.Items.Contains(n))).ToList(), notBuyable, planned);
    }

    /// <summary>Says how to get an item the run can't buy: special currency, crafting, or nothing known.</summary>
    private string HowToGet(uint itemId)
    {
        if (plugin.Sources.SpecialCost(itemId) is { Length: > 0 } cost)
        {
            return $"trade {cost} at a scrip or token merchant";
        }

        if (plugin.Sources.Recipe(itemId) is { } recipe)
        {
            return $"craft it ({recipe.Job} lv {recipe.Level})";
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
        stepStarted = Environment.TickCount64;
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
            var total = merchantCount + market.Count + (returnHome ? 1 : 0);
            var current = IsMerchantStep(step) ? stopIndex + 1 : step == Step.Home ? total : merchantCount + Math.Min(marketIndex, market.Count - 1) + 1;
            return (Math.Clamp(current, 0, Math.Max(1, total)), Math.Max(1, total));
        }
    }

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
            if (returnHome)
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
    public string? Notice => notice is not null && ((noticeSticky && Paused) || Environment.TickCount64 - noticeAt < 30_000) ? notice : null;

    private string? notice;
    private long noticeAt;
    private bool noticeSticky;

    private void Note(string text, bool sticky = false)
    {
        notice = text;
        noticeAt = Environment.TickCount64;
        noticeSticky = sticky;
    }

    /// <summary>Gets the item being bought now: name, id, pieces bought, pieces wanted, most it pays and where.</summary>
    public (string Name, uint ItemId, int Bought, int Wanted, long? Cap, string Where)? Now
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
                return (need.Name, need.ItemId, boughtOfItem, need.Quantity, need.UnitPrice, stop.Vendor.Vendor.Name);
            }

            if (!IsMerchantStep(step) && step != Step.Home && marketIndex < market.Count && itemIndex < market[marketIndex].Items.Count)
            {
                var need = market[marketIndex].Items[itemIndex];
                return (need.Name, need.ItemId, boughtOfItem, need.Quantity, MarketRun.WithTax(need.CapFor(capPercent)), need.World);
            }

            return null;
        }
    }

    /// <summary>Gets what comes after the item being bought: name, id, how many, where and the most it pays.</summary>
    public IReadOnlyList<(string Name, uint ItemId, int Quantity, string Where, long Cap)> Upcoming
    {
        get
        {
            var list = new List<(string, uint, int, string, long)>();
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
                        list.Add((stop.Items[i].Name, stop.Items[i].ItemId, stop.Items[i].Quantity, stop.Vendor.Vendor.Name, stop.Items[i].UnitPrice));
                    }
                }
            }

            for (var w = merchantPhase ? 0 : marketIndex; w < market.Count; w++)
            {
                var stop = market[w];
                for (var i = !merchantPhase && w == marketIndex ? itemIndex + 1 : 0; i < stop.Items.Count; i++)
                {
                    list.Add((stop.Items[i].Name, stop.Items[i].ItemId, stop.Items[i].Quantity, stop.World, MarketRun.WithTax(stop.Items[i].CapFor(capPercent))));
                }
            }

            return list;
        }
    }

    /// <summary>Gets the home world the run returns to at the end, or null when it won't.</summary>
    public string? ReturnsTo => Running && returnHome && homeWorld.Length > 0 && step != Step.Home ? homeWorld : null;

    /// <summary>Raised when a run starts, so the run window can open.</summary>
    public event Action? Started;

    /// <summary>Raised when a run finishes or stops, so a main window the run hid can come back.</summary>
    public event Action? Finished;

    public void Start(RunPlan planned, int cap, bool goHome, string projectName = "", long? keepAtLeast = null, RunContext? about = null, IReadOnlyList<CollectNeed>? collect = null, ShoppingPlanner.Carry? carry = null)
    {
        if (!Running && Refused(planned.Merchants.Stops.Count == 0 && planned.Market.Count == 0 ? AutomatedAction.CollectNow : AutomatedAction.StartRun))
        {
            return;
        }

        if (Running || (planned.Merchants.Stops.Count == 0 && planned.Market.Count == 0 && collect is not { Count: > 0 }))
        {
            return;
        }

        if (plugin.Store.Data.ActiveRun is { Blocked: true } open && open.ContentId == Plugin.PlayerState.ContentId)
        {
            Plugin.ChatGui.PrintError("An earlier shopping run left a purchase in doubt. Open the shopping run window (/estate shop) and answer whether it was bought, then start again.", "EstateKeeper");
            return;
        }

        if (!Plugin.ClientState.IsLoggedIn || Plugin.ObjectTable.LocalPlayer is null)
        {
            // Gil and bags read as nothing on the login screen.
            Plugin.ChatGui.PrintError("Log in with your character before starting a shopping run.", "EstateKeeper");
            return;
        }

        var gil = InventoryManager.Instance()->GetGil();
        var cheapest = planned.Total;
        var keep = Math.Max(0, keepAtLeast ?? plugin.Configuration.ShoppingMinGil);
        if (cheapest > 0 && SpendGuard.RefuseStart(cheapest, gil, keep) is { } refused)
        {
            Plugin.Log.Information($"{Tag} not started: {refused}");
            Plugin.ChatGui.PrintError(keep > 0 ? $"{refused} You can lower \"Keep\" in the Shopping Planner." : refused, "EstateKeeper");
            return;
        }

        route = planned.Merchants;
        merchantCount = planned.Merchants.Stops.Count;
        ProjectName = projectName;
        Paused = false;
        PausePending = false;
        CheapestSeen = null;
        Planned = (planned.Merchants.Stops.Sum(st => st.Pieces) + planned.Market.Sum(m => m.Items.Sum(i => i.Quantity)), planned.Total);
        market = [.. planned.Market];
        alternatives = planned.Alternatives.ToDictionary(p => p.Key, p => p.Value);
        tried.Clear();
        foreach (var need in market.SelectMany(m => m.Items))
        {
            Tried(need.ItemId).Add(need.World);
        }
        capPercent = cap;

        // The extra pieces the plan allowed, so the run picks listings the way the planner did.
        var runList = about?.ProjectId is { } listId ? plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == listId) : null;
        runPrefs = plugin.Planner.For(runList) with { TolerancePercent = cap };
        fallbackNoted.Clear();
        maxExcess = Math.Max(0, runPrefs.MaxExcess);

        // A run that continues an interrupted one may spend what that run left of its limit, and no more.
        // Its price ceilings count from the prices first authorised, so they can't climb from run to run.
        spendLimit = carry is not null ? Math.Max(0, carry.Limit) : SpendGuard.Limit(cheapest, cap);
        originalLimit = carry?.FirstLimit ?? 0;
        spentBefore = carry?.SpentBefore ?? 0;
        limitRaised = carry?.Raised ?? false;
        leftOut = carry?.Declined ?? [];
        if (carry?.FirstPrices is { Count: > 0 } firstPrices)
        {
            market = [.. market.Select(m => m with
            {
                Items = [.. m.Items.Select(i => firstPrices.TryGetValue(i.ItemId, out var was) && was > 0
                    ? i with { Planned = was, Ceiling = runPrefs.FallbackCeilingFor(was) ?? 0 }
                    : i)],
            })];
        }

        keepGil = keep;
        returnHome = goHome;
        homeWorld = Plugin.ObjectTable.LocalPlayer is { } player && player.HomeWorld.IsValid ? player.HomeWorld.Value.Name.ToString() : string.Empty;
        results.Clear();
        ResetDropOff();
        notice = null;
        context = about;
        stopReason = null;
        seenWorlds.Clear();
        itemIds.Clear();
        plannedPieces.Clear();
        LastRecord = null;
        foreach (var (name, quantity) in planned.Merchants.Stops.SelectMany(st => st.Items.Select(i => (i.Name, i.Quantity)))
                     .Concat(planned.Market.SelectMany(m => m.Items.Select(i => (i.Name, i.Quantity)))))
        {
            plannedPieces[name] = plannedPieces.GetValueOrDefault(name) + quantity;
        }

        foreach (var need in planned.Merchants.Stops.SelectMany(st => st.Items))
        {
            itemIds[need.Name] = need.ItemId;
        }

        foreach (var need in planned.Market.SelectMany(m => m.Items))
        {
            itemIds[need.Name] = need.ItemId;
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
        Report = null;
        Plugin.Log.Information($"{Tag} start: {route.Stops.Count} merchants, {market.Count} worlds, about {cheapest:N0} gil with tax, limit {spendLimit:N0}, keeping {keepGil:N0}, cap {cap}%");
        if (route.Stops.Count == 0 && market.Count == 0)
        {
            Plugin.ChatGui.Print($"Collecting {collect?.Sum(c => c.Quantity) ?? 0} pieces from your retainers. Click Stop in the shopping run window to stop.", "EstateKeeper");
        }
        else
        Plugin.ChatGui.Print($"Shopping run started: {route.Stops.Count} merchant{(route.Stops.Count == 1 ? string.Empty : "s")} and {market.Count} market board{(market.Count == 1 ? string.Empty : "s")}, about {cheapest:N0} gil. Click Stop in the Decorate tab to stop.", "EstateKeeper");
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
        if (LifestreamTravel.IsBusy)
        {
            LifestreamTravel.Abort();
        }

        RecordUnfinished(reason ?? "you stopped the run");
        stopReason = reason ?? "you stopped the run";
        Plugin.Log.Information($"{Tag} stopped: {reason ?? "by the player"}");
        if (reason is not null)
        {
            Plugin.ChatGui.PrintError($"Shopping run stopped: {reason}", "EstateKeeper");
        }

        Finish(reason is null ? "Shopping run stopped." : $"Shopping run stopped: {reason}");
    }

    /// <summary>Writes "not bought" lines for everything the run hadn't got to.</summary>
    private void RecordUnfinished(string why)
    {
        if (route is not null && (IsMerchantStep(step) || (step == Step.Deposit && dropFromMerchant)))
        {
            for (var s = stopIndex; s < route.Stops.Count; s++)
            {
                var stop = route.Stops[s];
                for (var i = s == stopIndex ? itemIndex : 0; i < stop.Items.Count; i++)
                {
                    var need = stop.Items[i];
                    var bought = s == stopIndex && i == itemIndex ? boughtOfItem : 0;
                    results.Add(new ShoppingResult(need.Name, need.Quantity, bought, bought * need.UnitPrice, stop.Vendor.Vendor.Label, why));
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
                results.Add(new ShoppingResult(need.Name, need.Quantity, current ? boughtOfItem : 0, current ? spentOfItem : 0, stop.World, why));
            }
        }
    }

    private static bool IsMerchantStep(Step s) => s is Step.Travel or Step.Shard or Step.HousingShard or Step.Walk or Step.Talk or Step.Menu or Step.Buy or Step.Confirm;

    private void Finish(string status)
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
        var spent = results.Sum(r => r.Spent);
        var missed = LastRecord?.Unresolved().Count ?? results.Count(r => r.Bought < r.Wanted);
        Plugin.Log.Information($"{Tag} report: bought {bought} of {wanted} for {spent:N0} gil, {missed} lines short");
        if (wanted > 0 || Collected.Count == 0)
        Plugin.ChatGui.Print(missed == 0
            ? $"Shopping run finished: bought all {bought} pieces for {spent:N0} gil."
            : $"Shopping run finished: bought {bought} of {wanted} pieces for {spent:N0} gil. {missed} item{(missed == 1 ? " wasn't" : "s weren't")} fully bought: the report is in the shopping run window.", "EstateKeeper");
        if (HandedToRetainers > 0)
        {
            Plugin.ChatGui.Print($"{HandedToRetainers} of those pieces {(HandedToRetainers == 1 ? "is" : "are")} with your retainers.", "EstateKeeper");
        }

        Finished?.Invoke();
    }

    private static string CurrentWorld() =>
        Plugin.ObjectTable.LocalPlayer is { } player && player.CurrentWorld.IsValid ? player.CurrentWorld.Value.Name.ToString() : string.Empty;

    /// <summary>
    /// Gets a value indicating whether a logout right now is the run's own: Lifestream is moving the character, and
    /// a trip to another data centre goes through the login screen.
    /// </summary>
    public bool TravelLogout => Running && LifestreamTravel.IsBusy;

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
        LastFailure = Describe(ex);
        if (Environment.TickCount64 - failureLoggedAt > 60_000 || Running)
        {
            failureLoggedAt = Environment.TickCount64;
            Plugin.Log.Error(ex, $"{Tag} unexpected error");
        }

        if (!Running)
        {
            return;
        }

        try
        {
            Stop($"something unexpected went wrong ({ex.GetType().Name}). Everything bought so far is in the report; \"Copy details for a bug report\" in the run window helps us fix it.");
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

    /// <summary>An exception's type and the frames in EstateKeeper's own code, without its message.</summary>
    internal static string Describe(Exception ex)
    {
        var frames = new System.Diagnostics.StackTrace(ex, false).GetFrames()
            .Select(f => f.GetMethod())
            .Where(m => m?.DeclaringType?.Namespace?.StartsWith("EstateKeeper", StringComparison.Ordinal) == true)
            .Select(m => $"{m!.DeclaringType!.Name}.{m.Name}")
            .Take(6);
        return $"{ex.GetType().FullName} at {string.Join(" < ", frames)}";
    }

    private void TickRun()
    {
        RecoverLedger();

        // The beta was turned off (or never accepted) while a run is under way: it ends before any more steps run.
        if (Features.Shopping.MustStop(Running))
        {
            Stop(ShoppingAutomation.TurnedOff);
            return;
        }

        // Logged out with no trip under way for a minute: the transfer didn't finish. The run ends as interrupted,
        // so the next login reports it and Continue run can pick it up.
        if (Running && !Plugin.ClientState.IsLoggedIn)
        {
            if (LifestreamTravel.IsBusy)
            {
                loggedOutIdleSince = 0;
            }
            else if (loggedOutIdleSince == 0)
            {
                loggedOutIdleSince = Environment.TickCount64;
            }
            else if (Environment.TickCount64 - loggedOutIdleSince > 60_000)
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
            plugin.Prices.Live.Want(market.SelectMany(m => m.Items).Select(i => i.ItemId));
        }

        var territory = Plugin.ClientState.TerritoryType;
        if (territory != lastTerritory || Busy)
        {
            lastTerritory = territory;
            settledFrom = Environment.TickCount64;
        }

        if (step == Step.Idle || Paused || Environment.TickCount64 < nextTick)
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

        nextTick = Environment.TickCount64 + 250;
        try
        {
            if (Plugin.Condition[ConditionFlag.InCombat])
            {
                Stop("you're in combat.");
                return;
            }

            if (Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56] || Plugin.Condition[ConditionFlag.BoundByDuty95])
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
            LastFailure = Describe(ex);
            Stop($"something unexpected went wrong ({ex.GetType().Name}). Everything bought so far is in the report; \"Copy details for a bug report\" in the run window helps us fix it.");
        }
    }

    private static bool Busy =>
        Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51] || Plugin.Condition[ConditionFlag.Casting]
        || LifestreamTravel.IsBusy;

    private static string Clean(string text) => new string(text.Where(c => !char.IsControl(c) && c != '￼').ToArray()).Trim();

    private static AtkUnitBase* Visible(string name)
    {
        var addon = Plugin.GameGui.GetAddonByName(name);
        if (addon.Address == nint.Zero)
        {
            return null;
        }

        var unit = (AtkUnitBase*)addon.Address;
        return unit->IsVisible ? unit : null;
    }

    private static string? Text(AtkValue value) =>
        value.Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString ? Plain(value) : null;

    /// <summary>
    /// Reads a string value as plain text. Shop and menu strings carry SeString payloads (item links, colours) that
    /// showed as "H%I&amp;Riviera ChairIH" when read as raw bytes (Renomaly's shop check, 2026-12-14).
    /// </summary>
    internal static string Plain(AtkValue value)
    {
        if (value.String.Value == null)
        {
            return string.Empty;
        }

        return Clean(Dalamud.Memory.MemoryHelper.ReadSeStringNullTerminated((nint)value.String.Value).TextValue);
    }

    private long Elapsed => Environment.TickCount64 - stepStarted;

    private void Go(Step next, string? status = null)
    {
        if (next != step)
        {
            walkBest = float.MaxValue;
            walkBestAt = Environment.TickCount64;
            walkStuck = 0;
        }

        step = next;
        stepStarted = Environment.TickCount64;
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
        walkStarted = false;
        menuTried = false;
        housingShardSent = false;
        loggedAetheryte = false;
        Go(Step.Travel, $"Going to {stop.Vendor.Vendor.Label} ({stopIndex + 1} of {route.Stops.Count})");
    }

    private void NextStop()
    {
        var shop = Visible("Shop");
        if (shop != null)
        {
            shop->Close(true);
        }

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

        var territory = Plugin.ClientState.TerritoryType;
        if (territory == stop.Vendor.Vendor.Territory)
        {
            if (!Busy)
            {
                // In a housing district, always hop to the shard nearest the merchant first (Renomaly, 2026-12-14).
                if (PaissaMapping.DistrictWithId((int)territory) is not null && LifestreamTravel.IsAvailable)
                {
                    Go(Step.HousingShard, $"Taking the aethernet to {stop.Vendor.Vendor.Name}");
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
            if (Elapsed > 120_000)
            {
                Stop($"the trip to {stop.Vendor.Vendor.Place} took too long.");
            }

            return;
        }

        if (travelStarted)
        {
            // Arrived at the shard's city: take the aethernet the rest of the way.
            if (shardAetheryte.TryGetValue(stop.Vendor.Vendor.Territory, out var shard)
                && Plugin.DataManager.GetExcelSheet<Aetheryte>().GetRowOrDefault(shard.Main) is { } main && main.Territory.RowId == territory)
            {
                Go(Step.Shard);
                return;
            }

            if (Elapsed > 30_000)
            {
                Stop($"couldn't get to {stop.Vendor.Vendor.Place}. Is its aetheryte attuned?");
            }

            return;
        }

        travelStarted = true;
        stepStarted = Environment.TickCount64;
        if (PaissaMapping.DistrictWithId((int)stop.Vendor.Vendor.Territory) is { } district)
        {
            var world = Plugin.ObjectTable.LocalPlayer is { } player && player.CurrentWorld.IsValid ? player.CurrentWorld.Value.Name.ToString() : string.Empty;
            Plugin.Log.Information($"{Tag} Lifestream to {district} ward 1, {world}");
            if (world.Length == 0 || !LifestreamTravel.GoToWard(world, district, 1))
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
        if (!FFXIVClientStructs.FFXIV.Client.Game.UI.Telepo.Instance()->Teleport(aetheryte, 0))
        {
            Stop($"the teleport to {stop.Vendor.Vendor.Place} didn't start.");
        }
    }

    private void TakeShard(ShoppingStop<Merchant> stop)
    {
        if (Refused(AutomatedAction.Travel))
        {
            return;
        }

        if (Plugin.ClientState.TerritoryType == stop.Vendor.Vendor.Territory && !Busy)
        {
            walkStarted = false;
            Go(Step.Walk, $"Walking to {stop.Vendor.Vendor.Name}");
            return;
        }

        if (Busy)
        {
            return;
        }

        if (Elapsed > 45_000)
        {
            Stop($"the aethernet to {stop.Vendor.Vendor.Place} didn't work.");
            return;
        }

        if (!walkStarted && shardAetheryte.TryGetValue(stop.Vendor.Vendor.Territory, out var shard))
        {
            walkStarted = true;
            Plugin.Log.Information($"{Tag} aethernet shard {shard.Shard}");
            if (!LifestreamTravel.AethernetTeleport(shard.Shard))
            {
                Stop($"Lifestream couldn't take the aethernet to {stop.Vendor.Vendor.Place}. It needs you next to an aetheryte.");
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
            return;
        }

        if (Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            return;
        }

        if (housingShardSent)
        {
            // Lifestream accepts the hop at once but may take a few seconds to start it (Renomaly's log, 2026-12-14:
            // the run walked off 3 s after the request, before the hop happened). Walk only once the hop is over:
            // a load was seen and the zone settled, or the player stands by the shard; give up after 30 s.
            var nearShard = Vector2.Distance(new Vector2(me.Position.X, me.Position.Z), housingShardAt) < 25f;
            var hopped = (housingShardBusySeen && Environment.TickCount64 - settledFrom > 1_500) || nearShard;
            if (hopped || Elapsed > 30_000)
            {
                Plugin.Log.Information($"{Tag} shard hop {(hopped ? "done" : "didn't happen in 30 s")}, walking");
                Go(Step.Walk, $"Walking to {stop.Vendor.Vendor.Name}");
            }

            return;
        }

        var vendor = stop.Vendor.Vendor;
        var target = plugin.Sources.NearestSpot(vendor, me.Position) ?? new Vector3(vendor.X, vendor.Y, vendor.Z);
        var shard = plugin.Sources.NearestHousingShard(vendor.Territory, target);
        var flatTarget = new Vector2(target.X, target.Z);
        var mine = Vector2.Distance(new Vector2(me.Position.X, me.Position.Z), flatTarget);
        if (shard is not { } nearest || mine <= Vector2.Distance(nearest.Position, flatTarget) + 5f)
        {
            Plugin.Log.Information($"{Tag} no shard hop: {mine:0.0} yalms from the merchant{(shard is { } s ? $", nearest shard {s.Name} is {Vector2.Distance(s.Position, flatTarget):0.0}" : ", no shard found")}");
            Go(Step.Walk, $"Walking to {vendor.Name}");
            return;
        }

        // Lifestream only hops from within 4.6 yalms of an aetheryte or shard in a housing district ("Destination could
        // not be found (3)" otherwise, Renomaly's test 2026-12-14). Walk to the nearest one first when it's close.
        var aetheryte = NearestAetheryteObject(me.Position);
        if (!loggedAetheryte)
        {
            loggedAetheryte = true;
            Plugin.Log.Information($"{Tag} nearest aetheryte or shard: {(aetheryte is { } a ? $"{Vector3.Distance(me.Position, a):0.0} yalms" : "none in sight")}");
        }

        if (aetheryte is { } stone && Vector3.Distance(me.Position, stone) > 4f)
        {
            var away = Vector3.Distance(me.Position, stone);
            if (away > 60f || Elapsed > 45_000)
            {
                Plugin.Log.Information($"{Tag} no shard hop: nearest aetheryte is {away:0.0} yalms away");
                Go(Step.Walk, $"Walking to {vendor.Name}");
                return;
            }

            Status = "Walking to the aetheryte";
            WalkWithNavmesh(stone, "the aetheryte", 3f);
            return;
        }

        StopWalking();
        if (aetheryte is null)
        {
            Plugin.Log.Information($"{Tag} no aetheryte in sight; walking");
            Go(Step.Walk, $"Walking to {vendor.Name}");
            return;
        }

        housingShardSent = true;
        housingShardBusySeen = false;
        housingShardAt = nearest.Position;
        stepStarted = Environment.TickCount64;
        Plugin.Log.Information($"{Tag} housing shard {nearest.Row} {nearest.Name}, {Vector2.Distance(nearest.Position, flatTarget):0.0} yalms from the merchant (player {mine:0.0})");
        if (!LifestreamTravel.HousingShard(nearest.Row))
        {
            Plugin.Log.Information($"{Tag} Lifestream refused the shard hop; walking");
            Go(Step.Walk, $"Walking to {vendor.Name}");
        }
    }

    // Housing district shards are event objects named "Aethernet shard", not aetheryte objects; Lifestream finds them by
    // these EObjName rows' names (Utils.AethernetShards): 2000151 aethernet shard, 2003395 the housing one, 2014665.
    private static HashSet<uint>? shardObjectIds;

    private static HashSet<uint> ShardObjectIds()
    {
        if (shardObjectIds is not null)
        {
            return shardObjectIds;
        }

        var ids = new HashSet<uint>();
        try
        {
            var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.EObjName>();
            var names = new[] { 2000151u, 2003395u, 2014665u }
                .Select(id => sheet.GetRowOrDefault(id)?.Singular.ToString() ?? string.Empty)
                .Where(n => n.Length > 0)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var row in sheet)
            {
                if (names.Contains(row.Singular.ToString()))
                {
                    ids.Add(row.RowId);
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, $"{Tag} shard names");
        }

        return shardObjectIds = ids;
    }

    private static Vector3? NearestAetheryteObject(Vector3 from)
    {
        var shards = ShardObjectIds();
        Vector3? best = null;
        var bestDistance = float.MaxValue;
        foreach (var obj in Plugin.ObjectTable)
        {
            var isAetheryte = obj.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Aetheryte || shards.Contains(obj.BaseId);
            if (!isAetheryte || !obj.IsTargetable)
            {
                continue;
            }

            var distance = Vector3.Distance(from, obj.Position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = obj.Position;
            }
        }

        return best;
    }

    private NpcSpot? FindNpc(ShoppingStop<Merchant> stop)
    {
        foreach (var obj in Plugin.ObjectTable)
        {
            if (obj.BaseId == stop.Vendor.Vendor.NpcId && obj.IsTargetable)
            {
                return new NpcSpot(obj.Address, obj.Position);
            }
        }

        return null;
    }

    private void Walk(ShoppingStop<Merchant> stop)
    {
        if (Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            return;
        }

        var npc = FindNpc(stop);
        var target = npc?.Position
            ?? plugin.Sources.NearestSpot(stop.Vendor.Vendor, me.Position)
            ?? new Vector3(stop.Vendor.Vendor.X, stop.Vendor.Vendor.Y, stop.Vendor.Vendor.Z);
        if (npc is not null && Vector3.Distance(me.Position, target) <= InteractRange)
        {
            StopWalking();
            Go(Step.Talk, $"Talking to {stop.Vendor.Vendor.Name}");
            return;
        }

        if (Elapsed > 240_000)
        {
            Stop($"couldn't reach {stop.Vendor.Vendor.Name}.");
            return;
        }

        if (!CanWalk)
        {
            if (!walkStarted)
            {
                walkStarted = true;
                Plugin.GameGui.OpenMapWithMapLink(new Dalamud.Game.Text.SeStringHandling.Payloads.MapLinkPayload(stop.Vendor.Vendor.Territory, stop.Vendor.Vendor.Map, (int)(stop.Vendor.Vendor.X * 1000), (int)(stop.Vendor.Vendor.Z * 1000)));
                Plugin.ChatGui.Print($"Walk to {stop.Vendor.Vendor.Name} ({stop.Vendor.Vendor.Coords}). Install vnavmesh and EstateKeeper walks there for you.", "EstateKeeper");
            }

            return;
        }

        WalkWithNavmesh(target, "the merchant");
    }

    private static void StopWalking() => NavmeshWalker.Stop();

    /// <summary>
    /// Keeps vnavmesh walking towards a point. vnavmesh answers false when it can't start a path; three refusals in a
    /// row stop the run with the reason instead of waiting for the step's time limit.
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
        if (Environment.TickCount64 - settledFrom < 4_000)
        {
            Status = "Waiting for the zone to load";
            walkBestAt = Environment.TickCount64;
            return;
        }

        if (!NavmeshWalker.IsReady)
        {
            if (NavmeshWalker.BuildProgress is { } progress && progress >= 0 && progress < 1)
            {
                Status = $"vnavmesh is loading this zone ({progress:P0})";
            }

            return;
        }

        var distance = Plugin.ObjectTable.LocalPlayer is { } me ? Vector3.Distance(me.Position, target) : float.MaxValue;
        var now = Environment.TickCount64;
        if (distance < walkBest - 1f)
        {
            walkBest = distance;
            walkBestAt = now;
        }

        if (NavmeshWalker.IsMoving)
        {
            // No closer for 8 seconds while vnavmesh says it's moving: stuck on something. Stop and path again,
            // and give up after three tries instead of running into a wall until the step's time limit.
            if (now - walkBestAt > 8_000)
            {
                StopWalking();
                walkBestAt = now;
                Plugin.Log.Information($"{Tag} stuck {distance:0.0} yalms from {what}, try {walkStuck + 1}");
                if (++walkStuck >= 3)
                {
                    Stop($"got stuck on the way to {what}, {distance:0} yalms away. Walk there yourself, then start the run again.");
                }
            }

            return;
        }

        Plugin.Log.Information($"{Tag} walk to {what} at {target} ({distance:0.0} yalms, territory {Plugin.ClientState.TerritoryType}, navmesh ready {NavmeshWalker.IsReady})");
        if (NavmeshWalker.MoveCloseTo(target, range))
        {
            walkStarted = true;
            walkRefusals = 0;
            return;
        }

        if (++walkRefusals >= 3)
        {
            Stop($"vnavmesh couldn't find a way to {what}. Check that it's up to date.");
        }
    }

    private void Talk(ShoppingStop<Merchant> stop)
    {
        if (Refused(AutomatedAction.Interact))
        {
            return;
        }

        if (Visible("Shop") != null)
        {
            Go(Step.Buy, $"Buying from {stop.Vendor.Vendor.Name}");
            return;
        }

        if (Visible("SelectString") != null || Visible("SelectIconString") != null)
        {
            Go(Step.Menu);
            return;
        }

        // Talk once right away, and once more if nothing opened.
        if (Elapsed < 300 || (Elapsed > 4_000 && Elapsed < 4_300))
        {
            if (FindNpc(stop) is { } npc)
            {
                Plugin.Log.Information($"{Tag} interact with {stop.Vendor.Vendor.Name}");
                TargetSystem.Instance()->InteractWithObject((GameObjectStruct*)npc.Address, true);
            }
        }

        if (Elapsed > 15_000)
        {
            Plugin.ChatGui.Print($"Open {stop.Vendor.Vendor.Name}'s shop and EstateKeeper buys the list.", "EstateKeeper");
            Go(Step.Menu);
        }
    }

    private void PickMenu(ShoppingStop<Merchant> stop)
    {
        if (Refused(AutomatedAction.Interact))
        {
            return;
        }

        if (Visible("Shop") != null)
        {
            Go(Step.Buy, $"Buying from {stop.Vendor.Vendor.Name}");
            return;
        }

        if (Elapsed > 60_000)
        {
            Stop($"{stop.Vendor.Vendor.Name}'s shop didn't open.");
            return;
        }

        if (menuTried)
        {
            return;
        }

        var unit = Visible("SelectString");
        var isIcon = false;
        if (unit == null)
        {
            unit = Visible("SelectIconString");
            isIcon = true;
        }

        if (unit == null)
        {
            return;
        }

        var menu = isIcon ? (PopupMenu*)&((AddonSelectIconString*)unit)->PopupMenu : (PopupMenu*)&((AddonSelectString*)unit)->PopupMenu;
        var entries = new List<string>();
        for (var i = 0; i < menu->EntryCount; i++)
        {
            entries.Add(Clean(Dalamud.Memory.MemoryHelper.ReadSeStringNullTerminated((nint)(byte*)menu->EntryNames[i]).TextValue));
        }

        Plugin.Log.Information($"{Tag} menu: {string.Join(" | ", entries)}");
        var labels = plugin.Sources.MenuLabels(stop.Vendor.ShopId).Select(Clean).ToList();
        Plugin.Log.Information($"{Tag} looking for: {string.Join(" | ", labels)}");
        var index = entries.FindIndex(e => labels.Any(l => e.Equals(l, StringComparison.OrdinalIgnoreCase)));
        if (index < 0)
        {
            index = entries.FindIndex(e => labels.Any(l => e.Contains(l, StringComparison.OrdinalIgnoreCase) || l.Contains(e, StringComparison.OrdinalIgnoreCase)));
        }

        menuTried = true;
        if (index < 0)
        {
            Plugin.Log.Information($"{Tag} no menu line matches: {string.Join(" | ", labels)}");
            Plugin.ChatGui.Print($"Pick the shop in {stop.Vendor.Vendor.Name}'s menu and EstateKeeper buys the list.", "EstateKeeper");
            return;
        }

        Plugin.Log.Information($"{Tag} pick menu line {index}: {entries[index]}");
        unit->FireCallbackInt(index);
    }

    private void Buy(ShoppingStop<Merchant> stop)
    {
        if (Refused(AutomatedAction.Purchase))
        {
            return;
        }

        var shop = Visible("Shop");
        if (shop == null)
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
            results.Add(new ShoppingResult(need.Name, need.Quantity, boughtOfItem, boughtOfItem * need.UnitPrice, stop.Vendor.Vendor.Label, null));
            itemIndex++;
            boughtOfItem = 0;
            return;
        }

        var inventory = InventoryManager.Instance();
        var spent = SpentSoFar(boughtOfItem * need.UnitPrice);
        var stack = Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(need.ItemId) is { } row ? (int)row.StackSize : 1;
        var decision = MerchantDecision.Decide(left, need.UnitPrice, stack, spent, spendLimit, inventory->GetGil(), keepGil);
        if (decision.Amount <= 0)
        {
            Stop($"stopped before {need.Name}: {decision.Reason}.");
            return;
        }

        if (inventory->GetEmptySlotsInBag() == 0)
        {
            if (!TryDropOff(true))
            {
                Stop(FullReason());
            }

            return;
        }

        var index = ShopIndex(shop, stop.Vendor.ShopId, need.ItemId, need.Name);
        if (index < 0)
        {
            Stop($"couldn't find {need.Name} in {stop.Vendor.Vendor.Name}'s shop.");
            return;
        }

        var amount = decision.Amount;
        if (Authorise(need.ItemId, need.Name, stop.Vendor.Vendor.Name, false, amount, amount * need.UnitPrice) is { } refusedBuy)
        {
            Stop($"stopped before {need.Name}: {refusedBuy}.");
            return;
        }

        var argCount = plugin.Configuration.ShopCallbackArgs == 3 ? 3 : 4;
        Plugin.Log.Information($"{Tag} buy {amount}x {need.Name} (shop line {index}, {argCount} callback values)");
        var values = stackalloc AtkValue[4];
        values[0].Type = AtkValueType.Int;
        values[0].Int = 0;
        values[1].Type = AtkValueType.Int;
        values[1].Int = index;
        values[2].Type = AtkValueType.Int;
        values[2].Int = amount;
        values[3].Type = 0;
        values[3].Int = 0;
        shop->FireCallback((uint)argCount, values);
        purchaseSent = Environment.TickCount64;
        Go(Step.Confirm, $"Buying {need.Name} from {stop.Vendor.Vendor.Name}");
    }

    private void Confirm(ShoppingStop<Merchant> stop)
    {
        if (Refused(AutomatedAction.Purchase))
        {
            return;
        }

        var need = stop.Items[itemIndex];
        var state = Observe(Environment.TickCount64 - purchaseSent > 8_000);
        if (state == PurchaseState.Confirmed && pending is { } done)
        {
            boughtOfItem += done.Got;
            NoteBought(need.ItemId, done.Got);
            Plugin.Log.Information($"{Tag} bought {done.Got}x {need.Name}");
            Go(Step.Buy);
            nextTick = Environment.TickCount64 + 400;
            return;
        }

        var yesno = Visible("SelectYesno");
        if (yesno != null && yesno->AtkValuesCount > 0)
        {
            var text = Text(yesno->AtkValues[0]) ?? string.Empty;
            Plugin.Log.Information($"{Tag} prompt: {text}");
            if (text.Contains(need.Name, StringComparison.OrdinalIgnoreCase) || text.Contains("gil", StringComparison.OrdinalIgnoreCase))
            {
                yesno->FireCallbackInt(0);
                return;
            }

            Stop($"the game asked something EstateKeeper doesn't recognise: \"{text}\"");
            return;
        }

        if (state == PurchaseState.Uncertain)
        {
            Go(Step.Buy);
            Hold($"EstateKeeper can't tell whether {need.Name} was bought. Check your bags, then answer in the shopping run window.");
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
    private int ShopIndex(AtkUnitBase* shop, uint shopId, uint itemId, string name)
    {
        if (itemIndex == 0 && boughtOfItem == 0)
        {
            var logged = new List<string>();
            for (var i = 0; i < shop->AtkValuesCount; i++)
            {
                if (Text(shop->AtkValues[i]) is { Length: > 0 } t)
                {
                    logged.Add($"{i}={t}");
                }
            }

            Plugin.Log.Information($"{Tag} shop values: {string.Join(" | ", logged)}");
        }

        if (!plugin.Configuration.ShopLookupByName)
        {
            // ECommons' AddonMaster.Shop reads the line count at value 2 and item ids from value 441 on.
            var index = ShopCheck.ShopLineById(shop, itemId);
            Plugin.Log.Information($"{Tag} shop line by id for {itemId}: {index}");
            if (index >= 0)
            {
                return index;
            }
        }

        var shopNames = plugin.Sources.ShopLines(shopId).Select(l => Clean(l.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var texts = new string?[shop->AtkValuesCount];
        for (var i = 0; i < shop->AtkValuesCount; i++)
        {
            texts[i] = Text(shop->AtkValues[i]);
        }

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
            if (returnHome && homeWorld.Length > 0 && !here.Equals(homeWorld, StringComparison.OrdinalIgnoreCase) && CanChangeWorld)
            {
                worldStarted = false;
                travel.Reset();
                travel.Sent();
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
        travel.Reset();
        travel.Sent();
        if (!seenWorlds.Contains(stop.World))
        {
            seenWorlds.Add(stop.World);
        }

        worldRefused = false;
        Go(Step.World, $"Going to {stop.World} for the market board ({marketIndex + 1} of {market.Count})");
    }

    private volatile bool worldRefused;

    /// <summary>Stops listening to the chat log, when the plugin unloads.</summary>
    public void Dispose() => Plugin.ChatGui.ChatMessage -= OnChatMessage;

    /// <summary>
    /// A congested world turns visitors away with "This World is experiencing congestion. Character movement is
    /// limited at this time." (Renomaly's run kept trying to travel there, 2026-12-15). Nothing else changes on screen,
    /// so the run reads it from the chat log while it's on its way to a world. English wording only for now.
    /// </summary>
    private void OnChatMessage(Dalamud.Game.Chat.IHandleableChatMessage message)
    {
        if (step == Step.World && message.Message.TextValue.Contains("experiencing congestion", StringComparison.OrdinalIgnoreCase))
        {
            worldRefused = true;
        }
    }

    private bool Arrived(string world) =>
        CurrentWorld().Equals(world, StringComparison.OrdinalIgnoreCase) && !Busy && Plugin.ObjectTable.LocalPlayer is not null;

    private void ChangeWorld()
    {
        if (Refused(AutomatedAction.Travel))
        {
            return;
        }

        var stop = market[marketIndex];
        if (Arrived(stop.World))
        {
            Go(Step.Board, $"Walking to the market board on {stop.World}");
            return;
        }

        if (worldRefused)
        {
            // No point trying again: the world stays closed to visitors for a while.
            worldRefused = false;
            if (LifestreamTravel.IsBusy)
            {
                LifestreamTravel.Abort();
            }

            // Remembered for an hour, so Retry remaining and Continue run plan around it too.
            plugin.Planner.NoteCongested(stop.World);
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
            if (!travel.Retry())
            {
                SkipWorld($"the trip to {stop.World} was interrupted {travel.Retries} times.");
                return;
            }

            Plugin.Log.Information($"{Tag} the trip to {stop.World} stalled (teleport cancelled?); trying again ({travel.Retries} of 3)");
            Status = $"The trip to {stop.World} was interrupted · trying again";
            Note($"The trip to {stop.World} was interrupted. Trying again ({travel.Retries} of 3).");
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
            var (sameDc, crossDc) = LifestreamTravel.CanVisitParts(stop.World);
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

            if (!LifestreamTravel.ChangeWorldVia(stop.World, LifestreamTravel.LimsaGateway))
            {
                SkipWorld($"Lifestream couldn't go to {stop.World} (busy, or travel there isn't allowed right now).");
            }
        }
    }

    /// <summary>True once a trip that was sent has had nothing casting, loading or travelling for ten seconds.</summary>
    private bool TravelStalled() => travel.Stalled(Busy, Environment.TickCount64);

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

        var here = Plugin.ClientState.TerritoryType;
        if (here == LimsaLowerDecks)
        {
            return false;
        }

        if (limsaSentAt != 0)
        {
            // Sent, and this is only reached when nothing is casting or loading. A few seconds on and still not in Limsa
            // means the cast was cancelled: send it again, twice at most, then carry on from wherever we are.
            if (Environment.TickCount64 - limsaSentAt < 4_000)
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

        limsaSentAt = Environment.TickCount64;
        Plugin.Log.Information($"{Tag} teleport to Limsa Lominsa (aetheryte {aetheryte}) for the market board, from territory {here}");
        if (!FFXIVClientStructs.FFXIV.Client.Game.UI.Telepo.Instance()->Teleport(aetheryte, 0))
        {
            Plugin.Log.Information($"{Tag} the teleport to Limsa Lominsa didn't start");
            limsaSentAt = Environment.TickCount64 - 30_000;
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
        if (Plugin.ObjectTable.LocalPlayer is not { } me || !CanWalk
            || !mainAetheryte.TryGetValue(Plugin.ClientState.TerritoryType, out var row))
        {
            return false;
        }

        var stone = Plugin.ObjectTable.FirstOrDefault(o => o.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Aetheryte && o.BaseId == row && o.IsTargetable);
        if (stone is null)
        {
            return false;
        }

        var away = Vector3.Distance(me.Position, stone.Position);
        if (away <= 20f || away > 120f || Elapsed > 60_000)
        {
            StopWalking();
            return false;
        }

        Status = "Walking to the aetheryte";
        WalkWithNavmesh(stone.Position, "the aetheryte", 12f);
        return true;
    }

    private static NpcSpot? FindBoard()
    {
        if (Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            return null;
        }

        NpcSpot? best = null;
        var bestDistance = float.MaxValue;
        foreach (var obj in Plugin.ObjectTable)
        {
            if (!obj.IsTargetable || !obj.Name.TextValue.Equals("Market Board", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var distance = Vector3.Distance(me.Position, obj.Position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = new NpcSpot(obj.Address, obj.Position);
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
        if (Visible("ItemSearch") != null)
        {
            StopWalking();
            NextMarketItem(first: true);
            return;
        }

        if (Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            return;
        }

        var board = FindBoard();
        if (board is null)
        {
            if (Busy || Environment.TickCount64 - settledFrom < 3_000)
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

            if (Elapsed > 8_000 && Environment.TickCount64 - settledFrom > 8_000)
            {
                SkipWorld($"no market board near where you arrived on {stop.World}.");
            }

            return;
        }

        // Some spots next to a board can't target it (Renomaly's test 2026-12-14: standing at an angle). Try twice from
        // where we stand, then walk round to the next side of the board and try again, up to four sides.
        var goal = boardSpot ?? board.Position;
        var reach = boardSpot is null ? InteractRange : 1f;
        if (Vector3.Distance(me.Position, goal) <= reach && Vector3.Distance(me.Position, board.Position) <= InteractRange + 1.5f)
        {
            StopWalking();
            var now = Environment.TickCount64;
            if (boardSideSince == 0)
            {
                boardSideSince = now;
            }

            if (now - requestedAt > 4_000)
            {
                requestedAt = now;
                boardTries++;
                var target = (GameObjectStruct*)board.Address;
                TargetSystem.Instance()->Target = target;
                var result = TargetSystem.Instance()->InteractWithObject(target, boardTries % 2 == 1);
                Plugin.Log.Information($"{Tag} open the market board ({Vector3.Distance(me.Position, board.Position):0.0} yalms, side {boardSide + 1}, try {boardTries}, result {result})");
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
                    Plugin.ChatGui.Print("Open the market board and EstateKeeper carries on buying.", "EstateKeeper");
                }
            }

            return;
        }

        if (Elapsed > 180_000)
        {
            SkipWorld($"couldn't reach the market board on {stop.World}.");
            return;
        }

        if (!CanWalk)
        {
            if (!walkStarted)
            {
                walkStarted = true;
                Plugin.ChatGui.Print("Walk to the market board. Install vnavmesh and EstateKeeper walks there for you.", "EstateKeeper");
            }

            return;
        }

        WalkWithNavmesh(goal, "the market board", boardSpot is null ? 2.5f : 0.8f);
    }

    private static InfoProxyItemSearch* SearchProxy() =>
        (InfoProxyItemSearch*)InfoModule.Instance()->GetInfoProxyById(InfoProxyId.ItemSearch);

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

        var proxy = SearchProxy();
        ((InfoProxyInterface*)proxy)->ClearListData();
        proxy->ListingCount = 0;
        proxy->SearchItemId = need.ItemId;
        ((InfoProxyInterface*)proxy)->RequestData();
        requestedAt = Environment.TickCount64;
        Go(Step.Search, $"{market[marketIndex].World} · looking up {need.Name}");
        nextTick = Environment.TickCount64 + 800;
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
        var worlds = Tried(need.ItemId);
        if (!alternatives.TryGetValue(need.ItemId, out var options))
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
        if (!alternatives.TryGetValue(need.ItemId, out var options))
        {
            return new ReplanChoice(ReplanKind.None, string.Empty, 0, 0, null);
        }

        var room = ledger?.Remaining ?? (spendLimit - SpentSoFar(spentOfItem));
        var ahead = market.Skip(marketIndex + 1).Select(m => m.World).ToList();
        var (worldMustSave, transferMustSave) = runPrefs.DetourMustSave;
        return Replanner.Decide(
            [.. options.Select(o => (o.World, o.Price))],
            Tried(need.ItemId),
            left,
            room,
            CurrentWorld(),
            ahead,
            w => plugin.Worlds.DataCenterOf(w),
            _ => CanChangeWorld,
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
        };
        var later = market.FindIndex(Math.Min(replan.From, market.Count), m => m.World.Equals(replan.Choice.World, StringComparison.OrdinalIgnoreCase));
        if (later >= 0)
        {
            market[later] = market[later] with { Items = [.. market[later].Items, line] };
        }
        else
        {
            market.Add(new MarketStop(replan.Choice.World, plugin.Worlds.DataCenterOf(replan.Choice.World), [line]));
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
    private static bool FitsBags(InventoryManager* inventory, uint itemId, int quantity, bool hq)
    {
        var free = (int)inventory->GetEmptySlotsInBag();
        if (InventoryCapacity.IsCrystal(itemId))
        {
            var held = inventory->GetInventoryItemCount(itemId);
            return InventoryCapacity.Fits(quantity, InventoryCapacity.CrystalBagLimit, InventoryCapacity.CrystalBagLimit - held, 0);
        }

        if (free > 0)
        {
            return true;
        }

        var stack = Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId) is { } row ? Math.Max(1, (int)row.StackSize) : 1;
        var room = 0;
        foreach (var type in BagTypes)
        {
            var container = inventory->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded)
            {
                continue;
            }

            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot != null && slot->GetBaseItemId() == itemId && slot->IsHighQuality() == hq)
                {
                    room += Math.Max(0, stack - (int)slot->GetQuantity());
                }
            }
        }

        return InventoryCapacity.Fits(quantity, stack, room, 0);
    }

    private static readonly InventoryType[] BagTypes = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    private void Search()
    {
        var stop = market[marketIndex];
        var need = stop.Items[itemIndex];
        if (Visible("ItemSearch") == null && Visible("ItemSearchResult") == null)
        {
            SkipWorld("the market board closed.");
            return;
        }

        var proxy = SearchProxy();
        var count = (int)Math.Min(proxy->ListingCount, 100u);
        var ready = count > 0 && proxy->Listings[0].ItemId == need.ItemId;
        if (!ready)
        {
            if (Environment.TickCount64 - requestedAt > 7_000)
            {
                MarketResult(need, $"no listings on {stop.World}");
            }

            return;
        }

        var options = new List<(int Quantity, long Unit, long Paid)>();
        for (var i = 0; i < count; i++)
        {
            ref var listing = ref proxy->Listings[i];
            var quantity = (int)listing.Quantity;
            var usable = listing.ItemId == need.ItemId && Core.Shopping.ItemQualities.Accepts(need.Quality, listing.IsHqItem) && quantity > 0;
            options.Add(usable ? (quantity, (long)listing.UnitPrice, MarketRun.PaidWithTax(listing.UnitPrice, quantity, listing.TotalTax)) : (0, long.MaxValue, long.MaxValue));
        }

        var left = need.Quantity - boughtOfItem;
        CheapestSeen = options.Where(o => o.Quantity > 0).Select(o => (long?)MarketRun.WithTax(o.Unit)).Min(); // Shown with tax.
        var inventory = InventoryManager.Instance();

        // Another seller's dearer listing on this board is a fallback like another world is: the same ceiling from
        // the price first planned, and not so much dearer than the next world that the strategy would travel for it
        // (Renomaly, 2026-12-15).
        var elsewhere = NextWorld(need, left);
        var reach = Replanner.Reach(runPrefs.FallbackCeilingFor(need.FirstPlanned), elsewhere, left, runPrefs.DetourMustSave.World, runPrefs.DetourMustSave.Transfer);
        var decision = MarketDecision.Decide(options, left, need.Price, capPercent, SpentSoFar(spentOfItem), spendLimit, inventory->GetGil(), keepGil, maxExcess, need.Ceiling, reach);
        if (decision.Fallback && fallbackNoted.Add(need.ItemId))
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
        if (!FitsBags(inventory, need.ItemId, options[pick].Quantity, proxy->Listings[pick].IsHqItem))
        {
            if (!TryDropOff(false))
            {
                Stop(FullReason());
            }

            return;
        }

        if (Authorise(need.ItemId, need.Name, stop.World, true, options[pick].Quantity, price) is { } refusedBuy)
        {
            Stop($"stopped before {need.Name}: {refusedBuy}.");
            return;
        }

        var chosen = (MarketBoardListing*)Unsafe.AsPointer(ref proxy->Listings[pick]);
        Plugin.Log.Information($"{Tag} buy {options[pick].Quantity}x {need.Name} at {options[pick].Unit:N0} each ({price:N0} with tax) on {stop.World}");
        if (!proxy->SetLastPurchasedItem(chosen) || !proxy->SendPurchaseRequestPacket())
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

        purchaseSent = Environment.TickCount64;
        Go(Step.Purchase, $"{stop.World} · buying {need.Name} {boughtOfItem + 1} of {need.Quantity}");
    }

    /// <summary>Gets what the run has spent: finished lines plus <paramref name="current"/> for the line in progress.</summary>
    private string? nextWorldNote;
    private readonly HashSet<uint> fallbackNoted = [];

    private long SpentSoFar(long current) => results.Sum(r => r.Spent) + current;

    private void AwaitPurchase()
    {
        var need = market[marketIndex].Items[itemIndex];
        var state = Observe(Environment.TickCount64 - purchaseSent > 8_000);
        if (state == PurchaseState.Confirmed && pending is { } done)
        {
            boughtOfItem += done.Got;
            NoteBought(need.ItemId, done.Got);
            spentOfItem += done.Paid;
            Plugin.Log.Information($"{Tag} bought {done.Got}x {need.Name} for {done.Paid:N0}");
            if (boughtOfItem >= need.Quantity)
            {
                MarketResult(need, null);
            }
            else
            {
                // Ask again: the bought listing is gone and prices may have moved. A pause keeps within the game's limits.
                nextTick = Environment.TickCount64 + 1_500;
                RequestListings(need);
            }

            return;
        }

        if (state == PurchaseState.Uncertain)
        {
            // Back to the listings once the player has answered and pressed Resume.
            Go(Step.Search);
            Hold($"EstateKeeper can't tell whether {need.Name} was bought. Check your bags, then answer in the shopping run window.");
            return;
        }

        if (state == PurchaseState.Failed)
        {
            MarketResult(need, "a purchase didn't go through (someone may have bought it first)");
        }
    }

    private static void CloseMarket()
    {
        foreach (var name in new[] { "ItemSearchResult", "ItemSearch" })
        {
            var unit = Visible(name);
            if (unit != null)
            {
                unit->Close(true);
            }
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
            if (!LifestreamTravel.ChangeWorldVia(homeWorld, LifestreamTravel.LimsaGateway))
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
        /// <summary>Gets the run's estimate: merchants plus the plan's market lines with tax, the same figure as Cost to finish.</summary>
        public long Total => Merchants.Total + MarketCost;

        /// <summary>Gets the lines for Export list.</summary>
        public IEnumerable<(string Where, string Item, int Quantity, long Price)> ExportLines() =>
            Merchants.Stops.SelectMany(s => s.Items.Select(i => (Where: s.Vendor.Vendor.Coords.Length > 0 ? $"{s.Vendor.Vendor.Label} ({s.Vendor.Vendor.Coords})" : s.Vendor.Vendor.Label, Item: i.Name, i.Quantity, Price: i.UnitPrice)))
                .Concat(Market.SelectMany(m => m.Items.Select(i => (Where: $"Market board, {m.World}", Item: i.Name, i.Quantity, i.Price))))
                .Concat(Unreachable.Select(i => (Where: $"Market board, {i.World}", Item: i.Name, i.Quantity, i.Price)))
                .Concat(Merchants.Unreachable.Select(i => (Where: "Merchant (travel there yourself)", Item: i.Name, i.Quantity, Price: i.UnitPrice)))
                .Concat(NotBuyable.Select(i => (Where: $"Not sold for gil: {i.How}", Item: i.Name, i.Quantity, Price: 0L)));
    }

    /// <summary>An item the run can't buy for gil.</summary>
    /// <param name="Name">The item's name.</param>
    /// <param name="Quantity">How many are still needed.</param>
    /// <param name="How">How to get it instead, in plain words.</param>
    internal sealed record NotBuyable(string Name, int Quantity, string How);

    /// <summary>A merchant and the gil shop of theirs that sells the items.</summary>
    internal sealed record Merchant(ItemSources.Vendor Vendor, uint ShopId);

    private sealed record NpcSpot(nint Address, Vector3 Position);
}
