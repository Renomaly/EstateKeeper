using Dalamud.Game.Addon.Events;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Chat;
using Dalamud.Interface.ImGuiNotification;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EstateKeeper;

/// <summary>A placard the current character looked at.</summary>
/// <param name="Info">What the placard showed.</param>
/// <param name="CharacterId">The character who opened it.</param>
/// <param name="World">The world the plot is on.</param>
/// <param name="SeenAt">When it was read.</param>
internal sealed record SeenPlacard(PlacardInfo Info, ulong CharacterId, string World, DateTimeOffset SeenAt)
{
    /// <summary>Gets or sets a value indicating whether the game said this character has already entered this cycle.</summary>
    public bool AlreadyEntered { get; set; }
}

/// <summary>
/// Reads the plot details whenever a "For Sale" placard is opened, so the entry can be
/// recorded in one click. Also notices the game's "one entry per lottery period" message.
/// </summary>
internal sealed unsafe class PlacardWatcher : IDisposable
{
    private const string PlacardAddon = "HousingSignBoard";

    // "You may only submit one lottery entry per lottery period."
    private const uint AlreadyEnteredMessage = 6099;

    private readonly Plugin plugin;

    // The click handlers on the placard's address line (Renomaly, 2026-12-11: click the address to copy it).
    private readonly List<IAddonEventHandle> addressEvents = [];
    private string? pendingClipboard;

