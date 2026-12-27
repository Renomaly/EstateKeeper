using System.Numerics;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look.Props;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The things that move on EstateKeeper's cards: that each can be drawn at any moment, and says what it should.</summary>
public class PropSceneTests
{
    private static readonly PropAbout About = new(ResidentialDistrict.Goblet) { Number = 5, Price = "133,000", Off = 24 };

    public static TheoryData<AlertProp> Things => [.. Enum.GetValues<AlertProp>()];

    [Theory]
    [MemberData(nameof(Things))]
    public void A_thing_can_be_drawn_at_any_moment(AlertProp prop)
    {
        for (var time = -0.1f; time < 40; time += 0.07f)
        {
            var steps = PropScene.At(prop, time, 1 - (time / 40), About);
            Assert.All(steps, Check);
            Assert.Equal(steps.OfType<CutStep>().Count(), steps.OfType<CutEndStep>().Count());
        }
    }

    [Theory]
    [MemberData(nameof(Things))]
    public void A_thing_shows_itself_without_moving_pictures(AlertProp prop) =>
        Assert.Contains(PropScene.At(prop, PropScene.Still(prop), 0.6f, About), s => s is PartStep { Alpha: > 0.9f } or PlaceStep { Alpha: > 0.9f });

    [Theory]
    [MemberData(nameof(Things))]
    public void A_thing_moves(AlertProp prop)
    {
        // Shortly after the card came, and once more a little later.
        Assert.NotEqual(Where(PropScene.At(prop, 0.7f, 0.9f, About)), Where(PropScene.At(prop, 1, 0.8f, About)));
    }

    [Fact]
    public void Every_painting_is_used_and_listed_once()
    {
        var used = Enum.GetValues<AlertProp>()
            .SelectMany(p => Enumerable.Range(0, 60).SelectMany(i => PropScene.At(p, i / 10f, 0.5f, About)))
            .OfType<PartStep>().Select(s => s.Part).ToHashSet();
        Assert.Equal(PropScene.Sheets.Count, PropScene.Sheets.Distinct().Count());
        Assert.All(used, u => Assert.Contains(u.Sheet, PropScene.Sheets));
        Assert.All(PropScene.Sheets, s => Assert.Contains(used, u => u.Sheet == s));
        Assert.All(used, u => Assert.InRange(u.Cell, 0, u.Sheet.Cells - 1));
    }

    [Fact]
    public void The_sand_runs_out_with_the_cards_time()
    {
        // The sand above is the first shape and the heap the second.
        static float Tall(float left, int shape)
        {
            var corners = PropScene.At(AlertProp.Hourglass, 5, left, About).OfType<FillStep>().ElementAt(shape).Corners;
            return corners.Max(c => c.Y) - corners.Min(c => c.Y);
        }

        Assert.True(Tall(1, 0) > Tall(0.5f, 0));
        Assert.True(Tall(0.5f, 0) > Tall(0, 0));
        Assert.True(Tall(0, 1) > Tall(0.5f, 1));
        Assert.Equal(0, Tall(1, 1), 3);
    }

    [Fact]
    public void The_ticket_has_the_players_number_when_its_known()
    {
        Assert.Equal("5", Assert.Single(PropScene.At(AlertProp.BallotBox, 1, 1, About).OfType<WordsStep>()).Text);
        Assert.Empty(PropScene.At(AlertProp.BallotBox, 1, 1, About with { Number = null }).OfType<WordsStep>());
    }

    [Fact]
    public void The_price_tag_turns_from_the_old_price_to_how_much_less_it_is()
    {
        static string Tag(float time, PropAbout about) => Assert.Single(PropScene.At(AlertProp.PriceTag, time, 1, about).OfType<WordsStep>()).Text;

        Assert.Equal("133,000", Tag(1.4f, About));
        Assert.Equal("-24%", Tag(3, About));
        Assert.Equal("cheaper", Tag(3, About with { Off = null }));
    }

    [Fact]
    public void Fewer_entries_leave_fewer_notes_on_the_sign_and_more_entries_more()
    {
        static int Notes(AlertProp prop, float time) => PropScene.At(prop, time, 1, About).OfType<PartStep>().Count(s => s is { Part: { Sheet.Name: "prop-sign", Cell: 3 }, Alpha: > 0.5f });

        Assert.Equal((6, 2), (Notes(AlertProp.NotesBlownAway, 1), Notes(AlertProp.NotesBlownAway, 6)));
        Assert.Equal((2, 8), (Notes(AlertProp.NotesPinnedOn, 1), Notes(AlertProp.NotesPinnedOn, 6)));
    }

    [Theory]
    [InlineData(AlertProp.StormyWindow, PropPlace.HomeAtNight)]
    [InlineData(AlertProp.PopUpBook, PropPlace.Island)]
    [InlineData(AlertProp.Curtains, PropPlace.Home)]
    public void A_home_shows_its_own_district(AlertProp prop, PropPlace place)
    {
        foreach (var district in Enum.GetValues<ResidentialDistrict>())
        {
            var step = Assert.Single(PropScene.At(prop, PropScene.Still(prop), 1, new PropAbout(district)).OfType<PlaceStep>());
            Assert.Equal((place, district), (step.Place, step.District));
        }
    }

    [Fact]
    public void A_win_shows_the_plots_own_district() =>
        Assert.Equal(ResidentialDistrict.Goblet, Assert.Single(PropScene.At(AlertProp.Fireworks, 3, 1, About).OfType<PlaceStep>()).District);

    private static List<Vector2> Where(IEnumerable<PropStep> steps) =>
        [.. steps.SelectMany(s => s switch
        {
            PartStep part => [Vector2.Transform(new Vector2(20, 20), part.Place), new Vector2(part.Alpha)],
            FillStep fill => fill.Corners,
            LineStep line => line.Along,
            DotStep dot => [dot.At],
            PlaceStep place => [place.From, place.Size],
            _ => Array.Empty<Vector2>(),
        })];

    private static void Check(PropStep step)
    {
        static void Real(params IEnumerable<float> values) => Assert.All(values, v => Assert.True(float.IsFinite(v)));
        static void Shown(float alpha) => Assert.InRange(alpha, 0, 1);
        switch (step)
        {
            case PartStep s: Real(s.Place.M11, s.Place.M12, s.Place.M21, s.Place.M22, s.Place.M31, s.Place.M32); Shown(s.Alpha); break;
            case WordsStep s: Real(s.Place.M11, s.Place.M31, s.Place.M32); Shown(s.Alpha); break;
            case FillStep s: Real(s.Corners.SelectMany(c => new[] { c.X, c.Y })); Shown(s.Alpha); break;
            case LineStep s: Real(s.Along.SelectMany(c => new[] { c.X, c.Y })); Shown(s.Alpha); break;
            case DotStep s: Real(s.At.X, s.At.Y, s.Round); Shown(s.Alpha); break;
            case GlowStep s: Real(s.At.X, s.At.Y); Shown(s.Alpha); break;
            case PlaceStep s: Real(s.From.X, s.From.Y, s.Size.X, s.Size.Y); Shown(s.Alpha); break;
        }
    }
}
