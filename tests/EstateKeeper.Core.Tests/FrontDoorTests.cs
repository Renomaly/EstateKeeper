using System.Numerics;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The front door on the card about visitors: its timing, who stands where, and what the card says.</summary>
public class FrontDoorTests
{
    [Fact]
    public void The_door_opens_once_and_is_shut_before_the_card_goes()
    {
        Assert.Equal(0, FrontDoor.Open(0));
        Assert.Equal(1, FrontDoor.Open(1.1f), 3);
        Assert.Equal(1, FrontDoor.Open(1.6f), 3);
        Assert.Equal(0, FrontDoor.Open(7.4f), 3);
        Assert.Equal(0, FrontDoor.Open(FrontDoor.Seconds), 3);
        var last = 1f;
        for (var time = 1.7f; time < 8; time += 0.05f)
        {
            var open = FrontDoor.Open(time);
            Assert.InRange(open, 0, last + 0.0001f);
            last = open;
        }
    }

    [Fact]
    public void The_door_never_jumps()
    {
        for (var time = 0f; time < 8; time += 0.01f)
        {
            Assert.InRange(MathF.Abs(FrontDoor.Open(time + 0.01f) - FrontDoor.Open(time)), 0, 0.08f);
            Assert.InRange(FrontDoor.Open(time), 0, 1.2f);
        }
    }

    [Fact]
    public void The_card_comes_and_goes_softly()
    {
        Assert.Equal(0, FrontDoor.Shown(0));
        Assert.Equal(1, FrontDoor.Shown(1));
        Assert.Equal(1, FrontDoor.Shown(7.5f));
        Assert.Equal(0, FrontDoor.Shown(8), 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void As_much_light_comes_in_as_the_door_lets_through(bool slides)
    {
        Assert.Equal(0, FrontDoor.Light(0, slides), 3);
        Assert.Equal(1, FrontDoor.Light(1, slides), 3);
        Assert.InRange(FrontDoor.Light(0.4f, slides), 0.2f, 0.9f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_shut_door_fills_the_doorway(bool slides)
    {
        Assert.Equal(new Vector2(FrontDoor.Wide, 20), FrontDoor.OnDoor(0, slides, FrontDoor.Wide, 20));
        Assert.Equal(Vector2.Zero, FrontDoor.OnDoor(0, slides, 0, 0));
    }

    [Fact]
    public void An_open_door_stands_left_of_the_doorway_and_its_free_side_looks_larger()
    {
        var (top, foot) = (FrontDoor.OnDoor(1, false, FrontDoor.Wide, 0), FrontDoor.OnDoor(1, false, FrontDoor.Wide, FrontDoor.Tall));
        Assert.True(top.X < 0);
        Assert.True(foot.Y - top.Y > FrontDoor.Tall);
        Assert.Equal(0, FrontDoor.OnDoor(1, false, 0, 0).X);
    }

    [Theory]
    [InlineData(ResidentialDistrict.Mist)]
    [InlineData(ResidentialDistrict.LavenderBeds)]
    [InlineData(ResidentialDistrict.Goblet)]
    [InlineData(ResidentialDistrict.Shirogane)]
    [InlineData(ResidentialDistrict.Empyreum)]
    public void The_doorway_is_the_same_on_both_sides_and_highest_in_the_middle(ResidentialDistrict district)
    {
        for (var x = 0f; x <= FrontDoor.Wide / 2; x++)
        {
            Assert.Equal(FrontDoor.Top(district, x), FrontDoor.Top(district, FrontDoor.Wide - x), 3);
            Assert.True(FrontDoor.Top(district, x) >= FrontDoor.Top(district, FrontDoor.Wide / 2));
        }

        Assert.Equal(district == ResidentialDistrict.Shirogane, FrontDoor.Slides(district));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    [InlineData(7, 3)]
    public void Three_visitors_fit_at_most(int visitors, int shown)
    {
        float[] heights = [.. Enumerable.Repeat(1f, visitors)];
        Assert.Equal(shown, FrontDoor.Arriving(heights, 2).Count);
        Assert.Equal(shown, FrontDoor.Leaving(heights, 2).Count);
    }

    [Fact]
    public void The_shortest_stands_in_front()
    {
        var spots = FrontDoor.Arriving([0.7f, 1.06f, 1], 3);
        Assert.Equal([1, 2, 0], spots.Select(s => s.Who));
        Assert.Equal(spots.Max(s => s.Up), spots[0].Up);
        Assert.Equal(0, spots[^1].Up, 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Who_leaves_gets_smaller_and_further_away(int visitors)
    {
        float[] heights = [.. Enumerable.Repeat(1f, visitors)];
        var (soon, late) = (FrontDoor.Leaving(heights, 1), FrontDoor.Leaving(heights, 6));
        for (var i = 0; i < visitors; i++)
        {
            Assert.True(late[i].Size < soon[i].Size);
            Assert.True(late[i].Up > soon[i].Up);
            Assert.InRange(late[i].X, 0, FrontDoor.Wide);
        }

        // Whoever is further away is drawn first.
        Assert.Equal(late.OrderByDescending(s => s.Up), late);
    }

    [Fact]
    public void What_lies_outside_a_shape_is_cut_off_and_the_picture_stays_in_place()
    {
        (Vector2 At, Vector2 On)[] box = [(new(0, 0), new(0, 0)), (new(10, 0), new(1, 0)), (new(10, 10), new(1, 1)), (new(0, 10), new(0, 1))];
        var left = FrontDoor.Cut(box, [new(5, 0), new(20, 0), new(20, 20), new(5, 20)]);
        Assert.Equal(4, left.Count);
        Assert.All(left, c => Assert.InRange(c.At.X, 5, 10));
        Assert.All(left, c => Assert.Equal(c.At / 10, c.On));
        Assert.Empty(FrontDoor.Cut(box, [new(15, 0), new(20, 0), new(20, 20), new(15, 20)]));
        Assert.Equal(box, FrontDoor.Cut(box, [new(-5, -5), new(20, -5), new(20, 20), new(-5, 20)]));
    }

    [Fact]
    public void Each_race_and_gender_has_a_painting_of_its_own()
    {
        Assert.Equal(16, VisitorLook.All.Select(l => l.Painting).Distinct().Count());
        Assert.Equal("visitor-miqote-female", VisitorLook.Of(4, 1)?.Painting);
        Assert.Equal("visitor-aura-male", VisitorLook.Of(6, 0)?.Painting);
        Assert.Equal("visitor-viera-male", VisitorLook.Of(8, 0)?.Painting);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(9, 1)]
    [InlineData(1, 2)]
    public void Someone_the_game_says_nothing_about_has_no_painting(byte race, byte gender) => Assert.Null(VisitorLook.Of(race, gender));

    [Fact]
    public void The_card_says_who_it_is()
    {
        Assert.Equal(new VisitorWords("Mira Example", "has just arrived"), VisitorWords.For(["Mira Example"], true));
        Assert.Equal(new VisitorWords("Mira Example", "has left"), VisitorWords.For(["Mira Example"], false));
        Assert.Equal(new VisitorWords("2 visitors left", "Mira and Toma"), VisitorWords.For(["Mira Example", "Toma Sample"], false));
        Assert.Equal(new VisitorWords("3 visitors arrived", "Mira, Toma and Ren"), VisitorWords.For(["Mira Example", "Toma Sample", "Ren Test"], true));
        Assert.Equal(new VisitorWords("5 visitors arrived", "Mira, Toma and 3 more"), VisitorWords.For(["Mira A", "Toma B", "Ren C", "Io D", "Una E"], true));
    }
}
