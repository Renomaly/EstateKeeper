using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Core.Updates;

/// <summary>Where something from Release 16 is now.</summary>
/// <param name="Was">What it was called there.</param>
/// <param name="Now">What it's called now.</param>
/// <param name="About">What else is good to know, in a few words.</param>
/// <param name="Opens">The page it's on.</param>
public sealed record MovedPage(string Was, string Now, string About, MainTab Opens)
{
    /// <summary>Gets the place it's in now.</summary>
    public MainPlace Place => Places.Of(Opens);
}

/// <summary>
/// Where the pages of Release 16 went when the window got its three places. Players who knew them are shown it once
/// (Renomaly approved it with the redesign, 2026-12-23), and it stays in Settings › Help and about.
/// </summary>
public static class WhatMoved
{
    /// <summary>Gets everything that has another name or place now, and Shopping, which players would look for here too.</summary>
    public static IReadOnlyList<MovedPage> Pages { get; } =
    [
        new("Overview, Lottery", "This cycle", "Past lotteries and all dates open from the end of it", MainTab.Overview),
        new("Plots", "Plots", "Your watchlist is called Watching, beside the two cycles", MainTab.Plots),
        new("Planner", "Plan", "Your goals, the gil for them and who enters where", MainTab.Planner),
        new("Estates", "A page for each home", "Visits and notes are under Upkeep and notes, and one list has the chores of them all", MainTab.Estates),
        new("Decorate", "A page for each project", "With the home it's for. Retrieval is now To retrieve", MainTab.Decorate),
        new("Furnishings you own", "Everything you own", "At the end of the list in Homes", MainTab.Owned),
        new("Address Book", "Address Book", "At the end of the list in Homes", MainTab.AddressBook),
        new("Shopping", "Shopping", "Your lists, the plan and past runs, as before", MainTab.Shopping),
    ];

    /// <summary>Gets what's in one of the places now.</summary>
    public static IEnumerable<MovedPage> In(MainPlace place) => Pages.Where(p => p.Place == place);
}
