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
        Assert.Equal((list, true), PlacedRead.Choose(list, Count((5, 4))));
    }

    [Fact]
    public void WithoutTheListTheRoomsAreCounted()
    {
        var table = Count((5, 200), (6, 97));
        Assert.Equal((table, true), PlacedRead.Choose(Count(), table));
        Assert.Equal((table, true), PlacedRead.Choose(null, table));
    }

    [Fact]
    public void NothingToGoBySaysNothing()
    {
        var empty = Count();
        Assert.Equal((empty, false), PlacedRead.Choose(empty, null));
        Assert.Equal((empty, false), PlacedRead.Choose(empty, Count()));
        Assert.Null(PlacedRead.Choose(null, null));
    }

    [Fact]
    public void APieceSomeoneElseTookAwayGoesOnAVisitAndAnEmptyTableForgetsNothing()
    {
        const string Key = "estate:x:placed";
        List<FurnishingStock> stocks = [new() { Key = Key, Place = StockPlace.PlacedIndoors, Items = new() { [5] = 3, [6] = 1 } }];
        var gate = new PlaceReadGate();
        gate.At(Guid.NewGuid(), Now);
        var t = Now + PlaceReadGate.Settle;

        var (nothing, unsure) = PlacedRead.Choose(Count(), Count())!.Value;
        Assert.False(gate.AcceptList(stocks, Key, nothing.Items, unsure, t));
        Assert.False(gate.AcceptList(stocks, Key, nothing.Items, unsure, t.AddMinutes(5)));

        var (fewer, sure) = PlacedRead.Choose(Count(), Count((5, 3)))!.Value;
        Assert.False(gate.AcceptList(stocks, Key, fewer.Items, sure, t.AddMinutes(6)));
        Assert.True(gate.AcceptList(stocks, Key, fewer.Items, sure, t.AddMinutes(6).AddSeconds(5)));
    }

    private const uint LetterBox = 6475, Lamp = 5, Bench = 6;

    private static readonly FurnishingStock Remembered = new()
    {
        Key = "yard",
        Items = new() { [LetterBox] = 1, [Lamp] = 3, [Bench] = 2 },
        Dyed = new() { [FurnishingInventory.DyedKey(LetterBox, 7)] = 1, [FurnishingInventory.DyedKey(Lamp, 7)] = 3 },
    };

    [Fact]
    public void AYardKeepsTheKindsItsTableLeavesOut()
    {
        var table = new FurnishingCount(new() { [Lamp] = 2, [Bench] = 4 }, new() { [FurnishingInventory.DyedKey(Lamp, 9)] = 1 });

        foreach (var closed in new[] { Count(), null })
        {
            var (read, sure) = PlacedRead.ChooseYard(closed, table, Remembered)!.Value;

            Assert.True(sure);
            Assert.Equal(new() { [LetterBox] = 1, [Lamp] = 2, [Bench] = 4 }, read.Items);
            Assert.Equal(new() { [FurnishingInventory.DyedKey(LetterBox, 7)] = 1, [FurnishingInventory.DyedKey(Lamp, 9)] = 1 }, read.Dyed);
        }

        Assert.Equal(table.Items, PlacedRead.ChooseYard(null, table, null)!.Value.Count.Items);
    }

    [Fact]
    public void AYardsTableGoesBeforeAListThatWasClosed()
    {
        // The list still says 3 lamps, and someone else took one away since.
        var list = Count((LetterBox, 1), (Lamp, 3), (Bench, 2));
        var (read, sure) = PlacedRead.ChooseYard(list, Count((Lamp, 2), (Bench, 2)), Remembered)!.Value;

        Assert.True(sure);
        Assert.Equal(new() { [LetterBox] = 1, [Lamp] = 2, [Bench] = 2 }, read.Items);
    }

    [Fact]
    public void AYardsListSaysWhenAKindTheTableLeavesOutIsGone()
    {
        var (read, _) = PlacedRead.ChooseYard(Count((Lamp, 3), (Bench, 2)), Count((Lamp, 3), (Bench, 2)), Remembered)!.Value;

        Assert.Equal(new() { [Lamp] = 3, [Bench] = 2 }, read.Items);
    }

    [Fact]
    public void AYardWithoutAUsableTableGoesByItsList()
    {
        var list = Count((Lamp, 3));
        var empty = Count();
        Assert.Equal((list, true), PlacedRead.ChooseYard(list, null, Remembered));
        Assert.Equal((empty, false), PlacedRead.ChooseYard(empty, Count(), Remembered));
        Assert.Null(PlacedRead.ChooseYard(null, null, Remembered));
    }

    [Fact]
    public void ATableThatFilledUpIsCountedForTheRestOfTheVisit()
    {
        var gate = new PlaceReadGate();
        gate.At("home", Now);

        Assert.False(gate.Filled("yard", 0, 0));
        Assert.False(gate.Filled("yard", 40, 297));
        Assert.True(gate.Filled("yard", 297, 297));

        // Taken away, and still among the drawn ones.
        Assert.True(gate.Filled("yard", 296, 297));
        Assert.False(gate.Filled("yard", 0, 297));
        Assert.False(gate.Filled("rooms", 40, 297));

        gate.At("elsewhere", Now);
        Assert.False(gate.Filled("yard", 296, 297));
    }

    [Fact]
    public void TheGameMayDrawFewerPiecesThanThereAre()
    {
        Assert.True(new PlaceReadGate().Filled("rooms", 297, 250));
    }
}
