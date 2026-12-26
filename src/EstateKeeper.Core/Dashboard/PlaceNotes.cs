using System.Globalization;
using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Dashboard;

/// <summary>How a place's note is drawn.</summary>
public enum NoteTone
{
    /// <summary>Plain text: there's no deadline, or it's more than three days away.</summary>
    Plain,

    /// <summary>A number in a small badge: how much there is to do.</summary>
    Count,

    /// <summary>Outlined: three days or less are left.</summary>
    Soon,

    /// <summary>Filled in: the last day, or already past.</summary>
    LastDay,

    /// <summary>Green: something is ready, and nothing is lost by waiting.</summary>
    Ready,
}

/// <summary>The short line about what is due in a place.</summary>
/// <param name="Text">The line, such as "2d 4h to enter", or the number in a badge.</param>
/// <param name="Short">The line for a narrow window, such as "2d 4h".</param>
/// <param name="Tone">How it's drawn.</param>
/// <param name="Tip">What it's about, in full sentences, one a line.</param>
public sealed record PlaceNote(string Text, string Short, NoteTone Tone, string Tip)
{
    /// <summary>
    /// Gets how long is left for what the player has to do, or null when nothing is due: a countdown to the next lottery is
    /// no deadline of theirs.
    /// </summary>
    public TimeSpan? DueIn { get; init; }

    /// <summary>Gets the home that has to be visited by then, or whose garden needs the player, if it's about one.</summary>
    public Guid? Home { get; init; }
}

/// <summary>What is left to enter for in this lottery, for House Hunt's note.</summary>
/// <param name="Ready">The house goals whose gil is ready and that have no entry this cycle.</param>
/// <param name="Watched">The watched plots, when the player has no house goal and hasn't entered; otherwise 0.</param>
/// <param name="Waiting">The entries waiting for this cycle's draw.</param>
/// <param name="Chosen">The characters with a plot chosen who haven't entered for it, with its address.</param>
public sealed record LeftToEnter(IReadOnlyList<Budget> Ready, int Watched, int Waiting, IReadOnlyList<(string Who, string Plot)> Chosen)
{
    /// <summary>Gets a value indicating whether the player still has something to enter for.</summary>
    public bool Any => Ready.Count > 0 || Watched > 0 || Chosen.Count > 0;

    /// <summary>Works out what is left to enter for.</summary>
    /// <param name="goals">Every goal, with what its Next step card says.</param>
    /// <param name="watched">How many plots are watched.</param>
    /// <param name="inCycle">The entries placed this cycle.</param>
    /// <param name="choices">The plots chosen for this cycle, with the characters they are for.</param>
    public static LeftToEnter For(
        IReadOnlyCollection<(Budget Goal, NextStepKind Next)> goals,
        int watched,
        IReadOnlyCollection<LotteryEntry> inCycle,
        IEnumerable<(TrackedCharacter Character, PlotChoice Plot)>? choices = null)
    {
        ArgumentNullException.ThrowIfNull(goals);
        ArgumentNullException.ThrowIfNull(inCycle);
        var chosen = (choices ?? []).Where(c => inCycle.All(e => e.CharacterId != c.Character.ContentId))
            .Select(c => (c.Character.Name.Split(' ')[0], HousingInfo.Address(c.Plot.District, c.Plot.Ward, c.Plot.Plot)))
            .ToList();
        var houses = goals.Where(g => g.Goal.IsHouse && g.Goal.IsActive).ToList();
        var ready = houses.Where(g => g.Next == NextStepKind.EnterNow && !inCycle.Any(e => EntersFor(e, g.Goal))).Select(g => g.Goal).ToList();
        return new LeftToEnter(
            ready,
            houses.Count == 0 && inCycle.Count == 0 && chosen.Count == 0 ? watched : 0,
            inCycle.Count(e => e.Outcome == EntryOutcome.Entered),
            chosen);
    }

