using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The five steps of a project: what needs review, what to get, fetch and place, and what's placed.</summary>
public class ProjectStepsTests
{
    private const uint Chair = 40;
    private const ulong Me = 1;
    private const ulong Alt = 2;
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Home = Guid.NewGuid();
    private static readonly Guid Project = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();

    private static readonly FurnishingStock Mira = Stock("retainer:1", StockPlace.Retainer, 3, daysAgo: 1);
    private static readonly FurnishingStock Tobin = Stock("retainer:2", StockPlace.Retainer, 5, daysAgo: 19);

    private static FurnishingStock Stock(string key, StockPlace place, int count, int daysAgo = 0, ulong character = Me, Guid? estate = null) => new()
    {
        Key = key,
        Place = place,
        Label = key,
        CharacterId = character,
        EstateId = estate,
        SeenAt = Now.AddDays(-daysAgo),
        Items = { [Chair] = count },
    };

    private static AvailabilityOptions Counting => new() { SureSince = Now - FurnishingInventory.SeenLately };

    private static ItemAvailability Have(int need, FurnishingStock[] stocks, DecorReservation[]? kept = null, AvailabilityOptions? options = null, Guid? project = null, Guid? home = null, UsedPieces[]? before = null, int inDoubt = 0, Func<Guid, Guid?>? homeOf = null) =>
        Availability.For(Chair, need, stocks, Me, project ?? Project, home, kept ?? [], options ?? Counting, 0, before, inDoubt, homeOf);

    private static DecorReservation Keeps(Guid project, int count) => new() { ProjectId = project, ItemId = Chair, Count = count };

    private static int[] Steps(ItemAvailability have) => [.. ProjectSteps.All.Select(have.At)];

    [Fact]
    public void Every_piece_is_at_exactly_one_step()
    {
        // Ten chairs: two stand in the home, one is in the bags, three are with Mira, five with Tobin, who nobody has
        // called for 19 days, and the last one is still to get.
        var have = Have(12, [Stock("home", StockPlace.PlacedIndoors, 2, estate: Home), Stock("bags", StockPlace.Bags, 1), Mira, Tobin], home: Home);
        Assert.Equal([5, 1, 3, 1, 2], Steps(have));
        Assert.Equal((1, 6, 5), (have.Missing, have.Counted, have.Unsure));
        Assert.False(have.Complete);

        // Nothing waits for an answer once there are enough without it.
        Assert.Equal([0, 0, 3, 1, 2], Steps(Have(6, [Stock("home", StockPlace.PlacedIndoors, 2, estate: Home), Stock("bags", StockPlace.Bags, 1), Mira, Tobin], home: Home)));
    }

