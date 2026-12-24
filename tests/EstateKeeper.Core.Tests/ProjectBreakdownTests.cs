using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ProjectBreakdownTests
{
    private static ItemAvailability Have(uint id, int required, int counted, int retrieve = 0, int inFlight = 0) =>
        new(id, required, new Dictionary<OwnershipState, int>(), counted, inFlight, []) { ToRetrieve = retrieve };

    private static AcquisitionLine Line(ItemAvailability a, Unresolved? gap = null, params Fulfilment[] lines) => new(a.ItemId, $"Item {a.ItemId}", a, lines, gap);

    [Fact]
    public void EveryMissingPieceLandsInExactlyOnePart()
    {
        var lines = new (AcquisitionLine, bool)[]
        {
            (Line(Have(1, 10, 4, retrieve: 2), null, Fulfilment.Of(SourceKind.Market, 4, 400, "Gilgamesh"), Fulfilment.Of(SourceKind.Merchant, 2, 100)), false),
            (Line(Have(2, 3, 0), null, Fulfilment.Of(SourceKind.Craft, 3)), false),
            (Line(Have(3, 5, 1), null, Fulfilment.Of(SourceKind.SpecialCurrency, 4)), false),
            (Line(Have(4, 2, 0), null, Fulfilment.Of(SourceKind.Manual, 2)), false),
            (Line(Have(5, 6, 0), new Unresolved(6, UnresolvedReason.NotEnoughListings)), false),
            (Line(Have(6, 7, 0), new Unresolved(7, UnresolvedReason.Excluded)), false),
            (Line(Have(7, 8, 0), null, Fulfilment.Of(SourceKind.Market, 8, 800, "Faerie")), true),
            (Line(Have(8, 2, 2)), false),
        };

        var b = ProjectBreakdown.Of(lines);

        Assert.Equal(43, b.Required);
        Assert.Equal(7, b.Owned);
        Assert.Equal(36, b.Missing);
        Assert.Equal(b.Missing, b.Market.Pieces + b.Merchant.Pieces + b.Craft.Pieces + b.SpecialCurrency.Pieces + b.Manual.Pieces + b.LeftOut.Pieces + b.Unresolved.Pieces);
        Assert.Equal(new BreakdownPart(4, 1), b.Market);
        Assert.Equal(new BreakdownPart(2, 1), b.Merchant);
        Assert.Equal(new BreakdownPart(15, 2), b.LeftOut);
        Assert.Equal(new BreakdownPart(6, 1), b.Unresolved);
        Assert.Equal(new BreakdownPart(2, 1), b.ToRetrieve);
        Assert.Equal(6, b.Buyable);
        Assert.Equal(1, b.BuyableItems);
        Assert.Equal(30, b.NotBought);
        Assert.Equal(500, b.Cost);

        // Homes counts what is bought for gil whether or not a trip can buy it yet, and what is crafted.
        Assert.Equal((6 + 6 + 7 + 8, 3), (b.ToBuy, b.ToCraft));
    }

    [Fact]
    public void LeftOutItemsAddNoCost()
    {
        var b = ProjectBreakdown.Of([(Line(Have(1, 2, 0), null, Fulfilment.Of(SourceKind.Market, 2, 900, "Gilgamesh")), true)]);
        Assert.Equal(0, b.Cost);
        Assert.Equal(0, b.Buyable);
    }

    [Fact]
    public void StatusesCountItemTypesNotPieces()
    {
        var b = ProjectBreakdown.Of(
        [
            (Line(Have(1, 50, 0)), false),
            (Line(Have(2, 4, 1)), false),
            (Line(Have(3, 3, 3)), false),
            (Line(Have(4, 2, 0, inFlight: 2)), false),
        ]);

        Assert.Equal(1, b.Statuses[ChecklistStatus.Missing]);
        Assert.Equal(1, b.Statuses[ChecklistStatus.PartiallyOwned]);
        Assert.Equal(2, b.Statuses[ChecklistStatus.Complete]);
        Assert.Equal(4, b.Items);
    }

    [Fact]
    public void UnpricedCountsSoldItemsWithNoGilPriceAndNotSoldTheRest()
    {
        var b = ProjectBreakdown.Of(
        [
            (Line(Have(1, 2, 0), new Unresolved(2, UnresolvedReason.Unpriced)), false),
            (Line(Have(2, 2, 0), new Unresolved(2, UnresolvedReason.NoSource)), false),
            (Line(Have(3, 2, 0), new Unresolved(2, UnresolvedReason.OnlyLargerStacks)), false),
        ]);

        // Items nothing sells are counted apart (Re:MakePlace follow-ups, 2026-12-21).
        Assert.Equal(1, b.Unpriced);
        Assert.Equal(1, b.NotSold);
        Assert.Equal(new BreakdownPart(6, 3), b.Unresolved);
    }
}
