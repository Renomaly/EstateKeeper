using System.Numerics;
using EstateKeeper.Core.Notifications;
using Xunit;

namespace EstateKeeper.Core.Tests;

public sealed class AlertPlaceTests
{
    private static readonly Vector2 Screen = new(100, 50);
    private static readonly Vector2 Size = new(2000, 1000);
    private static readonly Vector2 Card = new(400, 200);

    [Theory]
    [InlineData(true, true, 2080, 1030)]
    [InlineData(true, false, 2080, 70)]
    [InlineData(false, true, 120, 1030)]
    [InlineData(false, false, 120, 70)]
    public void Cards_that_were_never_moved_stand_in_their_corner(bool right, bool bottom, float x, float y) =>
        Assert.Equal(new Vector2(x, y), new AlertPlace(right, bottom, null).Corner(Screen, Size, 20));

    [Theory]
    [InlineData(200, 100, false, false)]
    [InlineData(1500, 100, true, false)]
    [InlineData(200, 700, false, true)]
    [InlineData(1500, 700, true, true)]
    public void A_card_that_was_dragged_stays_where_it_was_let_go(float x, float y, bool right, bool bottom)
    {
        var from = new Vector2(x, y);
        var place = AlertPlace.Of(from, from + Card, Screen, Size);
        Assert.Equal((right, bottom), (place.Right, place.Bottom));

        var corner = place.Inside(place.Corner(Screen, Size, 20), Card, Screen, Size);
        var back = corner - new Vector2(right ? Card.X : 0, bottom ? Card.Y : 0);
        Assert.True(Vector2.Distance(from, back) < 0.01f, $"{back} is not {from}");
    }

    [Fact]
    public void It_is_at_the_same_part_of_a_screen_of_another_size()
    {
        var place = AlertPlace.Of(new(1700, 400), new(2100, 600), Vector2.Zero, new(2800, 1000));
        Assert.Equal(new Vector2(1050, 300), place.Corner(Vector2.Zero, new(1400, 500), 20));
    }

    [Theory]
    [InlineData(-50, -50)]
    [InlineData(5000, 5000)]
    public void All_of_a_card_stays_on_the_screen(float x, float y)
    {
        foreach (var place in new AlertPlace[] { new(true, true, null), new(false, false, null), new(true, false, null), new(false, true, null) })
        {
            var from = place.Inside(new(x, y), Card, Screen, Size) - new Vector2(place.Right ? Card.X : 0, place.Bottom ? Card.Y : 0);
            Assert.InRange(from.X, Screen.X, Screen.X + Size.X - Card.X);
            Assert.InRange(from.Y, Screen.Y, Screen.Y + Size.Y - Card.Y);
        }
    }

    [Fact]
    public void A_card_larger_than_the_screen_shows_its_upper_left()
    {
        var place = new AlertPlace(true, true, null);
        Assert.Equal(Screen, place.Inside(new(500, 500), new(3000, 3000), Screen, Size) - new Vector2(3000, 3000));
    }

    [Fact]
    public void A_damaged_place_falls_back_to_the_corner() =>
        Assert.Equal(new Vector2(2080, 1030), new AlertPlace(true, true, new Vector2(float.NaN, 0.5f)).Corner(Screen, Size, 20));
}
