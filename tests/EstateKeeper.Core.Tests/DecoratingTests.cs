using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class DecoratingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 2, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RecordAddsReplacesAndReportsChanges()
    {
        var stocks = new List<FurnishingStock>();
        Assert.False(FurnishingInventory.Record(stocks, new FurnishingStock { Key = "r:1", Items = [] }));
        Assert.True(FurnishingInventory.Record(stocks, new FurnishingStock { Key = "r:1", Label = "Ivy", Place = StockPlace.Retainer, SeenAt = Now, Items = new() { [10] = 2, [0] = 5 } }));
        Assert.Single(stocks);
        Assert.False(stocks[0].Items.ContainsKey(0));
        Assert.False(FurnishingInventory.Record(stocks, new FurnishingStock { Key = "r:1", Label = "Ivy", Place = StockPlace.Retainer, SeenAt = Now.AddHours(1), Items = new() { [10] = 2 } }));
        Assert.Equal(Now.AddHours(1), stocks[0].SeenAt);
        Assert.True(FurnishingInventory.Record(stocks, new FurnishingStock { Key = "r:1", Label = "Ivy", Place = StockPlace.Retainer, Items = [] }));
        Assert.Empty(stocks[0].Items);
    }

    [Fact]
    public void OwnedSumsPlacesAndDescribesThem()
    {
        var stocks = new List<FurnishingStock>
        {
            new() { Key = "a", Label = "your FC house", Place = StockPlace.PlacedIndoors, Items = new() { [7] = 4 } },
            new() { Key = "b", Label = "Ivy", Place = StockPlace.Retainer, Items = new() { [7] = 6, [8] = 1 } },
        };
        Assert.Equal(10, FurnishingInventory.Owned(stocks, 7));
        Assert.Equal(0, FurnishingInventory.Owned(stocks, 9));
        Assert.Equal("6 with Ivy, 4 placed in your FC house", FurnishingInventory.Describe(FurnishingInventory.Where(stocks, 7)));
        Assert.Equal(10, FurnishingInventory.Totals(stocks)[7]);
    }

    [Fact]
    public void A_short_note_says_where_a_piece_is_most_first()
    {
        List<StockLocation> locations =
        [
            At(StockPlace.PlacedIndoors, "your FC house", 4),
            At(StockPlace.PlacedIndoors, "Kai's room", 3),
            At(StockPlace.PlacedOutdoors, "your FC house", 1),
            At(StockPlace.Retainer, "Ivy", 6),
            At(StockPlace.Bags, "Kai", 2, 11),
        ];
        Assert.Equal("Placed 7, Ivy 6, bags 2, yard 1", FurnishingInventory.Brief(locations, 11));
        Assert.Equal("Kai's bags 2", FurnishingInventory.Brief([locations[4]], 12));
        Assert.Equal("Storeroom 5", FurnishingInventory.Brief([At(StockPlace.Storeroom, "your FC house", 5)], 11));
        Assert.Equal(string.Empty, FurnishingInventory.Brief([], 11));

        static StockLocation At(StockPlace place, string label, int count, ulong character = 0) =>
            new(new FurnishingStock { Place = place, Label = label, CharacterId = character }, count);
    }

    [Fact]
    public void ProgressUsesOwnedAndTypedCountsAndFlagsSurplus()
    {
        var owned = new Dictionary<uint, int> { [1] = 10, [2] = 1 };
        var items = new List<WishlistItem>
        {
            new() { ItemId = 1, Quantity = 4, EstimatedPrice = 100 },
            new() { ItemId = 2, Quantity = 4, EstimatedPrice = 4800 },
            new() { ItemId = 3, Quantity = 1, Acquired = 1, EstimatedPrice = 50 },
        };
        var p = DecorProjects.Progress(items, owned);
        Assert.Equal(9, p.Needed);
        Assert.Equal(6, p.Have);
        Assert.Equal(3 * 4800, p.GilLeft);
        Assert.Equal(6, DecorProjects.Surplus(items[0], owned));
        Assert.Equal(0, DecorProjects.Surplus(items[1], owned));
    }

    [Fact]
    public void ItemsOfTreatsRemovedProjectsAsUnsorted()
    {
        var project = new DecorProject { Name = "Café" };
        var wishlist = new List<WishlistItem> { new() { ProjectId = project.Id }, new() { ProjectId = Guid.NewGuid() }, new() };
        Assert.Single(DecorProjects.ItemsOf(wishlist, project.Id, [project]));
        Assert.Equal(2, DecorProjects.ItemsOf(wishlist, null, [project]).Count());
    }

    [Fact]
    public void SyncGoalsFollowsTheProject()
    {
        var goal = Guid.NewGuid();
        var project = new DecorProject { GoalId = goal };
        var item = new WishlistItem { ProjectId = project.Id, GoalId = Guid.NewGuid() };
        Assert.True(DecorProjects.SyncGoals([project], [item]));
        Assert.Equal(goal, item.GoalId);
        Assert.False(DecorProjects.SyncGoals([project], [item]));
    }

    [Fact]
    public void ParsesReMakePlaceFurnitureAttachmentsAndNamesOnly()
    {
        const string json = """
        {
          "houseSize": "Small",
          "interiorFurniture": [
            { "name": "Oak Counter", "itemId": 6001, "position": { "x": 1 } },
            { "name": "Oak Counter", "itemId": 6001 },
            { "name": "Glade Table", "itemId": 6002, "attachments": [ { "name": "Tea Set", "itemId": 6003 } ] },
            { "name": "Wooden Partition" }
          ],
          "exteriorFurniture": [ { "name": "Garden Bench", "itemId": 7001 } ],
          "interiorFixture": [ { "name": "Oak Flooring", "itemId": 8001 } ]
        }
        """;
        var items = ReMakePlaceLayout.Parse(json);
        Assert.Equal(5, items.Count);
        Assert.Equal(new LayoutItem(6001, "Oak Counter", false, 2), items[0]);
        Assert.Contains(new LayoutItem(6003, "Tea Set", false, 1), items);
        Assert.Contains(new LayoutItem(0, "Wooden Partition", false, 1), items);
        Assert.Contains(new LayoutItem(7001, "Garden Bench", true, 1), items);
        Assert.DoesNotContain(items, i => i.ItemId == 8001);
        Assert.DoesNotContain(ReMakePlaceLayout.Parse(json, includeFixtures: true), i => i.ItemId == 8001);
    }

    [Fact]
    public void RejectsFilesThatArentLayouts()
    {
        Assert.Throws<FormatException>(() => ReMakePlaceLayout.Parse("not json"));
        Assert.Throws<FormatException>(() => ReMakePlaceLayout.Parse("""{ "foo": [] }"""));
    }

    [Fact]
    public void PlansCraftsPrecraftsAndRawMaterials()
    {
        // Barstool (1) = 3 lumber (2) + 2 nails (3); lumber yields 1 from 3 logs (4).
        var recipes = new Dictionary<uint, CraftRecipe>
        {
            [1] = new(100, 1, 1, "CRP", 62, [(2u, 3), (3u, 2)]),
            [2] = new(101, 2, 1, "CRP", 50, [(4u, 3)]),
        };
        var bags = new Dictionary<uint, int> { [2] = 4, [4] = 1 };
        var plan = CraftingMaterials.Plan([(1u, 3)], id => recipes.GetValueOrDefault(id), id => bags.GetValueOrDefault(id));
        Assert.Equal(3, Assert.Single(plan.Final).Crafts);
        Assert.Equal(5, Assert.Single(plan.Precrafts).Crafts); // 9 lumber, 4 on hand.
        var logs = plan.Raw.Single(m => m.ItemId == 4);
        Assert.Equal(15, logs.Need);
        Assert.Equal(14, logs.ToGet);
        Assert.Equal(6, plan.Raw.Single(m => m.ItemId == 3).ToGet);
        var lumber = plan.Raw.Single(m => m.ItemId == 2);
        Assert.Equal(4, lumber.Have);

        var (final, pre) = CraftingMaterials.ToTeamcraftText(plan, id => id == 1 ? "Glade Barstool" : "Oak Lumber");
        Assert.Equal("3x Glade Barstool", final);
        Assert.Equal("5x Oak Lumber", pre);
    }
}
