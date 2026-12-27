using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What is ready to place, in the order of a walk through the house, and what is placed.</summary>
public sealed class PlacingRowsTests
{
    private const string Dyes = "Dyes";
    private static readonly FurnishingRow Sofa = Row("Riviera Sofa", ready: 2, floors: [HouseFloor.Ground]);
    private static readonly FurnishingRow Rug = Row("Combed Wool Rug", ready: 3, floors: [HouseFloor.Basement, HouseFloor.Ground]);
    private static readonly FurnishingRow Lamp = Row("Wisteria Ceiling Lamp", ready: 4, floors: [HouseFloor.Upper]);
    private static readonly FurnishingRow Clock = Row("Longcase Clock", ready: 1, floors: [HouseFloor.Basement]);
    private static readonly FurnishingRow Bench = Row("Alpine Bench", ready: 1, outdoor: true);
    private static readonly FurnishingRow Extra = Row("Oak Counter", ready: 2);
    private static readonly FurnishingRow Dye = Row("Soot Black Dye", ready: 5, kind: Dyes);

    [Fact]
    public void Ready_pieces_follow_the_way_through_the_house()
    {
        var ready = PlacingRows.Ready([Dye, Bench, Extra, Clock, Lamp, Sofa, Rug], [Dyes]);
        Assert.Equal([Rug, Sofa, Lamp, Clock, Extra, Bench, Dye], ready.Select(r => r.Row));
        Assert.Equal(["ground floor and basement", "ground floor", "upper floor", "basement", string.Empty, "yard", string.Empty], ready.Select(r => r.Note));
        Assert.Equal([3, 2, 4, 1, 2, 1, 5], ready.Select(r => r.Pieces));
    }

    [Fact]
    public void One_place_for_all_of_them_is_not_worth_a_note()
    {
        // The dye goes nowhere, so it doesn't count.
        Assert.All(PlacingRows.Ready([Sofa, Row("Glade Stool", ready: 6, floors: [HouseFloor.Ground]), Dye], [Dyes]), r => Assert.Empty(r.Note));
        Assert.Equal(["ground floor", string.Empty], PlacingRows.Ready([Extra, Sofa], [Dyes]).Select(r => r.Note));
        Assert.Equal("ground floor, upper floor and basement", PlacingRows.PlaceOf(Row("Wall Planter", ready: 3, floors: [HouseFloor.Upper, HouseFloor.Basement, HouseFloor.Ground]).Item));
    }

    [Fact]
    public void Fewer_pieces_than_floors_go_to_one_or_the_other()
    {
        var last = Row("Combed Wool Rug", ready: 1, floors: [HouseFloor.Basement, HouseFloor.Ground]);
        Assert.Equal(["ground floor or basement", "ground floor"], PlacingRows.Ready([last, Sofa], []).Select(r => r.Note));
        Assert.Equal("ground floor, upper floor or basement", PlacingRows.PlaceOf(Row("Wall Planter", ready: 2, floors: [HouseFloor.Upper, HouseFloor.Basement, HouseFloor.Ground]).Item, 2));

        // Both go to the same floors, so neither needs a note, whatever their number.
        Assert.All(PlacingRows.Ready([last, Rug], []), r => Assert.Empty(r.Note));
    }

    [Fact]
    public void Only_what_is_at_the_step_shows_and_the_open_row()
    {
        var fetched = Row("Hingan Bookshelf", retrieve: 3);
        Assert.Equal([Sofa], PlacingRows.Ready([Sofa, fetched], []).Select(r => r.Row));
        Assert.Equal([(Sofa, 2), (fetched, 0)], PlacingRows.Ready([fetched, Sofa], [], fetched.Item.Id).Select(r => (r.Row, r.Pieces)));
        Assert.Empty(PlacingRows.Placed([Sofa, fetched]));
        Assert.Equal([(fetched, 0)], PlacingRows.Placed([Sofa, fetched], open: fetched.Item.Id).Select(r => (r.Row, r.Pieces)));
    }

