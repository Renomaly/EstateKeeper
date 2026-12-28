using EstateKeeper.Core.Estates;

namespace EstateKeeper;

/// <summary>Keeps the player's chores up to date with the housework that was seen, and the reminders about them.</summary>
internal sealed class ChoreKeeper : IDisposable
{
    private readonly Plugin plugin;
    private readonly HouseworkWatcher housework;

    public ChoreKeeper(Plugin plugin, HouseworkWatcher housework)
    {
        (this.plugin, this.housework) = (plugin, housework);
        housework.Seen += OnSeen;
        housework.Counted += OnCounted;
    }

    public void Dispose()
    {
        housework.Seen -= OnSeen;
        housework.Counted -= OnCounted;
    }

    private void OnCounted(DayCount count)
    {
        if (ChoreTicks.Counted(plugin.Store.Chores, count, count.At))
        {
            plugin.Store.Save();
            plugin.Toasts.Refresh();
        }
    }

    private void OnSeen(HouseworkSeen seen)
    {
        if (ChoreTicks.Seen(plugin.Store.Chores, seen))
        {
            Plugin.Log.Information($"Chores: saw {seen.Work}, and noted it.");
            plugin.Store.Save();
            plugin.Toasts.Refresh();
        }
    }
}
