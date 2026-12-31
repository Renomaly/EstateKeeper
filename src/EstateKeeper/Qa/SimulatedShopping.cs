// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Travel;
using EstateKeeper.Shopping;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper.Qa;

/// <summary>
/// The QA build's stand-in for the game, for the shopping run (DalamudQA Phase 3c): a model of one character in
/// Limsa Lominsa Lower Decks on each world, with a market board, gil, bags, travel and walking, all driven by a
/// <see cref="ShoppingScenario"/>. It never calls the game: it has no game types beyond the records the run's seam
/// uses, and the QA build doesn't compile GameShopping at all. Merchants stand in Limsa when the scenario lists them
/// (greeting, menus and shop; general shopping step 2, 2026-12-18), or in its housing district, whose aethernet shards
/// and floors it models (2026-12-22). Retainers aren't simulated; the run is told there are none.
/// </summary>
internal sealed class SimulatedShopping : IShoppingGame
{
    /// <summary>Limsa Lominsa Lower Decks.</summary>
    public const uint Limsa = 129;

    /// <summary>A zone with no market board, for scenarios that start away from Limsa.</summary>
    public const uint Elsewhere = 132;

    /// <summary>Limsa's main aetheryte row.</summary>
    public const uint LimsaAetheryte = 8;

    /// <summary>Gets how long a teleport's cast and load take.</summary>
    public const long TeleportMs = 5_000;

    /// <summary>Gets how long a world change takes.</summary>
    public const long WorldChangeMs = 6_000;

    /// <summary>Gets how long a stalled trip looks busy before nothing happens.</summary>
    public const long StallBusyMs = 1_500;

    /// <summary>Gets how late a slow purchase lands.</summary>
    public const long SlowPurchaseMs = 12_000;

    /// <summary>The congestion message the run listens for.</summary>
    public const string CongestionMessage = "This World is experiencing congestion. Character movement is limited at this time.";

    /// <summary>How long Lifestream looks busy before it gives up on an aethernet hop, as its log showed (2026-12-23).</summary>
    public const long HopTimeoutMs = 30_000;

    private const nint AetheryteHandle = 0x5110;
    private const nint BoardHandle = 0x5120;
    private const float WalkSpeed = 6f; // yalms a second
    private const int MaxActions = 500;
    private const nint MerchantHandleBase = 0x6000;
    private const nint ShardHandleBase = 0x7000;

    private static readonly Vector3 AetherytePosition = new(-84.03f, 20.77f, 0.02f);
    private static readonly Vector3 ArrivalPosition = new(-80f, 20.77f, 3f);
    private static readonly Vector3 BoardPosition = new(-123.46f, 17.99f, 10.12f);
    private static readonly Vector3 ElsewherePosition = new(10f, 0f, 10f);

    private readonly Func<long> clock;
    private readonly Action<string, bool> printer;
    private readonly HashSet<string> open = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, int> items = [];
    private readonly List<SimulatedAction> actions = [];
    private readonly Dictionary<string, int> stallsLeft = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, List<SimulatedListing>> boards = new(StringComparer.OrdinalIgnoreCase);
    private List<MarketListing> shown = [];
    private List<SimulatedListing> shownSource = [];
    private int purchaseIndex;
    private int searches;

    // The merchant being talked to and how far through their menus the talk is (-1 the greeting).
    private SimulatedMerchant? talking;
    private int menuAt;
    private readonly Dictionary<uint, long> currencies = [];
    private (int Index, int Amount)? exchangeAsked;
    private int pageCategory = -1;
    private (SimulatedMerchant Merchant, int Index, int Amount)? equipAsked;
    private bool equipTicked;
    private bool equipAccepted;
    private const string CannotEquip = "You cannot currently equip this item. Proceed with the transaction?";
    private int pageSubcategory = -1;
    private long loadedAt;

    // What's under way, by when it lands.
    private (long Until, uint Territory, long CastFrom, uint Fee)? teleport;
    private (long Until, string World, bool Arrives)? worldChange;
    private (long Start, List<Vector3> Way, float Range)? walk;
    private readonly List<(long At, uint ItemId, int Quantity, uint Paid)> slow = [];
    private (long Until, SimulatedShard Shard)? hop;
    private (long Until, SimulatedShard? Shard)? cityHop;
    private int cityHopsToFail;
    private string floor = string.Empty;
    private bool blocked;

    /// <summary>Initializes a new instance of the <see cref="SimulatedShopping"/> class.</summary>
    /// <param name="clock">Milliseconds, as the run counts them.</param>
    /// <param name="printer">Where the run's chat lines go, and whether each is an error.</param>
    public SimulatedShopping(Func<long> clock, Action<string, bool> printer)
    {
        this.clock = clock;
        this.printer = printer;
    }

    /// <inheritdoc/>
    public event Action<string>? ChatLine;

    /// <summary>Raised when something was bought: the item, how many and what was paid.</summary>
    public event Action<uint, int, uint>? Bought;

    /// <summary>Gets the scenario loaded, or null when none is (the run then can't start: see <see cref="ShoppingSimulation"/>).</summary>
    public ShoppingScenario? Scenario { get; private set; }

    /// <summary>Gets what the run asked the simulated game to do, oldest first.</summary>
    public IReadOnlyList<SimulatedAction> Actions => actions;

    /// <summary>Gets the chat lines the run printed, oldest first.</summary>
    public List<string> Chat { get; } = [];

    /// <inheritdoc/>
    public long Now => clock();

    /// <inheritdoc/>
    public bool IsLoggedIn => Scenario is not null;

    /// <inheritdoc/>
    public bool PlayerLoaded => Scenario is not null;

    /// <inheritdoc/>
    public ulong ContentId => Scenario is { } s ? 0x5A5A_0000_0000_0000UL + s.Character : 0UL;

    /// <inheritdoc/>
    public uint Territory
    {
        get
        {
            Update();
            return CurrentTerritory;
        }
    }

