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

    // The address that a click on the placard's address line copies (Renomaly, 2026-12-11), while the placard is open.
    private string? placardAddress;

    public PlacardWatcher(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.PluginInterface.UiBuilder.Draw += DrawAddressLink;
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
        Plugin.PluginInterface.UiBuilder.Draw -= DrawAddressLink;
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
        placardAddress = null;
        PlacardClosed?.Invoke();
    }

    /// <summary>
    /// Makes the placard's "Plot 33, 9th Ward, The Lavender Beds" line a copy link: an invisible ImGui window over the
    /// line shows a hand cursor and copies the address on click. ImGui sits above the game's windows, so this works
    /// without the game passing mouse events to the text.
    /// </summary>
    private void DrawAddressLink()
    {
        if (placardAddress is not { } address)
        {
            return;
        }

        var addon = Plugin.GameGui.GetAddonByName(PlacardAddon);
        if (addon.Address == nint.Zero)
        {
            return;
        }

        var unit = (AtkUnitBase*)addon.Address;
        if (!unit->IsVisible)
        {
            return;
        }

        var node = FindAddressNode(&unit->UldManager, 0);
        if (node == null)
        {
            return;
        }

        // The line's text, not the whole text box, is the link.
        var text = (AtkTextNode*)node;
        ushort textWidth = 0, textHeight = 0;
        text->GetTextDrawSize(&textWidth, &textHeight);
        var scale = node->ScaleX * unit->Scale;
        var size = new System.Numerics.Vector2(
            (textWidth > 0 ? textWidth : node->Width) * scale,
            (textHeight > 0 ? textHeight : node->Height) * scale);
        if (size.X < 1 || size.Y < 1)
        {
            return;
        }

        var pos = new System.Numerics.Vector2(node->ScreenX, node->ScreenY);
        Dalamud.Bindings.ImGui.ImGui.SetNextWindowPos(pos);
        Dalamud.Bindings.ImGui.ImGui.SetNextWindowSize(size);
        using var padding = Dalamud.Interface.Utility.Raii.ImRaii.PushStyle(Dalamud.Bindings.ImGui.ImGuiStyleVar.WindowPadding, System.Numerics.Vector2.Zero)
            .Push(Dalamud.Bindings.ImGui.ImGuiStyleVar.WindowMinSize, System.Numerics.Vector2.One)
            .Push(Dalamud.Bindings.ImGui.ImGuiStyleVar.WindowBorderSize, 0f);
        const Dalamud.Bindings.ImGui.ImGuiWindowFlags flags = Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoDecoration
            | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoBackground
            | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoSavedSettings
            | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoFocusOnAppearing
            | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoNav
            | Dalamud.Bindings.ImGui.ImGuiWindowFlags.NoMove;
        if (Dalamud.Bindings.ImGui.ImGui.Begin("##estatekeeper-placard-address", flags))
        {
            if (Dalamud.Bindings.ImGui.ImGui.InvisibleButton("##copy-address", size))
            {
                Dalamud.Bindings.ImGui.ImGui.SetClipboardText(address);
                Plugin.NotificationManager.AddNotification(new Notification
                {
                    Title = "EstateKeeper",
                    Content = $"Copied {address}",
                    Type = NotificationType.Success,
                });
            }

            if (Dalamud.Bindings.ImGui.ImGui.IsItemHovered())
            {
                Dalamud.Bindings.ImGui.ImGui.SetMouseCursor(Dalamud.Bindings.ImGui.ImGuiMouseCursor.Hand);
                Dalamud.Bindings.ImGui.ImGui.SetTooltip("Click to copy the address");
            }
        }

        Dalamud.Bindings.ImGui.ImGui.End();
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
            placardAddress = TravelAddress.Copyable(last.Info.District, last.Info.Ward, last.Info.Plot);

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
        placardAddress = TravelAddress.Copyable(info.District, info.Ward, info.Plot);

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
