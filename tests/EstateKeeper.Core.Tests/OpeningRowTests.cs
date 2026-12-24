using EstateKeeper.Core.Look;

namespace EstateKeeper.Core.Tests;

/// <summary>How a list scrolls when one of its rows opens its card.</summary>
public class OpeningRowTests
{
    // Rows are 42 tall, a card is 170, and 400 of the list is seen.
    private const float Card = 170, Seen = 400;

    [Fact]
    public void ACardThatFitsLeavesTheListWhereItIs() =>
        Assert.Equal(300, OpeningRow.ScrollFor(300, row: 84, end: 84 + 42 + Card, Seen, closing: 0));

    [Fact]
    public void NearTheFootTheListScrollsJustFarEnough() =>
        Assert.Equal(300 + 148, OpeningRow.ScrollFor(300, row: 336, end: 336 + 42 + Card, Seen, closing: 0));

    [Fact]
    public void TheRowNeverLeavesTheTopForATallCard() =>
        Assert.Equal(300 + 60, OpeningRow.ScrollFor(300, row: 60, end: 60 + 42 + 900, Seen, closing: 0));

    [Fact]
    public void ARowHalfOutOfSightComesDown() =>
        Assert.Equal(280, OpeningRow.ScrollFor(300, row: -20, end: -20 + 42 + Card, Seen, closing: 0));

    // The row is 254 down the list with the card above it, and 84 without.
    [Fact]
    public void TheRowStaysUnderThePointerWhenACardAboveItCloses()
    {
        var scroll = OpeningRow.ScrollFor(200, row: 254, end: 254 + 42 + Card - 80, Seen, closing: Card);
        Assert.Equal(200 - Card, scroll);
    }

    [Fact]
    public void ItsCardFitsAsWellThen()
    {
        // 354 + 42 + 170 is 166 too low, so the row stands at 188 afterwards: 200 + 354 - 170 down the list, scrolled by 196.
        var scroll = OpeningRow.ScrollFor(200, row: 354, end: 354 + 42 + Card, Seen, closing: Card);
        Assert.Equal(196, scroll);
        Assert.Equal(Seen, 200 + 354 - Card - scroll + 42 + Card);
    }

    [Fact]
    public void AListThatIsAtItsTopStaysThere() =>
        Assert.Equal(0, OpeningRow.ScrollFor(0, row: 212, end: 212 + 42 + Card - 40, Seen, closing: Card));
}
