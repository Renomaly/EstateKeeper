using EstateKeeper.Core;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Saving while another program really has the file open. Only Windows refuses to replace an open file, so these do
/// nothing elsewhere; the Core tests run on Linux, and these run in the Windows jobs.
/// </summary>
public sealed class BusySaveFileTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("ek-busy-").FullName;

    private string FilePath => Path.Combine(directory, "estate-data.json");

    public void Dispose() => Directory.Delete(directory, recursive: true);

    [Fact]
    public void A_file_that_stays_open_fails_with_access_denied_and_saves_once_it_is_closed()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var store = new JsonFileStore<EstateData>(FilePath);
        store.Save(new EstateData());
        using (Hold())
        {
            // The kind of error the player's log had on 2026-12-26.
            var failure = Assert.Throws<UnauthorizedAccessException>(() => store.Save(Newer()));
            Assert.True(BusyFile.MayPass(failure));
            Assert.Equal("UnauthorizedAccessException (estate-data.json)", JsonFileStore<EstateData>.Describe(failure));
        }

        store.Save(Newer());
        Assert.Equal(DateTimeOffset.UnixEpoch, store.Load().Value.LotteryAnchor);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void A_file_closed_between_two_tries_is_replaced()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        File.WriteAllText(FilePath, "old");
        File.WriteAllText(FilePath + ".tmp", "new");
        var held = Hold();
        var waits = 0;
        BusyFile.Retry(
            () => File.Move(FilePath + ".tmp", FilePath, overwrite: true),
            _ =>
            {
                waits++;
                held.Dispose();
            });

        Assert.Equal(1, waits);
        Assert.Equal("new", File.ReadAllText(FilePath));
    }

    [Fact]
    public void Closing_while_the_file_is_held_loses_nothing_even_when_it_is_still_held_at_the_next_start()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        JsonFileStore<EstateData> Store() => new(FilePath, keepUnknown: true, safetyCopy: Path.Combine(directory, "copy.json"), savedBy: "0.1.0.1");
        Store().Save(new EstateData());
        using (Hold())
        {
            Assert.Throws<UnauthorizedAccessException>(() => Store().Save(Newer()));

            var held = Store();
            var result = held.Load();
            Assert.True(result.FinishedLastSave);
            Assert.True(result.StillHeld);
            Assert.Equal(DateTimeOffset.UnixEpoch, result.Value.LotteryAnchor);
            Assert.Throws<UnauthorizedAccessException>(() => held.Save(result.Value));
        }

        var freed = Store().Load();
        Assert.True(freed.FinishedLastSave);
        Assert.False(freed.StillHeld);
        Assert.Equal(DateTimeOffset.UnixEpoch, freed.Value.LotteryAnchor);
        Assert.NotEmpty(Directory.GetFiles(directory, "*.unfinished-save-*"));

        var normal = Store().Load();
        Assert.False(normal.FinishedLastSave);
        Assert.Equal(DateTimeOffset.UnixEpoch, normal.Value.LotteryAnchor);
    }

    private static EstateData Newer() => new() { LotteryAnchor = DateTimeOffset.UnixEpoch };

    // Open for reading as the other program had it: others may read and write, but not replace or delete the file.
    private FileStream Hold() => new(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
}