    [Fact]
    public void The_steps_add_up_whatever_the_player_owns()
    {
        var random = new Random(24);
        for (var round = 0; round < 3000; round++)
        {
            FurnishingStock[] stocks =
            [
                .. Enumerable.Range(0, random.Next(7)).Select(i => random.Next(6) switch
                {
                    0 => Stock($"s{i}", StockPlace.PlacedIndoors, random.Next(1, 6), estate: random.Next(2) == 0 ? Home : Guid.NewGuid()),
                    1 => Stock($"s{i}", StockPlace.Storeroom, random.Next(1, 6), random.Next(30), estate: Home),
                    2 => Stock($"s{i}", StockPlace.Bags, random.Next(1, 6)),
                    3 => Stock($"s{i}", StockPlace.Bags, random.Next(1, 6), character: Alt),
                    4 => Stock($"s{i}", StockPlace.Retainer, random.Next(1, 6), random.Next(30), Alt),
                    _ => Stock($"s{i}", StockPlace.Retainer, random.Next(1, 6), random.Next(30)),
                }),
            ];
            DecorReservation[] kept = [.. Enumerable.Range(0, random.Next(4)).Select(_ => Keeps(random.Next(3) == 0 ? Project : random.Next(2) == 0 ? Other : Guid.NewGuid(), random.Next(1, 8)))];
            var options = Counting;
            (options.RetrievalCounts, options.PlacedElsewhereCounts, options.OtherCharactersCount, options.GetsOwn) = (random.Next(4) > 0, random.Next(2) == 0, random.Next(2) == 0, random.Next(4) == 0);
            var need = random.Next(12);
            var have = Have(need, stocks, kept, options, home: random.Next(3) == 0 ? null : Home, before: [.. stocks.Where(_ => random.Next(4) == 0).Select(s => new UsedPieces(random.Next(2) == 0 ? Other : Guid.NewGuid(), new Dictionary<string, int> { [s.Key] = random.Next(1, s.Items[Chair] + 1) }))], inDoubt: random.Next(3), homeOf: id => id == Other ? Home : null);
            foreach (var line in new[] { have, have.AtLeast(random.Next(14)), Availability.ForDye(need, random.Next(5), n => Have(n, stocks, kept, options, home: Home)) })
            {
                Assert.Equal(need, Steps(line).Sum());
                Assert.DoesNotContain(Steps(line), pieces => pieces < 0);
                Assert.Equal(line.At(ProjectStep.Acquire), line.Missing);
                Assert.InRange(line.Counted, 0, need);
                Assert.True(line.Typed >= 0 && line.Seen >= 0 && line.Unsure >= 0 && line.InDoubt >= 0 && line.Reserved >= 0);
            }

            // Every piece owned is counted for one project at most when both keep what they need.
            var theirs = Availability.For(Chair, need, stocks, Me, Other, Home, kept, options, homeOf: id => id == Other ? Home : null);
            Assert.True(theirs.Counted <= need);
        }
    }

    [Fact]
    public void A_trip_for_several_projects_uses_every_piece_once()
    {
        // The first project's five stand in its home, so the three in the bags are there for the second.
        FurnishingStock[] stocks = [Stock("home", StockPlace.PlacedIndoors, 5, estate: Home), Stock("bags", StockPlace.Bags, 3)];
        var first = Have(5, stocks, project: Other, home: Home);
        Assert.Equal([("home", 5)], first.Used.Select(u => (u.Key, u.Value)));
        Assert.Equal((3, 0), Got(Have(3, stocks, before: [new(Other, first.Used)])));

        // Of what both would use, the second gets what the first leaves.
        first = Have(7, stocks, project: Other, home: Home);
        Assert.Equal([("home", 5), ("bags", 2)], first.Used.Select(u => (u.Key, u.Value)));
        Assert.Equal((1, 2), Got(Have(3, stocks, before: [new(Other, first.Used)])));

        // What the player typed was seen nowhere, so it takes nothing from the second. A retainer that wasn't opened for
        // a while is where it's likely to be, when there is one.
        first = Have(9, stocks, project: Other).AtLeast(9);
        Assert.Equal((9, 6), (first.Counted, first.Typed));
        Assert.Equal((5, 0), Got(Have(5, stocks, home: Home, before: [new(Other, first.Used)])));
        first = Have(4, [Tobin], project: Other).AtLeast(3);
        Assert.Equal([("retainer:2", 3)], first.Used.Select(u => (u.Key, u.Value)));
        Assert.Equal((0, 2, 2), Told(Have(4, [Tobin], before: [new(Other, first.Used)])));
    }

    private static (int Counted, int Missing) Got(ItemAvailability have) => (have.Counted, have.Missing);

