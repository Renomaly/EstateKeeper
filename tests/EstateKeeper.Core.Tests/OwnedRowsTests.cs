using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Tests;

public class OwnedRowsTests
{
    private const ulong Kai = 1, Rin = 2;
    private const uint Crate = 10, Partition = 20, Rug = 30, Stool = 40, Stone = 99;

    private static readonly DateTimeOffset Now = new(2026, 12, 24, 6, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Since = Now.AddDays(-14);
    private static readonly Estate House = new() { OwnerCharacterId = Kai, Members = [Rin] };
    private static readonly Estate Flat = new() { OwnerCharacterId = Rin };
    private static readonly Estate[] Homes = [House, Flat];
    private static readonly Guid Larkmoor = Guid.NewGuid(), Harbour = Guid.NewGuid();

    private readonly FurnishingStock bags = new() { Key = "bags:1", Place = StockPlace.Bags, Label = "Kai", CharacterId = Kai, SeenAt = Now, Items = new() { [Rug] = 3, [Stone] = 50 } };
    private readonly FurnishingStock others = new() { Key = "bags:2", Place = StockPlace.Bags, Label = "Rin", CharacterId = Rin, SeenAt = Now.AddDays(-3), Items = new() { [Stool] = 2 } };
    private readonly FurnishingStock tobin = new() { Key = "retainer:7", Place = StockPlace.Retainer, Label = "Tobin", CharacterId = Kai, SeenAt = Now.AddDays(-19), Items = new() { [Partition] = 3, [Crate] = 1 } };
    private readonly FurnishingStock mira = new() { Key = "retainer:8", Place = StockPlace.Retainer, Label = "Mira", CharacterId = Rin, SeenAt = Now.AddDays(-1), Items = new() { [Stool] = 4 } };
    private readonly FurnishingStock storeroom = new() { Key = "estate:a:storeroom", Place = StockPlace.Storeroom, Label = "Amberdome", EstateId = House.Id, SeenAt = Now.AddDays(-30), Items = new() { [Partition] = 4 } };
    private readonly FurnishingStock yard = new() { Key = "estate:a:exterior", Place = StockPlace.PlacedOutdoors, Label = "Amberdome", EstateId = House.Id, SeenAt = Now, Items = new() { [Crate] = 15 } };
    private readonly FurnishingStock flat = new() { Key = "estate:b:placed", Place = StockPlace.PlacedIndoors, Label = "Rin's apartment", EstateId = Flat.Id, SeenAt = Now, Items = new() { [Stool] = 1, [Rug] = 0 } };

    private static readonly Dictionary<uint, (string, uint, string)> Known = new()
    {
        [Crate] = ("Riverside Crate", 1, "General"),
        [Partition] = ("Highland Partition", 2, "Partitions"),
        [Rug] = ("Combed Wool Rug", 3, "Rugs"),
        [Stool] = ("Glade Stool", 4, "Beds and seats"),
    };

    private List<OwnedRow> Rows(IEnumerable<WishlistItem>? wishlist = null, IEnumerable<DecorReservation>? kept = null, params LedgerEntry[] doubted) =>
        OwnedRows.Of([bags, others, tobin, mira, storeroom, yard, flat], id => Known.TryGetValue(id, out var known) ? known : null, Kai, Since, wishlist ?? [], kept ?? [], doubted);

    private static OwnedRow Of(IEnumerable<OwnedRow> rows, uint item) => rows.Single(r => r.ItemId == item);

    private static List<OwnedRow> View(IEnumerable<OwnedRow> rows, OwnedView view, OwnedSort by = OwnedSort.Name, bool down = false) => OwnedRows.Shown(rows, view, by, down, Kai);

    [Fact]
    public void EveryFurnishingHasARowWithTheMostFirst()
    {
        var rows = Rows();
        Assert.Equal([Crate, Partition, Rug, Stool], rows.Select(r => r.ItemId).Order());
        Assert.Equal((16, "Yard 15, Tobin 1"), (Of(rows, Crate).Count, Of(rows, Crate).Where(Kai)));
        Assert.Equal((7, "Storeroom 4, Tobin 3"), (Of(rows, Partition).Count, Of(rows, Partition).Where(Kai)));
        Assert.Equal((3, "Bags 3"), (Of(rows, Rug).Count, Of(rows, Rug).Where(Kai)));
        Assert.Equal((7, "Mira 4, Rin's bags 2, placed 1"), (Of(rows, Stool).Count, Of(rows, Stool).Where(Kai)));
    }

    [Fact]
    public void AViewShowsOnlyThePiecesInItsPlaces()
    {
        var rows = Rows();
        Assert.Equal([33, 5, 8, 4, 16], OwnedRows.Places.Select(v => rows.Sum(r => r.In(v))));
        Assert.Equal([(Rug, 3), (Stool, 2)], View(rows, OwnedView.Bags).Select(r => (r.ItemId, r.Count)));
        Assert.Equal([(Stool, "Mira 4"), (Partition, "Tobin 3"), (Crate, "Tobin 1")], View(rows, OwnedView.Retainers, OwnedSort.Count, down: true).Select(r => (r.ItemId, r.Where(Kai))));
        Assert.Equal([(Partition, 4)], View(rows, OwnedView.Storerooms).Select(r => (r.ItemId, r.Count)));
        Assert.Equal([(Stool, 1), (Crate, 15)], View(rows, OwnedView.Placed).Select(r => (r.ItemId, r.Count)));
    }

    [Fact]
    public void OnlyRetainersNobodyHasOpenedLatelyNeedAReview()
    {
        // The storeroom was seen longer ago, but nobody takes anything from it unnoticed.
        var rows = Rows();
        Assert.Equal(4, rows.Sum(r => r.In(OwnedView.NotSeenLately)));
        Assert.Equal([(Partition, 3), (Crate, 1)], View(rows, OwnedView.NotSeenLately).Select(r => (r.ItemId, r.Count)));
        Assert.Equal(Now.AddDays(-19), Of(rows, Partition).Seen);
        Assert.Equal(Now.AddDays(-3), Of(rows, Stool).Seen);

        FurnishingInventory.Vouch(tobin, Partition);
        rows = Rows();
        Assert.Equal([Crate], View(rows, OwnedView.NotSeenLately).Select(r => r.ItemId));
        Assert.Equal(Now.AddDays(-30), Of(rows, Partition).Seen);
    }

    [Fact]
    public void APurchaseNobodyConfirmedIsAskedAboutButNotCounted()
    {
        var rows = Rows(null, null, Bought(Rug, 2), Bought(Rug, 1), Bought(Stone, 4));
        Assert.Equal((3, 3, "Bags 3, not sure 3"), (Of(rows, Rug).Count, Of(rows, Rug).InDoubt, Of(rows, Rug).Where(Kai)));
        Assert.DoesNotContain(rows, r => r.ItemId == Stone);
        var asked = Of(View(rows, OwnedView.NotSeenLately), Rug);
        Assert.Equal((0, 3, "Not sure 3"), (asked.Count, OwnedRows.Figure(asked, OwnedView.NotSeenLately), asked.Where(Kai)));
        Assert.Equal("Bags 3", Of(View(rows, OwnedView.Bags), Rug).Where(Kai));

        // One that was seen nowhere shows only where it's asked about.
        bags.Items.Remove(Rug);
        rows = Rows(null, null, Bought(Rug, 2));
        Assert.DoesNotContain(View(rows, OwnedView.Everywhere), r => r.ItemId == Rug);
        Assert.Null(Of(View(rows, OwnedView.NotSeenLately), Rug).Seen);
        Assert.Contains(OwnedRows.Found(rows, default, Homes), r => r.ItemId == Rug);

        static LedgerEntry Bought(uint item, int pieces) => new() { ItemId = item, Quantity = pieces };
    }

    [Fact]
    public void ReservedSaysForWhomAndNeverMoreThanThereAre()
    {
        var rows = Rows(null, [Kept(Harbour, Partition, 2), Kept(Larkmoor, Partition, 9), Kept(Guid.Empty, Stool, 3), Kept(Larkmoor, Rug, 0)]);
        Assert.Equal([(Larkmoor, 7)], Of(rows, Partition).Holders);
        Assert.Equal([(Guid.Empty, 3)], Of(rows, Stool).Holders);
        Assert.Equal(0, Of(rows, Rug).Reserved);
        Assert.Equal(10, rows.Sum(r => r.In(OwnedView.Reserved)));

        // Its rows are whole: which of the pieces are the reserved ones doesn't matter.
        Assert.Equal([(Partition, 7, 7), (Stool, 7, 3)], View(rows, OwnedView.Reserved, OwnedSort.Reserved, down: true).Select(r => (r.ItemId, r.Count, r.Reserved)));

        static DecorReservation Kept(Guid project, uint item, int pieces) => new() { ProjectId = project, ItemId = item, Count = pieces };
    }

    [Fact]
    public void ACharacterHasTheirBagsTheirRetainersAndTheHomesTheyBelongTo()
    {
        var all = Rows();
        var kai = OwnedRows.Found(all, new OwnedFilter(Character: Kai), Homes);
        Assert.Equal([(Rug, 3), (Partition, 7), (Crate, 16)], View(kai, OwnedView.Everywhere).Select(r => (r.ItemId, r.Count)));
        var rin = OwnedRows.Found(all, new OwnedFilter(Character: Rin), Homes);
        Assert.Equal([(Stool, 7), (Partition, 4), (Crate, 15)], View(rin, OwnedView.Everywhere).Select(r => (r.ItemId, r.Count)));
        Assert.Empty(OwnedRows.Found(all, new OwnedFilter(Character: 5), Homes));
    }

    [Fact]
    public void EveryWordOfASearchHasToBeInTheName()
    {
        var all = Rows();
        Assert.Equal([Crate], OwnedRows.Found(all, new OwnedFilter("crate river"), Homes).Select(r => r.ItemId));
        Assert.Equal([Rug], OwnedRows.Found(all, new OwnedFilter(" WOOL ", "Rugs"), Homes).Select(r => r.ItemId));
        Assert.Empty(OwnedRows.Found(all, new OwnedFilter("wool", "Partitions"), Homes));
        Assert.Equal(4, OwnedRows.Found(all, new OwnedFilter("  "), Homes).Count);
    }

    [Fact]
    public void EqualOnesGoByName()
    {
        var rows = Rows();
        Assert.Equal([Crate, Stool, Partition, Rug], View(rows, OwnedView.Everywhere, OwnedSort.Count, down: true).Select(r => r.ItemId));
        Assert.Equal([Rug, Stool, Partition, Crate], View(rows, OwnedView.Everywhere, OwnedSort.Count).Select(r => r.ItemId));
        Assert.Equal([Crate, Partition, Stool, Rug], View(rows, OwnedView.Everywhere, OwnedSort.Name, down: true).Select(r => r.ItemId));
        Assert.Equal([Rug, Stool, Partition, Crate], View(rows, OwnedView.Everywhere, OwnedSort.Where).Select(r => r.ItemId));
        Assert.Equal([Partition, Crate, Stool, Rug], View(rows, OwnedView.Everywhere, OwnedSort.Seen).Select(r => r.ItemId));
        Assert.True(OwnedRows.StartsDown(OwnedSort.Count));
        Assert.False(OwnedRows.StartsDown(OwnedSort.Seen));
    }

    [Fact]
    public void WhatNoProjectNeedsIsSpareOnlyWhenOneUsesSome()
    {
        var rows = Rows([Wish(Crate, 6, Larkmoor), Wish(Crate, 4, null), Wish(Rug, 8, Harbour)]);
        Assert.Equal((10, 6), (Of(rows, Crate).Needed, Of(rows, Crate).Spare));
        Assert.Equal((8, 0), (Of(rows, Rug).Needed, Of(rows, Rug).Spare));
        Assert.Equal((0, 0), (Of(rows, Stool).Needed, Of(rows, Stool).Spare));

        static WishlistItem Wish(uint item, int pieces, Guid? project) => new() { ItemId = item, Quantity = pieces, ProjectId = project };
    }
}
