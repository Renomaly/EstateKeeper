using EstateKeeper.Core.Money;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace EstateKeeper;

/// <summary>
/// Reads the current character's gil every half minute, and their retainers' gil once the game has loaded the
/// retainer list (after opening a summoning bell). Values are only kept on this computer.
/// </summary>
internal sealed unsafe class GilWatcher
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly Plugin plugin;
    private DateTimeOffset next = DateTimeOffset.MinValue;

    public GilWatcher(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Tick(DateTimeOffset now)
    {
        if (now < next || !Plugin.PlayerState.IsLoaded || Plugin.PlayerState.ContentId == 0)
        {
            return;
        }

        next = now + Interval;
        var inventory = InventoryManager.Instance();
        if (inventory == null)
        {
            return;
        }

        var characterId = Plugin.PlayerState.ContentId;
        var snapshots = plugin.Store.Data.Gil;
        var snapshot = snapshots.FirstOrDefault(g => g.CharacterId == characterId);
        if (snapshot is null)
        {
            snapshot = new GilSnapshot { CharacterId = characterId };
            snapshots.Add(snapshot);
        }

        var changed = false;
        long gil = inventory->GetGil();
        if (snapshot.Gil != gil || snapshot.GilAt == default)
        {
            snapshot.Gil = gil;
            changed = true;
        }

        snapshot.GilAt = now;

        var retainers = RetainerManager.Instance();
        if (retainers != null && retainers->IsReady)
        {
            long total = 0;
            var count = retainers->GetRetainerCount();
            for (uint i = 0; i < count; i++)
            {
                var retainer = retainers->GetRetainerBySortedIndex(i);
                if (retainer != null && retainer->Available)
                {
                    total += retainer->Gil;
                }
            }

            if (snapshot.RetainerGil != total)
            {
                snapshot.RetainerGil = total;
                changed = true;
            }

            snapshot.RetainerGilAt = now;
        }

        if (changed)
        {
            plugin.Store.Save();
        }
    }
}