    [Fact]
    public void Kept_pieces_wait_for_a_choice_in_a_trip_for_both_projects_too()
    {
        // The other project keeps five of the eight. This one has the other three, and asks about the ones it lacks.
        FurnishingStock[] stocks = [Stock("bags", StockPlace.Bags, 8)];
        DecorReservation[] kept = [Keeps(Other, 5)];
        (int, int, int) All(ItemAvailability have) => (have.Counted, have.Reserved, have.Missing);
        var alone = Have(6, stocks, kept);
        Assert.Equal((3, 3, 0), All(alone));

        // Whichever of them comes first in the trip, both count the same as alone.
        var theirs = Have(5, stocks, kept, project: Other);
        Assert.Equal((3, 3, 0), All(Have(6, stocks, kept, before: [new(Other, theirs.Used)])));
        Assert.Equal((5, 0, 0), All(Have(5, stocks, kept, project: Other, before: [new(Project, alone.Used)])));

        // What stands in the other project's home is no use here, kept or not.
        stocks = [Stock("home", StockPlace.PlacedIndoors, 5, estate: Home), Stock("bags", StockPlace.Bags, 2)];
        theirs = Have(5, stocks, kept, project: Other, home: Home);
        Assert.Equal((2, 0, 4), All(Have(6, stocks, kept, homeOf: id => id == Other ? Home : null)));
        Assert.Equal((2, 0, 4), All(Have(6, stocks, kept, before: [new(Other, theirs.Used)], homeOf: id => id == Other ? Home : null)));
    }

    [Fact]
    public void No_place_gives_more_than_it_holds_to_the_lists_of_a_trip()
    {
        var random = new Random(25);
        for (var i = 0; i < 2_000; i++)
        {
            FurnishingStock[] stocks =
            [
                Stock("home", StockPlace.PlacedIndoors, random.Next(1, 6), estate: Home),
                Stock("room", StockPlace.Storeroom, random.Next(1, 6), estate: Home),
                Stock("bags", StockPlace.Bags, random.Next(1, 6)),
                Stock("retainer:1", StockPlace.Retainer, random.Next(1, 6), random.Next(30)),
            ];
            Guid[] projects = [Project, Other, Guid.NewGuid()];
            DecorReservation[] kept = [.. projects.Where(_ => random.Next(3) == 0).Select(p => Keeps(p, random.Next(1, 8)))];
            var before = new List<UsedPieces>();
            foreach (var project in projects)
            {
                var have = Have(random.Next(10), stocks, kept, project: project, home: random.Next(2) == 0 ? Home : null, before: [.. before]).AtLeast(random.Next(4));
                Assert.InRange(have.Used.Values.Sum(), have.Seen, have.Counted);
                before.Add(new(project, have.Used));
            }

            Assert.All(stocks, s => Assert.InRange(before.Sum(b => b.Pieces.GetValueOrDefault(s.Key)), 0, s.Items[Chair]));
        }
    }

    [Fact]
    public void A_retainer_nobody_called_for_two_weeks_waits_for_the_players_word()
    {
        var tobin = Stock("retainer:2", StockPlace.Retainer, 5, daysAgo: 19);
        Assert.Equal((0, 4, 0), Told(Have(4, [tobin])));

        // "I have them" counts them until the retainer is opened again.
        FurnishingInventory.Vouch(tobin, Chair);
        FurnishingInventory.Vouch(tobin, Chair);
        Assert.Single(tobin.Vouched!);
        Assert.Equal((4, 0, 0), Told(Have(4, [tobin])));
        Assert.Equal(4, Have(4, [tobin]).At(ProjectStep.Retrieve));

        var stocks = new List<FurnishingStock> { tobin };
        Assert.True(FurnishingInventory.Record(stocks, Stock("retainer:2", StockPlace.Retainer, 5)));
        Assert.Null(tobin.Vouched);
        Assert.False(FurnishingInventory.Record(stocks, Stock("retainer:2", StockPlace.Retainer, 5)));
        Assert.Equal((4, 0, 0), Told(Have(4, [tobin])));

        // Nobody else can empty a storeroom or a character's bags, so those count however long ago they were seen. So does
        // everything when nothing is asked, as on a Shopping list.
        Assert.Equal((4, 0, 0), Told(Have(4, [Stock("room", StockPlace.Storeroom, 5, daysAgo: 40, estate: Home)])));
        Assert.Equal((4, 0, 0), Told(Have(4, [Tobin], options: new AvailabilityOptions())));
    }

    private static (int Counted, int Unsure, int Missing) Told(ItemAvailability have) => (have.Counted, have.Unsure, have.Missing);

