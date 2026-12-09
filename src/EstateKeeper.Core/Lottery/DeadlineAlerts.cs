namespace EstateKeeper.Core.Lottery;

/// <summary>A lottery deadline the player can act on.</summary>
public enum DeadlineKind
{
    /// <summary>The entry period closes; no more entries this cycle.</summary>
    EntryCloses,

    /// <summary>The results period closes; unclaimed wins are forfeited.</summary>
    ResultsClose,
}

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
    /// </summary>
    public static IReadOnlyList<DeadlineAlert> Due(
        LotteryClock clock,
        DateTimeOffset since,
        DateTimeOffset now,
        IReadOnlyCollection<TimeSpan> leads)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(leads);
        if (now <= since || leads.Count == 0)
        {
            return [];
        }

        var maxLead = leads.Max();
        var alerts = new List<DeadlineAlert>();

        // Deadlines that matter lie in (since, now + maxLead]. Walk the cycles that cover that window.
        var cycle = clock.CycleAt(since);
        var horizon = now + maxLead;
        while (cycle.EntryStartsAt <= horizon)
        {
            AddIfDue(alerts, DeadlineKind.EntryCloses, cycle.ResultsStartAt, since, now, leads);
            AddIfDue(alerts, DeadlineKind.ResultsClose, cycle.EndsAt, since, now, leads);
            cycle = clock.CycleAt(cycle.EndsAt);
        }

        alerts.Sort((a, b) => a.FireAt.CompareTo(b.FireAt));
        return alerts;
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
