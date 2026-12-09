using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Watchlist;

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

    /// <summary>Gets a short label such as "Mist, Ward 12, Plot 19".</summary>
    public string Label => $"{HousingInfo.Name(District)}, Ward {Ward}, Plot {Plot}";

    /// <summary>Gets a value indicating whether this is the given address.</summary>
    public bool IsAt(string world, ResidentialDistrict district, int ward, int plot) =>
        string.Equals(World, world, StringComparison.OrdinalIgnoreCase) && District == district && Ward == ward && Plot == plot;
}
