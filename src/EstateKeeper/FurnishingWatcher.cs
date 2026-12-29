using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using Lumina.Excel.Sheets;
using Vector2 = System.Numerics.Vector2;

namespace EstateKeeper;

/// <summary>
/// Remembers which furnishings the player owns (Renomaly's approved Decorate concept, 2026-12-13): every few seconds it
/// reads whatever the game has loaded of the character's bags, the active retainer, and, inside one of the player's
/// houses or in its yard, what's placed there and in its storeroom. A place is only replaced when the game has it loaded, so a
/// storeroom isn't forgotten because it wasn't opened. Kept on this computer only.
/// </summary>
internal sealed unsafe class FurnishingWatcher
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Often = TimeSpan.FromSeconds(1);

    // How long the bags are read often after a shopping run, for purchases the game brings a little later.
    private static readonly TimeSpan AfterRun = TimeSpan.FromSeconds(10);

    // Where a placed piece's SharedGroupStainInfo (0xE0 bytes) keeps the key of the design applied to it.
    private const int DecorationKeyOffset = 0xCC;

    // Craft materials of wishlist items, remembered alongside furnishings (plan: material snapshots).
    private HashSet<uint> materials = [];

    // Items on Shopping tab lists, remembered with their HQ pieces apart (general shopping, 2026-12-17).
    private HashSet<uint> listed = [];

    // Whether seeds and soils are remembered: only for players with a garden, once they can be crossed. A build without
    // Gardening goes on doing it for them, or a retainer opened there would leave its seeds out until the next visit.
    private bool gardening;

    private static readonly InventoryType[] Bags =
    [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
        InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2,
        InventoryType.Crystals,

        // Gear bought on the market board lands in the Armoury Chest, so a list's Have count missed it and a second
        // run would buy it again (found in the first supervised live run, 2026-12-18).
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead, InventoryType.ArmoryBody,
        InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings,
    ];

    private static readonly InventoryType[] RetainerPages =
    [
        InventoryType.RetainerPage1, InventoryType.RetainerPage2, InventoryType.RetainerPage3, InventoryType.RetainerPage4,
        InventoryType.RetainerPage5, InventoryType.RetainerPage6, InventoryType.RetainerPage7,
    ];

    private static readonly InventoryType[] IndoorPlaced =
    [
        InventoryType.HousingInteriorPlacedItems1, InventoryType.HousingInteriorPlacedItems2, InventoryType.HousingInteriorPlacedItems3, InventoryType.HousingInteriorPlacedItems4,
        InventoryType.HousingInteriorPlacedItems5, InventoryType.HousingInteriorPlacedItems6, InventoryType.HousingInteriorPlacedItems7, InventoryType.HousingInteriorPlacedItems8,

        // Added with patch 7.5's higher furnishing limits.
        InventoryType.HousingInteriorPlacedItems9, InventoryType.HousingInteriorPlacedItems10, InventoryType.HousingInteriorPlacedItems11, InventoryType.HousingInteriorPlacedItems12,
    ];

    private static readonly InventoryType[] Storeroom =
    [
        InventoryType.HousingInteriorStoreroom1, InventoryType.HousingInteriorStoreroom2, InventoryType.HousingInteriorStoreroom3, InventoryType.HousingInteriorStoreroom4,
        InventoryType.HousingInteriorStoreroom5, InventoryType.HousingInteriorStoreroom6, InventoryType.HousingInteriorStoreroom7, InventoryType.HousingInteriorStoreroom8,
        InventoryType.HousingInteriorStoreroom9, InventoryType.HousingInteriorStoreroom10, InventoryType.HousingInteriorStoreroom11,
    ];

    private static readonly InventoryType[] YardPlaced = [InventoryType.HousingExteriorPlacedItems, InventoryType.HousingExteriorPlacedItems2];

    private static readonly InventoryType[] YardStoreroom = [InventoryType.HousingExteriorStoreroom, InventoryType.HousingExteriorStoreroom2];

    private readonly Plugin plugin;
    private readonly PlaceReadGate homeGate = new();
    private DateTimeOffset next = DateTimeOffset.MinValue;
    private DateTimeOffset? countedFor;
    private HashSet<uint>? furnishingIds;

    // The items of the game's rows for pieces inside a home, by HousingFurniture row.
    private Dictionary<uint, uint>? indoorItems;

    // The same for pieces in a yard, by HousingYardObject row.
    private Dictionary<uint, uint>? yardItems;

    // Where the pieces of the home the player is in were last counted from, so the log says it once: inside, and in the yard.
    private string? countedFrom;
    private string? yardCountedFrom;

    // Whether the pieces in the plot's part of the game's table stood on it when last read, so the log says it once.
    private bool standsHere = true;

    // What the game's table held when it was last left alone, so the log says it once.
    private (int Pieces, int Drawn)? filling;

    // Why the home the player is in was last left unread, so the log says it once and not every few seconds.
    private string? homeSkipped;

    // Designs applied to placed pieces (walls on partitions, paintings, fish prints), and the pieces that hold them:
    // by HousingFurniture row for placed objects, by item for the placed items' containers.
    private AppliedDecorations? decorations;
    private readonly Dictionary<uint, uint> holders = [];
    private readonly HashSet<uint> holderItems = [];

    // Exterior fixtures: they are installed rather than placed, so no container lists them.
    private InstalledFixtures? fixtures;

    public FurnishingWatcher(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Tick(DateTimeOffset now)
    {
        // A run that has just ended says how many of its pieces are ready to place, so they're counted at once.
        var ended = plugin.RunEndedAt;
        if ((now < next && ended == countedFor) || !Plugin.PlayerState.IsLoaded || Plugin.PlayerState.ContentId == 0)
        {
            return;
        }

        var justEnded = ended != countedFor;
        countedFor = ended;

        // While a retainer is called, read often: a collection run takes pieces and dismisses the retainer within a
        // few seconds, and a slower read could keep the retainer's old contents, so those pieces would count twice and then
        // stay "with the retainer" after they were placed.
        var retainerOpen = RetainerManager.Instance() is var rm && rm != null && rm->IsReady && rm->GetActiveRetainer() is var a && a != null && a->RetainerId != 0;
        next = now + (retainerOpen || plugin.ShoppingBusy || now - ended < AfterRun ? Often : Interval);
#if QA_BUILD
        // A loaded scenario replaces every real place: remember only its own bags and retainers, and read nothing from the
        // game.
        if (Qa.ShoppingSimulation.Active)
        {
            var simulated = plugin.Store.Data.Furnishings;
            simulated.RemoveAll(s => !Qa.ShoppingSimulation.IsSimulated(s));
            if (FurnishingInventory.Record(simulated, Qa.ShoppingSimulation.SimulatedStock(Plugin.PlayerState.ContentId, now)))
            {
                Keep();
            }

            plugin.Plans.SettleTrips();
            return;
        }

#endif
        var inventory = InventoryManager.Instance();
        if (inventory == null)
        {
            return;
        }

        furnishingIds ??= plugin.Furniture.AllIds();
        materials = plugin.MaterialIds;
        listed = plugin.ShoppingListIds;
        gardening = plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).Any(e => e.Garden is not null) && plugin.Crops.Crosses.Crossed.Any();
        var characterId = Plugin.PlayerState.ContentId;
        var stocks = plugin.Store.Data.Furnishings;
        var characterName = plugin.Store.Data.Characters.FirstOrDefault(c => c.ContentId == characterId)?.Name is { Length: > 0 } n ? n : "your character";

        // An early Dev build remembered room walls, floors and lights. They don't count: a room's wall can't go on a
        // partition, and a house comes with a set nobody bought (check of PR 89, 2026-12-22).
        var changed = stocks.RemoveAll(s => s.Key.StartsWith("estate:", StringComparison.Ordinal) && s.Key.EndsWith(":fixtures", StringComparison.Ordinal)) > 0;

        if (Read(inventory, Bags) is { } bags)
        {
            changed |= FurnishingInventory.Record(stocks, new FurnishingStock
            {
                Key = $"bags:{characterId}", Place = StockPlace.Bags, Label = characterName, CharacterId = characterId, SeenAt = now, Items = bags.Items, Dyed = bags.Dyed,
            });
        }

        var retainers = RetainerManager.Instance();
        if (retainers != null && retainers->IsReady && retainers->GetActiveRetainer() is var active && active != null && active->RetainerId != 0
            && Read(inventory, RetainerPages) is { } retainerItems)
        {
            var name = active->NameString;
            changed |= FurnishingInventory.Record(stocks, new FurnishingStock
            {
                Key = $"retainer:{active->RetainerId}", Place = StockPlace.Retainer, Label = name.Length > 0 ? name : "a retainer", CharacterId = characterId, SeenAt = now, Items = retainerItems.Items, Dyed = retainerItems.Dyed,
            });
        }

        // Houses, apartments and private chambers (Renomaly 2026-12-21: pieces placed in an apartment were never
        // remembered, so they were forgotten once the game closed). A home is only read once it has settled, and an
        // empty read doesn't wipe it straight away: just after entering or logging in, the game can say its
        // furniture is loaded before it has arrived.
        var home = EstateTracker.HomeInside() is { } inside ? plugin.Store.Estates.HomeAt(inside.World, inside.Address) : null;

        // The yard is outside the house, and the game only has it while the player stands on the plot (Renomaly
        // 2026-12-22: placed yard pieces still showed as "to retrieve", because the yard was only read from inside).
        // Going between the yard and the house is a new place, so each settles on its own.
        var yard = home is null && EstateTracker.PlotOutside() is { } outside ? plugin.Store.Estates.HomeAt(outside.World, outside.Address) : null;
        homeGate.At(home is not null ? (home.Id, false) : yard is not null ? (yard.Id, true) : null, now);

        // What stands in a home that someone else shares isn't the player's. It's remembered in a list of its own, and
        // counts only for a project that is for that home. A home can turn out to be the player's after all.
        var theirs = plugin.Store.Data.SharedFurnishings ?? [];
        var here = stocks;
        if ((home ?? yard) is { } place)
        {
            here = place.Shared ? theirs : stocks;
            changed |= (place.Shared ? stocks : theirs).RemoveAll(s => s.EstateId == place.Id) > 0;
        }

        if ((home ?? yard) is { IsHouse: true } house)
        {
            changed |= YardStock.Separate(here, house.Id, $"estate:{house.Id}:storeroom", YardLabel(house), id => plugin.Furniture.Find(id)?.Outdoor == true);
        }

        if (yard is not null && homeGate.Settled(now))
        {
            var label = HouseLabel(yard);
            var yards = stocks.Concat(theirs).ToList();
            changed |= RecordYard(inventory, here, yards, yard, $"{label}'s yard", now);
            changed |= RecordYardStoreroom(inventory, here, yards, yard, now);
            changed |= RecordExterior(here, ReadExterior(), $"estate:{yard.Id}:exterior", $"{label} (exterior)", yard.Id, now);
        }

        if (yard is null)
        {
            yardCountedFrom = null;
        }

        if (home is not null && homeGate.Settled(now))
        {
            changed |= RecordHome(inventory, here, IndoorPlaced, $"estate:{home.Id}:placed", StockPlace.PlacedIndoors, HouseLabel(home), home.Id, now);

            // Storerooms belong to houses only; a chamber's storeroom is its company house's.
            if (home.IsHouse)
            {
                changed |= RecordHome(inventory, here, Storeroom, $"estate:{home.Id}:storeroom", StockPlace.Storeroom, HouseLabel(home), home.Id, now);
            }
        }

        plugin.Store.Data.SharedFurnishings = theirs.Count > 0 ? theirs : null;
        NoteSkippedHome(inventory, here, home, homeGate.Settled(now));
        if (changed)
        {
            Keep();
        }

        // An amount typed for one trip goes once its pieces are there.
        plugin.Plans.SettleTrips();

        void Keep()
        {
            plugin.Store.Save();
            if (justEnded)
            {
                plugin.Plans.Invalidate();
            }
        }
    }

    private static string HouseLabel(Estate home) => home switch
    {
        { Shared: true } => "the shared house",
        { Kind: EstateKind.FreeCompanyHouse } => "your FC house",
        { Kind: EstateKind.Apartment } => "your apartment",
        { Kind: EstateKind.PrivateChamber } => "your private chamber",
        _ => "your house",
    };

    private static string YardLabel(Estate house) =>
        house.Shared ? "the shared yard" : house.Kind == EstateKind.FreeCompanyHouse ? "your FC yard" : "your yard";

    /// <summary>
    /// Records what's placed in a yard, from the ward's table, and from the outdoor furnishing list for what the table leaves
    /// out. The list doesn't count while the game still holds that of another home the player goes to.
    /// </summary>
    private bool RecordYard(InventoryManager* inventory, List<FurnishingStock> stocks, List<FurnishingStock> yards, Estate yard, string label, DateTimeOffset now)
    {
        var list = Read(inventory, YardPlaced, inHome: true);
        if (list is not null && YardStock.IsAnotherYard(yards, yard.Id, StockPlace.PlacedOutdoors, list.Items))
        {
            list = null;
        }

        var key = YardStock.PlacedKey(yard.Id);
        if (PlacedRead.ChooseYard(list, WhenFilled(key, ReadPlot(yard, out var standing), standing), stocks.FirstOrDefault(s => s.Key == key)) is not var (read, sure))
        {
            return false;
        }

        var listed = list is { Pieces: > 0 };
        NoteCountedFrom(ref yardCountedFrom, "in this yard", !sure ? null : ReferenceEquals(read, list) ? "the furnishing list" : listed ? "the plot and the furnishing list" : "the plot and what was remembered", read.Pieces);

        return Remember(stocks, read, sure, key, StockPlace.PlacedOutdoors, label, yard.Id, now);
    }

    private bool RecordYardStoreroom(InventoryManager* inventory, List<FurnishingStock> stocks, List<FurnishingStock> yards, Estate yard, DateTimeOffset now) =>
        Read(inventory, YardStoreroom, inHome: true) is { } items && !YardStock.IsAnotherYard(yards, yard.Id, StockPlace.Storeroom, items.Items)
            && RecordHome(inventory, stocks, YardStoreroom, YardStock.StoreroomKey(yard.Id), StockPlace.Storeroom, YardLabel(yard), yard.Id, now);

    private bool RecordHome(InventoryManager* inventory, List<FurnishingStock> stocks, InventoryType[] types, string key, StockPlace place, string label, Guid estateId, DateTimeOffset now)
    {
        var list = Read(inventory, types, inHome: true);
        FurnishingCount read;
        bool sure;
        if (place == StockPlace.PlacedIndoors)
        {
            if (PlacedRead.Choose(list, WhenFilled(key, ReadRooms(out var standing), standing)) is not { } chosen)
            {
                return false;
            }

            (read, sure) = chosen;
            NoteCountedFrom(ref countedFrom, "in this home", !sure ? null : ReferenceEquals(read, list) ? "the furnishing list" : "the rooms", read.Pieces);
            AddApplied(read.Items, stocks.FirstOrDefault(s => s.Key == key)?.Items);
        }
        else if (list is null)
        {
            return false;
        }
        else
        {
            (read, sure) = (list, list.Pieces > 0);
        }

        return Remember(stocks, read, sure, key, place, label, estateId, now);
    }

    private bool Remember(List<FurnishingStock> stocks, FurnishingCount read, bool sure, string key, StockPlace place, string label, Guid estateId, DateTimeOffset now)
    {
        if (!homeGate.AcceptList(stocks, key, read.Items, sure, now))
        {
            return false;
        }

        return FurnishingInventory.Record(stocks, new FurnishingStock
        {
            Key = key, Place = place, Label = label, EstateId = estateId, SeenAt = now, Items = read.Items, Dyed = read.Dyed,
        });
    }

    /// <summary>
    /// Counts the pieces in the rooms from the game's own table of them, which it fills without the furnishing list being
    /// opened. Null when the player isn't in the home it belongs to, or it can't be read.
    /// </summary>
    /// <param name="standing">How many pieces are drawn.</param>
    private FurnishingCount? ReadRooms(out int standing)
    {
        standing = 0;
        var housing = HousingManager.Instance();
        if (housing == null || !housing->IsInside() || housing->IndoorTerritory == null || housing->IndoorTerritory->HouseId.Id != housing->GetCurrentIndoorHouseId().Id)
        {
            return null;
        }

        indoorItems ??= Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.HousingFurniture>()
            .Where(r => r.Item.RowId != 0)
            .ToDictionary(r => r.RowId & 0xFFFF, r => r.Item.RowId);
        ref var manager = ref housing->IndoorTerritory->FurnitureManager;

        // The last row is the piece the player is placing.
        return Count(ref manager, HousingObjectType.Furniture, indoorItems, 0, manager.FurnitureMemory.Length - 1, out standing);
    }

    /// <summary>
    /// Counts the pieces in a yard from the game's table of the ward's, which has a part for each plot. Null when the player
    /// isn't on the plot, or its part can't be told.
    /// </summary>
    /// <param name="yard">The home whose yard the player is in.</param>
    /// <param name="standing">How many of its pieces are drawn.</param>
    private FurnishingCount? ReadPlot(Estate yard, out int standing)
    {
        standing = 0;
        var housing = HousingManager.Instance();
        if (housing == null || !housing->IsOutside() || housing->OutdoorTerritory == null
            || YardBlocks.Of(yard.District, yard.Plot) is not var (start, length)
            || PlotMap.PlaceOf(yard.District, yard.Plot) is not { } here
            || PlotMap.PlaceOf(yard.District, YardSlots.Across(yard.Plot)) is not { } across)
        {
            return null;
        }

        yardItems ??= Plugin.DataManager.GetExcelSheet<HousingYardObject>()
            .Where(r => r.Item.RowId != 0)
            .ToDictionary(r => r.RowId & 0xFFFF, r => r.Item.RowId);
        ref var manager = ref housing->OutdoorTerritory->FurnitureManager;
        if (start + length >= manager.FurnitureMemory.Length)
        {
            return null;
        }

        var places = new List<Vector2>();
        foreach (ref var row in manager.FurnitureMemory.Slice(start, length))
        {
            // Only pieces the count knows. After a removal the whole table was passed over in game (DalamudQA, 2026-12-28), most
            // likely because the slot it left isn't 0 again and has no place, which looked like a piece on another plot.
            if (row.Id != 0 && yardItems.ContainsKey(row.Id & 0xFFFF))
            {
                places.Add(new Vector2(row.Position.X, row.Position.Z));
            }
        }

        var ours = YardSlots.StandOn(places, here, across);
        if (ours != standsHere)
        {
            standsHere = ours;
            Plugin.Log.Debug($"Furnishings: the pieces in this plot's part of the table {(ours ? "stand on it" : "don't all stand on it, so they aren't counted")}.");
        }

        return ours ? Count(ref manager, HousingObjectType.YardObject, yardItems, start, length, out standing) : null;
    }

    private FurnishingCount Count(ref HousingFurnitureManager manager, HousingObjectType kind, Dictionary<uint, uint> rows, int start, int length, out int standing)
    {
        standing = 0;
        foreach (var pointer in manager.ObjectManager.ObjectArray.Objects)
        {
            var piece = (HousingObject*)pointer.Value;
            if (piece != null && piece->HousingObjectId.Type == kind && piece->HousingFurnitureIndex >= start && piece->HousingFurnitureIndex < start + length
                && rows.TryGetValue(piece->HousingObjectId.EntryId, out var drawn) && furnishingIds!.Contains(drawn))
            {
                standing++;
            }
        }

        var items = new Dictionary<uint, int>();
        var dyed = new Dictionary<ulong, int>();
        foreach (ref var row in manager.FurnitureMemory.Slice(start, length))
        {
            if (row.Id == 0 || !rows.TryGetValue(row.Id & 0xFFFF, out var id) || !furnishingIds!.Contains(id))
            {
                continue;
            }

            items[id] = items.GetValueOrDefault(id) + 1;
            if (row.Stain != 0)
            {
                var key = FurnishingInventory.DyedKey(id, row.Stain);
                dyed[key] = dyed.GetValueOrDefault(key) + 1;
            }
        }

        return new FurnishingCount(items, dyed);
    }

    private FurnishingCount? WhenFilled(string key, FurnishingCount? table, int standing)
    {
        if (table is null || homeGate.Filled(key, table.Pieces, standing))
        {
            filling = null;
            return table;
        }

        if (filling != (table.Pieces, standing))
        {
            filling = (table.Pieces, standing);
            Plugin.Log.Debug($"Furnishings: the game's table isn't counted yet, it has {table.Pieces} pieces and {standing} are drawn.");
        }

        return null;
    }

    private static void NoteCountedFrom(ref string? last, string where, string? source, int pieces)
    {
        if (source is null || source == last)
        {
            return;
        }

        Plugin.Log.Information($"Furnishings: counted {pieces} pieces {where} from {source}.");
        last = source;
    }

    private bool RecordExterior(List<FurnishingStock> stocks, Dictionary<uint, int>? items, string key, string label, Guid estateId, DateTimeOffset now)
    {
        if (items is null || !homeGate.Accept(stocks, key, items, now)
            || !FurnishingInventory.Record(stocks, new FurnishingStock
            {
                Key = key, Place = StockPlace.PlacedOutdoors, Label = label, EstateId = estateId, SeenAt = now, Items = items,
            }))
        {
            return false;
        }

        // Item ids only: the log never names the home.
        Plugin.Log.Information($"Furnishings: installed outside: {string.Join(", ", items.Select(kv => $"{kv.Key} x{kv.Value}"))}.");
        return true;
    }

    /// <summary>Reads the outside of the house on the plot the player stands on, or null while it loads.</summary>
    private Dictionary<uint, int>? ReadExterior()
    {
        var world = LayoutWorld.Instance();
        var layout = world == null ? null : world->ActiveLayout;
        var housing = HousingManager.Instance();
        if (layout == null || layout->InitState != 7 || layout->HousingLayoutDataUpdatePending || layout->OutdoorExteriorData == null || housing == null)
        {
            return null;
        }

        var plots = layout->OutdoorExteriorData->Plots;
        var plot = (int)housing->GetCurrentPlot();
        if (plot < 0 || plot >= plots.Length)
        {
            return null;
        }

        var parts = new List<int>();
        foreach (var id in plots[plot].HousingExteriorIds)
        {
            parts.Add(id);
        }

        return Fixtures().Outside(parts);
    }

    private InstalledFixtures Fixtures() => fixtures ??= new InstalledFixtures(
        plugin.Furniture.FixtureRows(),
        Plugin.DataManager.GetExcelSheet<HousingUnitedExterior>().Select(r => new ExteriorSet(r.RowId, r.Roof.RowId, r.Walls.RowId)));

    /// <summary>
    /// Adds the designs applied to placed pieces: a wall on a partition or a painting in a frame has left the bags and
    /// isn't in the placed items either, only on the placed object itself.
    /// </summary>
    private void AddApplied(Dictionary<uint, int> placed, Dictionary<uint, int>? remembered)
    {
        LoadDecorations();
        var applied = new Dictionary<uint, int>();
        var read = 0;
        var housing = HousingManager.Instance();
        if (housing != null && housing->IndoorTerritory != null)
        {
            foreach (var pointer in housing->IndoorTerritory->FurnitureManager.ObjectManager.ObjectArray.Objects)
            {
                var piece = (HousingObject*)pointer.Value;
                if (piece == null || piece->HousingObjectId.Type != HousingObjectType.Furniture
                    || !holders.TryGetValue(piece->HousingObjectId.Id, out var holder)
                    || piece->SharedGroupLayoutInstance == null || piece->SharedGroupLayoutInstance->StainInfo == null)
                {
                    continue;
                }

                read++;

                // FFXIVClientStructs has no name for this field; Re:MakePlace reads the same one for its layouts.
                var key = *(ushort*)((byte*)piece->SharedGroupLayoutInstance->StainInfo + DecorationKeyOffset);
                if (decorations!.ItemFor(holder, key) is { } item && (furnishingIds!.Contains(item) || listed.Contains(item)))
                {
                    applied[item] = applied.GetValueOrDefault(item) + 1;
                }
            }
        }

        var expected = placed.Where(kv => holderItems.Contains(kv.Key)).Sum(kv => kv.Value);
        decorations!.AddTo(placed, applied, read >= expected, remembered);
    }

    /// <summary>
    /// Logs why the inside of a home isn't being read, once per reason (in-game check of PR 85, 2026-12-22: nothing was
    /// recorded inside a company house, and nothing said why). The log never names the home.
    /// </summary>
    private void NoteSkippedHome(InventoryManager* inventory, List<FurnishingStock> stocks, Estate? home, bool settled)
    {
        var housing = HousingManager.Instance();
        if (housing == null || housing->IndoorTerritory == null)
        {
            homeSkipped = null;
            countedFrom = null;
            return;
        }

        string? reason = null;
        if (home is null)
        {
            reason = !housing->IsInside() ? "the game doesn't say the player is inside"
                : EstateTracker.HomeInside() is not { } inside ? "the game's house id couldn't be read"
                : $"it isn't one of the {plugin.Store.Estates.All.Count} saved homes ({(inside.Address.IsApartment ? "an apartment" : inside.Address.Room == 0 ? "a house" : "a room in a house")})";
        }
        else if (!settled)
        {
            return;
        }
        else
        {
            var loaded = 0;
            foreach (var type in IndoorPlaced)
            {
                var container = inventory->GetInventoryContainer(type);
                loaded += container != null && container->IsLoaded ? 1 : 0;
            }

            if (loaded == 0 && countedFrom is null)
            {
                reason = "the game hasn't loaded any of its placed furnishings";
            }
            else if (homeGate.WaitsForList(stocks, $"estate:{home.Id}:placed"))
            {
                reason = "the game lists its placed furnishings once the furnishing list or the layout mode is opened. What was remembered stays";
            }
        }

        if (reason != homeSkipped)
        {
            Plugin.Log.Information(reason is null ? "Furnishings: reading this home again." : $"Furnishings: this home isn't being read: {reason}.");
            homeSkipped = reason;
        }
    }

    private void LoadDecorations()
    {
        if (decorations is not null)
        {
            return;
        }

        foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.HousingFurniture>())
        {
            if (row.Item.RowId != 0 && AppliedDecorations.HolderOf(row.UsageType, row.UsageParameter) is { } holder)
            {
                holders[row.RowId] = holder;
                holderItems.Add(row.Item.RowId);
            }
        }

        decorations = new AppliedDecorations(Plugin.DataManager.GetExcelSheet<VaseFlower>()
            .Select(r => new DecorationRow(r.RowId, r.Unknown0, r.Item.RowId)));
    }

    /// <summary>
    /// Counts the furnishings in the containers, and the dyed ones by colour, or null when none of them is loaded.
    /// </summary>
    /// <param name="inventory">The game's containers.</param>
    /// <param name="types">Which to read.</param>
    /// <param name="inHome">
    /// Whether they are a home's. Only furnishings count there: a home's containers were once seen holding ingots and
    /// rivets while its list wasn't open (2026-12-24), so anything else says the list isn't there yet.
    /// </param>
    private FurnishingCount? Read(InventoryManager* inventory, InventoryType[] types, bool inHome = false)
    {
        Dictionary<uint, int>? items = null;
        var dyed = new Dictionary<ulong, int>();
        foreach (var type in types)
        {
            var container = inventory->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded)
            {
                continue;
            }

            items ??= [];
            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot == null)
                {
                    continue;
                }

                var id = slot->GetBaseItemId();
                if (id == 0 || (!furnishingIds!.Contains(id) && (inHome || (!materials.Contains(id) && !listed.Contains(id) && !(gardening && CropBook.Everything.Contains(id))))))
                {
                    continue;
                }

                var quantity = Math.Max(1, (int)slot->GetQuantity());
                items[id] = items.GetValueOrDefault(id) + quantity;

                // A dyed furnishing needs no dye for a layout that wants it that colour (Renomaly, 2026-12-21).
                if (furnishingIds!.Contains(id) && slot->GetStain(0) is var stain and not 0)
                {
                    var key = FurnishingInventory.DyedKey(id, stain);
                    dyed[key] = dyed.GetValueOrDefault(key) + quantity;
                }

                // Shopping tab items also keep their HQ pieces apart, under the game's HQ id (id + 1,000,000), so a
                // line can count only the quality it asks for. The total under the plain id stays as it was.
                if (listed.Contains(id) && slot->IsHighQuality())
                {
                    var hq = id + Core.Decorating.HeldQuality.HqOffset;
                    items[hq] = items.GetValueOrDefault(hq) + quantity;
                }
            }
        }

        return items is null ? null : new FurnishingCount(items, dyed);
    }
}
