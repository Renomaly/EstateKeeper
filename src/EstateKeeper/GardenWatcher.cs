using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Chat;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Windows;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using HousingManager = FFXIVClientStructs.FFXIV.Client.Game.HousingManager;
using Vector3 = System.Numerics.Vector3;

namespace EstateKeeper;

/// <summary>
/// Reads the player's gardens in the game while they're there: which patches and flowerpots stand there, what the game keeps
/// about their beds, and what the player plants, fertilizes, tends and harvests. It only reads. What all of that means is worked
/// out in <see cref="GardenSight"/>. The log never says where a home is.
/// </summary>
internal sealed unsafe class GardenWatcher : IDisposable
{
    private const uint YardRows = 0x20000;
    private const uint IndoorRows = 0x30000;
    private const long EveryMs = 250;

    // What a garden bed is in the game's tables (EObj). It has no name.
    private const uint BedThing = 2003757;

    // How far from the patch its beds can still be reached.
    private const float Reach = 10f;

    // What stands there is believed once it has stayed the same for this long. While the player moves a patch, it's nowhere.
    private static readonly TimeSpan Same = TimeSpan.FromSeconds(5);

    // The windows that a bed can speak through.
    private static readonly string[] Speaks = ["Talk", "SelectString", "SelectIconString"];

    // What the game writes about beds and about flowerpots.
    private static readonly string[] Texts = ["custom/001/CmnDefHousingGardeningPlant_00151", "custom/003/HouFurPlantPot_00331"];

