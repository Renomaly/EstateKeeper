using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Storage;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class AvailabilityTests
{
    private const uint Bed = 6542;
    private const ulong Me = 1;
    private const ulong Alt = 2;
    private static readonly Guid Here = Guid.NewGuid();
    private static readonly Guid OtherHouse = Guid.NewGuid();
    private static readonly Guid Project = Guid.NewGuid();
    private static readonly Guid OtherProject = Guid.NewGuid();

    private static FurnishingStock Stock(StockPlace place, int count, ulong character = 0, Guid? estate = null) => new()
    {
        Key = $"{place}:{character}:{estate}",
        Place = place,
        CharacterId = character,
        EstateId = estate,
        Items = new Dictionary<uint, int> { [Bed] = count },
    };

    private static ItemAvailability For(int required, IEnumerable<FurnishingStock> stocks, AvailabilityOptions? options = null, IEnumerable<DecorReservation>? reservations = null, int inFlight = 0) =>
        Availability.For(Bed, required, stocks, Me, Project, Here, reservations ?? [], options ?? new AvailabilityOptions(), inFlight);

    [Theory]
    [InlineData(StockPlace.PlacedIndoors, 0UL, true, OwnershipState.PlacedHere)]
    [InlineData(StockPlace.PlacedOutdoors, 0UL, false, OwnershipState.PlacedElsewhere)]
    [InlineData(StockPlace.Storeroom, 0UL, true, OwnershipState.NeedsRetrieval)]
    [InlineData(StockPlace.Bags, Me, false, OwnershipState.AvailableNow)]
    [InlineData(StockPlace.Bags, Alt, false, OwnershipState.OtherCharacter)]
    [InlineData(StockPlace.Retainer, Me, false, OwnershipState.NeedsRetrieval)]
    [InlineData(StockPlace.Retainer, Alt, false, OwnershipState.OtherCharacter)]
    public void EachPlaceHasItsState(StockPlace place, ulong character, bool inProjectHouse, OwnershipState expected)
    {
        var stock = Stock(place, 1, character, place is StockPlace.Bags or StockPlace.Retainer ? null : inProjectHouse ? Here : OtherHouse);
        Assert.Equal(expected, Availability.StateOf(stock, Me, Here));
    }

    [Fact]
    public void DefaultsCountRetrievalButNotOtherHousesOrCharacters()
    {
        var stocks = new[]
        {
            Stock(StockPlace.Bags, 1, Me),
            Stock(StockPlace.Retainer, 1, Me),
            Stock(StockPlace.PlacedIndoors, 1, estate: OtherHouse),
            Stock(StockPlace.Bags, 1, Alt),
        };
        var a = For(5, stocks);
        Assert.Equal(2, a.Counted);
        Assert.Equal(1, a.ToRetrieve);
        Assert.Equal(3, a.Missing);
        Assert.Equal(1, a.Counts[OwnershipState.PlacedElsewhere]);
        Assert.Equal(1, a.Counts[OwnershipState.OtherCharacter]);

        var all = For(5, stocks, new AvailabilityOptions { PlacedElsewhereCounts = true, OtherCharactersCount = true });
        Assert.Equal(4, all.Counted);

        var noRetrieval = For(5, stocks, new AvailabilityOptions { RetrievalCounts = false });
        Assert.Equal(1, noRetrieval.Counted);
        Assert.Equal(0, noRetrieval.ToRetrieve);
    }

    [Fact]
    public void PlacedHereCountsFirstAndNeverOverTheNeed()
    {
        var a = For(2, [Stock(StockPlace.PlacedIndoors, 3, estate: Here), Stock(StockPlace.Bags, 2, Me)]);
        Assert.Equal(2, a.Counted);
        Assert.Equal(0, a.Missing);
        Assert.Equal(3, a.Counts[OwnershipState.PlacedHere]);
    }

    [Fact]
    public void TwoListsInOneRunDoNotBothCountTheSameStock()
    {
        // Each list needs 2 and 2 are owned. Alone, each would count both. In one run the first list's 2 aren't there
        // for the second, so the run buys the 2 that are really missing.
        var stocks = new[] { Stock(StockPlace.Bags, 2, Me) };
        var first = For(2, stocks);
        var second = Availability.For(Bed, 2, stocks, Me, OtherProject, null, [], new AvailabilityOptions(), before: [new UsedPieces(Project, first.Used)]);

        Assert.Equal((2, 0), (first.Counted, first.Missing));
        Assert.Equal((0, 2, 0), (second.Counted, second.Missing, second.ToReview));
    }

    [Fact]
    public void AnotherProjectsReservationIsNeverCountedTwice()
    {
        var stocks = new[] { Stock(StockPlace.Bags, 2, Me), Stock(StockPlace.Retainer, 1, Me) };
        var reservations = new[]
        {
            new DecorReservation { ProjectId = OtherProject, ItemId = Bed, Count = 2 },
            new DecorReservation { ProjectId = Project, ItemId = Bed, Count = 1 },
        };

        // What the other project keeps waits for a choice, and is missing once the player chose to get more.
        var mine = For(3, stocks, reservations: reservations);
        Assert.Equal(1, mine.Counted);
        Assert.Equal(2, mine.Counts[OwnershipState.Reserved]);
        Assert.Equal((2, 0), (mine.Reserved, mine.Missing));
        var own = For(3, stocks, new AvailabilityOptions { GetsOwn = true }, reservations);
        Assert.Equal((1, 0, 2), (own.Counted, own.Reserved, own.Missing));

        var theirs = Availability.For(Bed, 3, stocks, Me, OtherProject, null, reservations, new AvailabilityOptions());
        Assert.Equal(2, theirs.Counted);
        Assert.True(mine.Counted + theirs.Counted <= 3);
    }

    [Fact]
    public void PiecesInFlightAreNotBoughtAgain()
    {
        var a = For(3, [Stock(StockPlace.Bags, 1, Me)], inFlight: 1);
        Assert.Equal(1, a.Missing);
    }
}

