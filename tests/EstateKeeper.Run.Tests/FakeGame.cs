using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using EstateKeeper.Core.Housing;
using EstateKeeper.Shopping;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper.Run.Tests;

/// <summary>A small scripted game for the shopping run: a character by a market board, with listings the test sets.</summary>
internal sealed class FakeGame : IShoppingGame
{
    public const nint BoardHandle = 0x100;

    private readonly HashSet<string> open = [];
    private List<MarketListing> listings = [];

    public event Action<string>? ChatLine;

    public long Now { get; set; } = 10_000_000;

    public List<string> Chat { get; } = [];

    public List<string> Actions { get; } = [];

    public Dictionary<uint, List<MarketListing>> Market { get; } = [];

    public Dictionary<uint, int> Items { get; } = [];

    /// <summary>Gets or sets what a market purchase does: true takes the listing, false refuses to send it, null sends but nothing happens.</summary>
    public bool? PurchaseOutcome { get; set; } = true;

    public bool IsLoggedIn { get; set; } = true;

    public bool PlayerLoaded => true;

    public ulong ContentId { get; set; } = 1;

    public uint Territory { get; set; } = 129;

    public Vector3? Position { get; set; } = Vector3.Zero;

    public string CurrentWorld { get; set; } = "Adamantoise";

    public string HomeWorld { get; set; } = "Adamantoise";

    public bool InCombat { get; set; }

    public bool InDuty { get; set; }

    public bool BetweenAreasOrCasting { get; set; }

    public bool AtSummoningBell { get; set; }

    public uint Gil { get; set; } = 1_000_000;

    public uint FreeBagSlots { get; set; } = 100;

    public bool CanChangeWorld { get; set; }

    public bool TravelBusy { get; set; }

    public bool CanWalk { get; set; }

    public bool NavReady { get; set; }

    public float? NavBuildProgress => null;

    public bool NavMoving { get; set; }

    public bool NavSearching => false;

    public bool NavHeld { get; set; }

    public bool RetainersReady => false;

    public void Say(string text) => ChatLine?.Invoke(text);

    public void Print(string text, string tag) => Chat.Add(text);

    public void PrintError(string text, string tag) => Chat.Add(text);

    public int ItemCount(uint itemId) => Items.GetValueOrDefault(itemId);

    public IReadOnlyList<BagSlot?>? Container(InventoryType type) => null;

    public BagSlot? Slot(InventoryType type, int slot) => null;

    public int MoveItem(InventoryType from, int fromSlot, InventoryType to, int toSlot) => Act($"move {from}");

    public void RequestListings(uint itemId)
    {
        Act($"request {itemId}");
        listings = Market.TryGetValue(itemId, out var l) ? [.. l] : [];
    }

    public IReadOnlyList<MarketListing> Listings() => listings;

    public bool BuyListing(int index)
    {
        var listing = listings[index];
        Act($"buy {listing.Quantity}x {listing.ItemId} at {listing.UnitPrice}");
        if (PurchaseOutcome is not { } sent)
        {
            return true;
        }

        if (!sent)
        {
            return false;
        }

        Gil -= (listing.UnitPrice * listing.Quantity) + listing.TotalTax;
        Items[listing.ItemId] = ItemCount(listing.ItemId) + (int)listing.Quantity;
        Market[listing.ItemId].Remove(listing);
        return true;
    }

    public void AbortTravel() => Act("abort travel");

    public bool GoToWard(string world, ResidentialDistrict district, int ward) => Act("ward") == 0;

    /// <summary>Gets or sets whether Lifestream and the game take on a trip.</summary>
    public bool TripsStart { get; set; } = true;

    public bool ChangeWorldViaLimsa(string world) => Act($"world {world}") == 0 && TripsStart;

    public (bool? SameDc, bool? CrossDc) CanVisitParts(string world) => (CanChangeWorld, CanChangeWorld);

    public bool HousingShard(uint housingAethernetRow) => Act("shard") == 0;

