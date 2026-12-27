using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>House Hunt's first page: who enters for which goal, where, and what is left to do once results are out.</summary>
public partial class OutlookTests
{
    private const ulong Kai = 1;
    private const ulong Rho = 2;
    private const ulong Ari = 3;

    private static DateTimeOffset Night => Current.ResultsStartAt.AddHours(20);

    private static List<TrackedCharacter> Three() =>
    [
        new() { ContentId = Kai, Name = "Kai Vento", HomeWorldName = "Alpha" },
        new() { ContentId = Rho, Name = "Rho Tane", HomeWorldName = "Alpha" },
        new() { ContentId = Ari, Name = "Ari Solm", HomeWorldName = "Alpha" },
    ];

    private static Budget ForFc(PlotSize size = PlotSize.Medium) => Goal("A larger plot", size, BuyerType.FreeCompany, gil: 20_000_000);

    private static Budget ForOne(ulong who, PlotSize size = PlotSize.Small, long gil = 4_000_000)
    {
        var goal = Goal("A first house", size, gil: gil);
        goal.Scope = BudgetScope.Character;
        goal.CharacterId = who;
        return goal;
    }

    private static LotteryEntry Entered(ulong who, LivePlot plot, BuyerType buyer = BuyerType.FreeCompany, EntryOutcome outcome = EntryOutcome.Entered, int cyclesAgo = 0, int? number = null) => new()
    {
        CharacterId = who,
        World = plot.World,
        District = plot.District,
        Ward = plot.Ward,
        Plot = plot.Plot,
        Size = plot.Size,
        Buyer = buyer,
        Deposit = plot.Price,
        CycleStart = Past(cyclesAgo).EntryStartsAt,
        Outcome = outcome,
        LotteryNumber = number,
    };

    private static LivePlot FcPlot(int plot, PlotSize size = PlotSize.Medium, long price = 16_000_000) => Open(plot, size, price, personal: false, fc: true);

    private static HuntSources Sources(
        IEnumerable<Budget> goals,
        IEnumerable<LotteryEntry>? entries = null,
        IEnumerable<(LivePlot Plot, int Likely)>? plots = null,
        PlotChoices? choices = null,
        IEnumerable<GilSnapshot>? gil = null,
        IEnumerable<Estate>? homes = null,
        IReadOnlyList<TrackedCharacter>? characters = null,
        DateTimeOffset? now = null,
        ulong playing = Kai)
    {
        var profile = Profile();
        var market = (plots ?? []).ToList();
        return new HuntSources
        {
            Now = Clock.StateAt(now ?? Moment),
            Goals = [.. goals],
            Characters = characters ?? Three(),
            Entries = new EntryLedger([.. entries ?? []], Clock),
            Choices = choices ?? new PlotChoices([]),
            Homes = [.. homes ?? []],
            Plots = [.. market.Select(p => Opportunities.Describe(p.Plot, Synth(p.Likely), null, 0, profile))],
            Gil = [.. gil ?? []],
            Find = (world, district, ward, plot) => market.Select(p => p.Plot).FirstOrDefault(p => p.World == world && p.District == district && p.Ward == ward && p.Plot == plot),
            Playing = playing,
        };
    }

    [Fact]
    public void EveryGoalStandsBesideTheOthersWithItsOwnCharacters()
    {
        var fc = ForFc();
        var small = ForOne(Ari);
        var board = HuntBoard.Build(Sources(
            [fc, small],
            [Entered(Rho, FcPlot(12), number: 4)],
            [(FcPlot(12), 8), (FcPlot(13), 20), (Open(30, PlotSize.Small, 3_200_000), 5)]));

        Assert.Equal([fc.Id, small.Id], board.Groups.Select(g => g.Goal!.Id));
        Assert.Equal([Kai, Rho], board.Groups[0].Rows.Select(r => r.CharacterId));
        Assert.Equal([HuntStep.NoPlot, HuntStep.Entered], board.Groups[0].Rows.Select(r => r.Step));
        var ari = Assert.Single(board.Groups[1].Rows);
        Assert.Equal((Ari, 30, true), (ari.CharacterId, ari.Plot!.Number, ari.Suggested));
        Assert.Empty(board.Earlier);
    }