public class AcquisitionTests
{
    private const uint Bed = 6542;
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);

    private static ItemAvailability Need(int required, int owned = 0, int retrieve = 0) =>
        new(Bed, required, new Dictionary<OwnershipState, int>(), owned + retrieve, 0, []) { ToRetrieve = retrieve };

    private static PriceBook Book(params MarketListing[] listings)
    {
        var book = new PriceBook();
        book.Add(
        [
            new ItemMarket
            {
                ItemId = Bed,
                Scope = "North-America",
                Listings = listings,
                ListingsCount = listings.Length,
                LastUpload = Now.AddMinutes(-5),
                FetchedAt = Now,
            },
        ]);
        return book;
    }

    private static MarketListing L(int quantity, long unit, string world = "Adamantoise") => new(world, quantity, unit, false, 0, Now, $"{world}{unit}{quantity}");

    private static AcquisitionOptions Options() => new() { Scope = "North-America" };

    private static ItemSourceInfo Market => new(null, string.Empty, true, null, null);

    [Fact]
    public void OwnedAndRetrievePiecesComeFirst()
    {
        var line = Acquisition.PlanItem(Bed, "Bed", Need(3, owned: 1, retrieve: 1), Market, Book(L(1, 100)), Options(), Now);
        Assert.Equal([SourceKind.Owned, SourceKind.Retrieve, SourceKind.Market], line.Lines.Select(l => l.Kind));
        Assert.Equal(105, line.Cost);
        Assert.Null(line.Unresolved);
    }

    [Fact]
    public void ListingsOnTwoWorldsBecomeTwoLines()
    {
        var line = Acquisition.PlanItem(Bed, "Bed", Need(2), Market, Book(L(1, 100, "Adamantoise"), L(1, 120, "Cactuar"), L(1, 500, "Gilgamesh")), Options(), Now);
        Assert.Equal(["Adamantoise", "Cactuar"], line.Lines.Select(l => l.Where).Order());
        Assert.Equal(105 + 126, line.Cost);
    }

    [Fact]
    public void MerchantWinsWhenCheaperAndFillsWhatTheMarketLacks()
    {
        var shop = new ItemSourceInfo(110, "Housing Merchant", true, null, null);
        var cheaper = Acquisition.PlanItem(Bed, "Bed", Need(2), shop, Book(L(1, 200), L(1, 200)), Options(), Now);
        Assert.Equal(SourceKind.Merchant, Assert.Single(cheaper.Lines).Kind);
        Assert.Equal((220, 110), (cheaper.Cost, cheaper.Each));

        var mix = Acquisition.PlanItem(Bed, "Bed", Need(3), shop, Book(L(1, 50)), Options(), Now);
        Assert.Equal([SourceKind.Market, SourceKind.Merchant], mix.Lines.Select(l => l.Kind));
        Assert.Equal((52 + 220, 91), (mix.Cost, mix.Each));
    }

    [Fact]
    public void ExcludedWorldsAndForcedWorldsAreRespected()
    {
        var book = Book(L(1, 100, "Adamantoise"), L(1, 300, "Cactuar"));
        var options = Options();
        options.ExcludedWorlds.Add("Adamantoise");
        Assert.Equal("Cactuar", Assert.Single(Acquisition.PlanItem(Bed, "Bed", Need(1), Market, book, options, Now).Lines).Where);

        var forced = Options();
        forced.Overrides[Bed] = new ItemOverride { ItemId = Bed, ForceWorld = "Cactuar" };
        Assert.Equal("Cactuar", Assert.Single(Acquisition.PlanItem(Bed, "Bed", Need(1), Market, book, forced, Now).Lines).Where);
    }

    [Fact]
    public void ExcludedManualAndUnpricedItemsAreNeverPricedAtZero()
    {
        var excluded = Options();
        excluded.ExcludedItems.Add(Bed);
        Assert.Equal(UnresolvedReason.Excluded, Acquisition.PlanItem(Bed, "Bed", Need(1), Market, Book(L(1, 1)), excluded, Now).Unresolved!.Reason);

        var manual = Options();
        manual.Overrides[Bed] = new ItemOverride { ItemId = Bed, Manual = true };
        var mine = Acquisition.PlanItem(Bed, "Bed", Need(1), Market, Book(L(1, 1)), manual, Now);
        Assert.Equal(SourceKind.Manual, Assert.Single(mine.Lines).Kind);
        Assert.Equal(0, mine.Cost);

        var unpriced = Acquisition.PlanItem(Bed, "Bed", Need(2), Market, new PriceBook(), Options(), Now);
        Assert.Equal(UnresolvedReason.Unpriced, unpriced.Unresolved!.Reason);
        Assert.True(unpriced.HasUnpriced);
        Assert.Null(unpriced.Each);
        var plan = new AcquisitionPlan([unpriced]);
        Assert.Equal(1, plan.UnpricedItems);
        Assert.Equal(0, plan.Cost);
    }

    [Fact]
    public void AnExchangeTakesWhatOnlyLargerStacksCantCover()
    {
        // Renomaly's Red Maggots (2026-12-18): listed only in stacks of 25 to 99, also 5 Orange Gatherers' Scrips each.
        var scrips = new ItemSourceInfo(null, string.Empty, true, null, "5 Orange Gatherers' Scrips");
        var line = Acquisition.PlanItem(Bed, "Bed", Need(1), scrips, Book(L(5, 10)), Options(), Now);
        Assert.Null(line.Unresolved);
        Assert.Equal(SourceKind.SpecialCurrency, Assert.Single(line.Lines).Kind);

        // With a listing that fits, the market still wins.
        var fits = Acquisition.PlanItem(Bed, "Bed", Need(1), scrips, Book(L(1, 10)), Options(), Now);
        Assert.Equal(SourceKind.Market, Assert.Single(fits.Lines).Kind);

        // With no prices yet, it waits for them rather than switching.
        var unpriced = Acquisition.PlanItem(Bed, "Bed", Need(1), scrips, new PriceBook(), Options(), Now);
        Assert.Equal(UnresolvedReason.Unpriced, unpriced.Unresolved!.Reason);
    }

    [Fact]
    public void OnlyLargerStacksIsReportedInsteadOfOverbuying()
    {
        var line = Acquisition.PlanItem(Bed, "Bed", Need(1), Market, Book(L(5, 10)), Options(), Now);
        Assert.Equal(UnresolvedReason.OnlyLargerStacks, line.Unresolved!.Reason);

        var allowed = Options();
        allowed.MaxExcess = 4;
        Assert.Null(Acquisition.PlanItem(Bed, "Bed", Need(1), Market, Book(L(5, 10)), allowed, Now).Unresolved);
    }

    [Fact]
    public void CraftAndSpecialCurrencyAreSuggestionsWithoutGil()
    {
        var craft = Acquisition.PlanItem(Bed, "Bed", Need(1), new ItemSourceInfo(null, string.Empty, false, "Carpenter 50", null), new PriceBook(), Options(), Now);
        Assert.Equal(SourceKind.Craft, Assert.Single(craft.Lines).Kind);
        var scrips = Acquisition.PlanItem(Bed, "Bed", Need(1), new ItemSourceInfo(null, string.Empty, false, null, "Purple scrips"), new PriceBook(), Options(), Now);
        Assert.Equal(SourceKind.SpecialCurrency, Assert.Single(scrips.Lines).Kind);
        Assert.Equal(0, scrips.Cost);
        var nothing = Acquisition.PlanItem(Bed, "Bed", Need(1), ItemSourceInfo.None, new PriceBook(), Options(), Now);
        Assert.Equal(UnresolvedReason.NoSource, nothing.Unresolved!.Reason);
    }

    [Fact]
    public void AnItemSoldForSealsIsNotNotSoldWhenTheMarketIsForced()
    {
        // Some Mog Station items are sold in game (Renomaly, 2026-12-21): a source turned off isn't "not sold".
        var options = Options();
        options.Overrides[Bed] = new ItemOverride { ItemId = Bed, ForceSource = SourceKind.Market };
        var line = Acquisition.PlanItem(Bed, "Bed", Need(1), new ItemSourceInfo(null, string.Empty, false, null, "2,000 company seals"), new PriceBook(), options, Now);
        Assert.Equal(UnresolvedReason.SourceOff, line.Unresolved!.Reason);
    }

    [Fact]
    public void AnOlderSaveFileLoadsWithTheNewFieldsEmpty()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ek-acq-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "estate-data.json");
            File.WriteAllText(path, """
                {
                  "schemaVersion": 3,
                  "characters": [],
                  "decorProjects": [ { "id": "6f1c1a8e-0000-4000-8000-000000000001", "name": "Living room", "source": 0 } ],
                  "wishlist": [ { "itemId": 6542, "name": "Riviera Bed", "quantity": 2, "estimatedPrice": 5000 } ]
                }
                """);
            var data = new JsonFileStore<EstateData>(path).Load().Value;
            var project = Assert.Single(data.DecorProjects);
            Assert.Null(project.EstateId);
            Assert.Empty(project.Overrides);
            Assert.Empty(data.DecorReservations);
            Assert.Equal(5000, Assert.Single(data.Wishlist).EstimatedPrice);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}

