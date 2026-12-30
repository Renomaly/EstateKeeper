using EstateKeeper.Core.Asking;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Bug reports through Caretaker (Renomaly, 2026-12-27).</summary>
public class BugReportTests
{
    [Fact]
    public void Is_ready_to_paste_into_Discord()
    {
        var report = new BugReport("The harvest button does nothing.\n\nIt did yesterday.", [("Version", "0.1.0.900 (testing)"), ("Last error", "None since EstateKeeper started")]);

        Assert.Equal("> The harvest button does nothing.\n> It did yesterday.\n**Version:** 0.1.0.900 (testing)\n**Last error:** None since EstateKeeper started", report.Text);
    }

    [Theory]
    [InlineData("I found a bug")]
    [InlineData("Report a bug")]
    [InlineData("How do I report a bug?")]
    [InlineData("Something is broken")]
    [InlineData("EstateKeeper crashed")]
    [InlineData("it doesn't work")]
    public void Asks_what_went_wrong_when_it_wasnt_said(string message) => Assert.Null(BugReport.WordsOf(message));

    [Theory]
    [InlineData("The harvest button doesn't work")]
    [InlineData(" I found a bug: my onions show the wrong time ")]
    [InlineData("The plots page is broken")]
    public void Takes_what_was_said(string message) => Assert.Equal(message.Trim(), BugReport.WordsOf(message));
}
