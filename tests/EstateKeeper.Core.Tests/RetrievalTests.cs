using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class RetrievalTests
{
    private const uint Armoire = 1;
    private const uint Cabinet = 2;
    private static readonly Guid Cm05 = Guid.NewGuid();
    private static readonly Guid Cottage = Guid.NewGuid();
    private static readonly FurnishingStock Veilborne = Stock("retainer:1", StockPlace.Retainer, "Veilborne");
    private static readonly FurnishingStock Nightweaver = Stock("retainer:2", StockPlace.Retainer, "Nightweaver");
    private static readonly FurnishingStock Storeroom = Stock("estate:x:storeroom", StockPlace.Storeroom, "CM05");

    [Fact]
    public void Pieces_are_grouped_by_place_with_the_biggest_place_first()
    {
        var places = Retrieval.ByPlace(
        [
            Line(Cm05, Armoire, 2, 2, (Veilborne, 2, OwnershipState.NeedsRetrieval)),
            Line(Cm05, Cabinet, 4, 7, (Veilborne, 4, OwnershipState.NeedsRetrieval), (Storeroom, 1, OwnershipState.NeedsRetrieval)),
            Line(Cm05, 3, 1, 0, (Storeroom, 1, OwnershipState.NeedsRetrieval)),
        ]);

        Assert.Equal(["Veilborne", "CM05"], places.Select(p => p.Stock.Label));
        Assert.Equal((2, 6), (places[0].Items, places[0].Total));
        Assert.Equal([(Cabinet, 4, 7), (Armoire, 2, 2)], places[0].Pieces.Select(p => (p.ItemId, p.Pieces, p.StillNeeded)));
        Assert.Equal(1, places[1].Total);
    }

    [Fact]
    public void A_place_is_never_emptied_twice_across_projects()
    {
        // Both projects count 3 to retrieve, but Veilborne only holds 4: the second project gets the rest from Nightweaver.
        var places = Retrieval.ByPlace(
        [
            Line(Cm05, Armoire, 3, 0, (Veilborne, 4, OwnershipState.NeedsRetrieval), (Nightweaver, 2, OwnershipState.NeedsRetrieval)),
            Line(Cottage, Armoire, 3, 0, (Veilborne, 4, OwnershipState.NeedsRetrieval), (Nightweaver, 2, OwnershipState.NeedsRetrieval)),
        ]);

        var veilborne = places.Single(p => p.Stock == Veilborne);
        Assert.Equal([(Cm05, 3), (Cottage, 1)], veilborne.Pieces.Select(p => (p.ProjectId!.Value, p.Pieces)));
        Assert.Equal([(Cottage, 2)], places.Single(p => p.Stock == Nightweaver).Pieces.Select(p => (p.ProjectId!.Value, p.Pieces)));
        Assert.Equal(6, places.Sum(p => p.Total));
        Assert.All(places.SelectMany(p => p.Pieces), p => Assert.Empty(p.Also));
    }

    [Fact]
    public void Projects_that_count_on_the_same_pieces_are_named()
    {
        // Veilborne holds 4: the first project counts all of them and the second one 3 of the same.
        var places = Retrieval.ByPlace(
        [
            Line(Cm05, Armoire, 4, 0, (Veilborne, 4, OwnershipState.NeedsRetrieval)),
            Line(Cottage, Armoire, 3, 0, (Veilborne, 4, OwnershipState.NeedsRetrieval)),
            Line(Cottage, Cabinet, 1, 0, (Veilborne, 4, OwnershipState.NeedsRetrieval)),
        ]);

        var pieces = Assert.Single(places).Pieces;
        Assert.Equal([(Armoire, 4), (Cabinet, 1)], pieces.Select(p => (p.ItemId, p.Pieces)));
        Assert.Equal([Cottage], pieces[0].Also);
        Assert.Empty(pieces[1].Also);
    }

    [Fact]
    public void Only_pieces_to_retrieve_are_listed()
    {
        // Placed and bag pieces need no trip; a project with nothing to retrieve adds nothing.
        var places = Retrieval.ByPlace(
        [
            Line(Cm05, Armoire, 0, 3, (Veilborne, 5, OwnershipState.NeedsRetrieval)),
            Line(Cm05, Cabinet, 1, 0, (Stock("bags", StockPlace.Bags, "You"), 9, OwnershipState.AvailableNow), (Veilborne, 1, OwnershipState.NeedsRetrieval)),
        ]);

        var only = Assert.Single(places);
        Assert.Equal([(Cabinet, 1)], only.Pieces.Select(p => (p.ItemId, p.Pieces)));
    }

    [Fact]
    public void By_item_lists_each_items_places()
    {
        var places = Retrieval.ByPlace(
        [
            Line(Cm05, Cabinet, 5, 0, (Veilborne, 3, OwnershipState.NeedsRetrieval), (Storeroom, 2, OwnershipState.NeedsRetrieval)),
            Line(Cottage, Cabinet, 1, 0, (Nightweaver, 1, OwnershipState.NeedsRetrieval)),
            Line(Cm05, Armoire, 1, 0, (Veilborne, 1, OwnershipState.NeedsRetrieval)),
        ]);

        var items = Retrieval.ByItem(places);
        Assert.Equal([(Cabinet, 6), (Armoire, 1)], items.Select(i => (i.ItemId, i.Total)));
        Assert.Equal([("Veilborne", 3), ("CM05", 2), ("Nightweaver", 1)], items[0].Places.Select(p => (p.Stock.Label, p.Pieces)));
    }

    [Fact]
    public void Other_characters_retainers_are_counted_once_for_the_footnote()
    {
        var alt = Stock("retainer:9", StockPlace.Retainer, "Alt");
        var lines = new[]
        {
            Line(Cm05, Armoire, 0, 2, (alt, 2, OwnershipState.OtherCharacter)),
            Line(Cottage, Armoire, 0, 1, (alt, 2, OwnershipState.OtherCharacter)),
        };

        Assert.Equal(2, Retrieval.OtherCharacters(lines));
    }

    private static FurnishingStock Stock(string key, StockPlace place, string label) => new() { Key = key, Place = place, Label = label };

    private static RetrievalLine Line(Guid project, uint item, int toRetrieve, int stillNeeded, params (FurnishingStock Stock, int Count, OwnershipState State)[] places) =>
        new(project, item, $"Item {item}", toRetrieve, stillNeeded, [.. places.Select(p => new OwnedPlace(new StockLocation(p.Stock, p.Count), p.State))]);
}
