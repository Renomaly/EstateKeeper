using EstateKeeper.Core.Housing;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper.Shopping;

/// <summary>
/// Everything the shopping run reads from or does in the game, in one place (DalamudQA Phase 3c, Renomaly chose
/// "Full seam, two PRs" on 2026-12-18). The run's step machine only talks to the game through this, so a test or the
/// QA build can run the real steps against a stand-in. <see cref="GameShopping"/> is the game itself.
/// </summary>
internal interface IShoppingGame
{
    /// <summary>Gets the clock the run times its steps by, in milliseconds (the game's is Environment.TickCount64).</summary>
    long Now { get; }

    /// <summary>Raised with the plain text of each chat line, for messages the run watches for.</summary>
    event Action<string>? ChatLine;

    /// <summary>Prints a line in the player's own chat log (never sent to anyone).</summary>
    void Print(string text, string tag);

    /// <summary>Prints an error line in the player's own chat log (never sent to anyone).</summary>
    void PrintError(string text, string tag);

    /// <summary>Gets a value indicating whether a character is logged in.</summary>
    bool IsLoggedIn { get; }

    /// <summary>Gets a value indicating whether the player's own state (content id) has loaded.</summary>
    bool PlayerLoaded { get; }

    /// <summary>Gets the logged-in character's content id.</summary>
    ulong ContentId { get; }

    /// <summary>Gets the territory (zone) the character is in.</summary>
    uint Territory { get; }

    /// <summary>Gets where the character stands, or null when there's no character in the world.</summary>
    System.Numerics.Vector3? Position { get; }

    /// <summary>Gets the name of the world the character is on, or empty.</summary>
    string CurrentWorld { get; }

    /// <summary>Gets the name of the character's home world, or empty.</summary>
    string HomeWorld { get; }

    /// <summary>Gets a value indicating whether the character is in combat.</summary>
    bool InCombat { get; }

    /// <summary>Gets a value indicating whether the character is in a duty.</summary>
    bool InDuty { get; }

    /// <summary>Gets a value indicating whether a zone is loading or a cast (a teleport) is under way.</summary>
    bool BetweenAreasOrCasting { get; }

    /// <summary>Gets a value indicating whether the character is using a summoning bell.</summary>
    bool AtSummoningBell { get; }

    /// <summary>Gets the character's gil.</summary>
    uint Gil { get; }

    /// <summary>Gets how many of the four bag pages' slots are empty.</summary>
    uint FreeBagSlots { get; }

    /// <summary>Gets how many of an item the character carries, normal and high quality together (the game's own counts).</summary>
    int ItemCount(uint itemId);

    /// <summary>Gets a container's slots (null entries where the game has none), or null when it isn't loaded.</summary>
    IReadOnlyList<BagSlot?>? Container(InventoryType type);

    /// <summary>Gets one slot of a container, or null.</summary>
    BagSlot? Slot(InventoryType type, int slot);

    /// <summary>Moves a slot's stack to another slot (bags and an open retainer only), returning the game's result.</summary>
    int MoveItem(InventoryType from, int fromSlot, InventoryType to, int toSlot);

    /// <summary>Clears the market board's listings and asks the game for an item's (the market board must be open).</summary>
    void RequestListings(uint itemId);

    /// <summary>Gets the market board's current listings, at most 100.</summary>
    IReadOnlyList<MarketListing> Listings();

    /// <summary>Sends the purchase of one listing from <see cref="Listings"/>; false when the game refused to send it.</summary>
    bool BuyListing(int index);

    /// <summary>Gets a value indicating whether Lifestream, which changes world and takes the aethernet, is loaded.</summary>
    bool CanChangeWorld { get; }

    /// <summary>Gets a value indicating whether Lifestream is moving the character.</summary>
    bool TravelBusy { get; }

    /// <summary>Stops a Lifestream trip.</summary>
    void AbortTravel();

    /// <summary>Asks Lifestream to go to a housing district's ward.</summary>
    bool GoToWard(string world, ResidentialDistrict district, int ward);

    /// <summary>Asks Lifestream to change world, landing by Limsa Lominsa's market board.</summary>
    bool ChangeWorldViaLimsa(string world);

    /// <summary>Asks Lifestream whether a world can be visited on this and on another data centre.</summary>
    (bool? SameDc, bool? CrossDc) CanVisitParts(string world);

    /// <summary>Asks Lifestream to hop to a housing district's aethernet shard.</summary>
    bool HousingShard(uint housingAethernetRow);

    /// <summary>Asks Lifestream to take the aethernet to a shard.</summary>
    bool AethernetTeleport(uint aetheryteRow);

    /// <summary>Starts the game's teleport to an aetheryte (it costs gil).</summary>
    bool Teleport(uint aetheryte);

    /// <summary>Gets the teleport fee to an aetheryte from the game's teleport list, or null when it isn't listed.</summary>
    uint? TeleportCost(uint aetheryte);

