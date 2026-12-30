using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>What Caretaker celebrates with the player, and when it has a kind word (Renomaly, 2026-12-27).</summary>
public class MomentTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Cycle = Now.AddDays(-6);

    [Fact]
    public void Notices_a_win_and_a_loss_once()
    {
        MomentWatch watch = new();
        LotteryEntry rho = new() { CycleStart = Cycle }, kai = new() { CycleStart = Cycle };
        IReadOnlyList<Moment> Look() => watch.Look([rho, kai], null, Cycle, Now);
        Assert.Empty(Look());
        Assert.Empty(Look());

        rho.Outcome = EntryOutcome.Won;
        Assert.Equal((MomentKind.Won, rho), Look().Select(m => (m.Kind, m.Entry!)).Single());
        Assert.Empty(Look());

        // The refund can be the first thing that tells.
        kai.Outcome = EntryOutcome.Refunded;
        Assert.Equal((MomentKind.Lost, kai), Look().Select(m => (m.Kind, m.Entry!)).Single());

        // What comes after that isn't news.
        rho.Outcome = EntryOutcome.Claimed;
        Assert.Empty(Look());
    }

    [Fact]
    public void What_was_known_before_is_no_news()
    {
        MomentWatch watch = new();
        LotteryEntry won = new() { CycleStart = Cycle, Outcome = EntryOutcome.Won };
        Assert.Empty(watch.Look([won], Log(Now), Cycle, Now));
        Assert.Empty(watch.Look([won], Log(Now), Cycle, Now));

        // Older entries that come back with a backup aren't either, but a win that's only seen at the placard is.
        LotteryEntry old = new() { CycleStart = Cycle.AddDays(-9), Outcome = EntryOutcome.Won }, unseen = new() { CycleStart = Cycle, Outcome = EntryOutcome.Won };
        Assert.Same(unseen, Assert.Single(watch.Look([won, old, unseen], Log(Now), Cycle, Now)).Entry);
    }

    [Fact]
    public void Notices_the_first_harvest_only()
    {
        MomentWatch watch = new();
        Assert.Empty(watch.Look([], null, Cycle, Now));
        Assert.Empty(watch.Look([], new HarvestLog(), Cycle, Now));

        var log = Log(Now);
        var moment = Assert.Single(watch.Look([], log, Cycle, Now.AddSeconds(1)));
        Assert.Equal((MomentKind.FirstHarvest, 3), (moment.Kind, moment.Harvest!.Each.Sum(e => e.Crops)));
        Assert.Empty(watch.Look([], log, Cycle, Now.AddSeconds(2)));

        // A harvest of last week comes back with a backup.
        MomentWatch other = new();
        other.Look([], null, Cycle, Now);
        Assert.Empty(other.Look([], Log(Now.AddDays(-7)), Cycle, Now));
    }

    private static HarvestLog Log(DateTimeOffset at)
    {
        HarvestLog log = new();
        var planter = new Garden().Planter(PlanterKind.Deluxe, 1);
        planter.Beds[0].Plant(Crops.Find(50)!, 0, at.AddDays(-10));
        log.Add(Guid.NewGuid(), planter, planter.Beds[0], 3, 0, at);
        return log;
    }
}
