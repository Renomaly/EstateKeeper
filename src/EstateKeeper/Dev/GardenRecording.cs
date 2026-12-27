// Compiled only into Dev builds (Configuration=Dev). See EstateKeeper.csproj.
#if DEV_BUILD
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Estates;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Vector3 = System.Numerics.Vector3;

namespace EstateKeeper.Dev;

/// <summary>
/// "/estatedev garden": writes what the game does while the player gardens to the log, for the gardening tracker
/// (Renomaly, 2026-12-25). It only reads: the player does the gardening. It answers four questions: what the game keeps
/// about a bed nobody has clicked, which object a bed is, which messages and windows each action brings, and how the beds
/// are numbered round their patch.
/// </summary>
internal sealed unsafe class GardenRecording : IDisposable
{
    public const string Argument = "garden";

    private const string Tag = "[garden]";
    private const uint YardRows = 0x20000;
    private const uint IndoorRows = 0x30000;

    // How far from a patch or pot its beds can be.
    private const float Near = 6f;

    // The game's rows (HousingYardObject and HousingFurniture) of what can be planted in.
    private static readonly Dictionary<uint, string> Planters = new()
    {
        [0x20036] = "round patch",
        [0x20037] = "oblong patch",
        [0x20038] = "deluxe patch",
        [0x301BB] = "Riviera flowerpot",
        [0x301BC] = "Glade flowerpot",
        [0x301BD] = "Oasis flowerpot",
    };

    private readonly HousingCapture capture;
    private readonly Dictionary<ushort, string> states = [];
    private readonly Dictionary<string, string> objects = [];
    private DateTime next = DateTime.MinValue;
    private string planting = string.Empty;
    private string target = string.Empty;
    private bool counted;
    private bool on;

    public GardenRecording(HousingCapture capture)
    {
        this.capture = capture;
    }

    /// <summary>Turns the recording on or off and returns one line for the chat.</summary>
    public string Toggle()
    {
        if (on)
        {
            Stop();
            return "Garden recording is off. The log has it, on the lines with [garden] and [capture].";
        }

        on = true;
        next = DateTime.MinValue;
        states.Clear();
        objects.Clear();
        planting = target = string.Empty;
        counted = false;
        capture.Start();
        Plugin.Framework.Update += Tick;
        Plugin.ChatGui.LogMessage += OnLogMessage;
        Say("started");
        return "Garden recording is on. Garden as usual, then type the command again to stop.";
    }

    public void Dispose() => Stop();

    private void Stop()
    {
        if (!on)
        {
            return;
        }

        on = false;
        Plugin.Framework.Update -= Tick;
        Plugin.ChatGui.LogMessage -= OnLogMessage;
        capture.Stop();
        Say("stopped");
    }

