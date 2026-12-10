using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Planning;

/// <summary>The player's own entry assumptions for one plot in one lottery period, set in the plot's details.</summary>
public sealed class OddsAssumption
{
    /// <summary>Gets or sets the world.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the district.</summary>
    public ResidentialDistrict District { get; set; }

    /// <summary>Gets or sets the ward.</summary>
    public int Ward { get; set; }

    /// <summary>Gets or sets the plot.</summary>
    public int Plot { get; set; }

    /// <summary>Gets or sets the start of the entry period these apply to; they are dropped when it ends.</summary>
    public DateTimeOffset CycleStart { get; set; }

    /// <summary>Gets or sets entries already submitted, or null to use the entries recorded in the Lottery tab.</summary>
    public int? Submitted { get; set; }

    /// <summary>Gets or sets more entries planned (other characters, or a Free Company).</summary>
    public int Planned { get; set; }

    /// <summary>Gets or sets whether the submitted entries are already in the reported count.</summary>
    public CountedChoice Counted { get; set; }

    /// <summary>Gets whether this is the given plot.</summary>
    public bool IsAt(string world, ResidentialDistrict district, int ward, int plot) =>
        World.Equals(world, StringComparison.OrdinalIgnoreCase) && District == district && Ward == ward && Plot == plot;

    /// <summary>Gets whether every setting is the default, so it needn't be kept.</summary>
    public bool IsDefault => Submitted is null && Planned == 0 && Counted == CountedChoice.Auto;
}
