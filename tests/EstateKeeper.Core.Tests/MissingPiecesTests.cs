using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Every missing piece is bought, crafted or got another way, and Homes and Shopping count them alike.</summary>
public sealed class MissingPiecesTests
{
    [Fact]
    public void Every_missing_piece_is_in_one_part()
    {
        AcquisitionLine[] lines =
        [
            Line(9, null, Fulfilment.Of(SourceKind.Market, 9, 900, "Siren")),
            Line(4, null, Fulfilment.Of(SourceKind.Craft, 4)),
            Line(5, null, Fulfilment.Of(SourceKind.Market, 3, 300, "Siren"), Fulfilment.Of(SourceKind.SpecialCurrency, 2, null, "Poetics")),
            Line(2, null, Fulfilment.Of(SourceKind.Manual, 2)),
            Line(1, new Unresolved(1, UnresolvedReason.NoSource)),
            Line(6, new Unresolved(6, UnresolvedReason.SourceOff)),
            Line(7, new Unresolved(7, UnresolvedReason.Unpriced)),
            Line(8, new Unresolved(8, UnresolvedReason.OnlyLargerStacks)),
            Line(3, new Unresolved(2, UnresolvedReason.NotEnoughListings), Fulfilment.Of(SourceKind.Market, 1, 100, "Siren")),
            Line(10, new Unresolved(10, UnresolvedReason.Excluded)),
        ];

        Assert.All(lines, l => Assert.Equal(l.Availability.Missing, l.Split().All));
        Assert.Equal(
            [(9, 0, 0), (0, 4, 0), (3, 0, 2), (0, 0, 2), (0, 0, 1), (0, 0, 6), (7, 0, 0), (8, 0, 0), (3, 0, 0), (10, 0, 0)],
            lines.Select(l => l.Split()).Select(s => (s.Buy, s.Craft, s.Other)));

        // Homes counts the same.
        var project = ProjectBreakdown.Of(lines.Select(l => (l, false)));
        Assert.Equal((55, 40, 4), (project.Missing, project.ToBuy, project.ToCraft));
        Assert.Equal("40 to buy, 4 to craft, 11 other", ProjectSteps.Note(ProjectStep.Acquire, project, [], home: true));
    }

    [Fact]
    public void Trips_for_the_players_own_lists_also_pay_in_scrips()
    {
        var line = Line(5, null, Fulfilment.Of(SourceKind.SpecialCurrency, 5, null, "Poetics"));
        Assert.Equal(new MissingPieces(0, 0, 5), line.Split());
        Assert.Equal(new MissingPieces(5, 0, 0), line.Split(exchanges: true));
    }

    [Fact]
    public void A_source_the_player_turned_off_is_not_for_gil()
    {
        Assert.Equal(GetBy.ByHand, Line(6, new Unresolved(6, UnresolvedReason.SourceOff)).Way);
        Assert.Equal(GetBy.NotSold, Line(1, new Unresolved(1, UnresolvedReason.NoSource)).Way);
        Assert.Equal(GetBy.Buy, Line(1, new Unresolved(1, UnresolvedReason.Unpriced)).Way);
    }

    [Fact]
    public void The_parts_add_up_and_are_read_by_way()
    {
        var both = new MissingPieces(3, 1, 0) + new MissingPieces(2, 0, 4);
        Assert.Equal((5, 1, 4, 10), (both.Buy, both.Craft, both.Other, both.All));
        Assert.Equal((10, 5, 1, 4, 4), (both.By(null), both.By(GetBy.Buy), both.By(GetBy.Craft), both.By(GetBy.Exchange), both.By(GetBy.NotSold)));
    }

    private static AcquisitionLine Line(int missing, Unresolved? gap, params Fulfilment[] lines) =>
        new(1, "Glade Table", new ItemAvailability(1, missing + 2, new Dictionary<OwnershipState, int>(), 2, 0, []), lines, gap);
}
