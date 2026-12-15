using System.Text.Json;
using System.Text.Json.Nodes;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Tests.Compatibility;

/// <summary>Upgrading from stable 0.1.0.349 and going back to it, with files the real 0.1.0.349 build wrote.</summary>
public sealed class StableCompatibilityTests : IDisposable
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Compatibility", "Fixtures");
    private readonly string directory = Directory.CreateTempSubdirectory("ek-compat-").FullName;

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private string MainPath => Path.Combine(directory, "estate-data.json");

    private string SafetyPath => Path.Combine(directory, "estate-data.safety-copy.json");

    private JsonFileStore<EstateData> Store() => new(MainPath, keepUnknown: true, safetyCopy: SafetyPath, savedBy: "0.1.0.999");

    [Fact]
    public void Upgrading_from_stable_keeps_every_saved_value()
    {
        File.Copy(Path.Combine(Fixtures, "stable-0.1.0.349", "estate-data.json"), MainPath);
        File.Copy(Path.Combine(Fixtures, "stable-0.1.0.349", "lottery-history.json"), Path.Combine(directory, HistoryStorage.FileName));
        var before = Read(MainPath);
        var historyBefore = Read(Path.Combine(directory, HistoryStorage.FileName));

        var store = Store();
        var loaded = store.Load();
        Assert.Null(loaded.RecoveredFrom);
        Assert.Empty(loaded.Restored);
        Assert.Null(loaded.SavedBy);
        var migration = DataMigrations.Migrate(loaded.Value, new LotteryClock());
        Assert.False(migration.IsNewerThanSupported);
        var historyFile = HistoryStorage.StoreIn(directory);
        var history = HistoryStorage.Open(loaded.Value, historyFile);
        Assert.Null(history.RecoveredFrom);
        store.Save(loaded.Value);
        historyFile.Save(history.History);

        AssertContains(before, Read(MainPath), "$");
        historyBefore.AsObject().Remove("format");
        AssertContains(historyBefore, Read(Path.Combine(directory, HistoryStorage.FileName)), "$");

        // Spot checks of what players care about, by name.
        var data = Store().Load().Value;
        Assert.Equal(2, data.Entries.Count);
        Assert.Equal(2, data.Estates.Count);
        Assert.Equal(2, data.Budgets.Count);
        Assert.Equal(2, data.Wishlist.Count);
        Assert.Equal(2, data.Watchlist.Count);
        Assert.Equal(2, data.Characters.Count);
        Assert.Equal(2, data.Relocations.Count);
        Assert.Equal(2, data.Directory.Count);
    }

    [Fact]
    public void Stable_drops_testing_data_and_the_next_load_restores_all_of_it()
    {
        var testing = Path.Combine(Fixtures, "downgrade", "testing.json");
        File.Copy(Path.Combine(Fixtures, "downgrade", "after-stable-0.1.0.349.json"), MainPath);
        File.Copy(testing, SafetyPath);
        var stableFile = File.ReadAllText(MainPath);

        var loaded = Store().Load();

        Assert.Null(loaded.RecoveredFrom);
        Assert.Contains("$.decorProjects", loaded.Restored);
        Assert.Contains("$.shoppingHistory", loaded.Restored);
        Assert.Contains("$.activeRun", loaded.Restored);
        Assert.Contains(loaded.Restored, p => p.StartsWith("$.wishlist[", StringComparison.Ordinal) && p.EndsWith(".projectId", StringComparison.Ordinal));
        Assert.Contains(loaded.Restored, p => p.StartsWith("$.budgets[", StringComparison.Ordinal) && p.EndsWith(".progress", StringComparison.Ordinal));
        Assert.DoesNotContain(loaded.Restored, p => p.EndsWith(JsonFileStore<EstateData>.StampProperty, StringComparison.Ordinal));

        // Nothing written over: the file as stable left it, and the safety copy, are both kept aside.
        Assert.Equal(stableFile, File.ReadAllText(MainPath));
        Assert.Equal(stableFile, File.ReadAllText(loaded.RestoreBackup!));
        Assert.Equal(File.ReadAllText(testing), File.ReadAllText(loaded.RestoreBackup + ".safety-copy"));

        var expected = Read(testing).AsObject();
        expected.Remove(JsonFileStore<EstateData>.StampProperty);
        var actual = JsonSerializer.SerializeToNode(loaded.Value, Options)!;
        Assert.True(JsonNode.DeepEquals(expected, actual), "Restored data differs from what the testing build saved.");
    }

    [Fact]
    public void Restoring_does_not_bring_back_what_was_deleted_or_cleared_on_stable()
    {
        File.Copy(Path.Combine(Fixtures, "downgrade", "testing.json"), SafetyPath);
        var main = Read(Path.Combine(Fixtures, "downgrade", "after-stable-0.1.0.349.json")).AsObject();
        var wishlist = main["wishlist"]!.AsArray();
        var deleted = (string)wishlist[0]!["id"]!;
        wishlist.RemoveAt(0);
        var cleared = wishlist[0]!.AsObject();
        // A property stable knows that is left out when empty (null), as stable writes it after the player clears it.
        var blank = JsonSerializer.SerializeToNode(new Core.Money.WishlistItem(), Options)!.AsObject();
        var clearedName = cleared.First(p => p.Value is JsonValue && !blank.ContainsKey(p.Key) && SavedModel.Release12.Knows(typeof(Core.Money.WishlistItem), p.Key)).Key;
        Assert.True(SavedModel.Release12.Knows(typeof(Core.Money.WishlistItem), clearedName));
        cleared.Remove(clearedName);
        File.WriteAllText(MainPath, main.ToJsonString());

        var data = Store().Load().Value;

        var item = Assert.Single(data.Wishlist);
        Assert.NotEqual(deleted, item.Id.ToString());
        Assert.NotNull(item.ProjectId);
        var written = JsonSerializer.SerializeToNode(item, Options)!.AsObject();
        Assert.False(written.ContainsKey(clearedName), $"{clearedName} was cleared on stable and must stay cleared.");
    }

    [Fact]
    public void A_file_this_build_saved_is_never_restored_over()
    {
        var store = Store();
        var data = new EstateData();
        data.DecorProjects.Add(new() { Name = "Kept" });
        store.Save(data);
        data.DecorProjects.Clear();
        store.Save(data);
        File.Copy(Path.Combine(Fixtures, "downgrade", "testing.json"), SafetyPath, overwrite: true);

        var loaded = Store().Load();

        Assert.Empty(loaded.Restored);
        Assert.Empty(loaded.Value.DecorProjects);
        Assert.Equal("0.1.0.999", loaded.SavedBy);
    }

    [Fact]
    public void Each_save_writes_a_matching_safety_copy()
    {
        var store = Store();
        store.Save(new EstateData());

        var main = Read(MainPath).AsObject();
        Assert.True(main.ContainsKey(JsonFileStore<EstateData>.StampProperty));
        Assert.Equal("0.1.0.999", (string?)main[JsonFileStore<EstateData>.SavedByProperty]);
        Assert.Equal(File.ReadAllText(MainPath), File.ReadAllText(SafetyPath));
        Assert.False(File.Exists(MainPath + ".tmp"));
        Assert.False(File.Exists(SafetyPath + ".tmp"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_stamped_save_reads_back_the_same(bool compact)
    {
        var store = new JsonFileStore<EstateData>(MainPath, compact: compact, safetyCopy: SafetyPath, savedBy: "0.1.0.999");
        var data = (EstateData)new ModelFiller((t, p) => t == typeof(EstateData) && p is "SchemaVersion" or "EntryHistory" or "LotteryHistory").Fill(typeof(EstateData));

        store.Save(data);
        var loaded = store.Load();

        Assert.Equal("0.1.0.999", loaded.SavedBy);
        Assert.Empty(loaded.Restored);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(data, Options), JsonSerializer.SerializeToNode(loaded.Value, Options)));
        Assert.Equal(compact, !File.ReadAllText(MainPath).Contains('\n', StringComparison.Ordinal));
    }

    [Fact]
    public void An_unreadable_safety_copy_is_ignored()
    {
        File.Copy(Path.Combine(Fixtures, "downgrade", "after-stable-0.1.0.349.json"), MainPath);
        File.WriteAllText(SafetyPath, "{ broken");

        var loaded = Store().Load();

        Assert.Null(loaded.RecoveredFrom);
        Assert.Empty(loaded.Restored);
        Assert.Equal(2, loaded.Value.Wishlist.Count);
        Assert.Equal("{ broken", File.ReadAllText(SafetyPath));
    }

    [Fact]
    public void Data_from_a_newer_version_survives_this_version_saving_it()
    {
        var data = JsonSerializer.SerializeToNode(new ModelFiller((t, p) => t == typeof(EstateData) && p is "SchemaVersion" or "EntryHistory" or "LotteryHistory").Fill(typeof(EstateData)), Options)!.AsObject();
        data["futureTopLevel"] = new JsonObject { ["anything"] = new JsonArray(1, 2, 3) };
        data["wishlist"]![1]!["futureItemField"] = "kept";
        data["activeRun"]!["futureNested"] = 42;
        data["shoppingWith"]!.AsObject().First().Value!.AsArray();
        File.WriteAllText(MainPath, data.ToJsonString());

        var store = Store();
        var loaded = store.Load();
        Assert.True(store.KeepsUnknown);
        loaded.Value.Wishlist.Reverse();
        loaded.Value.Entries.RemoveAt(0);
        store.Save(loaded.Value);

        foreach (var path in new[] { MainPath, SafetyPath })
        {
            var saved = Read(path).AsObject();
            Assert.Equal(3, saved["futureTopLevel"]!["anything"]!.AsArray().Count);
            Assert.Equal("kept", (string?)saved["wishlist"]![0]!["futureItemField"]);
            Assert.Null(saved["wishlist"]![1]!["futureItemField"]);
            Assert.Equal(42, (int?)saved["activeRun"]!["futureNested"]);
            Assert.Single(saved["entries"]!.AsArray());
        }
    }

    [Fact]
    public void Loading_never_changes_the_stored_file()
    {
        foreach (var fixture in new[] { Path.Combine("stable-0.1.0.349", "estate-data.json"), Path.Combine("downgrade", "after-stable-0.1.0.349.json"), Path.Combine("downgrade", "testing.json") })
        {
            File.Copy(Path.Combine(Fixtures, fixture), MainPath, overwrite: true);
            File.Copy(Path.Combine(Fixtures, "downgrade", "testing.json"), SafetyPath, overwrite: true);
            var bytes = File.ReadAllBytes(MainPath);

            Store().Load();

            Assert.Equal(bytes, File.ReadAllBytes(MainPath));
        }
    }

    [Fact]
    public void A_file_of_the_wrong_shape_is_moved_aside_with_its_content_intact()
    {
        const string text = """{ "schemaVersion": 3, "entries": "not a list" }""";
        File.WriteAllText(MainPath, text);

        var loaded = Store().Load();

        Assert.NotNull(loaded.RecoveredFrom);
        Assert.Equal(text, File.ReadAllText(loaded.RecoveredFrom!));
        Assert.False(File.Exists(MainPath));
    }

    [Fact]
    public void Release12_model_matches_what_stable_really_dropped()
    {
        var testing = Read(Path.Combine(Fixtures, "downgrade", "testing.json")).AsObject();
        var stable = Read(Path.Combine(Fixtures, "downgrade", "after-stable-0.1.0.349.json")).AsObject();
        foreach (var (name, _) in testing)
        {
            if (name == JsonFileStore<EstateData>.StampProperty || name == JsonFileStore<EstateData>.SavedByProperty)
            {
                continue;
            }

            Assert.Equal(stable.ContainsKey(name), SavedModel.Release12.Knows(typeof(EstateData), name));
        }

        foreach (var (name, _) in testing["wishlist"]![0]!.AsObject())
        {
            Assert.Equal(stable["wishlist"]![0]!.AsObject().ContainsKey(name), SavedModel.Release12.Knows(typeof(Core.Money.WishlistItem), name));
        }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private static JsonNode Read(string path) => JsonNode.Parse(File.ReadAllText(path))!;

    // Every value in expected is in actual at the same place (actual may have more).
    private static void AssertContains(JsonNode? expected, JsonNode? actual, string path)
    {
        switch (expected)
        {
            case JsonObject o:
                var a = Assert.IsType<JsonObject>(actual);
                foreach (var (name, value) in o)
                {
                    Assert.True(a.ContainsKey(name), $"{path}.{name} was lost");
                    AssertContains(value, a[name], $"{path}.{name}");
                }

                break;
            case JsonArray list:
                var b = Assert.IsType<JsonArray>(actual);
                Assert.True(list.Count == b.Count, $"{path} has {b.Count} items, expected {list.Count}");
                for (var i = 0; i < list.Count; i++)
                {
                    AssertContains(list[i], b[i], $"{path}[{i}]");
                }

                break;
            default:
                Assert.True(JsonNode.DeepEquals(expected, actual), $"{path} changed from {expected?.ToJsonString()} to {actual?.ToJsonString()}");
                break;
        }
    }
}
