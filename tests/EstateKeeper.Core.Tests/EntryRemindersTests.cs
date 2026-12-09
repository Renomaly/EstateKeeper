using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class EntryRemindersTests
{
    // Cycle: entry 7 Dec 14:59 UTC, results 12 Dec 14:59, ends 16 Dec 14:59.
    private static readonly DateTimeOffset InEntry = new(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ResultsOpen = new(2026, 12, 12, 14, 59, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CycleEnd = new(2026, 12, 16, 14, 59, 0, TimeSpan.Zero);
    private static readonly TimeSpan[] Leads = [TimeSpan.FromDays(1), TimeSpan.FromHours(1)];

    private static (EntryLedger Ledger, LotteryEntry Entry) Setup()
    {
        var ledger = new EntryLedger([], new LotteryClock());
        var entry = ledger.Add(
            new LotteryEntry { CharacterId = 1, World = "Adamantoise", District = ResidentialDistrict.LavenderBeds, Ward = 14, Plot = 27, Size = PlotSize.Large, Deposit = 44_800_000 },
            InEntry);
        return (ledger, entry);
    }

    [Fact]
    public void RemindsWhenResultsOpen()
    {
        var (ledger, _) = Setup();

        var due = EntryReminders.Due(ledger, ResultsOpen.AddMinutes(-1), ResultsOpen.AddMinutes(1), Leads);

        var reminder = Assert.Single(due);
        Assert.Equal(EntryReminderKind.ResultsOpen, reminder.Kind);
        Assert.Equal(CycleEnd, reminder.DueAt);
    }

    [Fact]
    public void NothingDuringTheEntryPeriod()
    {
        var (ledger, _) = Setup();
        Assert.Empty(EntryReminders.Due(ledger, InEntry, InEntry.AddDays(1), Leads));
    }

    [Fact]
    public void WonEntriesGetClaimRemindersAtEachLead()
    {
        var (ledger, entry) = Setup();
        ledger.SetOutcome(entry.Id, EntryOutcome.Won);

        var dayBefore = EntryReminders.Due(ledger, CycleEnd.AddDays(-1).AddMinutes(-1), CycleEnd.AddDays(-1).AddMinutes(1), Leads);
        var hourBefore = EntryReminders.Due(ledger, CycleEnd.AddHours(-1).AddMinutes(-1), CycleEnd.AddHours(-1).AddMinutes(1), Leads);

        Assert.Equal(EntryReminderKind.ClaimDeadline, Assert.Single(dayBefore).Kind);
        Assert.Equal(EntryReminderKind.ClaimDeadline, Assert.Single(hourBefore).Kind);
    }

    [Fact]
    public void ClaimedEntriesAreQuiet()
    {
        var (ledger, entry) = Setup();
        ledger.SetOutcome(entry.Id, EntryOutcome.Won);
        ledger.SetOutcome(entry.Id, EntryOutcome.Claimed);

        Assert.Empty(EntryReminders.Due(ledger, ResultsOpen, CycleEnd, Leads));
    }

    [Fact]
    public void LostEntriesGetRefundRemindersAWeekAndADayBefore()
    {
        var (ledger, entry) = Setup();
        ledger.SetOutcome(entry.Id, EntryOutcome.Lost);
        var expires = CycleEnd + EntryLedger.RefundWindow;

        var weekBefore = EntryReminders.Due(ledger, CycleEnd, expires.AddDays(-6), Leads);
        Assert.Equal(expires.AddDays(-7), Assert.Single(weekBefore).FireAt);

        var dayBefore = EntryReminders.Due(ledger, expires.AddDays(-6), expires.AddMinutes(-1), Leads);
        Assert.Equal(expires.AddDays(-1), Assert.Single(dayBefore).FireAt);

        // Offline through both: only the latest is shown at the next login.
        var missed = EntryReminders.Due(ledger, CycleEnd, expires.AddMinutes(-1), Leads);
        Assert.Equal(EntryReminderKind.RefundExpiring, Assert.Single(missed).Kind);
        Assert.Equal(expires.AddDays(-1), missed[0].FireAt);
    }

    [Fact]
    public void LongBreaksDoNotReplayPastDeadlines()
    {
        var (ledger, _) = Setup();
        Assert.Empty(EntryReminders.Due(ledger, InEntry, CycleEnd.AddDays(1), Leads));
    }

    [Fact]
    public void BodyNamesCharacterPlotAndDeadline()
    {
        var (ledger, entry) = Setup();
        ledger.SetOutcome(entry.Id, EntryOutcome.Won);
        var reminder = new EntryReminder(EntryReminderKind.ClaimDeadline, entry, CycleEnd.AddDays(-1), CycleEnd);

        var body = EntryReminders.Body(reminder, "Alex", TimeZoneInfo.Utc);

        Assert.Contains("Alex won The Lavender Beds, Ward 14, Plot 27", body);
        Assert.Contains("Wed 16 Dec, 2:59 PM", body);
    }
}
