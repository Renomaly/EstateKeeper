using EstateKeeper.Core.Asking;

namespace EstateKeeper.Core.Tests;

public class SupposedTests
{
    // A Sunday.
    private static readonly DateTime Now = new(2026, 12, 27, 18, 30, 0);

    [Theory]
    [InlineData(DayOfWeek.Friday, 5)]
    [InlineData(DayOfWeek.Monday, 1)]
    [InlineData(DayOfWeek.Sunday, 7)]
    public void Until_a_weekday_is_the_next_one(DayOfWeek day, int days) =>
        Assert.Equal(TimeSpan.FromDays(days), new Supposed(SupposedKind.Away) { Until = day }.From(Now));

    [Theory]
    [InlineData(15, 1, 19)]
    [InlineData(28, 12, 1)]
    [InlineData(27, 12, 365)]
    [InlineData(31, 2, 63)]
    public void Until_a_date_is_the_next_time_it_comes(int day, int month, int days) =>
        Assert.Equal(TimeSpan.FromDays(days), new Supposed(SupposedKind.Away) { UntilDate = (day, month) }.From(Now));

    [Fact]
    public void A_length_is_taken_as_it_is()
    {
        Assert.Equal(TimeSpan.FromDays(5), new Supposed(SupposedKind.Away) { Time = TimeSpan.FromDays(5), Until = DayOfWeek.Monday }.From(Now));
        Assert.Null(new Supposed(SupposedKind.Away).From(Now));
    }
}