    /// <summary>Gets a value indicating whether vnavmesh, which walks, is loaded.</summary>
    bool CanWalk { get; }

    /// <summary>Gets what the player does to have EstateKeeper walk, for the start of a sentence.</summary>
    string HowToWalk { get; }

    /// <summary>Gets a value indicating whether vnavmesh has this zone's mesh.</summary>
    bool NavReady { get; }

    /// <summary>Gets how far vnavmesh is with building this zone's mesh, or null.</summary>
    float? NavBuildProgress { get; }

    /// <summary>Gets a value indicating whether vnavmesh is walking.</summary>
    bool NavMoving { get; }

    /// <summary>Gets a value indicating whether it is still working out a path, so the character stands still.</summary>
    bool NavSearching { get; }

    /// <summary>
    /// Gets a value indicating whether vnavmesh said that the character is stuck: it was kept from taking the same path again,
    /// so the walk isn't over but goes nowhere.
    /// </summary>
    bool NavHeld { get; }

    /// <summary>Asks vnavmesh to walk to within a range of a point; false when it can't start a path.</summary>
    bool WalkTo(System.Numerics.Vector3 target, float range);

    /// <summary>Asks vnavmesh to go from point to point in straight lines. Returns false when it can't.</summary>
    bool WalkAlong(List<System.Numerics.Vector3> points);

    /// <summary>
    /// Gets the spot on the road in front of the plot the player stands on, or null when they aren't on a plot or it
    /// isn't known.
    /// </summary>
    System.Numerics.Vector3? PlotGate { get; }

    /// <summary>
    /// Has the game put the character at the gate of the plot they stand on, as Move to Front Gate in its Housing menu does.
    /// False when the game refuses, such as on a mount.
    /// </summary>
    bool MoveToFrontGate();

    /// <summary>Gets what is solid around the character, or null when that can't be seen, such as outside a housing district.</summary>
    Core.Travel.ISolids? Solids { get; }

    /// <summary>
    /// Gets a value indicating whether walks here look ahead at <see cref="Solids"/>: in a housing district, where players place
    /// things vnavmesh doesn't know. MappingTheRealm knows them.
    /// </summary>
    bool LooksAhead { get; }

    /// <summary>Gets a value indicating whether the plugin that walks knows its way in yards. vnavmesh doesn't.</summary>
    bool KnowsYards { get; }

    /// <summary>Gets a value indicating whether the player is on a mount.</summary>
    bool Mounted { get; }

    /// <summary>Calls a mount. Returns false when it can't be used here and now.</summary>
    bool MountUp();

    /// <summary>Gets off the mount.</summary>
    bool Dismount();

    /// <summary>
    /// Asks vnavmesh for the path between two points in this zone without walking it, or null when it can't be asked.
    /// A path that can't get there ends as near as it can, with the goal added as its last point.
    /// </summary>
    System.Threading.Tasks.Task<List<System.Numerics.Vector3>>? FindPath(System.Numerics.Vector3 from, System.Numerics.Vector3 to);

    /// <summary>Stops vnavmesh walking.</summary>
    void StopWalking();

    /// <summary>Gets the objects around the character that can be targeted, in the game's object table order.</summary>
    IReadOnlyList<WorldObject> TargetableObjects();

    /// <summary>Interacts with an object from <see cref="TargetableObjects"/>, optionally targeting it first; returns the game's result for the log.</summary>
    string Interact(nint handle, bool checkLineOfSight, bool setTarget);

    /// <summary>Opens the game's map with a flag on a spot.</summary>
    void OpenMap(uint territory, uint map, int rawX, int rawY);

    /// <summary>Gets a value indicating whether a game window (addon) is open and visible.</summary>
    bool IsOpen(string addon);

    /// <summary>Closes a game window when it's open.</summary>
    void Close(string addon);

    /// <summary>Gets the lines of an open SelectString or SelectIconString menu as plain text, or null when it isn't open.</summary>
    List<string>? MenuEntries(string addon);

    /// <summary>Sends a window's callback with one number (picking a menu line, answering yes).</summary>
    void FireCallbackInt(string addon, int value);

    /// <summary>Gets a window's values as plain text (null for values that aren't text), or null when it isn't open.</summary>
    IReadOnlyList<string?>? TextValues(string addon);

    /// <summary>Gets the line of an item in the open merchant shop by its id, or -1.</summary>
    int ShopLineById(uint itemId);

    /// <summary>Sends the open merchant shop's buy callback for a line and amount (the game then asks to confirm).</summary>
    void BuyFromShop(int line, int amount, int argCount);

    /// <summary>Calls a retainer from the open retainer list by their place in the sorted list.</summary>
    void CallRetainer(int sortedIndex);

