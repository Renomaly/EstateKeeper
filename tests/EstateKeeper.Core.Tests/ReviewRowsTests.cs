using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What Needs review asks about a project's furnishings (approved with the Homes mock-ups, 2026-12-23).</summary>
public class ReviewRowsTests
{
    private const uint Planter = 100;
    private const uint Lantern = 200;
    private const uint Partition = 300;
    private const ulong Me = 1;

    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Lodge = Guid.NewGuid();
    private static readonly Guid Larkmoor = Guid.NewGuid();
    private static readonly Guid Thornwick = Guid.NewGuid();

    private readonly List<DecorReservation> reservations = [];
    private readonly List<FurnishingStock> stocks = [];

    private static FurnishingStock Place(string key, StockPlace place, string label, int daysAgo, params (uint Item, int Count)[] items) => new()
    {
        Key = key,
        Place = place,
        Label = label,
        CharacterId = Me,
        SeenAt = Now.AddDays(-daysAgo),
        Items = items.ToDictionary(i => i.Item, i => i.Count),
    };

    private void Keep(Guid project, uint item, int count) => reservations.Add(new DecorReservation { ProjectId = project, ItemId = item, Count = count });

    private (uint ItemId, string Name, ItemAvailability Have) Line(uint item, string name, int need, int inDoubt = 0, int claimed = 0, bool everywhere = false) => (item, name, Availability.For(
        item,
        need,
        stocks,
        Me,
        Lodge,
        null,
        reservations,
        new AvailabilityOptions { SureSince = Now - FurnishingInventory.SeenLately, PlacedElsewhereCounts = everywhere },
        claimed: claimed,
        inDoubt: inDoubt));

    private IReadOnlyList<ReviewGroup> Groups(params (uint ItemId, string Name, ItemAvailability Have)[] lines) => ReviewRows.Of(lines, reservations, Lodge);

    [Fact]
    public void What_other_projects_keep_comes_first_then_what_cant_be_counted()
    {
        stocks.Add(Place("bags:1", StockPlace.Bags, "Rho", 0, (Planter, 3)));
        stocks.Add(Place("retainer:1", StockPlace.Retainer, "Mira", 1, (Lantern, 2)));
        stocks.Add(Place("retainer:2", StockPlace.Retainer, "Tobin", 19, (Partition, 2)));
        Keep(Larkmoor, Planter, 3);
        Keep(Larkmoor, Lantern, 2);

        var groups = Groups(Line(Lantern, "Lantern", 2), Line(Planter, "Wall Planter", 5), Line(Partition, "Partition", 2), Line(400, "Rug", 1, inDoubt: 1), Line(500, "Chair", 4));

        Assert.Equal([Larkmoor, null], groups.Select(g => g.Holder));
        Assert.Equal([5, 3], groups.Select(g => g.Pieces));
        Assert.Equal([("Wall Planter", 3, "In your bags"), ("Lantern", 2, "With retainer Mira")], groups[0].Rows.Select(r => (r.Name, r.Pieces, r.Where(Now))));
        Assert.Equal(
            [("Partition", 2, "With retainer Tobin, last opened 19 days ago"), ("Rug", 1, "A shopping run stopped before it was confirmed")],
            groups[1].Rows.Select(r => (r.Name, r.Pieces, r.Where(Now))));
        Assert.Equal(["With Tobin, last opened 19 days ago", "A shopping run stopped before this"], groups[1].Rows.Select(r => r.Where(Now, brief: true)));
    }

    [Fact]
    public void A_project_without_questions_has_none()
    {
        stocks.Add(Place("bags:1", StockPlace.Bags, "Rho", 0, (Planter, 3)));
        Assert.Empty(Groups(Line(Planter, "Wall Planter", 5)));
    }

    [Fact]
    public void Two_projects_can_keep_pieces_of_the_same_furnishing()
    {
        stocks.Add(Place("bags:1", StockPlace.Bags, "Rho", 0, (Planter, 5)));
        Keep(Larkmoor, Planter, 2);
        Keep(Thornwick, Planter, 3);
        var groups = Groups(Line(Planter, "Wall Planter", 5));
        Assert.Equal([(Thornwick, 3, 5), (Larkmoor, 2, 5)], groups.Select(g => (g.Rows[0].Holder, g.Rows[0].Pieces, g.Rows[0].Kept)));
    }

