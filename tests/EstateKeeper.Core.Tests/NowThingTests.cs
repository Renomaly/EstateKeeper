using EstateKeeper.Core.Asking;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class NowThingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 6, 0, 0, TimeSpan.Zero);

    private static NowThing In(NowKind kind, double hours) => new(kind, Now.AddHours(hours));

    private static NowKind[] Order(params NowThing[] things) => [.. NowThing.InOrder(things, t => t, Now).Select(t => t.Kind)];

    [Fact]
    public void What_can_be_lost_comes_first()
    {
        // A crop that's wilting can't wait, even for a plot to claim today.
        Assert.Equal([NowKind.Water, NowKind.Claim, NowKind.Harvest], Order(new(NowKind.Harvest), In(NowKind.Claim, 5), new NowThing(NowKind.Water, Now.AddHours(8), Failing: true)));
        Assert.Equal(NowPress.Now, In(NowKind.Visit, -2).Press(Now));
    }

    [Fact]
    public void What_has_a_time_today_goes_by_it()
    {
        Assert.Equal([NowKind.Enter, NowKind.Water, NowKind.Visit], Order(In(NowKind.Visit, 23), In(NowKind.Water, 6), In(NowKind.Enter, 3)));
        Assert.Equal(NowPress.Today, In(NowKind.Water, 24).Press(Now));
        Assert.Equal(NowPress.Soon, In(NowKind.Water, 25).Press(Now));
    }

    [Fact]
    public void A_won_plot_is_never_something_for_later()
    {
        Assert.Equal(NowPress.Soon, In(NowKind.Claim, 24 * 4).Press(Now));
        Assert.Equal(NowPress.Soon, In(NowKind.Check, 24 * 4).Press(Now));
        Assert.Equal([NowKind.Claim, NowKind.Harvest], Order(new(NowKind.Harvest), In(NowKind.Claim, 24 * 4)));
    }

    [Fact]
    public void A_far_deadline_is_no_reason_to_hurry()
    {
        // 90 days for a refund: what's ready in the garden is nicer to begin with.
        Assert.Equal([NowKind.Harvest, NowKind.Plant, NowKind.Refund, NowKind.Chore, NowKind.Buy], Order(new(NowKind.Buy), In(NowKind.Refund, 24 * 80), new(NowKind.Chore), new(NowKind.Plant), new(NowKind.Harvest)));
        Assert.Equal(NowPress.Anytime, In(NowKind.Refund, 24 * 80).Press(Now));
        Assert.Equal(NowPress.Anytime, new NowThing(NowKind.Harvest).Press(Now));
    }

    [Fact]
    public void Two_of_a_kind_go_by_their_time() =>
        Assert.Equal([10d, 20d], NowThing.InOrder([In(NowKind.Refund, 24 * 20), In(NowKind.Refund, 24 * 10)], t => t, Now).Select(t => (t.Due!.Value - Now).TotalDays));

    [Fact]
    public void Words_before_a_speech_leave_its_names_where_they_are()
    {
        var speech = Speech.Of("*Four crops|bed:1* at *Frostlantern* need water.").After("This comes first.");
        Assert.Equal("This comes first. Four crops at Frostlantern need water.", speech.Text);
        Assert.Equal(["Four crops", "Frostlantern"], speech.Marks.Select(m => speech.Text.Substring(m.Start, m.Length)));
        Assert.Equal(["bed:1"], speech.Marks[0].Keys);
    }
}
