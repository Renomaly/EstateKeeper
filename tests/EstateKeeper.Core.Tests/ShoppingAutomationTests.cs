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
    public void StableRefusesEveryAutomatedAction(AutomatedAction action) =>
        Assert.Equal(ShoppingAutomation.TestingOnly, new ShoppingAutomation(false).Refuse(action));

    [Theory]
    [MemberData(nameof(Actions))]
    public void TestingAllowsEveryAutomatedAction(AutomatedAction action) =>
        Assert.Null(new ShoppingAutomation(true).Refuse(action));

    [Fact]
    public void StableStopsARunAlreadyUnderWay()
    {
        Assert.True(new ShoppingAutomation(false).MustStop(running: true));
        Assert.False(new ShoppingAutomation(false).MustStop(running: false));
        Assert.False(new ShoppingAutomation(true).MustStop(running: true));
    }
}
