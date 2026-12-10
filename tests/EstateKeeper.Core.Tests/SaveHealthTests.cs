using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class SaveHealthTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AFailureIsAnnouncedOnceThenRemindedAndRecoveryIsAnnounced()
    {
        var health = new SaveHealth();
        Assert.Null(health.Next(Now));

        health.Failed(SavedFile.Main, SaveHealth.ReasonFor(new IOException()), Now);
        health.Failed(SavedFile.Main, SaveHealth.ReasonFor(new IOException()), Now.AddSeconds(5));
        Assert.True(health.HasProblem);

        var first = health.Next(Now.AddSeconds(5));
        Assert.NotNull(first);
        Assert.True(first!.IsError);
        Assert.Contains("lottery entries, estate visits, housing goals", first.Body, StringComparison.Ordinal);
        Assert.Null(health.Next(Now.AddMinutes(10)));

        var reminder = health.Next(Now.AddMinutes(31));
        Assert.NotNull(reminder);
        Assert.Contains("still", reminder!.Title, StringComparison.Ordinal);

        health.Succeeded(SavedFile.Main);
        Assert.False(health.HasProblem);
        var recovered = health.Next(Now.AddMinutes(32));
        Assert.False(recovered!.IsError);
        Assert.Null(health.Next(Now.AddHours(5)));
    }

    [Fact]
    public void SuccessWithoutAFailureSaysNothing()
    {
        var health = new SaveHealth();
        health.Succeeded(SavedFile.History);
        Assert.Null(health.Next(Now));
    }

    [Fact]
    public void RetriesTheMainDataEveryMinuteWhileItFails()
    {
        var health = new SaveHealth();
        Assert.False(health.RetryDue(Now));

        health.Failed(SavedFile.Main, "x", Now);
        Assert.True(health.RetryDue(Now));
        Assert.False(health.RetryDue(Now.AddSeconds(30)));
        Assert.True(health.RetryDue(Now.AddSeconds(61)));

        health.Failed(SavedFile.History, "y", Now);
        Assert.Equal(2, health.Problems.Count);
    }

    [Fact]
    public void ReasonsArePlain()
    {
        Assert.Contains("settings folder", SaveHealth.ReasonFor(new UnauthorizedAccessException()), StringComparison.Ordinal);
        Assert.Contains("another program", SaveHealth.ReasonFor(new IOException()), StringComparison.Ordinal);
        Assert.Contains("Dalamud log", SaveHealth.ReasonFor(new InvalidOperationException()), StringComparison.Ordinal);
    }
}
