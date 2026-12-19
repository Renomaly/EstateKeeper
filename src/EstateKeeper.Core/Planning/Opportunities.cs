using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Planning;

/// <summary>How a reason line reads for the player: good news, a caution, or neutral.</summary>
public enum OpportunityTone
{
    /// <summary>Neutral information.</summary>
    Neutral,

    /// <summary>Points to better odds.</summary>
    Good,

    /// <summary>Points to more competition, or less reliable numbers.</summary>
    Caution,
}

/// <summary>How good a plot's projected odds are, for colouring (the odds text always says the number).</summary>
public enum OddsTier
{
    /// <summary>No projection.</summary>
    Unknown,

    /// <summary>Under 5%.</summary>
    Low,

    /// <summary>5% to under 8%.</summary>
    Fair,

    /// <summary>8% or more.</summary>
    Good,
}

/// <summary>The opportunity indicators from the Phase 7 spec. A plot can have several; rows show at most one.</summary>
[Flags]
public enum OpportunityIndicators
{
    /// <summary>Nothing stands out.</summary>
    None = 0,

    /// <summary>Good projected odds, or clearly less competition than comparable plots, on a usable projection.</summary>
    Favourable = 1,

    /// <summary>This lottery is projected well below what this plot usually gets, or bidding is slower than usual.</summary>
    LowerThanUsual = 2,

    /// <summary>This lottery is projected well above what this plot usually gets, or bidding is accelerating.</summary>
    UnusuallyHigh = 4,

    /// <summary>The plot has a history of drawing more entries than comparable plots.</summary>
    SoughtAfter = 8,

    /// <summary>Few comparable plots are open compared with usual, which concentrates demand.</summary>
    LimitedAvailability = 16,

    /// <summary>The numbers behind the projection are thin or out of date.</summary>
    Uncertain = 32,
}

/// <summary>How much evidence backs a recommendation.</summary>
public enum Evidence
{
    /// <summary>No projection.</summary>
    None,

    /// <summary>A projection with low confidence, a stale count, or little history.</summary>
    Limited,

    /// <summary>A moderate or high confidence projection from a recent count.</summary>
    Reliable,
}

/// <summary>One plot in the list of housing opportunities.</summary>
public sealed record Opportunity
{
    /// <summary>Gets the plot.</summary>
    public required LivePlot Plot { get; init; }

    /// <summary>Gets the plot's resolved availability, when the caller knows the lottery schedule.</summary>
    public PlotStatus? Status { get; init; }

    /// <summary>Gets the plot's outlook, or null for first-come plots and plots outside a lottery.</summary>
    public PlotOutlook? Outlook { get; init; }

    /// <summary>Gets the projected final others on this plot over the median of other open plots of the same size and buyers (1 = typical), or null.</summary>
    public double? Relative { get; init; }

    /// <summary>Gets how many other open plots of the same size and buyers it was compared with.</summary>
    public int ComparedWith { get; init; }

    /// <summary>Gets the indicators that apply.</summary>
    public OpportunityIndicators Indicators { get; init; }

    /// <summary>Gets how much evidence backs the projection.</summary>
    public Evidence Evidence { get; init; }

    /// <summary>Gets the single most useful reason line, such as "Lower competition than comparable plots".</summary>
    public required string Reason { get; init; }

    /// <summary>Gets how the reason reads.</summary>
    public OpportunityTone Tone { get; init; }

    /// <summary>Gets how good the projected odds are.</summary>
    public OddsTier Tier { get; init; }

    /// <summary>Gets the odds shown on the right, such as "20–33%", or "—".</summary>
    public required string Odds { get; init; }

    /// <summary>Gets the label under the odds: "Estimated winning chance", "Chance at last reported count", "First come" or "Not enough data".</summary>
    public required string OddsLabel { get; init; }

    /// <summary>Gets whether the player can buy the plot.</summary>
    public required PlotEligibility Eligibility { get; init; }

    /// <summary>Gets whether the plot fits the player's gil.</summary>
    public required BudgetFit Budget { get; init; }

    /// <summary>Gets the house this plot could replace, if any.</summary>
    public RelocationMatch? Relocation { get; init; }

    /// <summary>Gets the names of housing goals whose preferences include this plot.</summary>
    public IReadOnlyList<string> Goals { get; init; } = [];

    /// <summary>Gets plain-language explanations, most important first.</summary>
    public IReadOnlyList<string> Explanations { get; init; } = [];

