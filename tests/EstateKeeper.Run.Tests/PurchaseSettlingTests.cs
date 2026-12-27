using System.Reflection;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// A purchase that lands around the moment a run stops ends up in the ledger, the report and the saved record alike,
/// and only once.
/// </summary>
public sealed class PurchaseSettlingTests
{
    private const uint Chair = 5;
    private const uint Table = 6;
    private const string Home = "Adamantoise";

    static PurchaseSettlingTests()
    {
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());
    }

    [Fact]
    public void A_purchase_that_landed_just_before_Stop_is_in_the_report()
    {
        var (run, game, host) = InFlight();
        Land(game, Chair, 3, 315);
        run.Stop();
        Tick(run, game, 70_000);
        AssertCounted(run, host);
    }

    [Fact]
    public void A_purchase_that_landed_just_before_combat_stops_the_run_is_in_the_report()
    {
        var (run, game, host) = InFlight();
        Land(game, Chair, 3, 315);
        game.InCombat = true;
        Tick(run, game, 70_000);
        AssertCounted(run, host);
    }

    [Fact]
    public void Each_list_of_a_combined_run_gets_its_share()
    {
        var first = Guid.NewGuid();
        var about = new ShoppingRun.RunContext(first, "Balanced", "Home", null, 0, () => (0, 3))
        {
            Lists = [new(first, "First", () => (0, 2)), new(null, "Unsorted", () => (0, 1))],
            Shares = [new RunShare(first, Chair, 2), new RunShare(null, Chair, 1)],
        };
        var (run, game, host) = InFlight(about);
        Land(game, Chair, 3, 315);
        run.Stop();
        Tick(run, game, 70_000);
        Assert.Equal([2, 1], Assert.Single(host.Data.ShoppingHistory).Projects.Select(p => p.Bought));
    }

    [Fact]
    public void A_purchase_seen_before_Stop_is_counted()
    {
        var (run, game, host) = InFlight();
        Land(game, Chair, 3, 315);
        game.Market[Chair].Clear();
        game.Now += 300;
        run.Tick();
        run.Stop();
        AssertCounted(run, host);
    }

    [Fact]
    public void A_purchase_landing_after_Stop_is_counted_once()
    {
        var (run, game, host) = InFlight();
        run.Stop();
        Assert.Equal(0, host.Data.ShoppingHistory[0].Bought);
        Land(game, Chair, 3, 315);
        Tick(run, game, 70_000);
        AssertCounted(run, host);
    }

    [Fact]
    public void An_unload_with_the_purchase_landed_is_counted_on_the_next_load()
    {
        var (run, game, host) = InFlight();
        Land(game, Chair, 3, 315);
        run.Unload("a test");
        var again = New(game, host);
        again.Tick();
        AssertCounted(again, host);
    }

    [Fact]
    public void Answering_the_same_purchase_twice_counts_it_once()
    {
        var (run, game, host) = InFlight();
        game.Gil -= 315;
        run.Stop();
        var entry = Assert.Single(run.Unresolved);
        run.Resolve(entry, true);
        Assert.Equal((3, 315L), (host.Data.ShoppingHistory[0].Bought, host.Data.ShoppingHistory[0].Spent));
        run.Resolve(entry, true);
        Assert.Equal((3, 315L), (host.Data.ShoppingHistory[0].Bought, host.Data.ShoppingHistory[0].Spent));
    }

    [Fact]
    public void A_late_purchase_then_a_reload_counts_once()
    {
        var (run, game, host) = InFlight();
        run.Stop();
        Land(game, Chair, 3, 315);
        Tick(run, game, 5_000);
        var again = New(game, host);
        again.Tick();
        Tick(again, game, 70_000);
        AssertCounted(run, host);
    }

    [Fact]
    public void A_doubt_the_next_load_settles_by_itself_reaches_the_report()
    {
        var (run, game, host) = InFlight();
        game.Items[Chair] = 3; // The pieces first; Stop; then the gil.
        run.Stop();
        Assert.Single(run.Unresolved);
        game.Gil -= 315;
        var again = New(game, host);
        again.Tick();
        Assert.Empty(again.Unresolved);
        Assert.Equal(PurchaseState.Confirmed, host.Data.ActiveRun!.Entries[0].State);
        Assert.Equal((3, 315L), (host.Data.ShoppingHistory[0].Bought, host.Data.ShoppingHistory[0].Spent));
    }

    private static void AssertCounted(ShoppingRun run, FakeHost host)
    {
        var record = Assert.Single(host.Data.ShoppingHistory);
        var book = host.Data.ActiveRun!;
        var ledger = book.Entries.Where(e => e.State == PurchaseState.Confirmed).Sum(e => e.Got);
        Assert.True((record.Bought, record.Spent) == (3, 315) && ledger == 3 && run.Report!.Sum(r => r.Bought) == 3,
            $"ledger: {ledger} pieces, {book.Confirmed} gil; record: {record.Bought} pieces, {record.Spent} gil; report on screen: {run.Report!.Sum(r => r.Bought)}; outstanding {record.Unresolved().Sum(u => u.Quantity)}");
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

    private static ShoppingRun.RunPlan Plan((uint Item, int Quantity)[] wants) => new(
        new Dictionary<uint, IReadOnlyList<WorldPrice>>(),
        new ShoppingRoute<ShoppingRun.Merchant>([], []),
        [new MarketStop(Home, "Primal", [.. wants.Select(w => new MarketNeed(w.Item, w.Item == Chair ? "Chair" : "Table", w.Quantity, 100, Home))])],
        [],
        false,
        [],
        [],
        wants.Sum(w => MarketListing.TaxOn(w.Quantity * 100) + (w.Quantity * 100)));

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
}
