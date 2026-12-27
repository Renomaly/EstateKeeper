using System.Reflection;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// The game can answer a purchase after the run gave up waiting for it, also when others were made since. Such a piece
/// is never bought a second time, and its gil is never left out.
/// </summary>
public sealed class LatePurchaseTests
{
    private const uint Chair = 5;
    private const uint Table = 6;
    private const string Home = "Adamantoise";
    private const string Other = "Midgardsormr";

    static LatePurchaseTests()
    {
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());
    }

    [Fact]
    public void A_purchase_landing_after_the_next_one_is_not_bought_again()
    {
        var (run, game, host) = TimedOutThenTable(landDuringTable: false);
        Travel(run, game, 400);
        Assert.True(game.Items[Chair] == 3, $"{game.Items[Chair]} chairs for a list of 3; the ledger says {host.Data.ActiveRun!.Confirmed:N0} gil, {1_000_000 - game.Gil:N0} left the purse; limit {host.Data.ActiveRun.Limit:N0}; record {host.Data.ShoppingHistory.FirstOrDefault()?.Bought}");
    }

    [Fact]
    public void A_purchase_landing_while_the_next_is_in_flight_pauses_the_run()
    {
        var (run, _, host) = TimedOutThenTable(landDuringTable: true);
        Assert.True(run.Paused);
        Assert.Equal((Table, PurchaseState.Uncertain), (host.Data.ActiveRun!.Entries[^1].ItemId, host.Data.ActiveRun.Entries[^1].State));
    }

    [Fact]
    public void Answering_that_question_does_not_buy_the_late_item_again()
    {
        var (run, game, _) = TimedOutThenTable(landDuringTable: true);
        run.Resolve(run.Unresolved[0], true); // The table is in the bags, so "yes" is the true answer.
        run.Resume();
        Travel(run, game, 400);
        Assert.Equal(3, game.Items[Chair]);
    }

    [Fact]
    public void A_purchase_landing_before_the_next_one_stops_the_run()
    {
        var (run, game, host) = Begin(TwoItems());
        game.PurchaseOutcome = null;
        Until(run, game, () => host.Data.ActiveRun!.Entries is [{ State: PurchaseState.Failed }]);
        Land(game, Chair, 3, 315);
        game.PurchaseOutcome = true;
        Travel(run, game, 400);
        Assert.False(run.Running);
        Assert.Equal(3, game.Items[Chair]);
        Assert.Equal((3, 315L), (host.Data.ShoppingHistory[0].Bought, host.Data.ShoppingHistory[0].Spent));
    }

    [Fact]
    public void A_run_started_in_the_late_watch_does_not_buy_the_late_item_again()
    {
        var (run, game, host) = InFlight();
        run.Stop();
        game.PurchaseOutcome = true;
        run.Start(Plan([(Chair, 3)]), cap: 10, goHome: false); // Planned while the bags still showed nothing.
        Land(game, Chair, 3, 315);
        Tick(run, game, 60_000);
        Assert.True(game.Items[Chair] == 3, $"{game.Items[Chair]} chairs; {1_000_000 - game.Gil} gil left, history has {host.Data.ShoppingHistory.Sum(r => r.Spent)}");
    }

    [Fact]
    public void A_purchase_the_player_makes_by_hand_in_the_late_watch_is_not_the_runs()
    {
        var (run, game, host) = InFlight();
        run.Stop();
        Tick(run, game, 20_000);
        Land(game, Chair, 1, 90); // One chair from a merchant, by hand.
        Tick(run, game, 5_000);
        Assert.Equal(0, host.Data.ShoppingHistory[0].Bought);
        run.Resolve(Assert.Single(run.Unresolved), false);
        Assert.Equal(0, host.Data.ShoppingHistory[0].Bought);
    }

    [Fact]
    public void A_purchase_landing_after_the_next_one_can_be_answered_and_every_gil_is_in_the_record()
    {
        var (run, game, host) = TimedOutThenTable(landDuringTable: false);
        Travel(run, game, 400);
        Assert.False(run.Running);
        var asked = Assert.Single(run.Unresolved);
        Assert.Equal(Chair, asked.ItemId);
        run.Resolve(asked, true);
        Assert.Equal((6, 1_000_000L - game.Gil), (host.Data.ShoppingHistory[0].Bought, host.Data.ShoppingHistory[0].Spent));
    }

    [Fact]
    public void A_purchase_landing_on_the_way_and_the_trips_own_fee_are_told_apart()
    {
        var (run, game, host) = Begin(TwoItems());
        var book = host.Data.ActiveRun!;
        game.PurchaseOutcome = null;
        Until(run, game, () => book.Entries is [{ TimedOut: true }]);
        game.PurchaseOutcome = true;
        Until(run, game, () => game.Actions.Contains($"world {Other}"));
        Land(game, Chair, 3, 315);
        Tick(run, game, 300);
        game.Gil -= 70;
        Travel(run, game, 400);
        Assert.Equal((315L, (long?)70), (host.Data.ShoppingHistory[0].Spent, host.Data.ShoppingHistory[0].TeleportFees));
        run.Resolve(Assert.Single(run.Unresolved), true);
        Assert.Equal((630L, (long?)70), (host.Data.ShoppingHistory[0].Spent, host.Data.ShoppingHistory[0].TeleportFees));
        Assert.Equal(6, run.Report!.Sum(r => r.Bought));
    }

    [Fact]
    public void A_purchase_landing_after_a_run_with_later_purchases_is_asked_about()
    {
        // No other world to try, so nothing is bought after the table and only the watch after the run can see it.
        var (run, game, host) = Begin(Plan([(Chair, 3), (Table, 3)]));
        game.PurchaseOutcome = null;
        Until(run, game, () => host.Data.ActiveRun!.Entries is [{ TimedOut: true }]);
        game.PurchaseOutcome = true;
        Until(run, game, () => !run.Running);
        Tick(run, game, 5_000);
        Assert.Empty(run.Unresolved);
        Land(game, Chair, 3, 315);
        Tick(run, game, 1_000);
        Assert.Equal(Chair, Assert.Single(run.Unresolved).ItemId);
    }

    [Fact]
    public void A_new_run_counts_the_last_ones_late_purchase_once()
    {
        var (run, game, host) = InFlight();
        run.Stop();
        run.Start(Plan([(Table, 3), (Chair, 3)]), cap: 10, goHome: false);
        game.PurchaseOutcome = true;
        Until(run, game, () => host.Data.ActiveRun!.Entries.Exists(e => e is { ItemId: Table, State: PurchaseState.Confirmed }));
        Land(game, Chair, 3, 315);
        Tick(run, game, 60_000);
        Assert.Equal(3, game.Items[Chair]);
        run.Resolve(Assert.Single(run.Unresolved), true);
        Assert.Equal(1_000_000L - game.Gil, host.Data.ShoppingHistory.Sum(r => r.Spent));
    }

    [Fact]
    public void A_run_is_not_started_on_a_plan_made_before_the_late_purchase_landed()
    {
        var (run, game, host) = InFlight();
        run.Stop();
        Land(game, Chair, 3, 315);
        run.Start(Plan([(Chair, 3)]), cap: 10, goHome: false);
        Assert.False(run.Running);
        Assert.Equal((3, 315L), (Assert.Single(host.Data.ShoppingHistory).Bought, host.Data.ShoppingHistory[0].Spent));
    }

    private static ShoppingRun New(FakeGame game, FakeHost host) => new(null!, game, host, new ShoppingAutomation(true));

    private static void Land(FakeGame game, uint item, int pieces, uint gil)
    {
        game.Items[item] = game.ItemCount(item) + pieces;
        game.Gil -= gil;
    }

    private static void Tick(ShoppingRun run, FakeGame game, long ms)
    {
        for (var end = game.Now + ms; game.Now < end;)
        {
            game.Now += 300;
            run.Tick();
        }
    }

    private static void Until(ShoppingRun run, FakeGame game, Func<bool> done)
    {
        for (var i = 0; i < 1000 && !done(); i++)
        {
            game.Now += 300;
            run.Tick();
        }

        Assert.True(done(), $"never got there: {run.Status}");
    }

    // Lets the character arrive wherever the run teleports.
    private static void Travel(ShoppingRun run, FakeGame game, int ticks)
    {
        for (var i = 0; i < ticks && run.Running && !run.Paused; i++)
        {
            if (game.Actions.Contains($"world {Other}") || game.Actions.Any(a => a.StartsWith("teleport", StringComparison.Ordinal)))
            {
                game.CurrentWorld = Other;
            }

            game.Now += 300;
            run.Tick();
        }
    }

    private static ShoppingRun.RunPlan Plan((uint Item, int Quantity)[] wants, bool fallback = false) => new(
        fallback ? new Dictionary<uint, IReadOnlyList<WorldPrice>> { [Chair] = [new() { World = Home, Price = 100 }, new() { World = Other, Price = 100 }] } : new Dictionary<uint, IReadOnlyList<WorldPrice>>(),
        new ShoppingRoute<ShoppingRun.Merchant>([], []),
        [new MarketStop(Home, "Primal", [.. wants.Select(w => new MarketNeed(w.Item, w.Item == Chair ? "Chair" : "Table", w.Quantity, 100, Home))])],
        [],
        false,
        [],
        [],
        wants.Sum(w => MarketListing.TaxOn(w.Quantity * 100) + (w.Quantity * 100)));

    // Roomy enough for the limit not to be what stops a second purchase.
    private static ShoppingRun.RunPlan TwoItems() => Plan([(Chair, 3), (Table, 3)], fallback: true);

    private static (ShoppingRun Run, FakeGame Game, FakeHost Host) Begin(ShoppingRun.RunPlan plan, ShoppingRun.RunContext? about = null)
    {
        var game = new FakeGame { CanChangeWorld = true };
        game.Market[Chair] = [new Shopping.MarketListing(Chair, 3, 100, 15, false)];
        game.Market[Table] = [new Shopping.MarketListing(Table, 3, 100, 15, false)];
        var host = new FakeHost();
        var run = New(game, host);
        run.Start(plan, cap: 10, goHome: false, about: about);
        return (run, game, host);
    }

    // A run that has just sent its purchase of 3 chairs for 315 gil, with no answer from the game yet.
    private static (ShoppingRun Run, FakeGame Game, FakeHost Host) InFlight(ShoppingRun.RunContext? about = null, ShoppingRun.RunPlan? plan = null)
    {
        var (run, game, host) = Begin(plan ?? Plan([(Chair, 3)]), about);
        game.PurchaseOutcome = null;
        Until(run, game, () => host.Data.ActiveRun!.Entries is [{ State: PurchaseState.Sent }]);
        return (run, game, host);
    }

    // The chairs' purchase times out, the run buys a table, and the chairs land while that is in flight or just after.
    private static (ShoppingRun Run, FakeGame Game, FakeHost Host) TimedOutThenTable(bool landDuringTable)
    {
        var (run, game, host) = Begin(TwoItems());
        var book = host.Data.ActiveRun!;
        game.PurchaseOutcome = null;
        Until(run, game, () => book.Entries is [{ State: PurchaseState.Failed, TimedOut: true }]);
        if (landDuringTable)
        {
            Until(run, game, () => book.Entries is [_, { State: PurchaseState.Sent }]);
            Land(game, Table, 3, 315);
            Land(game, Chair, 3, 315);
            game.Market[Table].Clear();
            game.PurchaseOutcome = true;
            Until(run, game, () => run.Paused || !run.Running);
        }
        else
        {
            game.PurchaseOutcome = true;
            Until(run, game, () => book.Entries is [_, { State: PurchaseState.Confirmed }]);
            Land(game, Chair, 3, 315);
        }

        return (run, game, host);
    }
}