public class ReMakePlaceDyeTests
{
    // Shaped like a real Re:MakePlace export (version 144): colour as RRGGBBAA, paintings as "material".
    private const string Layout = """
        {
          "interiorFixture": [ { "level": "Basement", "type": "Floor", "name": "Glade Flooring", "itemId": 6459, "color": "" } ],
          "exteriorFurniture": [],
          "interiorFurniture": [
            { "itemId": 8789, "name": "Armoire", "properties": { "color": "6A4B3700" } },
            { "itemId": 20734, "name": "Hingan Bookshelf", "properties": { "color": "6A4B3700" } },
            { "itemId": 15976, "name": "Combed Wool Rug", "properties": { "color": "3B4D3C00" } },
            { "itemId": 15976, "name": "Combed Wool Rug", "properties": { } },
            { "itemId": 16935, "name": "Grade 1 Picture Frame", "properties": { "material": { "name": "Painting of Lyhe Ghiah", "itemId": 28695 } } }
          ]
        }
        """;

    [Fact]
    public void CountsOneDyePerDyedPiece()
    {
        var dyes = ReMakePlaceLayout.Dyes(Layout);
        Assert.Equal(new LayoutDye(0x6A4B37, 2), dyes[0]);
        Assert.Equal(new LayoutDye(0x3B4D3C, 1), dyes[1]);
        Assert.Equal(2, dyes.Count);
    }

