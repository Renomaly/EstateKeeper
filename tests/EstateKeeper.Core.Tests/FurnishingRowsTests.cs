using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>A project's furnishing list: what a row says, and how rows are filtered, sorted and grouped.</summary>
public sealed class FurnishingRowsTests
{
    private const string Dyes = "Dyes";

    private static readonly FurnishingRow[] Rows =
    [
        Row("Glade Table", "Tables", needed: 3, seen: 1, retrieve: 1, cost: 20_697),
        Row("Hingan Wall Cabinet", "Wall-mounted", needed: 16, cost: 54_288),
        Row("Old Mill Clock", "Tabletop", needed: 1),
        Row("Riviera Arched Window", "Wall-mounted", needed: 4, seen: 4, retrieve: 4),
        Row("Soot Black Dye", Dyes, needed: 40, cost: 8_000),
    ];

    [Fact]
    public void A_filter_shows_the_rows_it_names()
    {
        Assert.Equal(["Glade Table", "Hingan Wall Cabinet", "Old Mill Clock", "Soot Black Dye"], Names(Rows.Shown(FurnishingFilter.Missing, string.Empty)));
        Assert.Equal(["Glade Table"], Names(Rows.Shown(FurnishingFilter.PartlyOwned, string.Empty)));
        Assert.Equal(["Riviera Arched Window"], Names(Rows.Shown(FurnishingFilter.Complete, string.Empty)));
        Assert.Equal(["Glade Table", "Riviera Arched Window"], Names(Rows.Shown(FurnishingFilter.ToRetrieve, string.Empty)));
        Assert.Equal(Names(Rows), Names(Rows.Shown(FurnishingFilter.All, "  ")));
    }

    [Fact]
    public void A_search_finds_every_word_in_any_order()
    {
        Assert.Equal(["Hingan Wall Cabinet"], Names(Rows.Shown(FurnishingFilter.All, "cab hingan")));
        Assert.Empty(Rows.Shown(FurnishingFilter.Complete, "hingan"));
    }

    [Fact]
    public void Rows_sort_both_ways_with_the_unknown_last()
    {
        Assert.Equal(["Hingan Wall Cabinet", "Glade Table", "Soot Black Dye", "Old Mill Clock", "Riviera Arched Window"], Names(FurnishingRows.Sorted(Rows, FurnishingSort.Cost, down: true)));
        Assert.Equal(["Soot Black Dye", "Glade Table", "Hingan Wall Cabinet", "Old Mill Clock", "Riviera Arched Window"], Names(FurnishingRows.Sorted(Rows, FurnishingSort.Cost, down: false)));
        Assert.Equal(["Soot Black Dye", "Hingan Wall Cabinet", "Glade Table", "Old Mill Clock", "Riviera Arched Window"], Names(FurnishingRows.Sorted(Rows, FurnishingSort.Missing, down: true)));
        Assert.Equal(["Riviera Arched Window", "Glade Table", "Hingan Wall Cabinet", "Old Mill Clock", "Soot Black Dye"], Names(FurnishingRows.Sorted(Rows, FurnishingSort.Owned, down: true)));
        Assert.Equal(Names(Rows).Reverse(), Names(FurnishingRows.Sorted(Rows, FurnishingSort.Name, down: true)));
    }

    [Fact]
    public void Kinds_with_the_most_to_get_come_first_and_dyes_last()
    {
        var sections = FurnishingRows.Grouped(FurnishingRows.Sorted(Rows, FurnishingSort.Missing, down: true), FurnishingGrouping.Kind, Dyes);

        Assert.Equal([("Wall-mounted", 16), ("Tables", 2), ("Tabletop", 1), (Dyes, 40)], sections.Select(s => (s.Name, s.Missing)));
        Assert.Equal(["Hingan Wall Cabinet", "Riviera Arched Window"], Names(sections[0].Rows));
    }

    [Fact]
    public void Statuses_come_in_the_order_a_furnishing_goes_through_them()
    {
        Assert.Equal(["Missing", "Partly owned", "Complete"], FurnishingRows.Grouped(Rows, FurnishingGrouping.Status).Select(s => s.Name));
        Assert.Equal([(string.Empty, Rows.Length)], FurnishingRows.Grouped(Rows, FurnishingGrouping.None).Select(s => (s.Name, s.Rows.Count)));
    }

    [Fact]
    public void A_cost_is_only_what_gil_buys()
    {
        Assert.Equal(20_697, Rows[0].Cost);
        Assert.Null(Rows[2].Cost);
        Assert.Null(Rows[3].Cost);
        Assert.True(Rows[2].NotSold);
        Assert.False(Rows[1].NotSold);
    }

    [Fact]
    public void What_was_seen_leaves_out_what_the_player_typed()
    {
        var bags = new FurnishingStock { Place = StockPlace.Bags, CharacterId = 1, Items = { [7] = 3 } };
        var retainer = new FurnishingStock { Place = StockPlace.Retainer, CharacterId = 1, Items = { [7] = 4 } };
        var kept = new DecorReservation { ProjectId = Guid.NewGuid(), ItemId = 7, Count = 2 };
        var options = new AvailabilityOptions();
        var have = Availability.For(7, 10, [bags, retainer], 1, null, null, [kept], options);

        Assert.Equal(5, Availability.Seen(have, options));
        Assert.Equal((8, 5), (have.AtLeast(8).Counted, Availability.Seen(have.AtLeast(8), options)));
        Assert.Equal(3, Availability.Seen(Availability.For(7, 3, [bags, retainer], 1, null, null, [], options), options));
    }

    private static IEnumerable<string> Names(IEnumerable<FurnishingRow> rows) => rows.Select(r => r.Item.Name);

    private static FurnishingRow Row(string name, string kind, int needed, int seen = 0, int retrieve = 0, long? cost = null)
    {
        var have = new ItemAvailability(1, needed, new Dictionary<OwnershipState, int>(), seen, 0, []) { ToRetrieve = retrieve };
        var missing = have.Missing;
        return new FurnishingRow(
            new WishlistItem { ItemId = 1, Name = name, Quantity = needed },
            new AcquisitionLine(1, name, have, cost is null ? [] : [Fulfilment.Of(SourceKind.Market, missing, cost, "Siren")], cost is null && missing > 0 ? new Unresolved(missing, UnresolvedReason.NoSource) : null),
            kind,
            0,
            null,
            false);
    }
}
