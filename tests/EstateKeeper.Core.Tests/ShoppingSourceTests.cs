using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ShoppingSourceTests
{
    private static readonly DecorProject Room = new() { Name = "Living room" };
    private static readonly DecorProject Garden = new() { Name = "Garden" };
    private static readonly DecorProject Mats = new() { Name = "Crafting mats", Kind = ListKind.Shopping };

    private static List<DecorProject> Projects() => [Room, Mats, Garden];

    private static WishlistItem Item(Guid? project, int quantity) => new() { ItemId = 1, Name = "Oak table", ProjectId = project, Quantity = quantity };

    [Fact]
    public void ASourceKnowsItsKind()
    {
        Assert.Equal(ShoppingSourceKind.Project, ShoppingSource.Of(Room).Kind);
        Assert.Equal(ShoppingSourceKind.List, ShoppingSource.Of(Mats).Kind);
        Assert.Equal(ShoppingSource.Unsorted, ShoppingSource.Of(null));
        Assert.Null(ShoppingSource.Unsorted.ProjectId);
        Assert.Equal(Room.Id, ShoppingSource.Of(Room).ProjectId);
        Assert.False(ShoppingSource.Of(Mats).FromDecorate);
        Assert.True(ShoppingSource.Unsorted.FromDecorate);
    }

    [Fact]
    public void FromDecorateListsProjectsThenUnsortedWithPiecesMissing()
    {
        var wishlist = new List<WishlistItem> { Item(Garden.Id, 2), Item(Room.Id, 0), Item(null, 1), Item(Mats.Id, 3) };
        var sources = ShoppingSources.FromDecorate(Projects(), wishlist, i => i.Quantity, []);

        // The room has nothing missing and the list isn't from Decorate.
        Assert.Equal([ShoppingSource.Of(Garden), ShoppingSource.Unsorted], sources.Select(s => s.Source));
        Assert.Same(wishlist[0], sources[0].Items.Single());
        Assert.Equal("Unsorted wishlist", sources[1].Name);
    }

    [Fact]
    public void TheOpenSourceStaysListedWhenItIsDone()
    {
        var wishlist = new List<WishlistItem> { Item(Room.Id, 0) };
        Assert.Empty(ShoppingSources.FromDecorate(Projects(), wishlist, i => i.Quantity, []));
        Assert.Equal([ShoppingSource.Of(Room)], ShoppingSources.FromDecorate(Projects(), wishlist, i => i.Quantity, [ShoppingSource.Of(Room)]).Select(s => s.Source));
        Assert.Equal([ShoppingSource.Unsorted], ShoppingSources.FromDecorate(Projects(), wishlist, i => i.Quantity, [ShoppingSource.Unsorted]).Select(s => s.Source));
    }

    [Fact]
    public void TickedSourcesStayListedWhenDone()
    {
        var wishlist = new List<WishlistItem> { Item(Room.Id, 0), Item(Garden.Id, 0) };
        var kept = ShoppingSources.FromDecorate(Projects(), wishlist, i => i.Quantity, [ShoppingSource.Of(Garden), ShoppingSource.Of(Room)]);

        // Still in Decorate's order, not the ticked order.
        Assert.Equal([ShoppingSource.Of(Room), ShoppingSource.Of(Garden)], kept.Select(s => s.Source));
    }

    [Fact]
    public void ItemsOfADeletedProjectCountAsUnsorted()
    {
        var gone = Guid.NewGuid();
        var wishlist = new List<WishlistItem> { Item(gone, 1) };
        var source = ShoppingSources.FromDecorate(Projects(), wishlist, i => i.Quantity, []).Single();
        Assert.Equal(ShoppingSource.Unsorted, source.Source);
        Assert.Null(ShoppingSources.Find(gone, Projects()));
    }

    [Fact]
    public void PickKeepsTheWantedSourceElseYourFirstListElseTheFirstProject()
    {
        var wishlist = new List<WishlistItem> { Item(Garden.Id, 1) };
        var fromDecorate = ShoppingSources.FromDecorate(Projects(), wishlist, i => i.Quantity, []);
        var lists = ShoppingSources.Lists(Projects(), wishlist);

        Assert.Equal(ShoppingSource.Of(Garden), ShoppingSources.Pick(ShoppingSource.Of(Garden), fromDecorate, lists));
        Assert.Equal(ShoppingSource.Of(Mats), ShoppingSources.Pick(ShoppingSource.Of(Room), fromDecorate, lists));
        Assert.Equal(ShoppingSource.Of(Garden), ShoppingSources.Pick(null, fromDecorate, []));
        Assert.Null(ShoppingSources.Pick(ShoppingSource.Unsorted, [], []));
    }

    [Fact]
    public void Shopping_opens_on_something_that_is_left_to_buy()
    {
        var (room, garden, mats) = (ShoppingSource.Of(Room), ShoppingSource.Of(Garden), ShoppingSource.Of(Mats));
        List<SourceItems> projects = [new(room, Room, [Item(Room.Id, 0)]), new(garden, Garden, [Item(Garden.Id, 2)])];

        // The list last open is done: your lists come first, then the projects.
        Assert.Equal(mats, Opens(room, [room], 1));
        Assert.Equal(garden, Opens(room, [room], 0));
        Assert.Equal(garden, Opens(mats, [mats], 0));

        // It has something left, or what's ticked with it has.
        Assert.Equal(garden, Opens(garden, [garden], 1));
        Assert.Equal(room, Opens(room, [room, garden], 1));

        // Nothing is left anywhere.
        projects.RemoveAt(1);
        Assert.Equal(room, Opens(room, [room], 0));

        ShoppingSource Opens(ShoppingSource open, ShoppingSource[] ticked, int inList) =>
            ShoppingSources.WithSomethingToBuy(open, ticked, projects, [new(mats, Mats, [Item(Mats.Id, inList)])], s => s.Items.Exists(i => i.Quantity > 0));
    }

    [Fact]
    public void RestoreReadsTheSavedSettings()
    {
        Assert.Equal(ShoppingSource.Unsorted, ShoppingSources.Restore(Guid.Empty, true, Projects()));
        Assert.Equal(ShoppingSource.Of(Mats), ShoppingSources.Restore(Mats.Id, false, Projects()));
        Assert.Equal(ShoppingSource.Of(Room), ShoppingSources.Restore(Room.Id, false, Projects()));
        Assert.Null(ShoppingSources.Restore(Guid.NewGuid(), false, Projects()));
        Assert.Null(ShoppingSources.Restore(Guid.Empty, false, Projects()));
    }

    [Fact]
    public void A_past_run_reopens_on_its_sources_that_are_left()
    {
        var gone = Guid.NewGuid();
        var record = new ShoppingRunRecord
        {
            ProjectId = gone,
            Projects = [new RunRecordProject { ProjectId = gone }, new RunRecordProject { ProjectId = Mats.Id }, new RunRecordProject { ProjectId = null }, new RunRecordProject { ProjectId = Room.Id }],
        };

        // Its first list was deleted: it opens on the next and ticks the rest, in the run's order.
        var reopen = ShoppingSources.Reopen(record, Projects());
        Assert.NotNull(reopen);
        Assert.Equal(ShoppingSource.Of(Mats), reopen.Value.Open);
        Assert.Equal([ShoppingSource.Unsorted, ShoppingSource.Of(Room)], reopen.Value.Extras);

        // A run of one list opens it alone; a run whose every list is gone has nothing to open.
        Assert.Empty(ShoppingSources.Reopen(new ShoppingRunRecord { ProjectId = Garden.Id }, Projects())!.Value.Extras);
        Assert.Null(ShoppingSources.Reopen(new ShoppingRunRecord { ProjectId = gone }, Projects()));
        Assert.Equal(ShoppingSource.Unsorted, ShoppingSources.Reopen(new ShoppingRunRecord(), Projects())!.Value.Open);
    }
}
