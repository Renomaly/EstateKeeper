// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Globalization;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Qa;

/// <summary>
/// The player of a pretend world chooses crosses for beds outside the plans, as they do on a garden's page: a seed for the empty
/// beds beside a crop, or what happens to a crop that's ready before its partner.
/// </summary>
/// <param name="work">EstateKeeper's gardens and plans.</param>
/// <param name="gardens">Which of EstateKeeper's beds stand for which of the world's.</param>
internal sealed class QaWorldCrosses(GardenWork work, QaWorldGardens gardens)
{
    /// <summary>What can be said.</summary>
    public const string How = "say cross 1.1 7728 7750 7766 (plant this seed in the empty beds, for that seed, in this soil, and \"once\" to stop after it), or early 1.1 replant, keep or harvest";

    /// <summary>Gets what the empty beds of a patch can give, the most useful first.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch.</param>
    public IReadOnlyList<CrossResult> Ideas(Core.Estates.Estate home, Planter planter)
    {
        var offers = work.Plans.Offers(work.Host.Now);
        return CrossIdeas.Of([.. planter.Beds.Where(b => Free(home, planter, b)).Select(b => (planter, b))], work.Host.Crosses, CrossOutlook.Even, i => offers.GetValueOrDefault(i) ?? new(), work.Gardener.Plans(work.Host.Now).Needs);
    }

    /// <summary>Chooses a cross for the empty beds of a patch.</summary>
    /// <param name="where">The home and the patch, as in "1.1".</param>
    /// <param name="parts">The seed to plant, the seed it's for, the soil, and "once".</param>
    /// <returns>Why not, or null.</returns>
    public string? Cross(string where, string[] parts)
    {
        if (At(where) is not var (home, planter) || parts is not [var seed, var wanted, var soil, .. var rest] || Crop(seed) is not { } crop || Crop(wanted) is not { } gives || Id(soil) is not { } earth || rest is not ([] or ["once"]))
        {
            return How;
        }

        if (Ideas(home, planter).FirstOrDefault(r => r.Gives == gives)?.Seeds.FirstOrDefault(s => s.Crop == crop) is not { } found)
        {
            return $"{work.Host.NameOf(crop)} gives no {work.Host.NameOf(gives)} in an empty bed there";
        }

        new CrossChosen(found, gives, earth, Again: rest.Length == 0).Choose();
        return null;
    }

    /// <summary>Chooses what happens to the crops of a patch that are ready before their partners.</summary>
    /// <param name="where">The home and the patch, as in "1.1".</param>
    /// <param name="way">What.</param>
    /// <returns>Why not, or null.</returns>
    public string? Early(string where, string way)
    {
        if (At(where) is not var (home, planter) || !Enum.TryParse<EarlyWay>(way, ignoreCase: true, out var chosen) || chosen == EarlyWay.Other)
        {
            return How;
        }

        GardenPage page = new(home.Garden!, work.Host.Now, TimeZoneInfo.Utc, work.Host.NameOf);
        var crops = EarlyCrop.Of(page, work.Host.Crosses, p => p == planter && Own(home, p));
        foreach (var early in crops)
        {
            early.Choose(chosen);
        }

        return crops.Count == 0 ? "nothing is ready before its partner there" : null;
    }

    private bool Own(Core.Estates.Estate home, Planter planter) => work.Gardener.Plans(work.Host.Now).Keeps(home.Id, planter) is null;

    private bool Free(Core.Estates.Estate home, Planter planter, Bed bed) => bed.Look == BedLook.Empty && Own(home, planter);

    private (Core.Estates.Estate Home, Planter Planter)? At(string word) =>
        word.Split('.') is [var home, var patch] && Number(home) is { } h && Number(patch) is { } p
        && gardens.Homes.ElementAtOrDefault(h - 1) is { Garden: { } garden } at && garden.Planters.Find(x => x.Number == p) is { } planter ? (at, planter) : null;

    private static Crop? Crop(string seed) => Id(seed) is { } item ? Crops.OfSeed(item) : null;

    private static uint? Id(string word) => uint.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    private static int? Number(string word) => int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
}
#endif
