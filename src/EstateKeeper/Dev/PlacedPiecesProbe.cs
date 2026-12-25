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

        // First way: the pieces that stand nearest to this plot's marker on the map.
        var centres = Enumerable.Range(1, Core.Housing.HousingInfo.PlotsPerWard)
            .Select(plot => (Plot: plot, Centre: PlotMap.PlaceOf(spot.Address.District, plot)))
            .Where(c => c.Centre is not null)
            .Select(c => (c.Plot, Centre: c.Centre!.Value))
            .ToList();
        var byPlot = ward.GroupBy(p => centres.Count == 0 ? 0 : centres.MinBy(c => Vector2.DistanceSquared(c.Centre, p.Place)).Plot)
            .ToDictionary(g => g.Key, g => g.ToList());
        var near = byPlot.GetValueOrDefault(spot.Address.Plot) ?? [];

        // Each plot is thought to have a block of its own in the memory. The runs show whether that's so.
        foreach (var (plot, pieces) in byPlot.OrderBy(kv => kv.Value.Min(p => p.Slot)))
        {
            Say($"nearest to plot {plot}{(plot == spot.Address.Plot ? " (this one)" : string.Empty)}: {pieces.Count} pieces, memory slots {Runs(pieces)}.");
        }

        Say($"nearest to this plot: {near.Count} pieces, the farthest {(near.Count == 0 ? 0 : near.Max(p => Vector2.Distance(p.Place, centres.First(c => c.Plot == spot.Address.Plot).Centre))):0.0} yalms from its marker.");
        if (list.Count > 0)
        {
            Differences("nearest", list, near);

            // Second way: where in the memory the list's slots are, one after the other.
            var at = ward.ToDictionary(p => p.Slot, p => p.Item);
            var (start, hits) = Enumerable.Range(0, manager->FurnitureMemory.Length)
                .Select(s => (Start: s, Hits: list.Count(p => at.GetValueOrDefault(s + p.Slot) == p.Item)))
                .MaxBy(s => s.Hits);
            Say($"this plot's block starts at memory slot {start}: {hits} of the list's {list.Count} pieces are at the same place in it (plot index {housing->GetCurrentPlot()}, list slots {Runs(list)}).");
        }

        if (plugin.Store.Estates.HomeAt(spot.World, spot.Address) is { } home)
        {
            Remembered(YardStock.PlacedKey(home.Id), near);
        }

        return $"Pieces in this yard: {Sizes(list, near, null)}. Details are in the log.";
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
