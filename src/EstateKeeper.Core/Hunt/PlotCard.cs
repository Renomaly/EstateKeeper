using System.Globalization;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Hunt;

/// <summary>A line on a plot's card.</summary>
/// <param name="Tone">What it means for the player.</param>
/// <param name="Ways">Its words, the longest first. What can only be said one way may take a second line instead.</param>
/// <param name="About">What it means, for when the player points at it, or null.</param>
public sealed record PlotCardLine(Tone Tone, IReadOnlyList<string> Ways, string? About = null);

/// <summary>One half of what a plot's card says.</summary>
/// <param name="Label">What it's about, such as "Competition".</param>
/// <param name="Figure">Its figure, such as "7 entries", or a word or two in place of one.</param>
/// <param name="Large">Whether the figure is the largest on the card.</param>
/// <param name="Lines">The lines under the figure.</param>
public sealed record PlotCardPart(string Label, string Figure, bool Large, IReadOnlyList<PlotCardLine> Lines);

/// <summary>
/// What a plot's card says under its status (Renomaly, 2026-12-24). Every card has the same two halves whatever the status is:
/// the plot's chance or what takes its place, and the competition. What isn't known is said in words, never with a dash.
/// </summary>
/// <param name="Reading">How it stands, what there is to doubt about that and what the player can do.</param>
/// <param name="Left">The plot's chance, or what takes its place.</param>
/// <param name="Right">The competition.</param>
/// <param name="HasRange">Whether a bar with the chance's range stands under the chance.</param>
public sealed record PlotCard(PlotReading Reading, PlotCardPart Left, PlotCardPart Right, bool HasRange)
{
    /// <summary>What a card says when there isn't enough history to compare with.</summary>
    public const string LimitedHistory = "Limited history";

    /// <summary>Works out what a plot's card says.</summary>
    /// <param name="plot">What is known about the plot for the player.</param>
    /// <param name="status">How it stands.</param>
    /// <param name="sort">How the list is sorted, which can ask for another line.</param>
    /// <param name="now">The time.</param>
    /// <param name="zone">The player's time zone.</param>
    public static PlotCard Of(Opportunity plot, PlotStatus status, PlotSort sort, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(plot);
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(zone);
        var reading = PlotReading.Of(plot.Plot, status, plot.Outlook);
        var (left, right) = status.Status switch
        {
            PlotAvailabilityStatus.TakingEntries when plot.Outlook is { } outlook => (Chance(outlook), Entries(plot, outlook, status, sort, now)),
            PlotAvailabilityStatus.InDraw => (InDraw(plot.Outlook), Drawn(plot, status, now)),
            PlotAvailabilityStatus.Upcoming when status.OpensAt is { } opens => (Opens(opens, now, zone), NoneYet(status, now)),
            PlotAvailabilityStatus.Upcoming or PlotAvailabilityStatus.Unavailable => (new("Entries open", "No date yet", false, [Quiet("Not taking entries")]), WithoutEntries(status, now)),
            PlotAvailabilityStatus.ForSale => (new("How it's sold", "Without a lottery", false, []), WithoutEntries(status, now)),
            PlotAvailabilityStatus.TakingEntries => (new("Estimated chance", "Not known", false, [Quiet("Working it out")]), WithoutEntries(status, now)),
            _ => (LastTime(status), WithoutEntries(status, now)),
        };

        // What there is to doubt comes last, in a line of its own: it never takes the place of what is known.
        return new(
            reading,
            left,
            reading.Doubt is { } doubt ? right with { Lines = [.. right.Lines, new(doubt.Tone, [doubt.Words, doubt.Brief], doubt.About)] } : right,
            HasRange: status.Status == PlotAvailabilityStatus.TakingEntries && plot.Outlook is not null);
    }

    /// <summary>Gets what an entry count is, such as "1 entry" or "1,204 entries".</summary>
    /// <param name="count">How many there are.</param>
    public static string EntriesOf(int count) => $"{Number(count)} {(count == 1 ? "entry" : "entries")}";

