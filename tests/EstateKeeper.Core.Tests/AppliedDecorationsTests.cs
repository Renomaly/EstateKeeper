using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Core.Tests;

/// <summary>Designs applied to placed pieces count as owned (Renomaly, 2026-12-22).</summary>
public class AppliedDecorationsTests
{
    private const uint Masonwork = 8831;
    private const uint Painting = 16938;
    private const uint Partition = 39392;

    // Rows as in the game's VaseFlower sheet; key 22 is a wall on a partition but something else in a frame.
    private static readonly AppliedDecorations Decorations = new(
    [
        new(0, 0, 0), new(1, 101, 14071), new(1001, 1, Painting), new(1022, 22, 16960), new(2000, 0, 0), new(2022, 22, Masonwork),
        new(2020, 20, 100), new(2050, 20, 200),
    ]);

    [Fact]
    public void ReadsTheKeyForTheKindOfHolder()
    {
        Assert.Equal(Masonwork, Decorations.ItemFor(3, 22));
        Assert.Equal(16960u, Decorations.ItemFor(2, 22));
        Assert.Null(Decorations.ItemFor(3, 0));
        Assert.Null(Decorations.ItemFor(3, 999));
        Assert.Equal(100u, Decorations.ItemFor(3, 20));
    }

    [Fact]
    public void OnlyFramesPartitionsAndCanvasesHoldDesigns()
    {
        Assert.Equal(3u, AppliedDecorations.HolderOf(12, 3));
        Assert.Equal(7u, AppliedDecorations.HolderOf(12, 7));
        Assert.Null(AppliedDecorations.HolderOf(12, 1)); // vase
        Assert.Null(AppliedDecorations.HolderOf(0, 3));
        Assert.Null(AppliedDecorations.HolderOf(7, 3)); // a meal
    }

    [Fact]
    public void AppliedWallsStillCountTowardTheProject()
    {
        var home = Guid.NewGuid();
        var project = Guid.NewGuid();
        var placed = new Dictionary<uint, int> { [Partition] = 12 };
        Decorations.AddTo(placed, new Dictionary<uint, int> { [Masonwork] = 4 }, complete: true, remembered: null);
        var stocks = new List<FurnishingStock>
        {
            new() { Key = "placed", Place = StockPlace.PlacedIndoors, EstateId = home, Items = placed },
            new() { Key = "bags", Place = StockPlace.Bags, CharacterId = 1, Items = new() { [Masonwork] = 2 } },
        };

        // 14 needed, 6 bought, 4 of them already on partitions: 8 to buy, not 12.
        var line = Availability.For(Masonwork, 14, stocks, 1, project, home, [], new AvailabilityOptions());
        Assert.Equal(6, line.Counted);
        Assert.Equal(8, line.Missing);
        Assert.Equal(12, placed[Partition]);
    }

    [Fact]
    public void AHalfLoadedHomeKeepsWhatWasRemembered()
    {
        var remembered = new Dictionary<uint, int> { [Masonwork] = 6, [Partition] = 12 };
        var placed = new Dictionary<uint, int> { [Partition] = 3 };
        Decorations.AddTo(placed, new Dictionary<uint, int> { [Masonwork] = 1 }, complete: false, remembered);
        Assert.Equal(6, placed[Masonwork]);
        Assert.Equal(3, placed[Partition]); // Only designs are held over; the pieces themselves were read.
    }

    [Fact]
    public void ARemovedWallStopsCounting()
    {
        var placed = new Dictionary<uint, int> { [Partition] = 12 };
        Decorations.AddTo(placed, new Dictionary<uint, int>(), complete: true, new Dictionary<uint, int> { [Masonwork] = 6 });
        Assert.False(placed.ContainsKey(Masonwork));
    }
}
