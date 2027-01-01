using System.Globalization;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Lottery;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The words that stand on a page's picture.</summary>
public sealed class HeaderWordsTests
{
    // The lottery's entries run from 21 Aug 2026 14:59 UTC for five days, then the results for four.
    [Theory]
    [InlineData("2026-08-24T10:59:00Z", false, "2d 4h", "until entries close, Thu 27 Aug at 12:59 AM", "to enter, until Thu 12:59 AM")]
    [InlineData("2026-08-24T10:59:00Z", true, "2d 4h", "until entries close, Thu 27 Aug at 12:59 AM", "to enter, until Thu 12:59 AM")]
    [InlineData("2026-08-30T09:59:00Z", true, "5h", "until results close, Mon 31 Aug at 12:59 AM", "to check results, until Mon 12:59 AM")]
    [InlineData("2026-08-30T09:59:00Z", false, "5h", "until entries open again, Mon 31 Aug at 12:59 AM", "until entries open, Mon 12:59 AM")]
    public void The_lottery_says_what_the_time_is_left_for(string at, bool waiting, string title, string line, string brief)
    {
        var sydney = TimeZoneInfo.CreateCustomTimeZone("ten ahead", TimeSpan.FromHours(10), "ten ahead", "ten ahead");
        var state = new LotteryClock().StateAt(DateTimeOffset.Parse(at, CultureInfo.InvariantCulture));
        Assert.Equal(new HeaderWords(title, line, brief), HeaderWords.Cycle(state, waiting, sydney));
    }

    [Theory]
    [InlineData("2026-08-24T10:59:00Z", 63, 10, 0, 0, "63", "plots taking entries, until Thu 27 Aug at 12:59 AM", "plots taking entries")]
    [InlineData("2026-08-24T10:59:00Z", 1, 10, 0, 0, "1", "plot taking entries, until Thu 27 Aug at 12:59 AM", "plot taking entries")]
    [InlineData("2026-08-24T10:59:00Z", 63, 10, 2, 0, "63", "plots taking entries, until Thu 27 Aug at 12:59 AM, 2 expected", "plots taking entries")]
    [InlineData("2026-08-24T10:59:00Z", 63, 10, 2, 3, "63", "plots taking entries, until Thu 27 Aug at 12:59 AM, 2 expected, 3 unconfirmed", "plots taking entries")]
    [InlineData("2026-08-24T10:59:00Z", 0, 10, 5, 3, "5", "plots expected, until Thu 27 Aug at 12:59 AM, 3 unconfirmed", "plots expected")]
    [InlineData("2026-08-24T10:59:00Z", 0, 10, 0, 0, "No", "plots taking entries right now", "plots taking entries")]
    [InlineData("2026-08-24T10:59:00Z", null, 0, 0, 0, "Looking", "for plots on Gilgamesh", "for plots on Gilgamesh")]
    [InlineData("2026-08-30T09:59:00Z", 40, 10, 0, 0, "10", "plots open next cycle, Mon 31 Aug at 12:59 AM", "plots open next cycle")]
    [InlineData("2026-08-30T09:59:00Z", 40, 10, 0, 3, "10", "plots open next cycle, Mon 31 Aug at 12:59 AM, 3 unconfirmed", "plots open next cycle")]
    [InlineData("2026-08-30T09:59:00Z", 40, 0, 36, 0, "36", "plots expected, Mon 31 Aug at 12:59 AM", "plots expected")]
    [InlineData("2026-08-30T09:59:00Z", 40, 4, 36, 2, "40", "plots expected, Mon 31 Aug at 12:59 AM, 2 unconfirmed", "plots expected")]
    [InlineData("2026-08-30T09:59:00Z", 40, 0, 1, 0, "1", "plot expected, Mon 31 Aug at 12:59 AM", "plot expected")]
    [InlineData("2026-08-30T09:59:00Z", 40, 0, 0, 0, "No", "plots known yet for the next lottery", "plots known yet")]
    [InlineData("2026-08-30T09:59:00Z", 40, 1, 0, 0, "1", "plot opens next cycle, Mon 31 Aug at 12:59 AM", "plot opens next cycle")]
    public void The_plots_say_how_many_there_are_to_enter(string at, int? open, int next, int expected, int unconfirmed, string title, string line, string brief)
    {
        var sydney = TimeZoneInfo.CreateCustomTimeZone("ten ahead", TimeSpan.FromHours(10), "ten ahead", "ten ahead");
        var state = new LotteryClock().StateAt(DateTimeOffset.Parse(at, CultureInfo.InvariantCulture));
        Assert.Equal(new HeaderWords(title, line, brief), HeaderWords.Plots("Gilgamesh", open, next, expected, unconfirmed, state, sydney));
        Assert.Equal("Choose a world to see its plots", HeaderWords.Plots(null, null, 0, 0, 0, state, sydney) is var none ? $"{none.Title} {none.Line}" : string.Empty);
    }

