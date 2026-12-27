using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Core.Tests;

/// <summary>What plans are played with: two gardens, a few crosses, and what everything costs.</summary>
public abstract class PlayedPlans
{
    protected const int Krakka = 49, Cabbage = 9, Mimett = 46, Apple = 17, Tomato = 10, Fig = 65, Kukuru = 36, Apricot = 37, Onion = 50, Dragon = 31, Curiel = 44, Glazenut = 42;

    protected static readonly CrossTable Table = new(
    [
        (Mimett, Krakka, Cabbage), (Cabbage, Krakka, Cabbage), (Kukuru, Apple, Fig), (Kukuru, Tomato, Fig), (Onion, Mimett, Kukuru), (Apricot, Mimett, Kukuru), (Onion, Dragon, Curiel), (Glazenut, Glazenut, Apricot),
    ]);

    protected static readonly CropNames Names = new(Name, c => $"{Name(c)}s", c => $"{Name(c)} Seeds");
    protected static readonly CrossAim TenOnions = new(Onion, 10, Crops: true);

    protected readonly Dictionary<uint, SeedOffer> prices = new()
    {
        [Seed(Krakka)] = new(0, 900, true),
        [Seed(Cabbage)] = new(0, 50, true),
        [Seed(Apple)] = new(0, 60, true),
        [Seed(Fig)] = new(0, 700, true),
        [Seed(Tomato)] = new(0, 400, true),
        [Seed(Apricot)] = new(0, 300, true),
        [Seed(Glazenut)] = new(0, 20_000),
        [Soils.Best.Item] = new(0, 1_200),
        [Soils.ForCrossing[1].Item] = new(0, 400, true),
        [Soils.ForCrossing[2].Item] = new(0, 200, true),
        [Soils.Potting] = new(0, 20, true),
        [7763] = new(0, 900),
        [Crops.Find(Onion)!.Item] = new(0, 127_000),
    };

    protected static uint Seed(int crop) => Crops.Find(crop)!.Seed;

    protected static string Name(Crop crop) => crop.Id switch { Krakka => "Krakka Root", Cabbage => "Midland Cabbage", Mimett => "Mimett Gourd", Kukuru => "Royal Kukuru", Onion => "Thavnairian Onion", Tomato => "Dzemael Tomato", Apple => "Mirror Apple", Fig => "Old World Fig", _ => $"Crop {crop.Id}" };

    protected static CrossStrategy Route() => CrossStrategy.Of(new Dictionary<int, CrossPair> { [Mimett] = Table.For(Mimett)[0], [Kukuru] = Table.For(Kukuru)[1], [Onion] = Table.For(Onion).Single(p => p.One == Kukuru) });

    private protected PlayedGarden Garden(int luck, CrossOdds? really = null, Action<CrossUse>? answers = null) =>
        new([PlayedGarden.Home("Amberdome", PlanterKind.Deluxe), PlayedGarden.Home("Frostlantern", PlanterKind.Oblong)], Table, prices, luck) { Really = really, Answers = answers };
}