    [Fact]
    public void ACharacterStandsOnTheBoardOnlyOnce()
    {
        // Kai fits both goals, and the game lets a character enter once in a lottery.
        var board = HuntBoard.Build(Sources([ForFc(), Goal("A house for anyone")], plots: [(FcPlot(12), 8), (Open(20), 8)]));
        Assert.Equal([Kai], board.Rows.Select(r => r.CharacterId));
        Assert.Empty(board.Groups[1].Rows);
        Assert.Contains(board.Groups[1].Others, c => c.ContentId == Rho);
    }

    [Fact]
    public void TheNextCharacterIsSentWhereItHelpsMost()
    {
        // Two plots are as good as each other. Once Rho has entered on one, another entry there adds less than a first on the other.
        var goal = ForFc();
        var plots = new[] { (FcPlot(12), 4), (FcPlot(13), 4), (FcPlot(14), 60) };
        var alone = HuntBoard.Build(Sources([goal], plots: plots));
        Assert.Equal(12, alone.Groups[0].Rows[0].Plot!.Number);

        var after = HuntBoard.Build(Sources([goal], [Entered(Rho, FcPlot(12))], plots));
        Assert.Equal(13, after.Groups[0].Rows.Single(r => r.CharacterId == Kai).Plot!.Number);
    }

    [Fact]
    public void AChosenPlotStaysWithItsGoalAndIsNoLongerAnIdea()
    {
        var goal = ForFc();
        var choices = new PlotChoices([]);
        choices.Choose(Kai, FcPlot(14), goal.Id, Current.EntryStartsAt, Moment);
        var row = HuntBoard.Build(Sources([goal], plots: [(FcPlot(12), 4), (FcPlot(14), 9)], choices: choices)).Rows.Single();

        Assert.Equal((HuntStep.ToEnter, 14, false), (row.Step, row.Plot!.Number, row.Suggested));
        Assert.Equal(("not entered yet, playing now", Tone.Plain), HuntWords.Status(row).Say());

        // A second pick replaces the first, and a pick for the next lottery stands beside it.
        choices.Choose(Kai, FcPlot(12), goal.Id, Current.EntryStartsAt, Moment);
        choices.Choose(Kai, FcPlot(13), goal.Id, Current.EndsAt, Moment);
        Assert.Equal(12, Assert.Single(choices.In(Current.EntryStartsAt)).Plot);
        Assert.True(choices.DropBefore(Current.EndsAt));
        Assert.Equal(13, choices.Of(Kai, Current.EndsAt)!.Plot);
    }

    [Fact]
    public void AChosenPlotThatIsGoneKeepsItsAddress()
    {
        var goal = ForFc();
        var choices = new PlotChoices([]);
        choices.Choose(Kai, FcPlot(14), goal.Id, Current.EntryStartsAt, Moment);
        var row = HuntBoard.Build(Sources([goal], choices: choices)).Rows.Single();
        Assert.Equal("Mist, Ward 1, Plot 14", row.Plot!.Address);
        Assert.Null(row.Plot.Live);
        Assert.Equal(("needs another plot", Tone.Attention), HuntWords.Status(row).Say());
    }

    [Fact]
    public void ThePlotsToPickFromLeaveOutTheCharactersOwnChoice()
    {
        // Kai's own choice doesn't make its plot look busier to Kai, and an entry of someone else's does.
        var goal = ForFc();
        var choices = new PlotChoices([]);
        choices.Choose(Kai, FcPlot(12), goal.Id, Current.EntryStartsAt, Moment);
        var plots = new[] { (FcPlot(12), 4), (FcPlot(13), 4), (FcPlot(14), 60), (Open(20), 1) };
        var alone = Sources([goal], plots: plots, choices: choices);
        Assert.Equal([12, 13, 14], HuntBoard.Build(alone).PlotsFor(alone, goal, Kai).Select(p => p.Number));

        var shared = Sources([goal], [Entered(Rho, FcPlot(12))], plots, choices);
        Assert.Equal([13, 12, 14], HuntBoard.Build(shared).PlotsFor(shared, goal, Kai).Select(p => p.Number));

        // Without a goal it's any house of their own. Nobody has plots to pick from when they aren't known.
        Assert.Equal([20], HuntBoard.Build(alone).PlotsFor(alone, null, Kai).Select(p => p.Number));
        Assert.Empty(HuntBoard.Build(alone).PlotsFor(alone, goal, 99));
    }