    /// <summary>Clicks through a line of NPC talk. Returns true while a talk window is up.</summary>
    bool AdvanceTalk();

    /// <summary>Gets how much of a currency (Poetics, scrips: an Item row) the character holds.</summary>
    long CurrencyCount(uint currencyItemId);

    /// <summary>
    /// Gets the line of the open exchange window (ShopExchangeCurrency, or the page InclusionShop shows) that hands over
    /// the item: the index the game wants back when exchanging, and what one costs. Null when the window isn't open or
    /// doesn't list it.
    /// </summary>
    ExchangeLineInfo? ExchangeLine(uint itemId);

    /// <summary>Exchanges for <paramref name="amount"/> of the item on the open exchange window's line.</summary>
    void BuyFromExchange(int index, int amount);

    /// <summary>Clicks Exchange on the amount window some exchanges show; false when it isn't open.</summary>
    bool ConfirmExchangeDialog();

    /// <summary>
    /// Picks a list on the open InclusionShop window: <paramref name="list"/> 12 is the category, 13 the subcategory
    /// below it, at <paramref name="position"/>.
    /// </summary>
    void ShowExchangePage(int list, int position);

    /// <summary>
    /// Ticks the checkbox some SelectYesno prompts show before Yes can be pressed ("You cannot currently equip this
    /// item. Proceed with the transaction?"); false when the prompt has none.
    /// </summary>
    bool TickYesnoCheckbox();

    /// <summary>Gets a value indicating whether the game has the character's retainers (after a summoning bell).</summary>
    bool RetainersReady { get; }

    /// <summary>Gets the character's retainers in the game's sorted order (null where the game has none).</summary>
    IReadOnlyList<RetainerInfo?> Retainers();

    /// <summary>Gets the game's aetheryte sheet, in row order.</summary>
    IReadOnlyList<AetheryteRow> Aetherytes();

    /// <summary>Gets the object ids of aethernet shards (event objects, not aetherytes), from the game's data.</summary>
    IReadOnlySet<uint> ShardObjectIds();

    /// <summary>Gets an item's stack size from the game's data, or null when the item isn't known.</summary>
    int? StackSize(uint itemId);
}

/// <summary>A line of an exchange window.</summary>
/// <param name="Index">The index the exchange callback takes.</param>
/// <param name="Cost">What one costs in the window's currency.</param>
internal sealed record ExchangeLineInfo(int Index, long Cost);

/// <summary>A row of the game's aetheryte sheet.</summary>
/// <param name="RowId">The aetheryte.</param>
/// <param name="Territory">The territory it stands in (0 for none).</param>
/// <param name="IsAetheryte">Whether it's a main aetheryte, not a shard.</param>
/// <param name="AethernetGroup">Its aethernet group (0 for none).</param>

internal sealed record AetheryteRow(uint RowId, uint Territory, bool IsAetheryte, uint AethernetGroup)
{
    /// <summary>Gets where an aethernet shard stands on the ground plane (x, z), from its map marker, or null when unknown.</summary>
    public System.Numerics.Vector2? Position { get; init; }
}

/// <summary>One of the character's retainers.</summary>
/// <param name="RetainerId">The retainer's id (0 for an empty place).</param>
/// <param name="Available">Whether the retainer can be called.</param>
/// <param name="ItemCount">How many inventory slots they use.</param>
internal sealed record RetainerInfo(ulong RetainerId, bool Available, int ItemCount);

/// <summary>An object near the character.</summary>
/// <param name="Handle">The game's handle for it (its address); only meaningful to the same <see cref="IShoppingGame"/>.</param>
/// <param name="Position">Where it stands.</param>
/// <param name="BaseId">Its base (data) id.</param>
/// <param name="Kind">What kind of object it is.</param>
/// <param name="Name">Its name.</param>
internal sealed record WorldObject(nint Handle, System.Numerics.Vector3 Position, uint BaseId, Dalamud.Game.ClientState.Objects.Enums.ObjectKind Kind, string Name);

/// <summary>One market board listing as the game holds it.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Quantity">How many.</param>
/// <param name="UnitPrice">Gil each, before tax.</param>
/// <param name="TotalTax">The tax on the whole listing.</param>
/// <param name="IsHqItem">Whether it's high quality.</param>
internal sealed record MarketListing(uint ItemId, uint Quantity, uint UnitPrice, uint TotalTax, bool IsHqItem);

/// <summary>What a bag or retainer slot holds.</summary>
/// <param name="ItemId">The slot's item id (0 when empty).</param>
/// <param name="BaseItemId">The item id without quality.</param>
/// <param name="Quantity">The slot's quantity field.</param>
/// <param name="StackQuantity">The quantity as the game reports it.</param>
/// <param name="Hq">Whether the item is high quality.</param>
internal sealed record BagSlot(uint ItemId, uint BaseItemId, int Quantity, int StackQuantity, bool Hq);
