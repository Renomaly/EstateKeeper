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

/// <summary>Which lottery cycle the Browse list shows (Renomaly's approved concept, 2026-12-12).</summary>
public enum PlotCycle
{
    /// <summary>Every plot.</summary>
    All,

    /// <summary>Plots accepting entries now.</summary>
    This,

    /// <summary>Plots that can only be entered when entries reopen.</summary>
    Next,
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

    /// <summary>Gets or sets a value indicating whether to show only lottery plots that open at the next entry period.</summary>
    public bool NextCycleOnly { get; set; }

    /// <summary>Gets or sets the Browse cycle chips: All, This cycle (accepting entries) or Next cycle (opens when entries reopen).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public PlotCycle Cycle
    {
        get => NextCycleOnly ? PlotCycle.Next : EnterableOnly ? PlotCycle.This : PlotCycle.All;
        set
        {
            EnterableOnly = value == PlotCycle.This;
            NextCycleOnly = value == PlotCycle.Next;
        }
    }

    /// <summary>Gets or sets how the browser orders plots.</summary>
    public PlotSort Sort { get; set; }

    /// <summary>Gets a value indicating whether anything narrows the list (the sort order doesn't count).</summary>
    public bool HasFilters => Districts.Count > 0 || Sizes.Count > 0 || MaxPrice > 0 || Buyer != BuyerFilter.Any || Cycle != PlotCycle.This;

    /// <summary>Gets how many of the options behind the Filters button are in use.</summary>
    public int ExtraFilterCount => MaxPrice > 0 ? 1 : 0;

    /// <summary>Gets a copy that can be changed without touching this one.</summary>
    public PlotFilter Clone() => new()
    {
        Districts = [.. Districts],
        Sizes = [.. Sizes],
        MaxPrice = MaxPrice,
        Buyer = Buyer,
        EnterableOnly = EnterableOnly,
        NextCycleOnly = NextCycleOnly,
        Sort = Sort,
    };

    /// <summary>Copies every setting, sort included, from another filter.</summary>
    public void CopyFrom(PlotFilter other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Districts = [.. other.Districts];
        Sizes = [.. other.Sizes];
        MaxPrice = other.MaxPrice;
        Buyer = other.Buyer;
        EnterableOnly = other.EnterableOnly;
        NextCycleOnly = other.NextCycleOnly;
        Sort = other.Sort;
    }

    /// <summary>Clears every filter and keeps the sort order.</summary>
    public void Reset()
    {
        Districts = [];
        Sizes = [];
        MaxPrice = 0;
        Buyer = BuyerFilter.Any;
        EnterableOnly = true;
        NextCycleOnly = false;
    }

    /// <summary>Says whether another filter shows the same plots in the same order (list order doesn't matter).</summary>
    public bool SameAs(PlotFilter other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Districts.ToHashSet().SetEquals(other.Districts)
            && Sizes.ToHashSet().SetEquals(other.Sizes)
            && MaxPrice == other.MaxPrice
            && Buyer == other.Buyer
            && EnterableOnly == other.EnterableOnly
            && NextCycleOnly == other.NextCycleOnly
            && Sort == other.Sort;
    }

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

    /// <summary>
    /// Gets a value indicating whether a plot shows in the Plots tab's Browse list, with its cycle chips counted the way
    /// xiv-housing.com counts them (Renomaly, 2026-12-14). In the results period, This cycle holds only the plots
    /// PaissaDB has seen in the draw: results phase, or last scanned while the entry period that just closed was open
    /// (its entry phase ended when <paramref name="entriesClosedAt"/> did, so it is being drawn now). Every other lottery
    /// plot relists, so it is Next cycle, including entry phases from older cycles and plots with no phase. In the entry period, This cycle holds every
    /// plot taking entries, including plots whose recorded phase has ended (all plots reopen); Next cycle holds plots
    /// PaissaDB still lists as unavailable. In either period, a plot last seen with entries in a draw that has already
    /// finished was almost certainly won, so it shows only under All. Goals and recommendations keep using <see cref="Matches"/>.
    /// </summary>
    public bool MatchesBrowse(LivePlot plot, DateTimeOffset now, bool resultsPeriod, DateTimeOffset? entriesClosedAt = null)
    {
        ArgumentNullException.ThrowIfNull(plot);
        if (!MatchesIgnoringCycle(plot))
        {
            return false;
        }

        if (Cycle == PlotCycle.All)
        {
            return true;
        }

        var ended = plot.PhaseUntil is { } until && until <= now;
        var inCurrentDraw = resultsPeriod && ((plot.Phase == LottoPhase.Results && !ended) || InClosedEntry(plot, entriesClosedAt));
        if (plot.IsLottery && !inCurrentDraw && WonInEarlierDraw(plot, ended))
        {
            return false;
        }

        var thisCycle = !plot.IsLottery || (resultsPeriod
            ? inCurrentDraw
            : plot.Phase is LottoPhase.Entry or LottoPhase.Unknown || ended);
        return Cycle == PlotCycle.This ? thisCycle : plot.IsLottery && !thisCycle;
    }

    // PaissaDB keeps a plot's last scanned phase until someone passes it again, and only drops a sold plot once its
    // ward is scanned. A plot last seen with entries in a draw that has finished almost always had a winner: of the
    // 1,194 plots in the draw that closed on 12 Dec 2026, only 64 were later seen taking entries (25 of them had no
    // entries). So it belongs to neither cycle and shows only under All until PaissaDB catches up. Unavailable plots
    // and plots with no entries were never won, so they still relist.
    private static bool WonInEarlierDraw(LivePlot plot, bool ended) =>
        ended
        && plot.Phase is LottoPhase.Entry or LottoPhase.Results
        && plot.Entries is > 0;

    // A placard read during the entry period records that period's close as its phase end; allow a day either way for
    // the clock's estimate. Cycles are nine days apart, so an older cycle's entry phase never falls inside.
    private static bool InClosedEntry(LivePlot plot, DateTimeOffset? entriesClosedAt) =>
        plot.Phase == LottoPhase.Entry
        && entriesClosedAt is { } closed
        && plot.PhaseUntil is { } until
        && (until - closed).Duration() <= TimeSpan.FromDays(1);

    private bool MatchesIgnoringCycle(LivePlot plot)
    {
        var cycle = Cycle;
        try
        {
            Cycle = PlotCycle.All;
            return Matches(plot);
        }
        finally
        {
            Cycle = cycle;
        }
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
            && (!EnterableOnly || !plot.IsLottery || plot.Phase is LottoPhase.Entry or LottoPhase.Unknown)
            && (!NextCycleOnly || (plot.IsLottery && plot.Phase == LottoPhase.Unavailable));
    }
}