    /// <summary>Gets what stands in place of a plot's entries when there is no count.</summary>
    /// <param name="status">How the plot stands, or null when it isn't for sale.</param>
    public static string WithoutCount(PlotStatus? status) => status switch
    {
        { Status: PlotAvailabilityStatus.Upcoming, OpensAt: not null } => "None yet",
        { Status: PlotAvailabilityStatus.TakingEntries } => "No count yet",
        _ => "Unknown",
    };

    private static PlotCardPart Chance(PlotOutlook outlook)
    {
        var chance = outlook.ProjectedChance ?? outlook.CurrentChance;
        return new("Estimated chance", chance is { } known ? OddsFormat.Percent(known) : "Not known", chance is not null, [BasedOn(outlook)]);
    }

    // Whose entries the chance is for: one until the player enters or plans to, then their own.
    private static PlotCardLine BasedOn(PlotOutlook outlook)
    {
        var (submitted, planned) = (outlook.Yours.Submitted, outlook.Yours.Planned);
        return submitted > 0
                ? new(Tone.Plain, [planned > 0 ? $"Based on {submitted} entered, {planned} planned" : $"Based on your {(submitted == 1 ? "entry" : EntriesOf(submitted))}", $"Based on {EntriesOf(submitted + planned)}"], "The chance that one of your entries wins.")
            : planned > 0 ? new(Tone.Plain, [$"Based on {planned} planned {(planned == 1 ? "entry" : "entries")}", $"{planned} planned"], "The chance that one of the entries you plan wins.")
            : new(Tone.Plain, ["Based on 1 entry"], "The chance one entry of yours would have. It follows your own entries once you enter or plan some.");
    }

    private static PlotCardPart Entries(Opportunity plot, PlotOutlook outlook, PlotStatus status, PlotSort sort, DateTimeOffset now)
    {
        List<PlotCardLine> lines = [.. Seen(status, now, PlotReading.AboutCount)];
        if (outlook.Projected is { } final)
        {
            lines.Add(new(Tone.Estimate, [final.Low == final.High ? $"About {Number(final.Likely)} at close" : $"{Number(final.Low)} to {Number(final.High)} at close"], "How many entries EstateKeeper expects once entries close, yours included."));
        }

        lines.Add(sort == PlotSort.Relocation && plot.Relocation is { } move ? new(Tone.Plain, [$"{move.Describe(plot.Plot.Size)}, about {Gil.Short(plot.Budget.Cost)}"]) : Compared(outlook));
        return new("Competition", outlook.Count.Reported is { } entries ? EntriesOf(entries) : WithoutCount(status), false, lines);
    }

    /// <summary>
    /// How this lottery compares with what the plot usually gets. Final against final: what the count may be at the close,
    /// never a half-way count against a finished one.
    /// </summary>
    private static PlotCardLine Compared(PlotOutlook outlook)
    {
        if (outlook.OthersAtClose is not { History: { Confidence: >= PredictionReliability.LimitedHistory } history, Likely: var likely })
        {
            return new(Tone.Plain, [LimitedHistory], "EstateKeeper has seen too few past lotteries for plots like this to say whether it's busier than usual.");
        }

        var usual = (int)Math.Round(history.Typical);
        if (usual <= 0)
        {
            return new(Tone.Plain, ["Usually no entries"], "Plots like this usually end without a single entry.");
        }

        // Short enough for a card's half even with a three-digit count.
        var ratio = likely / (double)usual;
        var (words, tone) = ratio < 0.8 ? ("Quieter than usual", Tone.Good) : ratio > 1.25 ? ("Busier than usual", Tone.Plain) : ("About usual", Tone.Plain);
        return new(tone, [$"{words} ({Number(usual)})", words], $"Compares the expected count when entries close (about {Number(likely)}) with this plot's usual final count (about {Number(usual)}), not today's count.");
    }