    /// <inheritdoc/>
    public Vector3? Position
    {
        get
        {
            Update();
            return Scenario is null || BetweenAreasNow ? null : Where();
        }
    }

    /// <inheritdoc/>
    public string CurrentWorld
    {
        get
        {
            Update();
            return World;
        }
    }

    /// <inheritdoc/>
    public string HomeWorld => Scenario?.HomeWorld ?? string.Empty;

    /// <inheritdoc/>
    public bool InCombat => (Scenario is { CombatAtMs: { } at } s && Now - loadedAt >= at && Now - loadedAt < at + s.CombatForMs)
        || (Scenario?.CombatAfterPurchases is { } sent && purchaseIndex >= sent);

    /// <inheritdoc/>
    public bool InDuty => false;

    /// <inheritdoc/>
    public bool BetweenAreasOrCasting
    {
        get
        {
            Update();
            return BetweenAreasNow;
        }
    }

    /// <inheritdoc/>
    public bool AtSummoningBell => false;

    /// <inheritdoc/>
    public uint Gil
    {
        get
        {
            Update();
            return GilLeft;
        }
    }

    /// <inheritdoc/>
    public uint FreeBagSlots
    {
        get
        {
            Update();
            return FreeSlots;
        }
    }

    /// <inheritdoc/>
    public bool CanChangeWorld => Scenario?.CanChangeWorld == true;

    /// <inheritdoc/>
    public bool TravelBusy
    {
        get
        {
            Update();
            return worldChange is not null || cityHop is not null;
        }
    }

    /// <inheritdoc/>
    public bool CanWalk => Scenario is not null;

    /// <inheritdoc/>
    public string HowToWalk => "Install vnavmesh or MappingTheRealm";

    /// <inheritdoc/>
    public bool NavReady => Scenario is not null;

    /// <inheritdoc/>
    public float? NavBuildProgress => null;

    /// <inheritdoc/>
    public bool NavMoving
    {
        get
        {
            Update();
            return walk is not null;
        }
    }

    /// <inheritdoc/>
    public bool NavSearching => false;

    /// <inheritdoc/>
    public bool NavHeld => NavMoving && blocked && Scenario is { RetryHeldBack: true } && walk is { } w && Vector3.Distance(Where(), w.Way[^1]) <= 0.1f;

    /// <inheritdoc/>
    public bool RetainersReady => false;

    private string World { get; set; } = string.Empty;

    private uint CurrentTerritory { get; set; }

    private Vector3 Standing { get; set; }

    private uint GilLeft { get; set; }

    private uint FreeSlots { get; set; }

    /// <summary>Gets the zone the scenario's merchants stand in.</summary>
    public uint MerchantTerritory => Scenario?.District?.Territory ?? Scenario?.City?.MerchantTerritory ?? Limsa;

    // A teleport casts for its first 5 seconds; in a city it then has a gap before the loading screen.
    private bool InLoadGap => teleport is { } t && Scenario?.City is not null && Now >= t.CastFrom + TeleportMs && Now < t.CastFrom + TeleportMs + Scenario.City.LoadGapMs;

    private bool BetweenAreasNow => teleport is { } cast && Now >= cast.CastFrom && !InLoadGap || hop is not null || worldChange is { } w && w.Until - Now < 2_000;

    /// <summary>Starts a scenario afresh: the character, bags, boards and the record of actions.</summary>
    /// <param name="scenario">The scenario, or null to unload.</param>
    public void Load(ShoppingScenario? scenario)
    {
        Scenario = scenario;
        actions.Clear();
        Chat.Clear();
        items.Clear();
        open.Clear();
        stallsLeft.Clear();
        shown = [];
        shownSource = [];
        teleport = null;
        worldChange = null;
        walk = null;
        hop = null;
        cityHop = null;
        cityHopsToFail = scenario?.City?.FailedHops ?? 0;
        blocked = false;
        Mounted = false;
        floor = string.Empty;
        slow.Clear();
        purchaseIndex = 0;
        searches = 0;
        talking = null;
        menuAt = 0;
        currencies.Clear();
        exchangeAsked = null;
        loadedAt = Now;
        boards = new(StringComparer.OrdinalIgnoreCase);
        if (scenario is null)
        {
            World = string.Empty;
            CurrentTerritory = 0;
            return;
        }

        foreach (var (name, world) in scenario.Worlds)
        {
            boards[name] = [.. world.Listings.Select(l => new SimulatedListing { ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, Hq = l.Hq })];
            stallsLeft[name] = world.Stalls;
        }

        World = string.IsNullOrWhiteSpace(scenario.StartWorld) ? scenario.HomeWorld : scenario.StartWorld;
        CurrentTerritory = scenario.StartInLimsa ? Limsa : Elsewhere;
        Standing = scenario.StartInLimsa ? ArrivalPosition : ElsewherePosition;
        if (scenario.District is { } district)
        {
            CurrentTerritory = district.Territory;
            Standing = district.Start.At;
            floor = district.Start.Floor;
        }

        if (scenario.City is { } city)
        {
            CurrentTerritory = city.Start is null ? Elsewhere : city.Territory;
            Standing = city.Start?.At ?? ElsewherePosition;
        }

        GilLeft = scenario.Gil;
        foreach (var (currency, held) in scenario.Currencies)
        {
            currencies[currency] = held;
        }

        FreeSlots = scenario.FreeBagSlots;
        foreach (var (itemId, count) in scenario.Owned)
        {
            if (itemId != 0 && count > 0)
            {
                items[itemId] = count;
            }
        }

        Act("load", scenario.Name);
    }

    /// <summary>Gets how many of an item the character holds now.</summary>
    /// <param name="itemId">The item.</param>
    /// <returns>The count.</returns>
    public int Held(uint itemId)
    {
        Update();
        return items.GetValueOrDefault(itemId);
    }

