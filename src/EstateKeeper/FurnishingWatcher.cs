using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using Lumina.Excel.Sheets;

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

    // Where a placed piece's SharedGroupStainInfo (0xE0 bytes) keeps the key of the design applied to it.
    private const int DecorationKeyOffset = 0xCC;

    // Craft materials of wishlist items, remembered alongside furnishings (plan: material snapshots).
    private HashSet<uint> materials = [];

    // Items on Shopping tab lists, remembered with their HQ pieces apart (general shopping, 2026-12-17).
    private HashSet<uint> listed = [];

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
    private HashSet<uint>? furnishingIds;

    // Why the home the player is in was last left unread, so the log says it once and not every few seconds.
    private string? homeSkipped;

    // Designs applied to placed pieces (walls on partitions, paintings, fish prints), and the pieces that hold them:
    // by HousingFurniture row for placed objects, by item for the placed items' containers.
    private AppliedDecorations? decorations;
    private readonly Dictionary<uint, uint> holders = [];
    private readonly HashSet<uint> holderItems = [];

    // Room and exterior fixtures: they are installed rather than placed, so no container lists them.
    private InstalledFixtures? fixtures;

    public FurnishingWatcher(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Tick(DateTimeOffset now)
    {
        if (now < next || !Plugin.PlayerState.IsLoaded || Plugin.PlayerState.ContentId == 0)
        {
            return;
        }

        // While a retainer is called, read often: a collection run takes pieces and dismisses the retainer within a
        // few seconds, and a slower read could keep the retainer's old contents, so those pieces would count twice and then
        // stay "with the retainer" after they were placed.
        var retainerOpen = RetainerManager.Instance() is var rm && rm != null && rm->IsReady && rm->GetActiveRetainer() is var a && a != null && a->RetainerId != 0;
        next = now + (retainerOpen ? TimeSpan.FromSeconds(1) : Interval);
#if QA_BUILD
        // A loaded scenario replaces every real place: remember only the simulated bags, and read nothing from the game.
        if (Qa.ShoppingSimulation.Active)
        {
            var simulated = plugin.Store.Data.Furnishings;
            simulated.RemoveAll(s => s.Key != Qa.ShoppingSimulation.StockKey);
            if (FurnishingInventory.Record(simulated, Qa.ShoppingSimulation.SimulatedStock(Plugin.PlayerState.ContentId, now)))
            {
                plugin.Store.Save();
            }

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
        var characterId = Plugin.PlayerState.ContentId;
        var stocks = plugin.Store.Data.Furnishings;
        var characterName = plugin.Store.Data.Characters.FirstOrDefault(c => c.ContentId == characterId)?.Name is { Length: > 0 } n ? n : "your character";
        var changed = false;

        if (Read(inventory, Bags) is { } bags)
        {
            changed |= FurnishingInventory.Record(stocks, new FurnishingStock
            {
                Key = $"bags:{characterId}", Place = StockPlace.Bags, Label = characterName, CharacterId = characterId, SeenAt = now, Items = bags,
            });
        }

        var retainers = RetainerManager.Instance();
        if (retainers != null && retainers->IsReady && retainers->GetActiveRetainer() is var active && active != null && active->RetainerId != 0
            && Read(inventory, RetainerPages) is { } retainerItems)
        {
            var name = active->NameString;
            changed |= FurnishingInventory.Record(stocks, new FurnishingStock
            {
                Key = $"retainer:{active->RetainerId}", Place = StockPlace.Retainer, Label = name.Length > 0 ? name : "a retainer", CharacterId = characterId, SeenAt = now, Items = retainerItems,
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
        if ((home ?? yard) is { CanBeDemolished: true } house)
        {
            changed |= YardStock.Separate(stocks, house.Id, $"estate:{house.Id}:storeroom", YardLabel(house), id => plugin.Furniture.Find(id)?.Outdoor == true);
        }

        if (yard is not null && homeGate.Settled(now))
        {
            var label = yard.Kind == EstateKind.FreeCompanyHouse ? "your FC house" : "your house";
            changed |= RecordYard(inventory, stocks, YardPlaced, YardStock.PlacedKey(yard.Id), StockPlace.PlacedOutdoors, $"{label}'s yard", yard.Id, now);
            changed |= RecordYard(inventory, stocks, YardStoreroom, YardStock.StoreroomKey(yard.Id), StockPlace.Storeroom, YardLabel(yard), yard.Id, now);
            changed |= RecordFixtures(stocks, ReadExterior(), $"estate:{yard.Id}:exterior", StockPlace.PlacedOutdoors, $"{label} (exterior)", yard.Id, now);
        }

        if (home is not null && homeGate.Settled(now))
        {
            var label = home.Kind switch
            {
                EstateKind.FreeCompanyHouse => "your FC house",
                EstateKind.Apartment => "your apartment",
                EstateKind.PrivateChamber => "your private chamber",
                _ => "your house",
            };
            changed |= RecordHome(inventory, stocks, IndoorPlaced, $"estate:{home.Id}:placed", StockPlace.PlacedIndoors, label, home.Id, now);
            changed |= RecordFixtures(stocks, ReadRooms(), $"estate:{home.Id}:fixtures", StockPlace.PlacedIndoors, $"{label} (fixtures)", home.Id, now);

            // Storerooms belong to houses only; a chamber's storeroom is its company house's.
            if (home.CanBeDemolished)
            {
                changed |= RecordHome(inventory, stocks, Storeroom, $"estate:{home.Id}:storeroom", StockPlace.Storeroom, label, home.Id, now);
            }
        }

        NoteSkippedHome(inventory, home is not null, homeGate.Settled(now));
        if (changed)
        {
            plugin.Store.Save();
        }
    }

    private static string YardLabel(Estate house) => house.Kind == EstateKind.FreeCompanyHouse ? "your FC yard" : "your yard";

    /// <summary>Records a yard, unless the game still holds the player's other house's yard.</summary>
    private bool RecordYard(InventoryManager* inventory, List<FurnishingStock> stocks, InventoryType[] types, string key, StockPlace place, string label, Guid estateId, DateTimeOffset now) =>
        Read(inventory, types) is { } items && !YardStock.IsAnotherYard(stocks, estateId, place, items)
            && RecordHome(inventory, stocks, types, key, place, label, estateId, now);

    private bool RecordHome(InventoryManager* inventory, List<FurnishingStock> stocks, InventoryType[] types, string key, StockPlace place, string label, Guid estateId, DateTimeOffset now)
    {
        if (Read(inventory, types) is not { } items)
        {
            return false;
        }

        if (place == StockPlace.PlacedIndoors)
        {
            AddApplied(items, stocks.FirstOrDefault(s => s.Key == key)?.Items);
        }

        if (!homeGate.Accept(stocks, key, items, now))
        {
            return false;
        }

        return FurnishingInventory.Record(stocks, new FurnishingStock
        {
            Key = key, Place = place, Label = label, EstateId = estateId, SeenAt = now, Items = items,
        });
    }

    private bool RecordFixtures(List<FurnishingStock> stocks, Dictionary<uint, int>? items, string key, StockPlace place, string label, Guid estateId, DateTimeOffset now)
    {
        if (items is null || !homeGate.Accept(stocks, key, items, now)
            || !FurnishingInventory.Record(stocks, new FurnishingStock
            {
                Key = key, Place = place, Label = label, EstateId = estateId, SeenAt = now, Items = items,
            }))
        {
            return false;
        }

        // Item ids only: the log never names the home.
        Plugin.Log.Information($"Furnishings: installed {(place == StockPlace.PlacedOutdoors ? "outside" : "inside")}: {string.Join(", ", items.Select(kv => $"{kv.Key} x{kv.Value}"))}.");
        return true;
    }

    /// <summary>Reads the walls, floor and light of each floor of the home the player is in, or null while they load.</summary>
    private Dictionary<uint, int>? ReadRooms()
    {
        var world = LayoutWorld.Instance();
        var layout = world == null ? null : world->ActiveLayout;
        if (layout == null || layout->InitState != 7 || layout->HousingLayoutDataUpdatePending || layout->IndoorAreaData == null)
        {
            return null;
        }

        // Parts 1 and 2 are the windows and door, which belong to the outside.
        var rooms = layout->IndoorAreaData;
        return Fixtures().Inside(
        [
            rooms->Floor0.Part0, rooms->Floor0.Part3, rooms->Floor0.Part4,
            rooms->Floor1.Part0, rooms->Floor1.Part3, rooms->Floor1.Part4,
            rooms->Floor2.Part0, rooms->Floor2.Part3, rooms->Floor2.Part4,
        ]);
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
    private void NoteSkippedHome(InventoryManager* inventory, bool known, bool settled)
    {
        var housing = HousingManager.Instance();
        if (housing == null || housing->IndoorTerritory == null)
        {
            homeSkipped = null;
            return;
        }

        string? reason = null;
        if (!known)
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

            if (loaded == 0)
            {
                reason = "the game hasn't loaded any of its placed furnishings";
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

    /// <summary>Counts the furnishings in the containers, or null when none of them is loaded.</summary>
    private Dictionary<uint, int>? Read(InventoryManager* inventory, InventoryType[] types)
    {
        Dictionary<uint, int>? items = null;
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
                if (id == 0 || (!furnishingIds!.Contains(id) && !materials.Contains(id) && !listed.Contains(id)))
                {
                    continue;
                }

                var quantity = Math.Max(1, (int)slot->GetQuantity());
                items[id] = items.GetValueOrDefault(id) + quantity;

                // Shopping tab items also keep their HQ pieces apart, under the game's HQ id (id + 1,000,000), so a
                // line can count only the quality it asks for. The total under the plain id stays as it was.
                if (listed.Contains(id) && slot->IsHighQuality())
                {
                    var hq = id + Core.Decorating.HeldQuality.HqOffset;
                    items[hq] = items.GetValueOrDefault(hq) + quantity;
                }
            }
        }

        return items;
    }
}
