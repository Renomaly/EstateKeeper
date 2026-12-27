using Dalamud.Game.ClientState.Objects.Enums;
using System.Numerics;
using System.Reflection;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Shopping;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Which aethernet shard the run takes and how near it scores a merchant in the city you're in (Renomaly's scrip
/// exchange run from Limsa went to Ul'dah and took the wrong shard there, 2026-12-19). Unit tests on the run's own
/// route choices; the game data positions are made up.
/// </summary>
public sealed class AethernetTests
{
    // Ul'dah: the Steps of Nald (130) has the aetheryte, the Steps of Thal (131) only shards. Limsa: 128 and 129.
    private const uint Nald = 130;
    private const uint Thal = 131;
    private const uint UpperDecks = 128;
    private const uint LowerDecks = 129;

    static AethernetTests()
    {
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());
    }

    [Fact]
    public void The_shard_nearest_the_merchant_is_taken_not_the_zones_first()
    {
        var (run, _) = Create();
        var exchange = Vendor(Thal, 151f, -20f);

        Assert.Equal(125u, run.NearestShard(exchange));
        Assert.Equal(35u, run.NearestShard(Vendor(Thal, -84f, 28f)));
    }

    [Fact]
    public void A_shard_without_a_map_marker_is_only_a_last_resort()
    {
        var (run, _) = Create(game =>
        {
            game.AetheryteRows.RemoveAll(a => a.RowId is 35 or 125);
            game.AetheryteRows.Add(new AetheryteRow(36, Thal, false, 3));
        });

        Assert.Equal(36u, run.NearestShard(Vendor(Thal, 151f, -20f)));
        Assert.Null(run.NearestShard(Vendor(999, 0f, 0f)));
    }

    [Fact]
    public void A_merchant_elsewhere_in_your_city_beats_any_teleport()
    {
        var (run, game) = Create();
        game.Territory = UpperDecks;

        var here = run.Reach(Vendor(LowerDecks, 0f, 0f));
        var farCity = run.Reach(Vendor(Nald, 0f, 0f));

        Assert.Equal(2, here);
        Assert.True(farCity > here, $"Ul'dah scored {farCity}, the Lower Decks {here}");
    }

    [Fact]
    public void A_shard_only_zone_in_your_city_needs_Lifestream()
    {
        var (run, game) = Create();
        game.Territory = Nald;

        game.CanChangeWorld = false;
        Assert.Null(run.Reach(Vendor(Thal, 151f, -20f)));

        game.CanChangeWorld = true;
        Assert.Equal(2, run.Reach(Vendor(Thal, 151f, -20f)));
    }

    [Fact]
    public void The_nearest_exchange_is_the_first_known_when_none_can_be_reached()
    {
        var (run, game) = Create();
        game.Territory = LowerDecks;
        game.CanChangeWorld = false;
        var (shardOnly, unknown, city) = (Vendor(Thal, 151f, -20f), Vendor(0, 0f, 0f), Vendor(Nald, 0f, 0f));
        Assert.Null(run.Reach(shardOnly));
        Assert.Null(run.Reach(unknown));

        // The Shopping page asks for this in every frame, and an exception there takes the window down.
        Assert.Same(shardOnly, ShoppingRun.Nearest([shardOnly, unknown], run.Reach));
        Assert.Same(city, ShoppingRun.Nearest([shardOnly, unknown, city], run.Reach));
        Assert.Null(ShoppingRun.Nearest([], run.Reach));
    }

    [Fact]
    public void Beside_the_aetheryte_a_far_merchant_in_the_same_zone_is_reached_by_shard()
    {
        var (run, game) = Create(g => g.AetheryteRows.Add(new AetheryteRow(42, LowerDecks, false, 1) { Position = new Vector2(150f, 140f) }));
        game.Territory = LowerDecks;
        game.CanChangeWorld = true;
        game.Position = Vector3.Zero;
        game.MoreObjects.Add(new WorldObject(0x200, new Vector3(3f, 0f, 2f), 8, ObjectKind.Aetheryte, "Aetheryte"));

        // Across the Lower Decks: the shard by the exchange.
        Assert.Equal(42u, run.CityShardHop(Vendor(LowerDecks, 160f, 150f)));

        // A few steps away: walk.
        Assert.Null(run.CityShardHop(Vendor(LowerDecks, 30f, 20f)));

        // Where a teleport lands, 20 yalms out from the aetheryte: Lifestream walks the rest and hops (Renomaly, 2026-12-19).
        game.Position = new Vector3(-17f, 0f, 2f);
        Assert.Equal(42u, run.CityShardHop(Vendor(LowerDecks, 160f, 150f)));

        // Not beside an aetheryte, Lifestream can't hop: walk.
        game.Position = new Vector3(-60f, 0f, -60f);
        Assert.Null(run.CityShardHop(Vendor(LowerDecks, 160f, 150f)));

        // Beside a small shard Lifestream hops, but it won't walk up to one as it does to the aetheryte (DalamudQA on PR 103).
        game.MoreObjects.Add(new WorldObject(0x201, new Vector3(-60f, 0f, -52f), 43, ObjectKind.Aetheryte, "Aethernet shard"));
        Assert.Equal(42u, run.CityShardHop(Vendor(LowerDecks, 160f, 150f)));
        game.Position = new Vector3(-60f, 0f, -72f);
        Assert.Null(run.CityShardHop(Vendor(LowerDecks, 160f, 150f)));

        // Without Lifestream: walk.
        game.Position = Vector3.Zero;
        game.CanChangeWorld = false;
        Assert.Null(run.CityShardHop(Vendor(LowerDecks, 160f, 150f)));
    }

    private static ItemSources.Vendor Vendor(uint territory, float x, float z) =>
        new("Scrip exchange", "Somewhere", territory, 0, x, z, string.Empty, 1001617);

    private static (ShoppingRun Run, FakeGame Game) Create(Action<FakeGame>? change = null)
    {
        var game = new FakeGame();
        game.AetheryteRows.Clear();
        game.AetheryteRows.AddRange(
        [
            new AetheryteRow(8, LowerDecks, true, 1),
            new AetheryteRow(41, UpperDecks, false, 1) { Position = new Vector2(10f, 10f) },
            new AetheryteRow(9, Nald, true, 3),
            new AetheryteRow(35, Thal, false, 3) { Position = new Vector2(-84f, 28f) },
            new AetheryteRow(125, Thal, false, 3) { Position = new Vector2(131f, -30f) },
        ]);
        change?.Invoke(game);
        var run = new ShoppingRun(null!, game, new FakeHost(), new ShoppingAutomation(() => true));
        return (run, game);
    }
}
