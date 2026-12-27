using EstateKeeper.Core.Estates;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class GameDayTests
{
    // Six hours before the daily reset.
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Reset = new(2026, 12, 28, 15, 0, 0, TimeSpan.Zero);

    private static DayCount Count(int quests, params byte[] roulettes) => new(1, roulettes, quests, Now);

    private static Chore Roulettes() => new() { Title = "Daily roulettes", TicksOn = Housework.Roulettes, Roulettes = [5, 1, 6], Remind = true };

    private static Chore Quests(int? enough = null) => new() { Title = "Tribal quests", TicksOn = Housework.SocietyQuests, Quests = enough };

    [Fact]
    public void TheDayBeginsAtTheReset()
    {
        Assert.Equal(Reset, GameDay.After(Now));
        Assert.Equal(Reset.AddDays(1), GameDay.After(Reset));
        Assert.Equal(Reset.AddDays(1), GameDay.After(Reset.AddHours(10)));
    }

    [Fact]
    public void OnlyThePickedRoulettesCount()
    {
        var chore = Roulettes();
        Assert.False(ChoreTicks.Counted([chore], Count(0, 1, 15), Now));
        var progress = GameDay.Progress(chore, Count(0, 1, 15), Now)!.Value;
        Assert.Equal((ChoreState.Due, "1 of 3 done", "Automatic, Expert and Trials left"), ChoreText.Counted(progress, Now, TimeZoneInfo.Utc));

        Assert.True(ChoreTicks.Counted([chore], Count(0, 1, 5, 6), Now));
        Assert.False(chore.IsDue(Reset.AddMinutes(-1)));
        Assert.True(chore.IsDue(Reset));
        Assert.Equal((ChoreState.Done, "done today", "Automatic, starts over at 3:00 PM"), ChoreText.Counted(GameDay.Progress(chore, Count(0, 1, 5, 6), Now)!.Value, Now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void ManyLeftAreCounted()
    {
        var chore = Roulettes();
        chore.Roulettes = [5, 1, 6, 3, 15];
        Assert.Equal("Automatic, Expert, Leveling and 3 more left", ChoreText.Counted(GameDay.Progress(chore, Count(0), Now)!.Value, Now, TimeZoneInfo.Utc).About);
    }

    [Fact]
    public void QuestsAreDoneAtThePlayersOwnNumber()
    {
        var (all, three) = (Quests(), Quests(3));
        Assert.True(ChoreTicks.Counted([all, three], Count(9), Now));
        Assert.True(all.IsDue(Now));
        Assert.False(three.IsDue(Now));
        Assert.Equal((ChoreState.Due, "9 of 12 done", "Automatic, until 3:00 PM"), ChoreText.Counted(GameDay.Progress(all, Count(9), Now)!.Value, Now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void AnotherCharacterHasTheirOwnDay()
    {
        var chore = Quests();
        ChoreTicks.Counted([chore], Count(12), Now);
        Assert.False(chore.IsDue(Now));
        Assert.True(ChoreTicks.Counted([chore], new DayCount(2, [], 4, Now), Now));
        Assert.True(chore.IsDue(Now));
    }

    [Fact]
    public void YesterdaysCountIsNotTodays()
    {
        var last = Count(12, 1, 5);
        Assert.Null(GameDay.Progress(Quests(), last, Reset));
        Assert.True(GameDay.Trust(null, last));
        Assert.True(GameDay.Trust(last, last with { At = Reset.AddMinutes(-1) }));

        // The game still holds yesterday's.
        Assert.False(GameDay.Trust(last, last with { At = Reset.AddSeconds(5) }));
        Assert.True(GameDay.Trust(last, last with { At = Reset.AddSeconds(5), Quests = 0 }));
        Assert.True(GameDay.Trust(last, new DayCount(1, [], 0, Reset.AddSeconds(5))));
        Assert.True(GameDay.Trust(last, last with { At = Reset.AddSeconds(5), Character = 2 }));
    }

    [Fact]
    public void TheReminderComesWithTheReset()
    {
        var chore = Roulettes();
        Assert.Empty(ChoreTicks.CameDue([chore], Now, Now.AddHours(1)));
        Assert.Single(ChoreTicks.CameDue([chore], Reset.AddSeconds(-5), Reset));
        Assert.Empty(ChoreTicks.CameDue([chore], Reset, Reset.AddSeconds(5)));
    }
}
