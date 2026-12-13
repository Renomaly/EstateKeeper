using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// Regression tests for decorating projects linked to housing goals (Renomaly's report, 2026-12-13): a project's
/// furnishings must count towards its goal only, and never stay on a goal it left.
/// </summary>
public class ProjectGoalLinkTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private sealed record Setup(List<Budget> Goals, List<DecorProject> Projects, List<WishlistItem> Wishlist, DecorProject Project)
    {
        public Budget First => Goals[0];

        public Budget Second => Goals[1];

        // Only the furnishings part of the goal's planned costs (a new goal also has its own cost lines).
        public long Planned(Budget goal) => BudgetMath.Status(goal, [], [], [], HousingGoals.ItemsFor(goal, Wishlist)).Planned - goal.Lines.Sum(l => Math.Max(0, l.Amount));

        public IEnumerable<Guid> GoalIds => Goals.Select(g => g.Id);
    }

    private static Setup Make()
    {
        var first = HousingGoals.Create(PlotSize.Medium, BuyerType.Personal);
        var second = HousingGoals.Create(PlotSize.Small, BuyerType.FreeCompany);
        first.IncludeWishlist = true;
        second.IncludeWishlist = true;
        var project = new DecorProject { Name = "Living room" };
        List<WishlistItem> wishlist =
        [
            new() { ItemId = 1, Name = "Bench", Quantity = 2, EstimatedPrice = 1_000, ProjectId = project.Id },
            new() { ItemId = 2, Name = "Lamp", Quantity = 1, EstimatedPrice = 500, ProjectId = project.Id },
            new() { ItemId = 3, Name = "Loose rug", Quantity = 1, EstimatedPrice = 7, GoalId = second.Id },
        ];
        return new Setup([first, second], [project], wishlist, project);
    }

    private static void Link(Setup s, Guid? goal)
    {
        s.Project.GoalId = goal;
        DecorProjects.SyncGoals(s.Projects, s.Wishlist, s.GoalIds);
        HousingGoals.AdoptLooseItems(s.Goals, s.Wishlist); // also runs on every load and goal change
    }

    [Fact]
    public void LinkingAProjectCountsItsItemsTowardsTheGoal()
    {
        var s = Make();
        Link(s, s.First.Id);
        Assert.Equal(2_500, s.Planned(s.First));
        Assert.Equal(7, s.Planned(s.Second));
    }

    [Fact]
    public void MovingAProjectMovesItsItems()
    {
        var s = Make();
        Link(s, s.First.Id);
        Link(s, s.Second.Id);
        Assert.Equal(0, s.Planned(s.First));
        Assert.Equal(2_507, s.Planned(s.Second));
    }

    [Fact]
    public void UnlinkingAProjectStopsItsItemsCountingAnywhere()
    {
        var s = Make();
        Link(s, s.First.Id);
        Link(s, null);
        Assert.All(s.Wishlist.Where(w => w.ProjectId == s.Project.Id), w => Assert.Null(w.GoalId));
        Assert.Equal(0, s.Planned(s.First));
        Assert.Equal(7, s.Planned(s.Second));

        // Loading the file again doesn't hand them to the first goal.
        Assert.False(HousingGoals.AdoptLooseItems(s.Goals, s.Wishlist));
        Assert.False(DecorProjects.SyncGoals(s.Projects, s.Wishlist, s.GoalIds));
    }

    [Fact]
    public void DeletingALinkedGoalUnlinksTheProject()
    {
        var s = Make();
        Link(s, s.Second.Id);
        HousingGoals.Remove(s.Goals, s.Second, Now);
        Assert.True(DecorProjects.SyncGoals(s.Projects, s.Wishlist, s.GoalIds));
        HousingGoals.AdoptLooseItems(s.Goals, s.Wishlist);

        Assert.Null(s.Project.GoalId);
        Assert.All(s.Wishlist.Where(w => w.ProjectId == s.Project.Id), w => Assert.Null(w.GoalId));
        // The project's items don't move to the remaining goal; the Unsorted rug does, as before.
        Assert.Equal(7, s.Planned(s.First));
    }

    [Fact]
    public void DeletingAProjectButKeepingItsItemsKeepsTheirGoal()
    {
        var s = Make();
        Link(s, s.First.Id);
        DecorProjects.Delete(s.Projects, s.Wishlist, s.Project, keepItems: true);
        DecorProjects.SyncGoals(s.Projects, s.Wishlist, s.GoalIds);
        HousingGoals.AdoptLooseItems(s.Goals, s.Wishlist);

        Assert.Empty(s.Projects);
        Assert.Equal(3, s.Wishlist.Count);
        Assert.All(s.Wishlist.Take(2), w => Assert.Null(w.ProjectId));
        Assert.Equal(2_500, s.Planned(s.First));
        Assert.Equal(7, s.Planned(s.Second));
    }

    [Fact]
    public void DeletingAProjectWithItsItemsRemovesThemFromTheBudget()
    {
        var s = Make();
        Link(s, s.First.Id);
        DecorProjects.Delete(s.Projects, s.Wishlist, s.Project, keepItems: false);
        Assert.Single(s.Wishlist);
        Assert.Equal(0, s.Planned(s.First));
    }
}
