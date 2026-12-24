using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class HomeTextTests
{
    private const ulong Kai = 1, Rho = 2;
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero); // A Thursday.
    private static readonly PageLook Everything = new(DisplayOption.Immersive, PictureLight.EorzeaTime, false, true, true);

    private static string? NameOf(ulong character) => character switch { Kai => "Kai Vento", Rho => "Rho Ilsa", _ => null };

    private static Estate Home(EstateKind kind = EstateKind.PersonalHouse, string name = "") => new()
    {
        Kind = kind,
        OwnerCharacterId = Rho,
        Members = [Rho],
        Nickname = name,
        World = "Gilgamesh",
        District = kind == EstateKind.Apartment ? ResidentialDistrict.Mist : ResidentialDistrict.Goblet,
        Ward = 3,
        Plot = 9,
        Room = kind is EstateKind.Apartment or EstateKind.PrivateChamber ? 12 : 0,
        LastVisitAt = Now,
        LastVisitSource = VisitSource.Seen,
    };

    private static Estate SharedHome(params ulong[] with)
    {
        var book = new EstateBook([], shared: []);
        foreach (var character in with)
        {
            book.ReconcileShared(character, [("Gilgamesh", new HouseAddress(66, ResidentialDistrict.Shirogane, 11, 5, 0, false, false))], Now);
        }

        return book.Shared[0];
    }

    [Theory]
    [InlineData(EstateKind.PersonalHouse, "Goblet, Ward 3, Plot 9", "Goblet, W3 P9")]
    [InlineData(EstateKind.FreeCompanyHouse, "Goblet, Ward 3, Plot 9", "Goblet, W3 P9")]
    [InlineData(EstateKind.Apartment, "Mist, Ward 3, Room 12", "Mist, W3 Room 12")]
    [InlineData(EstateKind.PrivateChamber, "Goblet, Ward 3, Plot 9, Room 12", "Goblet, W3 P9 Room 12")]
    public void AddressesComeInTwoLengths(EstateKind kind, string full, string brief)
    {
        Assert.Equal((full, brief), (HomeText.Address(Home(kind)), HomeText.ShortAddress(Home(kind))));
        Assert.Equal((full, brief), (HomeText.Name(Home(kind), brief: false), HomeText.Name(Home(kind))));
        Assert.Equal("Lantern Rest", HomeText.Name(Home(kind, "Lantern Rest")));
    }

    [Theory]
    [InlineData(EstateKind.PersonalHouse, "Goblet, W3 P9", "Small house")]
    [InlineData(EstateKind.FreeCompanyHouse, "Goblet, W3 P9", "FC house")]
    [InlineData(EstateKind.Apartment, "Mist, W3", "Apartment, room 12")]
    [InlineData(EstateKind.PrivateChamber, "Goblet, W3 P9", "Private chamber, room 12")]
    public void ACardHasTheAddressInPlaceOfAName(EstateKind kind, string name, string about)
    {
        Assert.Equal((name, about), HomeText.Card(Home(kind), PlotSize.Small));
        Assert.Equal(("Lantern Rest", HomeText.ShortAddress(Home(kind))), HomeText.Card(Home(kind, "Lantern Rest"), PlotSize.Small));
        Assert.Equal(("Shirogane, W11 P5", "Medium house"), HomeText.Card(SharedHome(Kai), PlotSize.Medium));
    }

    [Fact]
    public void AnAddressHasShorterFormsAndANameHasNone()
    {
        var house = Home();
        Assert.Equal(["Goblet, Ward 3, Plot 9", "Goblet, W3 P9"], HomeText.Shorter(house, HomeText.Address(house)));
        Assert.Equal(["Goblet, W3 P9"], HomeText.Shorter(house, HomeText.ShortAddress(house)));

        house.District = ResidentialDistrict.LavenderBeds;
        Assert.Equal(["Lavender Beds, Ward 3, Plot 9", "Lavender Beds, W3 P9", "Lavender, W3 P9"], HomeText.Shorter(house, HomeText.Address(house)));
        Assert.Equal(["Lavender Beds, W3 P9", "Lavender, W3 P9"], HomeText.Shorter(house, HomeText.Card(house, PlotSize.Small).Name));

        var apartment = Home(EstateKind.Apartment);
        apartment.District = ResidentialDistrict.LavenderBeds;
        Assert.Equal("Lavender, W3", HomeText.Shorter(apartment, HomeText.Card(apartment, null).Name)[^1]);

        house.Nickname = "Lavender Beds";
        Assert.Equal(["Lavender Beds"], HomeText.Shorter(house, HomeText.Name(house)));
    }

    [Fact]
    public void AHomeSaysWhatItIsAndWhose()
    {
        Assert.Equal("Small Free Company house", HomeText.About(Home(EstateKind.FreeCompanyHouse), PlotSize.Small, NameOf));
        Assert.Equal("Free Company house", HomeText.About(Home(EstateKind.FreeCompanyHouse), null, NameOf));
        Assert.Equal("Medium house, Rho Ilsa", HomeText.About(Home(), PlotSize.Medium, NameOf));
        Assert.Equal("House, Rho Ilsa", HomeText.About(Home(), null, NameOf));
        Assert.Equal("Large house", HomeText.About(Home(), PlotSize.Large, _ => null));
        Assert.Equal("Apartment, Rho Ilsa", HomeText.About(Home(EstateKind.Apartment), null, NameOf));
        Assert.Equal("Private chamber, Rho Ilsa", HomeText.About(Home(EstateKind.PrivateChamber), null, NameOf));
        Assert.Equal("Small house, shared with Kai", HomeText.About(SharedHome(Kai), PlotSize.Small, NameOf));
        Assert.Equal("Small house, shared with Kai and Rho", HomeText.About(SharedHome(Kai, Rho), PlotSize.Small, NameOf));
        Assert.Equal("House, shared with you", HomeText.About(SharedHome(Kai), null, _ => null));
    }

    [Fact]
    public void ASmallWindowSaysItInAWordOrTwo()
    {
        Assert.Equal("FC house", HomeText.Brief(Home(EstateKind.FreeCompanyHouse), PlotSize.Small));
        Assert.Equal("small house", HomeText.Brief(Home(), PlotSize.Small));
        Assert.Equal("house", HomeText.Brief(Home(), null));
        Assert.Equal("apartment", HomeText.Brief(Home(EstateKind.Apartment), null));
        Assert.Equal("private chamber", HomeText.Brief(Home(EstateKind.PrivateChamber), null));
        Assert.Equal("shared", HomeText.Brief(SharedHome(Kai), PlotSize.Large));
    }

    [Fact]
    public void ThePictureShowsWhatThePlayerWantsOnIt()
    {
        var home = Home(name: "Lantern Rest");
        HomeTitle Title(Estate of, bool name, bool address, bool brief = false) =>
            HomeText.Title(of, PlotSize.Small, Everything with { ShowName = name, ShowAddress = address }, brief, NameOf);

        Assert.Equal(new HomeTitle("Lantern Rest", "Goblet, Ward 3, Plot 9", "Small house, Rho Ilsa"), Title(home, true, true));
        Assert.Equal(new HomeTitle("Lantern Rest", "Goblet, W3 P9", "small house"), Title(home, true, true, brief: true));

        // Without the name, the address takes its place; with neither, it only says what kind of home it is.
        Assert.Equal(new HomeTitle("Goblet, Ward 3, Plot 9", "Small house, Rho Ilsa", "Gilgamesh"), Title(home, false, true));
        Assert.Equal(new HomeTitle("Goblet, W3 P9", "Small house", "Gilgamesh"), Title(home, false, true, brief: true));
        Assert.Equal(new HomeTitle("Lantern Rest", "Small house, Rho Ilsa", string.Empty), Title(home, true, false));
        Assert.Equal(new HomeTitle("Small house, Rho Ilsa", string.Empty, string.Empty), Title(home, false, false));

        // One that has no name reads as if the name were off.
        Assert.Equal(new HomeTitle("Goblet, Ward 3, Plot 9", "Small house, Rho Ilsa", "Gilgamesh"), Title(Home(), true, true));
    }

    [Theory]
    [InlineData(0, "Visited today, next before Sun 7 Feb", "Visit by 7 Feb")]
    [InlineData(1, "Visited yesterday, next before Sat 6 Feb", "Visit by 6 Feb")]
    [InlineData(4, "Visited on Sunday, next before Wed 3 Feb", "Visit by 3 Feb")]
    [InlineData(12, "Last visit 12 days ago, next before Tue 26 Jan", "Visit by 26 Jan")]
    public void WithTimeLeftItOnlySaysTheDay(int days, string line, string brief)
    {
        var home = Home();
        home.LastVisitAt = Now.AddDays(-days);
        Assert.Equal(new VisitText(line, brief, string.Empty, false), Visit(home));
    }

    [Theory]
    [InlineData(36, "Last visit 36 days ago, next before Sat 2 Jan", "9 days left")]
    [InlineData(44, "Last visit 44 days ago, next before Fri 25 Dec", "1 day left")]
    public void FromThirtyDaysItCountsWhatsLeft(int days, string line, string left)
    {
        var home = Home();
        home.LastVisitAt = Now.AddDays(-days);
        Assert.Equal(new VisitText(line, $"{left} to visit", left, true), Visit(home));
    }

    [Fact]
    public void TheLastDayCountsInHours()
    {
        var home = Home();
        home.LastVisitAt = Now.AddDays(-45).AddHours(5);
        Assert.Equal("5 hours left", Visit(home).Left);
        home.LastVisitAt = Now.AddDays(-45).AddMinutes(20);
        Assert.Equal("Under an hour left", Visit(home).Left);
        home.LastVisitAt = Now.AddDays(-46);
        Assert.Equal(new VisitText("46 days since the last visit, go inside now", "Go inside now", "go inside now", true), Visit(home));
    }

    [Fact]
    public void ATimerThatIsOnlyAGuessSaysSo()
    {
        var home = Home();
        home.LastVisitSource = VisitSource.Assumed;
        Assert.Equal(new VisitText("No visit seen yet, go inside once to confirm its timer", "Visit it once", "visit it once", true), Visit(home));

        home.LastVisitAt = Now.AddDays(-31);
        Assert.Equal(new VisitText("No visit seen in 31 days, go inside before Thu 7 Jan", "14 days left to visit", "14 days left", true), Visit(home));
    }

    [Fact]
    public void TheGamesOwnDateIsCalledThat()
    {
        var home = Home();
        home.GameDeadline = Now.AddDays(3);
        Assert.Equal(new VisitText("The game demolishes it on Sun 27 Dec without a visit", "3 days left to visit", "3 days left", true), Visit(home));
    }

    [Fact]
    public void HomesThatNeedNoVisitSaySo()
    {
        Assert.Equal(new VisitText("Apartments have no visit limit", "No visit limit", string.Empty, false), Visit(Home(EstateKind.Apartment)));
        Assert.Equal("Private chambers have no visit limit", Visit(Home(EstateKind.PrivateChamber)).Line);
    }

    [Fact]
    public void AHomeThatMayBeGoneSaysSo()
    {
        var gone = Home();
        gone.NotListedSince = Now.AddDays(-2);
        Assert.Equal(new VisitText("The game hasn't listed it since 22 Dec, check it still stands", "Not listed since 22 Dec", "not listed", true), Visit(gone));

        var left = Home(EstateKind.FreeCompanyHouse);
        left.Members.Clear();
        Assert.Equal(new VisitText("None of your characters is in its company now", "Not your company now", "not your company", true), Visit(left));
    }

    [Fact]
    public void ASuspensionHoldsTheTimer()
    {
        var home = Home();
        home.LastVisitAt = Now.AddDays(-20);
        var open = new DemolitionPause { From = Now.AddDays(-10) };
        Assert.Equal(new VisitText("Auto-demolition is suspended, 35 days left on its timer", "Timer suspended", string.Empty, false), Visit(home, open));

        home.LastVisitAt = Now.AddDays(-50);
        open.Until = Now.AddDays(6);
        Assert.Equal(new VisitText("Auto-demolition is suspended until 30 Dec, 5 days left on its timer", "Timer suspended", "5 days left", true), Visit(home, open));
    }

    [Fact]
    public void OnlyTheOwnersVisitsCountForASharedHome()
    {
        var home = SharedHome(Kai);
        Assert.Equal(new VisitText("Only the owner's visits count", "The owner visits", string.Empty, false), Visit(home));

        home.LastVisitAt = Now.AddDays(-4);
        home.LastVisitSource = VisitSource.Seen;
        Assert.Equal("Visited on Sunday, only the owner's visits count", Visit(home).Line);

        home.NotListedSince = Now;
        Assert.Equal(new VisitText("No longer shared with you since 24 Dec", "No longer shared", string.Empty, false), Visit(home));
    }

    [Fact]
    public void TheTimerNamesWhoWasThereAndWhatResetsIt()
    {
        var home = Home();
        home.LastVisitAt = Now.AddDays(-36);
        var timer = Timer(home);
        Assert.Equal(("9 days left", 0.8f), (timer.Left, timer.Passed));
        Assert.Equal("Rho was here 36 days ago. Walking in resets the count. A house its owner hasn't entered for 45 days is demolished.", timer.About);
        Assert.Contains("Duty > Timers", timer.More);

        // Anyone in a company can visit its house, and the player's own characters are all EstateKeeper sees.
        var company = Home(EstateKind.FreeCompanyHouse);
        company.LastVisitAt = Now.AddDays(-1);
        Assert.StartsWith("One of your characters was here yesterday. Anyone in the company resets the count by walking in", Timer(company).About);
        Assert.Equal("44 days left", Timer(company).Left);
    }

    [Fact]
    public void ATimerThatIsntThePlainCountExplainsItself()
    {
        var guess = Home();
        guess.LastVisitSource = VisitSource.Assumed;
        guess.AddedAt = guess.LastVisitAt = Now.AddDays(-6);
        Assert.Equal("visit it once", Timer(guess).Left);
        Assert.Contains("no visit seen yet", Timer(guess).About);
        Assert.Contains("when it found the house on 18 Dec", Timer(guess).About);

        var official = Home();
        official.GameDeadline = Now.AddDays(3);
        Assert.StartsWith("The game's Timers window shows demolition on 27 Dec, 9:00 AM, 3d 0h left unless Rho Ilsa goes inside. This date is the game's own", Timer(official).About);

        var gone = Home();
        gone.NotListedSince = Now.AddDays(-2);
        Assert.Equal(("not listed", null), (Timer(gone).Left, Timer(gone).Passed));

        var held = Home();
        held.LastVisitAt = Now.AddDays(-5);
        Assert.Equal("suspended", Timer(held, new DemolitionPause { From = Now.AddDays(-3) }).Left);
        Assert.StartsWith("Auto-demolition suspended, 43d 0h left on the timer when it resumes.", Timer(held, new DemolitionPause { From = Now.AddDays(-3) }).About);
    }

    [Fact]
    public void HomesWithoutATimerSayWhy()
    {
        Assert.Equal(new VisitTimer("no visit limit", "An apartment is never demolished for staying away.", null, null), Timer(Home(EstateKind.Apartment)));
        Assert.Contains("company's house", Timer(Home(EstateKind.PrivateChamber)).About);

        var shared = SharedHome(Kai);
        Assert.Equal(new VisitTimer("the owner visits", "Only the owner's visits reset this house's timer, so EstateKeeper doesn't count it.", null, null), Timer(shared));
        shared.LastVisitAt = Now.AddDays(-4);
        shared.LastVisitSource = VisitSource.Seen;
        Assert.StartsWith("You were here on Sunday. Only the owner's", Timer(shared).About);
        shared.NotListedSince = Now.AddDays(-1);
        Assert.Equal("no longer shared", Timer(shared).Left);
    }

    [Fact]
    public void DaysAreThePlayersOwn()
    {
        // Eleven at night in UTC is the next morning in Sydney, so a visit then was "yesterday" in one and "today" in the other.
        var home = Home();
        home.LastVisitAt = new DateTimeOffset(2026, 12, 23, 23, 0, 0, TimeSpan.Zero);
        var sydney = TimeZoneInfo.CreateCustomTimeZone("Sydney", TimeSpan.FromHours(11), "Sydney", "Sydney");
        Assert.Equal("Visited yesterday, next before Sat 6 Feb", Visit(home).Line);
        Assert.Equal("Visited today, next before Sun 7 Feb", HomeText.Visit(DemolitionClock.StatusOf(home, [], Now), Now, sydney).Line);
    }

    [Fact]
    public void AHomeFollowsSettingsWhereItHasNoChoiceOfItsOwn()
    {
        var settings = Everything with { Light = PictureLight.Night };
        Assert.Same(settings, settings.For(null));
        Assert.Equal(settings, settings.For(new HomeLook()));

        var own = new HomeLook { Display = DisplayOption.Minimal, ShowAddress = false };
        Assert.Equal(new PageLook(DisplayOption.Minimal, PictureLight.Night, false, true, false), settings.For(own));
        Assert.False(own.IsEmpty);
    }

    [Fact]
    public void AHomeKeepsOnlyTheChoicesThatDifferFromSettings()
    {
        var settings = Everything with { Light = PictureLight.Night };
        Assert.Null(HomeLook.For(null, settings, settings));

        var compact = HomeLook.For(null, settings, settings with { Display = DisplayOption.Compact })!;
        Assert.Equal((DisplayOption.Compact, null, null), (compact.Display, compact.Light, compact.ShowName));

        // Another choice goes on top of the first, and the same one as in Settings takes it back.
        var both = HomeLook.For(compact, settings, settings.For(compact) with { ShowAddress = false })!;
        Assert.Equal((DisplayOption.Compact, false), (both.Display, both.ShowAddress));
        Assert.Null(compact.ShowAddress);
        Assert.Null(HomeLook.For(compact, settings, settings.For(compact) with { Display = DisplayOption.Immersive }));
        Assert.Equal(PictureLight.Day, HomeLook.For(null, settings, settings with { Light = PictureLight.Day })!.Light);
    }

    [Fact]
    public void AHomeGoesOnFollowingSettingsWhenTheyChange()
    {
        var settings = Everything;
        var own = HomeLook.For(null, settings, settings with { Display = DisplayOption.Compact });
        var later = settings with { Light = PictureLight.Day, ShowName = false };
        Assert.Equal(later with { Display = DisplayOption.Compact }, later.For(own));
    }

    [Fact]
    public void ThePlayersOwnPictureShowsOnlyWhereThereIsOne()
    {
        var landscape = Everything;
        var own = Everything with { OwnPicture = true };
        var withPicture = new HomeLook { Picture = "a.jpg" };

        Assert.Null(landscape.For(null).Shown);
        Assert.Null(landscape.For(withPicture).Shown);
        Assert.Null(own.For(null).Shown);
        Assert.Equal("a.jpg", own.For(withPicture).Shown);
        Assert.Equal("a.jpg", landscape.For(new HomeLook { Picture = "a.jpg", OwnPicture = true }).Shown);
        Assert.Null(own.For(new HomeLook { Picture = "a.jpg", OwnPicture = false }).Shown);

        // The picture stays when another home's look is used for every home, so that switching back to it brings it back.
        withPicture.OwnPicture = true;
        withPicture.Display = DisplayOption.Minimal;
        var same = HomeLook.For(withPicture, landscape, landscape)!;
        Assert.Equal(("a.jpg", null, null), (same.Picture, same.OwnPicture, same.Display));
    }

    [Fact]
    public void ANewPictureShowsAtOnce()
    {
        var first = HomeLook.WithPicture(null, Everything, "a.jpg", "ffxiv_1.png");
        Assert.Equal("a.jpg", Everything.For(first).Shown);
        Assert.Equal("ffxiv_1.png", first.PictureFrom);

        // It takes the place of the one before, and leaves the home's other choices alone.
        first.ShowName = false;
        var second = HomeLook.WithPicture(first, Everything, "b.jpg", "ffxiv_2.png");
        Assert.Equal(("b.jpg", "ffxiv_2.png", false), (second.Picture, second.PictureFrom, second.ShowName));
        Assert.Equal("a.jpg", first.Picture);

        // Where every home shows its own picture there's no need to say so again.
        Assert.Null(HomeLook.WithPicture(null, Everything with { OwnPicture = true }, "a.jpg", "x.png").OwnPicture);
        Assert.Equal("a.jpg", (Everything with { OwnPicture = true }).For(HomeLook.WithPicture(new HomeLook { OwnPicture = false }, Everything with { OwnPicture = true }, "a.jpg", "x.png")).Shown);
    }

    [Fact]
    public void OnlyWhatWasChosenIsSaved()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
        Assert.Equal("{}", JsonSerializer.Serialize(new HomeLook(), options));
        Assert.Equal("""{"display":1}""", JsonSerializer.Serialize(new HomeLook { Display = DisplayOption.Compact }, options));
    }

    private static VisitTimer Timer(Estate home, params DemolitionPause[] pauses) =>
        HomeText.Timer(DemolitionClock.StatusOf(home, pauses, Now), Now, TimeZoneInfo.Utc, NameOf);

    private static VisitText Visit(Estate home, params DemolitionPause[] pauses) =>
        HomeText.Visit(DemolitionClock.StatusOf(home, pauses, Now), Now, TimeZoneInfo.Utc);
}
