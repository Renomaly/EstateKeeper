using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Tests;

public class DeadlineAlertsTests
{
    private static readonly LotteryClock Clock = new();
    private static readonly TimeSpan[] Leads = [TimeSpan.FromDays(1), TimeSpan.FromHours(1)];

    // Entry closes 2026-12-12 14:59 UTC; results close 2026-12-16 14:59 UTC.
    private static readonly DateTimeOffset EntryCloses = new(2026, 12, 12, 14, 59, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ResultsClose = new(2026, 12, 16, 14, 59, 0, TimeSpan.Zero);

    [Fact]
    public void Day_before_alert_fires_once_in_its_minute()
    {
        var fireAt = EntryCloses.AddDays(-1);

        var alerts = DeadlineAlerts.Due(Clock, fireAt.AddMinutes(-1), fireAt, Leads);

        var alert = Assert.Single(alerts);
        Assert.Equal(DeadlineKind.EntryCloses, alert.Kind);
        Assert.Equal(TimeSpan.FromDays(1), alert.Lead);
        Assert.Empty(DeadlineAlerts.Due(Clock, fireAt, fireAt.AddMinutes(1), Leads));
    }

    [Fact]
    public void Alerts_for_passed_deadlines_are_dropped()
    {
        // Offline from two days before entry close until after it: no stale entry alerts.
        var alerts = DeadlineAlerts.Due(Clock, EntryCloses.AddDays(-2), EntryCloses.AddHours(1), Leads);

        Assert.Empty(alerts);
    }

    [Fact]
    public void Results_close_alerts_are_reported()
    {
        var alerts = DeadlineAlerts.Due(Clock, ResultsClose.AddHours(-2), ResultsClose.AddMinutes(-5), Leads);

        var alert = Assert.Single(alerts);
        Assert.Equal(DeadlineKind.ResultsClose, alert.Kind);
        Assert.Equal(ResultsClose, alert.DueAt);
    }

    [Fact]
    public void Empty_window_or_no_leads_returns_nothing()
    {
        Assert.Empty(DeadlineAlerts.Due(Clock, EntryCloses, EntryCloses, Leads));
        Assert.Empty(DeadlineAlerts.Due(Clock, EntryCloses.AddDays(-2), EntryCloses.AddMinutes(-1), []));
    }

    [Fact]
    public void Duplicate_leads_do_not_duplicate_alerts()
    {
        var fireAt = EntryCloses.AddHours(-1);
        TimeSpan[] leads = [TimeSpan.FromHours(1), TimeSpan.FromHours(1)];

        Assert.Single(DeadlineAlerts.Due(Clock, fireAt.AddMinutes(-1), fireAt, leads));
    }

    [Fact]
    public void PeriodBeginAlertsFireOnceAndNotWhenLate()
    {
        var cycle = Clock.CycleAt(EntryCloses.AddDays(-1));
        var choices = new AlertChoices(true, [], true, []);
        var opened = DeadlineAlerts.Due(Clock, cycle.EntryStartsAt.AddMinutes(-1), cycle.EntryStartsAt.AddMinutes(1), choices);
        Assert.Equal(DeadlineKind.EntryOpens, Assert.Single(opened).Kind);
        Assert.Empty(DeadlineAlerts.Due(Clock, cycle.EntryStartsAt.AddMinutes(1), cycle.EntryStartsAt.AddMinutes(2), choices));

        // Offline when it began: still shown at the next login while entries are open, but not after.
        Assert.Single(DeadlineAlerts.Due(Clock, cycle.EntryStartsAt.AddDays(-1), cycle.EntryStartsAt.AddDays(2), choices));
        Assert.DoesNotContain(DeadlineAlerts.Due(Clock, cycle.EntryStartsAt.AddDays(-1), cycle.ResultsStartAt.AddHours(1), choices), a => a.Kind == DeadlineKind.EntryOpens);

        var results = DeadlineAlerts.Due(Clock, cycle.ResultsStartAt.AddMinutes(-1), cycle.ResultsStartAt.AddMinutes(30), choices);
        var alert = Assert.Single(results);
        Assert.Equal(DeadlineKind.ResultsOpen, alert.Kind);
        Assert.Equal(cycle, DeadlineAlerts.CycleOf(Clock, alert));
    }

    [Fact]
    public void SeparateLeadsPerDeadline()
    {
        var choices = new AlertChoices(false, [TimeSpan.FromHours(1)], false, [TimeSpan.FromDays(1)]);
        Assert.Empty(DeadlineAlerts.Due(Clock, EntryCloses.AddDays(-1).AddMinutes(-1), EntryCloses.AddDays(-1), choices));
        Assert.Single(DeadlineAlerts.Due(Clock, EntryCloses.AddHours(-1).AddMinutes(-1), EntryCloses.AddHours(-1), choices));
    }

    [Fact]
    public void MissedLeadsCollapseToTheLatest()
    {
        var leads = new[] { TimeSpan.FromDays(1), TimeSpan.FromHours(1) };
        var alerts = DeadlineAlerts.Due(Clock, EntryCloses.AddDays(-2), EntryCloses.AddMinutes(-30), leads);
        var alert = Assert.Single(alerts, a => a.Kind == DeadlineKind.EntryCloses);
        Assert.Equal(TimeSpan.FromHours(1), alert.Lead);
    }
}
