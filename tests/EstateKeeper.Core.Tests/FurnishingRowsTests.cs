using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What a project is missing: what a row says, how the list is filtered and sorted, and what it comes to.</summary>
public sealed class FurnishingRowsTests
{
    private const string Dyes = "Dyes";
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);

    private static readonly FurnishingRow Cabinet = Bought("Hingan Wall Cabinet", 16, 3_394, floors: [(HouseFloor.Ground, 10), (HouseFloor.Basement, 6)]);
    private static readonly FurnishingRow Door = Bought("Riviera Partition Door", 14, 9_500, craft: 12_300, kind: "Partitions", floors: [(HouseFloor.Basement, 14)]);
    private static readonly FurnishingRow Shelf = Crafted("Hingan Bookshelf", 6, 8_450, buy: 24_600);
    private static readonly FurnishingRow Clock = Crafted("Old Mill Clock", 1, null, buy: 900);
    private static readonly FurnishingRow Dye = Bought("Soot Black Dye", 40, 200, kind: Dyes);
    private static readonly FurnishingRow Statue = Row("Fat Cat Statue", 2, [], new Unresolved(2, UnresolvedReason.NoSource), sold: false);
    private static readonly FurnishingRow[] Rows = [Cabinet, Clock, Door, Dye, Shelf, Statue];

    [Fact]
    public void A_search_finds_every_word_in_any_order()
    {
        Assert.Equal([Cabinet], Rows.Shown(new("cab hingan")));
        Assert.Equal(Rows, Rows.Shown(new("  ")));
        Assert.False(new FurnishingFilter("  ").Any);
        Assert.True(new FurnishingFilter("cab").Any);
    }

    [Fact]
    public void The_tabs_show_what_is_bought_what_is_crafted_and_the_rest()
    {
        Assert.Equal([Cabinet, Door, Dye], Rows.Shown(new(Way: GetBy.Buy)));
        Assert.Equal([Clock, Shelf], Rows.Shown(new(Way: GetBy.Craft)));
        Assert.Equal([Statue], Rows.Shown(new(Way: GetBy.Exchange)));
        Assert.Equal((79, 70, 7, 2), (Rows.Pieces(), Rows.Pieces(GetBy.Buy), Rows.Pieces(GetBy.Craft), Rows.Pieces(GetBy.NotSold)));
    }

    [Fact]
    public void Kinds_and_floors_come_from_the_rows()
    {
        Assert.Equal(["Furnishings", "Partitions", Dyes], FurnishingRows.Kinds(Rows, last: Dyes));
        Assert.Equal([Door], Rows.Shown(new(Kind: "Partitions")));
        Assert.Equal([HouseFloor.Ground, HouseFloor.Basement], FurnishingRows.Floors(Rows));
        Assert.Equal([Cabinet, Door], Rows.Shown(new(Floor: HouseFloor.Basement)));
        Assert.Equal([Cabinet], Rows.Shown(new(Floor: HouseFloor.Ground)));
        Assert.Empty(FurnishingRows.Floors([Shelf]));
    }

    [Fact]
    public void The_totals_are_what_the_rows_say()
    {
        Assert.Equal((3_394, 54_304), (Cabinet.Each, Cabinet.Total));
        Assert.Equal((8_450, 50_700), (Shelf.Each, Shelf.Total));
        Assert.Equal(54_304 + 133_000 + 8_000, Rows.Gil(GetBy.Buy));
        Assert.Equal(50_700, Rows.Gil(GetBy.Craft));
        Assert.Equal(Rows.Sum(r => r.Total ?? 0), Rows.Gil());

        // Nothing says what these cost.
        Assert.Null(Clock.Total);
        Assert.Null(Statue.Total);
    }

    [Fact]
    public void One_piece_has_no_price_when_the_total_has_none()
    {
        // The game's or the list's own price is known, but the plan doesn't count it.
        var unpriced = Row("Wall Lantern", 3, [], new Unresolved(3, UnresolvedReason.Unpriced)) with { ToBuy = 450 };
        Assert.Equal((GetBy.Buy, null, null, "no price yet"), (unpriced.Way, unpriced.Each, unpriced.Total, unpriced.NoTotal.Words));

        // Here the total says why, and the price of one is still worth knowing.
        var stacks = Row("Wall Lantern", 3, [], new Unresolved(3, UnresolvedReason.OnlyLargerStacks)) with { ToBuy = 450 };
        Assert.Equal((450, null, "in larger stacks"), (stacks.Each, stacks.Total, stacks.NoTotal.Words));
    }

    [Fact]
    public void Rows_sort_both_ways_with_the_unknown_last()
    {
        Assert.Equal([Door, Cabinet, Shelf, Dye, Statue, Clock], FurnishingRows.Sorted(Rows, FurnishingSort.Total, down: true));
        Assert.Equal([Dye, Shelf, Cabinet, Door, Statue, Clock], FurnishingRows.Sorted(Rows, FurnishingSort.Total, down: false));
        Assert.Equal([Dye, Cabinet, Door, Shelf, Statue, Clock], FurnishingRows.Sorted(Rows, FurnishingSort.Amount, down: true));
        Assert.Equal([Door, Shelf, Cabinet, Dye, Statue, Clock], FurnishingRows.Sorted(Rows, FurnishingSort.Each, down: true));
        Assert.Equal([Door, Cabinet, Dye, Shelf, Clock, Statue], FurnishingRows.Sorted(Rows, FurnishingSort.Way, down: false));
        Assert.Equal([Dye, Door, Clock, Cabinet, Shelf, Statue], FurnishingRows.Sorted(Rows, FurnishingSort.Name, down: true));
    }

    [Fact]
    public void A_choice_needs_a_recipe_and_a_seller()
    {
        Assert.Equal((true, true, false, false), (Door.CanChoose, Shelf.CanChoose, Cabinet.CanChoose, Statue.CanChoose));
        Assert.Equal([GetBy.Buy, GetBy.Craft, GetBy.NotSold], [Door.Way, Shelf.Way, Statue.Way]);
    }

    [Fact]
    public void A_row_says_what_the_other_way_would_cost()
    {
        Assert.Equal(["dearer to craft"], Notes(Door));
        Assert.Equal(["7,000¤ to craft"], Notes(Bought("Glade Table", 5, 9_000, craft: 7_000)));
        Assert.Equal(["24,600¤ to buy"], Notes(Shelf));
        Assert.Equal(["dearer to craft"], Notes(Crafted("Glade Stool", 3, 900, buy: 600)));
        Assert.Empty(Notes(Clock));
        Assert.Empty(Notes(Cabinet));
    }

    [Fact]
    public void A_cheaper_price_comes_first_and_says_today_only_today()
    {
        var item = new PriceDropState { Price = 4_500, Reference = 10_000, SeenAt = Now.AddHours(-2) };
        var row = Bought("Riviera Partition Door", 14, 4_725, craft: 12_300) with { Cheaper = true };
        row.Item.PriceDrop = item;
        Assert.Equal(["55% cheaper today", "dearer to craft"], Notes(row));
        Assert.True(row.Notes(Now, TimeZoneInfo.Utc).First() is { Good: true, Brief: "55% cheaper" });

        item.SeenAt = Now.AddHours(-20);
        Assert.Equal("55% cheaper", Notes(row)[0]);
    }

    [Fact]
    public void A_row_says_who_sells_it_and_how_many_are_for_sale()
    {
        Assert.Equal(["only 3 for sale"], Notes(Row("Oak Counter", 5, [Fulfilment.Of(SourceKind.Market, 3, 300, "Siren")], new Unresolved(2, UnresolvedReason.NotEnoughListings))));
        Assert.Equal(["600 Bicolor Gemstones"], Notes(Row("Glade Lamp", 1, [Fulfilment.Of(SourceKind.SpecialCurrency, 1, null, "600 Bicolor Gemstones")], sold: false)));
        Assert.Equal(["sold by a merchant"], Notes(Row("Oak Chest", 2, [Fulfilment.Of(SourceKind.Merchant, 2, 4_800, "Material supplier")])));
        Assert.Equal(["left out of shopping"], Notes(Row("Oak Chest", 2, [], new Unresolved(2, UnresolvedReason.Unpriced)) with { LeftOut = true }));
        Assert.Empty(Notes(Statue));
    }

    [Fact]
    public void A_row_without_a_total_says_why()
    {
        var unpriced = Row("Oak Counter", 2, [], new Unresolved(2, UnresolvedReason.Unpriced));
        var stacks = Row("Oak Counter", 2, [], new Unresolved(2, UnresolvedReason.OnlyLargerStacks));
        var some = Row("Oak Counter", 5, [Fulfilment.Of(SourceKind.Market, 3, 300, "Siren")], new Unresolved(2, UnresolvedReason.NotEnoughListings));
        Assert.Equal(["no price yet", "in larger stacks", "no price yet", "no gil price"], new[] { unpriced, stacks, Clock, Statue }.Select(r => r.NoTotal.Words));
        Assert.All([unpriced, stacks, Clock, Statue], r => Assert.Null(r.Total));

        // A statue nobody sells never gets a price, so the total doesn't wait for one.
        Assert.Equal(2 + 2 + 1 + 2, new[] { unpriced, stacks, Clock, Statue, some, Cabinet }.Unpriced());
    }

    [Fact]
    public void Cheaper_ones_can_be_shown_alone()
    {
        Assert.Equal([Door], new[] { Cabinet, Door }.Select(r => r with { Cheaper = r == Door }).Where(r => r.Fits(new(Cheaper: true))).Select(r => r with { Cheaper = false }));
        Assert.True(new FurnishingFilter(Cheaper: true).Any);
    }

    [Fact]
    public void What_was_seen_leaves_out_what_the_player_typed()
    {
        var bags = new FurnishingStock { Place = StockPlace.Bags, CharacterId = 1, Items = { [7] = 3 } };
        var retainer = new FurnishingStock { Place = StockPlace.Retainer, CharacterId = 1, Items = { [7] = 4 } };
        var kept = new DecorReservation { ProjectId = Guid.NewGuid(), ItemId = 7, Count = 2 };
        var options = new AvailabilityOptions();
        var have = Availability.For(7, 10, [bags, retainer], 1, null, null, [kept], options);

        Assert.Equal(5, have.Seen);
        Assert.Equal((8, 5, 3), (have.AtLeast(8).Counted, have.AtLeast(8).Seen, have.AtLeast(8).Typed));
        Assert.Equal(3, Availability.For(7, 3, [bags, retainer], 1, null, null, [], options).Seen);
    }

    private static List<string> Notes(FurnishingRow row) => [.. row.Notes(Now, TimeZoneInfo.Utc).Select(n => n.Words)];

    private static FurnishingRow Bought(string name, int missing, long each, long? craft = null, string kind = "Furnishings", (HouseFloor Floor, int Count)[]? floors = null)
    {
        var row = Row(name, missing, [Fulfilment.Of(SourceKind.Market, missing, each * missing, "Siren")]) with { Kind = kind, ToBuy = each, ToCraft = craft, HasRecipe = craft is not null };
        row.Item.Floors = floors?.Select(f => new FloorPieces { Floor = f.Floor, Count = f.Count }).ToList();
        return row;
    }

    private static FurnishingRow Crafted(string name, int missing, long? each, long buy) =>
        Row(name, missing, [Fulfilment.Of(SourceKind.Craft, missing, each * missing, "Carpenter 50")]) with { ToBuy = buy, ToCraft = each, HasRecipe = true };

    private static FurnishingRow Row(string name, int missing, Fulfilment[] lines, Unresolved? unresolved = null, bool sold = true) => new(
        new WishlistItem { ItemId = 1, Name = name, Quantity = missing },
        new AcquisitionLine(1, name, new ItemAvailability(1, missing, new Dictionary<OwnershipState, int>(), 0, 0, []), lines, unresolved),
        "Furnishings",
        0,
        null,
        null,
        sold,
        HasRecipe: false,
        Cheaper: false,
        LeftOut: false);
}
