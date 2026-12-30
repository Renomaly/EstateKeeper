using EstateKeeper.Core.Estates;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ChoreTicksTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);

    private static readonly Estate House = new() { Nickname = "Amberdome" };
    private static readonly Estate Room = new() { Kind = EstateKind.Apartment, Nickname = "Harbour loft" };

    private static HouseworkSeen At(Housework work, DateTimeOffset now, params Estate[] homes) => new(work, homes, now);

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
        Assert.True(ChoreTicks.Seen([garden, chocobo, own], At(Housework.Garden, Now)));
        Assert.Equal(Now, garden.LastDoneAt);
        Assert.Null(chocobo.LastDoneAt);

        // A chore the player named before this existed stays theirs to tick.
        Assert.Null(own.LastDoneAt);
    }

    [Fact]
    public void WhatIsSavedWinsOverTheName()
    {
        var (off, on) = (Daily("Tend the garden", Housework.None), Daily("Say hello to the plants", Housework.Garden));
        Assert.True(ChoreTicks.Seen([off, on], At(Housework.Garden, Now)));
        Assert.Null(off.LastDoneAt);
        Assert.Equal(Now, on.LastDoneAt);
    }

    [Fact]
    public void AChoreOfThePlayersOwnOnlyAsks()
    {
        var chore = Daily("Water the garden patch");
        chore.LastDoneAt = Now.AddDays(-2);
        Assert.Equal(("Every day", false), ChoreText.About(chore, Now, TimeZoneInfo.Utc));
        Assert.True(ChoreTicks.Seen([chore], At(Housework.Garden, Now)));
        Assert.Equal(Now.AddDays(-2), chore.LastDoneAt);
        Assert.Equal(("You tended a crop at 9:00 AM. Was that it?", true), ChoreText.About(chore, Now.AddMinutes(5), TimeZoneInfo.Utc));

        // Ticking it answers, and what's done doesn't ask again.
        ChoreTicks.Tick(chore, Now.AddMinutes(6));
        Assert.Equal(("Every day", false), ChoreText.About(chore, Now.AddMinutes(7), TimeZoneInfo.Utc));
        Assert.False(ChoreTicks.Seen([chore], At(Housework.Garden, Now.AddMinutes(8))));
    }

    [Fact]
    public void AChoreThatIsAboutSomethingElseNeverAsks()
    {
        var chore = Daily("Host the book club");
        Assert.False(ChoreTicks.Seen([chore], At(Housework.Garden, Now)));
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
        Chore[] chores = [Daily("Tend the garden")];
        Assert.True(ChoreTicks.Seen(chores, At(Housework.Garden, Now)));
        Assert.False(ChoreTicks.Seen(chores, At(Housework.Garden, Now.AddSeconds(4))));
        Assert.True(ChoreTicks.Seen(chores, At(Housework.Garden, Now.AddMinutes(2))));
    }

    [Fact]
    public void TheMailAndTheRetainersTogetherNeedBoth()
    {
        var chore = Daily("Check the mail and retainers");
        Assert.True(ChoreTicks.Seen([chore], At(Housework.Mail, Now)));
        Assert.Null(chore.LastDoneAt);
        Assert.False(ChoreTicks.Seen([chore], At(Housework.Mail, Now.AddMinutes(5))));
        Assert.True(ChoreTicks.Seen([chore], At(Housework.Retainers, Now.AddHours(3))));
        Assert.Equal(Now.AddHours(3), chore.LastDoneAt);

        // The next round needs both again.
        Assert.True(ChoreTicks.Seen([chore], At(Housework.Retainers, Now.AddHours(30))));
        Assert.Equal(Now.AddHours(3), chore.LastDoneAt);
    }

    [Fact]
    public void TheMailIsNoLongerSuggestedButStillTicksForWhoHasIt()
    {
        Assert.DoesNotContain(ChoreTicks.Suggestions, s => (s.Work & Housework.Mail) != 0);
        foreach (var chore in new[] { Daily("Check the mail", Housework.Mail), Daily("Check the mail") })
        {
            Assert.NotNull(ChoreTicks.About(chore));
            Assert.True(ChoreTicks.Seen([chore], At(Housework.Mail, Now)));
            Assert.Equal(Now, chore.LastDoneAt);
        }
    }

    [Fact]
    public void AHalfFromAnEarlierRoundDoesntCount()
    {
        var chore = Daily("Check the mail and retainers");
        ChoreTicks.Seen([chore], At(Housework.Mail, Now));
        ChoreTicks.Seen([chore], At(Housework.Retainers, Now.AddDays(3)));
        Assert.Null(chore.LastDoneAt);
        ChoreTicks.Seen([chore], At(Housework.Mail, Now.AddDays(3).AddHours(1)));
        Assert.Equal(Now.AddDays(3).AddHours(1), chore.LastDoneAt);
    }

    [Fact]
    public void TakingATickAwayGoesBackToBeforeThisRound()
    {
        var chore = Daily("Tend the garden");
        chore.LastDoneAt = Now.AddDays(-2);
        ChoreTicks.Seen([chore], At(Housework.Garden, Now));
        ChoreTicks.Seen([chore], At(Housework.Garden, Now.AddMinutes(3)));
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
            Assert.True(ChoreTicks.Seen([chore], At(suggestion.Work, Now)));
            Assert.Equal(Now, chore.LastDoneAt);

            // One added by its name in an earlier release does too, and another name keeps what's saved.
            Assert.Equal(GameDay.Counts(suggestion.Work) ? Housework.None : suggestion.Work, ChoreTicks.WorkOf(Daily(suggestion.Title)));
            chore.Title = "Something else";
            Assert.Equal(suggestion.Work, ChoreTicks.WorkOf(chore));
        }

        Assert.Null(ChoreTicks.About(Daily("Host the book club")));
    }

    [Fact]
    public void WhatTheListHasIsNotSuggestedAgain()
    {
        Assert.Equal(ChoreTicks.Suggestions, ChoreTicks.NotYet([Daily("Water the garden patch")]));
        Assert.Equal(["Daily roulettes", "Tribal quests", "Train and feed chocobos", "Clean the stable"], ChoreTicks.NotYet([Daily("Roses", Housework.Garden), Daily("Check the mail and retainers")]).Select(s => s.Title));
    }

    [Fact]
    public void AChoreForOneHomeIsOnlyDoneThere()
    {
        var (any, here) = (Daily("Tend the garden"), Daily("Tend the garden"));
        here.HomeId = House.Id;
        Assert.True(ChoreTicks.Seen([any, here], At(Housework.Garden, Now, Room)));
        Assert.Equal((Now, null), (any.LastDoneAt, here.LastDoneAt));
        Assert.True(ChoreTicks.Seen([any, here], At(Housework.Garden, Now.AddHours(1), House)));
        Assert.Equal(Now.AddHours(1), here.LastDoneAt);
        Assert.Contains("at this home", ChoreTicks.About(here), StringComparison.Ordinal);
        Assert.True(ChoreTicks.CanHaveHome(here));
        Assert.False(ChoreTicks.CanHaveHome(Daily("Check the mail")));
    }

    [Fact]
    public void TheHomesChoresBecomeOneList()
    {
        var garden = Daily("Tend the garden");
        garden.LastDoneAt = Now.AddHours(-2);
        var other = new Chore { Title = "Tend the garden", Every = TimeSpan.FromDays(3), LastDoneAt = Now.AddDays(-2), Remind = true };
        var (club, dust, dusting) = (Daily("Host the book club"), Daily("Dust"), Daily("dust "));
        var visit = Daily("Visit this home");
        var house = new Estate { Chores = [other, club, dust] };
        var room = new Estate { Chores = [garden, dusting, visit] };
        List<Chore> chores = [];
        Assert.True(ChoreTicks.Gather(chores, [house, room]));
        Assert.Equal([other, club, dust, visit], chores);
        Assert.Equal((null, house.Id, null, room.Id), (other.HomeId, club.HomeId, dust.HomeId, visit.HomeId));

        // The garden was tended two hours ago, comes round each day and still reminds.
        Assert.Equal((Now.AddHours(-2), TimeSpan.FromDays(1), true), (other.LastDoneAt!.Value, other.Every, other.Remind));
        Assert.Empty(house.Chores);
        Assert.False(ChoreTicks.Gather(chores, [house, room]));

        // An older version that ran in between has put one with a home again.
        room.Chores.Add(Daily("Tend the garden"));
        Assert.True(ChoreTicks.Gather(chores, [house, room]));
        Assert.Equal(4, chores.Count);
        Assert.Equal(Now.AddHours(-2), other.LastDoneAt);
    }

    [Fact]
    public void TheOnlyHomeIsNotNamed()
    {
        List<Chore> chores = [];
        ChoreTicks.Gather(chores, [new Estate { Chores = [Daily("Host the book club")] }]);
        Assert.Null(Assert.Single(chores).HomeId);
    }

    [Fact]
    public void RemindersComeWhenAChoreDoes()
    {
        var chore = Daily("Dust");
        (chore.Remind, chore.LastDoneAt) = (true, Now);
        Assert.Single(ChoreTicks.CameDue([chore], Now.AddHours(23), Now.AddHours(25)));
        Assert.Empty(ChoreTicks.CameDue([chore], Now.AddHours(25), Now.AddHours(26)));
        chore.Remind = false;
        Assert.Empty(ChoreTicks.CameDue([chore], Now.AddHours(23), Now.AddHours(25)));
    }

    [Fact]
    public void AReminderLastsUntilItsChoreIsDoneOrDeleted()
    {
        // DalamudQA on PR 157: the card of a chore that had ticked itself stayed on the screen.
        var chore = Daily("Dust");
        chore.LastDoneAt = Now.AddDays(-2);
        Assert.Same(chore, ChoreTicks.StillDue([chore], chore.Id, Now));
        Assert.Null(ChoreTicks.StillDue([], chore.Id, Now));

        ChoreTicks.Tick(chore, Now);
        Assert.Null(ChoreTicks.StillDue([chore], chore.Id, Now));
        ChoreTicks.Untick(chore);
        Assert.Same(chore, ChoreTicks.StillDue([chore], chore.Id, Now));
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
