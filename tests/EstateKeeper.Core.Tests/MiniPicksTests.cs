using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class MiniPicksTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);

    private static HomeNeeds Home(string name, double daysAgo, int ready = 0, EstateKind kind = EstateKind.PersonalHouse, params DemolitionPause[] pauses)
    {
        var home = new Estate
        {
            Kind = kind,
            Nickname = name,
            OwnerCharacterId = 1,
            Members = [1],
            World = "Gilgamesh",
            District = ResidentialDistrict.Goblet,
            LastVisitAt = Now.AddDays(-daysAgo),
            LastVisitSource = VisitSource.Seen,
        };
        return new HomeNeeds(DemolitionClock.StatusOf(home, pauses, Now), ready);
    }

    private static string Picked(params HomeNeeds[] homes) => string.Join(", ", MiniPicks.Homes(homes).Select(h => $"{h.Home.Status.Estate.Nickname} {h.Why}"));

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(4, 4, 0)]
    [InlineData(5, 5, 0)] // A fifth row is as tall as "1 more".
    [InlineData(6, 4, 2)]
    [InlineData(20, 4, 16)]
    public void AListIsCutToAFewRows(int count, int shown, int more)
    {
        var (rows, rest) = MiniPicks.Few([.. Enumerable.Range(0, count)]);
        Assert.Equal((shown, more), (rows.Count, rest));
        Assert.Equal(Enumerable.Range(0, shown), rows);
    }

    [Fact]
    public void WhatHasSomethingToDoStaysAndKeepsItsOrder()
    {
        int[] due = [3, 7, 8];
        var (rows, more) = MiniPicks.Few([.. Enumerable.Range(0, 9)], due.Contains);
        Assert.Equal([0, 3, 7, 8], rows);
        Assert.Equal(5, more);
    }

    [Fact]
    public void OnlyADecidedStepAsksNothing()
    {
        HuntStep[] quiet = [HuntStep.Entered, HuntStep.Claimed, HuntStep.NotClaimed, HuntStep.Refunded, HuntStep.RefundGone];
        Assert.All(Enum.GetValues<HuntStep>(), step => Assert.Equal(!quiet.Contains(step), MiniPicks.Asks(step)));
    }

    [Fact]
    public void VisitsComeFirstAndTheMostPressingLeads()
    {
        Assert.Equal("Fern Visit, Violet Visit", Picked(
            Home("Amber", 3, ready: 38),
            Home("Violet", 37),
            Home("Fern", 41),
            Home("Frost", 10, ready: 5)));
    }

    [Fact]
    public void PiecesWaitUntilNothingIsDue()
    {
        Assert.Equal("Amber Place, Room Place", Picked(Home("Amber", 3, ready: 38), Home("Violet", 20), Home("Room", 60, ready: 1, kind: EstateKind.Apartment)));
    }

    [Fact]
    public void PiecesAndTheNextVisitWaitForADueChore()
    {
        Assert.Empty(MiniPicks.Homes([Home("Amber", 3, ready: 38)], choresDue: true));
        Assert.Single(MiniPicks.Homes([Home("Amber", 3, ready: 38), Home("Violet", 37)], choresDue: true));
    }

    [Fact]
    public void WithNothingToDoItIsTheNextVisit()
    {
        Assert.Equal("Violet Later", Picked(Home("Amber", 3), Home("Violet", 20), Home("Room", 60, kind: EstateKind.Apartment)));
        Assert.Equal(string.Empty, Picked(Home("Room", 60, kind: EstateKind.Apartment)));
        Assert.Equal(string.Empty, Picked());
    }

    [Fact]
    public void ASuspendedTimerAsksForNoVisit()
    {
        var pause = new DemolitionPause { From = Now.AddDays(-2) };
        Assert.Equal(string.Empty, Picked(Home("Violet", 40, pauses: pause)));
    }

    [Theory]
    [InlineData("Gilgamesh", 1)] // At home, the trip's own order, with the retainers last.
    [InlineData("", 1)]
    [InlineData("siren", 3)] // Away, what that world has.
    [InlineData("Cactuar", 1)] // Away on a world the trip doesn't need.
    public void TheNextStopIsWhereThePlayerIs(string current, int next)
    {
        (bool, string?)[] stops = [(true, null), (false, null), (false, "Faerie"), (false, "Siren"), (false, "Gilgamesh")];
        Assert.Equal(next, MiniPicks.NextStop(stops, current, "Gilgamesh"));
    }

    [Fact]
    public void TheRetainersAreNextWhenNothingElseIsLeft()
    {
        Assert.Equal(0, MiniPicks.NextStop([(true, null)], "Gilgamesh", "Gilgamesh"));
        Assert.Equal(-1, MiniPicks.NextStop([], "Siren", "Gilgamesh"));
    }
}
