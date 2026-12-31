using EstateKeeper.Core.Performance;

namespace EstateKeeper.Run.Tests;

/// <summary>What is compiled in the background after loading, so that no first open has to wait for it.</summary>
public sealed class CodeWarmupTests
{
    /// <summary>
    /// Caretaker's shared code has a namespace of its own, and was left out at first: he was then compiled on the game thread
    /// when he first came out (the 386 ms hitch DalamudQA saw on PR 205 fits that).
    /// </summary>
    [Fact]
    public void CaretakerIsCompiledToo()
    {
        var wanted = CodeWarmup.Wanted().ToHashSet();
        var drawn = CodeWarmer.TypesIn(typeof(CaretakerStage).Assembly, "Renomaly.Caretaker").ToList();
        var figure = CodeWarmer.TypesIn(typeof(CaretakerFigure).Assembly, "Renomaly.Caretaker").ToList();

        Assert.Contains(typeof(CaretakerStage), drawn);
        Assert.Contains(typeof(CaretakerFigure), figure);
        Assert.All(drawn.Concat(figure), t => Assert.Contains(t, wanted));
    }
}
