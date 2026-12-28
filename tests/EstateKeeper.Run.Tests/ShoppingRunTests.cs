using System.Reflection;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// The real shopping run, driven offline through its game seam (DalamudQA Phase 3c). These pin down today's
/// behaviour, so moving the game calls behind IShoppingGame is checked to change nothing.
/// </summary>
public sealed class ShoppingRunTests
{
    private const uint Chair = 5;

    static ShoppingRunTests()
    {
        // The run logs through Plugin.Log; outside Dalamud that's a logger that drops everything.
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, SilentLog>());
    }

    [Fact]
    public void Market_run_buys_the_list_and_finishes()
    {
        var (run, game, _) = Create();
        game.Market[Chair] = [new Shopping.MarketListing(Chair, 3, 100, 15, false)];

        run.Start(Plan(3, 100), cap: 10, goHome: false);
        RunToEnd(run, game);

        Assert.False(run.Running);
        Assert.Contains($"interact {FakeGame.BoardHandle}", game.Actions);
        Assert.Contains($"request {Chair}", game.Actions);
        Assert.Contains($"buy 3x {Chair} at 100", game.Actions);
        Assert.Equal(3, game.ItemCount(Chair));
        Assert.Equal(1_000_000u - 315u, game.Gil);
        var line = Assert.Single(run.Report!);
        Assert.Equal(3, line.Bought);
        Assert.Equal(315, line.Spent);
        Assert.Contains(game.Chat, c => c.StartsWith("Shopping run finished: bought all 3 pieces for 315 gil", StringComparison.Ordinal));
    }

    [Fact]
    public void The_report_has_the_teleport_fees_beside_what_was_spent()
    {
        var (run, game, host) = Create();
        (game.Territory, game.CanChangeWorld) = (999, true);
        game.Market[Chair] = [new Shopping.MarketListing(Chair, 3, 100, 15, false)];

        run.Start(Plan(3, 100, "Midgardsormr"), cap: 10, goHome: false);
        for (var i = 0; i < 400 && run.Running; i++)
        {
            if (game.Territory == 999 && game.Actions.Contains("teleport 8"))
            {
                (game.Territory, game.CurrentWorld) = (129, "Midgardsormr");
                game.Gil -= 70;
            }

            RunToEnd(run, game, ticks: 1);
        }

        Assert.Equal(1_000_000u - 315u - 70u, game.Gil);
        var record = Assert.Single(host.Data.ShoppingHistory);
        Assert.Equal((315L, (long?)70), (record.Spent, record.TeleportFees));
        Assert.Contains(game.Chat, c => c.StartsWith("Shopping run finished: bought all 3 pieces for 315 gil, plus 70 gil in teleport fees.", StringComparison.Ordinal));
    }

    [Fact]
    public void Nothing_happens_while_automatic_shopping_is_off()
    {
        var (run, game, _) = Create(enabled: false);
        game.Market[Chair] = [new Shopping.MarketListing(Chair, 3, 100, 15, false)];

        run.Start(Plan(3, 100), cap: 10, goHome: false);
        RunToEnd(run, game);

        Assert.False(run.Running);
        Assert.Empty(game.Actions);
        Assert.Equal(1_000_000u, game.Gil);
        Assert.NotEmpty(game.Chat);
    }

    [Fact]
    public void A_run_needs_a_logged_in_character()
    {
        var (run, game, _) = Create();
        game.IsLoggedIn = false;

        run.Start(Plan(3, 100), cap: 10, goHome: false);

        Assert.False(run.Running);
        Assert.Empty(game.Actions);
        Assert.Contains(game.Chat, c => c.StartsWith("Log in with your character", StringComparison.Ordinal));
    }

    [Fact]
    public void Stopping_reports_what_was_not_bought()
    {
        var (run, game, _) = Create();
        game.Market[Chair] = [new Shopping.MarketListing(Chair, 3, 100, 15, false)];

        run.Start(Plan(3, 100), cap: 10, goHome: false);
        run.Stop();

        Assert.False(run.Running);
        Assert.DoesNotContain(game.Actions, a => a.StartsWith("buy", StringComparison.Ordinal));
        var line = Assert.Single(run.Report!);
        Assert.Equal(0, line.Bought);
        Assert.Equal("you stopped the run", line.Problem);
        Assert.Equal(1_000_000u, game.Gil);
    }

    [Fact]
    public void Combat_holds_the_run_before_it_buys()
    {
        var (run, game, _) = Create();
        game.Market[Chair] = [new Shopping.MarketListing(Chair, 3, 100, 15, false)];
        game.InCombat = true;

        run.Start(Plan(3, 100), cap: 10, goHome: false);
        RunToEnd(run, game, ticks: 50);

        Assert.True(run.Running);
        Assert.True(run.Paused);
        Assert.DoesNotContain(game.Actions, a => a.StartsWith("buy", StringComparison.Ordinal));
        Assert.Contains(game.Chat, c => c.Contains("you are in combat", StringComparison.Ordinal));
    }

    [Fact]
    public void A_purchase_the_game_refuses_to_send_buys_nothing()
    {
        var (run, game, _) = Create();
        game.Market[Chair] = [new Shopping.MarketListing(Chair, 3, 100, 15, false)];
        game.PurchaseOutcome = false;

        run.Start(Plan(3, 100), cap: 10, goHome: false);
        RunToEnd(run, game);

        Assert.False(run.Running);
        Assert.Equal(1_000_000u, game.Gil);
        var line = Assert.Single(run.Report!);
        Assert.Equal(0, line.Bought);
        Assert.Contains("the game refused the purchase", line.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Collecting_rings_the_summoning_bell_in_an_apartment_instead_of_going_to_Limsa()
    {
        // Renomaly, 2026-12-20: standing at the summoning bell in her apartment, collecting set off for Limsa. A bell
        // placed as furniture is a housing object, not an event object like the city bells.
        const nint bellHandle = 0x200;
        var (run, game, _) = Create();
        game.Territory = 608; // Topmast Apartment
        game.MoreObjects.Add(new Shopping.WorldObject(bellHandle, new System.Numerics.Vector3(1, 0, 1), 196627, Dalamud.Game.ClientState.Objects.Enums.ObjectKind.HousingEventObject, "Summoning Bell"));
        var nothingToBuy = Plan(0, 0) with { Market = [] };
        var collect = new[] { new CollectNeed(Chair, "Chair", 2, 77, "A retainer", DateTimeOffset.UnixEpoch) };

        run.Start(nothingToBuy, cap: 10, goHome: false, collect: collect);
        RunToEnd(run, game, ticks: 40);

        Assert.Contains($"interact {bellHandle}", game.Actions);
        Assert.DoesNotContain(game.Actions, a => a.StartsWith("teleport", StringComparison.Ordinal) || a.StartsWith("world", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_summoning_bell_with_no_way_to_it_is_left_for_the_one_in_Limsa(bool reachable)
    {
        // Renomaly, 2026-12-22: the bell by the Goblet's subdivision shard is a floor below the housing merchant, and
        // the run walked into the railing above it until it gave up.
        var bell = new System.Numerics.Vector3(-581.6f, -6.7f, -726.3f);
        var (run, game, _) = Create();
        game.Territory = 341;
        game.Position = new System.Numerics.Vector3(-614.4f, 0f, -692.2f);
        game.CanWalk = true;
        game.NavReady = true;
        game.SetsOff = true;
        game.PathEnds = goal => reachable ? goal : new System.Numerics.Vector3(-601f, 0f, -718.8f);
        game.MoreObjects.Add(new Shopping.WorldObject(0x200, bell, 2000401, Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventObj, "Summoning Bell"));
        var collect = new[] { new CollectNeed(Chair, "Chair", 2, 77, "A retainer", DateTimeOffset.UnixEpoch) };

        run.Start(Plan(0, 0) with { Market = [] }, cap: 10, goHome: false, collect: collect);
        RunToEnd(run, game, ticks: 60);

        // The character here never moves, so the walk to a bell it can reach gets stuck in the end.
        Assert.Equal(reachable ? "walk" : "teleport 8", game.Actions.First(a => a == "walk" || a.StartsWith("teleport", StringComparison.Ordinal)));
    }

    [Fact]
    public void Both_city_and_housing_summoning_bells_count_as_bells()
    {
        static Shopping.WorldObject Thing(Dalamud.Game.ClientState.Objects.Enums.ObjectKind kind, string name) => new(1, default, 0, kind, name);

        Assert.True(ShoppingRun.IsSummoningBell(Thing(Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventObj, "Summoning Bell")));
        Assert.True(ShoppingRun.IsSummoningBell(Thing(Dalamud.Game.ClientState.Objects.Enums.ObjectKind.HousingEventObject, "Summoning Bell")));
        Assert.False(ShoppingRun.IsSummoningBell(Thing(Dalamud.Game.ClientState.Objects.Enums.ObjectKind.HousingEventObject, "Wooden Chair")));
        Assert.False(ShoppingRun.IsSummoningBell(Thing(Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc, "Summoning Bell")));
    }

#if !QA_BUILD
    [Fact]
    public void The_published_build_has_no_simulator()
    {
        var plugin = typeof(Plugin).Assembly;
        Assert.NotNull(plugin.GetType("EstateKeeper.Shopping.GameShopping"));
        Assert.Null(plugin.GetType("EstateKeeper.Qa.SimulatedShopping"));
        Assert.Null(plugin.GetType("EstateKeeper.Qa.ShoppingSimulation"));
    }

#endif
    private static (ShoppingRun Run, FakeGame Game, FakeHost Host) Create(bool enabled = true)
    {
        var game = new FakeGame();
        var host = new FakeHost();
        var run = new ShoppingRun(null!, game, host, new ShoppingAutomation(enabled));
        return (run, game, host);
    }

    private static ShoppingRun.RunPlan Plan(int quantity, long price, string world = "Adamantoise") => new(
        new Dictionary<uint, IReadOnlyList<WorldPrice>>(),
        new ShoppingRoute<ShoppingRun.Merchant>([], []),
        [new MarketStop(world, "Primal", [new MarketNeed(Chair, "Chair", quantity, price, world)])],
        [],
        false,
        [],
        [],
        MarketListing.TaxOn(quantity * price) + (quantity * price));

    private static void RunToEnd(ShoppingRun run, FakeGame game, int ticks = 400)
    {
        for (var i = 0; i < ticks && run.Running; i++)
        {
            game.Now += 300;
            run.Tick();
        }
    }

    /// <summary>A Dalamud log that drops everything.</summary>
    public class SilentLog : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.ReturnType is { IsValueType: true } t && t != typeof(void) ? Activator.CreateInstance(t) : null;
    }
}