    public PlacardWatcher(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.PluginInterface.UiBuilder.Draw += FlushClipboard;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, PlacardAddon, OnPlacardChanged);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRequestedUpdate, PlacardAddon, OnPlacardChanged);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, PlacardAddon, OnPlacardClosing);
        Plugin.ChatGui.LogMessage += OnLogMessage;
    }

    /// <summary>Raised when a placard's details have loaded. The vector is the screen point just right of the placard window.</summary>
    public event Action<SeenPlacard, System.Numerics.Vector2>? PlacardRead;

    /// <summary>Raised when the placard window closes.</summary>
    public event Action? PlacardClosed;

    /// <summary>Gets the last placard read this session, if any.</summary>
    public SeenPlacard? Last { get; private set; }

    /// <summary>Forgets the last placard, after it was recorded or dismissed.</summary>
    public void Clear() => Last = null;

    public void Dispose()
    {
        RemoveAddressEvents();
        Plugin.PluginInterface.UiBuilder.Draw -= FlushClipboard;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostRefresh, PlacardAddon, OnPlacardChanged);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostRequestedUpdate, PlacardAddon, OnPlacardChanged);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreFinalize, PlacardAddon, OnPlacardClosing);
        Plugin.ChatGui.LogMessage -= OnLogMessage;
    }

    // Whether this opening of the placard has been announced (PlacardRead). Reset when it closes, so reopening the same
    // placard offers the watch card again.
    private bool announced;

    private void OnPlacardClosing(AddonEvent type, AddonArgs args)
    {
        announced = false;
        RemoveAddressEvents();
        PlacardClosed?.Invoke();
    }

    /// <summary>The clipboard is set from the draw thread, where ImGui is ready.</summary>
    private void FlushClipboard()
    {
        if (pendingClipboard is { } text)
        {
            pendingClipboard = null;
            Dalamud.Bindings.ImGui.ImGui.SetClipboardText(text);
        }
    }

    private void RemoveAddressEvents()
    {
        foreach (var handle in addressEvents)
        {
            Plugin.AddonEventManager.RemoveEvent(handle);
        }

        addressEvents.Clear();
    }

    /// <summary>Makes the placard's "Plot 33, 9th Ward, The Lavender Beds" line clickable: a click copies the address.</summary>
    private void MakeAddressClickable(AtkUnitBase* unit, SeenPlacard seen)
    {
        RemoveAddressEvents();
        var node = FindAddressNode(&unit->UldManager, 0);
        if (node == null)
        {
            return;
        }

        node->NodeFlags |= NodeFlags.EmitsEvents | NodeFlags.RespondToMouse | NodeFlags.HasCollision;
        var addon = (nint)unit;
        var target = (nint)node;
        var address = TravelAddress.Copyable(seen.Info.District, seen.Info.Ward, seen.Info.Plot);
        void Add(AddonEventType kind, Action action)
        {
            if (Plugin.AddonEventManager.AddEvent(addon, target, kind, (_, _) => action()) is { } handle)
            {
                addressEvents.Add(handle);
            }
        }

        Add(AddonEventType.MouseOver, () => Plugin.AddonEventManager.SetCursor(AddonCursorType.Clickable));
        Add(AddonEventType.MouseOut, () => Plugin.AddonEventManager.ResetCursor());
        Add(AddonEventType.MouseClick, () =>
        {
            pendingClipboard = address;
            Plugin.NotificationManager.AddNotification(new Notification
            {
                Title = "EstateKeeper",
                Content = $"Copied {address}",
                Type = NotificationType.Success,
            });
        });
    }

    private static AtkResNode* FindAddressNode(AtkUldManager* manager, int depth)
    {
        if (manager == null || depth > 4)
        {
            return null;
        }

        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !node->IsVisible())
            {
                continue;
            }

            if (node->Type == NodeType.Text)
            {
                var text = ((AtkTextNode*)node)->NodeText.ToString();
                if (text.Contains("Plot", StringComparison.Ordinal) && text.Contains("Ward", StringComparison.Ordinal))
                {
                    return node;
                }
            }
            else if ((ushort)node->Type >= 1000 && ((AtkComponentNode*)node)->Component != null)
            {
                var found = FindAddressNode(&((AtkComponentNode*)node)->Component->UldManager, depth + 1);
                if (found != null)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private void OnPlacardChanged(AddonEvent type, AddonArgs args)
    {
        if (args.Addon.Address == nint.Zero || !Plugin.PlayerState.IsLoaded)
        {
            return;
        }

        var unit = (AtkUnitBase*)args.Addon.Address;
        var lines = new List<string>();
        CollectText(&unit->UldManager, lines, 0);
        var info = PlacardReader.Parse(lines);
        if (info is null)
        {
            return;
        }

        var characterId = Plugin.PlayerState.ContentId;
        if (Last is { } last && last.Info == info && last.CharacterId == characterId)
        {
            if (addressEvents.Count == 0)
            {
                MakeAddressClickable(unit, last);
            }

            if (!announced)
            {
                announced = true;
                var w = unit->RootNode != null ? unit->RootNode->Width * unit->Scale : 0f;
                PlacardRead?.Invoke(last, new System.Numerics.Vector2(unit->X + w + 8, unit->Y));
            }

            return;
        }

        var world = Plugin.ObjectTable.LocalPlayer is { } player && player.CurrentWorld.IsValid
            ? player.CurrentWorld.Value.Name.ToString()
            : plugin.Store.Characters.Find(characterId)?.HomeWorldName ?? string.Empty;
        Last = new SeenPlacard(info, characterId, world, DateTimeOffset.UtcNow);
        Plugin.Log.Debug($"Read placard: {info.Label}, {info.Size}, {info.Price} gil");
        MakeAddressClickable(unit, Last);

        var width = unit->RootNode != null ? unit->RootNode->Width * unit->Scale : 0f;
        announced = true;
        PlacardRead?.Invoke(Last, new System.Numerics.Vector2(unit->X + width + 8, unit->Y));
    }

    private void OnLogMessage(ILogMessage message)
    {
        if (message.LogMessageId != AlreadyEnteredMessage || Last is not { } last || last.CharacterId != Plugin.PlayerState.ContentId)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (plugin.Store.Clock.StateAt(now).Phase != LotteryPhase.Entry
            || plugin.Store.Entries.InCycle(now).Any(e => e.CharacterId == last.CharacterId))
        {
            return;
        }

        if (!last.AlreadyEntered)
        {
            last.AlreadyEntered = true;
            var target = Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.Lottery);
            plugin.Toasts.Add(new Windows.AlertToast(
                Windows.AlertTone.Deadline,
                Dalamud.Interface.FontAwesomeIcon.ExclamationTriangle,
                "Placard",
                "Already entered this lottery",
                $"This character has already entered this cycle. Was it Ward {last.Info.Ward} · Plot {last.Info.Plot}? Record it in one click.",
                target)
            {
                Buttons = [new Windows.AlertButton("Record it", () => plugin.OpenAt(target), Primary: true, Closes: false), new Windows.AlertButton("Not now", () => { })],
                Duration = TimeSpan.FromSeconds(20),
            });
        }
    }

    private static void CollectText(AtkUldManager* manager, List<string> lines, int depth)
    {
        if (manager == null || depth > 4)
        {
            return;
        }

        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !node->IsVisible())
            {
                continue;
            }

            if (node->Type == NodeType.Text)
            {
                lines.Add(((AtkTextNode*)node)->NodeText.ToString());
            }
            else if ((ushort)node->Type >= 1000 && ((AtkComponentNode*)node)->Component != null)
            {
                CollectText(&((AtkComponentNode*)node)->Component->UldManager, lines, depth + 1);
            }
        }
    }
}
