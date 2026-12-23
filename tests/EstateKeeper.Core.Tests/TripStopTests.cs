using EstateKeeper.Core.Travel;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class TripStopTests
{
    private static readonly TripMoment Free = new(null, false, false);
    private static readonly TripMoment AtMenu = new(null, false, true);
    private static readonly TripMoment Loading = new(null, true, false);

    private static TripMoment Casting(long left) => new(left, false, false);

    // Plays the moments from Stop on, a step every 50 ms, and gives what happened when.
    private static List<(long At, TripStopStep Step)> Play(Func<long, TripMoment> game, long until = 12_000)
    {
        const long pressed = 1_000_000;
        var stop = new TripStop(pressed);
        var steps = new List<(long, TripStopStep)>();
        for (long at = 0; at <= until && !stop.IsOver(pressed + at); at += 50)
        {
            steps.Add((at, stop.Next(pressed + at, game(at))));
        }

        return steps;
    }

    private static (long At, TripEnd End) EndOf(List<(long At, TripStopStep Step)> steps)
    {
        var ends = steps.Where(s => s.Step.End is not null).ToList();
        var end = Assert.Single(ends);
        return (end.At, end.Step.End!.Value);
    }

    [Fact]
    public void AStopOnTheWalkIsSaidWithinASecond()
    {
        var steps = Play(_ => Free);
        Assert.Equal((700, TripEnd.Stopped), EndOf(steps));
        Assert.DoesNotContain(steps, s => s.Step.CancelCast);
    }

    [Fact]
    public void ATeleportThatIsStillBeingCastIsCalledOff()
    {
        // Stopped with 3 seconds to go; the game ends the cast 150 ms later.
        var steps = Play(at => at < 150 ? Casting(3_000 - at) : Free);
        Assert.True(steps[0].Step.CancelCast);
        Assert.Equal((150, TripEnd.Stopped), EndOf(steps));
    }

    [Fact]
    public void CallingTheCastOffIsAskedAgainWhileItGoesOn()
    {
        var steps = Play(at => at < 1_200 ? Casting(4_000 - at) : Free);
        Assert.Equal([0, 500, 1_000], steps.Where(s => s.Step.CancelCast).Select(s => s.At));
    }

    [Fact]
    public void ATeleportThatWentThroughAnywayIsNotCalledStopped()
    {
        // Stopped 400 ms before the end: the cast ends as usual, and the loading screen comes over a second later.
        var steps = Play(at => at < 400 ? Casting(400 - at) : at < 1_700 ? Free : Loading);
        Assert.Equal((1_700, TripEnd.TooLate), EndOf(steps));
    }

    [Fact]
    public void ACastThatCanNotBeCalledOffIsFollowedToItsEnd()
    {
        var steps = Play(at => at < 3_000 ? Casting(3_000 - at) : at < 4_000 ? Free : Loading);
        Assert.Equal((4_000, TripEnd.TooLate), EndOf(steps));
    }

    [Fact]
    public void ACastStoppedInItsLastMomentIsStoppedWhenNoLoadingScreenComes()
    {
        var steps = Play(at => at < 200 ? Casting(700 - at) : Free);
        Assert.Equal((4_150, TripEnd.Stopped), EndOf(steps));
    }

    [Fact]
    public void ACastThatWasAboutToStartIsCalledOffToo()
    {
        var steps = Play(at => at is >= 300 and < 500 ? Casting(5_000 - at) : Free);
        Assert.Contains(steps, s => s.At == 300 && s.Step.CancelCast);
        Assert.Equal((500, TripEnd.Stopped), EndOf(steps));
    }

    [Fact]
    public void TheNextCastIsThePlayersOwn()
    {
        // A mount, or the next trip's teleport, a second after the stop.
        var steps = Play(at => at >= 1_000 ? Casting(5_000) : Free);
        Assert.DoesNotContain(steps, s => s.Step.CancelCast);
        Assert.Equal((700, TripEnd.Stopped), EndOf(steps));
    }

    [Fact]
    public void AMenuTheTripOpenedIsClosedBeforeItIsOver()
    {
        // The menu is open for the first 300 ms.
        var steps = Play(at => at < 300 ? AtMenu : Free);
        Assert.All(steps.Where(s => s.At < 2_000), s => Assert.True(s.Step.CloseMenus));
        Assert.Equal((700, TripEnd.Stopped), EndOf(steps));
    }

    [Fact]
    public void AMenuThatOpensJustAfterTheStopIsClosedToo()
    {
        var steps = Play(at => at is >= 900 and < 1_000 ? AtMenu : Free);
        Assert.True(steps.Single(s => s.At == 900).Step.CloseMenus);
        Assert.Equal(1_950, steps[^1].At);
    }

    [Fact]
    public void AWardThatWasAlreadyChosenStillLoads()
    {
        var steps = Play(at => at < 1_500 ? AtMenu : Loading);
        Assert.Equal((1_500, TripEnd.TooLate), EndOf(steps));
        Assert.False(steps[^1].Step.CloseMenus);
    }

    [Fact]
    public void ACharacterWhoStaysBusyIsNotWaitedForForever()
    {
        var steps = Play(_ => AtMenu);
        Assert.Equal((6_000, TripEnd.Stopped), EndOf(steps));
        Assert.Equal(6_000, steps[^1].At);
    }
}
