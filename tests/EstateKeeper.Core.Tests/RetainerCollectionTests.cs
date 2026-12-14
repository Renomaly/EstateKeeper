using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class RetainerCollectionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);

    private static FurnishingStock Stock(string key, StockPlace place, string label = "R") =>
        new() { Key = key, Place = place, Label = label, SeenAt = Now.AddDays(-3) };

    private static (StockLocation, OwnershipState) At(FurnishingStock stock, int count, OwnershipState state = OwnershipState.NeedsRetrieval) =>
        (new StockLocation(stock, count), state);

    [Fact]
    public void TakesOnlyWhatTheListNeedsFromTheFullestRetainer()
    {
        var a = Stock("retainer:11", StockPlace.Retainer, "A");
        var b = Stock("retainer:22", StockPlace.Retainer, "B");

        var plan = RetainerCollection.Plan([(1u, "Shelf", 5, [At(a, 2), At(b, 4)])]);

        Assert.Equal(2, plan.Count);
        Assert.Equal((22ul, 4), (plan[0].RetainerId, plan[0].Quantity));
        Assert.Equal((11ul, 1), (plan[1].RetainerId, plan[1].Quantity));
    }

    [Fact]
    public void TheStoreroomAndOtherStatesAreLeftAlone()
    {
        var room = Stock("storeroom:1", StockPlace.Storeroom);
        var other = Stock("retainer:33", StockPlace.Retainer);

        var plan = RetainerCollection.Plan([(1u, "Shelf", 3, [At(room, 3), At(other, 3, OwnershipState.OtherCharacter)])]);

        Assert.Empty(plan);
    }

    [Fact]
    public void TwoLinesOfOneItemNeverTakeMoreThanARetainerHolds()
    {
        var a = Stock("retainer:11", StockPlace.Retainer);

        var plan = RetainerCollection.Plan([(1u, "Bed", 2, [At(a, 3)]), (1u, "Bed", 2, [At(a, 3)])]);

        var only = Assert.Single(plan);
        Assert.Equal(3, only.Quantity);
    }

    [Fact]
    public void UntickedItemsAndNothingToRetrieveAreSkipped()
    {
        var a = Stock("retainer:11", StockPlace.Retainer);

        var plan = RetainerCollection.Plan(
            [(1u, "Bed", 2, [At(a, 3)]), (2u, "Vase", 0, [At(a, 3)]), (3u, "Rug", 1, [At(a, 1)])],
            new HashSet<uint> { 1 });

        var only = Assert.Single(plan);
        Assert.Equal(3u, only.ItemId);
    }

    [Fact]
    public void SeenSaysHowOldTheSnapshotIs()
    {
        Assert.Equal("seen today", RetainerCollection.Seen(Now.AddHours(-5), Now));
        Assert.Equal("seen yesterday", RetainerCollection.Seen(Now.AddHours(-30), Now));
        Assert.Equal("seen 3 days ago", RetainerCollection.Seen(Now.AddDays(-3.2), Now));
    }
}
