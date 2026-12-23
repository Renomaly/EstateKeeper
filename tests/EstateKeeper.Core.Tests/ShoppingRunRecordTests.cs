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

    private static readonly DateTimeOffset At = new(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);

    private static (RunLedger Book, LedgerEntry Sure, LedgerEntry Doubt) CutOffRun()
    {
        var first = Guid.NewGuid();
        var book = new RunLedger { Limit = 10_000, Started = At, ProjectId = first, Needed = 10, HaveBefore = 4 };
        book.Lists =
        [
            new RunRecordProject { ProjectId = first, Name = "First", Wanted = 1, Needed = 10, HaveBefore = 4 },
            new RunRecordProject { ProjectId = null, Name = "Unsorted", Wanted = 1, Needed = 3, HaveBefore = 1 },
        ];
        book.Shares = [new RunShare(first, 7, 1), new RunShare(null, 8, 1)];
        var sure = book.Plan(7, "Table", "Jenova", true, 1, 1_000, At)!;
        book.Send(sure, 0, 50_000, At);
        book.Observe(sure, 1, 49_000, false, At);
        var doubt = book.Plan(8, "Stool", "Balmung", true, 1, 500, At)!;
        book.Send(doubt, 0, 49_000, At);
        book.Recover(At);
        return (book, sure, doubt);
    }

    [Fact]
    public void ACutOffRunsReportCatchesUpWhenADoubtIsSettledAsBought()
    {
        var (book, _, doubt) = CutOffRun();
        var history = new List<ShoppingRunRecord>();
        ShoppingHistory.Add(history, ShoppingHistory.CutOff(book));
        Assert.Equal((1, 1_000L, 5), (history[0].Bought, history[0].Spent, history[0].HaveAfter));
        Assert.Equal(0, history[0].Projects[1].Bought);

        book.Resolve(doubt, true, At);
        var updated = ShoppingHistory.Settle(history, book, doubt);

        Assert.Same(updated, history[0]);
        Assert.Single(history);
        Assert.True(updated!.CutOff);
        Assert.Equal((2, 1_500L, 6), (updated.Bought, updated.Spent, updated.HaveAfter));
        Assert.Equal((1, 2), (updated.Projects[1].Bought, updated.Projects[1].HaveAfter));
        Assert.Contains("Balmung", updated.Worlds);
    }

    [Fact]
    public void ADoubtSettledAsNotBoughtLeavesTheReportAlone()
    {
        var (book, _, doubt) = CutOffRun();
        var history = new List<ShoppingRunRecord>();
        ShoppingHistory.Add(history, ShoppingHistory.CutOff(book));

        book.Resolve(doubt, false, At);

        Assert.Null(ShoppingHistory.Settle(history, book, doubt));
        Assert.Equal((1, 1_000L), (history[0].Bought, history[0].Spent));
    }

    [Fact]
    public void AStoppedRunsReportGainsThePurchaseSettledLater()
    {
        var (book, _, doubt) = CutOffRun();
        var record = new ShoppingRunRecord { Id = book.RunId, Spent = 1_000, Needed = 10, HaveBefore = 4, HaveAfter = 5, Lines = [Line(7, 1, 1)] };
        var history = new List<ShoppingRunRecord> { record };

        book.Resolve(doubt, true, At);
        var updated = ShoppingHistory.Settle(history, book, doubt);

        Assert.Same(record, updated);
        Assert.Equal((2, 1_500L, 6), (record.Bought, record.Spent, record.HaveAfter));
        Assert.Equal(1, record.Projects[1].Bought);
    }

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

    private static ShoppingRunRecord Combined(int minutes, params Guid?[] lists) =>
        new()
        {
            ProjectId = lists[0],
            Started = Now.AddMinutes(minutes),
            Ended = Now.AddMinutes(minutes + 5),
            Projects = [.. lists.Select(l => new RunRecordProject { ProjectId = l, Name = l?.ToString() ?? "Unsorted" })],
        };

    [Fact]
    public void ACombinedRunIsOneRecordShownForEachOfItsLists()
    {
        var project = Guid.NewGuid();
        var list = Guid.NewGuid();
        var history = new List<ShoppingRunRecord>();
        ShoppingHistory.Add(history, Combined(0, project, null, list));
        Assert.Single(history);
        Assert.Single(ShoppingHistory.For(history, project));
        Assert.Single(ShoppingHistory.For(history, null));
        Assert.Single(ShoppingHistory.For(history, list));
        Assert.Same(ShoppingHistory.For(history, project)[0], ShoppingHistory.For(history, list)[0]);
        Assert.Equal([project, null, list], ShoppingHistory.SourcesOf(history[0]));
    }

    [Fact]
    public void ACombinedRunStaysWhileItIsRecentForAnyOfItsLists()
    {
        var project = Guid.NewGuid();
        var list = Guid.NewGuid();
        var history = new List<ShoppingRunRecord>();
        ShoppingHistory.Add(history, Combined(0, project, list));

        // Twenty newer runs of the project alone push it past the project's limit, but it's still the list's only run.
        for (var i = 1; i <= ShoppingHistory.PerProject; i++)
        {
            ShoppingHistory.Add(history, Run(project, i));
        }

        Assert.Single(ShoppingHistory.For(history, list));
        Assert.Equal(ShoppingHistory.PerProject + 1, ShoppingHistory.For(history, project).Count);

        // Once it's past the limit for the list too, it goes.
        for (var i = 1; i <= ShoppingHistory.PerProject; i++)
        {
            ShoppingHistory.Add(history, Run(list, 100 + i));
        }

        Assert.DoesNotContain(history, r => r.Projects.Count > 0);
        Assert.Equal(ShoppingHistory.PerProject, ShoppingHistory.For(history, project).Count);
        Assert.Equal(ShoppingHistory.PerProject, ShoppingHistory.For(history, list).Count);
    }

    [Fact]
    public void ACombinedRunStaysWhenItsFirstListIsDeleted()
    {
        var gone = Guid.NewGuid();
        var kept = Guid.NewGuid();
        var history = new List<ShoppingRunRecord> { Combined(0, gone, kept), Combined(1, gone, Guid.NewGuid()), Combined(2, gone, null) };
        Assert.Equal(1, ShoppingHistory.Prune(history, [kept]));
        Assert.Equal(2, history.Count);
        Assert.Single(ShoppingHistory.For(history, kept));
        Assert.Single(ShoppingHistory.For(history, null));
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

    [Fact]
    public void AnInterruptedRunKnowsWhatIsStillToBuyAndWhatItsLimitLeft()
    {
        // Renomaly's run of 2026-12-15: three pieces planned, two bought, limit 1,397.
        var book = new RunLedger { Limit = 1_397, Estimate = 1_270, Started = At, Interruption = "the plugin was switched off or reloaded" };
        book.PlannedLines =
        [
            new LedgerPlanLine { ItemId = 1, Name = "Barrel Table", Quantity = 1, Where = "Hyperion" },
            new LedgerPlanLine { ItemId = 2, Name = "Tomestool", Quantity = 1, Where = "Hyperion" },
            new LedgerPlanLine { ItemId = 3, Name = "Drafting Table", Quantity = 1, Where = "Balmung" },
        ];
        var gil = 50_000L;
        foreach (var (id, name, price) in new[] { (1u, "Barrel Table", 450L), (2u, "Tomestool", 518L) })
        {
            var entry = book.Plan(id, name, "Hyperion", true, 1, price, At)!;
            book.Send(entry, 0, gil, At);
            gil -= price;
            Assert.Equal(PurchaseState.Confirmed, book.Observe(entry, 1, gil, false, At));
        }

        var record = ShoppingHistory.CutOff(book);
        Assert.True(record.CutOff);
        Assert.Equal(2, record.Bought);
        Assert.Equal(3, record.Wanted);
        Assert.Equal(968, record.Spent);
        Assert.Equal(429, record.LimitLeft);
        Assert.Equal("the plugin was switched off or reloaded", record.StoppedBecause);
        var missing = Assert.Single(record.Unresolved());
        Assert.Equal((3u, "Drafting Table", 1), missing);
        Assert.Equal("Balmung", record.Lines.Single(l => l.ItemId == 3).Where);

        // Continuing hands on what was left, never more.
        var next = new RunAuthorisation(318, 10, 0) { Carried = record.LimitLeft };
        Assert.Equal(429, next.Limit);
        Assert.False(next.CarriedTooLittle);
        Assert.True((next with { Estimate = 600 }).CarriedTooLittle);
        Assert.NotNull(next.Refuse(430, 0, 100_000));
        Assert.Null(next.Refuse(429, 0, 100_000));
    }

    [Fact]
    public void AnInterruptionNobodySawSaysSo()
    {
        var record = ShoppingHistory.CutOff(new RunLedger { Limit = 100, Started = At });
        Assert.Equal(ShoppingHistory.UnknownInterruption, record.StoppedBecause);
        Assert.Empty(record.Unresolved());
    }

    [Fact]
    public void SettlingADoubtKeepsThatTheRunWasContinued()
    {
        var (book, _, doubt) = CutOffRun();
        var history = new List<ShoppingRunRecord>();
        var saved = ShoppingHistory.CutOff(book);
        saved.ContinuedAt = At;
        ShoppingHistory.Add(history, saved);
        book.Resolve(doubt, true, At);
        Assert.Equal(At, ShoppingHistory.Settle(history, book, doubt)!.ContinuedAt);
    }

    [Theory]
    [InlineData(0, "1 second")]
    [InlineData(10, "10 seconds")]
    [InlineData(59, "59 seconds")]
    [InlineData(60, "1 minute")]
    [InlineData(150, "2 minutes")]
    public void A_short_run_says_how_many_seconds_it_took(int seconds, string words) =>
        Assert.Equal(words, ShoppingHistory.Took(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void A_run_says_how_it_ended()
    {
        static ShoppingRunRecord Ended(string? stopped, bool cutOff, params RunRecordLine[] lines) =>
            new() { Started = At, Ended = At.AddMinutes(24), StoppedBecause = stopped, CutOff = cutOff, Lines = [.. lines] };
        static RunRecordLine Bought(uint id) => new() { ItemId = id, Name = $"Item {id}", Wanted = 2, Bought = 2 };
        static RunRecordLine Missed(uint id, int pieces, string? reason) => new() { ItemId = id, Name = $"Item {id}", Wanted = pieces, Reason = reason };

        Assert.Equal("finished in 24 minutes", ShoppingHistory.Ending(Ended(null, false, Bought(1))));
        Assert.Equal("interrupted: the connection dropped", ShoppingHistory.Ending(Ended("the connection dropped", true, Bought(1), Missed(2, 3, null))));
        Assert.Equal("interrupted, for a reason that wasn't recorded", ShoppingHistory.Ending(Ended(ShoppingHistory.UnknownInterruption, true, Bought(1))));
        Assert.Equal("interrupted, for a reason that wasn't recorded", ShoppingHistory.Ending(Ended("the run was cut off", true, Bought(1))));

        // What to do about it is for the report.
        Assert.Equal("your inventory is full, and the retainer list closed", ShoppingHistory.Ending(Ended("your inventory is full, and the retainer list closed. Hand the purchases to a retainer yourself.", false, Bought(1))));
        Assert.Equal("you stopped the run", ShoppingHistory.Ending(Ended("you stopped the run", false, Bought(1), Missed(2, 3, null))));

        // The reason most of the missed pieces share, and none when nobody knows.
        Assert.Equal("6 pieces missed: over your price limit", ShoppingHistory.Ending(Ended(null, false, Bought(1), Missed(2, 1, "sold out"), Missed(3, 5, "over your price limit"))));
        Assert.Equal("1 piece missed", ShoppingHistory.Ending(Ended(null, false, Bought(1), Missed(2, 1, null))));

        // One that only collected from retainers says what it couldn't collect.
        var collecting = new ShoppingRunRecord { Started = At, Ended = At.AddSeconds(40), Collected = [new() { ItemId = 1, Wanted = 4, Bought = 4 }, new() { ItemId = 2, Wanted = 2, Bought = 1, Reason = "not there any more" }] };
        Assert.Equal("1 piece not collected: not there any more", ShoppingHistory.Ending(collecting));
        collecting.Collected.RemoveAt(1);
        Assert.Equal("finished in 40 seconds", ShoppingHistory.Ending(collecting));

        // A world that didn't have it, before another did, isn't why anything is missing.
        Assert.Equal("1 piece missed: sold out", ShoppingHistory.Ending(Ended(null, false, Missed(1, 1, "trying Siren next"), new RunRecordLine { ItemId = 1, Name = "Item 1", Wanted = 1, Bought = 1 }, Missed(2, 1, "sold out"))));
    }
}
