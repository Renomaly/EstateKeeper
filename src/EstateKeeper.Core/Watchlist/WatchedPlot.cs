using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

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

/// <summary>The first, fixed checklist items (testing builds 0.1.0.315-321); only read to carry old ticks over.</summary>
public enum ViewingItem
{
    /// <summary>Close to friends' homes or the Free Company house.</summary>
    NearFriends = 0,

    /// <summary>A view the player likes.</summary>
    NiceView = 1,

    /// <summary>In the district the player likes best.</summary>
    PreferredDistrict = 2,

    /// <summary>A short walk to the ward's market board.</summary>
    MarketBoardClose = 3,

    /// <summary>Suitable as a temporary home before relocating.</summary>
    UpgradePotential = 4,

    /// <summary>Close to the ward's shops and other handy spots.</summary>
    NearAmenities = 5,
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

/// <summary>Visit wording for the viewing checklist.</summary>
public static class Viewing
{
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

    /// <summary>Gets or sets old fixed-checklist ticks, carried over to <see cref="Yes"/> on load.</summary>
    public List<ViewingItem> Ticked { get; set; } = [];

    /// <summary>Gets or sets old fixed-checklist crosses, carried over to <see cref="No"/> on load.</summary>
    public List<ViewingItem> Crossed { get; set; } = [];

    /// <summary>Gets or sets the checklist criteria the plot has.</summary>
    public List<Guid> Yes { get; set; } = [];

    /// <summary>Gets or sets the checklist criteria the plot doesn't have.</summary>
    public List<Guid> No { get; set; } = [];

    /// <summary>Gets or sets the screenshots attached to the plot, oldest first.</summary>
    public List<PlotPhoto> Photos { get; set; } = [];

    /// <summary>Gets a value indicating whether any criterion is ticked or crossed.</summary>
    public bool HasMarks => Yes.Count > 0 || No.Count > 0;

    /// <summary>Gets a value indicating whether the player has written, ticked, visited or photographed anything here.</summary>
    public bool HasNotes => HasMarks || Note.Length > 0 || VisitedAt is not null || Photos.Count > 0;

    /// <summary>Gets the marked criteria in checklist order, ticked or crossed.</summary>
    public IEnumerable<(ViewingCriterion Criterion, bool Yes)> Marks(IEnumerable<ViewingCriterion> checklist) => checklist
        .Where(c => Yes.Contains(c.Id) || No.Contains(c.Id))
        .Select(c => (c, Yes.Contains(c.Id)));

    /// <summary>Gets how a criterion is marked.</summary>
    public ViewingMark MarkOf(Guid criterion) => Yes.Contains(criterion) ? ViewingMark.Yes : No.Contains(criterion) ? ViewingMark.No : ViewingMark.None;

    /// <summary>Moves a criterion on: unmarked, then ticked, then crossed, then unmarked again.</summary>
    public ViewingMark Cycle(Guid criterion)
    {
        var next = MarkOf(criterion) switch
        {
            ViewingMark.None => ViewingMark.Yes,
            ViewingMark.Yes => ViewingMark.No,
            _ => ViewingMark.None,
        };
        Yes.Remove(criterion);
        No.Remove(criterion);
        if (next == ViewingMark.Yes)
        {
            Yes.Add(criterion);
        }
        else if (next == ViewingMark.No)
        {
            No.Add(criterion);
        }

        return next;
    }

    /// <summary>Clears a criterion's tick or cross. Returns whether it had one.</summary>
    public bool Clear(Guid criterion) => Yes.Remove(criterion) | No.Remove(criterion);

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

    /// <summary>Gets a rating as every window says it, or null for a plot like the others. A property would be saved with the plot.</summary>
    /// <param name="want">How much the player wants it.</param>
    public static StatusText? RatingOf(PlotWant want) => want switch
    {
        PlotWant.Favourite => new(NameOf(want), Tone.Plain, "A favourite on your watchlist."),
        PlotWant.Backup => new(NameOf(want), Tone.Plain, "Only worth it when the chance is clearly better."),
        _ => null,
    };

    /// <summary>Gets a short label such as "Mist, Ward 12, Plot 19".</summary>
    public string Label => HousingInfo.Address(District, Ward, Plot);

    /// <summary>Gets a value indicating whether this is the given address.</summary>
    public bool IsAt(string world, ResidentialDistrict district, int ward, int plot) =>
        string.Equals(World, world, StringComparison.OrdinalIgnoreCase) && District == district && Ward == ward && Plot == plot;
}