    [Fact]
    public void TheBestPlotIsTheOneWithTheBestChanceOnThePage()
    {
        // Little is known about plot 13, so its cautious chance is below that of plot 12. The page shows the likely one.
        var goal = ForFc();
        var (sure, unsure) = (FcPlot(12), FcPlot(13));
        var plots = new[]
        {
            Opportunities.Describe(sure, Synth(24), null, 0, Profile()),
            Opportunities.Describe(unsure, Synth(20, level: ConfidenceLevel.Low), null, 0, Profile()),
        };
        Assert.True(plots[1].RankingChance < plots[0].RankingChance);
        Assert.True(plots[1].Outlook!.ProjectedChance > plots[0].Outlook!.ProjectedChance);

        var hunt = Sources([goal]) with { Plots = plots };
        var row = HuntBoard.Build(hunt).Rows.Single();
        Assert.Equal((13, "Best medium plot left, 16M"), (row.Plot!.Number, About(row)));

        // Plan puts the same one first.
        var table = EntryTable.Of(hunt, HuntBoard.Build(hunt), goal, plots.Select(p => p.Plot), p => EntryTable.OthersIn(plots.Single(o => ReferenceEquals(o.Plot, p)).Outlook, atClose: true), _ => (0, 0));
        Assert.Equal([13, 12], EntryWays.For(table.Entrants.Single(), table.Plots).Select(p => p.Plot.Plot));

        // A favourite counts double. It then goes first with a lower chance, and the row says that it's a favourite.
        row = HuntBoard.Build(hunt with { Weight = p => p.Plot == 12 ? 2 : 1 }).Rows.Single();
        Assert.Equal((12, "Favourite medium plot, 16M"), (row.Plot!.Number, About(row)));
    }

    [Fact]
    public void APlotThatOnlyGoesFirstForItsPriceSaysSo()
    {
        var goal = ForFc();
        (LivePlot, int)[] plots = [(FcPlot(12, price: 16_000_000), 20), (FcPlot(13, price: 18_000_000), 4)];
        HuntRow With(long gil, params (LivePlot, int)[] market) =>
            HuntBoard.Build(Sources([goal], plots: market, gil: [new() { CharacterId = Kai, Gil = gil }])).Rows.Single();

        // The dearer one has the better chance, but only counts for someone who can pay for it.
        var row = With(17_000_000, plots);
        Assert.Equal((12, "Affordable medium plot, 16M"), (row.Plot!.Number, About(row)));
        row = With(18_000_000, plots);
        Assert.Equal((13, "Best medium plot left, 18M"), (row.Plot!.Number, About(row)));

        // Someone who can't pay for either gets the one with the best chance.
        row = With(1_000_000, plots);
        Assert.Equal((13, "Best medium plot left, 18M"), (row.Plot!.Number, About(row)));

        // A dearer one with a lower chance takes nothing away from the best one.
        row = With(17_000_000, (FcPlot(12), 4), (FcPlot(13, price: 18_000_000), 20));
        Assert.Equal((12, "Best medium plot left, 16M"), (row.Plot!.Number, About(row)));

        // A plot the player chose, and a narrow row, only have the size and price.
        Assert.Equal("Medium, 16M", HuntWords.About(row, PlotSize.Medium, 16_000_000, brief: true));
        Assert.Equal("Medium, 16M", About(row with { Suggested = false }));
        Assert.Equal("Best medium plot left", HuntWords.About(row, PlotSize.Medium, 0));
    }

    private static string About(HuntRow row) => HuntWords.About(row, row.Plot!.Size!.Value, row.Plot.Price);

