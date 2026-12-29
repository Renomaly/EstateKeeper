// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj.
#if DEV_BUILD
using EstateKeeper.Core.Decorating;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Lumina.Excel.Sheets;
using Vector2 = System.Numerics.Vector2;

namespace EstateKeeper.Dev;

/// <summary>
/// "/estatedev pieces": compares what the game's furnishing list says is placed with what stands in the house or yard,
/// to find out whether EstateKeeper can count pieces without the list being opened (Renomaly, 2026-12-25). It only reads
/// and writes to the log: nothing is remembered from it.
/// <para>
/// Three sources: the list (the containers, empty until it's opened), the memory (every piece's row, place and dye) and
/// the objects (what is drawn). In a ward, the memory and the objects hold the neighbours' pieces too.
/// </para>
/// </summary>
internal sealed unsafe class PlacedPiecesProbe(Plugin plugin)
{
    public const string Argument = "pieces";

    private const uint YardRows = 0x20000;
    private const uint IndoorRows = 0x30000;
    private const int MostShown = 40;

    private static readonly InventoryType[] Indoors =
    [
        InventoryType.HousingInteriorPlacedItems1, InventoryType.HousingInteriorPlacedItems2, InventoryType.HousingInteriorPlacedItems3, InventoryType.HousingInteriorPlacedItems4,
        InventoryType.HousingInteriorPlacedItems5, InventoryType.HousingInteriorPlacedItems6, InventoryType.HousingInteriorPlacedItems7, InventoryType.HousingInteriorPlacedItems8,
        InventoryType.HousingInteriorPlacedItems9, InventoryType.HousingInteriorPlacedItems10, InventoryType.HousingInteriorPlacedItems11, InventoryType.HousingInteriorPlacedItems12,
    ];

    private static readonly InventoryType[] Yard = [InventoryType.HousingExteriorPlacedItems, InventoryType.HousingExteriorPlacedItems2];

    /// <summary>One piece. The slot is its place in the list or in the memory.</summary>
    private readonly record struct Piece(uint Item, byte Stain, int Slot, Vector2 Place, bool Drawn);

    /// <summary>Compares, writes the details to the log and returns one line for the chat.</summary>
    public string Run()
    {
        var housing = HousingManager.Instance();
        if (housing != null && housing->IsInside() && housing->IndoorTerritory != null)
        {
            return Inside(&housing->IndoorTerritory->FurnitureManager);
        }

        return housing != null && housing->IsOutside() && housing->OutdoorTerritory != null
            ? Outside(housing, &housing->OutdoorTerritory->FurnitureManager)
            : "Stand inside a house or on a plot first.";
    }

    private string Inside(HousingFurnitureManager* manager)
    {
        var items = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.HousingFurniture>().Where(r => r.Item.RowId != 0).ToDictionary(r => r.RowId, r => r.Item.RowId);
        var list = List(Indoors);
        var memory = Memory(manager, IndoorRows, items);
        var objects = Objects(manager, HousingObjectType.Furniture, IndoorRows, items);
        Say($"inside: {Sizes(list, memory, objects)}.");
        Say($"memory entries that say they have no object: {memory.Count(p => !p.Drawn)}.");
        if (list.Count > 0)
        {
            Differences("memory", list, memory);
            Differences("objects", list, objects);
        }
        else
        {
            Differences("objects", memory, objects, "memory");
        }

        if (EstateTracker.HomeInside() is { } inside && plugin.Store.Estates.HomeAt(inside.World, inside.Address) is { } home)
        {
            Remembered($"estate:{home.Id}:placed", memory);
        }

        return $"Pieces inside: {Sizes(list, memory, objects)}. Details are in the log.";
    }

