using EstateKeeper.Core.Updates;
using Xunit;

namespace EstateKeeper.Core.Tests;

public class ChangelogTests
{
    [Fact]
    public void ReleasesAreUniqueAndNewestFirst()
    {
        var releases = Changelog.Entries.Select(e => e.Release).ToList();
        Assert.Equal(releases.Distinct().Count(), releases.Count);
        Assert.Equal(releases.OrderByDescending(r => r), releases);
        Assert.All(Changelog.Entries, e => Assert.NotEmpty(e.Changes));
    }

    [Fact]
    public void SinceReturnsOnlyNewerUpdates()
    {
        Assert.Empty(Changelog.Since(Changelog.Latest));
        Assert.Equal([Changelog.Latest], Changelog.Since(Changelog.Latest - 1).Select(e => e.Release));
    }
}
