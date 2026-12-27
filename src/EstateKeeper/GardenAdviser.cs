using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper;

/// <summary>What the Guide shows about the player's own gardens.</summary>
/// <param name="Facts">What it follows from, with how well their beds were used of late.</param>
/// <param name="Advice">What they could do better, the most helpful first, or null while that's worked out for the first time.</param>
/// <param name="Hidden">How many suggestions the player didn't want.</param>
internal sealed record GuideNow(AdviceFacts Facts, IReadOnlyList<GardenAdvice>? Advice, int Hidden);

/// <summary>
/// Works out what the player could do better in their gardens. What a change is worth to a growing plan takes a while, so that's
/// done beside the game, and only again when something about the gardens has changed.
/// </summary>
/// <param name="work">Everything that works in the gardens.</param>
internal sealed class GardenAdviser(GardenWork work)
{
    // How often it looks whether something has changed, in milliseconds.
    private const long LooksEach = 2_000;

    private (string For, Task<IReadOnlyList<GardenAdvice>> Work)? weighing;
    private (string For, IReadOnlyList<GardenAdvice> Advice)? weighed;
    private (AdviceFacts Facts, long At)? looked;

    private Configuration Choices => work.Host.Configuration;

    /// <summary>Gets what the Guide shows now.</summary>
    /// <param name="now">The time now.</param>
    public GuideNow Now(DateTimeOffset now)
    {
        Finish();
        var ticks = Environment.TickCount64;
        if (looked is not { } last || ticks - last.At > LooksEach || work.Host.Waits)
        {
            var course = work.Plans.Course(now);
            looked = (Facts(course, now), ticks);
            Look(looked.Value.Facts, course, now);
            Finish();
        }

        // One that the player has just turned away is gone at once.
        return new(looked.Value.Facts, weighed?.Advice.Where(a => !Hides(a)).ToList(), Hides().Count);
    }

    /// <summary>Gets what the suggestions follow from.</summary>
    /// <param name="course">How the player's plans go on.</param>
    /// <param name="now">The time now.</param>
    private AdviceFacts Facts(CrossCourse course, DateTimeOffset now)
    {
        var homes = work.Host.Homes;
        return new(homes, work.Plans.Shares(now), GardenSpace.Of(homes, work.Host.Data.Harvests, now), now)
        {
            Plants = work.Plans.Plants,
            PatchesAt = course.PatchesAt,
            SizeOf = work.Host.SizeOf,
            PatchGil = work.Host.MerchantPrice(GrowPage.DeluxePatch) ?? work.Plans.CropPrices.Of(GrowPage.DeluxePatch).ToBuy,
            PatchComes = work.Plans.Owned(GrowPage.DeluxePatch) > 0 || work.Host.Data.Wishlist.Exists(w => w.ItemId == GrowPage.DeluxePatch && w.Acquired < w.Quantity),
            PatchFor = home => (home.OwnerCharacterId == 0 || home.OwnerCharacterId == work.Host.Character) && work.Gardener.Held(GrowPage.DeluxePatch) > 0,
            MealGil = work.Host.MerchantPrice(TendPlan.Fertilizer),
            SkipsFertiliser = work.Gardener.On && !Choices.GardeningFertilizes,
            RemindsOfHarvest = Choices.GardenHarvest != HarvestReminder.Off,
        };
    }

    /// <summary>Gets the patch of a garden that the larger one in the player's bags could take the place of, or null when there's none or they keep it.</summary>
    /// <param name="home">The home.</param>
    /// <param name="now">The time now.</param>
    public GardenAdvice? Swap(Estate home, DateTimeOffset now) => GardenAdvices.LargerFor(Now(now).Facts, home) is { Here: true } advice && !Hides(advice) ? advice : null;

    /// <summary>The player doesn't want a suggestion.</summary>
    /// <param name="advice">The suggestion.</param>
    public void Hide(GardenAdvice advice) => Choices.GuideHidden = [.. Choices.GuideHidden, advice.Key];

    /// <summary>They want to see those again.</summary>
    public void ShowAll()
    {
        Choices.GuideHidden = [];
        looked = null;
    }

    /// <summary>Something has changed that matters here, so it looks again at once.</summary>
    public void Changed() => looked = null;

    private bool Hides(GardenAdvice advice) => Choices.GuideHidden.Contains(advice.Key);

    // Those about homes that are gone don't count.
    private List<string> Hides()
    {
        var homes = work.Host.Homes.Select(h => $"-{h.Id:N}").ToList();
        return [.. Choices.GuideHidden.Where(k => homes.Exists(h => k.EndsWith(h, StringComparison.Ordinal)))];
    }

    private void Look(AdviceFacts facts, CrossCourse course, DateTimeOffset now)
    {
        var found = GardenAdvices.Find(facts).Where(a => !Hides(a)).ToList();

        // Dates move with every hour that passes.
        var from = string.Join(";", found.Select(a => $"{a.Key}:{a.Count}:{a.Days}:{a.Use?.Id:N}:{a.Patches.Count}:{a.Waited.TotalHours:0}:{a.Gil}")) + $"#{course.Basis}#{now.ToUnixTimeSeconds() / 3600}#{facts.Space.Share:0.00}";
        if (weighed?.For == from || weighing?.For == from)
        {
            return;
        }

        var share = facts.Space.Share;
        if (work.Host.Waits || !found.Exists(a => a.Use is not null))
        {
            weighing = null;
            weighed = (from, GardenAdvices.Weigh(found, course.GainOf, share));
            return;
        }

        if (weighing is null)
        {
            weighing = (from, Task.Run(() => GardenAdvices.Weigh(found, course.GainOf, share)));
        }
    }

    private void Finish()
    {
        if (weighing is not { Work.IsCompleted: true } ready)
        {
            return;
        }

        weighing = null;
        if (ready.Work.IsCompletedSuccessfully)
        {
            weighed = (ready.For, ready.Work.Result);
        }
        else
        {
            // It isn't tried again until something has changed.
            weighed = (ready.For, weighed?.Advice ?? []);
            Plugin.Log.Warning(ready.Work.Exception!, "Couldn't work out the Guide's suggestions");
        }
    }
}
