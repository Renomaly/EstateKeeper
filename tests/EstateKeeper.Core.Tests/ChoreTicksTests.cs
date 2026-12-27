using EstateKeeper.Core.Estates;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ChoreTicksTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);

    private static Estate Home(params Chore[] chores) => new() { Chores = [.. chores] };

    private static Chore Daily(string title, ChoreWork? ticksOn = null) => new() { Title = title, Every = TimeSpan.FromDays(1), TicksOn = ticksOn };

    [Theory]
    [InlineData(4015, ChoreWork.Garden)]
    [InlineData(4017, ChoreWork.Garden)]
    [InlineData(3448, ChoreWork.Garden)]
    [InlineData(3450, ChoreWork.Garden)]
    [InlineData(4466, ChoreWork.Chocobo)]
    [InlineData(4495, ChoreWork.Chocobo)]
    [InlineData(4474, ChoreWork.Stable)]
    [InlineData(4472, ChoreWork.None)] // The stable was clean already.
    [InlineData(4464, ChoreWork.None)] // The chocobo is resting, so nothing was trained.
    [InlineData(4016, ChoreWork.None)] // Fertilizing a crop doesn't water it.
    [InlineData(4025, ChoreWork.None)]
    public void OnlyWorkThatWasDoneCounts(uint message, ChoreWork work) => Assert.Equal(work, ChoreTicks.OfMessage(message));

    [Fact]
    public void OnlyTheChoresItsForAreTicked()
    {
        var (garden, chocobo, own) = (Daily("Tend the garden"), Daily("Train and feed chocobos"), Daily("Water the garden patch"));
        Assert.True(ChoreTicks.Seen([Home(garden, chocobo, own)], ChoreWork.Garden, Now));
        Assert.Equal(Now, garden.LastDoneAt);
        Assert.Null(chocobo.LastDoneAt);

        // A chore the player named before this existed stays theirs to tick.
        Assert.Null(own.LastDoneAt);
    }

    [Fact]
    public void WhatIsSavedWinsOverTheName()
    {
        var (off, on) = (Daily("Tend the garden", ChoreWork.None), Daily("Say hello to the plants", ChoreWork.Garden));
        Assert.True(ChoreTicks.Seen([Home(off, on)], ChoreWork.Garden, Now));
        Assert.Null(off.LastDoneAt);
        Assert.Equal(Now, on.LastDoneAt);
    }

    [Fact]
    public void AWholePatchIsSavedOnceAMinute()
    {
        var home = Home(Daily("Tend the garden"));
        Assert.True(ChoreTicks.Seen([home], ChoreWork.Garden, Now));
        Assert.False(ChoreTicks.Seen([home], ChoreWork.Garden, Now.AddSeconds(4)));
        Assert.True(ChoreTicks.Seen([home], ChoreWork.Garden, Now.AddMinutes(2)));
    }

    [Fact]
    public void TheMailAndTheRetainersTogetherNeedBoth()
    {
        var chore = Daily("Check the mail and retainers");
        Assert.True(ChoreTicks.Seen([Home(chore)], ChoreWork.Mail, Now));
        Assert.Null(chore.LastDoneAt);
        Assert.False(ChoreTicks.Seen([Home(chore)], ChoreWork.Mail, Now.AddMinutes(5)));
        Assert.True(ChoreTicks.Seen([Home(chore)], ChoreWork.Retainers, Now.AddHours(3)));
        Assert.Equal(Now.AddHours(3), chore.LastDoneAt);

        // The next round needs both again.
        Assert.True(ChoreTicks.Seen([Home(chore)], ChoreWork.Retainers, Now.AddHours(30)));
        Assert.Equal(Now.AddHours(3), chore.LastDoneAt);
    }

    [Fact]
    public void AHalfFromAnEarlierRoundDoesntCount()
    {
        var chore = Daily("Check the mail and retainers");
        ChoreTicks.Seen([Home(chore)], ChoreWork.Mail, Now);
        ChoreTicks.Seen([Home(chore)], ChoreWork.Retainers, Now.AddDays(3));
        Assert.Null(chore.LastDoneAt);
        ChoreTicks.Seen([Home(chore)], ChoreWork.Mail, Now.AddDays(3).AddHours(1));
        Assert.Equal(Now.AddDays(3).AddHours(1), chore.LastDoneAt);
    }

    [Fact]
    public void TakingATickAwayGoesBackToBeforeThisRound()
    {
        var chore = Daily("Tend the garden");
        chore.LastDoneAt = Now.AddDays(-2);
        ChoreTicks.Seen([Home(chore)], ChoreWork.Garden, Now);
        ChoreTicks.Seen([Home(chore)], ChoreWork.Garden, Now.AddMinutes(3));
        ChoreTicks.Untick(chore);
        Assert.Equal(Now.AddDays(-2), chore.LastDoneAt);
        Assert.True(chore.IsDue(Now));
    }

    [Fact]
    public void EverySuggestionTicksItselfAndSaysSo()
    {
        foreach (var suggestion in ChoreTicks.Suggestions)
        {
            var chore = suggestion.ToChore();
            Assert.NotNull(ChoreTicks.About(chore));
            Assert.True(ChoreTicks.Seen([Home(chore)], suggestion.Work, Now));
            Assert.Equal(Now, chore.LastDoneAt);

            // One added by its name in an earlier release does too, and another name keeps what's saved.
            Assert.Equal(suggestion.Work, ChoreTicks.WorkOf(Daily(suggestion.Title)));
            chore.Title = "Something else";
            Assert.Equal(suggestion.Work, ChoreTicks.WorkOf(chore));
        }

        Assert.Null(ChoreTicks.About(Daily("Host the book club")));
    }

    [Fact]
    public void WhatAHomeHasIsNotSuggestedAgain()
    {
        Assert.Equal(ChoreTicks.Suggestions, ChoreTicks.NotYet(Home(Daily("Water the garden patch"))));
        Assert.Equal(["Train and feed chocobos", "Clean the stable"], ChoreTicks.NotYet(Home(Daily("Roses", ChoreWork.Garden), Daily("Check the mail and retainers"))).Select(s => s.Title));
    }

    [Fact]
    public void ACharactersHomesAreTheirOwnTheirCompanysAndSharedOnes()
    {
        var own = new Estate { Kind = EstateKind.Apartment, OwnerCharacterId = 1, World = "Adamantoise", Ward = 3, Room = 7 };
        var company = new Estate { Kind = EstateKind.FreeCompanyHouse, OwnerCharacterId = 2, Members = [1, 2] };
        var other = new Estate { Kind = EstateKind.PersonalHouse, OwnerCharacterId = 2 };
        var theirs = new Estate { Kind = EstateKind.PersonalHouse, OwnerCharacterId = 9, Members = [1] };
        var book = new EstateBook([own, company, other], shared: [theirs]);
        Assert.Equal([own, company, theirs], book.HomesOf(1));
        Assert.Empty(book.HomesOf(0));
        Assert.Same(own, book.ApartmentIn("adamantoise", own.District, 3, 1));
        Assert.Null(book.ApartmentIn("Adamantoise", own.District, 4, 1));
        Assert.Null(book.ApartmentIn("Adamantoise", own.District, 3, 2));
    }
}
