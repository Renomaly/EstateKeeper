using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Core.Tests;

public class ShoppingAutomationTests
{
    public static TheoryData<AutomatedAction> Actions()
    {
        var data = new TheoryData<AutomatedAction>();
        foreach (var action in Enum.GetValues<AutomatedAction>())
        {
            data.Add(action);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Actions))]
    public void OffRefusesEveryAutomatedAction(AutomatedAction action) =>
        Assert.Equal(ShoppingAutomation.Off, new ShoppingAutomation(false).Refuse(action));

    [Theory]
    [MemberData(nameof(Actions))]
    public void OnAllowsEveryAutomatedAction(AutomatedAction action) =>
        Assert.Null(new ShoppingAutomation(true).Refuse(action));

    [Fact]
    public void OffStopsARunAlreadyUnderWay()
    {
        Assert.True(new ShoppingAutomation(false).MustStop(running: true));
        Assert.False(new ShoppingAutomation(false).MustStop(running: false));
        Assert.False(new ShoppingAutomation(true).MustStop(running: true));
    }

    [Fact]
    public void TheBetaIsOffByDefaultAndNeedsTheWarningAccepted()
    {
        Assert.False(ShoppingAutomation.IsOn(false, null));
        Assert.False(ShoppingAutomation.IsOn(true, null));
        Assert.False(ShoppingAutomation.IsOn(false, DateTimeOffset.UtcNow));
        Assert.True(ShoppingAutomation.IsOn(true, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void TurningTheBetaOffMidRunIsSeenAtOnce()
    {
        var on = true;
        var automation = new ShoppingAutomation(() => on);
        Assert.Null(automation.Refuse(AutomatedAction.Purchase));
        Assert.False(automation.MustStop(running: true));
        on = false;
        Assert.NotNull(automation.Refuse(AutomatedAction.Purchase));
        Assert.True(automation.MustStop(running: true));
    }

    [Fact]
    public void BugReportLeavesOutNamesAndIds()
    {
        var record = new ShoppingRunRecord
        {
            ProjectName = "Secret Cottage",
            ContentId = 123456789,
            Strategy = "Balanced",
            Scope = "North America",
            Started = new DateTimeOffset(2026, 12, 16, 1, 0, 0, TimeSpan.Zero),
            Ended = new DateTimeOffset(2026, 12, 16, 1, 20, 0, TimeSpan.Zero),
            Limit = 500_000,
            Spent = 120_000,
            StoppedBecause = "you're in combat.",
            Worlds = ["Gilgamesh"],
            Lines = [new RunRecordLine { ItemId = 1, Name = "Oak Table", Wanted = 2, Bought = 1, Spent = 120_000, Where = "Gilgamesh", Planned = 60_000, Reason = "sold before the run got there" }],
            Collected = [new RunRecordLine { ItemId = 2, Name = "Pine Chair", Wanted = 1, Bought = 1, Where = "Retainer Bobbin" }],
        };
        var text = RunBugReport.Build(record, new RunBugContext("0.1.0.500", "Stable", true, true, null, [("pay up to", "10%")], "System.NullReferenceException at ShoppingRun.Search"));

        Assert.DoesNotContain("Secret Cottage", text, StringComparison.Ordinal);
        Assert.DoesNotContain("123456789", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Bobbin", text, StringComparison.Ordinal);
        Assert.DoesNotContain(record.Id.ToString(), text, StringComparison.Ordinal);
        Assert.Contains("0.1.0.500 (Stable)", text, StringComparison.Ordinal);
        Assert.Contains("Why it ended: you're in combat.", text, StringComparison.Ordinal);
        Assert.Contains("Oak Table · Gilgamesh · 1/2", text, StringComparison.Ordinal);
        Assert.Contains("NullReferenceException", text, StringComparison.Ordinal);
        Assert.Contains("walking with nothing", text, StringComparison.Ordinal);
    }
}