    /// <summary>
    /// The shops, bags and gil are as a scenario says from now on. The character stays where they are, and the record of
    /// actions goes on. Not while a run is under way.
    /// </summary>
    /// <param name="scenario">The scenario.</param>
    public void Restock(ShoppingScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        Scenario = scenario;
        boards = scenario.Worlds.ToDictionary(w => w.Key, w => w.Value.Listings.Select(l => new SimulatedListing { ItemId = l.ItemId, Quantity = l.Quantity, UnitPrice = l.UnitPrice, Hq = l.Hq }).ToList(), StringComparer.OrdinalIgnoreCase);
        items.Clear();
        foreach (var (item, count) in scenario.Owned)
        {
            items[item] = count;
        }

        GilLeft = scenario.Gil;
    }

    /// <summary>Gets a copy of everything the character holds now, by item id.</summary>
    /// <returns>The held items.</returns>
    public Dictionary<uint, int> HeldItems()
    {
        Update();
        return new Dictionary<uint, int>(items);
    }

    /// <inheritdoc/>
    public void Print(string text, string tag) => Say(text, false);

    /// <inheritdoc/>
    public void PrintError(string text, string tag) => Say(text, true);

    /// <inheritdoc/>
    public int ItemCount(uint itemId) => Held(itemId);

    /// <inheritdoc/>
    public IReadOnlyList<BagSlot?>? Container(InventoryType type) => null;

    /// <inheritdoc/>
    public BagSlot? Slot(InventoryType type, int slot) => null;

    /// <inheritdoc/>
    public int MoveItem(InventoryType from, int fromSlot, InventoryType to, int toSlot)
    {
        Act("move", $"{from} {fromSlot} to {to} {toSlot} (not simulated)");
        return -1;
    }

    /// <inheritdoc/>
    public void RequestListings(uint itemId)
    {
        Update();
        Act("search", $"{itemId} on {World}");
        searches++;
        if (Scenario?.IgnoredSearches.Contains(searches) == true)
        {
            // The game cleared its list and the answer never came.
            shownSource = [];
            shown = [];
            return;
        }

        shownSource = BoardHere()?.Where(l => l.ItemId == itemId).OrderBy(l => l.UnitPrice).ToList() ?? [];
        shown = [.. shownSource.Select(l => new MarketListing(l.ItemId, l.Quantity, l.UnitPrice, Tax(l), l.Hq))];
    }

    /// <inheritdoc/>
    public IReadOnlyList<MarketListing> Listings() => open.Contains("ItemSearch") ? shown : [];

    private long SlowMs => Scenario?.SlowPurchaseMs ?? SlowPurchaseMs;

    private bool StillWaiting => slow.Count > 0 && Scenario?.SlowPurchaseMs is null;

    /// <inheritdoc/>
    public bool BuyListing(int index)
    {
        Update();
        if (Scenario is null || index < 0 || index >= shown.Count || StillWaiting)
        {
            Act("buy", $"refused: listing {index} isn't on the board");
            return false;
        }

        var listing = shownSource[index];
        var outcome = purchaseIndex < Scenario.Purchases.Count ? Scenario.Purchases[purchaseIndex] : PurchaseOutcome.Taken;
        purchaseIndex++;
        var paid = (listing.UnitPrice * listing.Quantity) + Tax(listing);
        Act("buy", $"{listing.Quantity}x {listing.ItemId} at {listing.UnitPrice} on {World}: {outcome}");
        switch (outcome)
        {
            case PurchaseOutcome.Refused:
                return false;
            case PurchaseOutcome.Gone:
                Take(listing);
                return true;
            case PurchaseOutcome.Uncertain:
                GilLeft -= Math.Min(GilLeft, paid);
                Take(listing);
                return true;
            case PurchaseOutcome.Slow:
                slow.Add((Now + SlowMs, listing.ItemId, (int)listing.Quantity, paid));
                Take(listing);
                return true;
            default:
                if (paid > GilLeft || FreeSlots == 0 && !items.ContainsKey(listing.ItemId))
                {
                    Act("buy", "refused by the game: not enough gil or bag space");
                    return false;
                }

                Receive(listing.ItemId, (int)listing.Quantity, paid);
                Take(listing);
                return true;
        }
    }

    /// <inheritdoc/>
    public void AbortTravel()
    {
        Act("abort travel", worldChange?.World ?? string.Empty);
        worldChange = null;
    }

    /// <inheritdoc/>
    public bool GoToWard(string world, ResidentialDistrict district, int ward)
    {
        Update();
        if (Scenario?.District is not { WardTripRefused: false, Shards: [var first, ..] } || hop is not null)
        {
            Act("ward", $"{world} {district} {ward} (not simulated)");
            return false;
        }

        // Lifestream goes by way of the city and lands by the district's main aetheryte, the scenario's first shard.
        Act("ward", $"{world} {district} {ward}");
        walk = null;
        Mounted = false;
        hop = (Now + 20_000, Scenario.District.WardEntrance is { } gate ? new SimulatedShard { Name = "the ward's entrance", X = gate.X, Y = gate.Y, Z = gate.Z, Floor = gate.Floor } : first);
        return true;
    }

    /// <inheritdoc/>
    public bool ChangeWorldViaLimsa(string world)
    {
        Update();
        if (Scenario is null || worldChange is not null || teleport is not null)
        {
            Act("world", $"{world}: refused, busy");
            return false;
        }

        var target = Scenario.Worlds.GetValueOrDefault(world);
        var travel = target?.Travel ?? TravelOutcome.Arrive;
        if (travel == TravelOutcome.Stall && stallsLeft.GetValueOrDefault(world) <= 0)
        {
            travel = TravelOutcome.Arrive;
        }

        Act("world", $"{world}: {travel}");
        walk = null;
        switch (travel)
        {
            case TravelOutcome.Refuse:
                return false;
            case TravelOutcome.Congested:
                ChatLine?.Invoke(CongestionMessage);
                worldChange = (Now + StallBusyMs, world, false);
                return true;
            case TravelOutcome.Stall:
                stallsLeft[world]--;
                worldChange = (Now + StallBusyMs, world, false);
                return true;
            case TravelOutcome.WrongWorld when target!.LandsOn is { Length: > 0 } other:
                worldChange = (Now + WorldChangeMs, other, true);
                return true;
            default:
                worldChange = (Now + WorldChangeMs, world, true);
                return true;
        }
    }

