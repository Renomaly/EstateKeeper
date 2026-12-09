using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Planning;

/// <summary>Version 1 storage: how many entries a lottery plot had at one moment. Kept only so old files can be migrated.</summary>
public sealed class EntrySnapshot
{
    /// <summary>Gets or sets the world.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the district.</summary>
    public ResidentialDistrict District { get; set; }

    /// <summary>Gets or sets the ward, 1 to 30.</summary>
    public int Ward { get; set; }

    /// <summary>Gets or sets the plot, 1 to 60.</summary>
    public int Plot { get; set; }

    /// <summary>Gets or sets the start of the entry period it belongs to.</summary>
    public DateTimeOffset CycleStart { get; set; }

    /// <summary>Gets or sets when the count was seen.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>Gets or sets the entry count.</summary>
    public int Entries { get; set; }

    /// <summary>Gets or sets the plot's size, or null in snapshots logged before sizes were kept.</summary>
    public PlotSize? Size { get; set; }

    /// <summary>Gets or sets whether individuals may buy the plot, or null if not logged.</summary>
    public bool? Personal { get; set; }

    /// <summary>Gets or sets whether free companies may buy the plot, or null if not logged.</summary>
    public bool? FreeCompany { get; set; }

    /// <summary>Gets a value indicating whether this is the given plot.</summary>
    public bool IsAt(string world, ResidentialDistrict district, int ward, int plot) =>
        string.Equals(World, world, StringComparison.OrdinalIgnoreCase) && District == district && Ward == ward && Plot == plot;
}
