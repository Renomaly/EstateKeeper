using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EstateKeeper;

/// <summary>
/// Test-only capture for building automatic entry recording. While it is on, it writes
/// the game windows that open and the system messages that appear to the local Dalamud
/// log (/xllog), so we can learn what a placard shows when you enter a lottery.
/// Nothing is saved or sent anywhere. Turn it on with "/estate capture".
/// </summary>
internal sealed unsafe class HousingCapture : IDisposable
{
    private const string Tag = "[capture]";

    // Windows whose text is dumped in full. Every other window only logs its name.
    private static readonly string[] Interesting = ["Housing", "Lottery", "Lotto", "Sign", "Placard", "SelectYesno", "SelectString", "SelectIconString", "Shop", "Talk"];

    // Only game system messages are logged. Player chat and combat lines never are.
    private static bool IsSystemMessage(XivChatType type) => (int)type is >= 57 and <= 72;

    public bool Enabled { get; private set; }

    public void Toggle()
    {
        if (Enabled)
        {
            Stop();
        }
        else
        {
            Start();
        }

        Plugin.ChatGui.Print(Enabled
            ? "Capture is on. Enter a lottery at a placard, then type /estate capture again to stop."
            : "Capture is off. Open /xllog and copy the lines that start with [capture].", "EstateKeeper");
    }

    public void Dispose() => Stop();

    /// <summary>Starts writing to the log, without a word in the chat. Does nothing when it's already on.</summary>
    internal void Start()
    {
        if (Enabled)
        {
            return;
        }

        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, OnAddonSetup);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, OnAddonRefresh);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRequestedUpdate, OnAddonRefresh);
        Plugin.ChatGui.ChatMessage += OnChatMessage;
        Plugin.ChatGui.LogMessage += OnLogMessage;
        Enabled = true;
        Plugin.Log.Information($"{Tag} started");
    }

    /// <summary>Stops writing to the log.</summary>
    internal void Stop()
    {
        if (!Enabled)
        {
            return;
        }

        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, OnAddonSetup);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostRefresh, OnAddonRefresh);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostRequestedUpdate, OnAddonRefresh);
        Plugin.ChatGui.ChatMessage -= OnChatMessage;
        Plugin.ChatGui.LogMessage -= OnLogMessage;
        Enabled = false;
        Plugin.Log.Information($"{Tag} stopped");
    }

    private static bool IsInteresting(string name) =>
        Interesting.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase));

    private void OnAddonSetup(AddonEvent type, AddonArgs args)
    {
        Describe("open", args);
        if (IsInteresting(args.AddonName))
        {
            // Placard details arrive from the server a moment after the window opens.
            var name = args.AddonName;
            Plugin.Framework.RunOnTick(() => DescribeByName("after 1s", name), delayTicks: 60);
        }
    }

    private void DescribeByName(string what, string name)
    {
        if (!Enabled)
        {
            return;
        }

        var addon = Plugin.GameGui.GetAddonByName(name);
        if (addon.Address == nint.Zero)
        {
            Plugin.Log.Information($"{Tag} window {what}: {name} already closed");
            return;
        }

        Plugin.Log.Information($"{Tag} window {what}: {name}");
        DumpUnit((AtkUnitBase*)addon.Address);
    }

    private void OnAddonRefresh(AddonEvent type, AddonArgs args)
    {
        if (IsInteresting(args.AddonName))
        {
            Describe("refresh", args);
        }
    }

    private static void Describe(string what, AddonArgs args)
    {
        Plugin.Log.Information($"{Tag} window {what}: {args.AddonName}");
        if (!IsInteresting(args.AddonName) || args.Addon.Address == nint.Zero)
        {
            return;
        }

        DumpUnit((AtkUnitBase*)args.Addon.Address);
    }

    private static void DumpUnit(AtkUnitBase* unit)
    {
        for (var i = 0; i < unit->AtkValuesCount; i++)
        {
            var value = unit->AtkValues[i];
            var text = value.Type switch
            {
                AtkValueType.Int => value.Int.ToString(),
                AtkValueType.UInt => value.UInt.ToString(),
                AtkValueType.Bool => value.Byte != 0 ? "true" : "false",
                AtkValueType.String or
                AtkValueType.ManagedString or
                AtkValueType.ConstString => value.String.ToString(),
                _ => null,
            };
            if (!string.IsNullOrEmpty(text))
            {
                Plugin.Log.Information($"{Tag}   value {i}: {text}");
            }
        }

        DumpText(&unit->UldManager, 0);
    }

    private static void DumpText(AtkUldManager* manager, int depth)
    {
        if (manager == null || depth > 4)
        {
            return;
        }

        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null)
            {
                continue;
            }

            if (node->Type == NodeType.Text)
            {
                var text = ((AtkTextNode*)node)->NodeText.ToString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    var hidden = node->IsVisible() ? string.Empty : " (hidden)";
                    Plugin.Log.Information($"{Tag}   text d{depth} #{node->NodeId}{hidden}: {text}");
                }
            }
            else if ((ushort)node->Type >= 1000)
            {
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null)
                {
                    DumpText(&component->UldManager, depth + 1);
                }
            }
        }
    }

    private void OnChatMessage(IHandleableChatMessage message)
    {
        if (IsSystemMessage(message.LogKind))
        {
            Plugin.Log.Information($"{Tag} chat {(int)message.LogKind} {message.LogKind}: {message.Message.TextValue}");
        }
    }

    // Numbers only: a message's words can name another player.
    private void OnLogMessage(ILogMessage message)
    {
        var numbers = new List<string>();
        for (var i = 0; i < message.ParameterCount; i++)
        {
            numbers.Add(message.TryGetIntParameter(i, out var number) ? number.ToString() : "text");
        }

        Plugin.Log.Information($"{Tag} log message id {message.LogMessageId}{(numbers.Count == 0 ? string.Empty : $" ({string.Join(", ", numbers)})")}");
    }
}