    [Fact]
    public void PaintingsInFramesAreItemsToo()
    {
        var items = ReMakePlaceLayout.Parse(Layout);
        Assert.Contains(items, i => i.ItemId == 28695 && i.Count == 1);
        Assert.Contains(items, i => i.ItemId == 15976 && i.Count == 2);
        Assert.DoesNotContain(items, i => i.ItemId == 6459);
    }

    [Theory]
    [InlineData("6A4B3700", 0x6A4B37u)]
    [InlineData("", null)]
    [InlineData("zz", null)]
    public void ReadsColours(string text, uint? expected) => Assert.Equal(expected, ReMakePlaceLayout.Colour(text));
}

public class DyeSpectrumTests
{
    [Theory]
    [InlineData("Dalamud Red", DyeBin.Standard)]
    [InlineData("Soot Black Dye", DyeBin.Standard)]
    [InlineData("Cherry Pink", DyeBin.Wide1)]
    [InlineData("Metallic Brass", DyeBin.Wide1)]
    [InlineData("Neon Green", DyeBin.Wide2)]
    [InlineData("Pure White", DyeBin.Own)]
    [InlineData("Jet Black", DyeBin.Own)]
    [InlineData("Metallic Silver", DyeBin.Own)]
    public void SortsColours(string name, DyeBin bin) => Assert.Equal(bin, DyeSpectrum.Of(name));

