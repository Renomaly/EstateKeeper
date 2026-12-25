using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Planning;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class PlanningTests
{
    private static readonly LotteryClock Clock = new();
    private static readonly LotteryCycle Cycle = Clock.CycleAt(LotteryClock.DefaultAnchor.AddDays(90));

    private static LivePlot Plot(int number, int entries, long price = 3_750_000, string world = "Homeworld") => new()
    {
        World = world,
        District = ResidentialDistrict.Mist,
        Ward = 5,
        Plot = number,
        Size = PlotSize.Small,
        Price = price,
        IsLottery = true,
        AllowsPersonal = true,
        Entries = entries,
        Phase = LottoPhase.Entry,
        LastUpdated = DateTimeOffset.MinValue,
    };

    private static TrackedCharacter Character(string name, string world = "Homeworld", string? account = null) =>
        new() { ContentId = (ulong)name.GetHashCode(StringComparison.Ordinal) & 0xFFFFFF, Name = name, HomeWorldName = world, AccountTag = account };

    [Fact]
    public void ProjectsGrowthFromTheBuiltInGuess()
    {
        var guess = new EntryProjection(new LotteryHistoryData(), Clock, Cycle.EndsAt);
        Assert.False(guess.HasLearned);
        var early = guess.Project(10, 0.05)!;
        Assert.True(early.Low >= 10 && early.Likely > 10 && early.High >= early.Likely);
        Assert.Null(guess.Project(0, 0.3));
        Assert.Equal(0, guess.Project(0, 0.9)!.Likely);
    }

    [Fact]
    public void PlannerSpreadsCharactersAndRespectsHomeWorldAndBudget()
    {
        var quiet = Plot(1, 2);
        var busy = Plot(2, 40);
        var elsewhere = Plot(3, 0, world: "Farworld");
        var candidates = new[] { new PlanCandidate(quiet, 2), new PlanCandidate(busy, 40), new PlanCandidate(elsewhere, 0) };

        var plan = EntryPlanner.Plan([Character("Alex"), Character("Blair")], candidates, budget: null);
        Assert.Equal(2, plan.Entries.Count);
        Assert.DoesNotContain(plan.Entries, e => e.Plot == elsewhere);
        Assert.True(plan.AtLeastOne > 1.0 / 3);
        Assert.Equal(7_500_000, plan.TotalDeposit);

        var tight = EntryPlanner.Plan([Character("Alex"), Character("Blair")], candidates, budget: 4_000_000);
        Assert.Single(tight.Entries);
        Assert.Equal(quiet, tight.Entries[0].Plot);
    }

    [Fact]
    public void PlannerWarnsAboutOneAccountEnteringTwice()
    {
        var candidates = new[] { new PlanCandidate(Plot(1, 3), 3), new PlanCandidate(Plot(2, 3), 3) };
        var plan = EntryPlanner.Plan([Character("Alex", account: "Main"), Character("Blair", account: "Main")], candidates, null);
        Assert.Contains(plan.Warnings, w => w.Contains("Main", StringComparison.Ordinal));
    }

    [Fact]
    public void PrivateHouseWarningIsPerWorldAndSkipsFreeCompanyPlots()
    {
        Assert.Empty(PlanWarnings([Character("Alex", "Homeworld", "Main"), Character("Blair", "Otherworld", "Main")], [Plot(1, 3), WorldPlot(2, "Otherworld")]));

        var fc = Plot(1, 3);
        fc.AllowsPersonal = false;
        fc.AllowsFreeCompany = true;
        var fc2 = Plot(2, 3);
        fc2.AllowsPersonal = false;
        fc2.AllowsFreeCompany = true;
        Assert.Empty(PlanWarnings([Character("Alex", account: "Main"), Character("Blair", account: "Main")], [fc, fc2]));

        Assert.Single(PlanWarnings([Character("Alex", account: "Main"), Character("Blair", account: "Main")], [Plot(1, 3), Plot(2, 3)]));
    }

    [Fact]
    public void WarnsWhenTheAccountAlreadyOwnsAPrivateHouseOnTheWorld()
    {
        var alex = Character("Alex", account: "Main");
        var blair = Character("Blair", account: "Main");
        var home = new Estate { Kind = EstateKind.PersonalHouse, OwnerCharacterId = blair.ContentId, World = "Homeworld" };
        var plan = EntryPlanner.Plan([alex], [new PlanCandidate(Plot(1, 3), 3)], null, [home], [alex, blair]);
        Assert.Contains(plan.Warnings, w => w.Contains("already owns", StringComparison.Ordinal) && w.Contains("relocation", StringComparison.Ordinal));

        var fcHouse = new Estate { Kind = EstateKind.FreeCompanyHouse, OwnerCharacterId = blair.ContentId, World = "Homeworld" };
        Assert.Empty(EntryPlanner.Plan([alex], [new PlanCandidate(Plot(1, 3), 3)], null, [fcHouse], [alex, blair]).Warnings);
    }

    private static IReadOnlyList<string> PlanWarnings(TrackedCharacter[] characters, LivePlot[] plots) =>
        EntryPlanner.Plan(characters, plots.Select(p => new PlanCandidate(p, 3)), null).Warnings;

    private static LivePlot WorldPlot(int number, string world)
    {
        var plot = Plot(number, 3);
        plot.World = world;
        return plot;
    }

    [Fact]
    public void PlotBrowserSorts()
    {
        var busy = Plot(1, 9, price: 3_000_000);
        var quiet = Plot(2, 1, price: 3_750_000);
        var unknown = Plot(3, 0, price: 3_200_000);
        unknown.Entries = null;
        var plots = new[] { busy, quiet, unknown };

        Assert.Equal([quiet, busy, unknown], new PlotFilter { Sort = PlotSort.BestOdds }.Order(plots));
        Assert.Equal([busy, unknown, quiet], new PlotFilter { Sort = PlotSort.Cheapest }.Order(plots));
        Assert.Equal([busy, quiet, unknown], new PlotFilter { Sort = PlotSort.Location }.Order(plots));
    }

    [Fact]
    public void LearnsWhichKindsOfPlotsAreSoughtAfter()
    {
        var history = new LotteryHistory(new LotteryHistoryData());
        void Finished(ResidentialDistrict district, int plot, PlotSize size, int early, int final)
        {
            history.Record([LotteryHistoryTests.Live(plot, early, Cycle.EntryStartsAt.AddHours(6), district: district, size: size)], Clock, Cycle.EntryStartsAt.AddHours(7));
            history.Record([LotteryHistoryTests.Live(plot, final, Cycle.ResultsStartAt.AddHours(2), LottoPhase.Results, district, size)], Clock, Cycle.ResultsStartAt.AddHours(3));
        }

        for (var i = 1; i <= 6; i++)
        {
            Finished(ResidentialDistrict.Mist, i, PlotSize.Large, 10, 40);
            Finished(ResidentialDistrict.Goblet, i, PlotSize.Small, 2, 4);
        }

        var projection = new EntryProjection(history.Data, Clock, Cycle.EndsAt);
        var mist = new PlotTraits("Homeworld", ResidentialDistrict.Mist, 9, 9, PlotSize.Large, true, false);
        var goblet = new PlotTraits("Homeworld", ResidentialDistrict.Goblet, 9, 9, PlotSize.Small, true, false);

        // Popularity compares like with like (large plots with large plots, small with small) and needs the plot's own history.
        Assert.Equal(Prediction.Popularity.Unknown, projection.PopularityOf(mist));
        Assert.Equal(Prediction.Popularity.Average, projection.PopularityOf(mist with { Ward = 3, Plot = 1 }));
        Assert.Equal(Prediction.Popularity.Average, projection.PopularityOf(goblet with { Ward = 3, Plot = 1 }));

        // Same count early on, but the popular kind is expected to end far higher.
        var popular = projection.Project(3, 0.1, mist)!;
        var quiet = projection.Project(3, 0.1, goblet)!;
        Assert.True(popular.Likely > quiet.Likely * 2, $"{popular.Likely} vs {quiet.Likely}");
        Assert.Contains("similar plots", popular.Basis, StringComparison.Ordinal);

        // A plot seen before uses its own history first.
        var known = new PlotTraits("Homeworld", ResidentialDistrict.Mist, 3, 1, PlotSize.Large, true, false);
        Assert.Contains("this plot", projection.Project(3, 0.1, known)!.Basis, StringComparison.Ordinal);

        // Nobody has entered yet, but plots like this usually draw a crowd.
        Assert.True(projection.Project(0, 0.2, mist)!.Likely > 10);
    }

    [Fact]
    public void RelocationCostsAndItemLimits()
    {
        var cost = RelocationMath.Cost(new RelocationPlan
        {
            FromSize = PlotSize.Small,
            FromPrice = 3_000_000,
            TargetSize = PlotSize.Medium,
            TargetPrice = 16_000_000,
            IndoorItems = 450,
            OutdoorItems = 12,
        });
        Assert.Equal(450_000, cost.Refund);
        Assert.Equal(15_550_000, cost.NetCost);
        Assert.Equal(50, cost.IndoorOver);
        Assert.Equal(0, cost.OutdoorOver);
        Assert.True(cost.SizeChanges);
    }

    [Fact]
    public void SaysWhatGetsInTheWayOfAMove()
    {
        // The same size with little in it: nothing to say, except who may move a Free Company's house.
        var move = new RelocationPlan { FromSize = PlotSize.Medium, IndoorItems = 400, OutdoorItems = 40 };
        Assert.Empty(MoveWords.Before(move, PlotSize.Medium, freeCompany: false));
        Assert.Equal(
            ("It can only move to a plot open to Free Companies, and by a member who may buy and give up land.", Tone.Plain),
            Assert.Single(MoveWords.Before(move, PlotSize.Medium, freeCompany: true)));

        // Too much inside and outside, into a smaller house.
        (move.IndoorItems, move.OutdoorItems) = (450, 52);
        var words = MoveWords.Before(move, PlotSize.Small, freeCompany: false);
        Assert.Equal([Tone.Attention, Tone.Attention, Tone.Plain], words.Select(w => w.Tone));
        Assert.StartsWith("Take out 50 inside and 12 outside first.", words[0].Text, StringComparison.Ordinal);
        Assert.StartsWith("The storeroom of a small house holds 200 pieces inside and 20 outside.", words[1].Text, StringComparison.Ordinal);
        Assert.StartsWith("From medium to small,", words[2].Text, StringComparison.Ordinal);
        Assert.EndsWith("Walls and floors of storeys the new house doesn't have are gone.", words[2].Text, StringComparison.Ordinal);

        // Into a larger one, only the outside changes.
        (move.IndoorItems, move.OutdoorItems) = (0, 0);
        Assert.Equal("From medium to large, the outside walls and roof change to fit the new plot, except for unique ones.", Assert.Single(MoveWords.Before(move, PlotSize.Large, freeCompany: false)).Text);
    }

    [Fact]
    public void ARefundBiggerThanTheNewPlotIsNotPaidOut()
    {
        var cost = RelocationMath.Cost(new RelocationPlan { FromSize = PlotSize.Large, FromPrice = 50_000_000, TargetSize = PlotSize.Small, TargetPrice = 3_000_000 });
        Assert.Equal(7_500_000, cost.Refund);
        Assert.Equal(0, cost.NetCost);
        Assert.Equal((200, 20), RelocationMath.StoreroomLimit(PlotSize.Small));
        Assert.Equal((400, 40), RelocationMath.StoreroomLimit(PlotSize.Large));
    }

    [Fact]
    public void FavouritePlotsCanBeatASlightlyBetterChance()
    {
        var favourite = Plot(1, 10);
        var other = Plot(2, 8);

        // Without preferences the quieter plot wins.
        var plain = EntryPlanner.Plan([Character("Alex")], [new PlanCandidate(favourite, 10), new PlanCandidate(other, 8)], null);
        Assert.Same(other, plain.Entries[0].Plot);

        // A favourite counts double, so it wins out over a slightly better chance.
        var weighted = EntryPlanner.Plan(
            [Character("Alex")],
            [new PlanCandidate(favourite, 10, Watchlist.WatchedPlot.WeightOf(Watchlist.PlotWant.Favourite)), new PlanCandidate(other, 8)],
            null);
        Assert.Same(favourite, weighted.Entries[0].Plot);

        // But not over a far better one.
        var far = EntryPlanner.Plan(
            [Character("Alex")],
            [new PlanCandidate(favourite, 40, Watchlist.WatchedPlot.WeightOf(Watchlist.PlotWant.Favourite)), new PlanCandidate(other, 4)],
            null);
        Assert.Same(other, far.Entries[0].Plot);

        // Backups count half.
        Assert.Equal(0.5, Watchlist.WatchedPlot.WeightOf(Watchlist.PlotWant.Backup));
    }
}
