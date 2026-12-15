using System.Text.Json.Nodes;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Tests.Compatibility;

public sealed class SettingsRecoveryTests
{
    private const string Copy = """
        { "$type": "EstateKeeper.Configuration, EstateKeeper", "SaveStamp": "abc", "AlertsInChat": false, "ShoppingStrategy": 2, "ShoppingRetainers": [1, 2], "DirectoryButtonPosition": null }
        """;

    [Fact]
    public void Settings_stable_dropped_come_back_and_its_own_changes_stay()
    {
        const string stable = """{ "$type": "EstateKeeper.Configuration, EstateKeeper", "AlertsInChat": true, "DirectoryButtonPosition": null }""";

        var missing = JsonNode.Parse(SettingsRecovery.MissingSettings(stable, Copy, "SaveStamp")!)!.AsObject();

        Assert.Equal(["ShoppingStrategy", "ShoppingRetainers"], missing.Select(p => p.Key));
        Assert.Equal(2, (int)missing["ShoppingStrategy"]!);
    }

    [Fact]
    public void Nothing_is_restored_over_a_file_this_build_saved()
    {
        const string current = """{ "SaveStamp": "def", "AlertsInChat": true }""";

        Assert.Null(SettingsRecovery.MissingSettings(current, Copy, "SaveStamp"));
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("""{ "AlertsInChat": true }""")]
    public void A_broken_or_unstamped_safety_copy_restores_nothing(string copy)
    {
        Assert.Null(SettingsRecovery.MissingSettings("""{ "AlertsInChat": true }""", copy, "SaveStamp"));
    }
}