    [Fact]
    public void Pieces_another_project_keeps_wait_for_a_choice()
    {
        var stocks = new[] { Stock("bags", StockPlace.Bags, 6) };
        var kept = new List<DecorReservation> { Keeps(Other, 6) };
        List<ItemOverride> mine = [], theirs = [];
        ItemAvailability Here() => Have(4, stocks, [.. kept], new AvailabilityOptions { GetsOwn = ItemChoices.Of(mine, Chair)?.GetsOwn == true });
        ItemAvailability There() => Have(6, stocks, [.. kept], new AvailabilityOptions { GetsOwn = ItemChoices.Of(theirs, Chair)?.GetsOwn == true }, Other);
        Assert.Equal((4, 0, 0), (Here().Reserved, Here().Counted, Here().Missing));
        Assert.Equal([(Other, 4)], Reservations.Holders(kept, Project, Chair, 4));

        // "Get more": they stay where they are, and this project gets its own.
        ItemChoices.Change(mine, Chair, c => c.GetsOwn = true);
        Assert.Equal((0, 0, 4), (Here().Reserved, Here().Counted, Here().Missing));
        Assert.Equal(6, There().Counted);

        // "Use them here": they move, and the other project lists them as missing again.
        Reservations.Move(kept, Chair, Other, theirs, Project, mine, 4, 4);
        Assert.Equal((0, 4, 0), (Here().Reserved, Here().Counted, Here().Missing));
        Assert.Equal((0, 2, 4), (There().Reserved, There().Counted, There().Missing));
        Assert.Empty(mine);
        Assert.True(Assert.Single(theirs).GetsOwn);
    }

    [Fact]
    public void Moving_pieces_never_leaves_both_projects_counting_them()
    {
        // This project needs ten and the other one four, with ten owned: six were free, and the last four move here too.
        var stocks = new[] { Stock("bags", StockPlace.Bags, 10) };
        var kept = new List<DecorReservation> { Keeps(Other, 4) };
        Assert.Equal((6, 4), (Have(10, stocks, [.. kept]).Counted, Have(10, stocks, [.. kept]).Reserved));

        Reservations.Move(kept, Chair, Other, [], Project, [], 4, 10);
        Assert.Equal((Project, 10), (Assert.Single(kept).ProjectId, kept[0].Count));
        Assert.Equal(10, Have(10, stocks, [.. kept]).Counted);
        Assert.Equal((0, 4), (Have(4, stocks, [.. kept], project: Other).Counted, Have(4, stocks, [.. kept], project: Other).Reserved));
    }

    [Fact]
    public void The_project_that_kept_them_first_has_them()
    {
        var stocks = new[] { Stock("bags", StockPlace.Bags, 6) };
        DecorReservation[] kept = [Keeps(Other, 6), Keeps(Project, 4)];
        Assert.Equal(6, Have(6, stocks, kept, project: Other).Counted);
        Assert.Equal((0, 4), (Have(4, stocks, kept).Counted, Have(4, stocks, kept).Reserved));

        // Four more turn up, and both have what they keep.
        stocks = [Stock("bags", StockPlace.Bags, 10)];
        Assert.Equal(6, Have(6, stocks, kept, project: Other).Counted);
        Assert.Equal(4, Have(4, stocks, kept).Counted);
    }

    [Fact]
    public void Pieces_that_stand_in_a_projects_home_dont_hold_back_others()
    {
        // The other project keeps six, and all six stand in its own home. The four in the bags are free.
        var theirs = Guid.NewGuid();
        var stocks = new[] { Stock("theirs", StockPlace.PlacedIndoors, 6, estate: theirs), Stock("bags", StockPlace.Bags, 4) };
        var here = Have(4, stocks, [Keeps(Other, 6)], home: Home, homeOf: id => id == Other ? theirs : null);
        Assert.Equal((4, 0), (here.Counted, here.Reserved));

        // Two projects for one home don't both count the same placed pieces when one keeps them.
        var room = new[] { Stock("home", StockPlace.PlacedIndoors, 6, estate: Home) };
        Assert.Equal(4, Have(4, room, home: Home).Counted);
        Assert.Equal((0, 4), (Have(4, room, [Keeps(Other, 6)], home: Home, homeOf: _ => Home).Counted, Have(4, room, [Keeps(Other, 6)], home: Home, homeOf: _ => Home).Reserved));
    }