    [Fact]
    public void StandardHoldsEightyFive() =>
        Assert.Equal(85, typeof(DyeSpectrum).GetField("Standard", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .GetValue(null) is HashSet<string> s ? s.Count : 0);
}

public class DecorProjectOrderTests
{
    [Fact]
    public void OlderSavesTurnNewestFirstOnce()
    {
        var old = new DecorProject { Name = "Old", CreatedAt = DateTimeOffset.UnixEpoch };
        var recent = new DecorProject { Name = "New", CreatedAt = DateTimeOffset.UnixEpoch.AddDays(1) };
        var data = new EstateKeeper.Core.Storage.EstateData { DecorProjects = [old, recent] };
        DecorProjects.EnsureOrdered(data);
        Assert.Equal(["New", "Old"], data.DecorProjects.Select(p => p.Name));

        DecorProjects.Move(data.DecorProjects, recent.Id, 1);
        DecorProjects.EnsureOrdered(data);
        Assert.Equal(["Old", "New"], data.DecorProjects.Select(p => p.Name));
    }

    [Fact]
    public void MovesStayInsideTheList()
    {
        var a = new DecorProject { Name = "A" };
        var b = new DecorProject { Name = "B" };
        var list = new List<DecorProject> { a, b };
        Assert.False(DecorProjects.Move(list, a.Id, -1));
        Assert.True(DecorProjects.Move(list, a.Id, 1));
        Assert.Equal([b, a], list);
    }

    [Fact]
    public void Two_projects_change_places_and_the_rest_stay()
    {
        var a = new DecorProject { Name = "A" };
        var b = new DecorProject { Name = "B" };
        var c = new DecorProject { Name = "C" };
        var list = new List<DecorProject> { a, b, c };
        Assert.True(DecorProjects.Swap(list, a.Id, c.Id));
        Assert.Equal([c, b, a], list);
        Assert.False(DecorProjects.Swap(list, a.Id, a.Id));
        Assert.False(DecorProjects.Swap(list, a.Id, Guid.NewGuid()));
        Assert.Equal([c, b, a], list);
    }
}
