using Dalamud.Configuration;

namespace EstateKeeper;

/// <summary>Player settings. Tracked game data lives in a separate file; see <see cref="Core.Storage.EstateData"/>.</summary>
[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    /// <inheritdoc/>
    public int Version { get; set; } = 1;

    /// <summary>Gets or sets the worlds whose housing EstateKeeper follows.</summary>
    public List<string> WatchedWorlds { get; set; } = ["Adamantoise"];

    /// <summary>Gets or sets a value indicating whether deadline alerts print to chat.</summary>
    public bool AlertsInChat { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether deadline alerts show as toasts.</summary>
    public bool AlertsAsToast { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to alert 24 hours before a deadline.</summary>
    public bool AlertDayBefore { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to alert 1 hour before a deadline.</summary>
    public bool AlertHourBefore { get; set; } = true;

    /// <summary>Gets the alert lead times currently switched on.</summary>
    public IReadOnlyCollection<TimeSpan> AlertLeads()
    {
        var leads = new List<TimeSpan>(2);
        if (AlertDayBefore)
        {
            leads.Add(TimeSpan.FromDays(1));
        }

        if (AlertHourBefore)
        {
            leads.Add(TimeSpan.FromHours(1));
        }

        return leads;
    }
}
