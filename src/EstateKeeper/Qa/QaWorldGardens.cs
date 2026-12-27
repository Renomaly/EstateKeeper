// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Storage;
using EstateKeeper.QA;

namespace EstateKeeper.Qa;

/// <summary>
/// Which of EstateKeeper's homes, patches and beds stand for which of the pretend world's. The world never reads
/// EstateKeeper's gardens, and EstateKeeper learns of the world's only what it's shown here.
/// </summary>
internal sealed class QaWorldGardens
{
    private readonly GardenWorld world;
    private readonly IReadOnlyList<Estate> homes;

    /// <summary>Initializes a new instance of the <see cref="QaWorldGardens"/> class: every home of the world becomes the garden of one of EstateKeeper's.</summary>
    /// <param name="world">The world.</param>
    /// <param name="homes">EstateKeeper's homes, at least as many as the world has. The others have no garden.</param>
    /// <param name="keep">Whether the homes have their gardens already, as after a restart.</param>
    public QaWorldGardens(GardenWorld world, IReadOnlyList<Estate> homes, bool keep = false)
    {
        (this.world, this.homes) = (world, homes);
        if (homes.Count < world.Homes.Count)
        {
            throw new ArgumentException($"the world has {world.Homes.Count} homes, and EstateKeeper knows {homes.Count}", nameof(homes));
        }

        for (var n = 0; n < homes.Count && !keep; n++)
        {
            homes[n].Garden = null;
            if (n < world.Homes.Count)
            {
                var garden = homes[n].Garden = new Garden();
                foreach (var patch in world.Homes[n].Patches)
                {
                    garden.Planter(KindOf(patch.Kind), patch.Number - (patch.Indoors ? InYard(world.Homes[n]) : 0));
                }

                // All that stands in the yard is known.
                garden.YardSeenAt = world.Now;
                Show(homes[n]);
            }
        }
    }

    /// <summary>Gets EstateKeeper's homes that the world has.</summary>
    public IReadOnlyList<Estate> Homes => [.. homes.Take(world.Homes.Count)];

    /// <summary>Gets the bed of the world that one of EstateKeeper's stands for, and the home it's at.</summary>
    /// <param name="planter">EstateKeeper's patch.</param>
    /// <param name="bed">Its bed.</param>
    public (Estate Home, WorldBed Bed) Of(Planter planter, Bed bed)
    {
        var home = homes.Select((h, n) => (Home: h, At: n)).First(h => h.Home.Garden is { } garden && (garden.Planters.Contains(planter) || garden.Stored.Contains(planter)));
        return (home.Home, PatchOf(world.Homes[home.At], planter).Beds[bed.Number - 1]);
    }

    /// <summary>EstateKeeper sees which patches of a home stand in the yard, and which are in the storeroom.</summary>
    /// <param name="home">The home.</param>
    /// <param name="plans">EstateKeeper's plans.</param>
    public void Count(Estate home, CrossPlans plans)
    {
        var there = world.Homes[homes.Select((h, n) => (Home: h, At: n)).First(h => h.Home == home).At];
        foreach (var planter in home.Garden!.Planters.Where(p => PatchOf(there, p).StoredAt is not null).ToList())
        {
            plans.Store(home, planter);
        }

        foreach (var planter in home.Garden.Stored.Where(p => PatchOf(there, p).StoredAt is null).ToList())
        {
            plans.PutBack(home, planter);
        }
    }

    /// <summary>Shows EstateKeeper every bed of a home as it is, as if the player had looked at each.</summary>
    /// <param name="home">The home.</param>
    public void Show(Estate home)
    {
        foreach (var planter in home.Garden?.Planters ?? [])
        {
            planter.Beds.ForEach(b => Show(b, Of(planter, b).Bed));
        }
    }

    /// <summary>Shows EstateKeeper one bed as it is.</summary>
    /// <param name="bed">EstateKeeper's bed.</param>
    /// <param name="at">The world's.</param>
    /// <returns>How it looks, and the crop in it.</returns>
    public (BedLook Look, Crop? Crop) Show(Bed bed, WorldBed at)
    {
        var look = world.LookAt(at) switch
        {
            WorldLook.Empty => BedLook.Empty,
            WorldLook.Well => BedLook.Well,
            WorldLook.Wilting => BedLook.Wilting,
            WorldLook.Ripe => BedLook.Ready,
            _ => BedLook.Dead,
        };
        var crop = Crops.OfSeed(at.Seed);
        bed.See(look, crop, world.Now);
        return (look, crop);
    }

    /// <summary>Writes down what was done to a bed, as whoever saw it does.</summary>
    /// <param name="step">What was done.</param>
    /// <param name="fruit">How many crops a harvest gave.</param>
    /// <param name="seed">The seed it gave, or 0.</param>
    /// <param name="data">EstateKeeper's saved data.</param>
    public void Note(TendStep step, int fruit, uint seed, EstateData data)
    {
        switch (step.Job)
        {
            case TendJob.Water:
                step.Bed.Water(world.Now);
                break;
            case TendJob.Harvest:
                (data.Harvests ??= new()).Add(Of(step.Planter, step.Bed).Home.Id, step.Planter, step.Bed, fruit, Crops.OfSeed(seed)?.Id ?? 0, world.Now);
                step.Bed.Clear(world.Now);
                break;
            case TendJob.Remove or TendJob.Clear:
                step.Bed.Clear(world.Now);
                break;
            case TendJob.Plant or TendJob.Lend:
                step.Planter.Plant(step.Bed.Number, step.Crop!, step.Soil, world.Now);
                break;
            default:
                step.Bed.Fertilize(world.Now);
                break;
        }
    }

    private static PlanterKind KindOf(WorldPatchKind kind) => kind switch
    {
        WorldPatchKind.Round => PlanterKind.Round,
        WorldPatchKind.Oblong => PlanterKind.Oblong,
        WorldPatchKind.Flowerpot => PlanterKind.Flowerpot,
        _ => PlanterKind.Deluxe,
    };

    // EstateKeeper counts the flowerpots by themselves, and the world counts them after the patches in the yard.
    private static WorldPatch PatchOf(WorldHome home, Planter planter) => home.Patches[planter.Number - 1 + (planter.Kind == PlanterKind.Flowerpot ? InYard(home) : 0)];

    private static int InYard(WorldHome home) => home.Patches.Count(p => !p.Indoors);
}
#endif
