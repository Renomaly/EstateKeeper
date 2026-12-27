using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>House Hunt's Plan: the gil goes to the goals in their order, and none of it counts twice.</summary>
public class SavingPlanTests
{
    private const ulong Kai = 1;
    private const ulong Rho = 2;
    private const ulong Ari = 3;

    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Current = Clock.CycleAt(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero));
    private static readonly DateTimeOffset Open = Current.EntryStartsAt.AddDays(2);
    private static readonly DateTimeOffset Drawn = Current.ResultsStartAt.AddHours(20);

    private static readonly TrackedCharacter[] Three =
    [
        new() { ContentId = Kai, Name = "Kai Vento", HomeWorldName = "Alpha", AccountTag = "Main" },
        new() { ContentId = Rho, Name = "Rho Tane", HomeWorldName = "Alpha", AccountTag = "Main" },
        new() { ContentId = Ari, Name = "Ari Solm", HomeWorldName = "Alpha", AccountTag = "Alt" },
    ];

    private static GilSnapshot Has(ulong who, long gil, long? retainers = null) => new() { CharacterId = who, Gil = gil, RetainerGil = retainers };

    private static Budget House(string name, PlotSize size, BuyerType buyer, long price, long permit = 0, ulong? one = null) => new()
    {
        Name = name,
        Size = size,
        Buyer = buyer,
        GoalGil = price,
        Lines = permit > 0 ? [new BudgetLine { Title = $"{size} construction permit", Amount = permit }] : [],
        Scope = one is null ? BudgetScope.Everyone : BudgetScope.Character,
        CharacterId = one ?? 0,
    };

    private static LotteryEntry Entry(ulong who, long deposit, EntryOutcome outcome = EntryOutcome.Entered, BuyerType buyer = BuyerType.FreeCompany, PlotSize size = PlotSize.Medium, int cyclesAgo = 0) => new()
    {
        CharacterId = who,
        World = "Alpha",
        District = ResidentialDistrict.Goblet,
        Ward = 9,
        Plot = 12,
        Size = size,
        Buyer = buyer,
        Deposit = deposit,
        Outcome = outcome,
        CycleStart = Clock.CycleAt(Current.EntryStartsAt - (cyclesAgo * (Current.EndsAt - Current.EntryStartsAt)) + TimeSpan.FromHours(1)).EntryStartsAt,
    };

    private static SavingPlan Plan(
        IReadOnlyList<Budget> goals,
        IReadOnlyList<GilSnapshot> gil,
        IReadOnlyList<LotteryEntry>? entries = null,
        long keep = 0,
        Func<Budget, long>? furnishing = null,
        IReadOnlyList<RelocationPlan>? moves = null,
        HuntBoard? board = null,
        DateTimeOffset? now = null) => SavingPlan.Build(new SavingSources
        {
            Now = now ?? Open,
            Goals = goals,
            Characters = Three,
            Entries = new EntryLedger([.. entries ?? []], Clock),
            Gil = gil,
            Moves = moves ?? [],
            Keep = keep,
            Furnishing = furnishing ?? (_ => 0),
            Board = board ?? HuntBoard.Empty,
        });

    private static HuntBoard BoardWith(IReadOnlyList<Budget> goals, LotteryEntry entry) => HuntBoard.Build(new HuntSources
    {
        Now = Clock.StateAt(Open),
        Goals = goals,
        Characters = Three,
        Entries = new EntryLedger([entry], Clock),
        Choices = new PlotChoices([]),
    });

    [Fact]
    public void AddsUpAsInTheApprovedPicture()
    {
        var old = Guid.NewGuid();
        var larger = House("A larger plot for the Free Company", PlotSize.Medium, BuyerType.FreeCompany, 16_000_000, permit: 1_000_000);
        larger.ReplacesEstateId = old;
        var small = House("A house for Ari", PlotSize.Small, BuyerType.Personal, 3_187_500, permit: 450_000);
        var cottage = House("A cottage for Wren", PlotSize.Small, BuyerType.Personal, 3_000_000, permit: 450_000);
        var entry = Entry(Rho, 16_000_000);
        var plan = Plan(
            [larger, small, cottage],
            [Has(Kai, 12_000_000, 3_500_000), Has(Rho, 6_100_000), Has(Ari, 2_400_000)],
            [entry],
            keep: 2_000_000,
            furnishing: g => g == larger ? 0 : 450_000,
            moves: [new RelocationPlan { EstateId = old, FromPrice = 3_300_000 }],
            board: BoardWith([larger, small, cottage], entry));

        Assert.Equal((20_500_000, 3_500_000, 2_000_000, 22_000_000), (plan.Carried, plan.OnRetainers, plan.Keep, plan.ToSpend));
        Assert.Equal([15_505_000, 4_087_500, 3_900_000], plan.Goals.Select(g => g.Cost.Total));
        Assert.Equal([GoalState.Ready, GoalState.Ready, GoalState.ToGo], plan.Goals.Select(g => g.State));
        Assert.Equal(2_407_500, plan.Goals[2].Have);
        Assert.Equal(1_492_500, plan.Goals[2].ToGo);
        Assert.Equal((2, true), (plan.Goals[2].Above, plan.Goals[2].AfterAllAbove));

        Assert.Equal(
            [
                "Needs 15.5M: a 16M plot, less 495,000 back for the old one",
                "Needs 4.1M: a 3.2M plot, 450,000 permit, 450,000 to furnish",
                "Needs 3.9M, and 2.4M is left after the two goals above",
            ],
            plan.Goals.Select(GoalWords.Note));
        Assert.Equal(["Ready", "Ready", "1.5M to go"], plan.Goals.Select(g => GoalWords.State(g).Words));
        Assert.Equal("Kai, Rho and Ari", GoalWords.Holders(plan.Purses));
        Assert.Equal("Rho's deposit, back if Rho loses", GoalWords.InDraw(plan.InDraw, Three, drawn: false));
    }

    [Fact]
    public void GilNeverCountsTwice()
    {
        // Goals sharing gil were once each measured against all of it (QA on PR 66 and 69).
        var first = House("First", PlotSize.Medium, BuyerType.FreeCompany, 16_000_000);
        var second = House("Second", PlotSize.Small, BuyerType.Personal, 3_000_000);
        var third = House("Third", PlotSize.Small, BuyerType.Personal, 3_000_000);
        var plan = Plan([first, second, third], [Has(Kai, 10_000_000), Has(Rho, 8_000_000, 500_000)]);
        Assert.Equal([16_000_000, 2_500_000, 0], plan.Goals.Select(g => g.Have));
        Assert.Equal([0, 500_000, 3_000_000], plan.Goals.Select(g => g.ToGo));
        Assert.Equal(plan.ToSpend, plan.Goals.Sum(g => g.Have));
        Assert.Equal("Needs 3M, and 2.5M is left after the goal above", GoalWords.Note(plan.Goals[1]));
        Assert.Equal("Needs 3M, and nothing is left after the two goals above", GoalWords.Note(plan.Goals[2]));
    }

    [Fact]
    public void AGoalLeavesTheNextOnesTheGilOnlyTheyCanUse()
    {
        // The house for Ari can only be paid out of Ari's gil, so the Free Company's plot takes the others' first.
        var fc = House("FC", PlotSize.Medium, BuyerType.FreeCompany, 16_000_000);
        var ari = House("Ari", PlotSize.Small, BuyerType.Personal, 3_000_000, one: Ari);
        var gil = new[] { Has(Ari, 4_000_000), Has(Kai, 10_000_000), Has(Rho, 6_000_000) };
        Assert.All(Plan([fc, ari], gil).Goals, g => Assert.Equal(GoalState.Ready, g.State));

        // What is kept back comes out of the gil that no goal needs.
        var alone = Plan([ari], gil, keep: 5_000_000);
        Assert.Equal((GoalState.Ready, 15_000_000), (alone.Goals[0].State, alone.ToSpend));
    }

    [Fact]
    public void TheNearestGoalDecidesWhoseGilIsLeftAlone()
    {
        // Kai's gil is for the second goal, Rho's for the third and the fourth. The second comes first.
        var first = House("First", PlotSize.Small, BuyerType.FreeCompany, 3_000_000);
        var kai = House("Kai", PlotSize.Small, BuyerType.Personal, 3_000_000, one: Kai);
        var rho = House("Rho", PlotSize.Small, BuyerType.Personal, 3_000_000, one: Rho);
        var again = House("Rho again", PlotSize.Small, BuyerType.Personal, 3_000_000, one: Rho);
        var plan = Plan([first, kai, rho, again], [Has(Kai, 3_000_000), Has(Rho, 3_000_000)]);
        Assert.Equal([3_000_000, 3_000_000, 0, 0], plan.Goals.Select(g => g.Have));
    }

    [Fact]
    public void GoalsForDifferentCharactersLeaveEachOtherAlone()
    {
        var kai = House("Kai", PlotSize.Small, BuyerType.Personal, 3_000_000, one: Kai);
        var ari = House("Ari", PlotSize.Small, BuyerType.Personal, 4_000_000, one: Ari);
        var plan = Plan([kai, ari], [Has(Kai, 9_000_000), Has(Ari, 2_400_000)]);
        Assert.Equal((0, 1_600_000), (plan.Goals[1].Above, plan.Goals[1].ToGo));
        Assert.Equal("Needs 4M, and Ari can spend 2.4M", GoalWords.Note(plan.Goals[1]));
        Assert.Equal("Needs 3M, and your gil hasn't been read yet", GoalWords.Note(Plan([House("Any", PlotSize.Small, BuyerType.Personal, 3_000_000)], []).Goals[0]));
        Assert.Equal("Needs 4M, and Ari's gil hasn't been read yet", GoalWords.Note(Plan([ari], [Has(Kai, 9_000_000)]).Goals[0]));
    }

    [Fact]
    public void RetainersCountOnlyForTheGoalsThatWantThem()
    {
        var with = House("With", PlotSize.Small, BuyerType.Personal, 3_000_000);
        var without = House("Without", PlotSize.Small, BuyerType.Personal, 3_000_000);
        without.IncludeRetainers = false;
        var gil = new[] { Has(Kai, 3_000_000, 3_000_000) };
        Assert.Equal([3_000_000, 3_000_000], Plan([with, without], gil).Goals.Select(g => g.Have));
        Assert.Equal([3_000_000, 3_000_000], Plan([without, with], gil).Goals.Select(g => g.Have));
        Assert.Equal([3_000_000, 0], Plan([without, House("Twin", PlotSize.Small, BuyerType.Personal, 3_000_000)], [Has(Kai, 3_000_000)]).Goals.Select(g => g.Have));
    }

    [Fact]
    public void ADepositInTheLotteryIsNotMissing()
    {
        // Rho put in all there was. Nothing is wrong, so it shouldn't say 16M to go.
        var goal = House("FC", PlotSize.Medium, BuyerType.FreeCompany, 16_000_000, permit: 1_000_000);
        var waiting = Plan([goal], [Has(Rho, 1_000_000)], [Entry(Rho, 16_000_000)]).Goals[0];
        Assert.Equal((GoalState.InDraw, 0, 16_000_000), (waiting.State, waiting.ToGo, waiting.InDraw));
        Assert.Equal(("In the lottery", "Needs 17M, and 16M of it is in the lottery"), (GoalWords.State(waiting).Words, GoalWords.Note(waiting)));
        Assert.Equal(NextStepKind.WaitForDraw, GoalNextStep.For(waiting, LotteryPhase.Entry));

        // It lost, so the deposit is at the placard.
        var back = Plan([goal], [Has(Rho, 1_000_000)], [Entry(Rho, 16_000_000, EntryOutcome.Lost)], now: Drawn);
        Assert.Equal((GoalState.ToCollect, 16_000_000), (back.Goals[0].State, back.Goals[0].ToCollect));
        Assert.Equal(("16M refund to collect", "Needs 17M, and 16M of it waits at the placard"), (GoalWords.State(back.Goals[0]).Words, GoalWords.Note(back.Goals[0])));
        Assert.Equal(NextStepKind.CollectRefunds, GoalNextStep.For(back.Goals[0], LotteryPhase.Results));
        Assert.Equal("Rho's deposit, until 29 Mar", GoalWords.ToCollect(back.ToCollect, Three, _ => new DateTimeOffset(2027, 3, 29, 0, 0, 0, TimeSpan.Zero), TimeZoneInfo.Utc));

        // Not enough even so.
        var short3 = Plan([goal], [Has(Rho, 200_000)], [Entry(Rho, 3_000_000, EntryOutcome.Lost)], now: Drawn).Goals[0];
        Assert.Equal(13_800_000, short3.ToGo);
        Assert.Equal(NextStepKind.SaveGil, GoalNextStep.For(short3, LotteryPhase.Results));
    }

    [Fact]
    public void ADepositCountsForTheGoalItWasPaidFor()
    {
        var small = House("Ari", PlotSize.Small, BuyerType.Personal, 3_000_000);
        var fc = House("FC", PlotSize.Medium, BuyerType.FreeCompany, 16_000_000);
        var entry = Entry(Rho, 16_000_000);
        var plan = Plan([small, fc], [], [entry], board: BoardWith([small, fc], entry));
        Assert.Equal([0, 16_000_000], plan.Goals.Select(g => g.InDraw));

        // Without the board's word it could be for either, so the first in line gets it.
        Assert.Equal([3_000_000, 13_000_000], Plan([small, fc], [], [entry]).Goals.Select(g => g.InDraw));
    }

    [Fact]
    public void AnOldEntryWithoutAResultCountsForNothing()
    {
        // The player may have collected it long ago, and then it would count twice.
        var goal = House("FC", PlotSize.Medium, BuyerType.FreeCompany, 16_000_000);
        var plan = Plan([goal], [], [Entry(Rho, 16_000_000, cyclesAgo: 2)]);
        Assert.Equal((16_000_000, 0), (plan.Goals[0].ToGo, plan.InDraw.Count));
    }

    [Fact]
    public void AWinPaysForThePlotAndTheRestIsStillNeeded()
    {
        var goal = House("FC", PlotSize.Medium, BuyerType.FreeCompany, 16_000_000, permit: 1_000_000);
        var won = Entry(Rho, 16_000_000, EntryOutcome.Won);
        var stand = Plan([goal], [Has(Rho, 3_000_000)], [won], furnishing: _ => 500_000, now: Drawn).Goals[0];
        Assert.Equal((GoalState.Won, 1_500_000, 0), (stand.State, stand.Cost.Total, stand.InDraw));
        Assert.Equal(("Won", "Rho won Goblet W9 P12. It still needs the 1M permit and 500,000 to furnish"), (GoalWords.State(stand).Words, GoalWords.Note(stand)));
        Assert.Equal(NextStepKind.FinishGoal, GoalNextStep.For(stand, LotteryPhase.Results));

        // The permit can still be missing.
        var poor = Plan([goal], [Has(Rho, 400_000)], [won], now: Drawn).Goals[0];
        Assert.Equal((GoalState.ToGo, "600,000 to go"), (poor.State, GoalWords.State(poor).Words));

        // Claimed, and the next lottery is open: the goal still has its house.
        goal.Progress = [new GoalProgressPoint { Day = Current.EntryStartsAt.AddDays(-30), Available = 1 }];
        won.Outcome = EntryOutcome.Claimed;
        Assert.Same(won, Plan([goal], [], [won], now: Current.EndsAt.AddDays(1)).Goals[0].Win);

        // Not claimed in time, or not for a plot like the goal's.
        won.Outcome = EntryOutcome.Won;
        Assert.Null(Plan([goal], [], [won], now: Current.EndsAt.AddDays(1)).Goals[0].Win);
        Assert.Null(Plan([goal], [], [Entry(Rho, 3_000_000, EntryOutcome.Claimed, size: PlotSize.Small)]).Goals[0].Win);
        Assert.Null(Plan([goal], [], [Entry(Rho, 16_000_000, EntryOutcome.Claimed, BuyerType.Personal)]).Goals[0].Win);
    }

    [Fact]
    public void AWonDepositIsInNeitherListAndAddsToNoTotal()
    {
        var goal = House("FC", PlotSize.Medium, BuyerType.FreeCompany, 16_000_000, permit: 1_000_000);
        var other = House("Other", PlotSize.Small, BuyerType.Personal, 3_000_000);
        var won = Entry(Rho, 16_000_000, EntryOutcome.Won);
        var plan = Plan([goal, other], [Has(Rho, 100_000)], [won], now: Drawn);
        Assert.Empty(plan.InDraw);
        Assert.Empty(plan.ToCollect);
        Assert.All(plan.Goals, g => Assert.Equal((0L, 0L), ((long)g.InDraw, (long)g.ToCollect)));
        var lost = Entry(Rho, 16_000_000, EntryOutcome.Lost);
        var after = Plan([goal, other], [Has(Rho, 100_000)], [lost], now: Drawn);
        Assert.Empty(after.InDraw);
        Assert.Equal(16_000_000, after.ToCollect.Sum(e => e.Deposit));
    }

    [Fact]
    public void AnOldWinIsNotForANewGoal()
    {
        var goal = House("Another", PlotSize.Medium, BuyerType.FreeCompany, 16_000_000);
        var before = Entry(Rho, 16_000_000, EntryOutcome.Claimed, cyclesAgo: 3);
        Assert.Null(Plan([goal], [], [before]).Goals[0].Win);
        goal.Progress = [new GoalProgressPoint { Day = Current.EntryStartsAt.AddDays(-5), Available = 1 }];
        Assert.Null(Plan([goal], [], [before]).Goals[0].Win);

        // One win reaches one goal.
        var twin = House("Twin", PlotSize.Medium, BuyerType.FreeCompany, 16_000_000);
        var plan = Plan([goal, twin], [], [Entry(Rho, 16_000_000, EntryOutcome.Claimed)], now: Drawn);
        Assert.Equal([false, true], plan.Goals.Select(g => g.Win is null));
    }

    [Fact]
    public void OnlyGoalsStillWantedTakeGil()
    {
        var paused = House("Paused", PlotSize.Medium, BuyerType.FreeCompany, 16_000_000);
        paused.Status = GoalStatus.Paused;
        var done = House("Done", PlotSize.Small, BuyerType.FreeCompany, 3_000_000);
        done.Status = GoalStatus.Completed;
        var active = House("Active", PlotSize.Small, BuyerType.Personal, 3_000_000);
        var plan = Plan([done, paused, active], [Has(Kai, 3_000_000)]);
        Assert.Equal([active, paused, done], plan.Goals.Select(g => g.Goal));
        Assert.Equal([GoalState.Ready, GoalState.Paused, GoalState.Done], plan.Goals.Select(g => g.State));
        Assert.Equal([0, 0], plan.Goals.Skip(1).Select(g => g.Have + g.ToGo));
        Assert.Equal(NextStepKind.None, GoalNextStep.For(plan.Goals[1], LotteryPhase.Entry));
        Assert.Equal("Needs a 16M plot", GoalWords.Note(plan.Goals[1]));
    }

    [Fact]
    public void SaysWhatThereIsToDo()
    {
        var goal = House("FC", PlotSize.Medium, BuyerType.FreeCompany, 16_000_000);
        var ready = Plan([goal], [Has(Kai, 20_000_000)]).Goals[0];
        Assert.Equal(NextStepKind.EnterNow, GoalNextStep.For(ready, LotteryPhase.Entry));
        Assert.Equal(NextStepKind.WaitForEntries, GoalNextStep.For(ready, LotteryPhase.Results));
        Assert.StartsWith("The gil is there. Entries close ", GoalWords.Advice(ready, Clock.StateAt(Open), TimeZoneInfo.Utc), StringComparison.Ordinal);
        Assert.StartsWith("The gil is there. Entries open ", GoalWords.Advice(ready, Clock.StateAt(Drawn), TimeZoneInfo.Utc), StringComparison.Ordinal);

        var room = HousingGoals.Create(null, BuyerType.Personal);
        var apartment = Plan([room], [Has(Kai, 20_000_000)]).Goals[0];
        Assert.Equal(NextStepKind.BuyApartment, GoalNextStep.For(apartment, LotteryPhase.Entry));
        Assert.Equal("Needs 500,000 for an apartment", GoalWords.Note(apartment));

        // Ten days ago there was 5M less.
        goal.Progress = [new GoalProgressPoint { Day = Open.AddDays(-10), Available = 5_000_000 }, new GoalProgressPoint { Day = Open, Available = 10_000_000 }];
        Assert.Equal("At the pace of your last 30 days, that takes about 12 days.", GoalWords.Advice(Plan([goal], [Has(Kai, 10_000_000)]).Goals[0], Clock.StateAt(Open), TimeZoneInfo.Utc));
    }

    [Theory]
    [InlineData(18_000_000, "Needs an 18M plot")]
    [InlineData(8_000_000, "Needs an 8M plot")]
    [InlineData(850_000, "Needs an 850,000 plot")]
    [InlineData(11_500_000, "Needs an 11.5M plot")]
    [InlineData(1_800_000, "Needs a 1.8M plot")]
    [InlineData(180_000_000, "Needs a 180M plot")]
    [InlineData(47_500_000, "Needs a 47.5M plot")]
    public void PutsTheRightArticleBeforeAPrice(long price, string words) =>
        Assert.Equal(words, GoalWords.Note(Plan([House("One", PlotSize.Medium, BuyerType.Personal, price)], [Has(Kai, 500_000_000)]).Goals[0]));

    [Theory]
    [InlineData(7, 2, LotteryPhase.Entry, "7 open plots fit this goal, and 2 more are expected next time.")]
    [InlineData(1, 1, LotteryPhase.Entry, "1 open plot fits this goal, and 1 more is expected next time.")]
    [InlineData(1, 0, LotteryPhase.Entry, "1 open plot fits this goal.")]
    [InlineData(0, 3, LotteryPhase.Entry, "No open plot fits this goal right now, and 3 are expected next time.")]
    [InlineData(0, 0, LotteryPhase.Entry, "No open plot fits this goal right now.")]
    [InlineData(0, 1, LotteryPhase.Results, "1 plot for this goal is expected in the next lottery.")]
    [InlineData(0, 12, LotteryPhase.Results, "12 plots for this goal are expected in the next lottery.")]
    [InlineData(0, 0, LotteryPhase.Results, "No plot that fits this goal is expected in the next lottery yet.")]
    public void CountsThePlotsForAGoal(int open, int expected, LotteryPhase phase, string words) =>
        Assert.Equal(words, GoalWords.Plots(open, expected, phase));

    [Fact]
    public void NamesTheCostsThePlayerAdded()
    {
        var goal = House("One", PlotSize.Small, BuyerType.Personal, 3_000_000, permit: 450_000);
        goal.Lines.Add(new BudgetLine { Title = "exterior walls", Amount = 300_000 });
        var gil = new[] { Has(Kai, 9_000_000) };
        Assert.Equal("Needs 3.8M: a 3M plot, 450,000 permit, 300,000 for exterior walls", GoalWords.Note(Plan([goal], gil).Goals[0]));
        goal.Lines.Add(new BudgetLine { Title = "a wedding", Amount = 1_000_000 });
        Assert.Equal("Needs 4.8M: a 3M plot, 450,000 permit, 1.3M in other costs", GoalWords.Note(Plan([goal], gil).Goals[0]));
    }

    [Fact]
    public void TheirOrderIsThePlayersOwn()
    {
        var a = House("A", PlotSize.Small, BuyerType.Personal, 1);
        var b = House("B", PlotSize.Small, BuyerType.Personal, 1);
        var paused = House("Paused", PlotSize.Small, BuyerType.Personal, 1);
        paused.Status = GoalStatus.Paused;
        var c = House("C", PlotSize.Small, BuyerType.Personal, 1);
        var goals = new List<Budget> { a, paused, b, c };
        c.Primary = true;
        Assert.Equal([c, a, b], HousingGoals.Active(goals));

        HousingGoals.Move(goals, a, up: true);
        Assert.Equal([a, c, b], HousingGoals.Active(goals));
        Assert.Equal([a, paused, c, b], goals);
        Assert.True(a.Primary && !c.Primary);
        Assert.False(HousingGoals.CanMove(goals, a, up: true));
        Assert.False(HousingGoals.CanMove(goals, b, up: false));
        Assert.False(HousingGoals.CanMove(goals, paused, up: true));
        HousingGoals.Move(goals, a, up: false);
        Assert.Equal([c, a, b], HousingGoals.Active(goals));
    }

    [Fact]
    public void AStepStaysAfterTheOneBeforeIt()
    {
        var large = House("Large", PlotSize.Large, BuyerType.FreeCompany, 1);
        var other = House("Other", PlotSize.Small, BuyerType.Personal, 1);
        var small = House("Small", PlotSize.Small, BuyerType.FreeCompany, 1);
        small.NextGoalId = large.Id;
        large.Primary = true;
        var goals = new List<Budget> { large, other, small };
        Assert.Equal([small, large, other], HousingGoals.Active(goals));
        Assert.False(HousingGoals.CanMove(goals, large, up: true));
        Assert.False(HousingGoals.CanMove(goals, small, up: false));
        HousingGoals.Move(goals, other, up: true);
        Assert.Equal([small, other, large], HousingGoals.Active(goals));

        // A ring of goals still lists each of them once.
        large.NextGoalId = small.Id;
        Assert.Equal(3, HousingGoals.Active(goals).Count);
    }
}
