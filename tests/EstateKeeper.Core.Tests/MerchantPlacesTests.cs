using EstateKeeper.Core.Shopping;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>Where merchants stand comes from a list, and only those no list knows are looked for in the map files.</summary>
public sealed class MerchantPlacesTests : IDisposable
{
    private const string Game = "ffxiv 2026.12.01.0000.0000, ex1 2026.11.01.0000.0000";
    private static readonly MerchantSpot[] Spots = [new(1002, 129, 1.5f, 2.25f, -3.125f), new(1001, 132, 4, 5, 6), new(1002, 129, 7, 8, 9)];
    private readonly string folder = Directory.CreateTempSubdirectory("merchant-places").FullName;

    private string File1 => Path.Combine(folder, MerchantPlaces.FileName);

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void They_come_back_as_they_were_and_in_their_order()
    {
        Assert.True(MerchantPlaces.Save(File1, Game, [1003, 1001, 1002], Spots));
        var saved = MerchantPlaces.Load(File1)!;
        Assert.Equal(Spots, saved.Spots);
        Assert.Equal([1001, 1002, 1003], saved.LookedFor);
        Assert.Equal(Game, saved.Game);
        Assert.Single(Directory.GetFiles(folder));
    }

    // Merchants don't move (Renomaly, 2026-12-31), so the version of the game the list was made with doesn't matter.
    [Fact]
    public void Two_lists_together_know_everyone_and_the_first_one_counts()
    {
        var shipped = new MerchantPlaces { LookedFor = [1001, 1002, 1003], Spots = [.. Spots] };
        var own = new MerchantPlaces { LookedFor = [1002, 1003, 1004], Spots = [new(1002, 130, 0, 0, 0), new(1003, 131, 1, 1, 1), new(1004, 132, 2, 2, 2)] };

        var both = MerchantPlaces.Together(shipped, own);

        Assert.Equal([1001u, 1002u, 1003u, 1004u], both.LookedFor.Order());
        Assert.Equal([.. Spots, own.Spots[1], own.Spots[2]], both.Spots);
        Assert.Equal(Spots, MerchantPlaces.Together(shipped, null).Spots);
        Assert.Equal(own.Spots, MerchantPlaces.Together(null, own).Spots);
        Assert.Empty(MerchantPlaces.Together(null, null).LookedFor);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{\"reading\":1,\"game\":\"g\",\"lookedFor\":[1],\"spots\":[{\"npc\":1")]
    [InlineData("{\"reading\":1,\"game\":\"g\",\"lookedFor\":[1],\"spots\":[]}")]
    [InlineData("{\"reading\":1,\"game\":\"g\",\"lookedFor\":[1],\"spots\":[null]}")]
    [InlineData("{\"reading\":1,\"game\":\"g\",\"lookedFor\":null,\"spots\":[{\"npc\":1,\"territory\":129}]}")]
    [InlineData("{\"reading\":0,\"game\":\"g\",\"lookedFor\":[1],\"spots\":[{\"npc\":1,\"territory\":129}]}")]
    [InlineData("{\"reading\":1,\"game\":\"g\",\"lookedFor\":[1],\"spots\":[{\"npc\":1,\"territory\":0}]}")]
    public void A_damaged_file_or_one_from_another_way_of_reading_counts_for_nothing(string text)
    {
        File.WriteAllText(File1, text);
        Assert.Null(MerchantPlaces.Load(File1));
    }

    [Fact]
    public void Nothing_is_kept_without_a_version_or_a_place_and_a_folder_that_is_missing_is_no_problem()
    {
        Assert.False(MerchantPlaces.Save(File1, string.Empty, [1001], Spots));
        Assert.False(MerchantPlaces.Save(File1, Game, [1001], []));
        Assert.False(MerchantPlaces.Save(Path.Combine(folder, "gone", MerchantPlaces.FileName), Game, [1001], Spots));
        Assert.Null(MerchantPlaces.Load(File1));
    }

    [Fact]
    public void EstateKeeper_comes_with_a_list()
    {
        var list = MerchantPlaces.Shipped()!;
        Assert.InRange(list.LookedFor.Count, 500, 5_000);
        Assert.True(list.Spots.Select(s => s.Npc).Distinct().Count() > 200);
        Assert.Subset(list.LookedFor.ToHashSet(), list.Spots.Select(s => s.Npc).ToHashSet());
        Assert.NotEmpty(list.Game);
    }
}
