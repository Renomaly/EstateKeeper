using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Travel;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Where Travel goes from a to-do or a home, and which character has to make the trip.</summary>
public class TripTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private static readonly TrackedCharacter Kai = new() { ContentId = 1, Name = "Kai Vento", HomeWorldName = "Gilgamesh" };
    private static readonly TrackedCharacter Rho = new() { ContentId = 2, Name = "Rho Ilsa", HomeWorldName = "Gilgamesh" };
    private static readonly TrackedCharacter Ari = new() { ContentId = 3, Name = "Ari Winters", HomeWorldName = "Gilgamesh" };

    private static Estate House(EstateKind kind, ulong owner = 1, params ulong[] members) => new()
    {
        Kind = kind,
        OwnerCharacterId = owner,
        Members = [.. members],
        World = "Gilgamesh",
        District = ResidentialDistrict.LavenderBeds,
        Ward = 16,
        Plot = 38,
        AddedAt = Now,
        LastVisitAt = Now,
        LastVisitSource = VisitSource.Seen,
    };

    private static DemolitionStatus StatusOf(Estate estate) => DemolitionClock.StatusOf(estate, [], Now.AddDays(36));

    [Fact]
    public void AnEntryGoesToItsPlotOnTheCharacterWhoEntered()
    {
        var entry = new LotteryEntry { CharacterId = Rho.ContentId, World = "Gilgamesh", District = ResidentialDistrict.Mist, Ward = 14, Plot = 7 };
        var trip = Trip.For(entry)!;
        Assert.Equal("Gilgamesh, Mist, W14, P7", trip.Place.Address);
        Assert.Equal("Mist, Ward 14, Plot 7, Gilgamesh", trip.Place.Label);
        Assert.True(trip.Suits(Rho.ContentId));
        Assert.False(trip.Suits(Kai.ContentId));
        Assert.False(trip.Suits(0)); // nobody logged in
        Assert.Equal("Rho", trip.Who([Kai, Rho]));
        Assert.Equal("the character who entered", trip.Who([Kai])); // Rho isn't tracked any more
    }

    [Theory]
    [InlineData("", 14, 7)]
    [InlineData("  ", 14, 7)]
    [InlineData("Gilgamesh", 0, 7)]
    [InlineData("Gilgamesh", 14, 0)]
    public void AnUnusableAddressOffersNoTrip(string world, int ward, int plot)
    {
        Assert.Null(Trip.For(new LotteryEntry { CharacterId = 1, World = world, Ward = ward, Plot = plot }));
        var house = House(EstateKind.PersonalHouse);
        (house.World, house.Ward, house.Plot) = (world, ward, plot);
        Assert.Null(Trip.For(house));
        Assert.Null(Trip.For(StatusOf(house)));
    }

    [Fact]
    public void AnyCharacterCanTravelHome()
    {
        foreach (var kind in new[] { EstateKind.PersonalHouse, EstateKind.FreeCompanyHouse, EstateKind.PrivateChamber })
        {
            var trip = Trip.For(House(kind))!;
            Assert.Equal("Gilgamesh, Lavender Beds, W16, P38", trip.Place.Address);
            Assert.True(trip.Suits(Ari.ContentId));
        }
    }

    [Fact]
    public void AnApartmentOnlyHasItsWard()
    {
        // The game lists an apartment with plot 0, and one saved with a plot number still has no plot to walk to.
        foreach (var plot in new[] { 0, 38 })
        {
            var apartment = House(EstateKind.Apartment);
            apartment.Plot = plot;
            var trip = Trip.For(apartment)!;
            Assert.Null(trip.Place.Plot);
            Assert.Equal("Gilgamesh, Lavender Beds, W16", trip.Place.Address);
            Assert.Equal("The Lavender Beds, Ward 16, Gilgamesh", trip.Place.Label);
        }
    }

    [Fact]
    public void AVisitNeedsACharacterWhoseVisitCounts()
    {
        foreach (var house in new[] { House(EstateKind.PersonalHouse, owner: 2), House(EstateKind.FreeCompanyHouse, owner: 1, members: [1, 3]) })
        {
            var trip = Trip.For(StatusOf(house))!;
            foreach (var character in new[] { Kai, Rho, Ari })
            {
                Assert.Equal(house.VisitCounts(character.ContentId), trip.Suits(character.ContentId));
            }
        }
    }

    [Fact]
    public void NamesUpToTwoCompanyMembers()
    {
        string Who(params ulong[] members) => Trip.For(StatusOf(House(EstateKind.FreeCompanyHouse, members: members)))!.Who([Ari, Kai, Rho]);
        Assert.Equal("Kai", Who(1));
        Assert.Equal("Kai or Rho", Who(2, 1));
        Assert.Equal("a company member", Who(1, 2, 3));
        Assert.Equal("a company member", Who(99));
        Assert.Equal("its owner", Trip.For(StatusOf(House(EstateKind.PersonalHouse, owner: 99)))!.Who([Ari, Kai, Rho]));
    }

    [Fact]
    public void NobodyCanVisitForACompanyNoneOfYourCharactersIsIn()
    {
        var status = StatusOf(House(EstateKind.FreeCompanyHouse));
        Assert.Equal(DemolitionState.NoMembers, status.State);
        Assert.Null(Trip.For(status));
    }

    [Fact]
    public void AnyoneCanLookWhetherAHouseStillStands()
    {
        var house = House(EstateKind.PersonalHouse, owner: 2);
        house.NotListedSince = Now;
        var status = StatusOf(house);
        Assert.Equal(DemolitionState.NotListed, status.State);
        Assert.True(Trip.For(status)!.Suits(Kai.ContentId));
    }

    [Fact]
    public void HomesWithoutATimerOfferNoVisit()
    {
        Assert.Null(Trip.For(StatusOf(House(EstateKind.Apartment))));
        Assert.Null(Trip.For(StatusOf(House(EstateKind.PrivateChamber))));
    }
}

public class CharacterNamesTests
{
    private static TrackedCharacter Named(ulong id, string name, string world = "Gilgamesh") => new() { ContentId = id, Name = name, HomeWorldName = world };

    [Fact]
    public void ShortensAsFarAsNamesStayDifferent()
    {
        var kai = Named(1, "Kai Vento");
        var rho = Named(2, "Rho Ilsa");
        var otherKai = Named(3, "kai Ilsa");
        var twin = Named(4, "Kai Vento", "Cactuar");

        Assert.Equal("Kai", CharacterNames.Short(kai, [kai, rho]));
        Assert.Equal("Rho", CharacterNames.Short(rho, [kai, rho, otherKai]));
        Assert.Equal("Kai Vento", CharacterNames.Short(kai, [kai, rho, otherKai]));
        Assert.Equal("Kai Vento (Gilgamesh)", CharacterNames.Short(kai, [kai, rho, twin]));
        Assert.Equal("Kai Vento (Cactuar)", CharacterNames.Short(twin, [kai, rho, twin]));
    }

    [Fact]
    public void KeepsANameWithoutASpaceWhole()
    {
        var one = Named(1, "Kai");
        Assert.Equal("Kai", CharacterNames.Short(one, [one]));
        Assert.Equal(string.Empty, CharacterNames.Short(Named(2, string.Empty), [one]));
    }
}
