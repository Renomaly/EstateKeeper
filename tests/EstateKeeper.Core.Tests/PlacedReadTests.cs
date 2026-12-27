using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Core.Tests;

public class PlacedReadTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    private static FurnishingCount Count(params (uint Item, int Pieces)[] items) => new(items.ToDictionary(i => i.Item, i => i.Pieces), []);

    [Fact]
    public void AnOpenListIsBelievedFirst()
    {
        var list = Count((5, 3));
        Assert.Equal((list, true), PlacedRead.Choose(list, Count((5, 4)), 4));
    }

    [Fact]
    public void WithoutTheListTheRoomsAreCounted()
    {
        var table = Count((5, 200), (6, 97));
        Assert.Equal((table, true), PlacedRead.Choose(Count(), table, 297));
        Assert.Equal((table, true), PlacedRead.Choose(null, table, 297));

        // The game may draw fewer than there are.
        Assert.Equal((table, true), PlacedRead.Choose(null, table, 250));
    }

    [Fact]
    public void ATableThatIsStillFillingSaysNothing()
    {
        var empty = Count();
        Assert.Equal((empty, false), PlacedRead.Choose(empty, Count((5, 40)), 297));
        Assert.Equal((empty, false), PlacedRead.Choose(empty, Count(), 0));
        Assert.Null(PlacedRead.Choose(null, Count((5, 40)), 297));
        Assert.Null(PlacedRead.Choose(null, null, 0));
    }

    [Fact]
    public void APieceSomeoneElseTookAwayGoesOnAVisitAndAnEmptyTableForgetsNothing()
    {
        const string Key = "estate:x:placed";
        List<FurnishingStock> stocks = [new() { Key = Key, Place = StockPlace.PlacedIndoors, Items = new() { [5] = 3, [6] = 1 } }];
        var gate = new PlaceReadGate();
        gate.At(Guid.NewGuid(), Now);
        var t = Now + PlaceReadGate.Settle;

        var (nothing, unsure) = PlacedRead.Choose(Count(), Count(), 0)!.Value;
        Assert.False(gate.AcceptList(stocks, Key, nothing.Items, unsure, t));
        Assert.False(gate.AcceptList(stocks, Key, nothing.Items, unsure, t.AddMinutes(5)));

        var (fewer, sure) = PlacedRead.Choose(Count(), Count((5, 3)), 3)!.Value;
        Assert.False(gate.AcceptList(stocks, Key, fewer.Items, sure, t.AddMinutes(6)));
        Assert.True(gate.AcceptList(stocks, Key, fewer.Items, sure, t.AddMinutes(6).AddSeconds(5)));
    }
}
