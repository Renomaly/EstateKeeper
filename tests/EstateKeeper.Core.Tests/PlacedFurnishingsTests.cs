using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Furnishings placed in any of the player's homes are remembered, and not wiped by an early read.</summary>
public class PlacedFurnishingsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    private static Estate Home(EstateKind kind, int plot, int room) => new()
    {
        Kind = kind, OwnerCharacterId = 1, World = "Adamantoise", District = ResidentialDistrict.Goblet, Ward = 3, Plot = plot, Room = room,
    };

    private static HouseAddress Address(int plot, int room, bool apartment) =>
        new(1, ResidentialDistrict.Goblet, 3, plot, room, apartment, false);

    [Fact]
    public void FindsAnApartmentByItsRoom()
    {
        var apartment = Home(EstateKind.Apartment, 0, 42);
        var book = new EstateBook([Home(EstateKind.Apartment, 0, 7), apartment]);

        Assert.Same(apartment, book.HomeAt("adamantoise", Address(0, 42, apartment: true)));
        Assert.Null(book.HomeAt("Adamantoise", Address(0, 43, apartment: true)));
    }

    [Fact]
    public void TellsAHouseFromAChamberInIt()
    {
        var house = Home(EstateKind.FreeCompanyHouse, 19, 0);
        var chamber = Home(EstateKind.PrivateChamber, 19, 4);
        var book = new EstateBook([house, chamber]);

        Assert.Same(house, book.HomeAt("Adamantoise", Address(19, 0, apartment: false)));
        Assert.Same(chamber, book.HomeAt("Adamantoise", Address(19, 4, apartment: false)));
        Assert.Null(book.HomeAt("Adamantoise", Address(19, 5, apartment: false)));
        Assert.Null(book.HomeAt("Gilgamesh", Address(19, 0, apartment: false)));
    }

    [Fact]
    public void WaitsForTheHomeToSettle()
    {
        var gate = new PlaceReadGate();
        var stocks = new List<FurnishingStock>();
        gate.At(Guid.NewGuid(), Now);

        Assert.False(gate.Accept(stocks, "estate:x:placed", new Dictionary<uint, int> { [5] = 1 }, Now.AddSeconds(5)));
        Assert.True(gate.Accept(stocks, "estate:x:placed", new Dictionary<uint, int> { [5] = 1 }, Now + PlaceReadGate.Settle));
    }

    [Fact]
    public void AnEarlyEmptyReadDoesNotWipePlacedPieces()
    {
        var home = Guid.NewGuid();
        var stocks = new List<FurnishingStock>
        {
            new() { Key = "estate:x:placed", Place = StockPlace.PlacedIndoors, EstateId = home, Items = new() { [5] = 2 } },
        };
        var empty = new Dictionary<uint, int>();

        // Logged back in inside the home: the containers read empty for a while.
        var gate = new PlaceReadGate();
        gate.At(home, Now);
        var t = Now + PlaceReadGate.Settle;
        Assert.False(gate.Accept(stocks, "estate:x:placed", empty, t));
        Assert.False(gate.Accept(stocks, "estate:x:placed", empty, t.AddSeconds(5)));

        // Then the furniture arrives: the empty run starts over.
        Assert.True(gate.Accept(stocks, "estate:x:placed", new Dictionary<uint, int> { [5] = 2 }, t.AddSeconds(10)));
        Assert.False(gate.Accept(stocks, "estate:x:placed", empty, t.AddSeconds(15)));
        Assert.Equal(2, FurnishingInventory.Owned(stocks, 5));
    }

    [Fact]
    public void AHomeThatStaysEmptyIsBelieved()
    {
        var home = Guid.NewGuid();
        var stocks = new List<FurnishingStock>
        {
            new() { Key = "estate:x:placed", Place = StockPlace.PlacedIndoors, EstateId = home, Items = new() { [5] = 2 } },
        };
        var empty = new Dictionary<uint, int>();
        var gate = new PlaceReadGate();
        gate.At(home, Now);
        var t = Now + PlaceReadGate.Settle;

        Assert.False(gate.Accept(stocks, "estate:x:placed", empty, t));
        Assert.True(gate.Accept(stocks, "estate:x:placed", empty, t + PlaceReadGate.EmptyFor));
    }

    [Fact]
    public void LeavingAndComingBackSettlesAgain()
    {
        var home = Guid.NewGuid();
        var gate = new PlaceReadGate();
        gate.At(home, Now);
        Assert.True(gate.Settled(Now.AddMinutes(1)));

        gate.At(null, Now.AddMinutes(2));
        Assert.False(gate.Settled(Now.AddMinutes(3)));

        gate.At(home, Now.AddMinutes(4));
        Assert.False(gate.Settled(Now.AddMinutes(4).AddSeconds(3)));
        Assert.True(gate.Settled(Now.AddMinutes(4) + PlaceReadGate.Settle));
    }

    [Fact]
    public void PiecesPlacedInTheProjectsHomeCountAndShowAsPlacedHere()
    {
        var apartment = Guid.NewGuid();
        var stocks = new List<FurnishingStock>
        {
            new() { Key = $"estate:{apartment}:placed", Place = StockPlace.PlacedIndoors, EstateId = apartment, Items = new() { [5] = 3 } },
            new() { Key = "bags:1", Place = StockPlace.Bags, CharacterId = 1, Items = new() { [5] = 1 } },
        };
        var linked = Availability.For(5, 2, stocks, 1, Guid.NewGuid(), apartment, [], new AvailabilityOptions());
        var unlinked = Availability.For(5, 2, stocks, 1, Guid.NewGuid(), null, [], new AvailabilityOptions());

        var b = ProjectBreakdown.Of([(new AcquisitionLine(5, "Item", linked, [], null), false)]);
        Assert.Equal(2, b.Owned);
        Assert.Equal((2, 0), (b.Placed, b.Ready));

        // Without a home, placed pieces are "placed elsewhere" and don't count by default: only the bag piece does.
        Assert.Equal(1, unlinked.Counted);
    }
}
