namespace EstateKeeper.Core.Dashboard;

/// <summary>
/// The window's places. All of them always show, in this order, whatever the player owns (Renomaly, 2026-12-23: "All three
/// areas need to remain equally accessible, regardless of the player's housing ownership status."). Gardening has a place of
/// its own since 26 December 2026. Saved as a number, so new places go at the end; <see cref="Places.All"/> has their order.
/// </summary>
public enum MainPlace
{
    /// <summary>Finding a plot, entering for it and what comes after.</summary>
    HouseHunt,

    /// <summary>The player's homes, decorating them, and other people's homes to visit.</summary>
    Homes,

    /// <summary>What's left to buy, the trip for it, and past trips.</summary>
    Shopping,

    /// <summary>What grows at the homes, the rounds through their gardens, and plans for crops.</summary>
    Gardening,
}

/// <summary>Where the window opens (Settings › Appearance). Saved as a number, so new choices go at the end.</summary>
public enum OpensAt
{
    /// <summary>The page that was open last.</summary>
    WhereILeftOff,

    /// <summary>The first page of House Hunt.</summary>
    HouseHunt,

    /// <summary>The first page of Homes.</summary>
    Homes,

    /// <summary>Shopping.</summary>
    Shopping,

    /// <summary>The first page of Gardening.</summary>
    Gardening,
}

/// <summary>Which pages belong to which place, what they are called, and which page a place or the window opens on.</summary>
public static class Places
{
    private static readonly MainTab[] HouseHuntPages = [MainTab.Overview, MainTab.Plots, MainTab.Planner];
    private static readonly MainTab[] HomesPages = [MainTab.Estates, MainTab.Decorate, MainTab.Browse, MainTab.Owned, MainTab.AddressBook];
    private static readonly MainTab[] GardeningPages = [MainTab.Gardens, MainTab.GardenPlans, MainTab.Research, MainTab.Guide];
    private static readonly MainTab[] ShoppingPages = [MainTab.Shopping];

    /// <summary>Gets the places in the order they're shown.</summary>
    public static IReadOnlyList<MainPlace> All { get; } = [MainPlace.HouseHunt, MainPlace.Homes, MainPlace.Gardening, MainPlace.Shopping];

    /// <summary>Gets a place's pages in the order they're shown. Those that open from another page aren't among them.</summary>
    public static IReadOnlyList<MainTab> Pages(MainPlace place) => place switch
    {
        MainPlace.Homes => HomesPages,
        MainPlace.Gardening => GardeningPages,
        MainPlace.Shopping => ShoppingPages,
        _ => HouseHuntPages,
    };

    /// <summary>
    /// Gets the page that another one opens from and goes back to, or null for a page of its own: past lotteries and all
    /// dates both open from This cycle, and something new to grow from the plans.
    /// </summary>
    public static MainTab? Behind(MainTab page) => page switch
    {
        MainTab.Lottery or MainTab.Schedule => MainTab.Overview,
        MainTab.GrowNew => MainTab.GardenPlans,
        _ => null,
    };

    /// <summary>
    /// Gets the page that was open before this one, for the way back of a page that other places open too, such as the
    /// Address Book (Renomaly, 2026-12-25: "Address book needs a back button").
    /// </summary>
    /// <param name="page">The page to go back from.</param>
    /// <param name="recent">The pages last open, the latest first.</param>
    public static MainTab Before(MainTab page, IReadOnlyList<string> recent)
    {
        ArgumentNullException.ThrowIfNull(recent);
        return Known(recent).Where(p => p != page && !OpensBehind(p)).Cast<MainTab?>().FirstOrDefault() ?? Pages(Of(page))[0];
    }

    /// <summary>Gets the pages last open without those of a place. What was saved stays as it is.</summary>
    /// <param name="place">The place that isn't there.</param>
    /// <param name="recent">The pages last open, the latest first.</param>
    public static IReadOnlyList<string> Without(MainPlace place, IReadOnlyList<string> recent)
    {
        ArgumentNullException.ThrowIfNull(recent);
        var pages = Known(recent).Where(p => Of(p) == place).Select(p => p.ToString()).ToHashSet();
        return [.. recent.Where(n => !pages.Contains(n))];
    }

    /// <summary>Gets a value indicating whether a page has a way back to the one that was open before it.</summary>
    public static bool OpensBehind(MainTab page) => page is MainTab.AddressBook or MainTab.Owned or MainTab.Browse or MainTab.Garden;