    private void Tick(IFramework framework)
    {
        if (DateTime.UtcNow < next)
        {
            return;
        }

        next = DateTime.UtcNow.AddMilliseconds(250);
        try
        {
            ReadPlanters();
            ReadTarget();
            ReadPlanting();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, $"{Tag} stopped by an error");
            Stop();
        }
    }

    /// <summary>The patches and pots that stand here, what the game keeps about each, and the objects round them.</summary>
    private void ReadPlanters()
    {
        var housing = HousingManager.Instance();
        var manager = housing == null ? null : housing->GetFurnitureManager();
        if (manager == null)
        {
            return;
        }

        var planters = new List<Vector3>();
        var slots = new Dictionary<ushort, string>();
        foreach (var pointer in manager->ObjectManager.ObjectArray.Objects)
        {
            var piece = (HousingObject*)pointer.Value;
            if (piece == null)
            {
                continue;
            }

            var row = (piece->HousingObjectId.Type == HousingObjectType.YardObject ? YardRows : IndoorRows) | piece->HousingObjectId.EntryId;
            if (!Planters.TryGetValue(row, out var kind))
            {
                continue;
            }

            Vector3 place = piece->Position;
            planters.Add(place);
            slots[(ushort)piece->HousingFurnitureIndex] = kind;
            Changed(objects, $"planter {piece->HousingFurnitureIndex}", $"{kind}, piece {piece->HousingFurnitureIndex}, object {piece->ObjectIndex}, entity {piece->EntityId:X}, base {piece->BaseId}, place {Text(place)}, turned {piece->Rotation:0.00}, state {piece->EventState}, plot {housing->GetCurrentPlot()}, {Distance(place)}");
        }

        // Eight sets of numbers for one piece, as many as a deluxe patch has beds. What each number says isn't known.
        var kept = 0;
        foreach (var (key, data) in manager->ObjectManager.DataMap)
        {
            kept++;
            var sets = new List<string>();
            foreach (var set in data.ValueSets)
            {
                sets.Add($"{set.Value1}/{set.Value2}/{set.Value3}/{set.Value4}/{set.Value5}");
            }

            var line = string.Join(" ", sets);
            if (states.TryGetValue(key, out var before) && before == line)
            {
                continue;
            }

            Say($"kept for {key} ({slots.GetValueOrDefault(key, "another piece")}): {line}{(before is null ? string.Empty : $", was {before}")}");
            states[key] = line;
        }

        if (!counted)
        {
            counted = true;
            Say($"the game keeps numbers for {kept} pieces; {planters.Count} patches and pots stand here");
        }

        foreach (var near in Plugin.ObjectTable)
        {
            if (IsPlayerOrPet(near) || !planters.Any(p => Vector3.Distance(p, near.Position) <= Near))
            {
                continue;
            }

            Changed(objects, $"object {near.GameObjectId:X}", Describe(near));
        }
    }

    private void ReadTarget()
    {
        var line = Plugin.TargetManager.Target is { } now && !IsPlayerOrPet(now) ? Describe(now) : string.Empty;
        if (line == target)
        {
            return;
        }

        target = line;
        Say(line.Length == 0 ? "target: none" : $"target: {line}, {Distance(Plugin.TargetManager.Target!.Position)}");
    }

    private void ReadPlanting()
    {
        var agent = AgentHousingPlant.Instance();
        if (agent == null)
        {
            return;
        }

        var picks = new List<string>();
        foreach (var pick in agent->SelectedItems)
        {
            picks.Add($"{pick.ItemId} in {pick.InventoryType} {pick.InventorySlot}");
        }

        var line = $"planting window: open {agent->IsAgentActive()}, state {agent->State}, plot type {agent->PlotType}, asks {agent->ConfirmationAddonId}, menu {agent->ContextAddonId}, can pick {agent->SelectableItemCount}, picked {string.Join(" and ", picks)}";
        if (line != planting)
        {
            planting = line;
            Say(line);
        }
    }

    // Where the character stood when the game answered, for how close a bed needs to be.
    private void OnLogMessage(ILogMessage message)
    {
        if (message.LogMessageId is (>= 3405 and <= 3407) or (>= 3441 and <= 3458) or (>= 4001 and <= 4026))
        {
            Say($"message {message.LogMessageId}, target {(Plugin.TargetManager.Target is { } bed && !IsPlayerOrPet(bed) ? $"{bed.GameObjectId:X}, {Distance(bed.Position)}" : "none")}");
        }
    }

    private static void Changed(Dictionary<string, string> known, string key, string line)
    {
        if (known.GetValueOrDefault(key) != line)
        {
            known[key] = line;
            Say(line);
        }
    }

    // Other people and what follows them are nobody's business here.
    private static bool IsPlayerOrPet(IGameObject thing) =>
        ((GameObject*)thing.Address)->ObjectKind is not (ObjectKind.EventObj or ObjectKind.AreaObject or ObjectKind.HousingEventObject or ObjectKind.ReactionEventObject);

    private static string Describe(IGameObject thing)
    {
        var raw = (GameObject*)thing.Address;
        var piece = raw->ObjectKind == ObjectKind.HousingEventObject ? $", piece {((HousingObject*)raw)->HousingFurnitureIndex}" : string.Empty;
        return $"{raw->ObjectKind} \"{thing.Name.TextValue}\", id {thing.GameObjectId:X}, base {raw->BaseId}, owner {raw->OwnerId:X}, layout {raw->LayoutId:X}, gimmick {raw->GimmickId:X}, event {raw->EventId.Id:X}, place {Text(thing.Position)}, turned {thing.Rotation:0.00}, state {raw->EventState}{piece}";
    }

    private static string Distance(Vector3 place) =>
        Plugin.ObjectTable.LocalPlayer is { } me ? $"{Vector3.Distance(me.Position, place):0.0} yalms away" : "no character";

    private static string Text(Vector3 place) => $"{place.X:0.00} {place.Y:0.00} {place.Z:0.00}";

    private static void Say(string line) => Plugin.Log.Information($"{Tag} {line}");
}
#endif
