using System.Text.Json;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Tests;

public sealed class RunLedgersTests
{
    private static RunLedger Run(ulong character, bool closed = false) => new() { ContentId = character, Closed = closed };

    [Fact]
    public void EachCharacterGetsItsOwnRunBack()
    {
        var data = new EstateData { ActiveRun = Run(1) };
        var first = data.ActiveRun;
        Assert.True(RunLedgers.SwitchTo(data, 2));
        Assert.Null(data.ActiveRun);
        data.ActiveRun = Run(2);
        Assert.True(RunLedgers.SwitchTo(data, 3));
        Assert.Equal(2, data.OtherRuns!.Count);
        Assert.True(RunLedgers.SwitchTo(data, 1));
        Assert.Same(first, data.ActiveRun);
        Assert.Equal(2UL, Assert.Single(data.OtherRuns).ContentId);
        Assert.False(RunLedgers.SwitchTo(data, 1));
    }

    [Fact]
    public void AFinishedRunIsLetGoAndNobodyLoggedInChangesNothing()
    {
        var data = new EstateData { ActiveRun = Run(1, closed: true) };
        Assert.False(RunLedgers.SwitchTo(data, 0));
        Assert.True(RunLedgers.SwitchTo(data, 2));
        Assert.Null(data.ActiveRun);
        Assert.Null(data.OtherRuns);
        Assert.False(RunLedgers.SwitchTo(data, 2));
    }

    [Fact]
    public void AnOlderFileLoadsAndTheFileOnlyNamesOtherRunsWhenThereAreSome()
    {
        var older = JsonSerializer.Deserialize<EstateData>(JsonSerializer.Serialize(new EstateData { ActiveRun = Run(1) }))!;
        Assert.Equal(1UL, older.ActiveRun!.ContentId);
        Assert.DoesNotContain("OtherRuns", JsonSerializer.Serialize(older), StringComparison.Ordinal);

        RunLedgers.SwitchTo(older, 2);
        var saved = JsonSerializer.Deserialize<EstateData>(JsonSerializer.Serialize(older))!;
        Assert.Equal(1UL, Assert.Single(saved.OtherRuns!).ContentId);
    }
}