    // An entry counts for a goal with the same buyer. A personal house saved for on one character has to be entered for
    // on that character; anyone in the company can enter for a Free Company house.
    private static bool EntersFor(LotteryEntry entry, Budget goal) =>
        entry.Buyer == goal.Buyer
        && (goal.Buyer == BuyerType.FreeCompany || goal.Scope != BudgetScope.Character || entry.CharacterId == goal.CharacterId);
}

/// <summary>
/// What is due in House Hunt, Homes, Gardening and Shopping. A deadline never moves the player to another place (Renomaly, 2026-12-23:
/// "Urgent deadlines can be signalled through the navigation itself, without unexpectedly changing where the user lands.").
/// The names stand alone, so that nothing pushes them aside. The nearest deadline is a line at the right of the header
/// (Renomaly chose "A line at the right", 2026-12-25): light blue in its last week, orange once three days or less are left,
/// and red on the last day. The names' tips and the mini window say the rest.
/// </summary>
public static class PlaceNotes
{
    /// <summary>A deadline shows in the header once this much time or less is left.</summary>
    public static readonly TimeSpan ShownWithin = TimeSpan.FromDays(7);

    /// <summary>A deadline is outlined once this much time or less is left.</summary>
    public static readonly TimeSpan SoonWithin = TimeSpan.FromDays(3);

    /// <summary>A deadline is filled in once this much time or less is left.</summary>
    public static readonly TimeSpan LastDayWithin = TimeSpan.FromDays(1);

    // The homes and gardens listed in a note's tip before "and 2 more".
    private const int HomesListed = 4;

    /// <summary>Gets how a deadline with this much time left is drawn.</summary>
    public static NoteTone ToneOf(TimeSpan left) =>
        left <= LastDayWithin ? NoteTone.LastDay : left <= SoonWithin ? NoteTone.Soon : NoteTone.Plain;

    /// <summary>Gets the nearest deadline to show in the header, else what is ready, or null.</summary>
    /// <param name="notes">What is due in each place, in the places' order.</param>
    /// <param name="hunt">Whether to count House Hunt's. Its own pages say it already.</param>
    /// <param name="home">The home whose page is open, which says itself when it has to be visited.</param>
    public static (MainPlace Place, PlaceNote Note)? Nearest(IReadOnlyList<PlaceNote?> notes, bool hunt = true, Guid? home = null)
    {
        ArgumentNullException.ThrowIfNull(notes);
        (MainPlace Place, PlaceNote Note)? nearest = null;
        for (var i = 0; i < notes.Count; i++)
        {
            if (notes[i] is { DueIn: { } left } note && left <= ShownWithin
                && (hunt || (MainPlace)i != MainPlace.HouseHunt)
                && (note.Home is null || note.Home != home)
                && (nearest is not { } other || left < other.Note.DueIn))
            {
                nearest = ((MainPlace)i, note);
            }
        }

        return nearest ?? (notes.Count > (int)MainPlace.Gardening && notes[(int)MainPlace.Gardening] is { Tone: NoteTone.Ready } ready ? (MainPlace.Gardening, ready) : null);
    }

    /// <summary>Formats the time left in as few characters as say enough: "12d", "2d 4h", "5h", "40m".</summary>
    public static string Left(TimeSpan span) => span switch
    {
        { TotalDays: >= 10 } => $"{(int)span.TotalDays}d",
        { TotalDays: >= 1 } => $"{(int)span.TotalDays}d {span.Hours}h",
        { TotalHours: >= 1 } => $"{(int)span.TotalHours}h",
        _ => $"{Math.Max(1, (int)Math.Ceiling(span.TotalMinutes))}m",
    };