    [Fact]
    public void WhoEntersIsThePlayersToSay()
    {
        var goal = ForFc();
        HuntBoard.SetEntering([goal], goal, Kai, enters: false);
        HuntBoard.SetEntering([goal], goal, Ari, enters: true);
        var group = HuntBoard.Build(Sources([goal], plots: [(FcPlot(12), 4)])).Groups.Single();
        Assert.Equal([Ari], group.Rows.Select(r => r.CharacterId));
        Assert.Equal([Kai, Rho], group.Others.Select(c => c.ContentId));

        // Entering for another goal takes them out of this one.
        var other = Goal("A house for anyone");
        HuntBoard.SetEntering([goal, other], other, Ari, enters: true);
        var board = HuntBoard.Build(Sources([goal, other], plots: [(FcPlot(12), 4), (Open(20), 5)]));
        Assert.DoesNotContain(board.Groups[0].Rows, r => r.CharacterId == Ari);
        Assert.Contains(board.Groups[1].Rows, r => r.CharacterId == Ari);
    }

    [Fact]
    public void OwnersOfAHouseStayOutOfAGoalForAnotherOne()
    {
        var goal = Goal("A house for anyone");
        var home = new Estate { Kind = EstateKind.PersonalHouse, OwnerCharacterId = Kai };
        Assert.Empty(HuntBoard.Build(Sources([goal], homes: [home])).Groups.Single().Rows);

        // A goal to move that very house is for its owner.
        goal.ReplacesEstateId = home.Id;
        Assert.Equal([Kai], HuntBoard.Build(Sources([goal], homes: [home])).Rows.Select(r => r.CharacterId));

        // A Free Company house is nobody's own.
        var fc = ForFc();
        Assert.Equal([Kai], HuntBoard.Build(Sources([fc], homes: [home])).Rows.Select(r => r.CharacterId));
    }

    [Fact]
    public void AnEntryStandsUnderAGoalThatWinningItReaches()
    {
        // Kai has entered for a small plot, and the goal is a medium one: it's no part of the chance that somebody wins that.
        var medium = ForFc();
        var board = HuntBoard.Build(Sources([medium], [Entered(Kai, FcPlot(12, PlotSize.Small, 3_000_000)), Entered(Rho, FcPlot(13))]));
        Assert.Equal([medium.Id, null], board.Groups.Select(g => g.Goal?.Id));
        Assert.Equal([Rho], board.Groups[0].Rows.Select(r => r.CharacterId));
        Assert.Equal([Kai], board.Groups[1].Rows.Select(r => r.CharacterId));

        // A goal for a small one takes it, also when it isn't the first.
        var small = ForFc(PlotSize.Small);
        Assert.Equal([small.Id], HuntBoard.Build(Sources([medium, small], [Entered(Kai, FcPlot(12, PlotSize.Small, 3_000_000))])).Groups.Where(g => g.Rows.Count > 0).Select(g => g.Goal!.Id));

        // The same goes for a plot in a district that isn't among the goal's.
        medium.Districts = [ResidentialDistrict.Goblet];
        Assert.Null(HuntBoard.Build(Sources([medium], [Entered(Rho, FcPlot(13))])).Groups.Single(g => g.Rows.Any(r => r.CharacterId == Rho)).Goal);
    }

    [Fact]
    public void AChosenPlotStandsUnderItsGoalAsLongAsItFits()
    {
        var goal = ForFc();
        var choices = new PlotChoices([]);
        choices.Choose(Kai, FcPlot(14), goal.Id, Current.EntryStartsAt, Moment);

        // Nobody knows the size of a plot that isn't for sale any more.
        Assert.Equal(goal.Id, HuntBoard.Build(Sources([goal], choices: choices)).Groups.Single().Goal!.Id);

        // The player wants a large one now, and still enters for this one.
        goal.Size = PlotSize.Large;
        var board = HuntBoard.Build(Sources([goal], plots: [(FcPlot(14), 9)], choices: choices));
        Assert.Empty(board.Groups[0].Rows);
        Assert.Equal((null, Kai), (board.Groups[1].Goal, board.Groups[1].Rows.Single().CharacterId));
    }

