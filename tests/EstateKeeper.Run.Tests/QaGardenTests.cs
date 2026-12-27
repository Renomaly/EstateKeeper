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
    [InlineData("unclicked", 10, 10)]
    [InlineData("partly", 10, 6)]
    [InlineData("large", 26, 0)]
    public void The_first_home_can_be_new_or_large(string which, int beds, int unknown)
    {
        Assert.Null(garden.Put(which, Now));
        var made = garden.First!.Garden!;
        Assert.Equal((beds, unknown), (made.Planters.Sum(p => p.Beds.Count), GardenCounts.Of(made, Now).Unknown));
    }

    [Theory]
    [InlineData("fresh", "hasn't seen what grows", "Not seen yet", "8 not seen")]
    [InlineData("unclicked", "how your crops are doing", "Crops not looked at yet", "8 to click")]
    [InlineData("partly", "Nothing to suggest so far.", "Nothing due now, 4 crops growing", "4 growing")]
    public void Without_all_clicks_the_guide_says_what_it_waits_for(string which, string guide, string header, string middle)
    {
        homes[0].Kind = EstateKind.PersonalHouse;
        Assert.Null(garden.Put(which, Now));

        // No suggestion takes the place of those words.
        var facts = new AdviceFacts(homes, new CrossShares([], homes, _ => 0, Now, null), GardenSpace.Of(homes, null, Now), Now) { SizeOf = _ => PlotSize.Large, PatchGil = 48_000, MealGil = 21, RemindsOfHarvest = true };
        Assert.Empty(GardenAdvices.Weigh(GardenAdvices.Find(facts), (_, _) => null, facts.Space.Share));
        Assert.Contains(guide, GuidePage.Nothing(homes), StringComparison.Ordinal);

        var made = garden.First!.Garden!;
        GardenPage page = new(made, Now, TimeZoneInfo.Utc, c => $"Crop {c.Id}");
        Assert.Contains(header, GardenPage.Heading([page]).ToString(), StringComparison.Ordinal);
        Assert.Equal(middle, page.MiddleOf(made.Planters[0]).First.Words);
        Assert.Equal(which switch { "fresh" => "Not seen yet", "unclicked" => "Not looked at yet", _ => "Last updated yesterday" }, page.Updated.Words);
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