    /// <inheritdoc/>
    public (bool? SameDc, bool? CrossDc) CanVisitParts(string world)
    {
        if (Scenario is null)
        {
            return (false, false);
        }

        var sameDc = DataCentreOf(world).Equals(DataCentreOf(World), StringComparison.OrdinalIgnoreCase);
        return (sameDc, !sameDc);
    }

    /// <inheritdoc/>
    public bool HousingShard(uint housingAethernetRow)
    {
        Update();
        var shards = Scenario?.District is { } district && CurrentTerritory == district.Territory ? district.Shards : [];
        if (Mounted || hop is not null || shards.FirstOrDefault(s => s.Row == housingAethernetRow) is not { } to || !shards.Any(s => Vector3.Distance(s.At, Where()) <= 4.6f))
        {
            Act("housing shard", $"{housingAethernetRow}: refused");
            return false;
        }

        Act("housing shard", to.Name);
        walk = null;
        hop = (Now + 3_000, to);
        return true;
    }

    /// <summary>Gets the shards of the scenario's housing district, or none for any other territory.</summary>
    /// <param name="territory">The territory asked about.</param>
    /// <returns>The shards.</returns>
    public IReadOnlyList<HousingShardSpot> HousingShards(uint territory) =>
        Scenario?.District is { } district && district.Territory == territory
            ? [.. district.Shards.Select(s => new HousingShardSpot(s.Row, s.Name, new Vector2(s.X, s.Z)))]
            : [];

    /// <inheritdoc/>
    public bool AethernetTeleport(uint aetheryteRow)
    {
        Update();
        if (Scenario?.City is not { } city || city.Shards.FirstOrDefault(s => s.Row == aetheryteRow) is not { } shard || cityHop is not null)
        {
            Act("aethernet", $"{aetheryteRow}: refused");
            return false;
        }

        // Asked before the loading screen, Lifestream loses its way in it and is busy until it times out.
        if (teleport is not null || cityHopsToFail > 0)
        {
            cityHopsToFail = teleport is null ? cityHopsToFail - 1 : cityHopsToFail;
            Act("aethernet", $"{shard.Name}: times out");
            cityHop = (Now + HopTimeoutMs, null);
            return true;
        }

        // Too far from the aetheryte ("Destination could not be found"): it takes the request and does nothing.
        if (city.IgnoresHops || CurrentTerritory != city.Territory || Where().Length() >= 30f)
        {
            Act("aethernet", $"{shard.Name}: not found");
            return true;
        }

        Act("aethernet", shard.Name);
        cityHop = (Now + 3_000, shard);
        return true;
    }

    /// <inheritdoc/>
    public bool Teleport(uint aetheryte)
    {
        Update();
        var city = Scenario?.City is { } c && c.Aetheryte == aetheryte ? c : null;
        var fee = TeleportCost(aetheryte) ?? 0;
        if (Scenario is null || (aetheryte != LimsaAetheryte && city is null) || teleport is not null || worldChange is not null || fee > GilLeft)
        {
            Act("teleport", $"{aetheryte}: refused");
            return false;
        }

        Act("teleport", $"{aetheryte} ({(city is null ? "Limsa Lominsa Lower Decks" : "City")})");
        walk = null;
        // A laggy server starts the cast late: until then nothing is casting (open live checks, 2026-12-19).
        var lag = Scenario.TeleportLagMs;
        teleport = city is null
            ? (Now + lag + TeleportMs, Limsa, Now + lag, fee)
            : (Now + lag + TeleportMs + city.LoadGapMs + 2_000, city.Territory, Now + lag, fee);
        return true;
    }

    /// <inheritdoc/>
    public uint? TeleportCost(uint aetheryte) => Scenario?.TeleportFees.TryGetValue(aetheryte, out var fee) == true ? fee : null;

    /// <inheritdoc/>
    public bool WalkTo(Vector3 target, float range)
    {
        Update();
        if (Scenario is null || BetweenAreasNow)
        {
            return false;
        }

        Act("walk", $"to {target.X:0.0},{target.Y:0.0},{target.Z:0.0} within {range:0.0}");
        if (Scenario.NoWayToWalk)
        {
            return true;
        }

        // Another floor: vnavmesh walks to right below or above it, then pushes against the wall.
        blocked = !SameFloor(target);
        walk = (Now, UpToAnything([Standing, blocked ? NearestReachable(Standing, target) : target]), range);
        return true;
    }

    /// <inheritdoc/>
    public bool WalkAlong(List<Vector3> points)
    {
        Update();
        if (Scenario is null || BetweenAreasNow || points.Count == 0)
        {
            return false;
        }

        Act("walk along", $"{points.Count} points to {points[^1].X:0.0},{points[^1].Y:0.0},{points[^1].Z:0.0}");
        blocked = false;
        walk = (Now, UpToAnything([Standing, .. points]), 0.1f);
        if (!blocked && Scenario.District?.Gate is { } gate && Vector3.Distance(gate.At, points[^1]) < 1f)
        {
            floor = gate.Floor;
        }

        return true;
    }

    /// <inheritdoc/>
    public Vector3? PlotGate => Scenario?.District is { Gate: { } gate } district && Vector3.Distance(Where(), district.Start.At) < 20f ? gate.At : null;

    /// <inheritdoc/>
    public ISolids? Solids => Scenario?.District is { } district && (district.Sees || PlotGate is null) ? new SimulatedSolids(this) : null;

