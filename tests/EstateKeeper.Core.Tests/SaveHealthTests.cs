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
        Assert.True(recovered.Solved);
        Assert.Equal("Nothing was lost.", recovered.Short);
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
    public void AFailureThatPassesInAMomentSaysNothing()
    {
        // As in game on 2026-12-26: two saves 26 ms apart failed, and the next try worked.
        var health = new SaveHealth();
        health.Failed(SavedFile.Main, "x", Now);
        health.Failed(SavedFile.Main, "x", Now.AddMilliseconds(26));
        Assert.Null(health.Next(Now.AddSeconds(1)));
        Assert.Empty(health.Problems);

        Assert.True(health.RetryDue(Now.AddSeconds(2)));
        health.Succeeded(SavedFile.Main);
        Assert.Null(health.Next(Now.AddSeconds(2)));
        Assert.Null(health.Next(Now.AddHours(1)));
        Assert.False(health.RetryDue(Now.AddHours(1)));
    }

    [Fact]
    public void RetriesTheMainDataSoonAtFirstThenEveryTenSecondsWhileItFails()
    {
        var health = new SaveHealth();
        Assert.False(health.RetryDue(Now));

        health.Failed(SavedFile.Main, "x", Now);
        foreach (var second in new[] { 2, 4, 6 })
        {
            Assert.False(health.RetryDue(Now.AddSeconds(second - 1)));
            Assert.Null(health.Next(Now.AddSeconds(second)));
            Assert.True(health.RetryDue(Now.AddSeconds(second)));
            health.Failed(SavedFile.Main, "x", Now.AddSeconds(second));
        }

        Assert.True(health.Next(Now.AddSeconds(6))!.IsError);
        Assert.False(health.RetryDue(Now.AddSeconds(15)));
        Assert.True(health.RetryDue(Now.AddSeconds(16)));

        health.Failed(SavedFile.History, "y", Now);
        Assert.Single(health.Problems);
        health.Failed(SavedFile.History, "y", Now.AddMinutes(5));
        Assert.Equal(2, health.Problems.Count);
    }

    [Fact]
    public void SaysWhetherThePlayerHearsAboutAFailure()
    {
        var health = new SaveHealth();
        Assert.False(health.IsFailing(SavedFile.Main));
        Assert.Equal(SaveFailure.Quiet, health.Failed(SavedFile.Main, "x", Now));
        Assert.True(health.IsFailing(SavedFile.Main));
        Assert.False(health.IsFailing(SavedFile.History));
        Assert.Equal(SaveFailure.Quiet, health.Failed(SavedFile.Main, "x", Now.AddSeconds(4)));
        Assert.Equal(SaveFailure.Announced, health.Failed(SavedFile.Main, "x", Now.AddSeconds(6)));
        Assert.Equal(SaveFailure.Ongoing, health.Failed(SavedFile.Main, "x", Now.AddSeconds(16)));

        health.Succeeded(SavedFile.Main);
        Assert.False(health.IsFailing(SavedFile.Main));
    }

    [Fact]
    public void ReasonsArePlain()
    {
        Assert.Contains("settings folder", SaveHealth.ReasonFor(new UnauthorizedAccessException()), StringComparison.Ordinal);
        Assert.Contains("another program", SaveHealth.ReasonFor(new UnauthorizedAccessException()), StringComparison.Ordinal);
        Assert.Contains("another program", SaveHealth.ReasonFor(new IOException()), StringComparison.Ordinal);
        Assert.Contains("Dalamud log", SaveHealth.ReasonFor(new InvalidOperationException()), StringComparison.Ordinal);
    }
}
