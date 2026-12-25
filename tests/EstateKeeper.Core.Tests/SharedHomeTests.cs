using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class SharedHomeTests
{
    private const ulong Kai = 1, Rho = 2;
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
    private static readonly HouseAddress Shirogane = new(66, ResidentialDistrict.Shirogane, 11, 5, 0, false, false);
    private static readonly (string, HouseAddress)[] Listed = [("Gilgamesh", Shirogane)];

    [Fact]
    public void AHomeSharedWithSeveralCharactersIsOneHome()
    {
        var saved = new List<Estate>();
        var book = new EstateBook([], shared: saved);

        var found = Assert.Single(book.ReconcileShared(Kai, Listed, Now));
        Assert.Empty(book.ReconcileShared(Rho, Listed, Now));

        Assert.Same(found, Assert.Single(book.Shared));
        Assert.Same(found, Assert.Single(saved));
        Assert.Equal([Kai, Rho], found.Members);
        Assert.Same(found, book.Find(found.Id));
        Assert.Same(found, book.HomeAt("Gilgamesh", Shirogane));
    }

    [Fact]
    public void ItIsNeverOneOfThePlayersOwn()
    {
        var book = new EstateBook([], shared: []);
        var home = book.ReconcileShared(Kai, Listed, Now)[0];
        var later = Now.AddDays(60);

        Assert.Empty(book.All);
        Assert.Empty(book.Statuses(later));
        Assert.Empty(book.DueWarnings(Now, later));
        Assert.False(home.CanBeDemolished);
        Assert.Equal(DemolitionState.Exempt, book.Status(home, later).State);
        Assert.Null(book.HouseFor(new HouseVisit(Kai, "Gilgamesh", ResidentialDistrict.Shirogane, 11, 5)));
    }

    [Fact]
    public void AHomeIsCalledWhatItsPlacardSaysUntilThePlayerNamesIt()
    {
        var home = new Estate { World = "Gilgamesh", District = ResidentialDistrict.Shirogane, Ward = 11, Plot = 5 };
        var chamber = new Estate { Kind = EstateKind.PrivateChamber, World = "Gilgamesh", District = ResidentialDistrict.Shirogane, Ward = 11, Plot = 5, Room = 3 };
        var book = new EstateBook([chamber, home]);

        Assert.Null(book.ReadName("Gilgamesh", Shirogane, string.Empty));
        Assert.Null(book.ReadName("Jenova", Shirogane, "Violet Rest"));
        Assert.Null(book.ReadName("Gilgamesh", Shirogane with { Plot = 6 }, "Violet Rest"));
        Assert.Equal((home, string.Empty), book.ReadName("Gilgamesh", Shirogane, "Violet Rest"));
        Assert.Equal("Violet Rest", home.Nickname);
        Assert.Null(book.ReadName("Gilgamesh", Shirogane, "Violet Rest"));

        // Renamed in the game, it's renamed here.
        Assert.Equal((home, "Violet Rest"), book.ReadName("Gilgamesh", Shirogane, "Amberdome"));
        Assert.Equal("Amberdome", home.Nickname);

        // The player's own word counts, a name they took away too.
        home.Nickname = string.Empty;
        book.ReadName("Gilgamesh", Shirogane, "Violet Rest");
        Assert.Equal(string.Empty, home.Nickname);
        home.Nickname = "Ours";
        book.ReadName("Gilgamesh", Shirogane, "Amberdome");
        Assert.Equal(("Ours", "Amberdome"), (home.Nickname, home.PlacardName));
        Assert.Equal(string.Empty, chamber.Nickname);
    }

    [Fact]
    public void AVisitIsRememberedButResetsNothing()
    {
        var book = new EstateBook([], shared: []);
        var home = book.ReconcileShared(Kai, Listed, Now)[0];
        Assert.Equal(VisitSource.Assumed, home.LastVisitSource);

        Assert.Null(book.RecordVisit(new HouseVisit(Kai, "Gilgamesh", ResidentialDistrict.Shirogane, 11, 5), Now.AddDays(1)));
        Assert.Equal((Now.AddDays(1), VisitSource.Seen), (home.LastVisitAt, home.LastVisitSource));
    }

    [Fact]
    public void ItEndsOnlyAfterSeveralScansWithoutIt()
    {
        var book = new EstateBook([], shared: []);
        var home = book.ReconcileShared(Kai, Listed, Now)[0];
        book.ReconcileShared(Rho, Listed, Now);

        for (var scan = 0; scan < EstateBook.MissesBeforeGone; scan++)
        {
            Assert.Equal([Kai, Rho], home.Members);
            book.ReconcileShared(Kai, [], Now.AddMinutes(2 * scan));
        }

        Assert.Equal([Rho], home.Members);
        Assert.Null(home.NotListedSince); // Still shared with Rho.

        for (var scan = 0; scan < EstateBook.MissesBeforeGone; scan++)
        {
            book.ReconcileShared(Rho, [], Now.AddHours(1));
        }

        Assert.Equal(Now.AddHours(1), home.NotListedSince);
        Assert.Same(home, Assert.Single(book.Shared)); // Its projects and notes stay until the player removes it.

        book.ReconcileShared(Kai, Listed, Now.AddDays(1));
        Assert.Null(home.NotListedSince);
        Assert.Equal([Kai], home.Members);
    }

    [Fact]
    public void AVisitToAnotherWorldNeverEndsIt()
    {
        var book = new EstateBook([], shared: []);
        var home = book.ReconcileShared(Kai, Listed, Now)[0];
        for (var scan = 0; scan < 50; scan++)
        {
            book.ReconcileShared(Kai, [], Now.AddMinutes(2 * scan), atHome: false);
        }

        Assert.Equal([Kai], home.Members);
        Assert.Null(home.NotListedSince);
    }

    [Fact]
    public void AMissedScanInBetweenStartsTheCountAgain()
    {
        var book = new EstateBook([], shared: []);
        var home = book.ReconcileShared(Kai, Listed, Now)[0];
        for (var round = 0; round < 4; round++)
        {
            book.ReconcileShared(Kai, [], Now);
            book.ReconcileShared(Kai, [], Now);
            book.ReconcileShared(Kai, Listed, Now);
        }

        Assert.Equal([Kai], home.Members);
    }

    [Fact]
    public void AHouseOfAnotherOfThePlayersCharactersIsTheirsNotShared()
    {
        var book = new EstateBook([], shared: []);
        book.Observe(Rho, EstateKind.PersonalHouse, "Gilgamesh", Shirogane, Now);

        Assert.Empty(book.ReconcileShared(Kai, Listed, Now));
        Assert.Empty(book.Shared);
    }

    [Fact]
    public void ASharedHomeTurnsOutToBeThePlayersOwn()
    {
        var book = new EstateBook([], shared: []);
        var home = book.ReconcileShared(Kai, Listed, Now)[0];
        home.Notes = "Violet curtains";
        home.Nickname = "Hanami House";

        var (own, isNew) = book.Observe(Rho, EstateKind.PersonalHouse, "Gilgamesh", Shirogane, Now.AddDays(1));

        Assert.True(isNew);
        Assert.Same(home, own); // The same home, so projects that are for it stay with it.
        Assert.Equal(("Violet curtains", "Hanami House"), (own.Notes, own.Nickname));
        Assert.False(own.Shared);
        Assert.True(own.CanBeDemolished);
        Assert.Equal(Rho, own.OwnerCharacterId);
        Assert.Empty(book.Shared);
        Assert.Same(own, Assert.Single(book.All));
    }

    [Fact]
    public void SharedHomesAreSavedApartAndReadBackAsShared()
    {
        var data = new EstateData();
        Assert.DoesNotContain("sharedHomes", JsonSerializer.Serialize(data, Options), StringComparison.Ordinal);
        Assert.DoesNotContain("sharedFurnishings", JsonSerializer.Serialize(data, Options), StringComparison.Ordinal);

        new EstateBook(data.Estates, shared: data.SharedHomes ??= []).ReconcileShared(Kai, Listed, Now);
        var json = JsonSerializer.Serialize(data, Options);
        Assert.DoesNotContain("\"shared\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"look\"", json, StringComparison.Ordinal);

        var loaded = JsonSerializer.Deserialize<EstateData>(json, Options)!;
        Assert.Empty(loaded.Estates);
        Assert.True(Assert.Single(new EstateBook(loaded.Estates, shared: loaded.SharedHomes).Shared).Shared);
    }

    [Fact]
    public void ChoresOfASharedHomeAreRemindedOf()
    {
        var book = new EstateBook([], shared: []);
        var home = book.ReconcileShared(Kai, Listed, Now)[0];
        home.Chores.Add(new Chore { Title = "Tend the garden", Every = TimeSpan.FromHours(1), LastDoneAt = Now, Remind = true });

        Assert.Same(home, Assert.Single(book.DueChores(Now, Now.AddHours(2))).Estate);
    }

    [Fact]
    public void RemovingWorksForBoth()
    {
        var book = new EstateBook([], shared: []);
        var shared = book.ReconcileShared(Kai, Listed, Now)[0];
        var own = book.Observe(Kai, EstateKind.Apartment, "Gilgamesh", new HouseAddress(66, ResidentialDistrict.Mist, 5, 0, 12, true, false), Now).Estate;

        Assert.True(book.Remove(shared.Id));
        Assert.True(book.Remove(own.Id));
        Assert.False(book.Remove(own.Id));
        Assert.Empty(book.Shared);
        Assert.Empty(book.All);
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
}