    [Fact]
    public void EntriesWithoutAGoalAreShownToo()
    {
        var board = HuntBoard.Build(Sources([ForFc(PlotSize.Large)], [Entered(Rho, Open(20), BuyerType.Personal)]));
        Assert.Equal(2, board.Groups.Count);
        Assert.Null(board.Groups[1].Goal);
        Assert.Equal([Rho], board.Groups[1].Rows.Select(r => r.CharacterId));

        // Without any goal, the character being played gets the best plot for a house of their own.
        var free = HuntBoard.Build(Sources([], plots: [(FcPlot(12), 2), (Open(20), 9)]));
        Assert.Equal((Kai, 20), (free.Rows.Single().CharacterId, free.Rows.Single().Plot!.Number));

        // With none of those for sale there's no goal to blame.
        var none = HuntBoard.Build(Sources([], plots: [(FcPlot(12), 2)]));
        Assert.Null(none.Groups.Single().Goal);
        Assert.Equal((HuntStep.NoPlot, "nothing fits right now"), (none.Rows.Single().Step, HuntWords.Status(none.Rows.Single()).Words));
        var row = none.Rows.Single();
        Assert.Equal("No personal plot is for sale", HuntWords.NoPlot(row, none.Groups.Single().Goal is not null));
        Assert.Equal("Nothing for sale fits this goal. New plots show here as soon as someone sees them.", HuntWords.NoPlotYet(row, forGoal: true));
    }

    [Theory]
    [InlineData(PlotNews.Awaited, "Waiting for PaissaDB", "Waiting for PaissaDB. The plots on Alpha show here as soon as they arrive.")]
    [InlineData(PlotNews.NotWatched, "Alpha isn't watched", "Alpha isn't watched. Add it in Settings to see its plots here.")]
    public void NothingIsForSaleOnlyOnceThePlotsAreKnown(PlotNews news, string brief, string full)
    {
        var goal = ForFc();
        var choices = new PlotChoices([]);
        choices.Choose(Rho, FcPlot(12), goal.Id, Current.EntryStartsAt, Moment);
        HuntSources from = Sources([goal], choices: choices) with { News = world => world == "Alpha" ? news : PlotNews.Known };
        var (rho, kai) = (HuntBoard.Build(from).Rows.Single(r => r.CharacterId == Rho), HuntBoard.Build(from).Rows.Single(r => r.CharacterId == Kai));
        Assert.Equal((HuntStep.NoPlot, "no plot chosen"), (kai.Step, HuntWords.Status(kai).Words));
        Assert.Equal((brief, full), (HuntWords.NoPlot(kai, forGoal: true), HuntWords.NoPlotYet(kai, forGoal: true)));

        // A chosen plot isn't called sold for that either.
        Assert.Equal((HuntStep.ToEnter, "not entered yet"), (rho.Step, HuntWords.Status(rho).Words));
        var known = HuntBoard.Build(Sources([goal], choices: choices)).Rows.Single(r => r.CharacterId == Rho);
        Assert.Equal("needs another plot", HuntWords.Status(known).Words);
        Assert.Null(HuntWords.Unknown(known.News, known.World));
    }

    [Theory]
    [InlineData(EntryOutcome.Refunded, "not won", Tone.Plain)]
    [InlineData(EntryOutcome.Lost, "not won", Tone.Plain)]
    [InlineData(EntryOutcome.Claimed, "claimed", Tone.Good)]
    public void ARowSaysHowItWentInAFewWords(EntryOutcome outcome, string words, Tone tone)
    {
        var row = HuntBoard.Build(Sources([ForFc()], [Entered(Kai, FcPlot(12), outcome: outcome)], now: Night)).Rows.Single();
        Assert.Equal((words, tone), HuntWords.Status(row).Say());
    }

