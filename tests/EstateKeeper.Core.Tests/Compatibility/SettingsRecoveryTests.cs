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

    [Fact]
    public void A_setting_named_twice_doesnt_stop_the_check()
    {
        // A read-only setting that was saved once by itself and once among the kept unknown settings.
        const string twice = """{ "SaveStamp": "def", "AlertsReachPlayer": true, "AlertsInChat": true, "AlertsReachPlayer": true }""";
        const string copyTwice = """{ "SaveStamp": "abc", "AlertsReachPlayer": true, "ShoppingStrategy": 2, "AlertsReachPlayer": false, "ShoppingStrategy": 1 }""";

        Assert.Null(SettingsRecovery.MissingSettings(twice, copyTwice, "SaveStamp"));
        Assert.Null(SettingsRecovery.MissingSettings(twice, twice, "SaveStamp"));

        var missing = JsonNode.Parse(SettingsRecovery.MissingSettings("""{ "AlertsInChat": true, "AlertsInChat": false }""", copyTwice, "SaveStamp")!)!.AsObject();

        Assert.Equal(["AlertsReachPlayer", "ShoppingStrategy"], missing.Select(p => p.Key));
        Assert.Equal(1, (int)missing["ShoppingStrategy"]!);
    }
}
