using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>What can happen to a crop while nobody is there.</summary>
public enum CropNews
{
    /// <summary>It died.</summary>
    Died,

    /// <summary>It began to wilt.</summary>
    Wilted,

    /// <summary>It got ready to harvest.</summary>
    Ripened,
}

/// <summary>What happened to some of the crops of one home, and is still so.</summary>
/// <param name="News">What happened.</param>
/// <param name="Home">The home.</param>
/// <param name="Page">Its garden, as it is now.</param>
/// <param name="Beds">The beds it happened in.</param>
public sealed record GardenNews(CropNews News, Estate Home, GardenPage Page, IReadOnlyList<BedSpot> Beds)
{
    /// <summary>Compares gardens at two times, with the worst first. A crop that was seen since then is as it was seen, so it's no news.</summary>
    /// <param name="before">The gardens as they were at the earlier time.</param>
    /// <param name="now">The same gardens as they are now.</param>
    /// <returns>What happened, for each home by itself.</returns>
    public static IReadOnlyList<GardenNews> Between(IEnumerable<HomeGarden> before, IEnumerable<HomeGarden> now)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(now);
        var was = before.SelectMany(g => g.Page.Spots).ToDictionary(s => s.Bed, s => s.Reading.State);
        return [.. now
            .SelectMany(g => g.Page.Spots
                .Where(s => was.TryGetValue(s.Bed, out var state) && state != s.Reading.State)
                .GroupBy(s => NewsOf(s.Reading.State))
                .Where(s => s.Key is not null)
                .Select(s => new GardenNews(s.Key!.Value, g.Home, g.Page, [.. s])))
            .OrderBy(n => n.News)];
    }

    private static CropNews? NewsOf(BedState state) => state switch
    {
        BedState.Dead => CropNews.Died,
        BedState.Wilting => CropNews.Wilted,
        BedState.Ready => CropNews.Ripened,
        _ => null,
    };
}
