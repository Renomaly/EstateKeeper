using EstateKeeper.Core.Live;
using EstateKeeper.Core.Performance;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class CodeWarmerTests
{
    [Fact]
    public void PreparesTheOddsAndPlotCodeWithoutThrowing()
    {
        var types = CodeWarmer.TypesIn(typeof(Opportunities).Assembly, "EstateKeeper.Core.Planning", "EstateKeeper.Core.Live").ToList();
        Assert.Contains(typeof(Opportunities), types);
        Assert.Contains(typeof(PlotAvailability), types);
        Assert.DoesNotContain(types, t => t.Namespace == "EstateKeeper.Core.Shopping");
        Assert.True(CodeWarmer.Prepare(types) > 100);
    }

    [Fact]
    public void StopsWhenCancelled()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Equal(0, CodeWarmer.Prepare(CodeWarmer.TypesIn(typeof(Opportunities).Assembly, "EstateKeeper.Core"), cancelled.Token));
    }
}
