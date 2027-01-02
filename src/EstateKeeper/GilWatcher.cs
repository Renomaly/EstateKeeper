using EstateKeeper.Core.Money;
using EstateKeeper.Reading;

namespace EstateKeeper;

/// <summary>
/// Reads the current character's gil every half minute, and their retainers' gil once the game has loaded the
/// retainer list (after opening a summoning bell). Values are only kept on this computer.
/// </summary>
internal sealed class GilWatcher
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly Plugin plugin;
    private readonly IBelongingsGame belongings;
    private DateTimeOffset next = DateTimeOffset.MinValue;

    public GilWatcher(Plugin plugin, IBelongingsGame belongings)
    {
        this.plugin = plugin;
        this.belongings = belongings;
    }

    public void Tick(DateTimeOffset now)
    {
        if (now < next || !Plugin.PlayerState.IsLoaded || Plugin.PlayerState.ContentId == 0)
        {
            return;
        }

        next = now + Interval;
        if (!belongings.Ready)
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
        var gil = belongings.Gil;
        if (snapshot.Gil != gil || snapshot.GilAt == default)
        {
            snapshot.Gil = gil;
            changed = true;
        }

        snapshot.GilAt = now;

        if (belongings.RetainersGil is { } retainers)
        {
            var total = retainers.Sum();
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
