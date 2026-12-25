using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

namespace EstateKeeper.Core.Hunt;

/// <summary>What the player can do about a plot.</summary>
public enum PlotAction
{
    /// <summary>Go there.</summary>
    Travel,

    /// <summary>Go there and look at its placard, because nobody has seen how the plot stands in this lottery.</summary>
    CheckPlacard,
}

/// <summary>
/// What there is to say about a plot for sale: three answers, each worked out without the other two and shown beside them, so
/// that none takes another's place (Renomaly, 2026-12-24: "A plot can be available, have outdated competition data and match
/// the player's goal simultaneously. One status should not override another."). What the plot is to the player stands beside
/// them as well: that it fits a goal, who goes for it (<see cref="HuntWords.Tags"/>) and what else sets it apart, such as
/// that nobody of theirs can enter (<see cref="PlotTags"/>).
/// </summary>
/// <param name="Status">What is happening?</param>
/// <param name="Doubt">How reliable is the information? What there is to doubt about it, or null when nothing is.</param>
/// <param name="Action">What can the player do about it?</param>
public sealed record PlotReading(StatusText Status, StatusText? Doubt, PlotAction Action)
{
    /// <summary>What "observed 5h ago" means under a number of entries.</summary>
    public const string AboutCount = "When somebody with PaissaHouse last saw this count. It only changes when they open the placard, so the real one can be higher.";

    /// <summary>What it means for a plot without one.</summary>
    public const string AboutSeen = "When somebody with PaissaHouse last saw this plot.";

    // How long a count is taken as it is. On the last day it's less: then most of the entries come in.
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    /// <summary>Reads a plot.</summary>
    /// <param name="plot">The plot.</param>
    /// <param name="status">How it stands.</param>
    /// <param name="outlook">What is known about its lottery, or null.</param>
    public static PlotReading Of(LivePlot plot, PlotStatus status, PlotOutlook? outlook)
    {
        ArgumentNullException.ThrowIfNull(plot);
        ArgumentNullException.ThrowIfNull(status);
        return new(status.Text, DoubtOf(plot, status, outlook), status.Confirmed ? PlotAction.Travel : PlotAction.CheckPlacard);
    }

    // An observation isn't doubtful because it's old, only when things may have changed since (Renomaly, 2026-12-24: "A
    // two-day-old observation isn't always concerning if the plot's availability cannot change during that period").
    private static StatusText? DoubtOf(LivePlot plot, PlotStatus status, PlotOutlook? outlook) => (status.Status, outlook) switch
    {
        (PlotAvailabilityStatus.Upcoming, _) => null,
        (PlotAvailabilityStatus.TakingEntries, { Count.Reported: not null } open) => OutdatedBy(open),
        (PlotAvailabilityStatus.TakingEntries, _) => null,
        (PlotAvailabilityStatus.InDraw, { Count.Reported: not null }) => plot.Phase == LottoPhase.Results ? null
            : Outdated(Tone.Plain, "Nobody has opened its placard since entries closed, so more may have come in."),
        _ => new("Check placard to confirm", Tone.Plain, "Nobody has checked how it stands now. Its placard says so.", "Check its placard"),
    };

    // It's only something to look at while it can still change where the player enters.
    private static StatusText? OutdatedBy(PlotOutlook open)
    {
        var last = open is { Freshness: CountFreshness.Stale, ClosesIn: { } left } && left <= Day;
        return last && open.Yours.Planned > 0 ? Outdated(Tone.Attention, "Entries close within a day, and you plan to enter here. Its placard has the count as it is now.")
            : last || open.CountAge > Day ? Outdated(Tone.Plain, AboutCount)
            : null;
    }

    private static StatusText Outdated(Tone tone, string about) => new("Entry count may be outdated", tone, about, "Count may be outdated");
}
