using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Core.Tests;

/// <summary>What the player types finds an item, wherever they search for one.</summary>
public sealed class NameSearchTests
{
    private static readonly string[] Items = ["Fish Meal", "Grade 3 Thanalan Topsoil", "Chair Edge", "Red Brick", "Manor Fireplace", "Potter's Wheel"];

    [Theory]
    [InlineData("Fishmeal", "Fish Meal")]
    [InlineData("fish-meal", "Fish Meal")]
    [InlineData("topsoil grade", "Grade 3 Thanalan Topsoil")]
    [InlineData("fire place", "Manor Fireplace")]
    [InlineData("potters", "Potter's Wheel")]
    [InlineData("red", "Red Brick")]
    [InlineData("shmeal", "Fish Meal")]
    [InlineData("ired", "Chair Edge")]
    [InlineData("fishmonger", null)]
    [InlineData("xx", null)]
    [InlineData("-", null)]
    public void What_is_typed_finds_the_item(string typed, string? found) =>
        Assert.Equal(found is null ? [] : [found], NameSearch.Find(Items, i => i, typed));

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void Nothing_typed_finds_everything(string? typed) => Assert.Equal(Items, NameSearch.Find(Items, i => i, typed));
}
