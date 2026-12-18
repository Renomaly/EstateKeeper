using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper;

/// <summary>
/// Remembers which furnishings the player owns (Renomaly's approved Decorate concept, 2026-12-13): every few seconds it
/// reads whatever the game has loaded of the character's bags, the active retainer, and, inside one of the player's
/// houses, what's placed there and in its storeroom. A place is only replaced when the game has it loaded, so a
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
    ];

    private static readonly InventoryType[] Storeroom =
    [
        InventoryType.HousingInteriorStoreroom1, InventoryType.HousingInteriorStoreroom2, InventoryType.HousingInteriorStoreroom3, InventoryType.HousingInteriorStoreroom4,
        InventoryType.HousingInteriorStoreroom5, InventoryType.HousingInteriorStoreroom6, InventoryType.HousingInteriorStoreroom7, InventoryType.HousingInteriorStoreroom8,
        InventoryType.HousingExteriorStoreroom,
    ];

    private readonly Plugin plugin;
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

        next = now + Interval;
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

        if (EstateTracker.HouseInside() is { } house
            && plugin.Store.Estates.All.FirstOrDefault(e => e.CanBeDemolished && string.Equals(e.World, house.World, StringComparison.OrdinalIgnoreCase)
                && e.District == house.District && e.Ward == house.Ward && e.Plot == house.Plot) is { } estate)
        {
            var label = estate.Kind == EstateKind.FreeCompanyHouse ? "your FC house" : "your house";
            if (Read(inventory, IndoorPlaced) is { } placed)
            {
                changed |= FurnishingInventory.Record(stocks, new FurnishingStock
                {
                    Key = $"estate:{estate.Id}:placed", Place = StockPlace.PlacedIndoors, Label = label, EstateId = estate.Id, SeenAt = now, Items = placed,
                });
            }

            if (Read(inventory, [InventoryType.HousingExteriorPlacedItems]) is { } yard)
            {
                changed |= FurnishingInventory.Record(stocks, new FurnishingStock
                {
                    Key = $"estate:{estate.Id}:yard", Place = StockPlace.PlacedOutdoors, Label = $"{label}'s yard", EstateId = estate.Id, SeenAt = now, Items = yard,
                });
            }

            if (Read(inventory, Storeroom) is { } stored)
            {
                changed |= FurnishingInventory.Record(stocks, new FurnishingStock
                {
                    Key = $"estate:{estate.Id}:storeroom", Place = StockPlace.Storeroom, Label = label, EstateId = estate.Id, SeenAt = now, Items = stored,
                });
            }
        }

        if (changed)
        {
            plugin.Store.Save();
        }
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