    private static PlotCardPart InDraw(PlotOutlook? outlook)
    {
        var yours = outlook?.Yours.Submitted ?? 0;
        return yours == 0 ? new("Your entry", "None", false, [Quiet("You didn't enter this lottery", "You didn't enter")])
            : new("Your chance", outlook!.CurrentChance is { } known ? OddsFormat.Percent(known) : "Not known", outlook.CurrentChance is not null, [BasedOn(outlook)]);
    }

    // A count somebody saw after entries closed is final. One from before may have grown since.
    private static PlotCardPart Drawn(Opportunity plot, PlotStatus status, DateTimeOffset now)
    {
        if (plot.Outlook is not { Count.Reported: { } entries })
        {
            return WithoutEntries(status, now);
        }

        var final = plot.Plot.Phase == LottoPhase.Results;
        return new("Competition", EntriesOf(entries), false,
        [
            .. Seen(status, now, final ? PlotReading.AboutSeen : PlotReading.AboutCount),
            .. final ? [new PlotCardLine(Tone.Plain, ["Final count"], "Somebody saw this count after entries closed, so it won't change.")] : Array.Empty<PlotCardLine>(),
        ]);
    }

    private static PlotCardPart Opens(DateTimeOffset opens, DateTimeOffset now, TimeZoneInfo zone) =>
        new("Entries open", $"in {PlaceNotes.Left(opens - now)}", true, [Quiet(TimeZoneInfo.ConvertTime(opens, zone).ToString("ddd d MMM, h:mm tt", CultureInfo.InvariantCulture))]);

    private static PlotCardPart NoneYet(PlotStatus status, DateTimeOffset now) =>
        new("Competition", WithoutCount(status), false, [.. Seen(status, now), Quiet("Entry count available"), Quiet("when lottery opens")]);

    // What is known from the last lottery, for a plot nobody has seen in this one.
    private static PlotCardPart LastTime(PlotStatus status)
    {
        var open = Quiet("Likely taking entries again", "Likely open again");
        var claimed = Quiet("May have been claimed");
        return status.Reason switch
        {
            AvailabilityReason.NoEntriesLastDraw => new("Last lottery", "0 entries", false, [open]),
            AvailabilityReason.StillForSale => new("Last lottery", "Not claimed", false, [open]),
            AvailabilityReason.UnavailableEnded => new("Last lottery", "Unavailable", false, [Quiet("Likely taking entries now", "Likely open now")]),
            AvailabilityReason.ProbablyWon when status.LastEntries is { } entries => new("Previous entries", Number(entries), false, [claimed]),
            AvailabilityReason.DrawUnscanned => new("This lottery", "Not checked", false, [claimed]),
            _ => new("Last lottery", "Not checked", false, [claimed]),
        };
    }

    private static PlotCardPart WithoutEntries(PlotStatus status, DateTimeOffset now) => new("Competition", WithoutCount(status), false, [.. Seen(status, now)]);

    /// <summary>
    /// When somebody last saw the plot. It stands right under the entries, or under what takes their place (Renomaly,
    /// 2026-12-24). How long ago that was is only a fact: when it matters, that's said in words (<see cref="PlotReading"/>).
    /// </summary>
    /// <param name="status">How the plot stands.</param>
    /// <param name="now">The time.</param>
    /// <param name="about">What to say about it.</param>
    private static IEnumerable<PlotCardLine> Seen(PlotStatus status, DateTimeOffset now, string about = PlotReading.AboutSeen)
    {
        if (status.ObservedAt is { } at)
        {
            yield return new(Tone.Plain, OddsFormat.Observed(now - at, status.Status == PlotAvailabilityStatus.AwaitingConfirmation), about);
        }
    }

    private static PlotCardLine Quiet(params string[] ways) => new(Tone.Plain, ways);

    private static string Number(int number) => number.ToString("N0", CultureInfo.InvariantCulture);
}
