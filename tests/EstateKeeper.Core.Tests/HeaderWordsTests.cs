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
    public void To_retrieve_says_for_what_and_from_where()
    {
        var words = HeaderWords.ToRetrieve(42, 3, 2, 1);
        Assert.Equal("42 pieces for three projects, from two retainers and one storeroom", words.Line);
        Assert.Equal("42 pieces for three projects", words.Short);
        Assert.Equal("1 piece for one project, from one storeroom", HeaderWords.ToRetrieve(1, 1, 0, 1).Line);
        Assert.Equal("Nothing to take out", HeaderWords.ToRetrieve(0, 0, 0, 0).Short);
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
}
