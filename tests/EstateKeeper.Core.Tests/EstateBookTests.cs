using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Travel;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class EstateBookTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 6, 0, 0, TimeSpan.Zero);

    private static Estate House(ulong owner = 1, EstateKind kind = EstateKind.PersonalHouse) => new()
    {
        Kind = kind,
        OwnerCharacterId = owner,
        World = "Adamantoise",
        District = ResidentialDistrict.Mist,
        Ward = 12,
        Plot = 19,
    };

    [Fact]
    public void AddingStartsTheVisitClock()
    {
        var book = new EstateBook([]);
        var house = book.Add(House(), Now);

        Assert.Equal(Now, house.LastVisitAt);
        Assert.Equal(VisitSource.Assumed, house.LastVisitSource);
        Assert.Equal(Now.AddDays(45), book.Status(house, Now).EarliestAt);
    }

    [Fact]
    public void AnOwnHouseIsTheCharactersOrTheirCompanys()
    {
        var company = House(owner: 1, EstateKind.FreeCompanyHouse);
        company.Plot = 20;
        company.Members = [1, 2];
        var theirs = House(owner: 9);
        theirs.Plot = 21;
        theirs.Members = [1];
        var room = House(owner: 1, EstateKind.PrivateChamber);
        room.Plot = 22;
        var book = new EstateBook([House(owner: 1), company, room], shared: [theirs]);
        TravelPlace At(int? plot, string world = "adamantoise", int ward = 12) => new(world, ResidentialDistrict.Mist, ward, plot);

        Assert.Equal(EstateKind.PersonalHouse, book.OwnHouseAt(At(19), 1)?.Kind);
        Assert.Equal(EstateKind.FreeCompanyHouse, book.OwnHouseAt(At(20), 1)?.Kind);
        Assert.Equal(EstateKind.FreeCompanyHouse, book.OwnHouseAt(At(20), 2)?.Kind);

        // Another character's, a company they aren't in, one shared with them, and a room whose house isn't listed.
        Assert.Null(book.OwnHouseAt(At(19), 2));
        Assert.Null(book.OwnHouseAt(At(20), 3));
        Assert.Null(book.OwnHouseAt(At(21), 1));
        Assert.Null(book.OwnHouseAt(At(22), 1));

        Assert.True(book.IsSharedAt(At(21), 1));
        Assert.False(book.IsSharedAt(At(21), 2));
        Assert.False(book.IsSharedAt(At(21, world: "Gilgamesh"), 1));
        Assert.False(book.IsSharedAt(At(20), 1));

        // Another world, another ward, and a trip that only goes to the ward.
        Assert.Null(book.OwnHouseAt(At(19, world: "Gilgamesh"), 1));
        Assert.Null(book.OwnHouseAt(At(19, ward: 13), 1));
        Assert.Null(book.OwnHouseAt(At(null), 1));
    }

    [Fact]
    public void RejectsDuplicatesAndASecondPersonalHouse()
    {
        var book = new EstateBook([]);
        book.Add(House(), Now);

        Assert.Throws<InvalidOperationException>(() => book.Add(House(), Now));
        var elsewhere = House();
        elsewhere.Plot = 20;
        Assert.Throws<InvalidOperationException>(() => book.Add(elsewhere, Now));
        elsewhere.OwnerCharacterId = 2;
        book.Add(elsewhere, Now);
    }

    [Fact]
    public void OwnersVisitResetsAPersonalHouse()
    {
        var book = new EstateBook([]);
        var house = book.Add(House(owner: 1), Now);

        Assert.Null(book.RecordVisit(new HouseVisit(2, "Adamantoise", ResidentialDistrict.Mist, 12, 19), Now.AddDays(10)));
        Assert.Equal(Now, house.LastVisitAt);

        Assert.Same(house, book.RecordVisit(new HouseVisit(1, "adamantoise", ResidentialDistrict.Mist, 12, 19), Now.AddDays(10)));
        Assert.Equal(Now.AddDays(10), house.LastVisitAt);
    }

    [Fact]
    public void OnlyCompanyMembersResetAFreeCompanyHouse()
    {
        var book = new EstateBook([]);
        var house = book.Add(House(owner: 1, kind: EstateKind.FreeCompanyHouse), Now);

        Assert.Null(book.RecordVisit(new HouseVisit(7, "Adamantoise", ResidentialDistrict.Mist, 12, 19), Now.AddDays(3)));
        Assert.Same(house, book.RecordVisit(new HouseVisit(1, "Adamantoise", ResidentialDistrict.Mist, 12, 19), Now.AddDays(3)));
        Assert.Equal(VisitSource.Seen, house.LastVisitSource);
    }

    [Fact]
    public void ApartmentsAreNeverDemolishedOrWarned()
    {
        var book = new EstateBook([]);
        var flat = House(kind: EstateKind.Apartment);
        flat.Room = 42;
        book.Add(flat, Now);

        Assert.False(flat.CanBeDemolished);
        Assert.Empty(book.DueWarnings(Now, Now.AddDays(44.5)));
        Assert.Equal("Mist, Ward 12, Apartment 42", flat.Label);
    }

    [Fact]
    public void WarnsAt30_40_44DaysButOnlyTheLatestAfterABreak()
    {
        var book = new EstateBook([]);
        book.Add(House(), Now);

        var at30 = Assert.Single(book.DueWarnings(Now.AddDays(29), Now.AddDays(31)));
        Assert.Equal(30, at30.Days);

        var afterBreak = Assert.Single(book.DueWarnings(Now.AddDays(1), Now.AddDays(44.5)));
        Assert.Equal(44, afterBreak.Days);

        Assert.Empty(book.DueWarnings(Now.AddDays(45), Now.AddDays(60)));
    }

    [Fact]
    public void ChoresAreDueOnTheirInterval()
    {
        var chore = new Chore { Title = "Tend the garden", Every = TimeSpan.FromDays(1), Remind = true };
        Assert.True(chore.IsDue(Now));

        chore.LastDoneAt = Now;
        Assert.False(chore.IsDue(Now.AddHours(23)));
        Assert.True(chore.IsDue(Now.AddHours(24)));
    }
}

public class EstateBookObserveTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AddsOnceAndFollowsARelocation()
    {
        var book = new EstateBook([]);
        var first = new HouseAddress(73, ResidentialDistrict.Mist, 12, 19, 0, false, false);

        var (house, isNew) = book.Observe(1, EstateKind.PersonalHouse, "Adamantoise", first, Now);
        Assert.True(isNew);
        Assert.False(book.Observe(1, EstateKind.PersonalHouse, "Adamantoise", first, Now.AddDays(1)).IsNew);

        var moved = first with { District = ResidentialDistrict.Shirogane, Ward = 4, Plot = 2 };
        var (same, movedIsNew) = book.Observe(1, EstateKind.PersonalHouse, "Adamantoise", moved, Now.AddDays(2));
        Assert.False(movedIsNew);
        Assert.Same(house, same);
        Assert.Equal("Shirogane, Ward 4, Plot 2", same.Label);
        Assert.Equal(Now, same.LastVisitAt);
    }

    [Fact]
    public void FreeCompanyHouseIsSharedAcrossCharacters()
    {
        var book = new EstateBook([]);
        var fc = new HouseAddress(73, ResidentialDistrict.Goblet, 1, 1, 0, false, false);

        Assert.True(book.Observe(1, EstateKind.FreeCompanyHouse, "Adamantoise", fc, Now).IsNew);
        Assert.False(book.Observe(2, EstateKind.FreeCompanyHouse, "Adamantoise", fc, Now).IsNew);
        Assert.Single(book.All);
    }
}
