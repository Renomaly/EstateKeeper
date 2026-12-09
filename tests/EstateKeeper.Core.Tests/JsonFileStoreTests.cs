using EstateKeeper.Core.Storage;
using Microsoft.Extensions.Time.Testing;

namespace EstateKeeper.Core.Tests;

public sealed class JsonFileStoreTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("ek-tests-").FullName;

    public void Dispose() => Directory.Delete(directory, recursive: true);

    [Fact]
    public void Missing_file_loads_a_new_document()
    {
        var store = new JsonFileStore<EstateData>(Path.Combine(directory, "data.json"));

        var result = store.Load();

        Assert.Null(result.RecoveredFrom);
        Assert.Empty(result.Value.Characters);
        Assert.Equal(EstateData.CurrentSchemaVersion, result.Value.SchemaVersion);
    }

    [Fact]
    public void Save_then_load_round_trips()
    {
        var path = Path.Combine(directory, "nested", "data.json");
        var store = new JsonFileStore<EstateData>(path);
        var data = new EstateData { LotteryAnchor = new DateTimeOffset(2026, 8, 21, 14, 59, 0, TimeSpan.Zero) };
        data.Characters.Add(new() { ContentId = 42, Name = "Test Name", HomeWorldId = 73, HomeWorldName = "Adamantoise", AccountTag = "Main" });

        store.Save(data);
        var loaded = store.Load().Value;

        Assert.False(File.Exists(path + ".tmp"));
        Assert.Equal(data.LotteryAnchor, loaded.LotteryAnchor);
        var character = Assert.Single(loaded.Characters);
        Assert.Equal(42UL, character.ContentId);
        Assert.Equal("Main", character.AccountTag);
    }

    [Fact]
    public void Unreadable_file_is_moved_aside_not_lost()
    {
        var path = Path.Combine(directory, "data.json");
        File.WriteAllText(path, "{ not json");
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 9, 1, 2, 3, TimeSpan.Zero));
        var store = new JsonFileStore<EstateData>(path, time);

        var result = store.Load();

        Assert.Equal(path + ".unreadable-20261209T010203Z", result.RecoveredFrom);
        Assert.Equal("{ not json", File.ReadAllText(result.RecoveredFrom!));
        Assert.False(File.Exists(path));
        Assert.Empty(result.Value.Characters);
    }
}
