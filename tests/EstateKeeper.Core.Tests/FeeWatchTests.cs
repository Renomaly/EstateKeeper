using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Core.Tests;

public class FeeWatchTests
{
    [Fact]
    public void Counts_the_fee_of_a_trip_once()
    {
        var watch = new FeeWatch();
        watch.Leave(1_000);

        Assert.Equal(0, watch.Look(1_000));
        Assert.Equal(70, watch.Look(930));
        Assert.Equal(0, watch.Look(930));
        Assert.Equal(0, watch.Look(800));
    }

    [Fact]
    public void Counts_nothing_without_a_trip_or_after_it()
    {
        var watch = new FeeWatch();
        Assert.Equal(0, watch.Look(1_000));
        Assert.Equal(0, watch.Look(900));

        watch.Leave(900);
        watch.Stop();
        Assert.Equal(0, watch.Look(585));
    }

    [Fact]
    public void Gil_that_cant_be_read_for_a_moment_isnt_a_fee()
    {
        var watch = new FeeWatch();
        watch.Leave(2_000);
        Assert.Equal(0, watch.Look(0));
        Assert.Equal(285, watch.Look(1_715));

        watch.Leave(1_000_000);
        Assert.Equal(0, watch.Look(12));
        Assert.Equal(70, watch.Look(999_930));
    }

    [Fact]
    public void Gil_that_comes_in_on_the_way_doesnt_hide_the_fee()
    {
        var watch = new FeeWatch();
        watch.Leave(1_000);

        Assert.Equal(0, watch.Look(5_000));
        Assert.Equal(70, watch.Look(4_930));
    }

    [Fact]
    public void An_interrupted_runs_report_keeps_the_fees_it_paid()
    {
        Assert.Equal(70, ShoppingHistory.CutOff(new RunLedger { TeleportFees = 70 }).TeleportFees);
        Assert.Null(ShoppingHistory.CutOff(new RunLedger()).TeleportFees);
    }
}
