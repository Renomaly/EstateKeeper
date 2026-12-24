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
        Assert.Equal((4, 61, 4, 63), (update.FileItems, update.FilePieces, update.ItemsBefore, update.PiecesBefore));
        Assert.False(update.NoChanges || update.Matches);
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
        Assert.True(update is { NoChanges: true, Matches: true });
    }

    [Fact]
    public void WhatThePlayerAddedStays()
    {
        var project = new DecorProject { Name = "CM05", Source = DecorSource.ReMakePlace };
        var wishlist = new List<WishlistItem>();
        Update([new LayoutLine(1, "Partition", false, 50), new LayoutLine(2, "Cabinet", false, 7)]);
        Assert.Equal([(1u, 50, (int?)50), (2u, 7, 7)], Lines());

        wishlist.Add(Line(3, 4, project.Id));
        wishlist.Add(new WishlistItem { Name = "A painting by a friend", Quantity = 2, ProjectId = project.Id });
        project.Overrides.Add(new ItemOverride { ItemId = 3, Manual = true });
        var update = Update([new LayoutLine(2, "Cabinet", false, 7), new LayoutLine(4, "Lamp", false, 1)]);

        Assert.True(update.KnowsOwn);
        Assert.Equal((2, 57), (update.ItemsBefore, update.PiecesBefore));
        Assert.Equal([(1u, 50)], update.Removed.Select(r => (r.ItemId, r.From)));
        Assert.Equal([(3u, 4), (0u, 2)], update.Own.Select(o => (o.ItemId, o.To)));
        Assert.Equal([(2u, 7, (int?)7), (3u, 4, null), (0u, 2, null), (4u, 1, 1)], Lines());
        Assert.Single(project.Overrides);
        Assert.True(Update([new LayoutLine(2, "Cabinet", false, 7), new LayoutLine(4, "Lamp", false, 1)]) is { NoChanges: true, Matches: false });

        IEnumerable<(uint, int, int?)> Lines() => wishlist.Select(w => (w.ItemId, w.Quantity, w.InLayout));
        LayoutUpdate Update(LayoutLine[] file)
        {
            var next = LayoutUpdate.Compare(wishlist, project.Id, file);
            next.Apply(wishlist, project, []);
            return next;
        }
    }

    [Theory]
    [InlineData(4, 4, 6, 6)] // never touched: it follows the file
    [InlineData(4, 4, 0, 0)]
    [InlineData(6, 4, 4, 6)] // two more than the design had
    [InlineData(6, 4, 5, 6)]
    [InlineData(6, 4, 8, 8)]
    [InlineData(6, 4, 3, 5)]
    [InlineData(6, 4, 0, 2)]
    [InlineData(3, 4, 4, 3)] // one fewer
    [InlineData(3, 4, 6, 5)]
    [InlineData(3, 4, 2, 2)]
    [InlineData(3, 4, 0, 0)]
    [InlineData(2, null, 0, 2)] // the player's own
    [InlineData(2, null, 1, 2)]
    [InlineData(2, null, 3, 3)]
    public void AmountsThePlayerChangedStayChanged(int now, int? before, int after, int expected)
    {
        var project = new DecorProject { Name = "CM05", Source = DecorSource.ReMakePlace };
        var line = Line(1, now, project.Id);
        line.InLayout = before;
        var other = Line(2, 1, project.Id);
        other.InLayout = 1;
        var wishlist = new List<WishlistItem> { line, other };

        LayoutUpdate.Compare(wishlist, project.Id, [new LayoutLine(1, "Lamp", false, after), new LayoutLine(2, "Rug", false, 1)]).Apply(wishlist, project, []);

        Assert.Equal(expected, wishlist.Where(w => w.ItemId == 1).Sum(w => w.Quantity));
        Assert.Equal(expected > 0 && after > 0 ? after : null, wishlist.Find(w => w.ItemId == 1)?.InLayout);
    }

    [Fact]
    public void AProjectFromBeforeAsksWhatToKeepAndRemembersIt()
    {
        var project = new DecorProject { Name = "CM05", Source = DecorSource.ReMakePlace };
        var wishlist = new List<WishlistItem> { Line(1, 9, project.Id), Line(2, 3, project.Id), Line(3, 2, project.Id) };
        LayoutLine[] file = [new LayoutLine(1, "Partition", false, 5)];

        var update = LayoutUpdate.Compare(wishlist, project.Id, file);
        Assert.False(update.KnowsOwn);
        Assert.Equal([2u, 3u], update.Removed.Select(r => r.ItemId));
        update.Kept.Add(3);
        update.Apply(wishlist, project, []);

        Assert.Equal([(1u, 5, (int?)5), (3u, 2, null)], wishlist.Select(w => (w.ItemId, w.Quantity, w.InLayout)));
        var next = LayoutUpdate.Compare(wishlist, project.Id, file);
        Assert.True(next is { NoChanges: true, KnowsOwn: true, Own: [{ ItemId: 3 }] });
    }
}
