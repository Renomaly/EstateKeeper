using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Tests.Compatibility;

public sealed class VersionBackupsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
    private readonly string directory = Directory.CreateTempSubdirectory("ek-backups-").FullName;

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private string Folder => Path.Combine(directory, VersionBackups.FolderName);

    [Fact]
    public void A_new_version_copies_each_file_first()
    {
        var data = Write("estate-data.json", "{\"a\":1}");
        var settings = Write("EstateKeeper.json", "{\"b\":2}");

        var made = VersionBackups.BeforeVersionChange(Folder, [data, settings, Path.Combine(directory, "missing.json")], null, "0.1.0.500", Now);

        Assert.Equal(2, made.Count);
        Assert.Equal(Path.Combine(Folder, "estate-data-older-20261215T100000Z.json"), made[0]);
        Assert.Equal("{\"a\":1}", File.ReadAllText(made[0]));
        Assert.Equal("{\"b\":2}", File.ReadAllText(made[1]));
    }

    [Fact]
    public void The_same_version_makes_no_backup()
    {
        var data = Write("estate-data.json", "{}");

        Assert.Empty(VersionBackups.BeforeVersionChange(Folder, [data], "0.1.0.500", "0.1.0.500", Now));
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public void Only_the_newest_backups_of_each_file_are_kept()
    {
        var data = Write("estate-data.json", "{}");
        var settings = Write("EstateKeeper.json", "{}");
        for (var i = 0; i < VersionBackups.Keep + 3; i++)
        {
            VersionBackups.BeforeVersionChange(Folder, [data, settings], $"0.1.0.{400 + i}", "0.1.0.500", Now.AddHours(i));
        }

        var kept = Directory.GetFiles(Folder, "estate-data-*").Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(VersionBackups.Keep, kept.Count);
        Assert.Equal("estate-data-0.1.0.403-20261215T130000Z.json", kept[0]);
        Assert.Equal(VersionBackups.Keep, Directory.GetFiles(Folder, "EstateKeeper-*").Length);
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, text);
        return path;
    }
}
