using System.Text;
using EstateKeeper.Core.Storage;
using Microsoft.Extensions.Time.Testing;

namespace EstateKeeper.Core.Tests;

/// <summary>What happens to the player's data when the saved file is damaged, missing or held by another program (audit F-01).</summary>
public sealed class StorageRecoveryTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 1, 2, 3, TimeSpan.Zero);
    private readonly string directory = Directory.CreateTempSubdirectory("ek-recovery-").FullName;

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private string MainPath => Path.Combine(directory, "estate-data.json");

    private string SafetyPath => Path.Combine(directory, "estate-data.safety-copy.json");

    private string BackupFolder => Path.Combine(directory, VersionBackups.FolderName);

    private JsonFileStore<EstateData> Store(string version = "0.1.0.700") => new(
        MainPath,
        new FakeTimeProvider(Now),
        keepUnknown: true,
        safetyCopy: SafetyPath,
        savedBy: version,
        olderCopies: () => VersionBackups.NewestFirst(BackupFolder, MainPath));

    private static EstateData WithCharacter(ulong id)
    {
        var data = new EstateData();
        data.Characters.Add(new() { ContentId = id, Name = "Test Name", HomeWorldName = "Adamantoise" });
        return data;
    }

    // The disk as it is when the game closes while another program holds the file: the safety copy and the temporary file
    // hold the last save, the file itself the one before.
    private void CloseWhileHeld(ulong before, ulong last)
    {
        var store = Store();
        store.Save(WithCharacter(before));
        var old = File.ReadAllBytes(MainPath);
        store.Save(WithCharacter(last));
        File.Move(MainPath, MainPath + ".tmp");
        File.WriteAllBytes(MainPath, old);
        File.SetLastWriteTimeUtc(MainPath, DateTime.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public void A_last_save_that_never_replaced_the_file_is_finished_at_the_next_load()
    {
        CloseWhileHeld(1, 2);

        var result = Store().Load();

        Assert.True(result.FinishedLastSave);
        Assert.False(result.StillHeld);
        Assert.Equal(LoadSource.File, result.Source);
        Assert.Equal(2UL, Assert.Single(result.Value.Characters).ContentId);
        Assert.False(File.Exists(MainPath + ".tmp"));
        Assert.Single(Directory.GetFiles(directory, "estate-data.json.unfinished-save-*"));

        var again = Store().Load();
        Assert.False(again.FinishedLastSave);
        Assert.Equal(2UL, Assert.Single(again.Value.Characters).ContentId);
    }

    [Theory]
    [InlineData("half written")]
    [InlineData("older than the file")]
    [InlineData("not the safety copy's save")]
    [InlineData("file saved by an older version")]
    public void Any_other_temporary_file_is_left_alone(string why)
    {
        CloseWhileHeld(1, 2);
        var temp = MainPath + ".tmp";
        switch (why)
        {
            case "half written":
                File.WriteAllBytes(temp, File.ReadAllBytes(temp)[..50]);
                break;
            case "older than the file":
                File.SetLastWriteTimeUtc(temp, DateTime.UtcNow.AddHours(-1));
                break;
            case "not the safety copy's save":
                File.Copy(MainPath, SafetyPath, overwrite: true);
                break;
            default:
                var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(MainPath))!.AsObject();
                root.Remove(JsonFileStore<EstateData>.StampProperty);
                File.WriteAllText(MainPath, root.ToJsonString());
                File.SetLastWriteTimeUtc(MainPath, DateTime.UtcNow.AddMinutes(-1));
                break;
        }

        var result = Store().Load();

        Assert.False(result.FinishedLastSave);
        Assert.Equal(1UL, Assert.Single(result.Value.Characters).ContentId);
    }

    private static void Damage(string path, string how)
    {
        var good = File.ReadAllBytes(path);
        File.WriteAllBytes(path, how switch
        {
            "zeros" => new byte[good.Length],
            "truncated" => good[..(good.Length / 2)],
            "empty" => [],
            "not json" => Encoding.UTF8.GetBytes("hello"),
            "an array" => Encoding.UTF8.GetBytes("[1]"),
            "wrong types" => Encoding.UTF8.GetBytes("{\"saveStamp\":\"x\",\"characters\":5}"),
            _ => throw new ArgumentOutOfRangeException(nameof(how)),
        });
    }

    [Theory]
    [InlineData("zeros")]
    [InlineData("truncated")]
    [InlineData("empty")]
    [InlineData("not json")]
    [InlineData("an array")]
    [InlineData("wrong types")]
    public void Damaged_file_loads_the_safety_copy_and_the_next_save_keeps_everything(string how)
    {
        Store().Save(WithCharacter(42));
        var safety = File.ReadAllBytes(SafetyPath);
        Damage(MainPath, how);
        var damaged = File.ReadAllBytes(MainPath);

        var store = Store("0.1.0.701");
        var result = store.Load();

        Assert.Equal(LoadSource.SafetyCopy, result.Source);
        Assert.Equal(42UL, Assert.Single(result.Value.Characters).ContentId);
        Assert.Equal("0.1.0.700", result.SavedBy);
        Assert.Equal(damaged, File.ReadAllBytes(result.RecoveredFrom!));

        // Before any save: the good data is back in place, and the safety copy is untouched and kept.
        Assert.Equal(safety, File.ReadAllBytes(MainPath));
        Assert.Equal(safety, File.ReadAllBytes(SafetyPath));
        Assert.Equal(safety, File.ReadAllBytes(result.KeptSafetyCopy!));

        store.Save(result.Value);
        Assert.Single(Store().Load().Value.Characters);
        File.Delete(MainPath);
        Assert.Single(Store().Load().Value.Characters);
    }

    [Fact]
    public void Missing_file_with_a_safety_copy_loads_the_safety_copy()
    {
        Store().Save(WithCharacter(42));
        File.Delete(MainPath);

        var result = Store().Load();

        Assert.Equal(LoadSource.SafetyCopy, result.Source);
        Assert.Null(result.RecoveredFrom);
        Assert.Single(result.Value.Characters);
        Assert.True(File.Exists(MainPath));
    }

    [Fact]
    public void Both_files_damaged_loads_the_newest_backup_that_can_be_read()
    {
        Store("0.1.0.600").Save(WithCharacter(1));
        VersionBackups.BeforeVersionChange(BackupFolder, [MainPath], "0.1.0.600", "0.1.0.650", Now.AddDays(-3));
        Store("0.1.0.650").Save(WithCharacter(2));
        VersionBackups.BeforeVersionChange(BackupFolder, [MainPath], "0.1.0.650", "0.1.0.700", Now.AddDays(-2));
        Store().Save(WithCharacter(3));
        var unreadable = VersionBackups.BeforeVersionChange(BackupFolder, [MainPath], "0.1.0.690", "0.1.0.700", Now.AddDays(-1));
        Damage(unreadable[0], "zeros");
        Damage(MainPath, "zeros");
        Damage(SafetyPath, "truncated");

        var result = Store().Load();

        Assert.Equal(LoadSource.OlderCopy, result.Source);
        Assert.Equal(2UL, Assert.Single(result.Value.Characters).ContentId);
        Assert.NotNull(result.RecoveredFrom);
        Assert.True(File.Exists(result.KeptSafetyCopy));
    }

    [Fact]
    public void Nothing_readable_starts_empty_and_keeps_every_damaged_file()
    {
        Store().Save(WithCharacter(42));
        Damage(MainPath, "zeros");
        Damage(SafetyPath, "truncated");
        var safety = File.ReadAllBytes(SafetyPath);

        var store = Store();
        var result = store.Load();
        store.Save(result.Value);

        Assert.Equal(LoadSource.New, result.Source);
        Assert.Empty(result.Value.Characters);
        Assert.True(File.Exists(result.RecoveredFrom));
        Assert.Equal(safety, File.ReadAllBytes(result.KeptSafetyCopy!));
    }

    [Fact]
    public void First_start_and_a_normal_load_are_not_recoveries()
    {
        var first = Store().Load();
        Assert.Equal(LoadSource.File, first.Source);
        Assert.Null(RecoveryNotice.For(first, Now));
        Assert.Empty(Directory.GetFiles(directory));

        Store().Save(WithCharacter(42));
        var second = Store().Load();
        Assert.Equal(LoadSource.File, second.Source);
        Assert.Null(RecoveryNotice.For(second, Now));
        Assert.Equal(2, Directory.GetFiles(directory).Length);
    }

    [Fact]
    public void Version_backup_after_a_recovery_holds_the_recovered_data()
    {
        Store().Save(WithCharacter(42));
        Damage(MainPath, "zeros");
        var result = Store("0.1.0.701").Load();

        var made = VersionBackups.BeforeVersionChange(BackupFolder, [MainPath], result.SavedBy, "0.1.0.701", Now);

        Assert.Contains("0.1.0.700", Path.GetFileName(Assert.Single(made)), StringComparison.Ordinal);
        Assert.Equal(File.ReadAllBytes(SafetyPath), File.ReadAllBytes(made[0]));
    }

    [Fact]
    public void File_held_by_another_program_loads_the_safety_copy_and_is_never_replaced_unseen()
    {
        Store().Save(WithCharacter(42));
        var original = File.ReadAllBytes(MainPath);
        var store = Store();
        JsonFileStore<EstateData>.LoadResult result;
        using (new FileStream(MainPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = store.Load();
            Assert.True(result.CouldNotOpen);
            Assert.Equal(LoadSource.SafetyCopy, result.Source);
            Assert.Single(result.Value.Characters);

            // Saving fails (the player is warned and it is retried) instead of replacing the file.
            Assert.Throws<IOException>(() => store.Save(result.Value));
        }

        Assert.Equal(original, File.ReadAllBytes(MainPath));
        store.Save(result.Value);
        var kept = Assert.Single(Directory.GetFiles(directory, "*.unopened-*"));
        Assert.Equal(original, File.ReadAllBytes(kept));
        Assert.Single(Store().Load().Value.Characters);
    }

    [Fact]
    public void File_held_by_another_program_without_a_safety_copy_does_not_load_or_change_anything()
    {
        Store().Save(WithCharacter(42));
        File.Delete(SafetyPath);
        var original = File.ReadAllBytes(MainPath);
        using (new FileStream(MainPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<IOException>(() => Store().Load());
        }

        Assert.Equal(original, File.ReadAllBytes(MainPath));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public void Damaged_file_with_a_held_safety_copy_does_not_load_or_change_anything()
    {
        Store().Save(WithCharacter(42));
        Damage(MainPath, "zeros");
        using (new FileStream(SafetyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Throws<IOException>(() => Store().Load());
        }

        Assert.Equal(2, Directory.GetFiles(directory).Length);
        Assert.Single(Store().Load().Value.Characters);
    }

    [Fact]
    public void Damaged_safety_copy_is_not_kept_under_a_good_copys_name()
    {
        Store().Save(WithCharacter(42));
        VersionBackups.BeforeVersionChange(BackupFolder, [MainPath], "0.1.0.650", "0.1.0.700", Now);
        Damage(MainPath, "zeros");
        Damage(SafetyPath, "truncated");

        var result = Store().Load();

        Assert.Equal(LoadSource.OlderCopy, result.Source);
        Assert.Contains(".damaged-safety-copy-", result.KeptSafetyCopy, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(directory, "estate-data.json.safety-copy-*"));
    }

    [Fact]
    public void Only_the_newest_files_kept_aside_stay()
    {
        const int keep = JsonFileStore<EstateData>.KeepAside;
        Store().Save(WithCharacter(42));
        for (var day = 1; day <= keep + 2; day++)
        {
            File.WriteAllText($"{MainPath}.unreadable-202611{day:00}T000000Z", "old");
            File.WriteAllText($"{MainPath}.safety-copy-202611{day:00}T000000Z", "old");
        }

        var other = Path.Combine(directory, "settings.unreadable-20261101T000000Z.json");
        File.WriteAllText(other, "not ours to remove");
        Damage(MainPath, "zeros");
        var result = Store().Load();

        var damaged = Directory.GetFiles(directory, "estate-data.json.unreadable-*");
        var copies = Directory.GetFiles(directory, "estate-data.json.safety-copy-*");
        Assert.Equal(keep, damaged.Length);
        Assert.Equal(keep, copies.Length);
        Assert.Contains(result.RecoveredFrom, damaged);
        Assert.Contains(result.KeptSafetyCopy, copies);
        Assert.DoesNotContain(damaged, f => f.EndsWith("20261103T000000Z", StringComparison.Ordinal));
        Assert.True(File.Exists(other));
        Assert.True(File.Exists(SafetyPath));
    }

    [Fact]
    public void Notices_name_the_copy_used_and_the_damaged_file_without_full_paths()
    {
        Store().Save(WithCharacter(42));
        VersionBackups.BeforeVersionChange(BackupFolder, [MainPath], "0.1.0.650", "0.1.0.700", Now.AddHours(-3));
        Damage(MainPath, "zeros");
        var fromSafety = RecoveryNotice.For(Store().Load(), Now)!;
        Assert.Contains("safety copy", fromSafety.Body, StringComparison.Ordinal);
        Assert.Contains("estate-data.json.unreadable-20261222T010203Z", fromSafety.Body, StringComparison.Ordinal);

        Damage(MainPath, "zeros");
        Damage(SafetyPath, "zeros");
        var fromBackup = RecoveryNotice.For(Store().Load(), Now)!;
        Assert.Contains("estate-data-0.1.0.650-20261221T220203Z.json, made 3h ago.", fromBackup.Body, StringComparison.Ordinal);

        Directory.Delete(BackupFolder, recursive: true);
        Damage(MainPath, "zeros");
        Damage(SafetyPath, "zeros");
        var empty = RecoveryNotice.For(Store().Load(), Now)!;
        Assert.Contains("started fresh", empty.Body, StringComparison.Ordinal);

        Assert.All([fromSafety, fromBackup, empty], n => Assert.DoesNotContain(directory, n.Body, StringComparison.Ordinal));
    }
}