    /// <inheritdoc/>
    public bool LooksAhead => Scenario?.District is { } district && CurrentTerritory == district.Territory;

    /// <inheritdoc/>
    public bool KnowsYards => false;

    /// <inheritdoc/>
    public bool MoveToFrontGate()
    {
        Update();
        if (Scenario?.District is not { Gate: { } gate } district || PlotGate is null)
        {
            return false;
        }

        var moves = district.MoveToGate && !Mounted;
        Act("front gate", moves ? "moved" : "refused");
        if (!moves)
        {
            return false;
        }

        walk = null;
        (Standing, floor) = (gate.At, gate.Floor);
        return true;
    }

    /// <inheritdoc/>
    public bool Mounted { get; private set; }

    /// <inheritdoc/>
    public bool MountUp()
    {
        Act("mount", string.Empty);
        Mounted = true;
        return true;
    }

    /// <inheritdoc/>
    public bool Dismount()
    {
        Act("dismount", string.Empty);
        Mounted = false;
        return true;
    }

    /// <inheritdoc/>
    public Task<List<Vector3>>? FindPath(Vector3 from, Vector3 to)
    {
        Update();
        Act("find path", $"to {to.X:0.0},{to.Y:0.0},{to.Z:0.0}");
        return Task.FromResult<List<Vector3>>(Scenario?.NoWayToWalk == true ? [] : SameFloor(to) ? [from, to, to] : [from, NearestReachable(from, to), to]);
    }

