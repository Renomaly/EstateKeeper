#if QA_BUILD
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Storage;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>The test gardens: every state a bed can be in, and nothing left behind.</summary>
public sealed class QaGardenTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 8, 20, 0, TimeSpan.Zero);

    private readonly List<Estate> homes = [.. Enumerable.Range(1, 4).Select(plot => new Estate { World = "Gilgamesh", District = ResidentialDistrict.Mist, Ward = 3, Plot = plot })];
    private readonly EstateData data = new() { Crossbreeding = [new CrossUse { Target = 50 }], Harvests = new HarvestLog() };
    private readonly QaGarden garden;

    public QaGardenTests()
    {
        homes[1].Garden = new Garden();
        homes[1].Garden!.Planter(PlanterKind.Round, 1).Beds[0].Plant(Crops.Find(49)!, 0, Now.AddHours(-1));
        garden = new QaGarden(data, new EstateBook(homes), () => Now);
    }

    [Fact]
    public void Mixed_gardens_have_beds_in_every_state_and_go_away_again()
    {
        Assert.Null(garden.Put("mixed", Now));
        Assert.True(garden.Pretends);
        var counts = homes.Select(h => GardenCounts.Of(h.Garden!, Now)).ToList();
        Assert.Contains(counts, c => c is { ToWater: 4, Wilting: 1, Ready: 1, Empty: 1, Growing: 4 });
        Assert.Equal(1 + 4 + 2, counts.Sum(c => c.Ready));

        Assert.True(garden.PutBack());
        Assert.Equal([null, "Round", null, null], homes.Select(h => h.Garden?.Planters.Single().Kind.ToString()));
        Assert.Equal(Now.AddHours(-1), homes[1].Garden!.Planters[0].Beds[0].PlantedAt);
        Assert.False(garden.PutBack());
    }

    [Fact]
    public void The_players_plans_and_harvests_are_set_aside_with_their_gardens()
    {
        var (plans, harvests) = (data.Crossbreeding, data.Harvests);
        Assert.Null(garden.Put("mixed", Now));
        Assert.Equal((null, null), (data.Crossbreeding, data.Harvests));

        // What a test starts goes away with the next gardens, and never takes the place of the player's own.
        data.Crossbreeding = [new CrossUse { Target = 42 }];
        Assert.Null(garden.Put("large", Now));
        Assert.Null(data.Crossbreeding);
        data.Rounds = [new Round()];
        Assert.True(garden.PutBack());
        Assert.Same(plans, data.Crossbreeding);
        Assert.Same(harvests, data.Harvests);
        Assert.Null(data.Rounds);
    }

    [Theory]
    [InlineData("fresh", 10, 10)]
    [InlineData("large", 26, 0)]
    public void The_first_home_can_be_new_or_large(string which, int beds, int unknown)
    {
        Assert.Null(garden.Put(which, Now));
        var made = garden.First!.Garden!;
        Assert.Equal((beds, unknown), (made.Planters.Sum(p => p.Beds.Count), GardenCounts.Of(made, Now).Unknown));
    }

    [Fact]
    public void Standing_somewhere_ends_with_the_test()
    {
        Assert.Null(garden.Stand("yard"));
        Assert.Equal("yard", garden.Standing);
        Assert.NotNull(garden.Stand("roof"));
        Assert.Equal("yard", garden.Standing);
        garden.PutBack();
        Assert.Null(garden.Standing);
        Assert.NotNull(garden.Put("roses", Now));
        Assert.NotNull(new QaGarden(data, new EstateBook([]), () => Now).Put("mixed", Now));
    }
}
#endif