    [Fact]
    public void Keeping_follows_what_the_project_needs()
    {
        List<DecorReservation> kept = [];
        Reservations.Follow(kept, Project, Chair, 3);
        Assert.Empty(kept);
        Reservations.Keep(kept, Project, Chair, 3);
        Reservations.Follow(kept, Project, Chair, 5);
        Assert.Equal(5, Reservations.Of(kept, Project, Chair));
        Reservations.Keep(kept, Project, Chair, 0);
        Assert.Empty(kept);

        // The furnishings that are in no project can keep some too.
        Reservations.Keep(kept, null, Chair, 2);
        Assert.Equal((2, 0), (Reservations.Of(kept, null, Chair), Reservations.Of(kept, Project, Chair)));
        Assert.Equal(2, Availability.For(Chair, 2, [Stock("bags", StockPlace.Bags, 2)], Me, null, null, kept, Counting).Counted);
        Assert.Equal([(Guid.Empty, 2)], Reservations.Holders(kept, Project, Chair, 5));
    }

    [Fact]
    public void What_the_player_typed_settles_the_unsure_pieces_first()
    {
        // Three with Tobin nobody has seen lately, one kept for another project. "I have two" takes their word for two of
        // Tobin's, and one of each is left to ask about.
        var have = Have(4, [Stock("retainer:2", StockPlace.Retainer, 3, daysAgo: 19), Stock("bags", StockPlace.Bags, 1)], [Keeps(Other, 1)]);
        Assert.Equal((1, 3, 0), Told(have) with { Unsure = have.Unsure + have.Reserved });
        var said = have.AtLeast(2);
        Assert.Equal((2, 1), (said.Counted, said.Typed));
        Assert.Equal(4, said.Counted + said.ToReview + said.Missing);
        Assert.Equal((4, 0, 0), Told(have.AtLeast(9)));
    }

    [Fact]
    public void A_run_that_stopped_leaves_its_last_purchase_in_doubt()
    {
        var ledger = new RunLedger { ProjectId = Project, Limit = 1_000_000 };
        Assert.True(ledger.Send(ledger.Plan(Chair, "Chair", "Siren", true, 3, 900, Now)!, 0, 50_000, Now));
        Assert.Equal(0, ledger.InDoubt(Project, Chair));
        ledger.Recover(Now);
        Assert.Equal((3, 0, 0), (ledger.InDoubt(Project, Chair), ledger.InDoubt(null, Chair), ledger.InDoubt(Project, 41)));

        // Those pieces aren't bought again until the player has said whether they're there.
        var have = Have(4, [], inDoubt: ledger.InDoubt(Project, Chair));
        Assert.Equal((3, 1), (have.InDoubt, have.Missing));
        ledger.Resolve(ledger.Entries[0], false, Now);
        Assert.Equal(0, ledger.InDoubt(Project, Chair));
    }

    [Fact]
    public void A_run_for_several_lists_fills_the_first_one_first()
    {
        var ledger = new RunLedger { Limit = 1_000_000, Lists = [new() { ProjectId = Project }, new() { ProjectId = null }], Shares = [new(Project, Chair, 3), new(null, Chair, 4)] };
        Assert.True(ledger.Send(ledger.Plan(Chair, "Chair", "Siren", true, 2, 600, Now)!, 0, 50_000, Now));
        ledger.Observe(ledger.Entries[0], 2, 49_400, false, Now);
        Assert.True(ledger.Send(ledger.Plan(Chair, "Chair", "Siren", true, 3, 900, Now)!, 2, 49_400, Now));
        ledger.Recover(Now);
        Assert.Equal((1, 2), (ledger.InDoubt(Project, Chair), ledger.InDoubt(null, Chair)));
    }