    /// <summary>Gets a value indicating whether the plot is a lottery plot taking entries.</summary>
    public bool Open => Outlook is { Count.EntriesOpen: true };

    /// <summary>Gets a value indicating whether this is a favourable opportunity backed by reliable observations.</summary>
    public bool StrongOpportunity => Indicators.HasFlag(OpportunityIndicators.Favourable) && Evidence == Evidence.Reliable;

    /// <summary>Gets the odds used to rank: the projected chance, or its cautious end when the evidence is limited.</summary>
    public double? RankingChance => Outlook is not { ProjectedChance: { } c } o ? null
        : Evidence == Evidence.Limited && o.ProjectedChanceLow is { } low ? low
        : c;

    /// <summary>Gets the single badge a row shows, or null. Keeps rows to one badge at most.</summary>
    public (string Text, OpportunityTone Tone)? Badge =>
        Eligibility.Status == EligibilityStatus.Ineligible ? ("Can't buy", OpportunityTone.Caution)
        : Indicators.HasFlag(OpportunityIndicators.Favourable) ? Evidence == Evidence.Reliable ? ("Favourable opportunity", OpportunityTone.Good) : ("Possible opportunity", OpportunityTone.Neutral)
        : Indicators.HasFlag(OpportunityIndicators.UnusuallyHigh) && Evidence == Evidence.Reliable ? ("Unusually high competition", OpportunityTone.Caution)
        : null;
}

/// <summary>
/// Phase 7: turns open plots into housing opportunities. Odds come from <see cref="PlotOutlook"/> (projected final
/// count, its spread, confidence and freshness), never from the last reported count alone; comparisons use the other
/// open plots of the same size and buyers; eligibility, budget and relocation come from <see cref="HousingProfile"/>.
/// </summary>
public static class Opportunities
{
    /// <summary>Projected chance at or above which odds count as good.</summary>
    public const double GoodOdds = 0.08;

    /// <summary>Projected chance at or above which odds count as fair.</summary>
    public const double FairOdds = 0.05;

    /// <summary>Relative competition at or below which a plot is clearly quieter than comparable plots.</summary>
    public const double ClearlyLower = 0.7;

    /// <summary>Relative competition at or above which a plot is clearly busier than comparable plots.</summary>
    public const double ClearlyHigher = 1.4;

    /// <summary>Comparable open plots needed before a comparison is made.</summary>
    public const int MinimumComparable = 3;

    /// <summary>Builds opportunities for every plot given (pass all open plots on a world, so comparisons see the whole market).</summary>
    /// <param name="plots">The plots and their outlooks.</param>
    /// <param name="profile">What EstateKeeper knows about the player.</param>
    /// <param name="status">Resolves each plot's availability; without it, plots without an outlook read as not taking entries.</param>
    public static IReadOnlyList<Opportunity> Build(IEnumerable<(LivePlot Plot, PlotOutlook? Outlook)> plots, HousingProfile profile, Func<LivePlot, PlotStatus>? status = null)
    {
        ArgumentNullException.ThrowIfNull(plots);
        ArgumentNullException.ThrowIfNull(profile);
        var list = plots.ToList();

        // Projected others at the close for each open lottery plot, by world, size and buyers.
        var groups = list
            .Where(p => p.Outlook is { Count.EntriesOpen: true, OthersAtClose: not null })
            .GroupBy(p => GroupOf(p.Plot))
            .ToDictionary(g => g.Key, g => g.Select(p => (p.Plot, Likely: (double)p.Outlook!.OthersAtClose!.Likely)).ToList());

        return list.Select(p =>
        {
            double? relative = null;
            var compared = 0;
            if (p.Outlook is { Count.EntriesOpen: true, OthersAtClose: { } mine } && groups.TryGetValue(GroupOf(p.Plot), out var all))
            {
                var others = all.Where(o => !ReferenceEquals(o.Plot, p.Plot)).Select(o => o.Likely).ToList();
                compared = others.Count;
                if (others.Count >= MinimumComparable)
                {
                    relative = (mine.Likely + 1.0) / (Median(others) + 1.0);
                }
            }

            return Describe(p.Plot, p.Outlook, relative, compared, profile, status?.Invoke(p.Plot));
        }).ToList();
    }

