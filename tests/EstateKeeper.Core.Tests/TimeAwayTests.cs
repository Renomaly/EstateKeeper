using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>"What changed while I was away?" (Renomaly, 2026-12-27).</summary>
public class TimeAwayTests
{
    // The onion wilts after 24 hours and grows for 10 days.
    private const int ThavnairianOnion = 50;

    private static readonly DateTimeOffset Left = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(16, "15 minutes")]
    [InlineData(43, "45 minutes")]
    [InlineData(70, "an hour")]
    [InlineData(100, "two hours")]
    [InlineData(14 * 60, "14 hours")]
    [InlineData(47 * 60, "47 hours")]
    [InlineData(3 * 24 * 60, "three days")]
    [InlineData(21 * 24 * 60, "three weeks")]
    [InlineData(91 * 24 * 60, "three months")]
    public void Says_how_long_it_was(int minutes, string words) =>
        Assert.Equal(words, new TimeAway(Left, Left.AddMinutes(minutes), []).Words);

    [Fact]
    public void Another_character_or_a_crash_isnt_being_away()
    {
        var night = TimeAway.Returning(new LastSeen { At = Left }, Left.AddHours(9), null);
        Assert.Equal((Left, Left.AddHours(9)), (night!.From, night.To));

        // The last long time stays the one that's meant.
        Assert.Same(night, TimeAway.Returning(new LastSeen { At = Left.AddHours(11) }, Left.AddHours(11).AddMinutes(3), night));
        Assert.Null(TimeAway.Returning(new LastSeen { At = Left }, Left.AddMinutes(3), null));
        Assert.Null(TimeAway.Returning(null, Left, null));
    }

    [Fact]
    public void Tells_what_died_wilted_and_got_ready()
    {
        var home = new Estate { Nickname = "Amberdome", District = ResidentialDistrict.Goblet, Ward = 3, Plot = 9, Garden = new Garden() };
        var beds = home.Garden!.Planter(PlanterKind.Deluxe, 1).Beds;
        Onion(beds[0], planted: Left.AddDays(-9.8), watered: Left.AddHours(-1)); // Ready after five hours.
        Onion(beds[1], planted: Left.AddDays(-3), watered: Left.AddHours(-20)); // Wilts after four hours.
        Onion(beds[2], planted: Left.AddDays(-3), watered: Left.AddHours(-46)); // Dies after two hours.
        Onion(beds[3], planted: Left.AddDays(-3), watered: Left.AddHours(-1)); // Nothing happens to it.
        Onion(beds[4], planted: Left.AddDays(-3), watered: Left.AddHours(-26)); // Was wilting already.

        var news = GardenNews.Between(At(home, Left), At(home, Left.AddHours(9)));

        Assert.Equal([CropNews.Died, CropNews.Wilted, CropNews.Ripened], news.Select(n => n.News));
        Assert.Equal([beds[2], beds[1], beds[0]], news.Select(n => Assert.Single(n.Beds).Bed));

        // What was watered since then is no news any more.
        beds[1].Water(Left.AddHours(9.1));
        Assert.Equal([CropNews.Died, CropNews.Ripened], GardenNews.Between(At(home, Left), At(home, Left.AddHours(9))).Select(n => n.News));
    }

    [Fact]
    public void Nothing_happens_in_no_time()
    {
        var home = new Estate { Nickname = "Amberdome", Garden = new Garden() };
        Onion(home.Garden!.Planter(PlanterKind.Round, 1).Beds[0], Left.AddDays(-3), Left.AddHours(-20));

        Assert.Empty(GardenNews.Between(At(home, Left), At(home, Left)));
    }

    private static List<HomeGarden> At(Estate home, DateTimeOffset now) => [new(home, new GardenPage(home.Garden!, now, TimeZoneInfo.Utc, c => $"Crop {c.Id}"))];

    private static void Onion(Bed bed, DateTimeOffset planted, DateTimeOffset watered)
    {
        bed.Plant(Crops.Find(ThavnairianOnion)!, 0, planted);
        bed.Water(watered);
    }
}
