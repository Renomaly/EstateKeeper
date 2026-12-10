using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Live;

/// <summary>Which buyers a filter looks for.</summary>
public enum BuyerFilter
{
    /// <summary>Any plot.</summary>
    Any,

    /// <summary>Plots individuals may buy.</summary>
    Personal,

    /// <summary>Plots free companies may buy.</summary>
    FreeCompany,
}

/// <summary>How the plot browser orders plots.</summary>
public enum PlotSort
{
    /// <summary>Best projected odds first (the plot browser ranks with predictions; without them, fewest entries first).</summary>
    BestOdds,

    /// <summary>Lowest price first.</summary>
    Cheapest,

    /// <summary>Most recently opened first.</summary>
    Newest,

    /// <summary>By district, ward and plot.</summary>
    Location,

    /// <summary>Fewest entries expected by the close.</summary>
    LowestProjected,

    /// <summary>Fewest entries reported now.</summary>
    LowestCurrent,

    /// <summary>Plots that usually draw the fewest entries.</summary>
    LowestHistorical,

    /// <summary>Most reliable predictions first.</summary>
    HighestConfidence,

    /// <summary>Best projected odds among plots the player's gil covers.</summary>
    BestOddsInBudget,

    /// <summary>Least projected competition compared with other open plots of the same size and buyers.</summary>
    RelativeCompetition,

    /// <summary>Plots that could replace a house the player owns.</summary>
    Relocation,
}

/// <summary>The player's filter for open plots. Empty sets mean "any".</summary>
public sealed class PlotFilter
{
    /// <summary>Gets or sets the districts to show; empty for all.</summary>
    public List<ResidentialDistrict> Districts { get; set; } = [];

    /// <summary>Gets or sets the sizes to show; empty for all.</summary>
    public List<PlotSize> Sizes { get; set; } = [];

    /// <summary>Gets or sets the highest price to show, or 0 for no limit.</summary>
    public long MaxPrice { get; set; }

    /// <summary>Gets or sets who must be able to buy the plot.</summary>
    public BuyerFilter Buyer { get; set; }

    /// <summary>Gets or sets a value indicating whether to show only lottery plots that are accepting entries.</summary>
    public bool EnterableOnly { get; set; } = true;

    /// <summary>Gets or sets how the browser orders plots.</summary>
    public PlotSort Sort { get; set; }

    /// <summary>Orders plots by <see cref="Sort"/>.</summary>
    public IEnumerable<LivePlot> Order(IEnumerable<LivePlot> plots)
    {
        ArgumentNullException.ThrowIfNull(plots);
        return Sort switch
        {
            PlotSort.Cheapest => plots.OrderBy(p => p.Price).ThenBy(p => p.District).ThenBy(p => p.Ward).ThenBy(p => p.Plot),
            PlotSort.Newest => plots.OrderByDescending(p => p.FirstSeen).ThenBy(p => p.Price),
            PlotSort.Location => plots.OrderBy(p => p.District).ThenBy(p => p.Ward).ThenBy(p => p.Plot),
            _ => plots
                .OrderBy(p => p.IsLottery && p.Phase == LottoPhase.Entry ? p.Entries ?? int.MaxValue - 1 : int.MaxValue)
                .ThenBy(p => p.Price),
        };
    }

    /// <summary>Gets a value indicating whether a plot passes the filter.</summary>
    public bool Matches(LivePlot plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        return (Districts.Count == 0 || Districts.Contains(plot.District))
            && (Sizes.Count == 0 || Sizes.Contains(plot.Size))
            && (MaxPrice <= 0 || plot.Price <= MaxPrice)
            && Buyer switch
            {
                BuyerFilter.Personal => plot.AllowsPersonal,
                BuyerFilter.FreeCompany => plot.AllowsFreeCompany,
                _ => true,
            }
            && (!EnterableOnly || !plot.IsLottery || plot.Phase is LottoPhase.Entry or LottoPhase.Unknown);
    }
}
