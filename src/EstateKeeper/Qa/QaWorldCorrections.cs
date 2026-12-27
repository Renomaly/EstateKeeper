// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Globalization;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Qa;

/// <summary>The player of a pretend world sets right what EstateKeeper missed, as they do on a bed's page, and takes it back.</summary>
/// <param name="work">EstateKeeper's gardens and plans.</param>
/// <param name="gardens">Which of EstateKeeper's beds stand for which of the world's.</param>
internal sealed class QaWorldCorrections(GardenWork work, QaWorldGardens gardens)
{
    /// <summary>What can be said.</summary>
    public const string How = "say correct 1.1.3 water, empty, soil 7767, crop 8182 2d (and its soil), harvest 7 7750 1d (and the seed that stands there now) or received 7 none";

    /// <summary>Sets a bed right.</summary>
    /// <param name="where">The home, the patch and the bed, as in "1.1.3".</param>
    /// <param name="parts">What the player says about it.</param>
    /// <returns>Why not, or null.</returns>
    public string? Correct(string where, string[] parts)
    {
        if (At(where) is not var (home, planter, bed))
        {
            return How;
        }

        var now = work.Host.Now;
        Func<GardenCorrections, OwnRecord?>? what = parts switch
        {
            ["water"] => c => c.Watered(home, [bed]),
            ["empty"] => c => c.Emptied(home, bed),
            ["soil", var soil] when Id(soil) is { } item && bed.Growing is { } crop => c => c.Changed(home, planter, bed, crop, item, null),
            ["crop", var seed, var ago, .. var soil] when Crop(seed) is { } crop && Ago(ago) is { } days => c => c.Changed(home, planter, bed, crop, soil is [var s] ? Id(s) ?? 0 : bed.Soil, now - days),
            ["harvest", var crops, var seed, var ago, .. var next] when Number(crops) is { } count && Seed(seed) is { } gave && Ago(ago) is { } days && Harvested(home, planter, bed) is { } crop =>
                c => c.Harvested(home, planter, bed, new(crop, now - days, count, gave, next is [var s] ? Crop(s) : null)),
            ["received", var crops, var seed] when Number(crops) is { } count && Seed(seed) is { } gave && work.Host.Data.Harvests?.LastOf(home.Id, planter, bed.Number) is { } each =>
                c => c.Received(home, planter, each, count, gave),
            _ => null,
        };
        return what is null ? How : work.Plans.Correct(what) is null ? "that was known already" : null;
    }

    /// <summary>Takes one of the player's records back.</summary>
    /// <param name="number">Which one, from 1 for the newest.</param>
    /// <returns>Why not, or null.</returns>
    public string? Undo(int number)
    {
        if (work.Plans.Records.ElementAtOrDefault(number - 1) is not { } record)
        {
            return $"there are {work.Plans.Records.Count} records";
        }

        work.Plans.Undo(record);
        return null;
    }

    /// <summary>Gets the player's records, newest first, as data.</summary>
    public IEnumerable<object> State() => work.Plans.Records.Select(r => new
    {
        at = r.At,
        kind = r.Kind.ToString(),
        beds = r.Beds.Where(b => !b.Follows).Select(b => $"{b.Patch}.{b.Bed}"),
        harvest = r.Harvest is { } h ? $"{h.Patch}.{h.Bed}: {h.Crops}, {(h.Seed == 0 ? "no seed" : work.Host.NameOf(Crops.Find(h.Seed)!))}" : null,
    });

    // What was harvested: what's thought to stand there, or what stood there before.
    private Crop? Harvested(Estate home, Planter planter, Bed bed) => Crops.Find(work.Host.Data.Harvests?.Missed(home.Id, planter, bed)?.Crop ?? 0) ?? bed.Growing ?? Crops.Find(bed.Had?.Crop ?? 0);

    private (Estate Home, Planter Planter, Bed Bed)? At(string word) =>
        word.Split('.') is [var home, var patch, var bed] && Number(home) is { } h && Number(patch) is { } p && Number(bed) is { } b
        && gardens.Homes.ElementAtOrDefault(h - 1) is { Garden: { } garden } at && garden.Planters.Find(x => x.Number == p) is { } planter && planter.Beds.Find(x => x.Number == b) is { } found
            ? (at, planter, found) : null;

    private static Crop? Crop(string seed) => Id(seed) is { } item ? Crops.OfSeed(item) : null;

    // The crop of a seed, or 0 for "none".
    private static int? Seed(string word) => word == "none" ? 0 : Crop(word)?.Id;

    private static TimeSpan? Ago(string word) => word switch
    {
        [.. var number, 'h'] when Number(number) is { } hours => TimeSpan.FromHours(hours),
        [.. var number, 'd'] when Number(number) is { } days => TimeSpan.FromDays(days),
        _ => null,
    };

    private static uint? Id(string word) => uint.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    private static int? Number(string word) => int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
}
#endif
