namespace EstateKeeper.Core.Lottery;

/// <summary>A lottery deadline the player can act on.</summary>
public enum DeadlineKind
{
    /// <summary>The entry period closes; no more entries this cycle.</summary>
    EntryCloses,

    /// <summary>The results period closes; unclaimed wins are forfeited.</summary>
    ResultsClose,

    /// <summary>A new entry period begins.</summary>
    EntryOpens,

    /// <summary>The results period begins.</summary>
    ResultsOpen,
}

/// <summary>Which lottery alerts the player wants.</summary>
/// <param name="EntryOpens">Alert when an entry period begins.</param>
/// <param name="EntryCloseLeads">How long before entries close to alert.</param>
/// <param name="ResultsOpen">Alert when a results period begins.</param>
/// <param name="ResultsCloseLeads">How long before results close to alert.</param>
public sealed record AlertChoices(bool EntryOpens, IReadOnlyCollection<TimeSpan> EntryCloseLeads, bool ResultsOpen, IReadOnlyCollection<TimeSpan> ResultsCloseLeads);

/// <summary>An alert that fires <see cref="Lead"/> before a deadline.</summary>
/// <param name="Kind">Which deadline.</param>
/// <param name="DueAt">When the deadline passes.</param>
/// <param name="Lead">How long before the deadline the alert fires.</param>
public sealed record DeadlineAlert(DeadlineKind Kind, DateTimeOffset DueAt, TimeSpan Lead)
{
    /// <summary>Gets when the alert fires.</summary>
    public DateTimeOffset FireAt => DueAt - Lead;
}

/// <summary>Works out which deadline alerts became due between two checks.</summary>
public static class DeadlineAlerts
{
    /// <summary>
    /// Returns alerts whose fire time is in (<paramref name="since"/>, <paramref name="now"/>] and whose
    /// deadline is still ahead of <paramref name="now"/>, ordered by fire time. Alerts for deadlines that
    /// already passed are dropped, so logging in after a long break does not replay stale warnings.
    /// The same leads apply to both deadlines.
    /// </summary>
    public static IReadOnlyList<DeadlineAlert> Due(
        LotteryClock clock,
        DateTimeOffset since,
        DateTimeOffset now,
        IReadOnlyCollection<TimeSpan> leads)
    {
        ArgumentNullException.ThrowIfNull(leads);
        return Due(clock, since, now, new AlertChoices(false, leads, false, leads));
    }

    /// <summary>
    /// Like the other overload, with separate choices per deadline. "Period begins" alerts fire at the
    /// moment the period begins; one missed while the player was offline still shows at the next check
    /// as long as that period is running. When several leads for one deadline were missed, only the
    /// latest is kept, so a player returning from a break gets one reminder per deadline, not a pile.
    /// </summary>
    public static IReadOnlyList<DeadlineAlert> Due(LotteryClock clock, DateTimeOffset since, DateTimeOffset now, AlertChoices choices)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(choices);
        if (now <= since)
        {
            return [];
        }

        var maxLead = choices.EntryCloseLeads.Concat(choices.ResultsCloseLeads).DefaultIfEmpty(TimeSpan.Zero).Max();
        var alerts = new List<DeadlineAlert>();

        // Deadlines that matter lie in (since, now + maxLead]. Walk the cycles that cover that window.
        var cycle = clock.CycleAt(since);
        var horizon = now + maxLead;
        while (cycle.EntryStartsAt <= horizon)
        {
            AddIfDue(alerts, DeadlineKind.EntryCloses, cycle.ResultsStartAt, since, now, choices.EntryCloseLeads);
            AddIfDue(alerts, DeadlineKind.ResultsClose, cycle.EndsAt, since, now, choices.ResultsCloseLeads);
            if (choices.EntryOpens)
            {
                AddBegin(alerts, DeadlineKind.EntryOpens, cycle.EntryStartsAt, cycle.ResultsStartAt, since, now);
            }

            if (choices.ResultsOpen)
            {
                AddBegin(alerts, DeadlineKind.ResultsOpen, cycle.ResultsStartAt, cycle.EndsAt, since, now);
            }

            cycle = clock.CycleAt(cycle.EndsAt);
        }

        var latest = alerts
            .GroupBy(a => (a.Kind, a.DueAt))
            .Select(g => g.MinBy(a => a.Lead)!)
            .OrderBy(a => a.FireAt)
            .ToList();
        return latest;
    }

    /// <summary>Gets the lottery cycle an alert is about.</summary>
    public static LotteryCycle CycleOf(LotteryClock clock, DeadlineAlert alert)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(alert);
        return alert.Kind == DeadlineKind.EntryOpens ? clock.CycleAt(alert.DueAt) : clock.CycleAt(alert.DueAt.AddSeconds(-1));
    }

    private static void AddBegin(List<DeadlineAlert> alerts, DeadlineKind kind, DateTimeOffset begins, DateTimeOffset ends, DateTimeOffset since, DateTimeOffset now)
    {
        // Once, at the first check after it began, while the period is still running.
        if (begins > since && begins <= now && now < ends)
        {
            alerts.Add(new DeadlineAlert(kind, begins, TimeSpan.Zero));
        }
    }

    private static void AddIfDue(
        List<DeadlineAlert> alerts,
        DeadlineKind kind,
        DateTimeOffset dueAt,
        DateTimeOffset since,
        DateTimeOffset now,
        IReadOnlyCollection<TimeSpan> leads)
    {
        if (dueAt <= now)
        {
            return;
        }

        foreach (var lead in leads.Distinct())
        {
            var alert = new DeadlineAlert(kind, dueAt, lead);
            if (alert.FireAt > since && alert.FireAt <= now)
            {
                alerts.Add(alert);
            }
        }
    }
}