    // Where a harvest lands. Shards and crystals have a place of their own.
    private static readonly InventoryType[] Bags = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4, InventoryType.Crystals];

    private static readonly HashSet<uint> Harvested = [.. Crops.All.SelectMany(c => new[] { c.Item, c.Seed })];

    private readonly Plugin plugin;
    private readonly PlaceReadGate gate = new();
    private readonly Dictionary<int, Vector3> places = [];
    private readonly Dictionary<uint, int> bags = [];

    // Which of a bed's numbers names its crop. Once that's known, it's known for every garden.
    private readonly CropNumber names = new();
    private readonly Dictionary<(ResidentialDistrict District, int Plot), Task<(int Start, int Length)?>> blocks = [];
    private GardenSight? sight;
    private Garden? garden;
    private (uint Territory, int Ward) ward;
    private int plot;
    private BedWords? words;
    private string standing = string.Empty;
    private DateTimeOffset standsSince;
    private long next;
    private int looks;
    private bool counted;
    private bool failed;
    private bool news;

    public GardenWatcher(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.ChatGui.LogMessage += OnLogMessage;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, Speaks, OnWords);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, Speaks, OnWords);
    }

    // How long the computer has been running. It only times how long the game has stood still, which no clock that's put forward or
    // back may change, the one of Gardening included.
    private static DateTimeOffset Running => DateTimeOffset.UnixEpoch.AddMilliseconds(Environment.TickCount64);

    /// <summary>Gets a value indicating whether gardens aren't read, because a pretend one stands in for them.</summary>
    public Func<bool> Off { get; init; } = () => false;

    public void Dispose()
    {
        Plugin.ChatGui.LogMessage -= OnLogMessage;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, Speaks, OnWords);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostRefresh, Speaks, OnWords);
    }

    /// <summary>Looks at the garden the player is at. Called every frame.</summary>
    public void Tick()
    {
        if (Environment.TickCount64 < next)
        {
            return;
        }

        next = Environment.TickCount64 + EveryMs;
        var housing = HousingManager.Instance();
        if (housing == null || Off() || !Plugin.PlayerState.IsLoaded || Here(housing) is not { } at)
        {
            Leave();
            return;
        }

        if (sight is null || sight.Home != at.Home.Id || sight.Pots != at.Pots)
        {
            Arrive(at.Home, at.Pots);
            return;
        }

        var manager = housing->GetFurnitureManager();
        if (manager == null || garden is null)
        {
            return;
        }

        var now = plugin.GardenTime.Now;
        gate.At((at.Home.Id, at.Pots), Running);
        if (Read(manager, at.Home, at.Pots) is not var (seen, loaded))
        {
            return;
        }

        // The first time each of these runs takes much longer than later on, so after arriving they start one look apart, a quarter
        // of a second. All of them at once held the game up for 50 ms (DalamudQA on PR 165). Nothing is believed that early anyway.
        looks++;
        if (looks > 1)
        {
            ReadTarget(now);
            ReadPicks(now);
        }

        if (looks > 2)
        {
            ReadBags(now);
        }

        if (looks > 3)
        {
            news |= sight!.Look(seen, loaded && Settled(seen), now);
        }

        if (news)
        {
            news = false;

            // A home has a garden from its first patch or flowerpot on.
            if (at.Home.Garden is null && garden.Any)
            {
                at.Home.Garden = garden;
            }

            if (at.Home.Garden is not null)
            {
                plugin.Store.Save();
            }
        }
    }

    // The home the player is at, and whether they're in its rooms. A patch at the edge of the yard can be reached from outside of it.
    private (Estate Home, bool Pots)? Here(HousingManager* housing)
    {
        if (housing->IsInside())
        {
            return EstateTracker.HomeInside() is { } inside && plugin.Store.Estates.HomeAt(inside.World, inside.Address) is { } home ? (home, true) : null;
        }

        if (!housing->IsOutside())
        {
            return null;
        }

        (uint, int) here = (Plugin.ClientState.TerritoryType, housing->GetCurrentWard());
        if (EstateTracker.PlotOutside() is { } outside)
        {
            ward = here;
            return plugin.Store.Estates.HomeAt(outside.World, outside.Address) is { } yard ? (yard, false) : null;
        }

        return sight is { Pots: false } last && here == ward && Plugin.ObjectTable.LocalPlayer is { } me && places.Values.Any(p => Vector3.Distance(p, me.Position) <= Reach)
            && plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).FirstOrDefault(h => h.Id == last.Home) is { } beside ? (beside, false) : null;
    }

    private void Arrive(Estate home, bool pots)
    {
        Leave();
        garden = home.Garden ?? new();
        plot = home.Plot;
        sight = new(home.Id, garden, pots, plugin.Store.Data.Harvests ??= new(), new Patches(plugin, home), names);
    }

    private void Leave()
    {
        if (sight is null)
        {
            return;
        }

        (sight, garden, looks, counted, news, standing) = (null, null, 0, false, false, string.Empty);
        places.Clear();
        bags.Clear();
        gate.At(null, Running);
    }

    // The patches of this yard or the flowerpots of these rooms, and whether the game has brought the pieces here at all.
    private (List<PatchSeen> Seen, bool Loaded)? Read(HousingFurnitureManager* manager, Estate home, bool pots)
    {
        // A ward's table has the neighbours' yards too.
        if ((pots ? (0, manager->FurnitureMemory.Length - 1) : BlockOf(home)) is not var (start, length))
        {
            return null;
        }

        var rows = pots ? IndoorRows : YardRows;
        var kind = pots ? HousingObjectType.Furniture : HousingObjectType.YardObject;
        var pieces = new List<(int Slot, uint Row)>();
        var loaded = false;

        // The last one is the piece that's being placed.
        for (var i = 0; i < manager->FurnitureMemory.Length - 1; i++)
        {
            ref var entry = ref manager->FurnitureMemory[i];
            loaded |= entry.Id != 0;
            if (entry.Id != 0 && i >= start && i < start + length)
            {
                Add(i - start, rows | (entry.Id & 0xFFFF), entry.Position);
            }
        }

        foreach (var pointer in manager->ObjectManager.ObjectArray.Objects)
        {
            var piece = (HousingObject*)pointer.Value;
            loaded |= piece != null;
            if (piece != null && piece->HousingObjectId.Type == kind && piece->HousingFurnitureIndex >= start && piece->HousingFurnitureIndex < start + length)
            {
                Add(piece->HousingFurnitureIndex - start, rows | piece->HousingObjectId.EntryId, piece->Position);
            }
        }

        return (PatchSeen.Among(pieces, garden!, pots, slot => NumbersOf(manager, start + slot)), loaded);

        void Add(int slot, uint row, Vector3 place)
        {
            pieces.Add((slot, row));
            if (PatchSeen.KindOf(row) is not null)
            {
                places[slot] = place;
            }
        }
    }

    // Eight sets of numbers for one piece, as many as a deluxe patch has beds.
    private static List<BedNumbers>? NumbersOf(HousingFurnitureManager* manager, int slot)
    {
        if (!manager->ObjectManager.DataMap.TryGetValuePointer((ushort)slot, out var data) || data == null)
        {
            return null;
        }

        var beds = new List<BedNumbers>();
        foreach (var set in data->ValueSets)
        {
            beds.Add(new(set.Value1, set.Value2, set.Value3, set.Value4, set.Value5));
        }

        return beds;
    }

    // Where the yard's own pieces are in the ward's table, or null until that's worked out. The game's tables are read for it, which
    // happens beside the game.
    private (int Start, int Length)? BlockOf(Estate home)
    {
        if (!blocks.TryGetValue((home.District, home.Plot), out var block))
        {
            var (district, number) = (home.District, home.Plot);
            blocks[(district, number)] = block = Task.Run(() => FindBlock(district, number));
        }

        return block.IsCompletedSuccessfully ? block.Result : null;
    }

    private static (int Start, int Length)? FindBlock(ResidentialDistrict district, int number)
    {
        try
        {
            var sizes = Enumerable.Range(1, HousingInfo.PlotsPerWard).Select(plot => MainWindow.SizeOfPlot(district, plot)).ToList();
            if (!sizes.Contains(null) && YardSlots.BlockOf([.. sizes.Select(s => s!.Value)], number) is { } block)
            {
                return block;
            }

            Plugin.Log.Warning("Garden: the game doesn't say how large the plots are, so this yard isn't read.");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error($"Garden: couldn't look up how large the plots are, so this yard isn't read. {ex.GetType().Name}\n{ex.StackTrace}");
        }

        return null;
    }

    private bool Settled(List<PatchSeen> seen)
    {
        var now = Running;
        var stands = string.Join(", ", seen.OrderBy(s => s.Slot).Select(s => $"{s.Kind} at {s.Slot}{(s.Told ? string.Empty : ", nothing told yet")}"));
        if (stands != standing)
        {
            (standing, standsSince) = (stands, now);

            // The place is counted from the plot's own first one, so it doesn't say which plot it is.
            Plugin.Log.Debug($"Garden: {(stands.Length == 0 ? "nothing to plant in" : stands)}.");
        }

        return gate.Settled(now) && now - standsSince >= Same;
    }

    // Which bed or flowerpot the player has as their target.
    private bool ReadTarget(DateTimeOffset now)
    {
        if (sight is null || Plugin.TargetManager.Target is not { } target)
        {
            return false;
        }

        var thing = (GameObject*)target.Address;
        BedMark? mark = thing->ObjectKind switch
        {
            // A patch's beds are things of their own, and a flowerpot is its only bed itself.
            ObjectKind.EventObj when !sight.Pots && thing->BaseId == BedThing => BedMark.Of(thing->GimmickId),
            ObjectKind.HousingEventObject when sight.Pots => new(plot, ((HousingObject*)thing)->HousingFurnitureIndex, 1),
            _ => null,
        };

        if (mark is not { } bed || bed.Plot != plot || !places.ContainsKey(bed.Slot))
        {
            return false;
        }

        sight.Open(bed.Slot, bed.Bed, now);
        return true;
    }

    // What the player has put into the planting window.
    private void ReadPicks(DateTimeOffset now)
    {
        var agent = AgentHousingPlant.Instance();
        if (agent == null || !agent->IsAgentActive())
        {
            return;
        }

        Crop? crop = null;
        uint soil = 0;
        foreach (var pick in agent->SelectedItems)
        {
            if (Crops.OfSeed(pick.ItemId) is { } seed)
            {
                crop = seed;
            }
            else if (pick.ItemId != 0)
            {
                soil = pick.ItemId;
            }
        }

        if (crop is not null && soil != 0)
        {
            sight!.Pick(crop, soil, now);
        }
    }

    private void ReadBags(DateTimeOffset now)
    {
        var inventory = InventoryManager.Instance();
        if (inventory == null)
        {
            return;
        }

        var has = new Dictionary<uint, int>();
        foreach (var type in Bags)
        {
            var bag = inventory->GetInventoryContainer(type);
            if (bag == null || !bag->IsLoaded)
            {
                return;
            }

            for (var i = 0; i < bag->Size; i++)
            {
                var slot = bag->GetInventorySlot(i);
                if (slot != null && slot->GetBaseItemId() is var id && Harvested.Contains(id))
                {
                    has[id] = has.GetValueOrDefault(id) + (int)slot->GetQuantity();
                }
            }
        }

        foreach (var (item, count) in has)
        {
            if (counted && count > bags.GetValueOrDefault(item))
            {
                sight!.Got(item, count - bags.GetValueOrDefault(item), now);
            }
        }

        bags.Clear();
        foreach (var (item, count) in has)
        {
            bags[item] = count;
        }

        counted = true;
    }

    private void OnLogMessage(ILogMessage message)
    {
        if (sight is null || Said(message.LogMessageId) is not { } said)
        {
            return;
        }

        // Where the target is still there it's this bed. Otherwise it's the last one.
        var now = plugin.GardenTime.Now;
        ReadTarget(now);
        ReadPicks(now);
        sight.Say(said, now);
        Plugin.Log.Debug($"Garden: {said}, {sight.Told(now)}.");
    }

    private static GardenSaid? Said(uint message) => message switch
    {
        4015 or 3448 => GardenSaid.Planted,
        4016 or 3449 => GardenSaid.Fertilized,
        4012 => GardenSaid.RefusedFertilizer,
        4017 or 3450 => GardenSaid.Tended,
        4018 or 4025 or 3452 or 3458 => GardenSaid.Removed,
        _ => null,
    };

    // A bed that's clicked says which crop is in it and how it does.
    private void OnWords(AddonEvent type, AddonArgs args)
    {
        try
        {
            var now = plugin.GardenTime.Now;
            var unit = (AtkUnitBase*)args.Addon.Address;
            if (sight is null || unit == null || !ReadTarget(now))
            {
                return;
            }

            var says = new List<string>();
            for (var i = 0; i < unit->AtkValuesCount; i++)
            {
                if (Shopping.GameReads.Text(unit->AtkValues[i]) is { Length: > 0 } text)
                {
                    says.Add(text);
                }
            }

            words ??= new(WordsOfBeds(), c => [plugin.Crops.Name(c), plugin.Crops.Names.Many(c)]);
            if (words.Read(string.Join('\n', says)) is var (look, crop))
            {
                news |= sight.Show(look, crop, now);
                Plugin.Log.Debug($"Garden: {sight.Told(now)} says {look}, {(crop is null ? "no crop it knows" : plugin.Crops.Name(crop))}.");
            }
        }
        catch (Exception ex)
        {
            if (!failed)
            {
                failed = true;
                Plugin.Log.Error($"Couldn't read what a garden bed says. {ex.GetType().Name}\n{ex.StackTrace}");
            }
        }
    }

    // The game puts names into some of them, so the longest piece without one counts.
    private static List<(string Words, BedLook Look)> WordsOfBeds()
    {
        List<(string, BedLook)> found = [];
        foreach (var sheet in Texts)
        {
            foreach (var row in Plugin.DataManager.Excel.GetSheet<RawRow>(name: sheet))
            {
                if (BedWords.LookOf(row.ReadStringColumn(0).ExtractText()) is { } look)
                {
                    var pieces = new List<string>();
                    foreach (var payload in row.ReadStringColumn(1))
                    {
                        if (payload.Type == ReadOnlySePayloadType.Text)
                        {
                            pieces.Add(System.Text.Encoding.UTF8.GetString(payload.Body.Span));
                        }
                    }

                    found.Add((pieces.MaxBy(p => p.Length) ?? string.Empty, look));
                }
            }
        }

        return found;
    }

    // What becomes of the patches of a home, with the plans that count on them.
    private sealed class Patches(Plugin plugin, Estate home) : IPatchStore
    {
        /// <inheritdoc/>
        public void Store(Planter planter) => plugin.CrossPlans.Store(home, planter);

        /// <inheritdoc/>
        public void PutBack(Planter planter) => plugin.CrossPlans.PutBack(home, planter);

        /// <inheritdoc/>
        public Planter? Swap(Planter old) => plugin.CrossPlans.Swap(home, old);
    }
}
