using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>An order that another plugin gathers: what counts as gathered, when it ends, and what the pages say about it (specification approved by Renomaly, 2026-12-26).</summary>
public class GatherOrderTests
{
    private const uint Seeds = 7728, Topsoil = 7763;

    private static readonly DateTimeOffset Start = new(2026, 12, 26, 11, 0, 0, TimeSpan.Zero);

    private readonly Dictionary<uint, int> bags = new() { [Seeds] = 3 };
    private readonly GatherOrder order;
    private DateTimeOffset now = Start;

    public GatherOrderTests() => order = new([new(Seeds, 4), new(Topsoil, 6)], Held, now);

    private int Held(uint item) => bags.GetValueOrDefault(item);

    // A minute later. Says whether the other plugin has to be told to stop.
    private bool Look(GathererState? state, string says = "", double minutes = 1)
    {
        now = now.AddMinutes(minutes);
        return order.Follow(state, says, Held, now);
    }

    [Fact]
    public void OnlyTheBagsSayWhatWasGathered()
    {
        Assert.False(Look(GathererState.Running));
        Assert.Equal((0, 10, "0 of 10 gathered"), (order.Got, order.Wanted, GatherPage.Stands(order)));

        // Three were there before, and what's more than it's for doesn't count.
        (bags[Seeds], bags[Topsoil]) = (9, 2);
        Assert.False(Look(GathererState.Running));
        Assert.Equal((4, 2, 6), (order.Of(Seeds, Held), order.Of(Topsoil, Held), order.Got));
        Assert.Equal(0, order.Of(1, Held));

        // The player plants some of it meanwhile. It was gathered all the same.
        bags[Seeds] = 0;
        Look(GathererState.Running);
        Assert.Equal((6, "6 of 10 gathered"), (order.Got, GatherPage.Stands(order)));

        // Whatever the other plugin says, not everything has come in.
        Look(GathererState.Succeeded);
        Assert.Equal(GatherEnd.Short, order.End);
    }

    [Fact]
    public void ItIsStoppedOnceEverythingIsThere()
    {
        (bags[Seeds], bags[Topsoil]) = (7, 6);
        Assert.True(Look(GathererState.Running));
        Assert.Equal((true, null, "Stopping"), (order.Stopping, order.End, GatherPage.Stands(order)));

        // It's told once, and is over when the other plugin has put its hands down.
        Assert.False(Look(GathererState.Stopping, minutes: 0.1));
        Assert.Null(order.End);
        Assert.False(Look(GathererState.Cancelled, minutes: 0.1));
        Assert.Equal((GatherEnd.Done, false), (order.End, order.Stopping));
        Assert.Empty(GatherPage.Ended(order));

        // Nothing that comes later changes that.
        Assert.False(Look(null));
        Assert.False(order.Stop(now));
        Assert.Equal(GatherEnd.Done, order.End);
    }

    [Fact]
    public void ItEndsWithEverythingWhoeverFinishesFirst()
    {
        (bags[Seeds], bags[Topsoil]) = (7, 6);
        Assert.False(Look(GathererState.Succeeded));
        Assert.Equal(GatherEnd.Done, order.End);
    }

    [Fact]
    public void ThePlayerStopsIt()
    {
        bags[Topsoil] = 2;
        Look(GathererState.Running);
        Assert.True(order.Stop(now));
        Assert.False(order.Stop(now));
        Look(GathererState.Stopping, minutes: 0.5);
        Assert.Null(order.End);
        Look(GathererState.Cancelled, "Cancelled by EstateKeeper", 0.5);
        Assert.Equal((GatherEnd.Stopped, "Cancelled by EstateKeeper"), (order.End, order.Says));
        Assert.Equal(["You stopped it at 2 of 10", "Stopped at 2 of 10"], GatherPage.Ended(order));
    }

    [Theory]
    [InlineData(GathererState.Running)]
    [InlineData(GathererState.Stopping)]
    public void AStopThatIsNeverConfirmedDoesNotHoldThePlanUp(GathererState still)
    {
        Assert.True(order.Stop(now));
        Look(still);
        Assert.Null(order.End);
        Look(still, minutes: 1.5);
        Assert.Equal(GatherEnd.Stopped, order.End);
    }