    /// <summary>Describes one plot. <paramref name="relative"/> is its competition against comparable open plots (1 = typical).</summary>
    public static Opportunity Describe(LivePlot plot, PlotOutlook? outlook, double? relative, int comparedWith, HousingProfile profile, PlotStatus? status = null)
    {
        ArgumentNullException.ThrowIfNull(plot);
        ArgumentNullException.ThrowIfNull(profile);
        var eligibility = profile.Eligibility(plot);
        var relocation = profile.Relocation(plot);
        var budget = profile.Budget(plot, relocation);
        var goals = profile.GoalsFor(plot).Select(g => g.Name).ToList();

        var evidence = EvidenceOf(outlook);
        var indicators = IndicatorsOf(outlook, relative, evidence);
        var (reason, tone) = !plot.IsLottery ? ("First come, first served", OpportunityTone.Neutral)
            : outlook is null ? (status?.Label ?? "Not taking entries right now", status?.Status == PlotAvailabilityStatus.AwaitingConfirmation ? OpportunityTone.Caution : OpportunityTone.Neutral)
            : ReasonFor(outlook, relative);
        if (eligibility.Status == EligibilityStatus.Ineligible)
        {
            (reason, tone) = (eligibility.Reason, OpportunityTone.Caution);
        }

        var chance = outlook?.ProjectedChance;
        var tier = chance is not { } c ? OddsTier.Unknown : c >= GoodOdds ? OddsTier.Good : c >= FairOdds ? OddsTier.Fair : OddsTier.Low;
        var (odds, label) = !plot.IsLottery ? ("—", "First come")
            : outlook?.ProjectedChanceLow is not null ? (outlook.ProjectedOddsText, "Estimated winning chance")
            : outlook?.CurrentChance is not null ? (outlook.CurrentOddsText, "Chance if entries closed now")
            : ("—", "Not enough data");

        var opportunity = new Opportunity
        {
            Plot = plot,
            Outlook = outlook,
            Relative = relative,
            ComparedWith = comparedWith,
            Indicators = indicators,
            Evidence = evidence,
            Reason = reason,
            Tone = tone,
            Tier = tier,
            Odds = odds,
            OddsLabel = label,
            Eligibility = eligibility,
            Budget = budget,
            Relocation = relocation,
            Goals = goals,
            Status = status,
        };
        return opportunity with { Explanations = Explain(opportunity) };
    }

    /// <summary>How much evidence a projection has: reliable needs moderate or high confidence on a recent count.</summary>
    public static Evidence EvidenceOf(PlotOutlook? outlook) => outlook switch
    {
        null or { OthersAtClose: null } => Evidence.None,
        { Confidence.Level: ConfidenceLevel.InsufficientData } => Evidence.None,
        { Freshness: CountFreshness.Recent, Confidence.Level: ConfidenceLevel.Moderate or ConfidenceLevel.High } => Evidence.Reliable,
        _ => Evidence.Limited,
    };

    /// <summary>Works out which indicators apply.</summary>
    public static OpportunityIndicators IndicatorsOf(PlotOutlook? outlook, double? relative, Evidence evidence)
    {
        if (outlook is null)
        {
            return OpportunityIndicators.None;
        }

        var found = OpportunityIndicators.None;
        if (outlook.Popularity is Popularity.HighlySought or Popularity.Popular)
        {
            found |= OpportunityIndicators.SoughtAfter;
        }

        if (!outlook.Count.EntriesOpen)
        {
            return found;
        }

        if (evidence != Evidence.Reliable)
        {
            found |= OpportunityIndicators.Uncertain;
        }

        var usual = outlook.OthersAtClose?.History is { Confidence: >= 0.3 } h ? h.Typical : (double?)null;
        var likely = outlook.OthersAtClose?.Likely;
        if (outlook.Trend == BiddingTrend.SlowerThanExpected || (likely is { } l && usual is { } u && l + 1 <= 0.7 * (u + 1)))
        {
            found |= OpportunityIndicators.LowerThanUsual;
        }

        if (outlook.Trend is BiddingTrend.Accelerating or BiddingTrend.LateSurgeExpected || (likely is { } l2 && usual is { } u2 && l2 + 1 >= 1.4 * (u2 + 1)))
        {
            found |= OpportunityIndicators.UnusuallyHigh;
        }

        if (outlook.Supply is { Known: true, UsualComparable: { } usualComparable } s && usualComparable >= 1.5 && s.Comparable <= usualComparable / 3)
        {
            found |= OpportunityIndicators.LimitedAvailability;
        }

        // Favourable needs a real projection (not just a low last count): history behind it, or a confident one.
        var grounded = evidence != Evidence.None
            && (outlook.OthersAtClose?.History is { Confidence: >= 0.3 } || outlook.Confidence.Level >= ConfidenceLevel.Moderate);
        var chance = outlook.ProjectedChance ?? 0;
        if (grounded && !found.HasFlag(OpportunityIndicators.UnusuallyHigh)
            && ((chance >= GoodOdds && relative is not >= ClearlyHigher) || (relative is <= ClearlyLower && chance >= FairOdds)))
        {
            found |= OpportunityIndicators.Favourable;
        }

        return found;
    }

