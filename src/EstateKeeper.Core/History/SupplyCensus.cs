using System.Globalization;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.History;

/// <summary>One plot that was open for the lottery in a period.</summary>
/// <param name="District">The district.</param>
/// <param name="Ward">The ward, 1-based.</param>
/// <param name="Plot">The plot, 1-based.</param>
/// <param name="Size">The size.</param>
/// <param name="Personal">Whether private buyers could enter.</param>
/// <param name="FreeCompany">Whether Free Companies could enter.</param>
/// <param name="Price">The price, or 0 when unknown.</param>
public readonly record struct SupplyPlot(ResidentialDistrict District, int Ward, int Plot, PlotSize? Size, bool Personal, bool FreeCompany, long Price)
{
    /// <summary>Encodes the plot compactly for storage: "district:ward:plot:size:buyers:price".</summary>
    public string Encode() => string.Create(CultureInfo.InvariantCulture, $"{(int)District}:{Ward}:{Plot}:{(Size is { } s ? (int)s : -1)}:{(Personal ? 1 : 0) | (FreeCompany ? 2 : 0)}:{Price}");

    /// <summary>Decodes a stored plot, or null when it can't be read.</summary>
    public static SupplyPlot? Decode(string text)
    {
        var parts = (text ?? string.Empty).Split(':');
        if (parts.Length != 6
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var district)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ward)
            || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var plot)
            || !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var size)
            || !int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var buyers)
            || !long.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var price))
        {
            return null;
        }

        return new SupplyPlot((ResidentialDistrict)district, ward, plot, size < 0 ? null : (PlotSize)size, (buyers & 1) != 0, (buyers & 2) != 0, price);
    }
}

/// <summary>
/// Every lottery plot open on one world in one lottery period, taken from a full world download (not from single
/// change events, which only show the plots that changed). Lottery plots don't come and go during a period, so one
/// full download in the entry or results period describes the whole period's supply.
/// </summary>
public sealed class SupplyCensus
{
    /// <summary>Gets or sets the world.</summary>
    public string World { get; set; } = string.Empty;

    /// <summary>Gets or sets the world's data centre, when known.</summary>
    public string? DataCenter { get; set; }

    /// <summary>Gets or sets the start of the entry period it describes.</summary>
    public DateTimeOffset CycleStart { get; set; }

    /// <summary>Gets or sets when the download was made.</summary>
    public DateTimeOffset ObservedAt { get; set; }

    /// <summary>Gets or sets the open lottery plots, encoded (see <see cref="SupplyPlot.Encode"/>).</summary>
    public List<string> Plots { get; set; } = [];

    /// <summary>Gets a copy filed under another period start (see <see cref="LotteryHistory.MovePeriod"/>).</summary>
    internal SupplyCensus InPeriod(DateTimeOffset cycleStart)
    {
        var copy = (SupplyCensus)MemberwiseClone();
        copy.CycleStart = cycleStart;
        return copy;
    }

    /// <summary>Gets the decoded plots.</summary>
    public IEnumerable<SupplyPlot> Open => Plots.Select(SupplyPlot.Decode).OfType<SupplyPlot>();

    /// <summary>
    /// Builds a census from a full world download, or null when the download isn't in a lottery period or holds no
    /// lottery plots (an empty answer is more likely a fault than a world with nothing open).
    /// </summary>
    public static SupplyCensus? From(string world, string? dataCenter, IEnumerable<LivePlot> plots, LotteryClock clock, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(plots);
        ArgumentNullException.ThrowIfNull(clock);
        var lottery = plots.Where(p => p is { IsLottery: true, Phase: LottoPhase.Entry or LottoPhase.Results }).ToList();
        if (lottery.Count == 0)
        {
            return null;
        }

        return new SupplyCensus
        {
            World = world,
            DataCenter = dataCenter,
            CycleStart = clock.CycleAt(at).EntryStartsAt,
            ObservedAt = at,
            Plots = lottery
                .Select(p => new SupplyPlot(p.District, p.Ward, p.Plot, p.Size, p.AllowsPersonal, p.AllowsFreeCompany, Math.Max(0, p.Price)).Encode())
                .Distinct(StringComparer.Ordinal)
                .ToList(),
        };
    }
}
