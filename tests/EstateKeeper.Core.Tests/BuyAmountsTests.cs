using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What typing an amount in the To buy list does to the player's own lists and to projects.</summary>
public sealed class BuyAmountsTests
{
    private const int Most = ShoppingLists.MaxQuantity;

    [Fact]
    public void An_own_list_wants_what_was_typed_on_top_of_what_is_there()
    {
        // Ten wanted, three owned: seven to buy.
        var line = new WishlistItem { ItemId = 1, Quantity = 10 };
        Assert.True(BuyAmounts.Set(line, 25, all: 7, Most, ownList: true, Have(10, 3)));
        Assert.Equal((28, null), (line.Quantity, line.ThisTrip));

        Assert.True(BuyAmounts.Set(line, 1, all: 25, Most, ownList: true, Have(28, 3)));
        Assert.Equal((4, null), (line.Quantity, line.ThisTrip));
        Assert.False(BuyAmounts.Set(line, 1, all: 1, Most, ownList: true, Have(4, 3)));
    }

    [Fact]
    public void A_project_still_needs_them_all_when_a_trip_buys_fewer()
    {
        var line = new WishlistItem { ItemId = 1, Quantity = 14 };
        Assert.False(BuyAmounts.Set(line, 6, all: 14, Most, ownList: false, Have(14, 0)));
        Assert.Equal(14, line.Quantity);
        Assert.Equal(6, TripAmount.Of(line, Have(14, 0)));

        // All of them takes the choice back.
        Assert.False(BuyAmounts.Set(line, 14, all: 14, Most, ownList: false, Have(14, 0)));
        Assert.Null(line.ThisTrip);
    }

    [Fact]
    public void More_than_a_project_misses_is_more_for_the_project()
    {
        var line = new WishlistItem { ItemId = 1, Quantity = 14, ThisTrip = new TripAmount { Buy = 6 } };
        Assert.True(BuyAmounts.Set(line, 20, all: 12, Most, ownList: false, Have(14, 2)));
        Assert.Equal((22, null), (line.Quantity, line.ThisTrip));
    }

    [Fact]
    public void No_line_asks_for_more_than_the_most_or_less_than_one()
    {
        var line = new WishlistItem { ItemId = 1, Quantity = 99_990 };
        BuyAmounts.Set(line, 60, all: 10, Most, ownList: true, Have(99_990, 99_980));
        Assert.Equal(Most, line.Quantity);

        // One of these is all a character can have.
        var unique = new WishlistItem { ItemId = 1, Quantity = 1 };
        Assert.False(BuyAmounts.Set(unique, 5, all: 1, most: 1, ownList: false, Have(1, 0)));
        Assert.Equal(1, unique.Quantity);
    }

    [Fact]
    public void What_comes_in_counts_towards_the_trip()
    {
        var line = new WishlistItem { ItemId = 1, Quantity = 14 };
        TripAmount.Set(line, 6, all: 11, Have(14, 3));
        Assert.Equal(6, TripAmount.Of(line, Have(14, 3)));
        Assert.Equal(2, TripAmount.Of(line, Have(14, 7)));

        // The trip has bought them: the next one buys whatever is missing.
        Assert.Null(TripAmount.Of(line, Have(14, 9)));
        Assert.Null(TripAmount.Of(line, Have(14, 12)));
    }

    [Theory]
    [InlineData(20, 3)]
    [InlineData(10, 3)]
    [InlineData(14, 0)]
    public void Another_need_or_pieces_that_go_dont_change_the_trip(int required, int counted)
    {
        var line = new WishlistItem { ItemId = 1, Quantity = 14 };
        TripAmount.Set(line, 6, all: 11, Have(14, 3));
        Assert.Equal(6, TripAmount.Of(line, Have(required, counted)));
    }

    [Fact]
    public void A_piece_that_was_only_unsure_before_did_not_come_in()
    {
        var line = new WishlistItem { ItemId = 1, Quantity = 14 };
        var unsure = Have(14, 3) with { Unsure = 4 };
        TripAmount.Set(line, 5, all: unsure.Missing, unsure);
        Assert.Equal(5, TripAmount.Of(line, Have(14, 7)));
    }

    [Fact]
    public void A_trip_that_is_over_leaves_no_amount_behind()
    {
        var done = new WishlistItem { ItemId = 1, Quantity = 14, ThisTrip = new TripAmount { Buy = 6, Had = 0 } };
        var open = new WishlistItem { ItemId = 2, Quantity = 14, ThisTrip = new TripAmount { Buy = 9, Had = 0 } };
        var none = new WishlistItem { ItemId = 3, Quantity = 14 };
        Assert.True(TripAmount.Settle([done, open, none], _ => Have(14, 6)));
        Assert.Equal((null, 9, null), (done.ThisTrip, open.ThisTrip!.Buy, none.ThisTrip));
        Assert.False(TripAmount.Settle([done, open, none], _ => Have(14, 6)));
    }

    [Theory]
    [InlineData(1, 0, 999, 1)]
    [InlineData(1, 1, 999, 2)]
    [InlineData(1, 37, 999, 38)]
    [InlineData(40, 37, 999, 40)]
    [InlineData(1, 1, 1, 1)]
    [InlineData(1, 999, 999, 999)]
    [InlineData(1, 5000, 999, 999)]
    public void Picking_an_item_to_buy_buys_at_least_one(int asked, int held, int most, int expected)
    {
        var line = new WishlistItem { ItemId = 1, Quantity = asked };
        BuyAmounts.AtLeastOne(line, most, () => Math.Max(0, line.Quantity - held));
        Assert.Equal(expected, line.Quantity);
    }

    private static ItemAvailability Have(int required, int counted) => new(1, required, new Dictionary<OwnershipState, int>(), counted, 0, []);
}
