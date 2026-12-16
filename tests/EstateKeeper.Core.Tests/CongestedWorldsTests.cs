using EstateKeeper.Core.Decorating;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class CongestedWorldsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AWorldThatRefusedAVisitIsLeftOutForAnHourThenTriedAgain()
    {
        var worlds = new CongestedWorlds();
        worlds.Note("Alpha", Now);

        Assert.True(worlds.Holds("alpha", Now.AddMinutes(59)));
        Assert.Equal(["Alpha"], worlds.Current(Now.AddMinutes(59)).Select(w => w.World));
        Assert.False(worlds.Holds("Alpha", Now + CongestedWorlds.Hold));
        Assert.Empty(worlds.Current(Now + CongestedWorlds.Hold));
    }

    [Fact]
    public void ARefusalSeenAgainStartsTheHourAgainAndThePlayerCanClearIt()
    {
        var worlds = new CongestedWorlds();
        worlds.Note("Alpha", Now);
        worlds.Note("Beta", Now.AddMinutes(10));
        worlds.Note("Alpha", Now.AddMinutes(50));

        Assert.Equal(["Beta", "Alpha"], worlds.Current(Now.AddMinutes(65)).Select(w => w.World));

        worlds.Forget("Alpha");
        Assert.False(worlds.Holds("Alpha", Now.AddMinutes(65)));
        worlds.Note(" ", Now);
        worlds.Forget();
        Assert.Empty(worlds.Current(Now.AddMinutes(65)));
    }
}