    [Fact]
    public void Kept_pieces_are_where_the_project_has_none_of_its_own()
    {
        // The project counts the two in the bags itself, so what the other one keeps is with Mira and in the storeroom.
        stocks.Add(Place("bags:1", StockPlace.Bags, "Rho", 0, (Planter, 2)));
        stocks.Add(Place("retainer:1", StockPlace.Retainer, "Mira", 1, (Planter, 3)));
        stocks.Add(Place("estate:1:storeroom", StockPlace.Storeroom, "Amberdome", 1, (Planter, 1)));
        Keep(Larkmoor, Planter, 4);
        var line = Line(Planter, "Wall Planter", 6);
        Assert.Equal((2, 4), (line.Have.Counted, line.Have.Reserved));
        Assert.Equal("With retainer Mira and in Amberdome's storeroom", Assert.Single(Assert.Single(Groups(line)).Rows).Where(Now));
    }

    [Fact]
    public void Pieces_in_the_homes_of_another_project_are_named_too()
    {
        stocks.Add(Place("estate:2:placed", StockPlace.PlacedIndoors, "Violet Rest", 1, (Planter, 2)));
        stocks.Add(Place("bags:1", StockPlace.Bags, "Rho", 0, (Planter, 1)));
        Keep(Larkmoor, Planter, 2);
        Assert.Equal("Placed in Violet Rest", Groups(Line(Planter, "Wall Planter", 3, everywhere: true))[0].Rows[0].Where(Now));
    }

    [Fact]
    public void Each_retainer_that_wasnt_opened_has_its_own_question()
    {
        stocks.Add(Place("retainer:1", StockPlace.Retainer, "Mira", 40, (Planter, 2), (Partition, 1)));
        stocks.Add(Place("retainer:2", StockPlace.Retainer, "Tobin", 19, (Planter, 3), (Lantern, 9)));

        // Six are needed, so all five would help, and two lanterns are enough.
        var rows = Assert.Single(Groups(Line(Planter, "Wall Planter", 6), Line(Lantern, "Lantern", 2), Line(Partition, "Partition", 4))).Rows;
        Assert.Equal(
            [("Wall Planter", 3, "With Tobin, last opened 19 days ago"), ("Lantern", 2, "With Tobin, last opened 19 days ago"), ("Wall Planter", 2, "With Mira, last opened 40 days ago"), ("Partition", 1, "With Mira, last opened 40 days ago")],
            rows.Select(r => (r.Name, r.Pieces, r.Where(Now, brief: true))));
    }

    [Fact]
    public void Two_lines_of_a_furnishing_ask_once()
    {
        stocks.Add(Place("bags:1", StockPlace.Bags, "Rho", 0, (Planter, 5)));
        Keep(Larkmoor, Planter, 5);
        var first = Line(Planter, "Wall Planter", 2);
        var row = Assert.Single(Assert.Single(Groups(first, Line(Planter, "Wall Planter", 3))).Rows);
        Assert.Equal((5, 5), (row.Pieces, row.Kept));
    }

    [Fact]
    public void What_the_player_says_can_be_taken_back()
    {
        var tobin = Place("retainer:2", StockPlace.Retainer, "Tobin", 19, (Partition, 2), (Planter, 1));
        tobin.Dyed = new() { [FurnishingInventory.DyedKey(Partition, 7)] = 1, [FurnishingInventory.DyedKey(Planter, 7)] = 1 };
        stocks.Add(tobin);

        var back = FurnishingInventory.Vouch(tobin, Partition);
        Assert.Empty(Groups(Line(Partition, "Partition", 2)));
        FurnishingInventory.Vouch(tobin, Partition)();
        Assert.Equal([Partition], tobin.Vouched);
        back();
        Assert.Null(tobin.Vouched);
        Assert.Equal(2, Groups(Line(Partition, "Partition", 2))[0].Pieces);

        back = FurnishingInventory.Forget(tobin, Partition);
        Assert.Equal((0, 1), (tobin.Items.GetValueOrDefault(Partition), tobin.Items[Planter]));
        Assert.Equal([FurnishingInventory.DyedKey(Planter, 7)], tobin.Dyed!.Keys);
        Assert.Equal(2, Line(Partition, "Partition", 2).Have.Missing);
        back();
        Assert.Equal((2, 2), (tobin.Items[Partition], tobin.Dyed!.Count));
    }
}