    private string Outside(HousingManager* housing, HousingFurnitureManager* manager)
    {
        var items = Plugin.DataManager.GetExcelSheet<HousingYardObject>().Where(r => r.Item.RowId != 0).ToDictionary(r => r.RowId, r => r.Item.RowId);
        var list = List(Yard);
        var ward = Memory(manager, YardRows, items);
        var objects = Objects(manager, HousingObjectType.YardObject, YardRows, items);
        Say($"ward: {Sizes(list, ward, objects)}. Memory and objects are the whole ward's.");
        if (EstateTracker.PlotOutside() is not { } spot)
        {
            return $"Pieces in this ward: {Sizes(list, ward, objects)}. Stand on a plot to compare its yard.";
        }

        if (YardBlocks.Of(spot.Address.District, spot.Address.Plot) is not { } block)
        {
            return $"Pieces in this ward: {Sizes(list, ward, objects)}. The plot's part of it isn't known yet, so try again.";
        }

        // Slots and places are given from this plot's own, so the log doesn't say which plot it is.
        var near = ward.Where(p => p.Slot >= block.Start && p.Slot < block.Start + block.Length).Select(p => p with { Slot = p.Slot - block.Start }).ToList();
        Say($"this plot's block has {block.Length} slots: {near.Count} pieces in it, at {Runs(near)}. The list has slots {Runs(list)}.");
        for (var i = 0; i < block.Length && block.Start + i < manager->FurnitureMemory.Length; i++)
        {
            ref var entry = ref manager->FurnitureMemory[block.Start + i];
            if (entry.Id != 0 && !items.ContainsKey(YardRows | (entry.Id & 0xFFFF)))
            {
                Say($"slot {i} holds no known piece: id 0x{entry.Id:X}, {(entry.Position.X == 0 && entry.Position.Z == 0 ? "no place" : "has a place")}.");
            }
        }

        if (list.Count > 0)
        {
            Differences("block", list, near);
            var at = near.ToDictionary(p => p.Slot, p => p.Item);
            var centre = PlotMap.PlaceOf(spot.Address.District, spot.Address.Plot) ?? default;
            foreach (var piece in list.Where(p => at.GetValueOrDefault(p.Slot) != p.Item))
            {
                Missing(manager, piece, block, items, near, centre);
            }
        }

        if (plugin.Store.Estates.HomeAt(spot.World, spot.Address) is { } home)
        {
            Remembered(YardStock.PlacedKey(home.Id), near);
        }

        return $"Pieces in this yard: {Sizes(list, near, null)}. Details are in the log.";
    }

    /// <summary>
    /// Logs all there is about a piece in the list that this plot's block doesn't have in the same slot: what the memory
    /// holds there, unknown rows included, where else in the block the piece is, and which objects could be it.
    /// </summary>
    private static void Missing(HousingFurnitureManager* manager, Piece piece, (int Start, int Length) block, Dictionary<uint, uint> items, List<Piece> near, Vector2 centre)
    {
        var rows = items.Where(kv => kv.Value == piece.Item).Select(kv => $"0x{kv.Key:X}").ToList();
        Say($"missing: item {piece.Item} (yard rows {(rows.Count == 0 ? "none" : string.Join(", ", rows))}, dye {piece.Stain}) at list slot {piece.Slot}.");
        var slot = block.Start + piece.Slot;
        if (piece.Slot < block.Length && slot < manager->FurnitureMemory.Length)
        {
            ref var entry = ref manager->FurnitureMemory[slot];
            Say($"  the memory there: id 0x{entry.Id:X}, {(entry.Index < 0 ? "no object" : "has an object")}, dye {entry.Stain}, {From(entry.Position.X, entry.Position.Z)}.");
        }

        var same = near.Where(p => p.Item == piece.Item).ToList();
        Say(same.Count == 0 ? "  the block has none of this item." : $"  the block has this item in slots {Runs(same)}.");
        foreach (var pointer in manager->ObjectManager.ObjectArray.Objects)
        {
            var thing = (HousingObject*)pointer.Value;
            if (thing != null && (thing->HousingFurnitureIndex == slot || items.GetValueOrDefault(YardRows | thing->HousingObjectId.EntryId) == piece.Item))
            {
                Say($"  an object: kind {thing->HousingObjectId.Type}, row 0x{thing->HousingObjectId.EntryId:X}, slot {thing->HousingFurnitureIndex - block.Start}, {From(thing->Position.X, thing->Position.Z)}.");
            }
        }

        string From(float x, float z) => x == 0 && z == 0 ? "no place" : $"{Vector2.Distance(new Vector2(x, z), centre):0.0} yalms from the plot's marker";
    }

    private static List<Piece> List(InventoryType[] types)
    {
        var found = new List<Piece>();
        var inventory = InventoryManager.Instance();
        var first = 0;
        foreach (var type in types)
        {
            var container = inventory == null ? null : inventory->GetInventoryContainer(type);
            if (container == null)
            {
                continue;
            }

            for (var i = 0; container->IsLoaded && i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot != null && slot->GetBaseItemId() is var id and not 0)
                {
                    found.Add(new Piece(id, slot->GetStain(0), first + i, default, true));
                }
            }

            first += (int)container->Size;
        }

