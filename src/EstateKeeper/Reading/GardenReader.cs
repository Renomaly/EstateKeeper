using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Chat;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EstateKeeper.Reading;

/// <summary>Reads what the running game shows of a garden.</summary>
internal sealed unsafe class GardenReader : IGardenGame
{
    // What a garden bed is in the game's tables (EObj). Its name is only a symbol.
    private const uint BedThing = 2003757;

    // The windows that a bed can speak through.
    private static readonly string[] Windows = ["Talk", "SelectString", "SelectIconString"];

    public GardenReader()
    {
        Plugin.ChatGui.LogMessage += OnLogMessage;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, Windows, OnWords);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, Windows, OnWords);
    }

    /// <inheritdoc/>
    public event Action<uint>? Said;

    /// <inheritdoc/>
    public event Action<Func<IReadOnlyList<string>?>>? Speaks;

    /// <inheritdoc/>
    public GardenThing? Target => Plugin.TargetManager.Target is { } target ? Of((GameObject*)target.Address) : null;

    /// <inheritdoc/>
    public IReadOnlyList<uint>? Picks
    {
        get
        {
            var agent = AgentHousingPlant.Instance();
            if (agent == null || !agent->IsAgentActive())
            {
                return null;
            }

            List<uint> picks = [];
            foreach (var pick in agent->SelectedItems)
            {
                picks.Add(pick.ItemId);
            }

            return picks;
        }
    }

    /// <summary>Gets what something in the game is to a gardener.</summary>
    /// <param name="thing">The thing.</param>
    internal static GardenThing Of(GameObject* thing) => thing->ObjectKind switch
    {
        ObjectKind.EventObj when thing->BaseId == BedThing => new(ThingKind.Bed, thing->GimmickId, 0),
        ObjectKind.HousingEventObject => new(ThingKind.Piece, 0, ((HousingObject*)thing)->HousingFurnitureIndex),
        _ => default,
    };

    public void Dispose()
    {
        Plugin.ChatGui.LogMessage -= OnLogMessage;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, Windows, OnWords);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostRefresh, Windows, OnWords);
    }

    private static IReadOnlyList<string>? WordsIn(nint window)
    {
        var unit = (AtkUnitBase*)window;
        if (unit == null)
        {
            return null;
        }

        var says = new List<string>();
        for (var i = 0; i < unit->AtkValuesCount; i++)
        {
            if (Shopping.GameReads.Text(unit->AtkValues[i]) is { Length: > 0 } text)
            {
                says.Add(text);
            }
        }

        return says;
    }

    private void OnLogMessage(ILogMessage message) => Said?.Invoke(message.LogMessageId);

    private void OnWords(AddonEvent type, AddonArgs args)
    {
        nint window = args.Addon.Address;
        Speaks?.Invoke(() => WordsIn(window));
    }
}