    [Fact]
    public void WhereThereIsLittleRoomTheSameIsSaidInFewerWords()
    {
        var goal = ForFc();
        var row = HuntBoard.Build(Sources([goal], [Entered(Kai, FcPlot(12), number: 7)], [(FcPlot(12), 4)])).Rows.Single(r => r.CharacterId == Kai);
        Assert.Equal("entered, number 7", HuntWords.Status(row).Words);
        Assert.Equal("entered", HuntWords.Status(row).Brief);
        Assert.Equal("not entered", HuntWords.Status(row with { Step = HuntStep.ToEnter, Playing = false }).Brief);

        // None of them is longer than what has to be done about a refund.
        HuntRow[] ways =
        [
            .. Enum.GetValues<HuntStep>().Select(s => row with { Step = s, Playing = false }),
            row with { Step = HuntStep.NoPlot, Plot = null },
            row with { Step = HuntStep.ToEnter, Plot = row.Plot! with { Live = null } },
            row with { Step = HuntStep.ToEnter, Short = 1_500_000 },
            row with { Step = HuntStep.ToEnter, Collect = 1_500_000 },
            row with { Step = HuntStep.ToEnter, Playing = true },
            row with { Step = HuntStep.ToEnter, Playing = false, Elsewhere = true },
        ];
        foreach (var way in ways)
        {
            var status = HuntWords.Status(way);
            Assert.InRange(status.Brief.Length, 3, Math.Min("refund to collect".Length, status.Words.Length));
            Assert.Equal(status.Words, status.Ways[0]);
        }
    }

    [Fact]
    public void SomeoneWhoHasNotEnoughGilIsToldHowMuchIsMissing()
    {
        var goal = ForOne(Ari, PlotSize.Medium, 20_000_000);
        var gil = new[] { new GilSnapshot { CharacterId = Ari, Gil = 14_500_000 } };
        var cheap = Open(21, price: 14_000_000);
        var dear = Open(22, price: 16_000_000);

        // A plot Ari can pay for goes first, even when another has better odds.
        var board = HuntBoard.Build(Sources([goal], plots: [(dear, 4), (cheap, 12)], gil: gil));
        Assert.Equal((21, 0L), (board.Rows.Single().Plot!.Number, board.Rows.Single().Short));

        var choices = new PlotChoices([]);
        choices.Choose(Ari, dear, goal.Id, Current.EntryStartsAt, Moment);
        var row = HuntBoard.Build(Sources([goal], plots: [(dear, 4), (cheap, 12)], gil: gil, choices: choices)).Rows.Single();
        Assert.Equal(1_500_000, row.Short);
        Assert.Equal(("needs 1.5M¤ more", Tone.Attention), HuntWords.Status(row).Say());
    }

    [Theory]
    [InlineData(2_000_000, 16_000_000, 0, 16_000_000, "16M¤ refund to collect first")]
    [InlineData(2_000_000, 40_000_000, 22_000_000, 0, "needs 22M¤ more")]
    [InlineData(17_000_000, 16_000_000, 0, 0, "not entered yet")]
    public void SomeoneWhoseDepositWaitsIsToldToCollectItFirst(long carries, long price, long missing, long collect, string words)
    {
        // Ari didn't win the lottery before this one, and 16M is still at that placard.
        var (goal, plot) = (ForFc(), FcPlot(12, price: price));
        var choices = new PlotChoices([]);
        choices.Choose(Ari, plot, goal.Id, Current.EntryStartsAt, Moment);
        var from = Sources([goal], [Entered(Ari, FcPlot(13), outcome: EntryOutcome.Lost, cyclesAgo: 1)], [(plot, 8)], choices, [new() { CharacterId = Ari, Gil = carries }]);

        var board = HuntBoard.Build(from);
        var row = board.Rows.Single(r => r.CharacterId == Ari);
        Assert.Equal((missing, collect), (row.Short, row.Collect));
        Assert.Equal((words, missing + collect > 0 ? Tone.Attention : Tone.Plain), HuntWords.Status(row).Say());

        // There are days to enter, so that only stands out on the last one.
        Assert.Equal(Tone.Attention, HuntWords.Status(row with { LastDay = true }).Tone);

        // The same on the plot's own list, and the plan counts it as gil they have.
        var here = PlotEntrants.For(from, plot, Current.EntryStartsAt).Single(w => w.CharacterId == Ari);
        Assert.Equal((missing, collect), (here.Short, here.Collect));
        Assert.Equal(missing + collect > 0 ? words : "enters here", HuntWords.Stand(here).Words);
        var (_, table) = TableOf(from, goal);
        var ari = table.Entrants.Single(e => e.Character?.ContentId == Ari);
        Assert.Equal((carries + 16_000_000, missing), (ari.Gil, ari.ShortFor(ari.Chosen!)));
    }