        return found;
    }

    private static List<Piece> Memory(HousingFurnitureManager* manager, uint rows, Dictionary<uint, uint> items)
    {
        var found = new List<Piece>();
        var all = manager->FurnitureMemory;

        // The last one is the piece that's being placed.
        for (var i = 0; i < all.Length - 1; i++)
        {
            ref var entry = ref all[i];
            if (entry.Id != 0 && items.TryGetValue(rows | (entry.Id & 0xFFFF), out var item))
            {
                found.Add(new Piece(item, entry.Stain, i, new Vector2(entry.Position.X, entry.Position.Z), entry.Index >= 0));
            }
        }

        return found;
    }

    private static List<Piece> Objects(HousingFurnitureManager* manager, HousingObjectType kind, uint rows, Dictionary<uint, uint> items)
    {
        var found = new List<Piece>();
        foreach (var pointer in manager->ObjectManager.ObjectArray.Objects)
        {
            var piece = (HousingObject*)pointer.Value;
            if (piece != null && piece->HousingObjectId.Type == kind && items.TryGetValue(rows | piece->HousingObjectId.EntryId, out var item))
            {
                var stain = piece->SharedGroupLayoutInstance == null || piece->SharedGroupLayoutInstance->StainInfo == null ? (byte)0 : piece->SharedGroupLayoutInstance->StainInfo->ChosenStainIndex;
                found.Add(new Piece(item, stain, piece->HousingFurnitureIndex, new Vector2(piece->Position.X, piece->Position.Z), true));
            }
        }

        return found;
    }

    private static string Sizes(List<Piece> list, List<Piece> memory, List<Piece>? objects) =>
        $"list {Size(list)}, memory {Size(memory)}" + (objects is null ? string.Empty : $", objects {Size(objects)}");

    private static string Size(List<Piece> pieces) => $"{pieces.Count} ({pieces.Count(p => p.Stain != 0)} dyed)";

    /// <summary>Logs which pieces one source has more or fewer of, by item and by item with its dye.</summary>
    private static void Differences(string name, List<Piece> truth, List<Piece> other, string truthName = "list")
    {
        Compare("pieces", p => p.Item.ToString());
        Compare("pieces with their dye", p => $"{p.Item}/{p.Stain}");

        void Compare(string what, Func<Piece, string> key)
        {
            var expected = truth.CountBy(key).ToDictionary();
            var got = other.CountBy(key).ToDictionary();
            var off = expected.Keys.Union(got.Keys).Where(k => expected.GetValueOrDefault(k) != got.GetValueOrDefault(k)).Order().ToList();
            Say(off.Count == 0
                ? $"{name} and {truthName} agree on all {truth.Count} {what}."
                : $"{name} and {truthName} differ on {what}, {off.Count} kinds: {string.Join(", ", off.Take(MostShown).Select(k => $"{k} {truthName} {expected.GetValueOrDefault(k)} {name} {got.GetValueOrDefault(k)}"))}.");
        }
    }

    /// <summary>
    /// Logs how the pieces compare with what EstateKeeper remembers there. Designs on partitions are remembered as well,
    /// and aren't pieces of their own, so they show up here as missing.
    /// </summary>
    private void Remembered(string key, List<Piece> pieces)
    {
        if (plugin.Store.Data.Furnishings.Find(s => s.Key == key) is not { } stock)
        {
            Say("nothing is remembered here yet.");
            return;
        }

        var got = pieces.CountBy(p => p.Item).ToDictionary();
        var off = stock.Items.Keys.Union(got.Keys).Where(id => stock.Items.GetValueOrDefault(id) != got.GetValueOrDefault(id)).Order().ToList();
        Say($"remembered here: {stock.Items.Values.Sum()} pieces, {off.Count} kinds differ from what stands here: {string.Join(", ", off.Take(MostShown).Select(id => $"{id} remembered {stock.Items.GetValueOrDefault(id)} standing {got.GetValueOrDefault(id)}"))}.");
    }

    /// <summary>Writes slots as runs, such as "0-11, 14".</summary>
    private static string Runs(List<Piece> pieces)
    {
        var runs = new List<(int From, int To)>();
        foreach (var slot in pieces.Select(p => p.Slot).Order())
        {
            if (runs.Count > 0 && slot <= runs[^1].To + 1)
            {
                runs[^1] = (runs[^1].From, slot);
            }
            else
            {
                runs.Add((slot, slot));
            }
        }

        return string.Join(", ", runs.Take(MostShown).Select(r => r.From == r.To ? $"{r.From}" : $"{r.From}-{r.To}"));
    }

    private static void Say(string line) => Plugin.Log.Information($"Pieces: {line}");
}
#endif
