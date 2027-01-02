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

    // What a garden bed is in the game's tables (EObj). Its name is only a symbol.
    private const uint BedThing = 2003757;

    // "You cannot plant any more seeds. Perhaps it is time for a break.", and the same for harvests.
    private const uint NoMorePlanting = 4023;
    private const uint NoMoreHarvests = 4024;

    // How far from the patch its beds can still be reached.
    private const float Reach = 10f;

    // What stands there is believed once it has stayed the same for this long. While the player moves a patch, it's nowhere.
    private static readonly TimeSpan Same = TimeSpan.FromSeconds(5);

    // The windows that a bed can speak through.
    private static readonly string[] Speaks = ["Talk", "SelectString", "SelectIconString"];

    /// <summary>What the game writes about garden beds and about flowerpots.</summary>
    internal static readonly string[] Texts = ["custom/001/CmnDefHousingGardeningPlant_00151", "custom/003/HouFurPlantPot_00331"];

    // Something is missing, already done or not allowed.
    private static readonly HashSet<uint> Refuses = [3441, 3442, 3443, 3444, 3445, 3446, 3447, 3453, 4005, 4006, 4007, 4008, 4009, 4010, 4011, 4012, 4013, 4014, 4026];

    // Where a harvest lands. Shards and crystals have a place of their own.
    private static readonly InventoryType[] Bags = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4, InventoryType.Crystals];

    private static readonly HashSet<uint> Harvested = [.. Crops.All.SelectMany(c => new[] { c.Item, c.Seed })];

    private readonly Plugin plugin;
    private readonly PlaceReadGate gate = new();
    private readonly Dictionary<int, Vector3> places = [];
    private readonly Dictionary<uint, int> bags = [];

    // Which of a bed's numbers names its crop. Once that's known, it's known for every garden.
    private readonly CropNumber names = new();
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

    /// <summary>Gets when the game last said that it won't do something to a bed, and whether that's for the rest of the day.</summary>
    public (DateTimeOffset At, bool ForToday)? Refusal { get; private set; }

    /// <summary>Gets whether a patch or flowerpot belongs to the garden the player is at.</summary>
    /// <param name="planter">The patch or flowerpot.</param>
    public bool Has(Planter planter) => sight is not null && garden?.Planters.Contains(planter) == true && sight.Pots == (planter.Kind == PlanterKind.Flowerpot);

    /// <summary>Gets where a patch or flowerpot stands, or null when it doesn't stand here.</summary>
    /// <param name="planter">The patch or flowerpot.</param>
    public Vector3? PlaceOf(Planter planter) => Has(planter) && planter.Slot is { } slot && places.TryGetValue(slot, out var place) ? place : null;

    /// <summary>Gets the thing in the game that's a bed, or null when it isn't here or the game hasn't brought it yet.</summary>
    /// <param name="planter">The patch or flowerpot.</param>
    /// <param name="bed">The bed, from 1.</param>
    public GameObject* ThingOf(Planter planter, int bed)
    {
        if (!Has(planter) || planter.Slot is not { } slot)
        {
            return null;
        }

        foreach (var thing in Plugin.ObjectTable)
        {
            if (MarkOf((GameObject*)thing.Address) == new BedMark(plot, slot, bed))
            {
                return (GameObject*)thing.Address;
            }
        }

        return null;
    }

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
            foreach (var (patch, bed, look) in sight.TakeShown())
            {
                Plugin.Log.Debug($"Garden: bed {bed} of patch {patch} {(look switch { Core.Gardening.BedLook.Ready => "is ripe", Core.Gardening.BedLook.Wilting => "is wilting", _ => "was watered" })}, seen without a click.");
            }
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
        if ((pots ? (0, manager->FurnitureMemory.Length - 1) : YardBlocks.Of(home.District, home.Plot)) is not var (start, length))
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
        if (sight is null || Plugin.TargetManager.Target is not { } target || MarkOf((GameObject*)target.Address) is not { } bed || bed.Plot != plot || !places.ContainsKey(bed.Slot))
        {
            return false;
        }

        sight.Open(bed.Slot, bed.Bed, now);
        return true;
    }

    // A patch's beds are things of their own, and a flowerpot is its only bed itself.
    private BedMark? MarkOf(GameObject* thing) => thing->ObjectKind switch
    {
        ObjectKind.EventObj when sight is { Pots: false } && thing->BaseId == BedThing => BedMark.Of(thing->GimmickId),
        ObjectKind.HousingEventObject when sight is { Pots: true } => new(plot, ((HousingObject*)thing)->HousingFurnitureIndex, 1),
        _ => null,
    };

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
        if (message.LogMessageId is NoMorePlanting or NoMoreHarvests || Refuses.Contains(message.LogMessageId))
        {
            Refusal = (plugin.GardenTime.Now, message.LogMessageId is NoMorePlanting or NoMoreHarvests);
        }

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