    [Fact]
    public void TheOtherPluginStopsOrDisappears()
    {
        bags[Topsoil] = 5;
        Look(GathererState.Failed, "Gathering log not unlocked");
        Assert.Equal((GatherEnd.Short, "Gathering log not unlocked"), (order.End, order.Says));
        Assert.Equal(["Gather & Chill stopped at 5 of 10", "Stopped at 5 of 10"], GatherPage.Ended(order));

        // Somebody pressed its own Stop button.
        GatherOrder other = new([new(Topsoil, 6)], Held, now);
        Assert.False(other.Follow(GathererState.Stopping, string.Empty, Held, now));
        Assert.True(other.Stopping);
        other.Follow(GathererState.Cancelled, string.Empty, Held, now.AddSeconds(5));
        Assert.Equal(GatherEnd.Short, other.End);

        GatherOrder gone = new([new(Topsoil, 6)], Held, now);
        Assert.False(gone.Follow(null, string.Empty, Held, now));
        Assert.Equal(GatherEnd.Gone, gone.End);
        Assert.Equal("Gather & Chill was closed at 0 of 6", GatherPage.Ended(gone)[0]);

        // It forgets a job once it's done with it.
        GatherOrder forgotten = new([new(Topsoil, 6)], Held, now);
        Assert.False(forgotten.Follow(GathererState.Unknown, string.Empty, Held, now));
        Assert.Equal(GatherEnd.Short, forgotten.End);
    }

    [Fact]
    public void NothingComesInForALongTime()
    {
        Assert.False(Look(GathererState.Running, minutes: 149));
        bags[Topsoil] = 1;
        Assert.False(Look(GathererState.Running));

        // The rarest spots appear once in 70 minutes, so it's given up only after two of them went by.
        Assert.False(Look(GathererState.Running, minutes: 150));
        Assert.True(Look(GathererState.Running));
        Look(GathererState.Cancelled);
        Assert.Equal(GatherEnd.Stuck, order.End);
        Assert.Equal(["Nothing more came in after 1 of 10", "It got 1 of 10"], GatherPage.Ended(order));
    }

    [Fact]
    public void ThePageKnowsWhatToSayWithoutAnOrder()
    {
        Assert.Equal(["The last gathering ended early", "It ended early"], GatherPage.Ended(null));
        Assert.Equal(["Gathering for your plan", "Gathering for two plans"], new[] { 1, 2 }.Select(GatherPage.For));
    }

    [Fact]
    public void ASpotIsThereForSomeHoursOfTheGamesDay()
    {
        // The game's table: two visits, and a place that isn't used.
        var twice = GatherTime.Of([1000, 2200, 65535], [160, 160, 0]);
        Assert.Equal([new(10, 2), new(22, 2)], twice);
        Assert.Equal([new(6, 3)], GatherTime.Of([600, 65535, 65535], [300, 0, 0]));
        Assert.Empty(GatherTime.Of([65535, 65535, 65535], [0, 0, 0]));

        // An hour of the game's day takes 175 seconds, and its first day began with the Unix clock.
        DateTimeOffset At(int hour) => DateTimeOffset.UnixEpoch.AddDays(20_000 * 70 / 60d / 24).AddSeconds(hour * 175 + 1);
        Assert.Equal([0, 9, 10, 23, 0], new[] { 0, 9, 10, 23, 24 }.Select(h => GatherTime.HourAt(At(h))));
        Assert.Equal([false, true, true, false], new[] { 9, 10, 11, 12 }.Select(h => twice[0].IsUp(At(h))));
        Assert.Equal([false, true, true, false], new[] { 21, 22, 23, 24 }.Select(h => twice[1].IsUp(At(h))));
        Assert.Equal([true, true, true, false], new[] { 23, 24, 25, 26 }.Select(h => new GatherTime(23, 3).IsUp(At(h))));
    }

    [Fact]
    public void ThePlayerHearsAboutSpotsThatAppearForAWhile()
    {
        (uint, string, IReadOnlyList<GatherTime>) always = (Seeds, "Mandrake Seeds", []), soil = (Topsoil, "Grade 3 La Noscean Topsoil", [new(6, 3)]), seeds = (13767, "Shroud Tea Seeds", [new(10, 2), new(22, 2)]);
        Assert.Equal(string.Empty, GatherTime.Say([]));
        Assert.Equal(string.Empty, GatherTime.Say([always]));
        Assert.Equal("The topsoil appears for 9 minutes every 70.", GatherTime.Say([always, soil]));
        Assert.Equal("Shroud Tea Seeds appear for 6 minutes every 35.", GatherTime.Say([seeds]));
        Assert.Equal("Two of them appear only for a few minutes at a time.", GatherTime.Say([seeds, always, soil]));
    }
}
