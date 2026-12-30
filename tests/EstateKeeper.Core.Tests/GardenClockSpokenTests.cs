using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>How Caretaker says a time.</summary>
public class GardenClockSpokenTests
{
    // Sunday 27 December 2026, 4 PM.
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 16, 0, 0, TimeSpan.Zero);

    private static readonly GardenClock Clock = new(Now, TimeZoneInfo.Utc);

    [Theory]
    [InlineData(1, "tonight at 5 PM", "by 5 PM tonight")]
    [InlineData(0.5, "today at 4:30 PM", "by 4:30 PM today")]
    [InlineData(4, "tonight at 8 PM", "by 8 PM tonight")]
    [InlineData(8, "tonight at midnight", "by midnight tonight")]
    [InlineData(17, "tomorrow at 9 AM", "by tomorrow at 9 AM")]
    [InlineData(32, "on Tuesday at 12 AM", "by the end of Monday")]
    [InlineData(69, "on Wednesday at 1 PM", "by Wednesday at 1 PM")]
    [InlineData(304, "on Sat 9 Jan", "by Sat 9 Jan")]
    public void ATimeIsSaidAsPeopleSpeak(double hours, string at, string by)
    {
        var time = Now.AddHours(hours);
        Assert.Equal((at, by), (Clock.Spoken(time), Clock.SpokenBy(time)));
    }

    [Theory]
    [InlineData(4, "8 PM")]
    [InlineData(8, "Midnight")]
    [InlineData(17, "Mon")]
    [InlineData(32, "Mon")]
    [InlineData(33, "Tue")]
    public void ALimitIsShortWhereThereIsLittleRoom(double hours, string by) => Assert.Equal(by, Clock.ShortestBy(Now.AddHours(hours)));
}
