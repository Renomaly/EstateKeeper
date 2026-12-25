using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Shopping;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The To buy list: what a row costs, and how rows are sorted, filtered and added up.</summary>
public sealed class BuyRowsTests
{
    [Fact]
    public void A_price_names_the_cheapest_place_and_adds_up_the_rest()
    {
        var price = BuyPrice.Of(
        [
            Fulfilment.Of(SourceKind.Owned, 3),
            Fulfilment.Of(SourceKind.Market, 5, 60_000, "Siren"),
            Fulfilment.Of(SourceKind.Market, 9, 85_500, "Faerie"),
            Fulfilment.Of(SourceKind.Craft, 2),
        ]);

        Assert.Equal([new BuyPart(BuyPlace.Market, "Faerie", 9, 85_500), new BuyPart(BuyPlace.Market, "Siren", 5, 60_000)], price!.Parts);
        Assert.Equal((14, 145_500, 10_393), (price.Quantity, price.Total, price.Each));
    }

    [Fact]
    public void One_world_written_two_ways_is_one_place()
    {
        var price = BuyPrice.Of([Fulfilment.Of(SourceKind.Market, 1, 900, "Siren"), Fulfilment.Of(SourceKind.Market, 1, 1_100, "siren")]);

        Assert.Equal([new BuyPart(BuyPlace.Market, "Siren", 2, 2_000)], price!.Parts);
    }

    [Fact]
    public void Pieces_without_a_gil_price_have_none()
    {
        Assert.Null(BuyPrice.Of([Fulfilment.Of(SourceKind.Craft, 2), Fulfilment.Of(SourceKind.Owned, 1), Fulfilment.Of(SourceKind.Market, 1)]));
    }

    [Fact]
    public void Rows_sort_both_ways_with_the_unknown_after_the_rest_and_the_done_last()
    {
        BuyRow[] rows =
        [
            Row("Oak Counter", 2, total: 24_000),
            Row("Belladonna", 1, place: BuyPlace.NoPrice),
            Row("Hyper-Potion", 0, place: BuyPlace.Done),
            Row("Eastern Indoor Pond", 3, total: 1_307_250),
            Row("Dark Matter", 6, total: 900) with { Place = BuyPlace.Exchange, Currency = "Poetics" },
        ];

        Assert.Equal(["Eastern Indoor Pond", "Oak Counter", "Belladonna", "Dark Matter", "Hyper-Potion"], Names(BuyRows.Sorted(rows, BuySort.Total, down: true)));
        Assert.Equal(["Oak Counter", "Eastern Indoor Pond", "Belladonna", "Dark Matter", "Hyper-Potion"], Names(BuyRows.Sorted(rows, BuySort.Total, down: false)));
        Assert.Equal(["Belladonna", "Dark Matter", "Eastern Indoor Pond", "Oak Counter", "Hyper-Potion"], Names(BuyRows.Sorted(rows, BuySort.Name, down: false)));
        Assert.Equal(["Oak Counter", "Eastern Indoor Pond", "Dark Matter", "Belladonna", "Hyper-Potion"], Names(BuyRows.Sorted(rows, BuySort.Name, down: true)));
        Assert.Equal(["Dark Matter", "Eastern Indoor Pond", "Oak Counter", "Belladonna", "Hyper-Potion"], Names(BuyRows.Sorted(rows, BuySort.Amount, down: true)));
    }

    [Fact]
    public void Places_sort_by_name_with_reasons_after_them()
    {
        BuyRow[] rows =
        [
            Row("Pond", 1, total: 5) with { Where = "Siren" },
            Row("Rug", 1, place: BuyPlace.ByHand) with { Where = "Crafted" },
            Row("Door", 1, total: 9) with { Where = "Faerie" },
        ];

        Assert.Equal(["Door", "Pond", "Rug"], Names(BuyRows.Sorted(rows, BuySort.Place, down: false)));
        Assert.Equal(["Pond", "Door", "Rug"], Names(BuyRows.Sorted(rows, BuySort.Place, down: true)));
        Assert.False(BuyRows.StartsDown(BuySort.Place));
        Assert.True(BuyRows.StartsDown(BuySort.Each));
    }

    [Fact]
    public void Filters_count_pieces_and_done_rows()
    {
        BuyRow[] rows =
        [
            Row("Pond", 3, total: 5) with { Cheaper = "55% cheaper" },
            Row("Rug", 2, place: BuyPlace.Merchant, total: 6_000),
            Row("Lamp", 4, place: BuyPlace.NoPrice),
            Row("Bed", 1, place: BuyPlace.ByHand),
            Row("Potion", 10, place: BuyPlace.Done),
        ];

        Assert.Equal(10, BuyRows.Count(rows, BuyFilter.All));
        Assert.Equal(3, BuyRows.Count(rows, BuyFilter.Market));
        Assert.Equal(2, BuyRows.Count(rows, BuyFilter.Merchants));
        Assert.Equal(0, BuyRows.Count(rows, BuyFilter.Exchanges));
        Assert.Equal(5, BuyRows.Count(rows, BuyFilter.NotBought));
        Assert.Equal(3, BuyRows.Count(rows, BuyFilter.Cheaper));
        Assert.Equal(1, BuyRows.Count(rows, BuyFilter.Done));
    }