    /// <summary>
    /// What is due in House Hunt: the nearest deadline among what the player still has to do, else what is waiting
    /// without a deadline in sight, else when the next thing happens in the lottery.
    /// </summary>
    /// <param name="state">The lottery now.</param>
    /// <param name="actions">What the entries need from the player (see <see cref="EntryLedger.ActionItems"/>).</param>
    /// <param name="toEnter">What is left to enter for.</param>
    /// <param name="zone">The player's time zone, for the dates in the tip.</param>
    public static PlaceNote HouseHunt(LotteryState state, IReadOnlyList<ActionItem> actions, LeftToEnter toEnter, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(toEnter);
        ArgumentNullException.ThrowIfNull(zone);
        var now = state.At;
        var claims = Of(ActionKind.ClaimPlot);
        var checks = Of(ActionKind.CheckResult);
        var refunds = Of(ActionKind.CollectRefund);
        var records = Of(ActionKind.RecordResult);
        var canEnter = state.Phase == LotteryPhase.Entry && toEnter.Any;

        // One line each, most pressing first: a win can be lost, a result may be a win, and a refund has 90 days.
        var lines = new List<string>();
        var due = new List<(DateTimeOffset At, string What)>();
        if (claims.Count > 0)
        {
            due.Add((claims[0].DueAt!.Value, "to claim"));
            lines.Add(claims.Count == 1
                ? $"Claim {claims[0].Entry.PlotLabel} by {When(claims[0].DueAt!.Value, zone)}, or half the deposit is lost."
                : $"{claims.Count} plots to claim by {When(claims[0].DueAt!.Value, zone)}, or half of each deposit is lost.");
        }

        if (checks.Count > 0)
        {
            due.Add((checks[0].DueAt!.Value, "to check"));
            lines.Add(checks.Count == 1
                ? $"Check your result for {checks[0].Entry.PlotLabel} by {When(checks[0].DueAt!.Value, zone)}."
                : $"{checks.Count} results to check by {When(checks[0].DueAt!.Value, zone)}.");
        }

        if (canEnter)
        {
            due.Add((state.PhaseEndsAt, "to enter"));
            lines.Add($"Entries close {When(state.PhaseEndsAt, zone)}. " + (toEnter switch
            {
                { Chosen: [var (who, plot)] } => $"{who} hasn't entered for {plot} yet.",
                { Chosen.Count: > 1 and var n } => $"{n} of your characters haven't entered yet.",
                { Ready: [var goal] } => $"Nothing is entered for {goal.Name} yet.",
                { Ready.Count: > 1 and var n } => $"Nothing is entered for {n} of your goals yet.",
                _ => $"You watch {Count(toEnter.Watched, "plot")} and haven't entered yet.",
            }));
        }

        if (refunds.Count > 0)
        {
            // With weeks to go it's only something waiting; the date counts from when the reminders start.
            var first = refunds[0].DueAt!.Value;
            if (first - now <= EntryReminders.RefundWarning)
            {
                due.Add((first, "for a refund"));
            }

            lines.Add(refunds.Count == 1
                ? $"Collect your refund for {refunds[0].Entry.PlotLabel} by {When(first, zone)}."
                : $"{refunds.Count} refunds to collect, the first by {When(first, zone)}.");
        }

        if (records.Count > 0)
        {
            lines.Add(records.Count == 1
                ? $"Record the result for {records[0].Entry.PlotLabel}: that lottery is over."
                : $"{records.Count} results to record: those lotteries are over.");
        }

        if (state.Phase == LotteryPhase.Results)
        {
            lines.Add($"The results period ends {When(state.PhaseEndsAt, zone)}, and entries open again.");
        }
        else if (!canEnter)
        {
            lines.Add(toEnter.Waiting > 0
                ? $"{Count(toEnter.Waiting, "entry", "entries")} waiting for the draw. Results come out {When(state.PhaseEndsAt, zone)}."
                : $"Entries close {When(state.PhaseEndsAt, zone)}.");
        }

        var tip = string.Join("\n", lines);
        if (due.Count > 0)
        {
            var (at, what) = due.OrderBy(d => d.At).First();
            var left = at - now;
            return new PlaceNote($"{Left(left)} {what}", Left(left), ToneOf(left), tip) { DueIn = left };
        }

        if (refunds.Count + records.Count is > 0 and var waiting)
        {
            var (text, brief) = records.Count == 0 ? ($"{Count(refunds.Count, "refund")} to collect", Count(refunds.Count, "refund"))
                : refunds.Count == 0 ? ($"{Count(records.Count, "result")} to record", Count(records.Count, "result"))
                : ($"{waiting} to do", $"{waiting} to do");
            return new PlaceNote(text, brief, NoteTone.Plain, tip);
        }

        var remaining = Left(state.Remaining);
        var next = state.Phase == LotteryPhase.Results ? $"Entries open in {remaining}"
            : toEnter.Waiting > 0 ? $"Results in {remaining}"
            : $"{remaining} to enter";
        return new PlaceNote(next, remaining, NoteTone.Plain, tip);

        List<ActionItem> Of(ActionKind kind) => actions.Where(a => a.Kind == kind).OrderBy(a => a.DueAt).ToList();
    }

