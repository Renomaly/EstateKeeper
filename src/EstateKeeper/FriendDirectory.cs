using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Interface.ImGuiNotification;
using EstateKeeper.Core.Estates;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EstateKeeper;

/// <summary>
/// Adds friends' houses to the Directory straight from the game's Friend List (Renomaly, 2026-12-12): right-click a
/// friend, "Add house to Directory". The friends list itself carries no addresses, so EstateKeeper asks the game for the
/// friend's estates the way the Friend List's own estate teleport does, reads the reply, and closes that window again.
/// "Remove from Directory" appears on friends already saved.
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

    private sealed record Request(ulong ContentId, string Name, string HomeWorld, DateTimeOffset At);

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
        if (DirectoryBook.HasFriend(plugin.Store.Data, contentId))
        {
            args.AddMenuItem(new MenuItem
            {
                Name = "Remove from Directory",
                PrefixChar = 'E',
                OnClicked = _ => RemoveFriend(contentId, name),
            });
        }
        else if (estateListHook is not null)
        {
            args.AddMenuItem(new MenuItem
            {
                Name = "Add house to Directory",
                PrefixChar = 'E',
                OnClicked = _ => Ask(contentId, name, world),
            });
        }
    }

    private void RemoveFriend(ulong contentId, string name)
    {
        var removed = DirectoryBook.RemoveFriend(plugin.Store.Data, contentId);
        if (removed > 0)
        {
            plugin.Store.Save();
            Notify($"Removed {name}'s {(removed == 1 ? "house" : "houses")} from your Directory.", NotificationType.Success);
        }
    }

    private void Ask(ulong contentId, string name, string world)
    {
        var agent = AgentFriendlist.Instance();
        if (agent == null)
        {
            return;
        }

        reply = null;
        pending = new Request(contentId, name, world, DateTimeOffset.UtcNow);
        agent->OpenFriendEstateTeleportation(contentId);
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
        var data = plugin.Store.Data;
        var added = new List<string>();
        var already = 0;
        foreach (var (raw, freeCompany) in new[] { (r.PrivateHouse, false), (r.FreeCompanyHouse, true) })
        {
            if (HouseAddress.Decode(raw) is not { IsApartment: false } address)
            {
                continue;
            }

            var world = address.WorldId > 0 && EstateTracker.WorldName(address.WorldId) is { Length: > 0 } named ? named : request.HomeWorld;
            var house = new DirectoryHouse
            {
                Name = DirectoryBook.FriendHouseName(request.Name, freeCompany),
                Group = freeCompany ? DirectoryGroup.FreeCompany : DirectoryGroup.Friend,
                World = world,
                District = address.District,
                Ward = address.Ward,
                Plot = address.Plot,
                FriendContentId = request.ContentId,
                AddedAt = now,
            };
            var (saved, isNew) = DirectoryBook.Add(data, house);
            if (isNew)
            {
                added.Add($"{saved.Name} ({Core.Housing.HousingInfo.Name(saved.District)}, W{saved.Ward} P{saved.Plot})");
            }
            else
            {
                already++;
            }
        }

        if (added.Count > 0)
        {
            plugin.Store.Save();
            Notify($"Added to your Directory: {string.Join(", ", added)}.", NotificationType.Success);
        }
        else if (already > 0)
        {
            plugin.Store.Save();
            Notify($"{request.Name}'s house is already in your Directory.", NotificationType.Info);
        }
        else
        {
            Notify($"{request.Name} has no house EstateKeeper can add. Apartments can't be added.", NotificationType.Info);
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