    /// <inheritdoc/>
    public void StopWalking()
    {
        Update();
        if (walk is not null)
        {
            Standing = Where();
            walk = null;
            Act("stop walking", string.Empty);
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<WorldObject> TargetableObjects()
    {
        Update();
        if (Scenario is null || BetweenAreasNow)
        {
            return [];
        }

        if (Scenario.District is { } district && CurrentTerritory == district.Territory)
        {
            // Like the game, only what is near enough to see.
            var me = Where();
            List<WorldObject> all =
            [
                .. district.Shards.Select((s, i) => new WorldObject(ShardHandleBase + i, s.At, s.Row, ObjectKind.Aetheryte, "Aethernet shard")),
                .. Scenario.Merchants.SelectMany((m, i) => m.AllSpots.Select(p => new WorldObject(MerchantHandleBase + i, p, m.NpcId, ObjectKind.EventNpc, m.Name))),
                .. district.Board is { } own ? [new WorldObject(BoardHandle, own.At, 0, ObjectKind.EventObj, "Market Board")] : Array.Empty<WorldObject>(),
            ];
            return [.. all.Where(o => Vector3.Distance(o.Position, me) <= 100f)];
        }

        if (Scenario.City is { } city && CurrentTerritory == city.Territory)
        {
            // The merchants too, in a city that is all one zone.
            return
            [
                new WorldObject(AetheryteHandle, Vector3.Zero, city.Aetheryte, ObjectKind.Aetheryte, "Aetheryte"),
                .. (city.MerchantTerritory == city.Territory ? Scenario.Merchants : []).Select((m, i) => new WorldObject(MerchantHandleBase + i, MerchantPosition(m), m.NpcId, ObjectKind.EventNpc, m.Name)),
            ];
        }

        if (Scenario.City is { } town && CurrentTerritory == town.MerchantTerritory)
        {
            return [.. Scenario.Merchants.Select((m, i) => new WorldObject(MerchantHandleBase + i, MerchantPosition(m), m.NpcId, ObjectKind.EventNpc, m.Name))];
        }

        if (CurrentTerritory != Limsa)
        {
            return [];
        }

        return
        [
            new WorldObject(AetheryteHandle, AetherytePosition, LimsaAetheryte, ObjectKind.Aetheryte, "Aetheryte"),
            new WorldObject(BoardHandle, BoardPosition, 0, ObjectKind.EventObj, "Market Board"),
            .. (Scenario.District is null && Scenario.City is null ? Scenario.Merchants : []).Select((m, i) => new WorldObject(MerchantHandleBase + i, MerchantPosition(m), m.NpcId, ObjectKind.EventNpc, m.Name)),
        ];
    }

    /// <inheritdoc/>
    public string Interact(nint handle, bool checkLineOfSight, bool setTarget)
    {
        Update();
        if (MerchantFor(handle) is { } merchant)
        {
            var close = merchant.AllSpots.Any(p => Vector3.Distance(Where(), p) <= 4f);
            Act("interact", $"{merchant.Name}{(close ? string.Empty : " (too far)")}");
            if (!close || CurrentTerritory != MerchantTerritory || talking is not null || (merchant.OutOfSight && checkLineOfSight))
            {
                return "0";
            }

            // A merchant the game lets you talk to but whose shop never opens (DalamudQA real run, 2026-12-18:
            // Syneyhil in Limsa Lower Decks): the interaction goes through and nothing appears.
            if (merchant.Unresponsive)
            {
                return "1";
            }

            talking = merchant;
            menuAt = merchant.Greets ? -1 : 0;
            ShowTalk();
            return "1";
        }

        Vector3? board = CurrentTerritory == Limsa ? BoardPosition
            : Scenario?.District is { Board: { } own } ward && CurrentTerritory == ward.Territory ? own.At : null;
        var near = board is { } at && Vector3.Distance(Where(), at) <= 4f;
        Act("interact", $"{(handle == BoardHandle ? "market board" : handle.ToString("X"))}{(near ? string.Empty : " (too far)")}");
        if (handle == BoardHandle && near)
        {
            open.Add("ItemSearch");
            return "1";
        }

        return "0";
    }

    /// <inheritdoc/>
    public void OpenMap(uint territory, uint map, int rawX, int rawY) => Act("map", $"{territory}");

    /// <inheritdoc/>
    public bool IsOpen(string addon) => open.Contains(addon);

    /// <inheritdoc/>
    public void Close(string addon)
    {
        if (open.Remove(addon))
        {
            Act("close", addon);
            // Closing any of a conversation's windows ends it, as Escape does in game.
            if (addon is "Shop" or "ShopExchangeCurrency" or "InclusionShop" or "SelectString" or "SelectIconString" or "Talk")
            {
                talking = null;
            }
        }
    }

    /// <inheritdoc/>
    public List<string>? MenuEntries(string addon) =>
        open.Contains(addon) && CurrentMenu() is { } menu && menu.Addon == addon ? [.. menu.Entries] : null;

    /// <inheritdoc/>
    public void FireCallbackInt(string addon, int value)
    {
        if (addon == "SelectYesno" && open.Remove("SelectYesno") && equipAsked is { } asked)
        {
            equipAsked = null;
            if (value != 0 || !equipTicked)
            {
                Act("prompt", value != 0 ? "No" : "Yes refused: Proceed isn't ticked");
                return;
            }

            Act("prompt", "Proceed");
            equipAccepted = true;
            Exchange(asked.Merchant, asked.Index, asked.Amount);
            return;
        }

        if (CurrentMenu() is not { } menu || menu.Addon != addon || !open.Contains(addon))
        {
            Act("callback", $"{addon} {value} (nothing open)");
            return;
        }

        open.Remove(addon);
        var line = value >= 0 && value < menu.Entries.Count ? menu.Entries[value] : "?";
        Act("menu", $"{talking!.Name}: {line}");
        if (!line.Equals(menu.Opens, StringComparison.Ordinal))
        {
            talking = null;
            return;
        }

        menuAt++;
        ShowTalk();
    }

    /// <inheritdoc/>
    public IReadOnlyList<string?>? TextValues(string addon) =>
        addon == "SelectYesno" && open.Contains("SelectYesno") && equipAsked is not null ? [CannotEquip]
        : addon == "Shop" && open.Contains("Shop") && talking is { } m ? [.. m.Items.Select(ShopName)] : null;

    /// <inheritdoc/>
    public bool TickYesnoCheckbox()
    {
        if (!open.Contains("SelectYesno") || equipAsked is null)
        {
            return false;
        }

        Act("prompt", "tick Proceed");
        equipTicked = true;
        return true;
    }

    /// <inheritdoc/>
    public int ShopLineById(uint itemId) =>
        open.Contains("Shop") && talking is { } m ? m.Items.FindIndex(i => i.ItemId == itemId) : -1;

    /// <inheritdoc/>
    public void BuyFromShop(int line, int amount, int argCount)
    {
        Update();
        if (Scenario is null || talking is not { } merchant || !open.Contains("Shop") || line < 0 || line >= merchant.Items.Count || amount <= 0 || StillWaiting)
        {
            Act("shop buy", $"refused: line {line} x{amount}");
            return;
        }

        var item = merchant.Items[line];
        var outcome = purchaseIndex < Scenario.Purchases.Count ? Scenario.Purchases[purchaseIndex] : PurchaseOutcome.Taken;
        purchaseIndex++;
        var paid = item.Price * (uint)amount;
        Act("shop buy", $"{amount}x {item.ItemId} at {item.Price} from {merchant.Name}: {outcome}");
        switch (outcome)
        {
            case PurchaseOutcome.Refused or PurchaseOutcome.Gone:
                return;
            case PurchaseOutcome.Uncertain:
                GilLeft -= Math.Min(GilLeft, paid);
                return;
            case PurchaseOutcome.Slow:
                slow.Add((Now + SlowMs, item.ItemId, amount, paid));
                return;
            default:
                if (paid > GilLeft || amount > (StackSize(item.ItemId) ?? 999) || FreeSlots == 0 && !items.ContainsKey(item.ItemId))
                {
                    Act("shop buy", "refused by the game: not enough gil or bag space");
                    return;
                }

                Receive(item.ItemId, amount, paid);
                return;
        }
    }

    /// <inheritdoc/>
    public void CallRetainer(int sortedIndex) => Act("retainer", "not simulated");

    /// <summary>Gets how much of a currency the character holds now.</summary>
    /// <param name="currencyItemId">The currency item.</param>
    /// <returns>The amount.</returns>
    public long CurrencyCount(uint currencyItemId)
    {
        Update();
        return currencies.GetValueOrDefault(currencyItemId);
    }

    /// <inheritdoc/>
    public ExchangeLineInfo? ExchangeLine(uint itemId)
    {
        if (talking is not { Currency: not 0 } m || !open.Contains(m.Window) || !OnPage(m))
        {
            return null;
        }

        var at = m.Items.FindIndex(i => i.ItemId == itemId);
        return at < 0 ? null : new ExchangeLineInfo(at, m.WindowPrices.TryGetValue(itemId, out var shown) ? shown : m.Items[at].Price);
    }

    /// <inheritdoc/>
    public void BuyFromExchange(int index, int amount)
    {
        Update();
        if (talking is not { Currency: not 0 } merchant || !open.Contains(merchant.Window) || !OnPage(merchant) || index < 0 || index >= merchant.Items.Count || amount <= 0 || StillWaiting)
        {
            Act("exchange", $"refused: line {index} x{amount}");
            return;
        }

        if (merchant.AmountDialog)
        {
            exchangeAsked = (index, amount);
            var dialog = merchant.Inclusion is null ? "ShopExchangeCurrencyDialog" : "ShopExchangeItemDialog";
            open.Add(dialog);
            Act("open", $"{merchant.Name}: {dialog}");
            return;
        }

        Exchange(merchant, index, amount);
    }

    /// <inheritdoc/>
    public bool ConfirmExchangeDialog()
    {
        if (!(open.Remove("ShopExchangeCurrencyDialog") | open.Remove("ShopExchangeItemDialog")) || exchangeAsked is not { } asked || talking is not { } merchant)
        {
            return false;
        }

        exchangeAsked = null;
        Act("exchange dialog", "Exchange");
        Exchange(merchant, asked.Index, asked.Amount);
        return true;
    }

    /// <inheritdoc/>
    public void ShowExchangePage(int list, int position)
    {
        if (talking is not { Inclusion.Length: 2 } || !open.Contains("InclusionShop"))
        {
            Act("exchange page", $"refused: {list} {position}");
            return;
        }

        Act("exchange page", $"{(list == 12 ? "category" : "subcategory")} {position}");
        if (list == 12)
        {
            pageCategory = position;
            pageSubcategory = -1;
        }
        else if (list == 13)
        {
            pageSubcategory = position;
        }
    }

    /// <inheritdoc/>
    public bool AdvanceTalk()
    {
        if (!open.Remove("Talk") || talking is null)
        {
            return false;
        }

        Act("talk", talking.Name);
        menuAt = 0;
        ShowTalk();
        return true;
    }

    /// <inheritdoc/>
    public IReadOnlyList<RetainerInfo?> Retainers() => [];

    /// <inheritdoc/>
    public IReadOnlyList<AetheryteRow> Aetherytes() =>
    [
        new AetheryteRow(LimsaAetheryte, Limsa, true, 0),
        .. Scenario?.City is { } city
            ? city.Shards.Select(s => new AetheryteRow(s.Row, city.MerchantTerritory, false, 3) { Position = new Vector2(s.X, s.Z) })
                .Prepend(new AetheryteRow(city.Aetheryte, city.Territory, true, 3))
            : [],
    ];

    /// <inheritdoc/>
    public IReadOnlySet<uint> ShardObjectIds() => new HashSet<uint>();

    /// <inheritdoc/>
    public int? StackSize(uint itemId) => Scenario?.StackSizes.TryGetValue(itemId, out var size) == true && size > 0 ? size : 999;

    // One exchange: the currency goes and the pieces arrive, as the scenario's purchase outcomes say.
    private void Exchange(SimulatedMerchant merchant, int index, int amount)
    {
        if (merchant.EquipWarning && !equipAccepted)
        {
            equipAsked = (merchant, index, amount);
            equipTicked = false;
            open.Add("SelectYesno");
            Act("open", $"SelectYesno: {CannotEquip}");
            return;
        }

        equipAccepted = false;
        var item = merchant.Items[index];
        var outcome = purchaseIndex < Scenario!.Purchases.Count ? Scenario.Purchases[purchaseIndex] : PurchaseOutcome.Taken;
        purchaseIndex++;
        var cost = (long)item.Price * amount;
        Act("exchange", $"{amount}x {item.ItemId} for {cost} of {merchant.Currency} from {merchant.Name}: {outcome}");
        var held = currencies.GetValueOrDefault(merchant.Currency);
        switch (outcome)
        {
            case PurchaseOutcome.Refused or PurchaseOutcome.Gone:
                return;
            case PurchaseOutcome.Uncertain:
                currencies[merchant.Currency] = Math.Max(0, held - cost);
                return;
            default:
                if (cost > held || FreeSlots == 0 && !items.ContainsKey(item.ItemId))
                {
                    Act("exchange", "refused by the game: not enough currency or bag space");
                    return;
                }

                currencies[merchant.Currency] = held - cost;
                Receive(item.ItemId, amount, 0);
                return;
        }
    }

    // An InclusionShop shows the exchange's lines only on its own page; a window of its own always shows them.
    private bool OnPage(SimulatedMerchant merchant) =>
        merchant.Inclusion is not { Length: 2 } page
        || (pageCategory == page[0] && pageSubcategory == page[1] + merchant.SubcategoryBase);

    private static Vector3 MerchantPosition(SimulatedMerchant merchant) => new(merchant.X, merchant.Y, merchant.Z);

    private static string ShopName(SimulatedShopItem item) => item.Name is { Length: > 0 } name ? name : $"Item {item.ItemId}";

    private SimulatedMerchant? MerchantFor(nint handle)
    {
        var index = (int)(handle - MerchantHandleBase);
        return Scenario is not null && handle >= MerchantHandleBase && index < Scenario.Merchants.Count ? Scenario.Merchants[index] : null;
    }

    private SimulatedMenu? CurrentMenu() => talking is { } m && menuAt >= 0 && menuAt < m.Menus.Count ? m.Menus[menuAt] : null;

    // Opens what the talk shows now: the greeting, the next menu, or the shop.
    private void ShowTalk()
    {
        if (talking is not { } merchant)
        {
            return;
        }

        var window = menuAt < 0 ? "Talk" : CurrentMenu()?.Addon ?? merchant.Window;
        if (window == "InclusionShop")
        {
            pageCategory = -1;
            pageSubcategory = -1;
        }

        open.Add(window);
        Act("open", $"{merchant.Name}: {window}");
    }

    private static uint Tax(SimulatedListing listing) => (uint)Math.Round(listing.UnitPrice * listing.Quantity * 0.05, MidpointRounding.AwayFromZero);

    private string DataCentreOf(string world) =>
        Scenario?.Worlds.GetValueOrDefault(world)?.DataCentre is { Length: > 0 } dc ? dc : Scenario?.DataCentre ?? string.Empty;

    private List<SimulatedListing>? BoardHere() => CurrentTerritory == Limsa || (Scenario?.District is { Board: not null } ward && CurrentTerritory == ward.Territory) ? boards.GetValueOrDefault(World) : null;

    private void Take(SimulatedListing listing)
    {
        if (boards.GetValueOrDefault(World) is { } board)
        {
            board.Remove(listing);
        }

        var at = shownSource.IndexOf(listing);
        if (at >= 0)
        {
            shownSource.RemoveAt(at);
            shown.RemoveAt(at);
        }
    }

    private void Receive(uint itemId, int quantity, uint paid)
    {
        if (!items.ContainsKey(itemId) && FreeSlots > 0)
        {
            FreeSlots--;
        }

        items[itemId] = items.GetValueOrDefault(itemId) + quantity;
        GilLeft -= Math.Min(GilLeft, paid);
        Bought?.Invoke(itemId, quantity, paid);
    }

    // With no way to a place, a path ends right below or above it, or where it starts when the height is the same (a yard).
    private static Vector3 NearestReachable(Vector3 from, Vector3 to) =>
        MathF.Abs(from.Y - to.Y) > MerchantApproach.MaxHeightGap ? new Vector3(to.X, from.Y, to.Z) : from;

    // Only a housing district has floors: the one a place is on is the nearest shard's or merchant's.
    private bool SameFloor(Vector3 place) =>
        Scenario?.District is not { } district || CurrentTerritory != district.Territory
        || district.Shards.Concat<SimulatedPlace>(Scenario.Merchants.SelectMany(m => m.Places)).Concat(district.Board is { } board ? [board] : []).MinBy(p => Vector3.Distance(p.At, place))?.Floor is { } on && (on == floor || on.Length == 0);

    private Vector3 Where()
    {
        if (walk is not { } w)
        {
            return Standing;
        }

        var left = (Now - w.Start) / 1000f * WalkSpeed;
        foreach (var (from, to) in w.Way.Zip(w.Way.Skip(1)))
        {
            var distance = Vector3.Distance(from, to);
            if (left < distance)
            {
                return Vector3.Lerp(from, to, left / distance);
            }

            left -= distance;
        }

        return w.Way[^1];
    }

    /// <summary>What stands in the way in the merchants' zone, on level ground, as the character sees it.</summary>
    private sealed class SimulatedSolids(SimulatedShopping game) : ISolids
    {
        // The character's half width: a simulated walk ends where its middle touches something.
        private const float Body = 0.5f;

        public Vector3? Ground(Vector3 above, float down) => above with { Y = game.Standing.Y };

        public bool Touches(Vector3 from, Vector3 to, float radius) =>
            game.Scenario is { } scenario && game.CurrentTerritory == game.MerchantTerritory
            && (scenario.InTheWay.Exists(t => t.Reaches(from, to, radius - Body))
                || (scenario.District is { GateBlocked: true, Gate: { } gate } && Vector3.Distance(gate.At, to) < 2 && Vector3.Distance(gate.At, from) >= 2));
    }

    // The part of a way that can be walked: up to the first thing standing in it, where the character then pushes on.
    private List<Vector3> UpToAnything(List<Vector3> way)
    {
        if (Scenario is not { InTheWay: { Count: > 0 } things } || CurrentTerritory != MerchantTerritory)
        {
            return way;
        }

        for (var i = 1; i < way.Count; i++)
        {
            var part = things.Min(t => t.PartUpTo(way[i - 1], way[i]));
            if (part < 1)
            {
                blocked = true;
                return [.. way.Take(i), Vector3.Lerp(way[i - 1], way[i], part)];
            }
        }

        return way;
    }

    // Lands whatever is due by now. Called before every read, so the model moves with the clock alone.
    private void Update()
    {
        var now = Now;
        if (teleport is { } t && now >= t.Until)
        {
            teleport = null;
            GilLeft -= Math.Min(GilLeft, t.Fee);
            CurrentTerritory = t.Territory;
            Standing = t.Territory == Limsa ? ArrivalPosition : new Vector3(12f, 0f, 9f);
            open.Clear();
            talking = null;
            Act("arrived", (t.Territory == Limsa ? "Limsa Lominsa Lower Decks" : "City") + (t.Fee == 0 ? string.Empty : $" for {t.Fee} gil"));
        }

        if (cityHop is { } ch && now >= ch.Until)
        {
            cityHop = null;
            if (ch.Shard is { } shard)
            {
                CurrentTerritory = Scenario!.City!.MerchantTerritory;
                Standing = shard.At + new Vector3(2f, 0f, 0f);
                walk = null;
            }

            Act(ch.Shard is null ? "aethernet timed out" : "arrived", ch.Shard?.Name ?? string.Empty);
        }

        if (worldChange is { } c && now >= c.Until)
        {
            worldChange = null;
            if (c.Arrives)
            {
                World = c.World;
                CurrentTerritory = Limsa;
                Standing = ArrivalPosition;
                open.Clear();
                Act("arrived", c.World);
            }
            else
            {
                Act("trip went nowhere", c.World);
            }
        }

        if (hop is { } h && now >= h.Until)
        {
            hop = null;
            Standing = h.Shard.At + new Vector3(2f, 0f, 0f);
            floor = h.Shard.Floor;
            Act("arrived", h.Shard.Name);
        }

        if ((!blocked || Scenario is { EndsWhenStuck: true }) && walk is { } w && Vector3.Distance(Where(), w.Way[^1]) <= (blocked ? 0.1f : Math.Max(0.1f, w.Range * 0.5f)))
        {
            Standing = Where();
            walk = null;
        }

        foreach (var s in slow.Where(s => now >= s.At).ToList())
        {
            slow.Remove(s);
            Receive(s.ItemId, s.Quantity, s.Paid);
            Act("slow purchase landed", $"{s.Quantity}x {s.ItemId}");
        }
    }

    private void Say(string text, bool error)
    {
        Chat.Add(text);
        printer(text, error);
    }

    private void Act(string what, string detail)
    {
        if (actions.Count >= MaxActions)
        {
            actions.RemoveAt(0);
        }

        actions.Add(new SimulatedAction(Now - loadedAt, what, detail));
    }
}

/// <summary>Something the run asked the simulated game to do.</summary>
/// <param name="AtMs">Milliseconds after the scenario loaded.</param>
/// <param name="What">The kind of action.</param>
/// <param name="Detail">What it was about.</param>
internal sealed record SimulatedAction(long AtMs, string What, string Detail);
#endif
