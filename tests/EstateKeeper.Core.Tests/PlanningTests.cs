using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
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
    public void RecordsCountsOnlyDuringEntriesAndSkipsRepeats()
    {
        var data = new List<EntrySnapshot>();
        var history = new EntryHistory(data);
        var day1 = Cycle.EntryStartsAt.AddDays(1);

        Assert.Equal(2, history.Record([Plot(1, 4), Plot(2, 9)], Clock, day1));
        Assert.Equal(0, history.Record([Plot(1, 4)], Clock, day1.AddHours(1)));
        Assert.Equal(1, history.Record([Plot(1, 6)], Clock, day1.AddHours(2)));
        Assert.Equal(0, history.Record([Plot(1, 8)], Clock, Cycle.ResultsStartAt.AddHours(1)));
        Assert.Equal(3, data.Count);
    }

    [Fact]
    public void ProjectsGrowthAndLearnsFromFinishedCycles()
    {
        var guess = new EntryProjection([], Clock, Cycle.EndsAt);
        Assert.False(guess.HasLearned);
        var early = guess.Project(10, 0.05)!;
        Assert.True(early.Low >= 10 && early.Likely > 10 && early.High >= early.Likely);
        Assert.Null(guess.Project(0, 0.3));
        Assert.Equal(0, guess.Project(0, 0.9)!.Likely);

        // Ten plots that each went from 5 entries on day one to 20 at the close.
        var history = new List<EntrySnapshot>();
        for (var i = 1; i <= 10; i++)
        {
            history.Add(new EntrySnapshot { World = "Homeworld", Ward = 1, Plot = i, CycleStart = Cycle.EntryStartsAt, At = Cycle.EntryStartsAt.AddHours(6), Entries = 5 });
            history.Add(new EntrySnapshot { World = "Homeworld", Ward = 1, Plot = i, CycleStart = Cycle.EntryStartsAt, At = Cycle.ResultsStartAt.AddHours(-2), Entries = 20 });
        }

        var learned = new EntryProjection(history, Clock, Cycle.EndsAt);
        Assert.True(learned.HasLearned);
        var projected = learned.Project(5, 0.05)!;
        Assert.True(projected.Learned);
        Assert.Equal(20, projected.Likely);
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
        var history = new List<EntrySnapshot>();
        void Finished(ResidentialDistrict district, int plot, PlotSize size, int early, int final)
        {
            history.Add(new EntrySnapshot { World = "Homeworld", District = district, Ward = 1, Plot = plot, CycleStart = Cycle.EntryStartsAt, At = Cycle.EntryStartsAt.AddHours(6), Entries = early, Size = size, Personal = true, FreeCompany = false });
            history.Add(new EntrySnapshot { World = "Homeworld", District = district, Ward = 1, Plot = plot, CycleStart = Cycle.EntryStartsAt, At = Cycle.ResultsStartAt.AddHours(-2), Entries = final, Size = size, Personal = true, FreeCompany = false });
        }

        for (var i = 1; i <= 6; i++)
        {
            Finished(ResidentialDistrict.Mist, i, PlotSize.Large, 10, 40);
            Finished(ResidentialDistrict.Goblet, i, PlotSize.Small, 2, 4);
        }

        var projection = new EntryProjection(history, Clock, Cycle.EndsAt);
        var mist = new PlotTraits("Homeworld", ResidentialDistrict.Mist, 9, 9, PlotSize.Large, true, false);
        var goblet = new PlotTraits("Homeworld", ResidentialDistrict.Goblet, 9, 9, PlotSize.Small, true, false);

        Assert.Equal(Demand.Popular, projection.DemandFor(mist));
        Assert.Equal(Demand.Quiet, projection.DemandFor(goblet));

        // Same count early on, but the popular kind is expected to end far higher.
        var popular = projection.Project(3, 0.1, mist)!;
        var quiet = projection.Project(3, 0.1, goblet)!;
        Assert.True(popular.Likely > quiet.Likely * 2, $"{popular.Likely} vs {quiet.Likely}");
        Assert.Contains("similar plots", popular.Basis, StringComparison.Ordinal);

        // A plot seen before uses its own history first.
        var known = new PlotTraits("Homeworld", ResidentialDistrict.Mist, 1, 1, PlotSize.Large, true, false);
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
}
