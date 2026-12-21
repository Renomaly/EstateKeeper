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
        homeGate.At(home?.Id, now);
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

            // Yards and storerooms belong to houses only; a chamber's storeroom is its company house's.
            if (home.CanBeDemolished)
            {
                changed |= RecordHome(inventory, stocks, [InventoryType.HousingExteriorPlacedItems], $"estate:{home.Id}:yard", StockPlace.PlacedOutdoors, $"{label}'s yard", home.Id, now);
                changed |= RecordHome(inventory, stocks, Storeroom, $"estate:{home.Id}:storeroom", StockPlace.Storeroom, label, home.Id, now);
            }
        }

        if (changed)
        {
            plugin.Store.Save();
        }
    }

    private bool RecordHome(InventoryManager* inventory, List<FurnishingStock> stocks, InventoryType[] types, string key, StockPlace place, string label, Guid estateId, DateTimeOffset now)
    {
        if (Read(inventory, types) is not { } read || !homeGate.Accept(stocks, key, read.Items, now))
        {
            return false;
        }

        return FurnishingInventory.Record(stocks, new FurnishingStock
        {
            Key = key, Place = place, Label = label, EstateId = estateId, SeenAt = now, Items = read.Items, Dyed = read.Dyed,
        });
    }

    /// <summary>
    /// Counts the furnishings in the containers, and the dyed ones by colour, or null when none of them is loaded.
    /// </summary>
    private (Dictionary<uint, int> Items, Dictionary<ulong, int> Dyed)? Read(InventoryManager* inventory, InventoryType[] types)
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
                if (id == 0 || (!furnishingIds!.Contains(id) && !materials.Contains(id) && !listed.Contains(id)))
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

        return items is null ? null : (items, dyed);
    }
}
