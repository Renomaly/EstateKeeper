using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ShoppingRunRecordTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);

    private static RunRecordLine Line(uint id, int wanted, int bought, long spent = 0, string where = "World", string? reason = null) =>
        new() { ItemId = id, Name = $"Item {id}", Wanted = wanted, Bought = bought, Spent = spent, Where = where, Reason = reason };

    private static ShoppingRunRecord Run(Guid? project = null, int minutes = 0, params RunRecordLine[] lines) =>
        new() { ProjectId = project, Started = Now.AddMinutes(minutes), Ended = Now.AddMinutes(minutes + 5), Lines = [.. lines] };

    [Fact]
    public void RetryPlansOnlyWhatIsStillMissing()
    {
        var run = Run(null, 0, Line(1, 2, 2), Line(2, 3, 1, reason: "too dear"), Line(3, 1, 0, reason: "no listings"));
        Assert.Equal([(2u, "Item 2", 2), (3u, "Item 3", 1)], run.Unresolved());
        Assert.Equal(3, run.Bought);
        Assert.Equal(6, run.Wanted);
    }

    [Fact]
    public void AFallbackWorldDoesNotCountTheItemTwice()
    {
        // Wanted 3 on A, got 1; the other 2 were tried on B and 1 arrived.
        var run = Run(null, 0, Line(1, 3, 1, where: "A", reason: "Trying B next"), Line(1, 2, 1, where: "B", reason: "no more listings"));
        Assert.Equal(3, run.Wanted);
        Assert.Equal(2, run.Bought);
        Assert.Equal([(1u, "Item 1", 1)], run.Unresolved());
    }

    [Fact]
    public void SavingsAreHiddenWhenUnreliableOrTheRunFellShort()
    {
        var full = Run(null, 0, Line(1, 1, 1));
        Assert.Null(full.Savings);
        full.PlannedSavings = 5_000;
        Assert.Null(full.Savings); // No items covered.
        full.SavingsItems = 1;
        Assert.Equal(5_000, full.Savings);

        var partial = Run(null, 0, Line(1, 2, 1, reason: "too dear"));
        partial.PlannedSavings = 5_000;
        partial.SavingsItems = 1;
        Assert.Null(partial.Savings);

        full.CutOff = true;
        Assert.Null(full.Savings);
    }

    [Fact]
    public void HistoryKeepsTheLastTwentyRunsPerProject()
    {
        var a = Guid.NewGuid();
        var history = new List<ShoppingRunRecord>();
        for (var i = 0; i < 25; i++)
        {
            ShoppingHistory.Add(history, Run(a, i));
            ShoppingHistory.Add(history, Run(null, i));
        }

        ShoppingHistory.Add(history, Run(Guid.NewGuid(), 0));
        Assert.Equal(20, ShoppingHistory.For(history, a).Count);
        Assert.Equal(20, ShoppingHistory.For(history, null).Count);
        Assert.Equal(41, history.Count);
        Assert.Equal(Now.AddMinutes(29), ShoppingHistory.For(history, a)[0].Ended);
        Assert.Equal(Now.AddMinutes(10), ShoppingHistory.For(history, a)[^1].Ended);
    }

    [Fact]
    public void AddingTheSameRunAgainReplacesIt()
    {
        var history = new List<ShoppingRunRecord>();
        var run = Run();
        ShoppingHistory.Add(history, run);
        run.Spent = 10;
        ShoppingHistory.Add(history, run);
        Assert.Single(history);
    }

    [Fact]
    public void RunsOfDeletedProjectsAreDropped()
    {
        var kept = Guid.NewGuid();
        var history = new List<ShoppingRunRecord> { Run(kept), Run(Guid.NewGuid()), Run() };
        Assert.Equal(1, ShoppingHistory.Prune(history, [kept]));
        Assert.Equal(2, history.Count);
    }

    [Fact]
    public void HistorySurvivesSavingAndOlderSavesLoad()
    {
        var run = Run(Guid.NewGuid(), 0, Line(1, 2, 1, 300, reason: "too dear"));
        run.PlannedSavings = 100;
        var json = System.Text.Json.JsonSerializer.Serialize(new List<ShoppingRunRecord> { run });
        var loaded = System.Text.Json.JsonSerializer.Deserialize<List<ShoppingRunRecord>>(json)!;
        Assert.Equal(run.Id, loaded[0].Id);
        Assert.Equal([(1u, "Item 1", 1)], loaded[0].Unresolved());

        // A save from before run history: the list is simply absent.
        var data = System.Text.Json.JsonSerializer.Deserialize<EstateKeeper.Core.Storage.EstateData>("{}")!;
        Assert.Empty(data.ShoppingHistory);
    }

    [Fact]
    public void AnItemPlannedOnTwoWorldsCountsBothShares()
    {
        // Renomaly's run, 2026-12-15: one vase on each of two worlds and a bed that wasn't bought read "5 of 5".
        var record = new ShoppingRunRecord
        {
            PlannedPieces = { ["#1"] = 2, ["#2"] = 1 },
            Lines =
            [
                new RunRecordLine { ItemId = 1, Name = "Vase", Wanted = 1, Bought = 1, Where = "A" },
                new RunRecordLine { ItemId = 1, Name = "Vase", Wanted = 1, Bought = 1, Where = "B" },
                new RunRecordLine { ItemId = 2, Name = "Bed", Wanted = 1, Bought = 0, Where = "C", Reason = "too dear" },
                new RunRecordLine { ItemId = 2, Name = "Bed", Wanted = 1, Bought = 0, Where = "D", Reason = "too dear" },
            ],
        };

        Assert.Equal(3, record.Wanted);
        Assert.Equal(2, record.Bought);
        var missed = Assert.Single(record.Unresolved());
        Assert.Equal((2u, "Bed", 1), missed);
    }

    [Fact]
    public void ARunOfSeveralListsShowsUnderEachOfThem()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var other = Guid.NewGuid();
        var history = new List<ShoppingRunRecord>
        {
            new()
            {
                ProjectId = first,
                Ended = DateTimeOffset.UtcNow,
                Projects = [new RunRecordProject { ProjectId = first }, new RunRecordProject { ProjectId = second }, new RunRecordProject { ProjectId = null }],
            },
        };

        Assert.Single(ShoppingHistory.For(history, first));
        Assert.Single(ShoppingHistory.For(history, second));
        Assert.Single(ShoppingHistory.For(history, null));
        Assert.Empty(ShoppingHistory.For(history, other));
    }
}