    [Fact]
    public void A_search_a_kind_and_a_world_narrow_the_rows_together()
    {
        BuyRow[] rows =
        [
            Row("Glade Table", 5) with { Kind = "Tables", Parts = [new(BuyPlace.Market, "Cactuar", 3, 9), new(BuyPlace.Market, "Siren", 2, 8)] },
            Row("Oak Table", 1) with { Kind = "Tables", Parts = [new(BuyPlace.Merchant, "Siren", 1, 9)] },
            Row("Wall Planter", 4) with { Kind = "Wall-mounted", Parts = [new(BuyPlace.Market, "Siren", 4, 9)] },
        ];

        Assert.Equal(["Glade Table", "Oak Table"], Names(rows.Shown(BuyFilter.All, "Tables", null, string.Empty)));
        Assert.Equal(["Glade Table", "Wall Planter"], Names(rows.Shown(BuyFilter.All, null, "Siren", " ")));
        Assert.Equal(["Glade Table"], Names(rows.Shown(BuyFilter.Market, "Tables", "Siren", "glade")));
        Assert.Empty(rows.Shown(BuyFilter.All, null, null, "sofa"));
    }

    [Fact]
    public void The_total_counts_only_what_the_trip_buys_for_gil()
    {
        BuyRow[] rows =
        [
            Row("Pond", 3, total: 1_000) with { Saved = 200 },
            Row("Door", 1, total: 500) with { Saved = 50, LeftOut = true },
            Row("Matter", 1, place: BuyPlace.Exchange, total: 150) with { Currency = "Poetics" },
            Row("Lamp", 4, place: BuyPlace.NoPrice),
            Row("Sofa", 1, total: 300) with { Saved = -40 },
        ];

        Assert.Equal(1_300, BuyRows.Total(rows));
        Assert.Equal(160, BuyRows.Saved(rows));
        Assert.False(Row("Bed", 1, place: BuyPlace.ByHand).Buyable);

        // What has no price yet can still be ticked, but not what nobody sells.
        Assert.True(rows[3].Buyable);
        Assert.False(NotSold("Banner", 1).Buyable);
    }

    [Fact]
    public void What_is_selected_and_what_remains_are_two_figures()
    {
        BuyRow[] rows =
        [
            Row("Door", 14, total: 14_000) with { Whole = 14_000 },
            Row("Rug", 16, total: 1_600) with { LeftOut = true, Whole = 1_600 },
            Row("Clock", 6, total: 600) with { Later = 8, Split = new(14, 0, 0), Whole = 1_500 },
            Row("Lamp", 4, place: BuyPlace.NoPrice),
            Row("Bed", 3, place: BuyPlace.ByHand) with { Split = new(0, 3, 0) },
            NotSold("Banner", 9),
            Row("Statue", 2, total: 200) with { Split = new(2, 0, 5), Whole = 200 },
            Row("Potion", 0, place: BuyPlace.Done),
        ];

        Assert.Equal(14 + 6 + 4 + 2, BuyRows.Selected(rows));
        Assert.Equal(new MissingPieces(14 + 16 + 14 + 4 + 2, 3, 5 + 9), BuyRows.Missing(rows));
        Assert.Equal(14_000 + 600 + 200, BuyRows.Total(rows));
        Assert.Equal(14_000 + 1_600 + 1_500 + 200, BuyRows.Whole(rows));

        // The numbers beside the filters are what the lists miss, whether this trip buys it or not.
        Assert.Equal(58 + 9, BuyRows.Count(rows, BuyFilter.All));
        Assert.Equal((14 + 16 + 14 + 7, 7 + 9), (BuyRows.Count(rows, BuyFilter.Market), BuyRows.Count(rows, BuyFilter.NotBought)));
    }

    private static IEnumerable<string> Names(IEnumerable<BuyRow> rows) => rows.Select(r => r.Name);

    private static BuyRow NotSold(string name, int amount) => Row(name, amount, place: BuyPlace.NoPrice) with { ToBuy = 0, Split = new(0, 0, amount) };

    private static BuyRow Row(string name, int amount, BuyPlace place = BuyPlace.Market, long? total = null) =>
        new()
        {
            ItemId = 1,
            Name = name,
            Lines = [],
            Amount = amount,
            ToBuy = place is BuyPlace.Done or BuyPlace.ByHand ? 0 : amount,
            Split = place switch { BuyPlace.Done => default, BuyPlace.ByHand => new(0, 0, amount), _ => new(amount, 0, 0) },
            Place = place,
            Total = total,
        };
}
