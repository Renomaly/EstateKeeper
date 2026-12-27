using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Core.Tests;

public class YardSlotsTests
{
    // Small, medium, large, and again, for a whole ward.
    private static readonly PlotSize[] Sizes = [.. Enumerable.Range(0, 60).Select(i => (i % 3) switch { 0 => PlotSize.Small, 1 => PlotSize.Medium, _ => PlotSize.Large })];

    [Theory]
    [InlineData(1, 0, 40)]
    [InlineData(2, 40, 60)]
    [InlineData(3, 100, 80)]
    [InlineData(4, 180, 40)]
    [InlineData(30, 1720, 80)]
    public void APlotsBlockComesAfterThoseOfThePlotsBeforeIt(int plot, int start, int length) =>
        Assert.Equal((start, length), YardSlots.BlockOf(Sizes, plot));

    [Fact]
    public void TheSubdivisionStartsOver()
    {
        Assert.Equal((0, 40), YardSlots.BlockOf(Sizes, 31));
        Assert.Equal((1720, 80), YardSlots.BlockOf(Sizes, 60));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public void AnUnknownPlotHasNone(int plot) => Assert.Null(YardSlots.BlockOf(Sizes, plot));
}