    public bool AethernetTeleport(uint aetheryteRow) => Act("aethernet") == 0;

    public bool Teleport(uint aetheryte) => Act($"teleport {aetheryte}") == 0 && TripsStart;

    /// <summary>Gets the teleport fees; an aetheryte that isn't here has no known fee.</summary>
    public Dictionary<uint, uint> Fees { get; } = [];

    public uint? TeleportCost(uint aetheryte) => Fees.TryGetValue(aetheryte, out var fee) ? fee : null;

    /// <summary>Gets or sets whether the character sets off when asked to walk, until it's stopped.</summary>
    public bool SetsOff { get; set; }

    public bool WalkTo(Vector3 target, float range)
    {
        NavMoving = SetsOff;
        return Act("walk") == 0;
    }

    /// <summary>Gets or sets where a path really ends when vnavmesh is asked for one; the goal itself by default.</summary>
    public Func<Vector3, Vector3> PathEnds { get; set; } = goal => goal;

    /// <summary>Gets or sets whether vnavmesh doesn't answer when it's asked for a path.</summary>
    public bool NoAnswer { get; set; }

    public Task<List<Vector3>>? FindPath(Vector3 from, Vector3 to) => NoAnswer ? null : Task.FromResult<List<Vector3>>([from, PathEnds(to), to]);

    public bool WalkAlong(List<Vector3> points)
    {
        NavMoving = SetsOff && LooksAhead;
        return LooksAhead && Act("walk along") == 0;
    }

    public Vector3? PlotGate => null;

    public Core.Travel.ISolids? Solids { get; set; }

    public bool LooksAhead { get; set; }

    public bool KnowsYards => false;

    public bool MoveToFrontGate() => false;

    public string HowToWalk => "Install vnavmesh or MappingTheRealm";

    public bool Mounted => false;

    public bool MountUp() => false;

    public bool Dismount() => false;

    public void StopWalking() => NavMoving = false;

    public List<WorldObject> MoreObjects { get; } = [];

    public IReadOnlyList<WorldObject> TargetableObjects() =>
        [new WorldObject(BoardHandle, new Vector3(1, 0, 0), 0, ObjectKind.EventObj, "Market Board"), .. MoreObjects];

    public string Interact(nint handle, bool checkLineOfSight, bool setTarget)
    {
        Act($"interact {handle}");
        if (handle == BoardHandle)
        {
            open.Add("ItemSearch");
        }

        return "1";
    }

    public void OpenMap(uint territory, uint map, int rawX, int rawY) => Act("map");

    public bool IsOpen(string addon) => open.Contains(addon);

    public void Close(string addon) => open.Remove(addon);

    public List<string>? MenuEntries(string addon) => null;

    public void FireCallbackInt(string addon, int value) => Act($"callback {addon} {value}");

    public IReadOnlyList<string?>? TextValues(string addon) => null;

    public int ShopLineById(uint itemId) => -1;

    public void BuyFromShop(int line, int amount, int argCount) => Act("shop buy");

    public void CallRetainer(int sortedIndex) => Act("retainer");

    public bool AdvanceTalk() => false;

    public long CurrencyCount(uint currencyItemId) => 0;

    public ExchangeLineInfo? ExchangeLine(uint itemId) => null;

    public void BuyFromExchange(int index, int amount)
    {
    }

    public bool ConfirmExchangeDialog() => false;

    public void ShowExchangePage(int list, int position)
    {
    }

    public bool TickYesnoCheckbox() => false;

    public IReadOnlyList<RetainerInfo?> Retainers() => [];

    public List<AetheryteRow> AetheryteRows { get; } = [new AetheryteRow(8, 129, true, 0)];

    public IReadOnlyList<AetheryteRow> Aetherytes() => AetheryteRows;

    public IReadOnlySet<uint> ShardObjectIds() => new HashSet<uint>();

    public int? StackSize(uint itemId) => 999;

    private int Act(string what)
    {
        Actions.Add(what);
        return 0;
    }
}