    /// <summary>
    /// Picks one reason line: unreliable data first (so a good number isn't trusted blindly), then this lottery's
    /// competition compared with similar plots, bidding pace, this plot's usual demand, scarcity, then history.
    /// </summary>
    public static (string Reason, OpportunityTone Tone) ReasonFor(PlotOutlook outlook, double? relativeCompetition)
    {
        ArgumentNullException.ThrowIfNull(outlook);
        if (!outlook.Count.EntriesOpen)
        {
            return ("Entries are closed", OpportunityTone.Neutral);
        }

        if (outlook.Count.Reported is null)
        {
            return ("Entry count unavailable", OpportunityTone.Neutral);
        }

        if (outlook.Freshness == CountFreshness.Stale)
        {
            return ("Entry count may be out of date", OpportunityTone.Caution);
        }

        if (outlook.Confidence.Level == ConfidenceLevel.InsufficientData || outlook.OthersAtClose is null)
        {
            return ("Not enough data to project yet", OpportunityTone.Neutral);
        }

        if (relativeCompetition is <= ClearlyLower)
        {
            return ("Lower competition than comparable plots", OpportunityTone.Good);
        }

        switch (outlook.Trend)
        {
            case BiddingTrend.Accelerating:
                return ("Accelerating bidding activity", OpportunityTone.Caution);
            case BiddingTrend.LateSurgeExpected:
                return ("Late surge in bidding expected", OpportunityTone.Caution);
            case BiddingTrend.SlowerThanExpected:
                return ("Slower bidding than usual", OpportunityTone.Good);
        }

        if (relativeCompetition is >= ClearlyHigher)
        {
            return ("Higher competition than comparable plots", OpportunityTone.Caution);
        }

        if (outlook.Supply is { Known: true, UsualComparable: { } usual } s && usual >= 1.5 && s.Comparable <= usual / 3)
        {
            return ("Few comparable plots open this lottery", OpportunityTone.Caution);
        }

        return outlook.Popularity switch
        {
            Popularity.VeryQuiet or Popularity.Quiet => ("Below-average historical demand", OpportunityTone.Good),
            Popularity.HighlySought or Popularity.Popular => ("Historically sought-after location", OpportunityTone.Neutral),
            Popularity.Average => ("Typical demand for plots like this", OpportunityTone.Neutral),
            _ => (outlook.OthersAtClose.History is { Confidence: >= 0.3 } ? "Typical demand for plots like this" : "Little history for this plot yet", OpportunityTone.Neutral),
        };
    }

