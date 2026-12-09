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
    public void Gap_covering_several_alerts_returns_them_in_order()
    {
        var alerts = DeadlineAlerts.Due(Clock, EntryCloses.AddDays(-2), EntryCloses.AddMinutes(-30), Leads);

        Assert.Equal(2, alerts.Count);
        Assert.Equal(TimeSpan.FromDays(1), alerts[0].Lead);
        Assert.Equal(TimeSpan.FromHours(1), alerts[1].Lead);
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
}