    [Fact]
    public void AnotherWorldIsSaidUntilTheEntryIsMade()
    {
        var characters = Three();
        characters[2].HomeWorldName = "Beta";
        var goal = ForOne(Ari);
        var plot = Open(30, PlotSize.Small, 3_200_000, world: "Beta");
        var choices = new PlotChoices([]);
        choices.Choose(Ari, plot, goal.Id, Current.EntryStartsAt, Moment);
        var row = HuntBoard.Build(Sources([goal], plots: [(plot, 5)], choices: choices, characters: characters)).Rows.Single();
        Assert.Equal(("not entered yet, on another world", Tone.Plain), HuntWords.Status(row).Say());
        var entered = HuntBoard.Build(Sources([goal], [Entered(Ari, plot, BuyerType.Personal, number: 7)], characters: characters)).Rows.Single();
        Assert.Equal(("entered, number 7", Tone.Pending), HuntWords.Status(entered).Say());
    }

    [Fact]
    public void TheHeadingSaysHowManyEnteredAndTheChanceTogether()
    {
        var goal = ForFc();
        var choices = new PlotChoices([]);
        choices.Choose(Kai, FcPlot(13), goal.Id, Current.EntryStartsAt, Moment);
        var plots = new[] { (FcPlot(12), 9), (FcPlot(13), 9) };
        var one = HuntBoard.Build(Sources([goal], [Entered(Rho, FcPlot(12))], plots, choices)).Groups.Single();
        var together = HuntWords.Together(one, _ => 0.1);
        Assert.Equal(0.19, together!.Value, 3);
        Assert.Equal("1 of 2 entered, 19% that one of you wins", HuntWords.Note(one, together, brief: false));
        Assert.Equal("19% together", HuntWords.Note(one, together, brief: true));

        // Both on one plot is one chance, not two.
        choices.Choose(Kai, FcPlot(12), goal.Id, Current.EntryStartsAt, Moment);
        var same = HuntBoard.Build(Sources([goal], [Entered(Rho, FcPlot(12))], plots, choices)).Groups.Single();
        Assert.Equal(0.2, HuntWords.Together(same, _ => 0.2)!.Value, 9);

        // Someone who hasn't chosen yet doesn't count, and neither does a chance nobody knows.
        var idea = HuntBoard.Build(Sources([goal], [Entered(Rho, FcPlot(12))], plots)).Groups.Single();
        Assert.Null(HuntWords.Together(idea, _ => 0.1));
        Assert.Equal("1 of 2 entered", HuntWords.Note(idea, null, brief: false));
        Assert.Null(HuntWords.Together(one, _ => null));
    }

    [Fact]
    public void ResultsAreAToDoListByCharacter()
    {
        var fc = ForFc();
        var small = ForOne(Ari);
        var entries = new[]
        {
            Entered(Kai, FcPlot(12), outcome: EntryOutcome.Won, number: 3),
            Entered(Rho, FcPlot(13), outcome: EntryOutcome.Lost),
            Entered(Ari, Open(30, PlotSize.Small, 3_200_000), BuyerType.Personal),
        };
        var board = HuntBoard.Build(Sources([fc, small], entries, now: Night));
        var rows = board.Rows.ToList();
        var utc = TimeZoneInfo.Utc;

        Assert.Equal([HuntStep.Won, HuntStep.NotWon, HuntStep.ToCheck], rows.Select(r => r.Step));
        Assert.Equal(["won", "not won", "result not checked"], rows.Select(r => HuntWords.Status(r).Words));
        Assert.Equal("Claim it at the placard. Miss it and you lose the plot and 8M¤.", HuntWords.ToDo(rows[0], utc));
        Assert.StartsWith("Collect 16M¤ back at the placard, any time before ", HuntWords.ToDo(rows[1], utc), StringComparison.Ordinal);
        Assert.StartsWith("Collect 16M¤ by ", HuntWords.ToDoShort(rows[1], utc), StringComparison.Ordinal);
        Assert.Equal(Current.EndsAt, rows[0].DueAt);
        Assert.Equal(Current.EndsAt.AddDays(90), rows[1].DueAt);
        Assert.Equal("Kai won it", HuntWords.Note(board.Groups[0], null, brief: false));
        Assert.Equal("result not checked", HuntWords.Note(board.Groups[1], null, brief: false));
        Assert.Equal("not checked", HuntWords.Note(board.Groups[1], null, brief: true));
    }

