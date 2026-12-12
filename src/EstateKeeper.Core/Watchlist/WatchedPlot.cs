using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Watchlist;

/// <summary>How the Watchlist is sorted.</summary>
public enum WatchlistSort
{
    /// <summary>Favourites first, then would-like, then backups.</summary>
    Preference,

    /// <summary>Best estimated winning chance first.</summary>
    WinningChance,

    /// <summary>Cheapest first.</summary>
    Price,

    /// <summary>Fewest expected competing entries first.</summary>
    Competition,
}

/// <summary>How much the player wants a watched plot.</summary>
public enum PlotWant
{
    /// <summary>A plot the player would be happy with.</summary>
    Normal,

    /// <summary>A favourite: worth a lower chance to get.</summary>
    Favourite,

    /// <summary>A fallback: only worth it when the chance is clearly better.</summary>
    Backup,
}

/// <summary>Something to check when viewing a plot in person.</summary>
public enum ViewingItem
{
    /// <summary>Close to a ward aetheryte or shard.</summary>
    NearAetheryte,

    /// <summary>A view the player likes.</summary>
    NiceView,

    /// <summary>Not on a busy path or beside a crowded venue.</summary>
    QuietStreet,

    /// <summary>A short walk to the ward's market board.</summary>
    MarketBoardClose,

    /// <summary>A yard that's easy to decorate.</summary>
    EasyYardLayout,

    /// <summary>Tidy, welcoming houses around it.</summary>
    GoodNeighbours,
}

/// <summary>How a viewing checklist item was marked.</summary>
public enum ViewingMark
{
    /// <summary>Not marked yet.</summary>
    None,

    /// <summary>Ticked: the plot has it.</summary>
    Yes,

    /// <summary>Crossed: the plot doesn't have it.</summary>
    No,
}

/// <summary>The viewing checklist's items, names and descriptions.</summary>
public static class Viewing
{
    /// <summary>Gets every checklist item, in the order shown.</summary>
    public static IReadOnlyList<ViewingItem> All { get; } = Enum.GetValues<ViewingItem>();

    /// <summary>Gets an item's short name.</summary>
    public static string Name(ViewingItem item) => item switch
    {
        ViewingItem.NearAetheryte => "Near aetheryte",
        ViewingItem.NiceView => "Nice view",
        ViewingItem.QuietStreet => "Quiet street",
        ViewingItem.MarketBoardClose => "Market board close",
        ViewingItem.EasyYardLayout => "Easy yard layout",
        _ => "Good neighbours",
    };

    /// <summary>Gets what an item means.</summary>
    public static string Description(ViewingItem item) => item switch
    {
        ViewingItem.NearAetheryte => "Close to a ward aetheryte or shard, so it's quick to get to.",
        ViewingItem.NiceView => "A view you like from the yard or the door.",
        ViewingItem.QuietStreet => "Not on a busy path or right beside a crowded venue.",
        ViewingItem.MarketBoardClose => "A short walk to the ward's market board.",
        ViewingItem.EasyYardLayout => "A yard that's easy to decorate: flat and open, not cut up by paths, slopes or trees.",
        _ => "The houses around it look tidy and welcoming.",
    };

    /// <summary>Gets when a plot was visited, such as "Visited today", "Visited yesterday" or "Visited 3 days ago".</summary>
    public static string VisitedText(DateTimeOffset visitedAt, DateTimeOffset now)
    {
        var days = (now.ToLocalTime().Date - visitedAt.ToLocalTime().Date).Days;
        return days switch
        {
            <= 0 => "Visited today",
            1 => "Visited yesterday",
            < 60 => $"Visited {days} days ago",
            _ => $"Visited {days / 30} months ago",
        };
    }
}

/// <summary>A plot the player is keeping an eye on.</summary>
public sealed class WatchedPlot
{
    /// <summary>Gets or sets the plot's id.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the world the plot is on.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the district.</summary>
    public ResidentialDistrict District { get; set; }

