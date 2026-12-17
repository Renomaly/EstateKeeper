using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Interface.ImGuiNotification;
using EstateKeeper.Core.Estates;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EstateKeeper;

/// <summary>
/// Adds friends' houses to the Directory straight from the game's Friend List (Renomaly, 2026-12-12): right-click a
/// friend, "Add house to Address Book". The friends list itself carries no addresses, so EstateKeeper asks the game for the
/// friend's estates the way the Friend List's own estate teleport does, reads the reply, and closes that window again.
/// "Remove from Address Book" appears on friends already saved.
/// </summary>
internal sealed unsafe class FriendDirectory : IDisposable
{
    private const string FriendListAddon = "FriendList";
    private const string TeleportAddon = "TeleportHousingFriend";

    // The game's handler for the estate list it sends after the Friend List's estate teleport is asked for. The same
    // signature Lifestream uses.
    private const string EstateListSignature = "48 89 5C 24 ?? 48 89 6C 24 ?? 56 41 54 41 55 41 56 41 57 48 83 EC 30 0F B6 1D";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(6);

    private readonly Plugin plugin;
    private readonly Dalamud.Hooking.Hook<EstateListDelegate>? estateListHook;

    // The friend being looked up, set on the menu click and cleared when the reply arrives or times out.
    private Request? pending;

    // The reply, read on the game's network thread and handled on the next frame.
    private volatile Reply? reply;

    // Until when the estate teleport window opened for the look-up is closed again.
    private DateTimeOffset closeTeleportUntil;

    public FriendDirectory(Plugin plugin)
    {
        this.plugin = plugin;
        try
        {
            if (Plugin.SigScanner.TryScanText(EstateListSignature, out var address))
            {
                estateListHook = Plugin.GameInterop.HookFromAddress<EstateListDelegate>(address, OnEstateList);
                estateListHook.Enable();
            }
            else
            {
                Plugin.Log.Warning("Couldn't find the friend estate list in this game version; adding from the Friend List is off.");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Couldn't watch the friend estate list; adding from the Friend List is off.");
        }

        Plugin.ContextMenu.OnMenuOpened += OnMenuOpened;
        Plugin.Framework.Update += OnUpdate;
    }

    private delegate nint EstateListDelegate(nint a1, nint packet);

    private sealed record Request(ulong ContentId, string Name, string HomeWorld, bool FreeCompany, DateTimeOffset At);

    private sealed record Reply(ulong ContentId, ulong FreeCompanyHouse, ulong PrivateHouse);

    public void Dispose()
    {
        Plugin.ContextMenu.OnMenuOpened -= OnMenuOpened;
        Plugin.Framework.Update -= OnUpdate;
        estateListHook?.Dispose();
    }

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (args.AddonName != FriendListAddon || args.Target is not MenuTargetDefault target || target.TargetContentId == 0)
        {
            return;
        }

        var contentId = target.TargetContentId;
        var name = target.TargetName;
        var world = target.TargetHomeWorld.ValueNullable is { } w ? w.Name.ToString() : string.Empty;
        // The friend's own house and their Free Company's house are separate choices (Renomaly, 2026-12-12).
        var data = plugin.Store.Data;
        var hasHouse = data.Directory.Exists(h => h.FriendContentId == contentId && h.Group != DirectoryGroup.FreeCompany);
        var hasCompany = data.Directory.Exists(h => h.FriendContentId == contentId && h.Group == DirectoryGroup.FreeCompany);
        if (estateListHook is not null && !hasHouse)
        {
            args.AddMenuItem(new MenuItem
            {
                Name = "Add house to Address Book",
                PrefixChar = 'E',
                OnClicked = _ => Ask(contentId, name, world, freeCompany: false),
            });
        }

        if (estateListHook is not null && !hasCompany)
        {
            args.AddMenuItem(new MenuItem
            {
                Name = "Add FC house to Address Book",
                PrefixChar = 'E',
                OnClicked = _ => Ask(contentId, name, world, freeCompany: true),
            });
        }

        if (hasHouse || hasCompany)
        {
            args.AddMenuItem(new MenuItem
            {
                Name = "Remove from Address Book",
                PrefixChar = 'E',
                OnClicked = _ => RemoveFriend(contentId, name),
            });
        }
    }