    [Theory]
    [InlineData("2026-08-24T10:59:00Z", true, "Entries opened", "Entries close")]
    [InlineData("2026-08-30T09:59:00Z", true, "Results out", "Results close")]
    [InlineData("2026-08-30T09:59:00Z", false, "Results out", "Entries open")]
    public void The_lotterys_days_say_what_they_count_from_and_to(string at, bool waiting, string from, string to)
    {
        var state = new LotteryClock().StateAt(DateTimeOffset.Parse(at, CultureInfo.InvariantCulture));
        Assert.Equal((from, to), HeaderWords.Ends(state, waiting, counts: false));
        Assert.Equal((from, $"{to} in {PlaceNotes.Left(state.Remaining)}"), HeaderWords.Ends(state, waiting, counts: true));
    }

    [Fact]
    public void Only_a_number_stands_large()
    {
        Assert.True(new HeaderWords("36", "plots expected", string.Empty).Counts);
        Assert.True(new HeaderWords("1d 1h", "until results close", string.Empty).Counts);
        Assert.False(new HeaderWords("No", "plots known yet", string.Empty).Counts);
        Assert.False(new HeaderWords(string.Empty, string.Empty, string.Empty).Counts);
    }

    [Fact]
    public void Homes_name_what_there_is()
    {
        Assert.Equal("Four you own, one shared with you, and two still on paper", HeaderWords.Homes(4, 1, 2).Line);
        Assert.Equal("Four you own, one shared", HeaderWords.Homes(4, 1, 2).Short);
        Assert.Equal("One you own and two still on paper", HeaderWords.Homes(1, 0, 2).Line);
        Assert.Equal("Two still on paper", HeaderWords.Homes(0, 0, 2).Line);
        Assert.Equal("None yet, and you can already plan the first", HeaderWords.Homes(0, 0, 0).Line);
    }

    [Fact]
    public void Shopping_says_how_much_is_left_and_for_whom()
    {
        var words = HeaderWords.Shopping(1184, 5, 1, 4_820_000);
        Assert.Equal("1,184 pieces to buy, for five projects and one list", words.Line);
        Assert.StartsWith("1,184 to buy, about 4", words.Short, StringComparison.Ordinal);
        Assert.Equal("1 piece to buy, for one list", HeaderWords.Shopping(1, 0, 1, 0).Line);
        Assert.Equal("1 piece to buy", HeaderWords.Shopping(1, 0, 1, 0).Short);
        Assert.Equal("Nothing left to buy", HeaderWords.Shopping(0, 0, 0, 0).Line);
    }

    [Fact]
    public void Everything_owned_says_on_whom_it_was_seen()
    {
        var words = HeaderWords.Owned(1204, 186, 5, 7);
        Assert.Equal("1,204 pieces of 186 kinds, on five characters and seven retainers", words.Line);
        Assert.Equal("1,204 pieces, 186 kinds", words.Short);
        Assert.Equal("1 piece of 1 kind, on one character", HeaderWords.Owned(1, 1, 1, 0).Line);
        Assert.Equal("12 pieces of 3 kinds", HeaderWords.Owned(12, 3, 0, 0).Line);
        Assert.Equal("Nothing seen yet", HeaderWords.Owned(0, 0, 0, 0).Short);
    }

    [Fact]
    public void The_address_book_counts_in_words()
    {
        Assert.Equal("Three homes and venues to visit", HeaderWords.AddressBook(3).Line);
        Assert.Equal("One home or venue to visit", HeaderWords.AddressBook(1).Line);
        Assert.Equal("Nothing saved yet", HeaderWords.AddressBook(0).Short);
    }

    [Theory]
    [InlineData(0, "no")]
    [InlineData(12, "twelve")]
    [InlineData(13, "13")]
    [InlineData(1204, "1,204")]
    public void Small_numbers_are_words(int number, string words) => Assert.Equal(words, HeaderWords.Spelled(number));

    /// <summary>"Set a timer for 2 minutes" says nothing it's about, and that's no fault (DalamudQA on PR 208).</summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("d", "D")]
    [InlineData("do my raid", "Do my raid")]
    public void ACapitalComesFirstWhenThereIsAnything(string text, string says) => Assert.Equal(says, HeaderWords.Capital(text));
}