    /// <summary>
    /// What is due in Homes: the nearest day a home has to be visited by, else how many homes and chores want a look, else
    /// how many pieces need review, else nothing.
    /// </summary>
    /// <param name="homes">Where each home stands on its demolition timer.</param>
    /// <param name="choresDue">The chores with a reminder that are due.</param>
    /// <param name="review">The pieces at Needs review, and how many projects they're in.</param>
    /// <param name="now">The time now.</param>
    /// <param name="zone">The player's time zone, for the dates in the tip.</param>
    /// <param name="ownerName">Gets the name of the character a home belongs to, if known.</param>
    public static PlaceNote? Homes(IReadOnlyList<DemolitionStatus> homes, int choresDue, (int Pieces, int Projects) review, DateTimeOffset now, TimeZoneInfo zone, Func<Estate, string?> ownerName)
    {
        ArgumentNullException.ThrowIfNull(homes);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(ownerName);

        // While auto-demolition is suspended the timer stands still, so there's no day to visit by.
        var look = homes.Where(h => h.NeedsAttention && h.State != DemolitionState.Suspended).OrderBy(h => h.Rank).ThenBy(h => h.Remaining).ToList();
        var toDo = look.Count + choresDue;
        if (toDo == 0 && review.Pieces <= 0)
        {
            return null;
        }

        var lines = look.Take(look.Count == HomesListed + 1 ? HomesListed + 1 : HomesListed)
            .Select(h => $"{HomeText.Name(h.Estate, brief: false)}: {DemolitionText.Summary(h, now, zone, ownerName(h.Estate))}")
            .ToList();
        if (look.Count > lines.Count)
        {
            lines.Add($"{look.Count - lines.Count} more homes want a look.");
        }

        if (choresDue > 0)
        {
            lines.Add(choresDue == 1 ? "1 chore is due." : $"{choresDue} chores are due.");
        }

        var asked = review.Pieces.ToString("N0", CultureInfo.InvariantCulture);
        if (review.Pieces > 0)
        {
            lines.Add($"{asked} {(review.Pieces == 1 ? "piece needs" : "pieces need")} review, in {Count(review.Projects, "project")}.");
        }

        var tip = string.Join("\n", lines);
        var visit = look.Where(h => h.State is DemolitionState.Warning or DemolitionState.Urgent or DemolitionState.PastDeadline).MinBy(h => h.Remaining);
        if (visit is null)
        {
            return Badge(toDo > 0 ? $"{toDo}" : asked, tip);
        }

        // Whole days: visits other people make can only move the date back, so hours would promise too much.
        var left = visit.Remaining;
        if (left <= TimeSpan.Zero)
        {
            return new PlaceNote("Visit now", "Visit now", NoteTone.LastDay, tip) { DueIn = TimeSpan.Zero, Home = visit.Estate.Id };
        }

        var days = left.TotalDays >= 1 ? $"{(int)left.TotalDays}d" : Left(left);
        return new PlaceNote($"{days} to visit", days, ToneOf(left), tip) { DueIn = left, Home = visit.Estate.Id };
    }

