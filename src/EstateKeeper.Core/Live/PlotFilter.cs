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
