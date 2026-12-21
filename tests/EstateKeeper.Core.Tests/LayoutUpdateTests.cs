using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class LayoutUpdateTests
{
    private static readonly DecorProject Project = new() { Name = "CM05", Source = DecorSource.ReMakePlace };

    private static WishlistItem Line(uint id, int quantity, Guid? project = null) =>
        new() { ItemId = id, Name = $"Item {id}", Quantity = quantity, ProjectId = project ?? Project.Id };

    [Fact]
    public void SortsTheDifferencesIntoNewChangedAndRemoved()
    {
        var wishlist = new List<WishlistItem> { Line(1, 46), Line(2, 9), Line(3, 6), Line(4, 2), Line(1, 5, Guid.NewGuid()) };
        var file = new[] { new LayoutLine(1, "Partition", false, 50), new LayoutLine(2, "Cabinet", false, 7), new LayoutLine(4, "Lamp", false, 2), new LayoutLine(5, "Bookshelf", false, 1), new LayoutLine(5, "Bookshelf", false, 1) };

        var update = LayoutUpdate.Compare(wishlist, Project.Id, file);

        Assert.Equal([(5u, 2)], update.Added.Select(a => (a.ItemId, a.Count)));
        Assert.Equal([(1u, 46, 50), (2u, 9, 7)], update.Changed.Select(c => (c.ItemId, c.From, c.To)));
        Assert.Equal([3u], update.Removed.Select(r => r.ItemId));
        Assert.Equal((4, 61, 4, 63), (update.FileItems, update.FilePieces, update.ProjectItems, update.ProjectPieces));
        Assert.False(update.NoChanges);
    }

    [Fact]
    public void ApplyKeepsLinesChoicesAndOtherProjects()
    {
        var project = new DecorProject { Name = "CM05", Overrides = [new ItemOverride { ItemId = 2, Exclude = true }, new ItemOverride { ItemId = 3, Manual = true }] };
        var other = Guid.NewGuid();
        var kept = Line(2, 9, project.Id);
        kept.EstimatedPrice = 7_000;
        kept.Acquired = 8;
        var wishlist = new List<WishlistItem> { kept, Line(2, 1, project.Id), Line(3, 6, project.Id), Line(3, 4, other) };
        var reservations = new List<DecorReservation>
        {
            new() { ProjectId = project.Id, ItemId = 2, Count = 9 },
            new() { ProjectId = project.Id, ItemId = 3, Count = 2 },
            new() { ProjectId = other, ItemId = 3, Count = 2 },
        };

        var update = LayoutUpdate.Compare(wishlist, project.Id, [new LayoutLine(2, "Cabinet", false, 7), new LayoutLine(9, "Rug", false, 3)]);
        update.Apply(wishlist, project, reservations);

        var mine = wishlist.Where(w => w.ProjectId == project.Id).ToList();
        Assert.Equal([(2u, 7), (9u, 3)], mine.Select(w => (w.ItemId, w.Quantity)));
        Assert.Same(kept, mine[0]);
        Assert.Equal(7_000, kept.EstimatedPrice);
        Assert.Equal(7, kept.Acquired);
        Assert.Equal([2u], project.Overrides.Select(o => o.ItemId));
        Assert.Equal([(project.Id, 2u, 7), (other, 3u, 2)], reservations.Select(r => (r.ProjectId, r.ItemId, r.Count)));
        Assert.Contains(wishlist, w => w.ProjectId == other && w.ItemId == 3);
    }

    [Fact]
    public void TheSameFileChangesNothing()
    {
        var wishlist = new List<WishlistItem> { Line(1, 3), Line(2, 1) };
        var update = LayoutUpdate.Compare(wishlist, Project.Id, [new LayoutLine(2, "B", false, 1), new LayoutLine(1, "A", false, 3)]);
        Assert.True(update.NoChanges);
    }
}
