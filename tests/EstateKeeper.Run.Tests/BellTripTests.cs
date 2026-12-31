#if !QA_BUILD
using System.Numerics;
using System.Reflection;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using EstateKeeper.Shopping;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// To retrieve's "Travel to a bell" (approved with the Homes mock-ups, 2026-12-23): to a bell in sight, or home and to Limsa
/// Lominsa's when there's none.
/// </summary>
public sealed class BellTripTests
{
    private const uint Limsa = 129;
    private const uint Goblet = 341;

    static BellTripTests()
    {
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());
    }

    private readonly FakeGame game = new() { Territory = Goblet, CanWalk = true, NavReady = true, SetsOff = true, CanChangeWorld = true };
    private readonly BellTrip trip;

    public BellTripTests() => trip = new BellTrip(game);

    [Fact]
    public void A_bell_in_sight_is_walked_to()
    {
        AddBell(20);

        trip.Start();
        Run(500);

        Assert.True(trip.Active);
        Assert.Equal(["walk"], game.Actions);
        Assert.Equal(["Walking to the summoning bell."], game.Chat);

        // The walk goes on without another word until the character stands there.
        game.Position = new Vector3(10, 0, 0);
        Run(1_000);
        game.Position = new Vector3(17.5f, 0, 0);
        Run(500);

        Assert.False(trip.Active);
        Assert.False(game.NavMoving);
        Assert.Equal(["walk"], game.Actions);
        Assert.Single(game.Chat);
    }

    [Fact]
    public void A_bell_beside_the_character_ends_the_trip_at_once()
    {
        AddBell(3);

        trip.Start();
        Run(100);

        Assert.False(trip.Active);
        Assert.Empty(game.Actions);
        Assert.Empty(game.Chat);
    }

    [Fact]
    public void Without_a_bell_it_teleports_to_Limsa_and_walks_to_the_one_there()
    {
        trip.Start();
        Run(500);

        Assert.Equal(["teleport 8"], game.Actions);
        Assert.Equal(["Travelling to a summoning bell in Limsa Lominsa."], game.Chat);

        Arrive(Limsa);
        AddBell(40);
        Run(5_000);

        Assert.Equal(["teleport 8", "walk"], game.Actions);
        Assert.Single(game.Chat);
        Assert.True(trip.Active);
    }

    [Fact]
    public void A_bell_with_no_way_to_it_is_left_out()
    {
        // A floor below: the path stops above it.
        AddBell(30);
        game.PathEnds = goal => goal + new Vector3(0, 20, 0);

        trip.Start();
        Run(500);

        Assert.Equal(["teleport 8"], game.Actions);
    }

    [Fact]
    public void The_next_bell_is_tried_when_the_nearest_cannot_be_reached()
    {
        AddBell(30);
        AddBell(45);
        game.PathEnds = goal => goal.X < 40 ? goal + new Vector3(0, 20, 0) : goal;

        trip.Start();
        Run(500);

        Assert.Equal(["walk"], game.Actions);
    }

    [Fact]
    public void A_visitor_goes_home_first()
    {
        game.CurrentWorld = "Siren";

        // The bells of another world don't call retainers.
        AddBell(5);

        trip.Start();
        Run(500);

        Assert.Equal(["world Adamantoise"], game.Actions);
        Assert.Equal(["Your retainers are on your home world. Travelling to a summoning bell on Adamantoise."], game.Chat);

        // A trip to another data centre logs out and in, and takes its time.
        game.IsLoggedIn = false;
        game.Position = null;
        Run(90_000);
        Assert.True(trip.Active);
        game.IsLoggedIn = true;
        game.CurrentWorld = "Adamantoise";
        game.MoreObjects.Clear();
        AddBell(30);
        Arrive(Limsa);
        Run(5_000);

        Assert.Equal(["world Adamantoise", "walk"], game.Actions);
        Assert.Single(game.Chat);
    }

    [Fact]
    public void A_trip_home_that_cannot_start_says_so()
    {
        game.CurrentWorld = "Siren";
        game.TripsStart = false;

        trip.Start();
        Run(500);

        Assert.False(trip.Active);
        Assert.Equal(["Lifestream couldn't start the trip home to Adamantoise. Check that it's up to date."], game.Chat);
    }

    [Fact]
    public void An_interrupted_teleport_is_tried_three_times()
    {
        trip.Start();
        Run(60_000);

        Assert.False(trip.Active);
        Assert.Equal(["teleport 8", "teleport 8", "teleport 8"], game.Actions);
        Assert.Equal("The teleport to Limsa Lominsa was interrupted, so the trip stopped.", game.Chat[^1]);
        Assert.Equal(2, game.Chat.Count);
    }

    // It pushes against a wall, or vnavmesh ends the walk at once.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_walk_that_gets_nowhere_is_given_up(bool setsOff)
    {
        game.Territory = Limsa;
        AddBell(30);
        game.SetsOff = setsOff;

        trip.Start();
        Run(60_000);

        Assert.False(trip.Active);
        Assert.Equal(["walk", "walk", "walk"], game.Actions);
        Assert.StartsWith("There's no way to walk to a summoning bell from here.", game.Chat[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Without_vnavmesh_it_says_how_far_the_bell_is()
    {
        game.CanWalk = false;
        AddBell(24);

        trip.Start();
        Run(100);

        Assert.False(trip.Active);
        Assert.Empty(game.Actions);
        Assert.Equal(["There's a summoning bell 24 yalms from you. Install vnavmesh or MappingTheRealm and EstateKeeper walks you there."], game.Chat);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void It_stops_in_combat_and_in_a_duty(bool combat, bool duty)
    {
        AddBell(20);
        trip.Start();
        Run(500);

        (game.InCombat, game.InDuty) = (combat, duty);
        Run(100);

        Assert.False(trip.Active);
        Assert.Equal("You can't travel right now, so the trip to a summoning bell stopped.", game.Chat[^1]);
    }

    [Fact]
    public void Stop_ends_it_without_a_word()
    {
        trip.Start();
        Run(500);
        trip.Stop();
        Run(60_000);

        Assert.False(trip.Active);
        Assert.Single(game.Actions);
        Assert.Single(game.Chat);
    }

    [Fact]
    public void In_a_district_it_looks_first_and_then_walks()
    {
        (game.LooksAhead, game.Solids) = (true, new Wall(null));
        AddBell(20);

        trip.Start();
        Run(500);

        Assert.True(trip.Active);
        Assert.Equal(["walk along"], game.Actions);
    }

    [Fact]
    public void In_a_district_with_a_wall_before_the_bell_it_takes_the_one_in_Limsa_without_a_step()
    {
        (game.LooksAhead, game.Solids) = (true, new Wall(10));
        AddBell(20);

        trip.Start();
        Run(15_000);

        Assert.Equal("teleport 8", game.Actions[0]);
    }

    [Fact]
    public void In_a_district_it_does_not_walk_without_seeing()
    {
        game.LooksAhead = true;
        AddBell(20);

        trip.Start();
        Run(8_000);

        Assert.Equal("teleport 8", game.Actions[0]);
    }

    [Fact]
    public void In_a_district_without_an_answer_from_vnavmesh_it_stops_instead_of_paying_for_a_teleport()
    {
        (game.LooksAhead, game.Solids, game.NoAnswer) = (true, new Wall(null), true);
        AddBell(20);

        trip.Start();
        Run(15_000);

        Assert.False(trip.Active);
        Assert.Empty(game.Actions);
        Assert.Contains("didn't answer", game.Chat[^1], StringComparison.Ordinal);
    }

    private void AddBell(float x) => game.MoreObjects.Add(new WorldObject(0x300, new Vector3(x, 0, 0), 9, ObjectKind.EventObj, "Summoning Bell"));

    // A loading screen, and then another zone.
    private void Arrive(uint territory)
    {
        game.BetweenAreasOrCasting = true;
        Run(2_000);
        game.BetweenAreasOrCasting = false;
        game.Territory = territory;
        game.Position = Vector3.Zero;
    }

    private void Run(int milliseconds)
    {
        for (var passed = 0; passed < milliseconds; passed += 100)
        {
            game.Now += 100;
            trip.Tick();
        }
    }

    // Level ground with a wall across it that has no end.
    private sealed class Wall(float? x) : Core.Travel.ISolids
    {
        public Vector3? Ground(Vector3 above, float down) => above with { Y = 0 };

        public bool Touches(Vector3 from, Vector3 to, float radius) => x is { } at && MathF.Max(from.X, to.X) + radius > at && MathF.Min(from.X, to.X) - radius < at;
    }
}
#endif