    [Fact]
    public void Placed_pieces_are_found_by_name()
    {
        var all = Row("Oak Counter", placed: 2);
        var some = Row("Glade Stool", placed: 4, ready: 2);
        var dyed = Row("Soot Black Dye", dyed: 3, kind: Dyes);
        Assert.Equal([(some, 4, string.Empty), (all, 2, string.Empty), (dyed, 3, "on pieces you own")], PlacingRows.Placed([dyed, all, some]).Select(r => (r.Row, r.Pieces, r.Note)));
        Assert.Equal([some], PlacingRows.Placed([dyed, all, some], "stool glade").Select(r => r.Row));
    }

    [Fact]
    public void The_heading_says_where_they_are_and_what_happens()
    {
        const string Tick = "They tick themselves off as you place them.";
        Assert.Equal(("5 pieces are in your bags.", Tick), PlacingRows.ReadyWords([Sofa, Rug, Row("Hingan Bookshelf", retrieve: 3)], home: true));
        Assert.Equal(("1 piece is in your bags.", "It ticks itself off when you place it."), PlacingRows.ReadyWords([Clock], home: true));
        Assert.Equal(("1 piece is in your bags.", "It's ready for when you choose a home."), PlacingRows.ReadyWords([Clock], home: false));
        Assert.Equal(("5 pieces are in your bags.", "They're ready for when you choose a home."), PlacingRows.ReadyWords([Sofa, Rug], home: false));

        // Nobody has seen the ones the player typed in.
        Assert.Equal("4 pieces are ready to place.", PlacingRows.ReadyWords([Sofa, Row("Alpine Shelf", typed: 2)], home: true).Many);
    }

    [Fact]
    public void The_count_of_what_is_placed_says_how_old_it_is()
    {
        const string Then = "Counted each time you visit.";
        Assert.Equal(("94 of 266 pieces are placed, as of today.", Then), PlacingRows.PlacedWords(Pieces(placed: 94, ready: 172), home: true, "today"));
        Assert.Equal(("94 of 266 pieces are placed.", Then), PlacingRows.PlacedWords(Pieces(placed: 94, ready: 172), home: true, null));
        Assert.Equal(("1 of 1 piece is placed, as of yesterday.", Then), PlacingRows.PlacedWords(Pieces(placed: 1), home: true, "yesterday"));
        Assert.Equal(("Nothing is placed yet.", Then), PlacingRows.PlacedWords(Pieces(ready: 12), home: true, "today"));
        Assert.Equal(("Nothing is placed yet.", Then), PlacingRows.PlacedWords(Pieces(ready: 12), home: true, null));
        Assert.Equal("Counted when you visit. For the yard, open its furnishing list.", PlacingRows.PlacedWords(Pieces(placed: 1), home: true, null, yard: true).Then);
        Assert.Equal("Counted when you open the furnishing list there.", PlacingRows.PlacedWords(Pieces(placed: 1), home: true, null, indoors: false, yard: true).Then);
        Assert.Equal(("12 dyes are on pieces you own already, so you don't need them.", string.Empty), PlacingRows.PlacedWords(Pieces(dyed: 12), home: false, null));
        Assert.Equal("1 dye is on pieces you own already, so you don't need it.", PlacingRows.PlacedWords(Pieces(dyed: 1), home: false, null).Many);
    }

    private static ProjectBreakdown Pieces(int ready = 0, int placed = 0, int dyed = 0) => ProjectBreakdown.Of([(Row("Oak Counter", ready: ready, placed: placed, dyed: dyed).Line, false)]);

    private static FurnishingRow Row(string name, int ready = 0, int placed = 0, int retrieve = 0, int typed = 0, int dyed = 0, bool outdoor = false, HouseFloor[]? floors = null, string kind = "Furnishings")
    {
        var all = ready + placed + retrieve + typed + dyed;
        var have = new ItemAvailability(1, all, new Dictionary<OwnershipState, int>(), all, 0, []) { Placed = placed, ToRetrieve = retrieve, Typed = typed, AlreadyDyed = dyed };
        var item = new WishlistItem { ItemId = 1, Name = name, Quantity = all, Outdoor = outdoor, Floors = floors?.Select(f => new FloorPieces { Floor = f, Count = 1 }).ToList() };
        return new FurnishingRow(item, new AcquisitionLine(1, name, have, [], null), kind, 0, null, null, Sold: true, HasRecipe: false, Cheaper: false, LeftOut: false);
    }
}
