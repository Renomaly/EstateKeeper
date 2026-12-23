using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Live;

/// <summary>Where a plot's lottery stands, per PaissaDB.</summary>
public enum LottoPhase
{
    /// <summary>Not known, or first come, first served.</summary>
    Unknown = 0,

    /// <summary>Accepting entries.</summary>
    Entry = 1,

    /// <summary>Results period.</summary>
    Results = 2,

    /// <summary>Unavailable until the next entry period.</summary>
    Unavailable = 3,
}

/// <summary>An open plot on a world, as last reported by PaissaDB. Ward and plot are 1-based like the game shows.</summary>
public sealed class LivePlot
{
    /// <summary>Gets or sets the world name.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the district.</summary>
    public ResidentialDistrict District { get; set; }

    /// <summary>Gets or sets the ward, 1 to 30.</summary>
    public int Ward { get; set; }

    /// <summary>Gets or sets the plot, 1 to 60.</summary>
    public int Plot { get; set; }

    /// <summary>Gets or sets the size.</summary>
    public PlotSize Size { get; set; }

    /// <summary>Gets or sets the price.</summary>
    public long Price { get; set; }

    /// <summary>Gets or sets a value indicating whether it is sold by lottery.</summary>
    public bool IsLottery { get; set; }

    /// <summary>Gets or sets a value indicating whether free companies may buy it.</summary>
    public bool AllowsFreeCompany { get; set; }

    /// <summary>Gets or sets a value indicating whether individuals may buy it.</summary>
    public bool AllowsPersonal { get; set; }

    /// <summary>Gets or sets the current entry count, if known.</summary>
    public int? Entries { get; set; }

    /// <summary>Gets or sets the lottery phase.</summary>
    public LottoPhase Phase { get; set; }

    /// <summary>Gets or sets when the lottery phase ends.</summary>
    public DateTimeOffset? PhaseUntil { get; set; }

    /// <summary>Gets or sets when PaissaDB first saw it open.</summary>
    public DateTimeOffset FirstSeen { get; set; }

    /// <summary>Gets or sets when PaissaDB last saw it.</summary>
    public DateTimeOffset LastUpdated { get; set; }

    /// <summary>Gets a short label such as "Mist, Ward 12, Plot 19".</summary>
    public string Label => $"{HousingInfo.Name(District)}, Ward {Ward}, Plot {Plot}";

    /// <summary>Gets a value indicating whether this is the given address.</summary>
    public bool IsAt(string world, ResidentialDistrict district, int ward, int plot) =>
        string.Equals(World, world, StringComparison.OrdinalIgnoreCase) && District == district && Ward == ward && Plot == plot;
}

/// <summary>A world's open plots and when they were fetched.</summary>
public sealed class LiveWorld
{
    /// <summary>Gets or sets the world name.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets when PaissaDB was last asked.</summary>
    public DateTimeOffset FetchedAt { get; set; }

    /// <summary>Gets or sets when the player last looked at the open plots list, for "new" flags.</summary>
    public DateTimeOffset? LastViewedAt { get; set; }

    /// <summary>Gets or sets the open plots.</summary>
    public List<LivePlot> Plots { get; set; } = [];

    /// <summary>Gets or sets a number that goes up whenever a plot changes this session (feed events, placard reads), so views rebuild at once.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Revision { get; set; }
}

/// <summary>Turns PaissaDB responses into <see cref="LivePlot"/>s.</summary>
public static class PaissaMapping
{
    private static readonly Dictionary<string, ResidentialDistrict> Districts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Mist"] = ResidentialDistrict.Mist,
        ["The Lavender Beds"] = ResidentialDistrict.LavenderBeds,
        ["Lavender Beds"] = ResidentialDistrict.LavenderBeds,
        ["The Goblet"] = ResidentialDistrict.Goblet,
        ["Goblet"] = ResidentialDistrict.Goblet,
        ["Shirogane"] = ResidentialDistrict.Shirogane,
        ["Empyreum"] = ResidentialDistrict.Empyreum,
    };

    /// <summary>Maps a world response. Districts with unknown names and out-of-range plots are skipped.</summary>
    public static LiveWorld ToLive(PaissaWorld world, DateTimeOffset fetchedAt)
    {
        ArgumentNullException.ThrowIfNull(world);
        var live = new LiveWorld { World = world.Name, FetchedAt = fetchedAt };
        foreach (var district in world.Districts)
        {
            if ((DistrictNamed(district.Name) ?? DistrictWithId(district.Id)) is not { } d)
            {
                continue;
            }

            foreach (var p in district.OpenPlots)
            {
                if (ToPlot(world.Name, d, p) is { } plot)
                {
                    live.Plots.Add(plot);
                }
            }
        }

        return live;
    }

    /// <summary>Gets the district for a PaissaDB district name, if it is one EstateKeeper knows.</summary>
    public static ResidentialDistrict? DistrictNamed(string name) => Districts.TryGetValue(name.Trim(), out var d) ? d : null;

    /// <summary>Gets the district for a PaissaDB district id (the game's territory id), if known.</summary>
    public static ResidentialDistrict? DistrictWithId(int id) => id switch
    {
        339 => ResidentialDistrict.Mist,
        340 => ResidentialDistrict.LavenderBeds,
        341 => ResidentialDistrict.Goblet,
        641 => ResidentialDistrict.Shirogane,
        979 => ResidentialDistrict.Empyreum,
        _ => null,
    };

    /// <summary>Maps one PaissaDB plot, or returns null when it is out of range.</summary>
    public static LivePlot? ToPlot(string world, ResidentialDistrict district, PaissaPlot p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var ward = p.WardNumber + 1;
        var number = p.PlotNumber + 1;
        if (ward is < 1 or > HousingInfo.Wards || number is < 1 or > HousingInfo.PlotsPerWard || p.Size is < 0 or > 2)
        {
            return null;
        }

        // A time no clock can show would throw while mapping; such a plot is skipped like any other out-of-range one.
        DateTimeOffset? phaseUntil = null;
        if (p.LottoPhaseUntil is { } until)
        {
            if (until is < MinUnixSeconds or > MaxUnixSeconds)
            {
                return null;
            }

            phaseUntil = DateTimeOffset.FromUnixTimeSeconds(until);
        }

        if (FromUnix(p.FirstSeenTime) is not { } firstSeen || FromUnix(p.LastUpdatedTime) is not { } lastUpdated)
        {
            return null;
        }

        return new LivePlot
        {
            World = world,
            District = district,
            Ward = ward,
            Plot = number,
            Size = (PlotSize)p.Size,
            Price = p.Price,
            IsLottery = (p.PurchaseSystem & 1) != 0,
            AllowsFreeCompany = (p.PurchaseSystem & 2) != 0,
            AllowsPersonal = (p.PurchaseSystem & 4) != 0,
            Entries = p.LottoEntries,
            Phase = p.LottoPhase is >= 1 and <= 3 ? (LottoPhase)p.LottoPhase.Value : LottoPhase.Unknown,
            PhaseUntil = phaseUntil,
            FirstSeen = firstSeen,
            LastUpdated = lastUpdated,
        };
    }

    // The range DateTimeOffset can hold (years 1 to 9999).
    private const long MinUnixSeconds = -62_135_596_800;
    private const long MaxUnixSeconds = 253_402_300_799;

    /// <summary>Converts PaissaDB's unix seconds, or returns null when they are out of range or not a number.</summary>
    public static DateTimeOffset? FromUnix(double seconds) =>
        double.IsFinite(seconds) && seconds is >= MinUnixSeconds and <= MaxUnixSeconds
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds * 1000))
            : null;
}