    /// <summary>
    /// What is due in Gardening, the most severe thing alone (Renomaly, 2026-12-26: "I'd prioritise the most severe
    /// condition."): how many crops wilt, else how long until the next one has to be watered, else how many are ready.
    /// </summary>
    /// <param name="gardens">The homes with a garden.</param>
    /// <param name="now">The time now.</param>
    public static PlaceNote? Gardening(IEnumerable<HomeGarden> gardens, DateTimeOffset now)
    {
        var tend = GardenList.Sorted(gardens.Where(g => g.Page.Counts is { ToWater: > 0 } or { Ready: > 0 }));
        if (tend.Count == 0)
        {
            return null;
        }

        var lines = tend.Take(tend.Count == HomesListed + 1 ? HomesListed + 1 : HomesListed).Select(g => $"{HomeText.Name(g.Home, brief: false)}: {Tending(g.Page)}.").ToList();
        if (tend.Count > lines.Count)
        {
            lines.Add($"{tend.Count - lines.Count} more gardens want a look.");
        }

        var tip = string.Join("\n", lines);
        var worst = tend[0];
        var wilting = tend.Sum(g => g.Page.Counts.Wilting);
        if (wilting > 0)
        {
            var words = $"{Count(wilting, "crop")} wilting";
            return new PlaceNote(words, $"{wilting} wilting", NoteTone.LastDay, tip) { DueIn = Until(worst.Page.Counts.NextDiesAt), Home = worst.Home.Id };
        }

        if (worst.Page.Counts.ToWater > 0)
        {
            var left = Until(worst.Page.WaterBy);
            var (text, brief) = left > TimeSpan.Zero ? ($"{Left(left)} until watering", Left(left)) : ("Water now", "Water now");
            return new PlaceNote(text, brief, NoteTone.Soon, tip) { DueIn = left, Home = worst.Home.Id };
        }

        var ready = tend.Sum(g => g.Page.Counts.Ready);
        return new PlaceNote($"{ready} ready to harvest", $"{ready} ready", NoteTone.Ready, tip) { Home = tend.Count == 1 ? worst.Home.Id : null };

        TimeSpan Until(DateTimeOffset? at) => at > now ? at.Value - now : TimeSpan.Zero;
    }

    /// <summary>What is left in Shopping: how many pieces are still to buy, or nothing.</summary>
    /// <param name="pieces">The pieces still to buy.</param>
    /// <param name="sources">The projects and lists they're for.</param>
    public static PlaceNote? Shopping(int pieces, int sources)
    {
        if (pieces <= 0)
        {
            return null;
        }

        var count = pieces.ToString("N0", CultureInfo.InvariantCulture);
        return Badge(count, $"{count} {(pieces == 1 ? "piece" : "pieces")} still to buy, for {Count(sources, "project or list", "projects and lists")}.");
    }

    // "1 crop wilting, dies at 2:10 PM, 3 more to water, 1 ready to harvest"
    private static string Tending(GardenPage page)
    {
        var (counts, clock) = (page.Counts, page.Clock);
        var dies = counts.NextDiesAt > clock.Now ? $", {(counts.Wilting == 1 ? "dies" : "the first dies")} {clock.When(clock.Due(counts.NextDiesAt.Value))}" : string.Empty;
        return string.Join(", ", new[]
        {
            counts.Wilting == 0 ? null : $"{Count(counts.Wilting, "crop")} wilting{dies}",
            counts.ToWater == counts.Wilting ? null : counts.Wilting == 0 ? page.Call.Words : $"{counts.ToWater - counts.Wilting} more to water",
            counts.Ready == 0 ? null : $"{counts.Ready} ready to harvest",
        }.OfType<string>());
    }

    private static PlaceNote Badge(string number, string tip) => new(number, number, NoteTone.Count, tip);

    private static string Count(int number, string one, string? many = null) => number == 1 ? $"1 {one}" : $"{number} {many ?? one + "s"}";

    private static string When(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("ddd d MMM, h:mm tt", CultureInfo.InvariantCulture);
}
