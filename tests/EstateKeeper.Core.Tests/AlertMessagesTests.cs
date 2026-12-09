using System.Globalization;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Core.Tests;

public class AlertMessagesTests
{
    [Theory]
    [InlineData(2 * 24 * 60 + 4 * 60, "2d 4h")]
    [InlineData(3 * 60 + 15, "3h 15m")]
    [InlineData(12, "12m")]
    [InlineData(0, "1m")]
    [InlineData(-5, "1m")]
    public void Duration_is_compact(int minutes, string expected)
    {
        Assert.Equal(expected, AlertMessages.Duration(TimeSpan.FromMinutes(minutes)));
    }

    [Fact]
    public void Body_shows_deadline_in_the_given_zone()
    {
        var alert = new DeadlineAlert(DeadlineKind.ResultsClose, new DateTimeOffset(2026, 12, 16, 14, 59, 0, TimeSpan.Zero), TimeSpan.FromHours(1));
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test+11", TimeSpan.FromHours(11), "Test+11", "Test+11");

        var body = AlertMessages.Body(alert, zone, CultureInfo.InvariantCulture);

        Assert.Contains("Thu 17 Dec, 1:59 AM", body);
        Assert.Contains("1h 0m", body);
        Assert.Contains("50% fee", body);
    }
}
