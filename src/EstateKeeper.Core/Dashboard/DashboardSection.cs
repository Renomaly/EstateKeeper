namespace EstateKeeper.Core.Dashboard;

/// <summary>
/// The sections of the Overview that Release 16 and older have. This cycle took its place, so they only keep the player's
/// saved layout readable, for going back to one of those.
/// </summary>
public enum DashboardSection
{
    /// <summary>Results, refunds, claims, demolition warnings and chores that need doing.</summary>
    Attention,

    /// <summary>This period's lottery entries with deposits, participants and odds.</summary>
    Entries,

    /// <summary>Houses the player owns and how long until each needs a visit.</summary>
    Estates,

    /// <summary>The best open lottery plots for the player's housing goals.</summary>
    Plots,

    /// <summary>Watched plots.</summary>
    Watchlist,

    /// <summary>Housing goals and how funded they are.</summary>
    Goals,

    /// <summary>Tracked characters.</summary>
    Characters,

    /// <summary>The single best open plot for the player, with one reason why.</summary>
    Opportunity,
}
