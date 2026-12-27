using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Who enters for a goal and which plots there are for them, taken from the board.</summary>
public partial class OutlookTests
{
    // The board with a few plots, and the plan's table for its first goal.
    private static (HuntBoard Board, EntryTable Table) TableOf(HuntSources from, Budget goal, Func<LivePlot, PlotOutlook?>? outlook = null, Func<LivePlot, (int Entered, int Planned)>? members = null)
    {
        var board = HuntBoard.Build(from);
        outlook ??= p => from.Plots.FirstOrDefault(o => ReferenceEquals(o.Plot, p))?.Outlook;
        return (board, EntryTable.Of(from, board, goal, from.Plots.Select(o => o.Plot).Where(p => HousingGoals.Wants(goal, p)), p => EntryTable.OthersIn(outlook(p), atClose: true), members ?? (_ => (0, 0))));
    }

    [Fact]
    public void TheTableHasWhoEntersAndWhereTheyAreDownFor()
    {
        var goal = ForFc();
        var (a, b, c, wrong) = (FcPlot(12), FcPlot(14), FcPlot(16), FcPlot(18, PlotSize.Small, 3_000_000));
        var choices = new PlotChoices([]);
        choices.Choose(Kai, b, goal.Id, Current.EntryStartsAt, Moment);
        goal.Entering = new Dictionary<ulong, bool> { [Ari] = true };
        var gil = new List<GilSnapshot> { new() { CharacterId = Kai, Gil = 12_000_000, RetainerGil = 5_000_000 } };

        var (_, table) = TableOf(Sources([goal], [Entered(Rho, a)], [(a, 8), (b, 9), (c, 14), (wrong, 3)], choices, gil), goal);
        Assert.Equal(["Kai", "Rho", "Ari"], table.Entrants.Select(e => e.First));
        Assert.Equal([14, 12, null], table.Entrants.Select(e => e.At?.Plot.Plot));
        Assert.Equal([null, 12, null], table.Entrants.Select(e => e.Entered?.Plot.Plot));
        Assert.Equal([17_000_000, null, null], table.Entrants.Select(e => e.Gil));
        Assert.True(table.Several);

        // The small plot isn't for this goal.
        Assert.Equal([(12, 8.0), (14, 9.0), (16, 14.0)], table.Plots.Select(p => (p.Plot.Plot, Math.Round(p.Others, 6))));
        Assert.Contains(table.Entrants[0].Chosen, table.Plots);
    }

    [Fact]
    public void ThePlansChanceIsTheOneOnThisCycle()
    {
        var goal = ForFc();
        var (a, b) = (FcPlot(12), FcPlot(14));
        var choices = new PlotChoices([]);
        choices.Choose(Kai, b, goal.Id, Current.EntryStartsAt, Moment);

        // Each outlook counts the player's own entry on the plot, and one has another member's too.
        var outlooks = new Dictionary<int, PlotOutlook>
        {
            [12] = Synth(8) with { Yours = new YourEntries(1, 0, 1), ProjectedChance = 0.11 },
            [14] = Synth(9) with { Yours = new YourEntries(0, 2, 0), ProjectedChance = 0.17 },
        };
        var from = Sources([goal], [Entered(Rho, a)], [(a, 8), (b, 9)], choices);
        var (board, table) = TableOf(from, goal, p => outlooks[p.Plot], p => (0, p.Plot == 14 ? 1 : 0));
        var ways = EntryWays.Compare(table.Entrants, table.Plots, freeCompany: true);
        var together = HuntWords.Together(board.Groups[0], p => outlooks[p.Number].ProjectedChance);
        Assert.Equal(["Kai", "Rho", "A"], table.Entrants.Select(e => e.First));
        Assert.Equal(1, table.Members);
        Assert.Equal(together!.Value, ways.Single(w => w.Yours).Plan!.Win, 9);

        // By the entries so far instead, the same maths goes by the chance now.
        Assert.Equal(5, EntryTable.OthersIn(Synth(8), atClose: false)!.Value, 9);
        Assert.Null(EntryTable.OthersIn(null, atClose: true));
    }

    [Fact]
    public void OtherMembersAreThoseOnAPlotAndTheRest()
    {
        var goal = ForFc();
        goal.OtherMembers = 4;
        var (a, b) = (FcPlot(12), FcPlot(14));
        var (_, table) = TableOf(Sources([goal], plots: [(a, 8), (b, 9)]), goal, members: p => p.Plot == 12 ? (1, 1) : (0, 1));
        Assert.Equal(4, table.Members);
        Assert.Equal([12, null, null, null], table.Entrants.Where(e => e.IsMember).Select(e => e.Entered?.Plot.Plot));
        Assert.Equal([12, 12, 14, null], table.Entrants.Where(e => e.IsMember).Select(e => e.At?.Plot.Plot));

        // More on plots than the player said: those count.
        goal.OtherMembers = 1;
        Assert.Equal(3, TableOf(Sources([goal], plots: [(a, 8), (b, 9)]), goal, members: p => p.Plot == 12 ? (1, 1) : (0, 1)).Table.Members);

        // What a plan does with those who haven't entered.
        goal.OtherMembers = 4;
        var plan = LotteryStrategy.Evaluate([.. table.Entrants.Where(e => e.At is not null).Select(e => new StrategyAssignment(e, e.At!))], freeCompany: true);
        Assert.Equal([(12, 1), (14, 1)], EntryTable.MembersIn(plan).Select(m => (m.Key.Plot.Plot, m.Value)));

        // Nobody joins in for a house of one's own.
        var own = ForOne(Kai, PlotSize.Medium, 20_000_000);
        own.OtherMembers = 2;
        Assert.Equal(["Kai"], TableOf(Sources([own], plots: [(Open(20, PlotSize.Medium, 16_000_000), 8)]), own, members: _ => (0, 1)).Table.Entrants.Select(e => e.First));
    }

