using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Hunt;

namespace EstateKeeper.Core.Dashboard;

/// <summary>Why a home has a row in the mini window.</summary>
public enum HomeCall
{
    /// <summary>Somebody has to go there soon, or its timer needs a look.</summary>
    Visit,

    /// <summary>Its garden has crops to water or to harvest.</summary>
    Garden,

    /// <summary>Some of its chores are due.</summary>
    Chores,

    /// <summary>Pieces are ready to place there.</summary>
    Place,

    /// <summary>Nothing is due anywhere, and it's the next one that has to be visited.</summary>
    Later,
}

/// <summary>What there is to do at a home.</summary>
/// <param name="Status">Its visit timer.</param>
/// <param name="Chores">The chores that are due there.</param>
/// <param name="Ready">How many pieces are ready to place there.</param>
/// <param name="Garden">Its garden, or null without one.</param>
public sealed record HomeNeeds(DemolitionStatus Status, IReadOnlyList<Chore> Chores, int Ready, GardenPage? Garden = null);

/// <summary>
/// What the mini window has room for: in each place only what's next there (Renomaly approved the mock-up, 2026-12-24).
/// </summary>
public static class MiniPicks
{
    /// <summary>How many rows a place has. One more takes no more room than the line that would count it.</summary>
    public const int Most = 4;

    /// <summary>Gets as many of a list as there's room for: those with something to do first, in the list's own order.</summary>
    /// <typeparam name="T">What's in the list.</typeparam>
    /// <param name="all">The list.</param>
    /// <param name="due">Whether there's something to do about one.</param>
    /// <param name="most">How many rows there are.</param>
    /// <returns>The ones to show, and how many more there are.</returns>
    public static (IReadOnlyList<T> Shown, int More) Few<T>(IReadOnlyList<T> all, Func<T, bool>? due = null, int most = Most)
    {
        ArgumentNullException.ThrowIfNull(all);
        if (all.Count <= most + 1)
        {
            return (all, 0);
        }

        var shown = Enumerable.Range(0, all.Count).OrderBy(i => due?.Invoke(all[i]) == false ? 1 : 0).Take(most).Order().Select(i => all[i]).ToList();
        return (shown, all.Count - most);
    }

    /// <summary>Gets whether a character's place in a lottery asks something of the player.</summary>
    public static bool Asks(HuntStep step) =>
        step is HuntStep.NoPlot or HuntStep.ToEnter or HuntStep.ToCheck or HuntStep.ToRecord or HuntStep.Won or HuntStep.ClaimOver or HuntStep.NotWon;

    /// <summary>
    /// Gets the homes to show and why. A garden to water comes first, because it can't wait until tomorrow, and only a house
    /// that can go any day comes before it. Then come visits, the most pressing first, crops to harvest and chores. Only without
    /// any of them there's time to place furnishings, and with nothing to do at all it's the home whose visit is due next.
    /// </summary>
    /// <param name="homes">The player's homes and the ones shared with them, in the order of the Homes page.</param>
    /// <returns>The homes, or none when there's nothing to say about them.</returns>
    public static IReadOnlyList<(HomeNeeds Home, HomeCall Why)> Homes(IReadOnlyList<HomeNeeds> homes)
    {
        ArgumentNullException.ThrowIfNull(homes);
        var visits = homes.Where(h => Visit(h.Status)).OrderBy(h => h.Status.Rank).ThenBy(h => h.Status.Remaining).Select(h => (Home: h, Why: HomeCall.Visit)).ToList();
        var due = visits.Where(v => v.Home.Status.IsUrgent)
            .Concat(homes.Where(h => h.Garden?.Counts.ToWater > 0).OrderBy(h => h.Garden!.WaterBy ?? DateTimeOffset.MinValue).Select(h => (h, HomeCall.Garden)))
            .Concat(visits)
            .Concat(homes.Where(h => h.Garden?.Counts.Ready > 0).Select(h => (h, HomeCall.Garden)))
            .Concat(homes.Where(h => h.Chores.Count > 0).Select(h => (h, HomeCall.Chores)))
            .DistinctBy(d => d.Item1)
            .ToList();
        if (due.Count == 0)
        {
            due = [.. homes.Where(h => h.Ready > 0).Select(h => (h, HomeCall.Place))];
        }

        if (due.Count == 0 && homes.Where(h => h.Status is { EarliestAt: not null, State: not DemolitionState.Suspended }).MinBy(h => h.Status.EarliestAt) is { } next)
        {
            due.Add((next, HomeCall.Later));
        }

        return due;

        // While auto-demolition is suspended the timer stands still, as for the note beside Homes.
        static bool Visit(DemolitionStatus status) => status is { NeedsAttention: true, State: not DemolitionState.Suspended };
    }

    /// <summary>
    /// Gets the stop of a shopping trip that is next for a player who makes the trip by hand. On another world that's what
    /// there is to buy there, because it takes a journey to come back. The player's own retainers come last: what they hold
    /// costs nothing and doesn't sell out.
    /// </summary>
    /// <param name="stops">For each stop in the trip's order, whether it's at the retainers, and the world it's on or null when that doesn't matter.</param>
    /// <param name="current">The world the player is on.</param>
    /// <param name="home">Their own world.</param>
    /// <returns>Which stop it is, or -1 without one.</returns>
    public static int NextStop(IReadOnlyList<(bool Retainers, string? World)> stops, string current, string home)
    {
        ArgumentNullException.ThrowIfNull(stops);
        var at = stops.Select((s, i) => (s.Retainers, s.World, Index: i)).ToList();
        var here = current.Length == 0 || current.Equals(home, StringComparison.OrdinalIgnoreCase) ? -1
            : at.Where(s => current.Equals(s.World, StringComparison.OrdinalIgnoreCase)).Select(s => s.Index).DefaultIfEmpty(-1).First();
        return here >= 0 ? here : at.OrderBy(s => s.Retainers).Select(s => s.Index).DefaultIfEmpty(-1).First();
    }
}
