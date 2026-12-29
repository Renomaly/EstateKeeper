using System.Globalization;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>Reminders come at the time that was asked for (DalamudQA, 2026-12-29: "tomorrow at 9am" became now and a day).</summary>
public class AskedTimeTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("There", TimeSpan.FromHours(11), "There", "There");

    // Tuesday 29 December 2026, 12:04 PM there.
    private static readonly DateTimeOffset Noon = new(2026, 12, 29, 12, 4, 0, TimeSpan.FromHours(11));

    /// <summary>What was found in the game, word for word.</summary>
    [Theory]
    [InlineData("remind me to water my garden tomorow at 9am", "2026-12-30 09:00", "water my garden")]
    [InlineData("remind me tomorrow at 9am to water my garden", "2026-12-30 09:00", "water my garden")]
    [InlineData("remind me to water my garden at 9pm", "2026-12-29 21:00", "water my garden")]
    [InlineData("remind me in 2 hours to check the mail", "2026-12-29 14:04", "check the mail")]

    // The time of day in all its forms.
    [InlineData("Remind me at 9 PM to enter the lottery", "2026-12-29 21:00", "enter the lottery")]
    [InlineData("remind me at 9:30pm to water", "2026-12-29 21:30", "water")]
    [InlineData("remind me at 9.30 pm to water", "2026-12-29 21:30", "water")]
    [InlineData("remind me at 9 p.m. to water", "2026-12-29 21:00", "water")]
    [InlineData("remind me at 9p.m. to water", "2026-12-29 21:00", "water")]
    [InlineData("remind me at 21:15 to water", "2026-12-29 21:15", "water")]
    [InlineData("remind me to water at 9 o'clock", "2026-12-29 21:00", "water")]
    [InlineData("remind me to water at nine", "2026-12-29 21:00", "water")]
    [InlineData("remind me to water at 1", "2026-12-29 13:00", "water")]
    [InlineData("remind me to water at 12", "2026-12-30 00:00", "water")]
    [InlineData("remind me at half past eight to water", "2026-12-29 20:30", "water")]
    [InlineData("remind me at quarter to 7 to water", "2026-12-29 18:45", "water")]
    [InlineData("remind me 9pm water garden", "2026-12-29 21:00", "water garden")]
    [InlineData("set a reminder for 9pm to water", "2026-12-29 21:00", "water")]
    [InlineData("tell me when it's 9pm", "2026-12-29 21:00", "")]
    [InlineData("remind me at noon to water", "2026-12-30 12:00", "water")]
    [InlineData("remind me at midnight to harvest", "2026-12-30 00:00", "harvest")]
    [InlineData("remind me at 9pm server time to water", "2026-12-30 08:00", "water")]

    // One that has gone by today is tomorrow's.
    [InlineData("remind me at 9am to water", "2026-12-30 09:00", "water")]
    [InlineData("remind me in the morning to water", "2026-12-30 09:00", "water")]

    // Days, with and without a time.
    [InlineData("remind me tomorrow to enter the lottery", "2026-12-30 12:04", "enter the lottery")]
    [InlineData("remind me tomorrow morning to water", "2026-12-30 09:00", "water")]
    [InlineData("remind me tomorrow evening at 8 to water", "2026-12-30 20:00", "water")]
    [InlineData("remind me tomorrow at 9 to water", "2026-12-30 09:00", "water")]
    [InlineData("remind me tomorrow at 3 to water", "2026-12-30 15:00", "water")]
    [InlineData("remind me to water at 10am tomorrow", "2026-12-30 10:00", "water")]
    [InlineData("remind me the day after tomorrow at 7pm to water", "2026-12-31 19:00", "water")]
    [InlineData("remind me tonight to water", "2026-12-29 20:00", "water")]
    [InlineData("remind me tonight at 11 to water", "2026-12-29 23:00", "water")]
    [InlineData("remind me tonight at 1 to water", "2026-12-30 01:00", "water")]
    [InlineData("remind me on friday to enter", "2027-01-01 12:04", "enter")]
    [InlineData("remind me on Friday at 6pm to enter", "2027-01-01 18:00", "enter")]
    [InlineData("remind me fri 6pm to enter", "2027-01-01 18:00", "enter")]
    [InlineData("remind me on tuesday at 9am to enter", "2027-01-05 09:00", "enter")]
    [InlineData("remind me on tuesday at 6pm to enter", "2026-12-29 18:00", "enter")]
    [InlineData("remind me next tuesday at 6pm to enter", "2027-01-05 18:00", "enter")]
    [InlineData("remind me next tuesday to enter", "2027-01-05 12:04", "enter")]
    [InlineData("remind me next friday at half past 8 to enter", "2027-01-01 08:30", "enter")]
    [InlineData("remind me on 5 January at 9am to claim", "2027-01-05 09:00", "claim")]
    [InlineData("remind me on jan 5th to claim", "2027-01-05 12:04", "claim")]
    [InlineData("remind me next week at 9am to visit", "2027-01-05 09:00", "visit")]
    [InlineData("remind me in 3 days at 9pm to visit", "2027-01-01 21:00", "visit")]

    // How long from now.
    [InlineData("remind me in half an hour to water", "2026-12-29 12:34", "water")]
    [InlineData("remind me in an hour and a half to water", "2026-12-29 13:34", "water")]
    [InlineData("remind me in 2 and a half hours to water", "2026-12-29 14:34", "water")]
    [InlineData("remind me in 1 hour and 30 minutes to water", "2026-12-29 13:34", "water")]
    [InlineData("remind me in 45 mins to water", "2026-12-29 12:49", "water")]
    [InlineData("remind me in 2h to water", "2026-12-29 14:04", "water")]
    [InlineData("remind me in a couple of hours to water", "2026-12-29 14:04", "water")]
    [InlineData("remind me to water in thirty minutes", "2026-12-29 12:34", "water")]
    [InlineData("remind me 2 hours from now to water", "2026-12-29 14:04", "water")]
    [InlineData("remind me in 2 days to water", "2026-12-31 12:04", "water")]

    // It's about anything, and stays as it was written.
    [InlineData("Remind me tomorrow at 9am to check Frostlantern's shopping list", "2026-12-30 09:00", "check Frostlantern's shopping list")]
    [InlineData("remind me at 8pm to do my raid", "2026-12-29 20:00", "do my raid")]
    [InlineData("remind me at 8pm to buy 5 onions", "2026-12-29 20:00", "buy 5 onions")]
    [InlineData("remind me tomorrow at 9am, please, to turn off the lights!", "2026-12-30 09:00", "turn off the lights!")]
    public void It_comes_when_it_was_asked_for(string text, string at, string about)
    {
        var asked = QuestionReaderTests.Reader.Read(text);
        Assert.Equal(AskTopic.Remind, asked.Topic);
        var time = asked.When!.At(Noon, Zone).Time;
        Assert.Equal((at, about), (time.ToOffset(Noon.Offset).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), asked.Rest));
    }

    /// <summary>A number that's no time stays what it is.</summary>
    [Theory]
    [InlineData("remind me when my onions are ready")]
    [InlineData("remind me to water my garden")]
    [InlineData("remind me when entries close")]
    [InlineData("alert me when a medium plot opens in the mist")]
    [InlineData("alert me about plots with less than 3 bids")]
    [InlineData("notify me about plots at 4 million")]
    [InlineData("remind me about 3 onions")]
    [InlineData("remind me every day to water my garden")]
    public void What_names_no_time_has_none(string text) => Assert.Null(QuestionReaderTests.Reader.Read(text).When);

    /// <summary>"Don't remind me tomorrow" asks for nothing.</summary>
    [Theory]
    [InlineData("don't remind me tomorrow at 9am")]
    [InlineData("what will be ready tomorrow at 9am")]
    [InlineData("what if I water tomorrow at 9pm")]
    public void What_asks_for_no_reminder_gets_none(string text) => Assert.Null(QuestionReaderTests.Reader.Read(text).When);

    [Fact]
    public void It_says_when_today_is_too_late()
    {
        static (string, bool) At(string text, DateTimeOffset now)
        {
            var (time, over) = QuestionReaderTests.Reader.Read(text).When!.At(now, Zone);
            return (QuestionReaderTests.Reader.Read(text).When!.Spoken(time, new GardenClock(now, Zone)), over);
        }

        Assert.Equal(("tomorrow at 9 AM", true), At("remind me today at 9am", Noon));
        Assert.Equal(("tomorrow at 9 AM", true), At("remind me at 9am", Noon));
        Assert.Equal(("tomorrow at 9 AM", false), At("remind me tomorrow at 9am", Noon));
        Assert.Equal(("tonight at 9 PM", false), At("remind me at 9pm", Noon));
        Assert.Equal(("on Tue 5 Jan at 9 AM", false), At("remind me next week at 9am", Noon));

        // Late in the evening "at 9" is the next morning, and "tonight" is soon.
        var late = Noon.AddHours(10);
        Assert.Equal(("tomorrow at 9 PM", true), At("remind me at 9pm", late));
        Assert.Equal(("tomorrow at 9 AM", false), At("remind me at 9", late));
        Assert.Equal(("tonight at 11:04 PM", false), At("remind me tonight", late));
    }

    [Fact]
    public void Something_that_comes_again_is_known_as_such()
    {
        var time = QuestionReaderTests.Reader.Read("remind me every day at 9am to water").When!;
        Assert.True(time.Again);
        Assert.Equal(new DateTimeOffset(2026, 12, 30, 9, 0, 0, Zone.BaseUtcOffset), time.At(Noon, Zone).Time);
        var week = QuestionReaderTests.Reader.Read("remind me every friday at 9am to water").When!;
        Assert.Equal((true, new DateTimeOffset(2027, 1, 1, 9, 0, 0, Zone.BaseUtcOffset)), (week.Again, week.At(Noon, Zone).Time));
        Assert.False(QuestionReaderTests.Reader.Read("remind me tomorrow at 9am").When!.Again);
    }

    /// <summary>Every full and half hour, said in four ways at every hour of a day, is that time and never one that has gone by.</summary>
    [Fact]
    public void Every_time_of_day_is_kept()
    {
        for (var hour = 0; hour < 24; hour++)
        {
            var now = Noon.AddHours(hour);
            for (var half = 0; half < 48; half++)
            {
                var clock = new TimeOnly(half / 2, half % 2 * 30);
                foreach (var form in new[] { "h:mmtt", "h:mm tt", "HH:mm" })
                {
                    var said = clock.ToString(form, CultureInfo.InvariantCulture).ToLowerInvariant();
                    var next = QuestionReaderTests.Reader.Read($"remind me at {said} to water").When!.At(now, Zone).Time;
                    var there = next.ToOffset(Zone.BaseUtcOffset);
                    Assert.True(next > now && next <= now.AddDays(1), said);

                    // "09:30" can be the evening too when nothing says which.
                    Assert.True(there.Hour == clock.Hour || (form == "HH:mm" && clock.Hour is >= 1 and <= 12 && there.Hour % 12 == clock.Hour % 12), $"{said} at {now}: {there}");
                    Assert.Equal(clock.Minute, there.Minute);
                    var tomorrow = QuestionReaderTests.Reader.Read($"remind me tomorrow at {said} to water").When!.At(now, Zone).Time.ToOffset(Zone.BaseUtcOffset);
                    Assert.Equal(1, (tomorrow.Date - now.Date).Days);
                }
            }
        }
    }

    /// <summary>When the clocks go forward, the hour that isn't there comes an hour later.</summary>
    [Fact]
    public void A_clock_change_loses_no_reminder()
    {
        var spring = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 10), TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 11, 10));
        var zone = TimeZoneInfo.CreateCustomTimeZone("Changes", TimeSpan.FromHours(-5), "Changes", "Changes", "Changes, summer", [spring]);
        DateTimeOffset before = new(2027, 3, 9, 12, 0, 0, TimeSpan.FromHours(-5));
        Assert.Equal(new DateTimeOffset(2027, 3, 10, 9, 0, 0, TimeSpan.FromHours(-4)), QuestionReaderTests.Reader.Read("remind me tomorrow at 9am").When!.At(before, zone).Time);
        Assert.Equal(new DateTimeOffset(2027, 3, 10, 3, 30, 0, TimeSpan.FromHours(-4)), QuestionReaderTests.Reader.Read("remind me tomorrow at 2:30am").When!.At(before, zone).Time);
    }
}
