using EstateKeeper.Core.Estates;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ChoreTextTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero); // A Monday.

    [Theory]
    [InlineData(1, "every hour")]
    [InlineData(5, "every 5 hours")]
    [InlineData(24, "every day")]
    [InlineData(36, "every 36 hours")]
    [InlineData(72, "every 3 days")]
    [InlineData(168, "every week")]
    [InlineData(336, "every 2 weeks")]
    [InlineData(720, "every month")]
    [InlineData(2160, "every 3 months")]
    public void ARoundIsNamedInItsLargestUnit(int hours, string words)
    {
        var every = TimeSpan.FromHours(hours);
        Assert.Equal(words, ChoreText.Every(every));
        var (number, unit) = ChoreText.Split(every);
        Assert.Equal(every, ChoreText.Round(number, unit));
    }

    // The rows of the approved Upkeep page: a daily chore that is due, one due tomorrow, one just done, one far ahead.
    [Theory]
    [InlineData(1, 25, ChoreState.Due, "due today")]
    [InlineData(3, 48, ChoreState.Waiting, "due tomorrow")]
    [InlineData(7, 24, ChoreState.Done, "done yesterday")]
    [InlineData(7, 50, ChoreState.Done, "done Saturday")]
    [InlineData(7, 72, ChoreState.Waiting, "due Friday")]
    [InlineData(30, 312, ChoreState.Waiting, "due 14 Jan")]
    [InlineData(1, 1, ChoreState.Done, "done today")]
    [InlineData(1, 14, ChoreState.Waiting, "due in 10 hours")]
    [InlineData(1, 48, ChoreState.Due, "due since yesterday")]
    [InlineData(1, 96, ChoreState.Due, "due since Friday")]
    [InlineData(1, 480, ChoreState.Due, "due since 9 Dec")]
    public void AChoreSaysWhenItsNextTimeIs(int days, int hoursAgo, ChoreState state, string words)
    {
        var chore = new Chore { Title = "Water the garden patch", Every = TimeSpan.FromDays(days), LastDoneAt = Now.AddHours(-hoursAgo) };
        Assert.Equal((state, words), ChoreText.When(chore, Now, TimeZoneInfo.Utc));
        Assert.Equal(state == ChoreState.Due, chore.IsDue(Now));
    }

    [Theory]
    [InlineData(10, ChoreState.Done, "done today")]
    [InlineData(25, ChoreState.Waiting, "due in 35 minutes")]
    [InlineData(59, ChoreState.Waiting, "due in a minute")]
    [InlineData(60, ChoreState.Due, "due now")]
    public void AnHourlyChoreCountsInMinutes(int minutesAgo, ChoreState state, string words)
    {
        var chore = new Chore { Title = "Feed the chocobo", Every = TimeSpan.FromHours(1), LastDoneAt = Now.AddMinutes(-minutesAgo) };
        Assert.Equal((state, words), ChoreText.When(chore, Now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void ANewChoreIsNotDoneYet() =>
        Assert.Equal((ChoreState.Due, "not done yet"), ChoreText.When(new Chore { Title = "Tend the garden" }, Now, TimeZoneInfo.Utc));

    [Fact]
    public void AChoreOfAFewHoursLooksPastMidnight()
    {
        var late = new DateTimeOffset(2026, 12, 28, 23, 0, 0, TimeSpan.Zero);
        var chore = new Chore { Title = "Feed the chocobo", Every = TimeSpan.FromHours(6), LastDoneAt = late.AddHours(-3) };
        Assert.Equal((ChoreState.Waiting, "due in 3 hours"), ChoreText.When(chore, late, TimeZoneInfo.Utc));
    }
}