    /// <summary>Plain-language explanations for the details panel, most important first (at most five).</summary>
    public static IReadOnlyList<string> Explain(Opportunity o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var lines = new List<string>();
        var outlook = o.Outlook;
        var kind = $"{o.Plot.Size.ToString().ToLowerInvariant()} {BuyersName(o.Plot)}";
        if (o.Status is { Status: PlotAvailabilityStatus.ExpectedRelist or PlotAvailabilityStatus.AwaitingConfirmation or PlotAvailabilityStatus.Upcoming } status)
        {
            lines.Add(status.Explanation);
        }

        if (o.Eligibility.Status != EligibilityStatus.Eligible && o.Eligibility.Reason.Length > 0)
        {
            lines.Add(o.Eligibility.Status == EligibilityStatus.Ineligible
                ? o.Eligibility.Reason + ", so this plot isn't recommended."
                : "Eligibility unknown. " + o.Eligibility.Reason + ".");
        }

        if (o.Open && o.Evidence != Evidence.Reliable)
        {
            lines.Add(outlook?.Freshness == CountFreshness.Stale
                ? "The last entry count is out of date, so this recommendation is uncertain."
                : outlook?.Count.Reported is null
                    ? "There's no current entry count, so this is based on history alone and is uncertain."
                    : "Limited recent observations make this recommendation uncertain.");
        }

        if (o.Relative is { } r && r <= ClearlyLower)
        {
            lines.Add($"Projected competition is lower than other available {kind} plots.");
        }
        else if (o.Relative is { } r2 && r2 >= ClearlyHigher)
        {
            lines.Add($"Projected competition is higher than other available {kind} plots.");
        }

        if (o.Open && outlook?.Trend == BiddingTrend.SlowerThanExpected)
        {
            lines.Add("Current competition is unusually low for this location.");
        }
        else if (o.Open && outlook?.Trend is BiddingTrend.Accelerating or BiddingTrend.LateSurgeExpected)
        {
            lines.Add("Entries are arriving faster than this plot usually sees, so its odds may fall.");
        }
        else if (o.Indicators.HasFlag(OpportunityIndicators.LowerThanUsual))
        {
            lines.Add("This lottery is projected to draw fewer entries than this plot usually does.");
        }
        else if (o.Indicators.HasFlag(OpportunityIndicators.UnusuallyHigh))
        {
            lines.Add("This lottery is projected to draw more entries than this plot usually does.");
        }

        switch (outlook?.Popularity)
        {
            case Popularity.VeryQuiet or Popularity.Quiet:
                lines.Add("This plot historically attracts fewer entries than comparable properties.");
                break;
            case Popularity.HighlySought or Popularity.Popular:
                lines.Add("This plot has historically attracted more entries than comparable properties.");
                break;
        }

        if (outlook?.Supply is { Known: true } supply && o.Open)
        {
            if (o.Indicators.HasFlag(OpportunityIndicators.LimitedAvailability))
            {
                lines.Add("Few comparable properties are open this lottery, which can concentrate competition.");
            }
            else if (supply.Comparable >= 3 && supply.UsualComparable is { } usual && supply.Comparable >= usual + 2)
            {
                lines.Add("Several comparable properties are available during this lottery.");
            }
        }

        if (o.Relocation is { } move)
        {
            var cost = move.Refund is not null && !move.Automatic ? $" After the {(int)Math.Round(RelocationMath.RefundShare * 100)}% refund it costs about {Gil.Short(o.Budget.Cost)}." : string.Empty;
            lines.Add($"{move.Describe(o.Plot.Size)}.{cost}");
        }

        if (o.Goals.Count > 0 && o.Budget.Fits == true && o.Eligibility.Status == EligibilityStatus.Eligible)
        {
            lines.Add("This property fits your budget and housing preferences.");
        }
        else if (o.Budget.Fits == false && o.Budget.Available is { } gil)
        {
            lines.Add($"It costs more than the {Gil.Short(gil)} available for {o.Budget.Source}.");
        }

        return lines.Distinct(StringComparer.Ordinal).Take(5).ToList();
    }

    /// <summary>Orders opportunities for a sort option. Plots the player can't buy always come last.</summary>
    public static IReadOnlyList<Opportunity> Order(IEnumerable<Opportunity> opportunities, PlotSort sort)
    {
        ArgumentNullException.ThrowIfNull(opportunities);
        var list = opportunities.ToList();
        IOrderedEnumerable<Opportunity> ordered = list.OrderBy(o => o.Eligibility.Status == EligibilityStatus.Ineligible);
        ordered = sort switch
        {
            PlotSort.Cheapest => ordered.ThenBy(o => o.Plot.Price),
            PlotSort.Newest => ordered.ThenByDescending(o => o.Plot.FirstSeen),
            PlotSort.Location => ordered,
            PlotSort.LowestProjected => ordered.ThenBy(o => o.Outlook?.OthersAtClose is null).ThenBy(o => o.Outlook?.OthersAtClose?.Likely ?? 0),
            PlotSort.LowestCurrent => ordered.ThenBy(o => o.Outlook?.Count.Reported is null).ThenBy(o => o.Outlook?.Freshness == CountFreshness.Stale).ThenBy(o => o.Outlook?.Count.Reported ?? 0),
            PlotSort.LowestHistorical => ordered.ThenBy(o => Usual(o) is null).ThenBy(o => Usual(o) ?? 0),
            PlotSort.HighestConfidence => ordered.ThenByDescending(o => o.Outlook?.Confidence.Level ?? ConfidenceLevel.InsufficientData).ThenByDescending(o => o.RankingChance ?? -1),
            PlotSort.BestOddsInBudget => ordered.ThenBy(o => o.Budget.Fits switch { true => 0, null => 1, false => 2 }).ThenBy(o => !o.Open).ThenByDescending(o => o.RankingChance ?? o.Outlook?.CurrentChance ?? -1),
            PlotSort.RelativeCompetition => ordered.ThenBy(o => o.Relative is null).ThenBy(o => o.Relative ?? 0),
            PlotSort.Relocation => ordered.ThenBy(o => o.Relocation is null ? 2 : o.Relocation.Automatic ? 1 : 0).ThenBy(o => !o.Open).ThenByDescending(o => o.RankingChance ?? -1),
            _ => ordered.ThenBy(o => !o.Open).ThenBy(o => o.RankingChance is null).ThenByDescending(o => o.RankingChance ?? o.Outlook?.CurrentChance ?? -1),
        };
        return ordered.ThenBy(o => o.Plot.District).ThenBy(o => o.Plot.Ward).ThenBy(o => o.Plot.Plot).ToList();
    }

