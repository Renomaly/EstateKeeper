using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Chat;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look.Props;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Windows;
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

    // The owned house on the open placard, which the quiet bookmark beside the address adds to the Directory.
    private (string World, ResidentialDistrict District, int Ward, int Plot)? placardHouse;

    // What the game last sent for a placard: its house id and the estate's name, owner and type.
    private SignboardDetails? signboard;
    private bool signboardNew;

    private long nextAddressScan;

    private delegate void ReadSignboardDelegate(nint agent, nint packet);

    private readonly Dalamud.Hooking.Hook<ReadSignboardDelegate>? readSignboardHook;

    private sealed record SignboardDetails(ulong HouseId, string Name, string Owner, byte EstateType);

    public PlacardWatcher(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.PluginInterface.UiBuilder.Draw += DrawAddressLink;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, PlacardAddon, OnPlacardChanged);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRequestedUpdate, PlacardAddon, OnPlacardChanged);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, PlacardAddon, OnPlacardClosing);
        Plugin.ChatGui.LogMessage += OnLogMessage;
        Plugin.ChatGui.ChatMessage += OnChatMessage;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, "SelectYesno", OnYesNo);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, "SelectYesNoTextScroll", OnDepositPrompt);

        // Optional: the estate's name for "Add to Address Book". Without it the house is named after its address.
        try
        {
            var address = (nint)FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentHousingSignboard.MemberFunctionPointers.ReadPacket;
            if (address != nint.Zero)
            {
                readSignboardHook = Plugin.GameInterop.HookFromAddress<ReadSignboardDelegate>(address, OnReadSignboard);
                readSignboardHook.Enable();
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't read placard names; Address Book houses from placards are named by address.");
        }
    }

    private void OnReadSignboard(nint agent, nint packet)
    {
        try
        {
            if (packet != nint.Zero)
            {
                signboard = new SignboardDetails(
                    (ulong)System.Runtime.InteropServices.Marshal.ReadInt64(packet),
                    ReadText(packet + 0x17, 21),
                    ReadText(packet + 0xEF, 31),
                    System.Runtime.InteropServices.Marshal.ReadByte(packet + 0x16));
                signboardNew = true;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't read the placard's details.");
        }

        readSignboardHook!.Original(agent, packet);
    }

    private static string ReadText(nint at, int max)
    {
        var bytes = new byte[max];
        System.Runtime.InteropServices.Marshal.Copy(at, bytes, 0, max);
        var end = Array.IndexOf(bytes, (byte)0);
        return System.Text.Encoding.UTF8.GetString(bytes, 0, end < 0 ? max : end).Trim();
    }

    /// <summary>Raised when a placard's details have loaded. The vector is the screen point just right of the placard window.</summary>
    public event Action<SeenPlacard, Vector2>? PlacardRead;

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
        Plugin.ChatGui.ChatMessage -= OnChatMessage;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, "SelectYesno", OnYesNo);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, "SelectYesNoTextScroll", OnDepositPrompt);
        readSignboardHook?.Dispose();
    }

    // Whether this opening of the placard has been announced (PlacardRead). Reset when it closes, so reopening the same
    // placard offers the watch card again.
    private bool announced;

    private void OnPlacardClosing(AddonEvent type, AddonArgs args) => Closed();

    /// <summary>Handles the placard closing.</summary>
    internal void Closed()
    {
        announced = false;
        placardAddress = null;
        placardHouse = null;
        PlacardClosed?.Invoke();
    }

    /// <summary>
    /// Makes the placard's "Plot 33, 9th Ward, The Lavender Beds" line a copy link: an invisible ImGui window over the
    /// line shows a hand cursor and copies the address on click. ImGui sits above the game's windows, so this works
    /// without the game passing mouse events to the text.
    /// </summary>
    private void DrawAddressLink()
    {
        if (signboardNew)
        {
            signboardNew = false;
            if (signboard is { } sign && Core.Estates.HouseAddress.Decode(sign.HouseId) is { } place)
            {
                TakeName(OwnedPlacardWorld((place.District, place.Ward, place.Plot)), place, sign.Name);
            }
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

        // An owned house's Estate Profile may not raise the events a for-sale placard does, so its address is also
        // read here, a few times a second, until found.
        if (placardAddress is null && Environment.TickCount64 >= nextAddressScan)
        {
            nextAddressScan = Environment.TickCount64 + 300;
            var lines = new List<string>();
            CollectText(&unit->UldManager, lines, 0);
            if (PlacardReader.Parse(lines) is null && PlacardReader.ParseAddress(lines) is { } owned)
            {
                placardAddress = TravelAddress.Copyable(owned.District, owned.Ward, owned.Plot);
                placardHouse = (OwnedPlacardWorld(owned), owned.District, owned.Ward, owned.Plot);
            }
        }

        if (placardAddress is not { } address)
        {
            return;
        }

        // The game keeps the for-sale page and the owned one, hides one of them, and leaves the hidden one's text as it was.
        var node = FindAddressNode(&unit->UldManager, 0, shown: true);
        if (node == null)
        {
            node = FindAddressNode(&unit->UldManager, 0, shown: false);
        }

        if (node == null)
        {
            return;
        }

        // The line's text is the link, not its box: a box can be much wider, with the text at its right end.
        var text = (AtkTextNode*)node;
        ushort textWidth = 0, textHeight = 0;
        text->GetTextDrawSize(&textWidth, &textHeight);
        var box = new Vector2(node->Width, node->Height);
        var drawn = new Vector2(textWidth > 0 ? textWidth : box.X, textHeight > 0 ? textHeight : box.Y);
        var scale = node->ScaleX * unit->Scale;
        var size = drawn * scale;
        if (size.X < 1 || size.Y < 1)
        {
            return;
        }

        // The game counts from the corner of its own window, and ImGui from the desktop's when windows may leave the game's.
        var alignment = (int)text->AlignmentType;
        var pos = ImGuiHelpers.MainViewport.Pos + new Vector2(node->ScreenX, node->ScreenY) + (TextInBox.Start(alignment, box, drawn) * scale);
        var house = placardHouse;
        var mark = size.Y;
        var gap = size.Y * 0.4f;
        using var look = Theme.Push();
        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(house is null ? size : size + new Vector2(gap + mark, 0));
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero)
            .Push(ImGuiStyleVar.WindowMinSize, Vector2.One)
            .Push(ImGuiStyleVar.WindowRounding, 0f);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration
            | ImGuiWindowFlags.NoBackground
            | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoNav
            | ImGuiWindowFlags.NoMove;
        if (ImGui.Begin("##estatekeeper-placard-address", flags))
        {
            // Its tooltips have the same space around their words as in EstateKeeper's windows.
            using var content = Theme.PushContent();
            if (ImGui.InvisibleButton("##copy-address", size))
            {
                ImGui.SetClipboardText(address);
                Notify($"Copied {address}");
            }

#if QA_BUILD
            Qa.QaProbe.MarkItem("placard.address", $"alignment {alignment}, box {box.X:0} by {box.Y:0}");
#endif
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip("Click to copy the address");
            }

            if (house is { } h)
            {
                ImGui.SameLine(0, gap);
                DrawDirectoryMark(h, mark);
            }
        }

        ImGui.End();
    }

    /// <summary>
    /// A small, faint bookmark beside the placard's address (Renomaly, 2026-12-12: "doesn't stand out"). Click adds the
    /// house to the Directory, or takes it out again; it's filled in once saved.
    /// </summary>
    private void DrawDirectoryMark((string World, ResidentialDistrict District, int Ward, int Plot) h, float size)
    {
        var data = plugin.Store.Data;
        var saved = Core.Estates.DirectoryBook.Find(data, h.World, h.District, h.Ward, h.Plot);
        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##directory-mark", new Vector2(size));
#if QA_BUILD
        Qa.TestHook.Press("placard.bookmark", ref clicked, saved is not null);
#endif
        var hovered = ImGui.IsItemHovered();
        var icon = FontAwesomeIcon.Bookmark.ToIconString();
        var colour = saved is not null || hovered ? Theme.Text : Theme.Faint;
        var iconSize = size * 0.78f;
        var font = UiBuilder.IconFont;
        var draw = ImGui.GetWindowDrawList();
        if (saved is null)
        {
            // An outline, drawn as a bookmark shape so it reads as "not saved yet" without the regular icon font.
            var w = iconSize * 0.62f;
            var left = at.X + ((size - w) / 2);
            var top = at.Y + ((size - iconSize) / 2);
            var c = ImGui.GetColorU32(colour);
            draw.AddLine(new(left, top), new(left + w, top), c, 1.4f);
            draw.AddLine(new(left, top), new(left, top + iconSize), c, 1.4f);
            draw.AddLine(new(left + w, top), new(left + w, top + iconSize), c, 1.4f);
            draw.AddLine(new(left, top + iconSize), new(left + (w / 2), top + (iconSize * 0.72f)), c, 1.4f);
            draw.AddLine(new(left + w, top + iconSize), new(left + (w / 2), top + (iconSize * 0.72f)), c, 1.4f);
        }
        else
        {
            draw.AddText(font, iconSize, at + new Vector2((size - (iconSize * 0.75f)) / 2, (size - iconSize) / 2), ImGui.GetColorU32(colour), icon);
        }

        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(saved is null ? "Add to Address Book" : $"In your Address Book as {saved.Name}. Click to remove it.");
        }

        if (!clicked)
        {
            return;
        }

        if (saved is not null)
        {
            Core.Estates.DirectoryBook.Remove(data, saved);
            plugin.Store.Save();
            Notify($"Removed {saved.Name} from your Address Book");
            return;
        }

        var house = new Core.Estates.DirectoryHouse
        {
            Name = PlacardHouseName(h),
            Group = Core.Estates.DirectoryGroup.Favourite,
            World = h.World,
            District = h.District,
            Ward = h.Ward,
            Plot = h.Plot,
            AddedAt = DateTimeOffset.UtcNow,
        };
        Core.Estates.DirectoryBook.Add(data, house);
        plugin.Store.Save();
        plugin.AnnounceAddressBookAdd(house);
    }

    private static void Notify(string text) => Plugin.NotificationManager.AddNotification(new Notification
    {
        Title = "EstateKeeper",
        Content = text,
        Type = NotificationType.Success,
    });

    /// <summary>Calls one of the player's homes what its placard does, unless they named it themselves.</summary>
    /// <param name="world">The world's name.</param>
    /// <param name="place">Where the placard stands.</param>
    /// <param name="name">The estate's name on it.</param>
    internal void TakeName(string world, Core.Estates.HouseAddress place, string name)
    {
        if (plugin.Store.Estates.ReadName(world, place, name) is not var (home, was))
        {
            return;
        }

        if (home.Nickname != was)
        {
            Core.Estates.DirectoryBook.Rename(plugin.Store.Data, home, was);
            Notify(was.Length > 0 ? $"{was} is called {home.Nickname} now, as on its placard" : $"Your home is called {home.Nickname} here too, as on its placard");
        }

        plugin.Store.Save();
    }

    /// <summary>The estate's own name from the placard, else its owner's, else its address.</summary>
    private string PlacardHouseName((string World, ResidentialDistrict District, int Ward, int Plot) h)
    {
        if (signboard is { } s && Core.Estates.HouseAddress.Decode(s.HouseId) is { } a && a.District == h.District && a.Ward == h.Ward && a.Plot == h.Plot)
        {
            if (s.Name.Length > 0)
            {
                return s.Name;
            }

            if (s.Owner.Length > 0)
            {
                return s.EstateType == 0 ? s.Owner : Core.Estates.DirectoryBook.FriendHouseName(s.Owner, false);
            }
        }

        return HousingInfo.ShortAddress(h.District, h.Ward, h.Plot);
    }

    /// <summary>Finds the text with the placard's address.</summary>
    /// <param name="manager">Where to look.</param>
    /// <param name="depth">How many parts deep that is.</param>
    /// <param name="shown">Whether nothing around the text may be hidden.</param>
    private static AtkResNode* FindAddressNode(AtkUldManager* manager, int depth, bool shown)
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
                if (text.Contains("Plot", StringComparison.Ordinal) && text.Contains("Ward", StringComparison.Ordinal) && (!shown || IsShown(node)))
                {
                    return node;
                }
            }
            else if ((ushort)node->Type >= 1000 && ((AtkComponentNode*)node)->Component != null)
            {
                var found = FindAddressNode(&((AtkComponentNode*)node)->Component->UldManager, depth + 1, shown);
                if (found != null)
                {
                    return found;
                }
            }
        }

        return null;
    }

    // Whether a node and everything it's part of are visible.
    private static bool IsShown(AtkResNode* node)
    {
        for (var steps = 0; node != null && steps < 32; steps++)
        {
            if (!node->IsVisible())
            {
                return false;
            }

            node = node->ParentNode;
        }

        return true;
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
        var width = unit->RootNode != null ? unit->RootNode->Width * unit->Scale : 0f;
        Read(lines, new Vector2(unit->X + width + 8, unit->Y));
    }

    /// <summary>Handles what an open placard says.</summary>
    /// <param name="lines">Its text.</param>
    /// <param name="beside">The screen point just right of it.</param>
    internal void Read(IReadOnlyList<string> lines, Vector2 beside)
    {
        var info = PlacardReader.Parse(lines);
        if (info is null)
        {
            // Not for sale: an owned house. Its address can be copied, and it can go in the Directory.
            if (PlacardReader.ParseAddress(lines) is { } owned)
            {
                placardAddress = TravelAddress.Copyable(owned.District, owned.Ward, owned.Plot);
                placardHouse = (OwnedPlacardWorld(owned), owned.District, owned.Ward, owned.Plot);
            }

            return;
        }

        placardHouse = null;

        var characterId = Plugin.PlayerState.ContentId;
        if (Last is { } last && last.Info == info && last.CharacterId == characterId)
        {
            placardAddress = TravelAddress.Copyable(last.Info.District, last.Info.Ward, last.Info.Plot);

            if (!announced)
            {
                announced = true;
                PlacardRead?.Invoke(last, beside);
            }

            return;
        }

        var world = Plugin.ObjectTable.LocalPlayer is { } player && player.CurrentWorld.IsValid
            ? player.CurrentWorld.Value.Name.ToString()
            : plugin.Store.Characters.Find(characterId)?.HomeWorldName ?? string.Empty;
        Last = new SeenPlacard(info, characterId, world, DateTimeOffset.UtcNow);
        Plugin.Log.Debug($"Read placard: {info.Label}, {info.Size}, {info.Price} gil");
        placardAddress = TravelAddress.Copyable(info.District, info.Ward, info.Plot);

        announced = true;
        PlacardRead?.Invoke(Last, beside);
    }

    /// <summary>The world an owned placard's house is on: from the game's house id when it matches, else where you are.</summary>
    private string OwnedPlacardWorld((ResidentialDistrict District, int Ward, int Plot) owned)
    {
        if (signboard is { } s && Core.Estates.HouseAddress.Decode(s.HouseId) is { WorldId: > 0 } a
            && a.District == owned.District && a.Ward == owned.Ward && a.Plot == owned.Plot && EstateTracker.WorldName(a.WorldId) is { Length: > 0 } name)
        {
            return name;
        }

        return Plugin.ObjectTable.LocalPlayer is { } player && player.CurrentWorld.IsValid
            ? player.CurrentWorld.Value.Name.ToString()
            : string.Empty;
    }

    /// <summary>
    /// Records an entry by itself when the game confirms it (Renomaly's capture, 2026-12-12): "You have submitted a lottery
    /// entry for plot 1, ward 6, Empyreum. Your lottery number is 5." The plot's size, price and buyers come from the
    /// placard just read; nothing is guessed if that placard isn't the same plot.
    /// </summary>
    private void OnChatMessage(IHandleableChatMessage message)
    {
        // The only two kinds it reads, so other lines cost nothing.
        if ((int)message.LogKind is var kind and (57 or 62))
        {
            Said(kind, message.Message.TextValue);
        }
    }

    /// <summary>Handles a line of the game's chat log.</summary>
    /// <param name="kind">Its log kind.</param>
    /// <param name="text">Its text.</param>
    internal void Said(int kind, string text)
    {
        // The refund's real amount follows log message 1258 as "You obtain N gil." The placard's price after the draw
        // can differ from the deposit paid (Renomaly's capture: 7,346,661 shown, 47,500,000 returned).
        if (kind == 62 && lastRefund is { } refund && DateTimeOffset.UtcNow - refund.At < TimeSpan.FromSeconds(10)
            && PlacardReader.ParseGilObtained(text) is { } gil
            && plugin.Store.Entries.Find(refund.Entry) is { } refunded)
        {
            refunded.Deposit = gil;
            plugin.Store.Save();
            lastRefund = null;
            return;
        }

        // Fallback when log message 1258 wasn't seen (QA on PR 68, 2026-12-21): exactly this entry's deposit came back
        // within two minutes of reading its plot's placard, after results were out.
        if (kind == 62 && lastRefund is null
            && Last is { } seen && seen.CharacterId == Plugin.PlayerState.ContentId && DateTimeOffset.UtcNow - seen.SeenAt < TimeSpan.FromMinutes(2)
            && PlacardReader.ParseGilObtained(text) is { } back
            && plugin.Store.Entries.RefundCandidate(seen.CharacterId, (seen.Info.District, seen.Info.Ward, seen.Info.Plot), DateTimeOffset.UtcNow) is { } match
            && match.Deposit == back && match.District == seen.Info.District && match.Ward == seen.Info.Ward && match.Plot == seen.Info.Plot)
        {
            RefundEntry(match, DateTimeOffset.UtcNow);
            lastRefund = null;
            return;
        }

        if (kind == 57 && PlacardReader.ParseDeedPurchased(text) is { } bought)
        {
            RecordClaimed(bought.District, bought.Ward, bought.Plot);
            return;
        }

        if (kind != 57 || PlacardReader.ParseEntrySubmitted(text) is not { } entered)
        {
            return;
        }

        try
        {
            RecordSubmitted(entered.District, entered.Ward, entered.Plot, entered.Number);
        }
        catch (InvalidOperationException ex)
        {
            Plugin.Log.Warning($"Couldn't record the lottery entry automatically: {ex.Message}");
        }
    }

    private void OnDepositReturned()
    {
        var now = DateTimeOffset.UtcNow;
        var ledger = plugin.Store.Entries;
        var characterId = Plugin.PlayerState.ContentId;
        var entry = lastLoss is { } loss && now - loss.At < TimeSpan.FromMinutes(10) ? ledger.Find(loss.Entry) : null;
        if (entry is not { Outcome: Core.Entries.EntryOutcome.Lost })
        {
            // A loss marked earlier (or by hand), or an entry whose result prompt EstateKeeper missed, whose deposit is
            // collected now: the entry at the placard just read, or the character's only deposit that can come back.
            var placard = Last is { } last && last.CharacterId == characterId && now - last.SeenAt < TimeSpan.FromMinutes(5)
                ? (last.Info.District, last.Info.Ward, last.Info.Plot)
                : ((ResidentialDistrict, int, int)?)null;
            entry = ledger.RefundCandidate(characterId, placard, now);
        }

        if (entry is not { Outcome: Core.Entries.EntryOutcome.Lost or Core.Entries.EntryOutcome.Entered })
        {
            Plugin.Log.Information("A lottery deposit came back, but EstateKeeper couldn't tell which entry; mark it collected on This cycle or under Past lotteries.");
            return;
        }

        RefundEntry(entry, now);
    }

    /// <summary>Marks an entry refunded (through Lost if it was still waiting) and says so.</summary>
    private void RefundEntry(Core.Entries.LotteryEntry entry, DateTimeOffset now)
    {
        plugin.Store.Entries.MarkRefunded(entry.Id);
        plugin.Store.Save();
        lastLoss = null;
        lastRefund = (entry.Id, now);
        plugin.Toasts.Add(new Windows.AlertToast(Windows.AlertTone.Info, FontAwesomeIcon.CheckCircle, "Lottery", "Deposit collected",
            $"Your deposit for Ward {entry.Ward}, Plot {entry.Plot} is back.", Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.Overview))
        {
            Prop = AlertProp.SavingsJar,
            District = entry.District,
        });
    }

    private void RecordSubmitted(ResidentialDistrict district, int ward, int plotNumber, int? number)
    {
        var now = DateTimeOffset.UtcNow;
        var characterId = Plugin.PlayerState.ContentId;
        var ledger = plugin.Store.Entries;
        if (ledger.InCycle(now).FirstOrDefault(e => e.CharacterId == characterId) is { } existing)
        {
            // Already recorded by hand: just keep the lottery number if it's the same plot.
            if (existing.District == district && existing.Ward == ward && existing.Plot == plotNumber && number is not null)
            {
                existing.LotteryNumber = number;
                plugin.Store.Save();
            }

            return;
        }

        if (Last is not { } last || last.CharacterId != characterId
            || last.Info.District != district || last.Info.Ward != ward || last.Info.Plot != plotNumber
            || now - last.SeenAt > TimeSpan.FromMinutes(30))
        {
            Plugin.Log.Information("Lottery entry confirmed, but the placard for it wasn't read; record it on This cycle.");
            return;
        }

        var entry = ledger.Add(new Core.Entries.LotteryEntry
        {
            CharacterId = characterId,
            World = last.World,
            District = district,
            Ward = ward,
            Plot = plotNumber,
            Size = last.Info.Size,
            Buyer = depositBuyer is { } chosen && now - chosen.At < TimeSpan.FromMinutes(5) ? chosen.Buyer : last.Info.DefaultBuyer,
            Deposit = last.Info.Price,
            LotteryNumber = number,
            Detected = true,
        }, now);
        depositBuyer = null;
        plugin.Store.Save();

        var target = Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.Overview);
        var buyer = entry.Buyer == BuyerType.FreeCompany ? "Free Company" : "Personal";
        plugin.Toasts.Add(new Windows.AlertToast(
            Windows.AlertTone.Info,
            FontAwesomeIcon.CheckCircle,
            "Lottery",
            "Entry recorded",
            $"Ward {ward}, Plot {plotNumber}, {buyer}{(number is { } n ? $", lottery number {n}" : string.Empty)}. EstateKeeper will track the deposit, results and refund.",
            target)
        {
            Buttons = [new Windows.AlertButton("Open House Hunt", () => plugin.OpenAt(target), Primary: true, Closes: false)],
            Prop = AlertProp.BallotBox,
            District = district,
            Number = number,
        });
    }

    // "You obtain N gil." right after collecting a losing deposit at the placard (log message 1258, Renomaly's capture).
    private const uint DepositReturnedMessage = 1258;

    /// <summary>The entry the placard just showed a result for, while its deposit may still come back.</summary>
    private (Guid Entry, DateTimeOffset At)? lastLoss;

    /// <summary>The entry just marked refunded, waiting for the "You obtain N gil." line with the real amount.</summary>
    private (Guid Entry, DateTimeOffset At)? lastRefund;

    /// <summary>Who the last lottery deposit prompt was for, and when: the entry is recorded for that buyer.</summary>
    private (BuyerType Buyer, DateTimeOffset At)? depositBuyer;

    /// <summary>
    /// The deposit prompt ("…enter the lottery for this personal plot?" or "free company plot") says which buyer the
    /// player picked under "Landowner Selection" on a plot open to both (Renomaly's capture, 2026-12-17).
    /// </summary>
    private void OnDepositPrompt(AddonEvent type, AddonArgs args)
    {
        try
        {
            var unit = (AtkUnitBase*)args.Addon.Address;
            if (unit == null || unit->AtkValuesCount == 0)
            {
                return;
            }

            var value = unit->AtkValues[0];
            if (value.Type is not (AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString))
            {
                return;
            }

            AskedToDeposit(value.String.ToString());
        }
        catch (InvalidOperationException ex)
        {
            Plugin.Log.Warning($"Couldn't read who the lottery entry is for: {ex.Message}");
        }
    }

    /// <summary>Handles the text of a deposit prompt.</summary>
    internal void AskedToDeposit(string text)
    {
        if (PlacardReader.ParseDepositBuyer(text) is { } buyer)
        {
            depositBuyer = (buyer, DateTimeOffset.UtcNow);
        }
    }

    /// <summary>
    /// Marks results by itself: after the draw, opening the plot's placard shows "The winning number is...1. May you have
    /// better luck in the future!" for an entry that lost (Renomaly's capture, 2026-12-12) and "The winning number is...4!
    /// Congratulations! You are the winner of this lottery. … ※Plot available until 1:59 a.m. 26/12/2026." for a win
    /// (2026-12-21). Only reads the prompt; it never answers it.
    /// </summary>
    private void OnYesNo(AddonEvent type, AddonArgs args)
    {
        try
        {
            var unit = (AtkUnitBase*)args.Addon.Address;
            if (unit == null || unit->AtkValuesCount == 0)
            {
                return;
            }

            var value = unit->AtkValues[0];
            if (value.Type is not (AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString))
            {
                return;
            }

            Asked(value.String.ToString());
        }
        catch (InvalidOperationException ex)
        {
            Plugin.Log.Warning($"Couldn't record the lottery result automatically: {ex.Message}");
        }
    }

    /// <summary>Handles the text of a yes or no prompt.</summary>
    internal void Asked(string text)
    {
        if (PlacardReader.ParsePurchaseBuyer(text) is { } buyer)
        {
            purchaseBuyer = (buyer, DateTimeOffset.UtcNow);
            return;
        }

        if (PlacardReader.ParseResult(text) is { } result)
        {
            RecordResult(result.WinningNumber, result.Won, PlacardReader.ParseClaimDeadline(text));
        }
    }

    private void RecordResult(int winning, bool? won, string? claimBy)
    {
        var now = DateTimeOffset.UtcNow;
        var characterId = Plugin.PlayerState.ContentId;
        if (Last is not { } last || last.CharacterId != characterId || now - last.SeenAt > TimeSpan.FromMinutes(5))
        {
            return;
        }

        var ledger = plugin.Store.Entries;
        var entry = ledger.AwaitingResult(characterId, last.Info.District, last.Info.Ward, last.Info.Plot, now);
        if (entry is null)
        {
            // A win for an entry EstateKeeper never saw (placed before it was installed, or on another PC): the game
            // only says "you are the winner" to the character who entered, so record the win from the placard.
            if (won == true)
            {
                RecordUnseenWin(last, winning, claimBy, now);
            }

            return;
        }

        // The wording says win or lose; failing that, the lottery number EstateKeeper saw at entry decides.
        var outcome = won ?? (entry.LotteryNumber is { } mine ? mine == winning : (bool?)null);
        if (outcome is not { } isWin)
        {
            return;
        }

        ledger.SetOutcome(entry.Id, isWin ? Core.Entries.EntryOutcome.Won : Core.Entries.EntryOutcome.Lost);
        plugin.Store.Save();
        lastLoss = isWin ? null : (entry.Id, now);

        var target = Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.Overview);
        var yours = entry.LotteryNumber is { } n ? $" Yours was {n}." : string.Empty;
        plugin.Toasts.Add(new Windows.AlertToast(
            isWin ? Windows.AlertTone.Opportunity : Windows.AlertTone.Info,
            isWin ? FontAwesomeIcon.Trophy : FontAwesomeIcon.Ticket,
            "Lottery",
            isWin ? "You won the lottery!" : "You didn't win this time",
            isWin
                ? ClaimText(entry, claimBy)
                : $"Ward {entry.Ward}, Plot {entry.Plot}: the winning number was {winning}.{yours} Your deposit can be collected at the placard.",
            target)
        {
            Buttons = [new Windows.AlertButton("Open House Hunt", () => plugin.OpenAt(target), Primary: true, Closes: false)],
            Prop = isWin ? AlertProp.Fireworks : AlertProp.FallingTicket,
            District = entry.District,
        });
    }

    /// <summary>Who the last "Confirm the purchase of this … plot?" prompt was for, and when.</summary>
    private (BuyerType Buyer, DateTimeOffset At)? purchaseBuyer;

    /// <summary>
    /// Marks the win claimed when the game confirms the purchase (Renomaly's capture, 2026-12-21): "You purchase the deed
    /// to plot 48, ward 20, the Goblet." The claim reminders stop, and the deposit counts as paid for the plot.
    /// </summary>
    private void RecordClaimed(ResidentialDistrict district, int ward, int plotNumber)
    {
        var now = DateTimeOffset.UtcNow;
        plugin.LookForHome(district, ward, plotNumber, now);
        var entry = plugin.Store.Entries.MarkClaimed(Plugin.PlayerState.ContentId, district, ward, plotNumber, now);
        if (entry is null)
        {
            Plugin.Log.Information("Plot purchase confirmed, but no won entry for it was recorded.");
            return;
        }

        if (purchaseBuyer is { } chosen && now - chosen.At < TimeSpan.FromMinutes(2))
        {
            entry.Buyer = chosen.Buyer;
        }

        purchaseBuyer = null;
        plugin.Store.Save();
        var target = Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.Overview);
        plugin.Toasts.Add(new Windows.AlertToast(
            Windows.AlertTone.Opportunity,
            FontAwesomeIcon.Home,
            "Lottery",
            "Plot claimed",
            $"Ward {ward}, Plot {plotNumber} is yours. EstateKeeper marked the win claimed, so there are no more claim reminders.",
            target)
        {
            Buttons = [new Windows.AlertButton("Open House Hunt", () => plugin.OpenAt(target), Primary: true, Closes: false)],
            Prop = AlertProp.YoursSign,
            District = entry.District,
        });
    }

    private static string ClaimText(Core.Entries.LotteryEntry entry, string? claimBy) => claimBy is { Length: > 0 }
        ? $"Ward {entry.Ward}, Plot {entry.Plot} is yours. Claim it at the placard by {claimBy}, or half the deposit is lost."
        : $"Ward {entry.Ward}, Plot {entry.Plot} is yours. Claim it at the placard before the results period ends.";

    private void RecordUnseenWin(SeenPlacard last, int winning, string? claimBy, DateTimeOffset now)
    {
        Core.Entries.LotteryEntry entry;
        try
        {
            entry = plugin.Store.Entries.AddWon(new Core.Entries.LotteryEntry
            {
                CharacterId = last.CharacterId,
                World = last.World,
                District = last.Info.District,
                Ward = last.Info.Ward,
                Plot = last.Info.Plot,
                Size = last.Info.Size,
                Buyer = last.Info.DefaultBuyer,
                Deposit = last.Info.Price,
                LotteryNumber = winning,
                Detected = true,
            }, now);
        }
        catch (InvalidOperationException ex)
        {
            // Usually another entry is recorded for this character this cycle; the player can correct it on This cycle.
            Plugin.Log.Information($"Lottery win seen at the placard but not recorded: {ex.Message}");
            return;
        }

        plugin.Store.Save();
        lastLoss = null;
        var target = Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.Overview);
        plugin.Toasts.Add(new Windows.AlertToast(
            Windows.AlertTone.Opportunity,
            FontAwesomeIcon.Trophy,
            "Lottery",
            "You won the lottery!",
            $"{ClaimText(entry, claimBy)} EstateKeeper hadn't recorded this entry, so it has added it now.",
            target)
        {
            Buttons = [new Windows.AlertButton("Open House Hunt", () => plugin.OpenAt(target), Primary: true, Closes: false)],
            Prop = AlertProp.Fireworks,
            District = entry.District,
        });
    }

    private void OnLogMessage(ILogMessage message) => Logged(message.LogMessageId);

    /// <summary>Handles one of the game's numbered messages.</summary>
    internal void Logged(uint id)
    {
        if (id == DepositReturnedMessage)
        {
            OnDepositReturned();
            return;
        }

        if (id != AlreadyEnteredMessage || Last is not { } last || last.CharacterId != Plugin.PlayerState.ContentId)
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
            var target = Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.Overview);
            plugin.Toasts.Add(new Windows.AlertToast(
                Windows.AlertTone.Deadline,
                Dalamud.Interface.FontAwesomeIcon.ExclamationTriangle,
                "Placard",
                "Already entered this lottery",
                $"This character has already entered this cycle. Was it Ward {last.Info.Ward}, Plot {last.Info.Plot}? Record it in one click.",
                target)
            {
                Buttons = [new Windows.AlertButton("Record it", () => plugin.OpenAt(target), Primary: true, Closes: false), new Windows.AlertButton("Not now", () => { })],
                Duration = TimeSpan.FromSeconds(20),
                Prop = AlertProp.Stamp,
                District = last.Info.District,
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