    [Fact]
    public void AGoalNobodyEnteredForIsNoToDoAtNight()
    {
        var board = HuntBoard.Build(Sources([ForFc(), ForOne(Ari)], [Entered(Kai, FcPlot(12))], [(Open(30, PlotSize.Small, 3_200_000), 5)], now: Night));
        Assert.Single(board.Groups);
        Assert.Equal([Kai], board.Rows.Select(r => r.CharacterId));
    }

    [Fact]
    public void EarlierLotteriesStayUntilTheGilIsBack()
    {
        var entries = new[]
        {
            Entered(Kai, FcPlot(12), outcome: EntryOutcome.Lost, cyclesAgo: 1),
            Entered(Rho, FcPlot(13), outcome: EntryOutcome.Lost, cyclesAgo: 3),
            Entered(Ari, FcPlot(14), outcome: EntryOutcome.Refunded, cyclesAgo: 1),
            Entered(Kai, FcPlot(15), cyclesAgo: 2),
            Entered(Rho, FcPlot(16), outcome: EntryOutcome.Won, cyclesAgo: 2),
            Entered(Ari, FcPlot(17), outcome: EntryOutcome.Claimed, cyclesAgo: 4),
        };
        var board = HuntBoard.Build(Sources([ForFc()], entries));

        // Refunds by their deadline, then what the player has to say; nothing about gil that is back or a house that's theirs.
        Assert.Equal([13, 12, 15, 16], board.Earlier.Select(r => r.Plot!.Number));
        Assert.Equal([HuntStep.NotWon, HuntStep.NotWon, HuntStep.ToRecord, HuntStep.ClaimOver], board.Earlier.Select(r => r.Step));
    }

    [Fact]
    public void AnEntryOfACharacterNobodyKnowsStillShows()
    {
        var board = HuntBoard.Build(Sources([ForFc()], [Entered(99, FcPlot(12))]));
        Assert.Contains(board.Groups[0].Rows, r => r.CharacterId == 99 && r.Name == "Unknown character");
    }

    [Fact]
    public void AWinTakesTheHeading()
    {
        var words = HeaderWords.Won(["Kai"], Clock.StateAt(Night), TimeZoneInfo.Utc);
        Assert.Equal("Kai won", words.Title);
        Assert.EndsWith(" left to claim it", words.Short, StringComparison.Ordinal);
        Assert.StartsWith(words.Short + ", by ", words.Line, StringComparison.Ordinal);
        Assert.EndsWith($", by {Current.EndsAt.ToString("ddd d MMM 'at' h:mm tt", System.Globalization.CultureInfo.InvariantCulture)}", words.Line, StringComparison.Ordinal);
        Assert.Equal("Kai and Rho won", HeaderWords.Won(["Kai", "Rho"], Clock.StateAt(Night), TimeZoneInfo.Utc).Title);
        Assert.Equal("Three wins", HeaderWords.Won(["Kai", "Rho", "Ari"], Clock.StateAt(Night), TimeZoneInfo.Utc).Title);
    }

    [Fact]
    public void APickIsForTheNextLotteryWhileResultsAreOut()
    {
        Assert.Equal(Current.EntryStartsAt, PlotChoices.PeriodFor(Clock.StateAt(Moment)));
        Assert.Equal(Current.EndsAt, PlotChoices.PeriodFor(Clock.StateAt(Night)));
    }
}
