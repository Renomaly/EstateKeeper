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
    public void FixesAreTheirOwnLinesWithoutAPrefix()
    {
        // The Fixed label says it already, and one run-on "Fixes:" line would be labelled New.
        Assert.All(Changelog.Entries.SelectMany(e => e.Changes), c => Assert.False(c.StartsWith("Fix", StringComparison.OrdinalIgnoreCase), c));
        Assert.NotEmpty(Changelog.Entries.First(e => e.Release == 15).Fixes);
    }

    [Fact]
    public void UnseenKeepsFeaturesAndFixesApart()
    {
        var latest = Changelog.Entries.First(e => e.Release == Changelog.Latest);
        var features = Changelog.Unseen(Changelog.Latest, latest.Fixes.Select(Changelog.Key).ToList()).SingleOrDefault();
        Assert.Equal(latest.Features, features?.Features ?? []);
        Assert.Empty(features?.Fixes ?? []);

        var fixes = Changelog.Unseen(Changelog.Latest, latest.Features.Select(Changelog.Key).ToList()).SingleOrDefault();
        Assert.Empty(fixes?.Features ?? []);
        Assert.Equal(latest.Fixes, fixes?.Fixes ?? []);
    }

    [Fact]
    public void SinceReturnsOnlyNewerUpdates()
    {
        Assert.Empty(Changelog.Since(Changelog.Latest));
        Assert.Equal([Changelog.Latest], Changelog.Since(Changelog.Latest - 1).Select(e => e.Release));
    }

    [Fact]
    public void UnseenShowsOnlyNewUpdatesAndNewLines()
    {
        var latest = Changelog.Entries.First(e => e.Release == Changelog.Latest);
        var allKeys = Changelog.LatestKeys();

        // Everything seen: nothing to show.
        Assert.Empty(Changelog.Unseen(Changelog.Latest, allKeys));

        // One line added to the latest update since it was shown: only that line.
        var seenAllButFirst = allKeys.Skip(1).ToList();
        var unseen = Assert.Single(Changelog.Unseen(Changelog.Latest, seenAllButFirst));
        Assert.Equal([latest.Changes.First()], unseen.Changes);

        // A whole new update: all of it, and nothing from older updates.
        var update = Assert.Single(Changelog.Unseen(Changelog.Latest - 1, []));
        Assert.Equal(latest.Changes, update.Changes);
        Assert.All(Changelog.Unseen(Changelog.Latest - 1, []), e => Assert.True(e.Release > Changelog.Latest - 1));
    }
}