    [Fact]
    public void TheOnlyCharacterIsSuggestedForAGoalNobodyEntersFor()
    {
        var (first, added) = (ForOne(Kai, PlotSize.Medium, 20_000_000), ForFc());
        List<TrackedCharacter> alone = [.. Three().Where(c => c.ContentId == Kai)];
        var (large, medium) = (FcPlot(12), Open(20, PlotSize.Medium, 16_000_000));
        var gil = new List<GilSnapshot> { new() { CharacterId = Kai, Gil = 17_000_000 } };
        HuntSources From(params IEnumerable<TrackedCharacter> characters) =>
            Sources([first, added], plots: [(large, 8), (medium, 9)], gil: gil, characters: [.. characters]);

        // Kai already enters for the first goal, and the board leaves it that way.
        var (board, table) = TableOf(From(alone), added);
        Assert.Equal(first.Id, board.Groups.Single(g => g.Rows.Count > 0).Goal!.Id);
        Assert.Equal(Kai, table.Suggested!.ContentId);
        Assert.Equal((Kai, 17_000_000L, null), (table.Entrants.Single().Character!.ContentId, table.Entrants.Single().Gil!.Value, table.Entrants.Single().At));
        Assert.Null(added.Entering);
        Assert.Null(TableOf(From(alone), first).Table.Suggested);

        // Saving a plan moves Kai there, and then it's the first goal that nobody enters for.
        HuntBoard.SetEntering([first, added], added, Kai, enters: true);
        Assert.Null(TableOf(From(alone), added).Table.Suggested);
        Assert.Single(TableOf(From(alone), added).Table.Entrants);

        // Not when the player took them off the goal, and not when there are several to choose from.
        HuntBoard.SetEntering([first, added], added, Kai, enters: false);
        Assert.Empty(TableOf(From(alone), added).Table.Entrants);
        added.Entering = null;
        Assert.Empty(TableOf(From(Three()), added).Table.Entrants);
    }

    [Fact]
    public void ASuggestedCharacterHasNotEnteredElsewhere()
    {
        var (first, added) = (ForOne(Kai, PlotSize.Medium, 20_000_000), ForFc());
        List<TrackedCharacter> alone = [.. Three().Where(c => c.ContentId == Kai)];
        var medium = Open(20, PlotSize.Medium, 16_000_000);
        var (_, table) = TableOf(Sources([first, added], [Entered(Kai, medium, BuyerType.Personal)], [(FcPlot(12), 8), (medium, 9)], characters: alone), added);
        Assert.Null(table.Suggested);
        Assert.Empty(table.Entrants);
    }

    [Fact]
    public void APlotNobodyKnowsAnythingAboutHasNoChance()
    {
        var goal = ForFc();
        var gone = FcPlot(30);
        var (_, table) = TableOf(Sources([goal], [Entered(Rho, gone)], [(FcPlot(12), 8)]), goal);
        var at = table.Entrants.Single(e => e.First == "Rho").Entered!;
        Assert.Equal((30, 16_000_000L), (at.Plot.Plot, at.Plot.Price));
        Assert.InRange(LotteryStrategy.PlotChance(at.Others, 1), 0, 0.00001);
        Assert.Contains(at, table.Plots);
    }

    [Fact]
    public void AGoalThatHasBeenWonTakesNoMoreEntries()
    {
        var (fc, small) = (ForFc(), ForOne(Ari));
        fc.Progress = [new GoalProgressPoint { Day = Past(3).EntryStartsAt, Available = 1 }];
        var won = Entered(Rho, FcPlot(12), outcome: EntryOutcome.Claimed, cyclesAgo: 1);
        var hunt = Sources([fc, small], [won], [(FcPlot(14), 8), (Open(20), 9)]);
        var reached = GoalWins.Before(hunt.Now.Cycle.EntryStartsAt, hunt.Goals, hunt.Entries, hunt.Characters, hunt.Now.At);
        Assert.Equal([fc.Id], reached);

        Assert.Equal(2, HuntBoard.Build(hunt).Groups.Count);
        hunt = hunt with { Reached = reached };
        Assert.Equal([small.Id], HuntBoard.Build(hunt).Groups.Select(g => g.Goal!.Id));
        Assert.All(PlotEntrants.For(hunt, FcPlot(14), hunt.Now.Cycle.EntryStartsAt), o => Assert.Null(o.Goal));

        // A win of this lottery stays on the board, where it's celebrated.
        won.CycleStart = Current.EntryStartsAt;
        Assert.Empty(GoalWins.Before(hunt.Now.Cycle.EntryStartsAt, hunt.Goals, hunt.Entries, hunt.Characters, Night));
        Assert.Equal([fc.Id], GoalWins.Before(hunt.Now.Cycle.EndsAt, hunt.Goals, hunt.Entries, hunt.Characters, Night));
    }
}
