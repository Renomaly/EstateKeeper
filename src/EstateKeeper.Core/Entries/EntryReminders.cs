using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Entries;

/// <summary>What an entry reminder is about.</summary>
public enum EntryReminderKind
{
    /// <summary>The results period opened; check whether the entry won.</summary>
    ResultsOpen,

    /// <summary>A won plot must be claimed before results close.</summary>
    ClaimDeadline,

    /// <summary>A losing entry's refund is about to expire.</summary>
    RefundExpiring,
}

/// <summary>A reminder about one recorded entry.</summary>
/// <param name="Kind">What it is about.</param>
/// <param name="Entry">The entry.</param>
/// <param name="FireAt">When it should be shown.</param>
/// <param name="DueAt">The deadline it points at.</param>
public sealed record EntryReminder(EntryReminderKind Kind, LotteryEntry Entry, DateTimeOffset FireAt, DateTimeOffset DueAt);

/// <summary>Works out which entry reminders became due between two checks.</summary>
public static class EntryReminders
{
    /// <summary>How long before a refund expires to remind, in addition to a day before.</summary>
    public static readonly TimeSpan RefundWarning = TimeSpan.FromDays(7);

    /// <summary>
    /// Returns reminders that fire in (<paramref name="since"/>, <paramref name="now"/>] for deadlines still
    /// ahead of <paramref name="now"/>, ordered by fire time. Claim reminders use the player's alert leads.
    /// </summary>
    public static IReadOnlyList<EntryReminder> Due(
        EntryLedger ledger,
        DateTimeOffset since,
        DateTimeOffset now,
        IReadOnlyCollection<TimeSpan> claimLeads)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(claimLeads);
        if (now <= since)
        {
            return [];
        }

        var due = new List<EntryReminder>();
        foreach (var entry in ledger.All)
        {
            var cycle = ledger.CycleOf(entry);
            switch (entry.Outcome)
            {
                case EntryOutcome.Entered:
                    Add(due, EntryReminderKind.ResultsOpen, entry, cycle.ResultsStartAt, cycle.EndsAt, since, now);
                    break;
                case EntryOutcome.Won:
                    foreach (var lead in claimLeads)
                    {
                        Add(due, EntryReminderKind.ClaimDeadline, entry, cycle.EndsAt - lead, cycle.EndsAt, since, now);
                    }

                    break;
                case EntryOutcome.Lost:
                    var expires = cycle.EndsAt + EntryLedger.RefundWindow;
                    Add(due, EntryReminderKind.RefundExpiring, entry, expires - RefundWarning, expires, since, now);
                    Add(due, EntryReminderKind.RefundExpiring, entry, expires - TimeSpan.FromDays(1), expires, since, now);
                    break;
            }
        }

        // Several reminders for one entry missed while offline collapse to the most recent one.
        return due
            .GroupBy(r => (r.Kind, r.Entry.Id))
            .Select(g => g.MaxBy(r => r.FireAt)!)
            .OrderBy(r => r.FireAt)
            .ToList();
    }

    /// <summary>Gets the reminder's title.</summary>
    public static string Title(EntryReminder reminder) => reminder.Kind switch
    {
        EntryReminderKind.ResultsOpen => "Lottery results are in",
        EntryReminderKind.ClaimDeadline => "Claim your plot",
        EntryReminderKind.RefundExpiring => "Refund expiring",
        _ => "EstateKeeper",
    };

    /// <summary>Gets the reminder's message, naming the character and the local deadline.</summary>
    public static string Body(EntryReminder reminder, string characterName, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(reminder);
        var plot = reminder.Entry.PlotLabel;
        var local = TimeZoneInfo.ConvertTime(reminder.DueAt, zone);
        var when = $"{local:ddd d MMM, h:mm tt}";
        return reminder.Kind switch
        {
            EntryReminderKind.ResultsOpen => $"Check {plot} on {characterName}. If it won, claim it by {when}.",
            EntryReminderKind.ClaimDeadline => $"{characterName} won {plot}. Claim it at the placard by {when}, or half the deposit is lost.",
            EntryReminderKind.RefundExpiring => $"Collect {characterName}'s {Housing.Gil.Short(reminder.Entry.Deposit)} refund for {plot} at the placard by {when}.",
            _ => plot,
        };
    }

    private static void Add(List<EntryReminder> due, EntryReminderKind kind, LotteryEntry entry, DateTimeOffset fireAt, DateTimeOffset dueAt, DateTimeOffset since, DateTimeOffset now)
    {
        if (fireAt > since && fireAt <= now && dueAt > now)
        {
            due.Add(new EntryReminder(kind, entry, fireAt, dueAt));
        }
    }
}
