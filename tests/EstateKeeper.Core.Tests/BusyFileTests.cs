using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Tests;

public class BusyFileTests
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int DiskFull = unchecked((int)0x80070070);

    [Fact]
    public void A_file_held_for_a_moment_is_tried_again()
    {
        var tries = 0;
        var waits = 0;
        BusyFile.Retry(
            () =>
            {
                tries++;
                if (tries == 1)
                {
                    throw new UnauthorizedAccessException();
                }

                if (tries == 2)
                {
                    throw new IOException("busy", SharingViolation);
                }
            },
            _ => waits++);

        Assert.Equal(3, tries);
        Assert.Equal(2, waits);
    }

    [Fact]
    public void A_file_that_stays_held_fails_after_the_last_try()
    {
        var tries = 0;
        Assert.Throws<UnauthorizedAccessException>(() => BusyFile.Retry(
            () =>
            {
                tries++;
                throw new UnauthorizedAccessException();
            },
            _ => { }));
        Assert.Equal(BusyFile.Attempts, tries);
    }

    [Fact]
    public void A_single_try_never_waits()
    {
        var waits = 0;
        Assert.Throws<UnauthorizedAccessException>(() => BusyFile.Retry(() => throw new UnauthorizedAccessException(), _ => waits++, attempts: 1));
        Assert.Equal(0, waits);
    }

    [Fact]
    public void A_full_disk_is_not_tried_again()
    {
        var tries = 0;
        Assert.Throws<IOException>(() => BusyFile.Retry(
            () =>
            {
                tries++;
                throw new IOException("full", DiskFull);
            },
            _ => { }));
        Assert.Equal(1, tries);
    }
}