    /// <summary>Gets or sets the ward, 1 to 30.</summary>
    public int Ward { get; set; }

    /// <summary>Gets or sets the plot, 1 to 60.</summary>
    public int Plot { get; set; }

    /// <summary>Gets or sets the plot size.</summary>
    public PlotSize Size { get; set; }

    /// <summary>Gets or sets the price last seen on the placard, in gil.</summary>
    public long LastPrice { get; set; }

    /// <summary>Gets or sets whether free companies could enter when last seen.</summary>
    public bool AllowsFreeCompany { get; set; }

    /// <summary>Gets or sets whether private buyers could enter when last seen.</summary>
    public bool AllowsPersonal { get; set; }

    /// <summary>Gets or sets when the plot was added.</summary>
    public DateTimeOffset AddedAt { get; set; }

    /// <summary>Gets or sets when the placard was last seen.</summary>
    public DateTimeOffset LastSeenAt { get; set; }

    /// <summary>Gets or sets how much the player wants this plot, which the entry planner weighs against its chance.</summary>
    public PlotWant Want { get; set; }

    /// <summary>Gets or sets the player's own note about the plot.</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Gets or sets when the player last opened the plot's placard in person, or null if they never have.</summary>
    public DateTimeOffset? VisitedAt { get; set; }

    /// <summary>Gets or sets the viewing checklist items the plot has.</summary>
    public List<ViewingItem> Ticked { get; set; } = [];

    /// <summary>Gets or sets the viewing checklist items the plot doesn't have.</summary>
    public List<ViewingItem> Crossed { get; set; } = [];

    /// <summary>Gets or sets the screenshots attached to the plot, oldest first.</summary>
    public List<PlotPhoto> Photos { get; set; } = [];

    /// <summary>Gets the marked checklist items in checklist order, ticked or crossed.</summary>
    public IEnumerable<(ViewingItem Item, bool Yes)> Marks => Viewing.All
        .Where(i => Ticked.Contains(i) || Crossed.Contains(i))
        .Select(i => (i, Ticked.Contains(i)));

    /// <summary>Gets how a checklist item is marked.</summary>
    public ViewingMark MarkOf(ViewingItem item) => Ticked.Contains(item) ? ViewingMark.Yes : Crossed.Contains(item) ? ViewingMark.No : ViewingMark.None;

    /// <summary>Moves a checklist item on: unmarked, then ticked, then crossed, then unmarked again.</summary>
    public ViewingMark Cycle(ViewingItem item)
    {
        var next = MarkOf(item) switch
        {
            ViewingMark.None => ViewingMark.Yes,
            ViewingMark.Yes => ViewingMark.No,
            _ => ViewingMark.None,
        };
        Ticked.Remove(item);
        Crossed.Remove(item);
        if (next == ViewingMark.Yes)
        {
            Ticked.Add(item);
        }
        else if (next == ViewingMark.No)
        {
            Crossed.Add(item);
        }

        return next;
    }

    /// <summary>Gets how much a plot's chance counts for in the entry planner: favourites double, backups half.</summary>
    public static double WeightOf(PlotWant want) => want switch
    {
        PlotWant.Favourite => 2.0,
        PlotWant.Backup => 0.5,
        _ => 1.0,
    };

    /// <summary>Gets a short name for a want level.</summary>
    public static string NameOf(PlotWant want) => want switch
    {
        PlotWant.Favourite => "Favourite",
        PlotWant.Backup => "Backup",
        _ => "Would like",
    };

    /// <summary>Gets a short label such as "Mist, Ward 12, Plot 19".</summary>
    public string Label => $"{HousingInfo.Name(District)}, Ward {Ward}, Plot {Plot}";

    /// <summary>Gets a value indicating whether this is the given address.</summary>
    public bool IsAt(string world, ResidentialDistrict district, int ward, int plot) =>
        string.Equals(World, world, StringComparison.OrdinalIgnoreCase) && District == district && Ward == ward && Plot == plot;
}