    [Fact]
    public void Nothing_that_needs_review_is_bought()
    {
        var have = Have(6, [Stock("bags", StockPlace.Bags, 2), Tobin], [Keeps(Other, 2)]);
        var line = new AcquisitionLine(Chair, "Chair", have, [Fulfilment.Of(SourceKind.Market, have.Missing, 500, "Siren")], null);
        var b = ProjectBreakdown.Of([(line, false)]);
        Assert.Equal(b.Required, ProjectSteps.All.Sum(b.At));
        Assert.Equal(have.Missing, b.Market.Pieces);
        Assert.Equal(b.At(ProjectStep.Review), have.ToReview);
        Assert.Equal(ChecklistStatus.PartiallyOwned, ProjectBreakdown.StatusOf(Have(5, [Stock("bags", StockPlace.Bags, 2), Tobin])));
    }

    [Fact]
    public void The_steps_in_words()
    {
        Assert.Equal(["Needs review", "To acquire", "To retrieve", "Ready to place", "Placed"], ProjectSteps.All.Select(s => ProjectSteps.Name(s)));
        Assert.Equal(["Review", "To acquire", "To retrieve", "Ready", "Placed"], ProjectSteps.All.Select(s => ProjectSteps.Name(s, brief: true)));

        var project = new ProjectBreakdown { Required = 1_268, Reserved = 6, Unsure = 5, Missing = 88, ToBuy = 63, ToCraft = 22, Ready = 31, Placed = 1_144 };
        string Note(ProjectStep step, bool home = true) => ProjectSteps.Note(step, project, ["Mira", "Tobin", "storeroom"], home);
        Assert.Equal("6 reserved, 5 unsure", Note(ProjectStep.Review));
        Assert.Equal("63 to buy, 22 to craft, 3 other", Note(ProjectStep.Acquire));
        Assert.Equal("Mira, Tobin, storeroom", Note(ProjectStep.Retrieve));
        Assert.Equal(("in your bags", "waiting for a home"), (Note(ProjectStep.Ready), Note(ProjectStep.Ready, home: false)));
        Assert.Equal("you have them", ProjectSteps.Note(ProjectStep.Ready, new ProjectBreakdown { Required = 5, Ready = 2, ReadySeen = false }, [], home: true));
        Assert.Equal("of 1,268", Note(ProjectStep.Placed));
        Assert.Equal("Placed: 1,144 of 1,268", ProjectSteps.Hint(ProjectStep.Placed, project, Note(ProjectStep.Placed)));
        Assert.Equal("To acquire: 63 to buy, 22 to craft, 3 other", ProjectSteps.Hint(ProjectStep.Acquire, project, Note(ProjectStep.Acquire)));
        Assert.Equal("Mira, Tobin and 2 more", ProjectSteps.Holders(["Mira", "Tobin", "storeroom", "Rho"]));
    }

    [Fact]
    public void A_project_opens_on_what_there_is_to_get()
    {
        var project = new ProjectBreakdown { Required = 10, Reserved = 2, Missing = 3, Ready = 5 };
        Assert.Equal([ProjectStep.Review, ProjectStep.Acquire, ProjectStep.Ready], ProjectSteps.Shown(project, home: false));
        Assert.Equal([ProjectStep.Review, ProjectStep.Acquire, ProjectStep.Ready, ProjectStep.Placed], ProjectSteps.Shown(project, home: true));
        Assert.Equal(ProjectStep.Acquire, ProjectSteps.Open(project, true, null));
        Assert.Equal(ProjectStep.Ready, ProjectSteps.Open(project, true, ProjectStep.Ready));

        // The step that was open is left when nothing is there any more.
        Assert.Equal(ProjectStep.Review, ProjectSteps.Open(project with { Missing = 0 }, true, ProjectStep.Acquire));
        Assert.Equal(ProjectStep.Placed, ProjectSteps.Open(new ProjectBreakdown { Required = 4, Placed = 4 }, true, ProjectStep.Ready));
        Assert.Equal(ProjectStep.Acquire, ProjectSteps.Open(new ProjectBreakdown(), false, null));

        // Nothing in it yet: where furnishings are added, also for a project that has a home.
        Assert.Equal(ProjectStep.Acquire, ProjectSteps.Open(new ProjectBreakdown(), true, null));
        Assert.Equal(ProjectStep.Acquire, ProjectSteps.Open(new ProjectBreakdown(), true, ProjectStep.Placed));

        // The player just said they have the last missing piece, in the row that's still open.
        Assert.Equal(ProjectStep.Acquire, ProjectSteps.Open(project with { Missing = 0 }, true, ProjectStep.Acquire, held: ProjectStep.Acquire));
        Assert.Equal(ProjectStep.Review, ProjectSteps.Open(project with { Missing = 0 }, true, ProjectStep.Acquire));
    }