    /// <summary>Gets a sort option's name, as the player sees it.</summary>
    public static string SortName(PlotSort sort) => sort switch
    {
        PlotSort.Cheapest => "Cheapest",
        PlotSort.Newest => "Newest",
        PlotSort.Location => "Location",
        PlotSort.LowestProjected => "Lowest projected competition",
        PlotSort.LowestCurrent => "Lowest current competition",
        PlotSort.LowestHistorical => "Lowest historical demand",
        PlotSort.HighestConfidence => "Highest prediction confidence",
        PlotSort.BestOddsInBudget => "Best odds within budget",
        PlotSort.RelativeCompetition => "Least competition vs comparable plots",
        PlotSort.Relocation => "Relocation opportunities",
        _ => "Best projected odds",
    };

    /// <summary>Gets a sort option's tooltip.</summary>
    public static string SortHelp(PlotSort sort) => sort switch
    {
        PlotSort.LowestProjected => "Fewest entries expected by the close, from the prediction (not just the last count).",
        PlotSort.LowestCurrent => "Fewest entries reported right now. Counts can be hours old, and early counts say little about the final number.",
        PlotSort.LowestHistorical => "Plots that usually draw the fewest entries, from past lotteries.",
        PlotSort.HighestConfidence => "Most reliable predictions first, then best odds.",
        PlotSort.BestOddsInBudget => "Best projected odds among plots your gil covers (from your housing goals, or your characters on that world).",
        PlotSort.RelativeCompetition => "Plots expected to draw fewer entries than other open plots of the same size and buyers.",
        PlotSort.Relocation => "Plots that could replace a house you own, from housing goals that replace a house or your relocation plans.",
        PlotSort.Cheapest => "Lowest price first.",
        PlotSort.Newest => "Most recently opened first.",
        PlotSort.Location => "By district, ward and plot.",
        _ => "Best chance of winning at the close, from the prediction. Uncertain predictions are ranked by their cautious end.",
    };

    /// <summary>Gets the filter summary line, such as "FC · Medium · Best projected odds".</summary>
    public static string FilterSummary(PlotFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var parts = new List<string>();
        if (filter.Buyer != BuyerFilter.Any)
        {
            parts.Add(filter.Buyer == BuyerFilter.FreeCompany ? "FC" : "Personal");
        }

        if (filter.Sizes.Count > 0)
        {
            parts.Add(string.Join(", ", filter.Sizes.Order().Select(s => s.ToString())));
        }

        if (filter.Districts.Count > 0)
        {
            parts.Add(filter.Districts.Count > 2 ? $"{filter.Districts.Count} districts"
                : string.Join(", ", filter.Districts.Select(d => HousingInfo.Name(d).Replace("The ", string.Empty, StringComparison.Ordinal))));
        }

        if (filter.MaxPrice > 0)
        {
            parts.Add("Up to " + Gil.Short(filter.MaxPrice));
        }

        if (parts.Count == 0)
        {
            parts.Add("All plots");
        }

        parts.Add(SortName(filter.Sort));
        return string.Join(" · ", parts);
    }

    /// <summary>The comparison group: world, size and who may buy.</summary>
    public static string GroupOf(LivePlot plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        return $"{plot.World.ToUpperInvariant()}|{plot.Size}|{plot.AllowsPersonal}|{plot.AllowsFreeCompany}";
    }

    private static double? Usual(Opportunity o) => o.Outlook?.OthersAtClose?.History is { Confidence: >= 0.3 } h ? h.Typical : null;

    private static string BuyersName(LivePlot plot) => (plot.AllowsPersonal, plot.AllowsFreeCompany) switch
    {
        (true, false) => "personal",
        (false, true) => "FC",
        _ => "personal or FC",
    };

    private static double Median(List<double> values)
    {
        values.Sort();
        var mid = values.Count / 2;
        return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
    }
}
