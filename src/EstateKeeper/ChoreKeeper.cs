using EstateKeeper.Core.Estates;

namespace EstateKeeper;

/// <summary>Keeps the player's chores up to date with the housework that was seen.</summary>
internal sealed class ChoreKeeper : IDisposable
{
    private readonly Plugin plugin;
    private readonly HouseworkWatcher housework;

    public ChoreKeeper(Plugin plugin, HouseworkWatcher housework)
    {
        (this.plugin, this.housework) = (plugin, housework);
        housework.Seen += OnSeen;
    }

    public void Dispose() => housework.Seen -= OnSeen;

    private void OnSeen(HouseworkSeen seen)
    {
        if (ChoreTicks.Seen(seen))
        {
            Plugin.Log.Information($"Chores: saw {seen.Work}, and noted it.");
            plugin.Store.Save();
        }
    }
}