    [Fact]
    public void Crafting_costs_what_its_cheapest_materials_cost()
    {
        // A table takes 3 lumber and 1 shard. Lumber is sold for 500, or made from 3 logs at 100, two at a time.
        var recipes = new Dictionary<uint, CraftRecipe>
        {
            [Chair] = new(1, Chair, 1, "CRP", 50, [(2, 3), (3, 1)]),
            [2] = new(2, 2, 2, "CRP", 48, [(4, 3)]),
            [5] = new(5, 5, 1, "CRP", 1, [(5, 1)]),
        };
        var prices = new Dictionary<uint, long> { [2] = 500, [3] = 10, [4] = 100 };
        long? Cost(uint item) => CraftingMaterials.CostOfOne(item, recipes.GetValueOrDefault, id => prices.TryGetValue(id, out var p) ? p : null);
        Assert.Equal((3 * 150) + 10, Cost(Chair));

        // Bought lumber is cheaper than making it, and without a price for a material there's no cost.
        prices[2] = 120;
        Assert.Equal((3 * 120) + 10, Cost(Chair));
        prices.Remove(3);
        Assert.Null(Cost(Chair));
        Assert.Null(Cost(3));
        Assert.Null(Cost(5));

        var line = Acquisition.PlanItem(Chair, "Table", Have(4, []), new ItemSourceInfo(null, string.Empty, true, "CRP 50", null) { CraftPrice = 460 }, new PriceBook(),
            new AcquisitionOptions { Overrides = { [Chair] = new ItemOverride { ItemId = Chair, ForceSource = SourceKind.Craft } } }, Now);
        Assert.Equal((1_840, 0), (line.CraftCost, line.Cost));
        Assert.Equal((1_840, 0), (ProjectBreakdown.Of([(line, false)]).CraftCost, ProjectBreakdown.Of([(line, false)]).Cost));
    }

    [Fact]
    public void Choices_that_say_nothing_arent_kept()
    {
        List<ItemOverride> choices = [];
        ItemChoices.Change(choices, Chair, c => c.ForceSource = SourceKind.Craft);
        ItemChoices.Change(choices, Chair, c => c.GetsOwn = true);
        Assert.Single(choices);
        ItemChoices.Change(choices, Chair, c => c.ForceSource = null);
        Assert.Single(choices);
        ItemChoices.Change(choices, Chair, c => c.GetsOwn = false);
        Assert.Empty(choices);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_deleted_project_lets_go_of_what_it_kept(bool keepItems)
    {
        var gone = new DecorProject();
        var other = new DecorProject();
        List<DecorReservation> kept = [new() { ProjectId = gone.Id, ItemId = 1, Count = 2 }, new() { ProjectId = other.Id, ItemId = 1, Count = 1 }];
        List<WishlistItem> lines = [new() { ItemId = 1, ProjectId = gone.Id, Quantity = 2 }];

        DecorProjects.Delete([gone, other], lines, kept, gone, keepItems);

        Assert.Equal(other.Id, Assert.Single(kept).ProjectId);
        Assert.Equal(keepItems ? 1 : 0, lines.Count);
    }
}
