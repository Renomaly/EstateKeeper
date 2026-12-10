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