    /// <summary>Gets the place a page belongs to.</summary>
    public static MainPlace Of(MainTab page) => page switch
    {
        MainTab.Shopping => MainPlace.Shopping,
        MainTab.Gardens or MainTab.GardenPlans or MainTab.GrowNew or MainTab.Garden or MainTab.Research or MainTab.Guide => MainPlace.Gardening,
        _ when HomesPages.Contains(page) => MainPlace.Homes,
        _ => MainPlace.HouseHunt,
    };

    /// <summary>Gets a place's name.</summary>
    public static string Name(MainPlace place) => place switch
    {
        MainPlace.HouseHunt => "House Hunt",
        MainPlace.Homes => "Homes",
        MainPlace.Gardening => "Gardening",
        _ => "Shopping",
    };

    /// <summary>Gets a place's name where there's little room for all of them.</summary>
    public static string ShortName(MainPlace place) => place switch
    {
        MainPlace.HouseHunt => "Hunt",
        MainPlace.Gardening => "Garden",
        MainPlace.Shopping => "Shop",
        _ => Name(place),
    };

    /// <summary>Gets a page's name.</summary>
    public static string Name(MainTab page) => page switch
    {
        MainTab.Overview => "This cycle",
        MainTab.Lottery => "Past lotteries",
        MainTab.Schedule => "All dates",
        MainTab.Planner => "Plan",
        MainTab.Estates => "Your homes",
        MainTab.AddressBook => "Address Book",
        MainTab.Browse => "Browse furnishings",
        MainTab.Owned => "Everything you own",
        MainTab.Gardens => "Today",
        MainTab.GardenPlans => "Plans",
        MainTab.Research => "Research",
        MainTab.Guide => "Guide",
        MainTab.GrowNew => "Create growing plan",
        _ => page.ToString(),
    };

    /// <summary>
    /// Puts a page at the front of the pages last open. They are kept by name, so a page added, renamed or dropped by
    /// another version never opens the wrong one.
    /// </summary>
    /// <param name="recent">The pages last open, most recent first.</param>
    /// <param name="page">The page open now.</param>
    /// <returns>Whether the list changed.</returns>
    public static bool Remember(List<string> recent, MainTab page)
    {
        ArgumentNullException.ThrowIfNull(recent);
        var name = page.ToString();
        if (recent.Count > 0 && recent[0] == name)
        {
            return false;
        }

        recent.RemoveAll(n => n == name);
        recent.Insert(0, name);
        return true;
    }

    /// <summary>
    /// Gets the page a click on a place's name opens: the one last open there. Homes has no row of pages above them, so from
    /// one of its pages its name leads back to all the homes.
    /// </summary>
    /// <param name="place">The place clicked.</param>
    /// <param name="page">The page that's open.</param>
    /// <param name="recent">The pages last open, most recent first.</param>
    public static MainTab OpensFrom(MainPlace place, MainTab page, IReadOnlyList<string> recent) =>
        place == MainPlace.Homes && Of(page) == place ? HomesPages[0] : LastOpenIn(place, recent);

    /// <summary>Gets the choice in Settings that opens the window on a place.</summary>
    public static OpensAt Opening(MainPlace place) => place switch
    {
        MainPlace.HouseHunt => OpensAt.HouseHunt,
        MainPlace.Homes => OpensAt.Homes,
        MainPlace.Gardening => OpensAt.Gardening,
        _ => OpensAt.Shopping,
    };

    /// <summary>Gets the page that was last open in a place, else its first.</summary>
    public static MainTab LastOpenIn(MainPlace place, IReadOnlyList<string> recent)
    {
        ArgumentNullException.ThrowIfNull(recent);
        var pages = Pages(place);
        return Known(recent).Where(pages.Contains).Cast<MainTab?>().FirstOrDefault() ?? pages[0];
    }

    /// <summary>
    /// Gets the page the window opens on when the player opens it without asking for one. Where they left off on a page that
    /// opens from another, it's that other one.
    /// </summary>
    public static MainTab OpensOn(OpensAt choice, IReadOnlyList<string> recent)
    {
        ArgumentNullException.ThrowIfNull(recent);
        return choice switch
        {
            OpensAt.HouseHunt => HouseHuntPages[0],
            OpensAt.Homes => HomesPages[0],
            OpensAt.Shopping => ShoppingPages[0],
            OpensAt.Gardening => GardeningPages[0],
            _ => Known(recent).Select(p => Behind(p) ?? p).Cast<MainTab?>().FirstOrDefault() ?? HouseHuntPages[0],
        };
    }

    private static IEnumerable<MainTab> Known(IEnumerable<string> names) => names
        .Select(n => Enum.TryParse<MainTab>(n, out var page) && page.ToString() == n ? page : (MainTab?)null)
        .OfType<MainTab>();
}
