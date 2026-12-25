using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class LayoutSideTests
{
    private const uint Dye = 900;

    private static bool IsDye(uint id) => id >= Dye;

    private static WishlistItem Line(DecorProject project, uint id, int quantity, bool outdoor = false) =>
        new() { ItemId = id, Name = $"Item {id}", Quantity = quantity, Outdoor = outdoor, ProjectId = project.Id };

    [Fact]
    public void DyesAreCountedForOneSide()
    {
        const string json = """
        {
          "interiorFurniture": [
            { "itemId": 1, "properties": { "color": "112233FF" }, "attachments": [ { "itemId": 2, "properties": { "color": "112233FF" } } ] }
          ],
          "exteriorFurniture": [ { "itemId": 3, "properties": { "color": "112233FF" } }, { "itemId": 3, "properties": { "color": "445566FF" } } ]
        }
        """;

        Assert.Equal([new LayoutDye(0x112233, 2)], ReMakePlaceLayout.Dyes(json, LayoutSide.Interior));
        Assert.Equal([new LayoutDye(0x112233, 1), new LayoutDye(0x445566, 1)], ReMakePlaceLayout.Dyes(json, LayoutSide.Exterior));
        Assert.Equal([new LayoutDye(0x112233, 3), new LayoutDye(0x445566, 1)], ReMakePlaceLayout.Dyes(json));
    }

    [Theory]
    [InlineData(LayoutImportChoice.Together, new[] { LayoutSide.Both })]
    [InlineData(LayoutImportChoice.Separate, new[] { LayoutSide.Exterior, LayoutSide.Interior })]
    [InlineData(LayoutImportChoice.Interior, new[] { LayoutSide.Interior })]
    [InlineData(LayoutImportChoice.Exterior, new[] { LayoutSide.Exterior })]
    public void EachChoiceMakesItsSides(LayoutImportChoice choice, LayoutSide[] sides) => Assert.Equal(sides, LayoutSides.Of(choice));

    [Fact]
    public void OnlyAProjectWithBothSidesCanBeSplit()
    {
        var project = new DecorProject();
        var wishlist = new List<WishlistItem> { Line(project, 1, 1, outdoor: true), Line(project, Dye, 4) };
        Assert.False(LayoutSides.CanSplit(project, wishlist, IsDye));

        wishlist.Add(Line(project, 2, 1));
        Assert.True(LayoutSides.CanSplit(project, wishlist, IsDye));

        project.Side = LayoutSide.Exterior;
        Assert.False(LayoutSides.CanSplit(project, wishlist, IsDye));

        project.Side = LayoutSide.Both;
        project.Kind = ListKind.Shopping;
        Assert.False(LayoutSides.CanSplit(project, wishlist, IsDye));
    }

    [Fact]
    public void SplitKeepsLinesSettingsAndChoicesOnTheirSide()
    {
        var project = new DecorProject
        {
            Name = "Maple Syrup",
            Source = DecorSource.ReMakePlace,
            FilePath = "maple.json",
            IncludeFixtures = true,
            GoalId = Guid.NewGuid(),
            EstateId = Guid.NewGuid(),
            Overrides = [new ItemOverride { ItemId = 1, Manual = true }, new ItemOverride { ItemId = 2, Exclude = true }],
            Shopping = new RunOverrides { KeepGil = 5, SkippedItems = [1, 2], NotCollected = [2], BuyInstead = [1] },
        };
        var before = new DecorProject { Name = "Other" };
        var projects = new List<DecorProject> { before, project };
        var bed = Line(project, 2, 4, outdoor: true);
        bed.EstimatedPrice = 7_000;
        bed.Acquired = 1;
        var other = Line(before, 2, 9, outdoor: true);
        var wishlist = new List<WishlistItem> { Line(project, 1, 3), bed, other };
        var reservations = new List<DecorReservation>
        {
            new() { ProjectId = project.Id, ItemId = 1, Count = 2 },
            new() { ProjectId = project.Id, ItemId = 2, Count = 1 },
            new() { ProjectId = before.Id, ItemId = 2, Count = 3 },
        };

        var exterior = LayoutSides.Split(projects, wishlist, reservations, project, IsDye, new Dictionary<uint, int>());

        Assert.Equal([before, exterior, project], projects);
        Assert.Equal(("Maple Syrup · Interior", LayoutSide.Interior), (project.Name, project.Side));
        Assert.Equal(("Maple Syrup · Exterior", LayoutSide.Exterior), (exterior.Name, exterior.Side));
        Assert.Equal((project.GoalId, project.EstateId, project.FilePath, true), (exterior.GoalId, exterior.EstateId, exterior.FilePath, exterior.IncludeFixtures));
        Assert.Equal(exterior.Id, bed.ProjectId);
        Assert.Equal((7_000, 1, 4), (bed.EstimatedPrice, bed.Acquired, bed.Quantity));
        Assert.Equal(before.Id, other.ProjectId);
        Assert.Equal(3, wishlist.Count);
        Assert.Equal([1u], project.Overrides.Select(o => o.ItemId));
        Assert.Equal([2u], exterior.Overrides.Select(o => o.ItemId));
        Assert.Equal([1u], project.Shopping.SkippedItems);
        Assert.Empty(project.Shopping.NotCollected);
        Assert.Equal([1u], project.Shopping.BuyInstead);
        Assert.Equal(5, exterior.Shopping!.KeepGil);
        Assert.Equal([2u], exterior.Shopping.SkippedItems);
        Assert.Equal([2u], exterior.Shopping.NotCollected);
        Assert.Empty(exterior.Shopping.BuyInstead);
        Assert.Equal([(project.Id, 1u), (exterior.Id, 2u), (before.Id, 2u)], reservations.Select(r => (r.ProjectId, r.ItemId)));
    }

    [Fact]
    public void BothSidesOfASplitKnowWhatCameFromTheFile()
    {
        var project = new DecorProject { Name = "Maple Syrup", Source = DecorSource.ReMakePlace };
        List<WishlistItem> wishlist = [Line(project, 1, 2), Line(project, 2, 3, outdoor: true), Line(project, Dye, 10)];
        LayoutUpdate.Compare([], project.Id, []).Apply(wishlist, project, []);
        Assert.All(wishlist, w => Assert.Null(w.InLayout));
        (wishlist[0].InLayout, wishlist[1].InLayout, wishlist[2].InLayout) = (2, 3, 8);

        // An amount for one trip stays with a line that goes to one side as a whole.
        wishlist.ForEach(w => w.ThisTrip = new TripAmount { Buy = 1 });

        var exterior = LayoutSides.Split([project], wishlist, [], project, IsDye, new Dictionary<uint, int> { [Dye] = 3 });

        Assert.Equal([(1u, 2, (int?)2), (Dye, 7, 5)], wishlist.Where(w => w.ProjectId == project.Id).Select(w => (w.ItemId, w.Quantity, w.InLayout)));
        Assert.Equal([(2u, 3, (int?)3), (Dye, 3, 3)], wishlist.Where(w => w.ProjectId == exterior.Id).Select(w => (w.ItemId, w.Quantity, w.InLayout)));
        Assert.All(wishlist, w => Assert.Equal(w.ItemId == Dye ? null : 1, w.ThisTrip?.Buy));
    }

    [Fact]
    public void SplitDividesDyesByWhatTheYardUses()
    {
        var project = new DecorProject { Name = "Maple Syrup" };
        var shared = Line(project, Dye, 10);
        shared.Acquired = 9;
        var yardOnly = Line(project, Dye + 1, 2);
        var insideOnly = Line(project, Dye + 2, 5);
        var wishlist = new List<WishlistItem> { Line(project, 1, 1), Line(project, 2, 1, outdoor: true), shared, yardOnly, insideOnly };
        var reservations = new List<DecorReservation> { new() { ProjectId = project.Id, ItemId = Dye, Count = 8 } };

        // The file has since gained yard dyes the project doesn't list: only what it lists moves.
        var exterior = LayoutSides.Split([project], wishlist, reservations, project, IsDye, new Dictionary<uint, int> { [Dye] = 3, [Dye + 1] = 6 });

        Assert.Equal((7, 7), (shared.Quantity, shared.Acquired));
        var moved = wishlist.Single(w => w.ItemId == Dye && w.ProjectId == exterior.Id);
        Assert.NotEqual(shared.Id, moved.Id);
        Assert.Equal((3, 2), (moved.Quantity, moved.Acquired));
        Assert.Equal(exterior.Id, yardOnly.ProjectId);
        Assert.Equal(project.Id, insideOnly.ProjectId);
        Assert.Equal([(project.Id, 7), (exterior.Id, 1)], reservations.Select(r => (r.ProjectId, r.Count)));
    }

    [Fact]
    public void ARepeatedNameIsNumberedTheSameOnBothSides()
    {
        LayoutSide[] both = [LayoutSide.Exterior, LayoutSide.Interior];
        var projects = new List<DecorProject> { new() { Name = "Maple" }, new() { Name = "maple · Exterior" }, new() { Name = "Maple (2) · Interior" } };

        Assert.Equal("Maple (3)", LayoutSides.FreeName("Maple", both, projects));
        Assert.Equal("Maple (2)", LayoutSides.FreeName("Maple", [LayoutSide.Both], projects));
        Assert.Equal("Oak", LayoutSides.FreeName("Oak", both, projects));
    }

    [Fact]
    public void WithoutTheFileDyesStayWithTheInterior()
    {
        var project = new DecorProject();
        var dye = Line(project, Dye, 10);
        var wishlist = new List<WishlistItem> { Line(project, 1, 1), Line(project, 2, 1, outdoor: true), dye };

        LayoutSides.Split([project], wishlist, [], project, IsDye, new Dictionary<uint, int>());

        Assert.Equal((project.Id, 10), (dye.ProjectId, dye.Quantity));
    }

    [Fact]
    public void DyedPiecesFollowTheirSide()
    {
        const string json = """
        {
          "interiorFurniture": [ { "itemId": 1, "properties": { "color": "112233FF" } } ],
          "exteriorFurniture": [ { "itemId": 2, "properties": { "color": "112233FF" } } ]
        }
        """;
        Assert.Equal([new LayoutDyedPiece(1, 0x112233, 1)], ReMakePlaceLayout.DyedPieces(json, LayoutSide.Interior));
        Assert.Equal([new LayoutDyedPiece(2, 0x112233, 1)], ReMakePlaceLayout.DyedPieces(json, LayoutSide.Exterior));

        var project = new DecorProject
        {
            DyedPieces = [new DyedPiece { ItemId = 1, Stain = 5, DyeItemId = Dye, Count = 1 }, new DyedPiece { ItemId = 2, Stain = 5, DyeItemId = Dye, Count = 1 }],
        };
        var wishlist = new List<WishlistItem> { Line(project, 1, 1), Line(project, 2, 1, outdoor: true), Line(project, Dye, 2) };
        var exterior = LayoutSides.Split([project], wishlist, [], project, IsDye, new Dictionary<uint, int> { [Dye] = 1 });

        Assert.Equal([1u], project.DyedPieces!.Select(p => p.ItemId));
        Assert.Equal([2u], exterior.DyedPieces!.Select(p => p.ItemId));
    }
}
