using EstateKeeper.Core.Asking;

namespace EstateKeeper.Core.Tests;

/// <summary>When a reminder that the player asked for once is due.</summary>
public class AskedReminderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ATimeIsDueWhenItComesAndStaysDueWhileThePlayerIsAway()
    {
        var reminder = new AskedReminder { Words = "Collect my refund", At = Now.AddHours(2) };
        Assert.Equal(AskedState.Waiting, reminder.StateAt(Now));
        Assert.Equal(AskedState.Waiting, reminder.StateAt(Now.AddMinutes(119)));
        Assert.Equal(AskedState.Due, reminder.StateAt(Now.AddHours(2)));
        Assert.Equal(AskedState.Due, reminder.StateAt(Now.AddDays(3)));
    }

    [Fact]
    public void CropsAreDueWithTheFirstOneThatIsReady()
    {
        var reminder = new AskedReminder { Crop = 50, Home = Guid.NewGuid() };
        Assert.Equal(AskedState.Waiting, reminder.StateOf(8, 0));
        Assert.Equal(AskedState.Due, reminder.StateOf(8, 1));
    }

    [Fact]
    public void ThoseThatWereReadyWhenItWasAskedDoNotCount()
    {
        var reminder = new AskedReminder { Crop = 50, Home = Guid.NewGuid(), Before = 2 };
        Assert.Equal(AskedState.Waiting, reminder.StateOf(8, 2));

        // Both are harvested, and then the next one is ready.
        Assert.Equal(AskedState.Waiting, reminder.StateOf(6, 0));
        Assert.Equal(AskedState.Due, reminder.StateOf(6, 1));
    }

    /// <summary>One about a time is told as soon as that comes. One about crops waits until they're looked at.</summary>
    [Fact]
    public void ItSaysWhenATimeIsUp()
    {
        List<AskedReminder> kept = [new() { Crop = 50, Home = Guid.NewGuid(), At = Now }, new() { At = Now.AddMinutes(1) }];
        Assert.False(AskedReminder.TimeIsUp(null, Now));
        Assert.False(AskedReminder.TimeIsUp(kept, Now.AddSeconds(59)));
        Assert.True(AskedReminder.TimeIsUp(kept, Now.AddMinutes(1)));
    }

    [Theory]
    [InlineData("", 3)]
    [InlineData("the raid", 1)]
    [InlineData("raid tomorrow", 0)]
    [InlineData("harvest", 0)]
    public void ItIsFoundByWhatItIsAbout(string about, int count)
    {
        AskedReminder[] kept = [new() { Words = "Do my raid!", At = Now.AddHours(2) }, new() { At = Now.AddHours(1) }, new() { Words = "Collect my refund", At = Now.AddHours(3) }];
        var found = AskedReminder.About(kept, about);
        Assert.Equal(count, found.Count);
        Assert.Equal(found.OrderBy(r => r.At), found);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 2)]
    public void WithoutAnyLeftThatGrowItIsOver(int growing, int ready) =>
        Assert.Equal(AskedState.Over, new AskedReminder { Crop = 50, Home = Guid.NewGuid(), Before = 2 }.StateOf(growing, ready));
}
