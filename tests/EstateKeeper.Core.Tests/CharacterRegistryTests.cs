using EstateKeeper.Core.Characters;

namespace EstateKeeper.Core.Tests;

public class CharacterRegistryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Observe_adds_then_updates()
    {
        var list = new List<TrackedCharacter>();
        var registry = new CharacterRegistry(list);

        Assert.True(registry.Observe(1001, "Alpha Test", 73, "Adamantoise", T0));
        Assert.False(registry.Observe(1001, "Alpha Renamed", 74, "Cactuar", T0.AddDays(1)));

        var character = Assert.Single(list);
        Assert.Equal("Alpha Renamed", character.Name);
        Assert.Equal("Cactuar", character.HomeWorldName);
        Assert.Equal(T0, character.FirstSeen);
        Assert.Equal(T0.AddDays(1), character.LastSeen);
    }

    [Fact]
    public void Zero_content_id_is_rejected()
    {
        var registry = new CharacterRegistry([]);

        Assert.Throws<ArgumentOutOfRangeException>(() => registry.Observe(0, "Nobody", 73, "Adamantoise", T0));
    }

    [Fact]
    public void Account_tags_are_trimmed_and_cleared()
    {
        var registry = new CharacterRegistry([]);
        registry.Observe(1, "A", 73, "Adamantoise", T0);

        Assert.True(registry.SetAccountTag(1, "  Main  "));
        Assert.Equal("Main", registry.Find(1)!.AccountTag);
        Assert.True(registry.SetAccountTag(1, "   "));
        Assert.Null(registry.Find(1)!.AccountTag);
        Assert.False(registry.SetAccountTag(2, "Main"));
    }

    [Fact]
    public void All_sorts_by_account_world_then_name_and_world_filter_works()
    {
        var registry = new CharacterRegistry([]);
        registry.Observe(1, "Zed", 73, "Adamantoise", T0);
        registry.Observe(2, "Amy", 74, "Cactuar", T0);
        registry.Observe(3, "Bea", 73, "Adamantoise", T0);
        registry.SetAccountTag(2, "Alt");

        Assert.Equal(["Bea", "Zed", "Amy"], registry.All.Select(c => c.Name));
        Assert.Equal(["Bea", "Zed"], registry.OnWorld("adamantoise").Select(c => c.Name));
    }

    [Fact]
    public void Remove_forgets_a_character()
    {
        var registry = new CharacterRegistry([]);
        registry.Observe(1, "A", 73, "Adamantoise", T0);

        Assert.True(registry.Remove(1));
        Assert.False(registry.Remove(1));
        Assert.Empty(registry.All);
    }
}
