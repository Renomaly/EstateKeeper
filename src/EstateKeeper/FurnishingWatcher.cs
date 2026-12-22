using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using FFXIVClientStructs.FFXIV.Client.Game;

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

            // Storerooms belong to houses only; a chamber's storeroom is its company house's.
            if (home.CanBeDemolished)
            {
                changed |= RecordHome(inventory, stocks, Storeroom, $"estate:{home.Id}:storeroom", StockPlace.Storeroom, label, home.Id, now);
            }
        }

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
        if (Read(inventory, types) is not { } items || !homeGate.Accept(stocks, key, items, now))
        {
            return false;
        }

        return FurnishingInventory.Record(stocks, new FurnishingStock
        {
            Key = key, Place = place, Label = label, EstateId = estateId, SeenAt = now, Items = items,
        });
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
