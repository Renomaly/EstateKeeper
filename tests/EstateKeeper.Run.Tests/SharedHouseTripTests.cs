#if !QA_BUILD
using System.Reflection;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Run.Tests;

/// <summary>Travel to a house someone shares with the character: by the game's own teleport, from home (Renomaly, 2026-12-28).</summary>
public sealed class SharedHouseTripTests
{
    private static readonly TravelPlace House = new("Adamantoise", ResidentialDistrict.Goblet, 9, 12);

    static SharedHouseTripTests()
    {
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());
    }

    private readonly FakeGame game = new();
    private readonly List<TravelPlace> teleports = [];
    private readonly SharedHouseTrip trip;
    private bool accepts = true;
    private bool leaving;

    public SharedHouseTripTests() => trip = new SharedHouseTrip(
        game,
        place =>
        {
            teleports.Add(place);
            return accepts;
        },
        () => leaving);

    [Fact]
    public void It_teleports_once_and_is_over_on_arrival()
    {
        trip.Start(House);
        Run(500);
        Assert.Equal([House], teleports);

        // The cast, a moment with nothing going on, then the loading screen.
        Cast();
        Run(2_000);
        Assert.True(trip.Active);
        Load();
        Run(100);

        Assert.False(trip.Active);
        Assert.Null(trip.Place);
        Assert.Single(teleports);
        Assert.Empty(game.Actions);
        Assert.Empty(game.Chat);
    }

    [Fact]
    public void A_teleport_called_off_is_not_cast_again()
    {
        trip.Start(House);
        Run(100);
        Cast();
        Run(60_000);

        Assert.False(trip.Active);
        Assert.Single(teleports);
        Assert.Equal(["The teleport was interrupted, so the trip stopped."], game.Chat);
    }

    [Fact]
    public void A_refused_teleport_is_asked_for_again_for_a_while()
    {
        accepts = false;
        trip.Start(House);
        Run(2_500);
        Assert.Equal(3, teleports.Count);
        accepts = true;
        Run(1_000);
        Assert.Equal(4, teleports.Count);
        Run(2_000);
        Assert.Equal(4, teleports.Count);
        Assert.Empty(game.Chat);
    }

    [Fact]
    public void It_gives_up_when_the_game_keeps_refusing()
    {
        accepts = false;
        trip.Start(House);
        Run(20_000);

        Assert.False(trip.Active);
        Assert.InRange(teleports.Count, 2, 9);
        Assert.Single(game.Chat);
    }

    [Fact]
    public void A_visitor_goes_home_first()
    {
        game.CurrentWorld = "Siren";
        trip.Start(House);
        Run(500);
        Assert.Equal(["world Adamantoise"], game.Actions);
        Assert.Empty(teleports);

        // Another data centre logs out and in.
        game.IsLoggedIn = false;
        Run(90_000);
        game.IsLoggedIn = true;
        game.CurrentWorld = "Adamantoise";
        Run(1_000);
        Assert.Empty(teleports);
        Run(1_000);

        Assert.Equal([House], teleports);
        Assert.Single(game.Actions);
    }

    [Fact]
    public void A_trip_home_that_cannot_start_ends_it()
    {
        game.CurrentWorld = "Siren";
        game.TripsStart = false;
        trip.Start(House);
        Run(500);

        Assert.False(trip.Active);
        Assert.Empty(teleports);
        Assert.Single(game.Chat);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void It_does_not_teleport_in_combat_or_in_a_duty(bool combat, bool duty)
    {
        (game.InCombat, game.InDuty) = (combat, duty);
        trip.Start(House);
        Run(500);

        Assert.False(trip.Active);
        Assert.Empty(teleports);
        Assert.Single(game.Chat);
    }

    [Fact]
    public void Stop_ends_it_without_a_word()
    {
        accepts = false;
        trip.Start(House);
        Run(100);
        trip.Stop();
        Run(5_000);

        Assert.Single(teleports);
        Assert.Empty(game.Chat);
    }

    private void Cast()
    {
        game.BetweenAreasOrCasting = true;
        Run(5_000);
        game.BetweenAreasOrCasting = false;
    }

    private void Load()
    {
        (game.BetweenAreasOrCasting, leaving) = (true, true);
        Run(3_000);
        (game.BetweenAreasOrCasting, leaving) = (false, false);
    }

    private void Run(int milliseconds)
    {
        for (var passed = 0; passed < milliseconds; passed += 100)
        {
            game.Now += 100;
            trip.Tick();
        }
    }
}
#endif
