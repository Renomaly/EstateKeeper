using EstateKeeper.Core.Shopping;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>The merchants' places from the map files are read once for each version of the game.</summary>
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
        Assert.Equal(Spots, MerchantPlaces.Load(File1, Game, new HashSet<uint> { 1001, 1002, 1003 }));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void A_merchant_no_longer_wanted_is_left_out()
    {
        MerchantPlaces.Save(File1, Game, [1001, 1002], Spots);
        Assert.Equal([Spots[1]], MerchantPlaces.Load(File1, Game, new HashSet<uint> { 1001 }));
    }

    [Fact]
    public void A_game_update_or_a_merchant_never_looked_for_reads_the_map_files_again()
    {
        MerchantPlaces.Save(File1, Game, [1001, 1002], Spots);
        Assert.Null(MerchantPlaces.Load(File1, Game + ".1", new HashSet<uint> { 1001 }));
        Assert.Null(MerchantPlaces.Load(File1, Game, new HashSet<uint> { 1001, 1003 }));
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
    public void A_damaged_file_reads_the_map_files_again(string text)
    {
        File.WriteAllText(File1, text);
        Assert.Null(MerchantPlaces.Load(File1, "g", new HashSet<uint> { 1 }));
    }

    [Fact]
    public void Nothing_is_kept_without_a_version_or_a_place_and_a_folder_that_is_missing_is_no_problem()
    {
        Assert.False(MerchantPlaces.Save(File1, string.Empty, [1001], Spots));
        Assert.False(MerchantPlaces.Save(File1, Game, [1001], []));
        Assert.False(MerchantPlaces.Save(Path.Combine(folder, "gone", MerchantPlaces.FileName), Game, [1001], Spots));
        Assert.Null(MerchantPlaces.Load(File1, Game, new HashSet<uint> { 1001 }));
    }

    // With the file it comes with, a new install doesn't read the map files. Its version is the one of the game it was made with.
    [Fact]
    public void The_file_EstateKeeper_comes_with_is_read_for_its_own_version_of_the_game_only()
    {
        using var file = typeof(MerchantPlaces).Assembly.GetManifestResourceStream(MerchantPlaces.FileName)!;
        using var json = System.Text.Json.JsonDocument.Parse(file);
        var game = json.RootElement.GetProperty("game").GetString()!;
        var lookedFor = json.RootElement.GetProperty("lookedFor").EnumerateArray().Select(n => n.GetUInt32()).ToHashSet();

        var spots = MerchantPlaces.Shipped(game, lookedFor);
        Assert.NotNull(spots);
        Assert.Equal(json.RootElement.GetProperty("spots").GetArrayLength(), spots.Count);
        Assert.Null(MerchantPlaces.Shipped(game + ".1", lookedFor));
        Assert.Null(MerchantPlaces.Shipped(game, new HashSet<uint>(lookedFor) { 1 }));
    }
}
