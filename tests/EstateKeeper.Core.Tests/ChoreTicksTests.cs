using EstateKeeper.Core.Estates;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ChoreTicksTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);

    private static Estate Home(params Chore[] chores) => new() { Kind = EstateKind.Apartment, Chores = [.. chores] };

    private static Estate House(params Chore[] chores) => new() { Chores = [.. chores] };

    private static Chore Daily(string title, Housework? ticksOn = null) => new() { Title = title, Every = TimeSpan.FromDays(1), TicksOn = ticksOn };

    [Theory]
    [InlineData(4015, Housework.Garden)]
    [InlineData(4017, Housework.Garden)]
    [InlineData(3448, Housework.Garden)]
    [InlineData(3450, Housework.Garden)]
    [InlineData(4466, Housework.Chocobo)]
    [InlineData(4495, Housework.Chocobo)]
    [InlineData(4474, Housework.Stable)]
    [InlineData(4472, Housework.None)] // The stable was clean already.
    [InlineData(4464, Housework.None)] // The chocobo is resting, so nothing was trained.
    [InlineData(4016, Housework.None)] // Fertilizing a crop doesn't water it.
    [InlineData(4025, Housework.None)]
    public void OnlyWorkThatWasDoneCounts(uint message, Housework work) => Assert.Equal(work, HouseworkSigns.OfMessage(message));

    [Fact]
    public void OnlyTheChoresItsForAreTicked()
    {
        var (garden, chocobo, own) = (Daily("Tend the garden"), Daily("Train and feed chocobos"), Daily("Water the garden patch"));
        Assert.True(ChoreTicks.Seen(new HouseworkSeen(Housework.Garden, [Home(garden, chocobo, own)], Now)));
        Assert.Equal(Now, garden.LastDoneAt);
        Assert.Null(chocobo.LastDoneAt);

        // A chore the player named before this existed stays theirs to tick.
        Assert.Null(own.LastDoneAt);
    }

    [Fact]
    public void WhatIsSavedWinsOverTheName()
    {
        var (off, on) = (Daily("Tend the garden", Housework.None), Daily("Say hello to the plants", Housework.Garden));
        Assert.True(ChoreTicks.Seen(new HouseworkSeen(Housework.Garden, [Home(off, on)], Now)));
        Assert.Null(off.LastDoneAt);
        Assert.Equal(Now, on.LastDoneAt);
    }

    [Fact]
    public void AChoreOfThePlayersOwnOnlyAsks()
    {
        var chore = Daily("Water the garden patch");
        chore.LastDoneAt = Now.AddDays(-2);
        Assert.Equal(("Every day", false), ChoreText.About(chore, Now, TimeZoneInfo.Utc));
        Assert.True(ChoreTicks.Seen(new HouseworkSeen(Housework.Garden, [Home(chore)], Now)));
        Assert.Equal(Now.AddDays(-2), chore.LastDoneAt);
        Assert.Equal(("You tended a crop at 9:00 AM. Was that it?", true), ChoreText.About(chore, Now.AddMinutes(5), TimeZoneInfo.Utc));

        // Ticking it answers, and what's done doesn't ask again.
        ChoreTicks.Tick(chore, Now.AddMinutes(6));
        Assert.Equal(("Every day", false), ChoreText.About(chore, Now.AddMinutes(7), TimeZoneInfo.Utc));
        Assert.False(ChoreTicks.Seen(new HouseworkSeen(Housework.Garden, [Home(chore)], Now.AddMinutes(8))));
    }

    [Fact]
    public void AChoreThatIsAboutSomethingElseNeverAsks()
    {
        var chore = Daily("Host the book club");
        Assert.False(ChoreTicks.Seen(new HouseworkSeen(Housework.Garden, [Home(chore)], Now)));
        Assert.Equal(("Every day", false), ChoreText.About(chore, Now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void WhatTickedItselfSaysWhen()
    {
        var chore = Daily("Tend the garden");
        Assert.Equal(("Automatic, every day", false), ChoreText.About(chore, Now, TimeZoneInfo.Utc));
        ChoreTicks.Tick(chore, Now);
        Assert.Equal(("Automatic, done at 9:00 AM", false), ChoreText.About(chore, Now.AddHours(1), TimeZoneInfo.Utc));
    }

    [Fact]
    public void AWholePatchIsSavedOnceAMinute()
    {
        var home = Home(Daily("Tend the garden"));
        Assert.True(ChoreTicks.Seen(new HouseworkSeen(Housework.Garden, [home], Now)));
        Assert.False(ChoreTicks.Seen(new HouseworkSeen(Housework.Garden, [home], Now.AddSeconds(4))));
        Assert.True(ChoreTicks.Seen(new HouseworkSeen(Housework.Garden, [home], Now.AddMinutes(2))));
    }

    [Fact]
    public void TheMailAndTheRetainersTogetherNeedBoth()
    {
        var chore = Daily("Check the mail and retainers");
        Assert.True(ChoreTicks.Seen(new HouseworkSeen(Housework.Mail, [Home(chore)], Now)));
        Assert.Null(chore.LastDoneAt);
        Assert.False(ChoreTicks.Seen(new HouseworkSeen(Housework.Mail, [Home(chore)], Now.AddMinutes(5))));
        Assert.True(ChoreTicks.Seen(new HouseworkSeen(Housework.Retainers, [Home(chore)], Now.AddHours(3))));
        Assert.Equal(Now.AddHours(3), chore.LastDoneAt);

        // The next round needs both again.
        Assert.True(ChoreTicks.Seen(new HouseworkSeen(Housework.Retainers, [Home(chore)], Now.AddHours(30))));
        Assert.Equal(Now.AddHours(3), chore.LastDoneAt);
    }

    [Fact]
    public void AHalfFromAnEarlierRoundDoesntCount()
    {
        var chore = Daily("Check the mail and retainers");
        ChoreTicks.Seen(new HouseworkSeen(Housework.Mail, [Home(chore)], Now));
        ChoreTicks.Seen(new HouseworkSeen(Housework.Retainers, [Home(chore)], Now.AddDays(3)));
        Assert.Null(chore.LastDoneAt);
        ChoreTicks.Seen(new HouseworkSeen(Housework.Mail, [Home(chore)], Now.AddDays(3).AddHours(1)));
        Assert.Equal(Now.AddDays(3).AddHours(1), chore.LastDoneAt);
    }

    [Fact]
    public void TakingATickAwayGoesBackToBeforeThisRound()
    {
        var chore = Daily("Tend the garden");
        chore.LastDoneAt = Now.AddDays(-2);
        ChoreTicks.Seen(new HouseworkSeen(Housework.Garden, [Home(chore)], Now));
        ChoreTicks.Seen(new HouseworkSeen(Housework.Garden, [Home(chore)], Now.AddMinutes(3)));
        ChoreTicks.Untick(chore);
        Assert.Equal(Now.AddDays(-2), chore.LastDoneAt);
        Assert.True(chore.IsDue(Now));

        // Also when it was done once more later in the round.
        ChoreTicks.Tick(chore, Now);
        ChoreTicks.Tick(chore, Now.AddHours(20));
        ChoreTicks.Untick(chore);
        Assert.True(chore.IsDue(Now.AddHours(20)));
    }

    [Fact]
    public void EverySuggestionTicksItselfAndSaysSo()
    {
        foreach (var suggestion in ChoreTicks.Suggestions)
        {
            var chore = suggestion.ToChore();
            Assert.NotNull(ChoreTicks.About(chore));
            Assert.True(ChoreTicks.Seen(new HouseworkSeen(suggestion.Work, [Home(chore)], Now)));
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
        // A house has its visit timer, so only the others are told to visit.
        Assert.DoesNotContain(ChoreTicks.NotYet(House()), s => s.Work == Housework.Visit);
        Assert.Equal(ChoreTicks.Suggestions, ChoreTicks.NotYet(Home(Daily("Water the garden patch"))));
        Assert.Equal(["Train and feed chocobos", "Clean the stable"], ChoreTicks.NotYet(House(Daily("Roses", Housework.Garden), Daily("Check the mail and retainers"))).Select(s => s.Title));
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
