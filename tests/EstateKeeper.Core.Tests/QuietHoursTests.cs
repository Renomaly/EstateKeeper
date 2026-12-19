using System.Globalization;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Notifications;
using Xunit;

namespace EstateKeeper.Core.Tests;

public sealed class QuietHoursTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Test+11", TimeSpan.FromHours(11), "Test+11", "Test+11");

    // 22:00 to 08:00.
    private static QuietSchedule Night(QuietDays days = QuietDays.All, DateTimeOffset? skipped = null) => new(true, 22 * 60, 8 * 60, days, skipped);

    // Friday 18 Dec 2026, local time in a +11 zone.
    private static DateTimeOffset At(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(11));

    [Fact]
    public void QuietRunsPastMidnight()
    {
        Assert.False(QuietHours.IsQuiet(Night(), At(18, 21, 59), Zone));
        Assert.True(QuietHours.IsQuiet(Night(), At(18, 22), Zone));
        Assert.True(QuietHours.IsQuiet(Night(), At(19, 3), Zone));
        Assert.False(QuietHours.IsQuiet(Night(), At(19, 8), Zone));
        Assert.Equal(new DateTime(2026, 12, 19, 8, 0, 0), QuietHours.QuietUntil(Night(), At(18, 23), Zone));
    }

    [Fact]
    public void OffMeansNeverQuiet()
    {
        Assert.False(QuietHours.IsQuiet(Night() with { Enabled = false }, At(18, 23), Zone));
        Assert.False(QuietHours.IsQuiet(Night(QuietDays.None), At(18, 23), Zone));
    }

    [Fact]
    public void AWindowBelongsToTheDayItStarts()
    {
        // Weeknights only: Friday night runs into Saturday morning, Saturday night is loud.
        var weeknights = Night(QuietDays.Monday | QuietDays.Tuesday | QuietDays.Wednesday | QuietDays.Thursday | QuietDays.Friday);
        Assert.True(QuietHours.IsQuiet(weeknights, At(19, 7), Zone));
        Assert.False(QuietHours.IsQuiet(weeknights, At(19, 23), Zone));
        Assert.False(QuietHours.IsQuiet(weeknights, At(20, 7), Zone));
    }

    [Fact]
    public void SameDayWindowAndWholeDay()
    {
        var afternoon = new QuietSchedule(true, 13 * 60, 15 * 60, QuietDays.All);
        Assert.True(QuietHours.IsQuiet(afternoon, At(18, 14), Zone));
        Assert.False(QuietHours.IsQuiet(afternoon, At(18, 15), Zone));

        var allDay = new QuietSchedule(true, 9 * 60, 9 * 60, QuietDays.Friday);
        Assert.True(QuietHours.IsQuiet(allDay, At(18, 9), Zone));
        Assert.True(QuietHours.IsQuiet(allDay, At(19, 8, 59), Zone));
        Assert.False(QuietHours.IsQuiet(allDay, At(19, 9), Zone));
    }

    [Fact]
    public void NotTonightSkipsOnlyTheCurrentWindow()
    {
        var skip = QuietHours.SkipUntil(Night(), At(18, 23), Zone);
        Assert.Equal(At(19, 8), skip);
        var skipped = Night(skipped: skip);
        Assert.False(QuietHours.IsQuiet(skipped, At(19, 2), Zone));
        Assert.True(QuietHours.IsQuiet(skipped, At(19, 22, 30), Zone));
        Assert.Null(QuietHours.SkipUntil(Night(), At(18, 12), Zone));
    }

    [Fact]
    public void LetThroughOnlyChosenKinds()
    {
        Assert.True(QuietHours.Allows(quiet: false, QuietPass.None, QuietPass.None));
        Assert.False(QuietHours.Allows(quiet: true, QuietPass.HomeAtRisk, QuietPass.None));
        Assert.True(QuietHours.Allows(quiet: true, QuietPass.HomeAtRisk, QuietPass.HomeAtRisk));
        Assert.False(QuietHours.Allows(quiet: true, QuietPass.HomeAtRisk, QuietPass.Visitors));
    }

    [Fact]
    public void OnlyTheLastHourToEnterCanPass()
    {
        var due = At(20, 19);
        Assert.Equal(QuietPass.LastHourToEnter, QuietHours.For(new DeadlineAlert(DeadlineKind.EntryCloses, due, TimeSpan.FromHours(1))));
        Assert.Equal(QuietPass.None, QuietHours.For(new DeadlineAlert(DeadlineKind.EntryCloses, due, TimeSpan.FromDays(1))));
        Assert.Equal(QuietPass.None, QuietHours.For(new DeadlineAlert(DeadlineKind.ResultsClose, due, TimeSpan.FromHours(1))));
    }

    [Fact]
    public void ClockFollowsTheCulture()
    {
        Assert.Equal("22:00", QuietHours.Clock(22 * 60, CultureInfo.GetCultureInfo("en-GB")));
        // ICU puts a narrow no-break space before "PM".
        Assert.Equal("10:00 PM", QuietHours.Clock(22 * 60, CultureInfo.GetCultureInfo("en-US")).Replace("\u202f", " ", StringComparison.Ordinal));
    }

    [Fact]
    public void CatchUpListsWhatWasHeld()
    {
        var (title, body) = QuietHours.CatchUp([("Lottery", "Entries close in 24 hours")]);
        Assert.Equal("1 alert while it was quiet", title);
        Assert.Equal("• Entries close in 24 hours · Lottery", body);

        var many = Enumerable.Range(1, 8).Select(i => ("Saved search", $"Match {i}")).ToList();
        (title, body) = QuietHours.CatchUp(many);
        Assert.Equal("8 alerts while it was quiet", title);
        Assert.EndsWith("and 2 more", body);
        Assert.Equal(7, body.Split('\n').Length);
    }
}
