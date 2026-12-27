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

    private static readonly DateTimeOffset At = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    // A run that gave up on 3 chairs for 315 gil, and counted this much as the fee of the trip that followed.
    private static (RunLedger Book, LedgerEntry Late, bool Watches) GaveUpThenPaid(long gil)
    {
        var book = new RunLedger { Limit = 10_000 };
        var late = book.Plan(5, "Chair", "Gilgamesh", true, 3, 315, At)!;
        book.Send(late, 0, 10_000, At);
        book.Observe(late, 0, 10_000, true, At);
        return (book, late, book.AddFee(gil));
    }

    [Fact]
    public void A_late_purchase_that_was_taken_for_a_fee_comes_out_of_the_fees()
    {
        var (book, late, watches) = GaveUpThenPaid(312);
        Assert.True(watches);
        Assert.False(book.AddFee(70));
        Assert.Equal(382, book.TeleportFees);

        Assert.Same(late, book.LateDoubt(_ => 3, At));
        Assert.Equal(70, book.TeleportFees);
        book.Resolve(late, true, At);
        Assert.Equal(70, book.TeleportFees);
    }

    [Fact]
    public void A_late_purchase_the_player_says_didnt_arrive_leaves_the_fee_a_fee()
    {
        var (book, late, _) = GaveUpThenPaid(312);
        book.LateDoubt(_ => 3, At);
        book.Resolve(late, false, At);
        Assert.Equal(312, book.TeleportFees);
    }

    [Fact]
    public void A_fee_unlike_the_late_purchases_price_stays_a_fee()
    {
        var (book, late, watches) = GaveUpThenPaid(70);
        Assert.False(watches);
        Assert.Same(late, book.LateArrival(_ => 3, 10_000 - 385, At));
        Assert.Equal(70, book.TeleportFees);
    }

    [Fact]
    public void An_interrupted_runs_report_groups_purchases_of_one_item_at_one_place()
    {
        var book = new RunLedger { Limit = 10_000 };
        foreach (var where in new[] { "Gilgamesh", "Gilgamesh", "Midgardsormr" })
        {
            var entry = book.Plan(5, "Chair", where, true, 1, 84, At)!;
            book.Send(entry, 0, 10_000, At);
            book.Observe(entry, 1, 9_916, false, At);
        }

        Assert.Equal([(2, 168L, "Gilgamesh"), (1, 84L, "Midgardsormr")], ShoppingHistory.CutOff(book).Lines.Select(l => (l.Bought, l.Spent, l.Where)));
    }

    [Fact]
    public void An_interrupted_runs_report_keeps_the_fees_it_paid()
    {
        Assert.Equal(70, ShoppingHistory.CutOff(new RunLedger { TeleportFees = 70 }).TeleportFees);
        Assert.Null(ShoppingHistory.CutOff(new RunLedger()).TeleportFees);
    }
}