    private void RemoveFriend(ulong contentId, string name)
    {
        var removed = DirectoryBook.RemoveFriend(plugin.Store.Data, contentId);
        if (removed > 0)
        {
            plugin.Store.Save();
            Notify($"Removed {name}'s {(removed == 1 ? "house" : "houses")} from your Address Book.", NotificationType.Success);
        }
    }

    private void Ask(ulong contentId, string name, string world, bool freeCompany)
    {
#if QA_BUILD
        Plugin.ChatGui.PrintError(QA.ActionGate.Teleport, "EstateKeeper QA");
        return;
#endif
#pragma warning disable CS0162 // Unreachable in QA builds only.
        var agent = AgentFriendlist.Instance();
        if (agent == null)
        {
            return;
        }

        reply = null;
        pending = new Request(contentId, name, world, freeCompany, DateTimeOffset.UtcNow);
        agent->OpenFriendEstateTeleportation(contentId);
#pragma warning restore CS0162
    }

    private nint OnEstateList(nint a1, nint packet)
    {
        try
        {
            if (pending is { } request && packet != nint.Zero)
            {
                var contentId = (ulong)System.Runtime.InteropServices.Marshal.ReadInt64(packet);
                if (contentId == request.ContentId)
                {
                    reply = new Reply(
                        contentId,
                        (ulong)System.Runtime.InteropServices.Marshal.ReadInt64(packet + 0x08),
                        (ulong)System.Runtime.InteropServices.Marshal.ReadInt64(packet + 0x10));
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't read a friend's estate list.");
        }

        return estateListHook!.Original(a1, packet);
    }

    private void OnUpdate(Dalamud.Plugin.Services.IFramework framework)
    {
        var now = DateTimeOffset.UtcNow;
        if (now < closeTeleportUntil)
        {
            CloseTeleportWindow();
        }

        if (pending is not { } request)
        {
            return;
        }

        if (reply is { } r && r.ContentId == request.ContentId)
        {
            pending = null;
            reply = null;
            closeTeleportUntil = now + TimeSpan.FromSeconds(1.5);
            CloseTeleportWindow();
            AddHouses(request, r, now);
        }
        else if (now - request.At > Timeout)
        {
            pending = null;
            Notify($"The game didn't share {request.Name}'s houses. Try again in a moment.", NotificationType.Warning);
        }
    }

    private void AddHouses(Request request, Reply r, DateTimeOffset now)
    {
        var kind = request.FreeCompany ? "FC house" : "house";
        if (HouseAddress.Decode(request.FreeCompany ? r.FreeCompanyHouse : r.PrivateHouse) is not { IsApartment: false } address)
        {
            Notify(request.FreeCompany
                ? $"{request.Name}'s Free Company has no house."
                : $"{request.Name} has no house of their own. Apartments can't be added.", NotificationType.Info);
            return;
        }

        var world = address.WorldId > 0 && EstateTracker.WorldName(address.WorldId) is { Length: > 0 } named ? named : request.HomeWorld;
        var house = new DirectoryHouse
        {
            Name = DirectoryBook.FriendHouseName(request.Name, request.FreeCompany),
            Group = request.FreeCompany ? DirectoryGroup.FreeCompany : DirectoryGroup.Friend,
            World = world,
            District = address.District,
            Ward = address.Ward,
            Plot = address.Plot,
            FriendContentId = request.ContentId,
            AddedAt = now,
        };
        var (saved, isNew) = DirectoryBook.Add(plugin.Store.Data, house);
        plugin.Store.Save();
        if (isNew)
        {
            plugin.AnnounceAddressBookAdd(saved);
        }
        else
        {
            Notify($"{request.Name}'s {kind} is already in your Address Book as {saved.Name}.", NotificationType.Info);
        }
    }

    private static void CloseTeleportWindow()
    {
        var addon = Plugin.GameGui.GetAddonByName(TeleportAddon);
        if (addon.Address != nint.Zero && ((AtkUnitBase*)addon.Address)->IsVisible)
        {
            ((AtkUnitBase*)addon.Address)->Close(true);
        }
    }

    private static void Notify(string text, NotificationType type) => Plugin.NotificationManager.AddNotification(new Notification
    {
        Title = "EstateKeeper",
        Content = text,
        Type = type,
    });
}
