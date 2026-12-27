using System.Reflection;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// Each character keeps its own unfinished run: another one shopping loses nothing and answers nothing for it.
/// </summary>
public sealed class CharacterRunTests
{
    private const uint Chair = 5;
    private const uint Table = 6;
    private const string Home = "Adamantoise";

    static CharacterRunTests()
    {
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());
    }

    [Theory]
    [InlineData("sent")]
    [InlineData("confirmed, run open")]
    [InlineData("uncertain, run closed")]
    public void Another_characters_run_keeps_the_first_ones_interrupted_run(string state)
    {
        // Two items, so the run is still open once the first is bought.
        var (run, game, host) = InFlight(plan: Plan([(Chair, 3), (Table, 3)]));
        if (state != "sent")
        {
            game.Gil -= 315; // Gil gone, nothing arrived: in doubt.
            if (state.StartsWith("confirmed", StringComparison.Ordinal))
            {
                game.Items[Chair] = 3;
                game.Now += 300;
                run.Tick();
                Assert.Equal(PurchaseState.Confirmed, host.Data.ActiveRun!.Entries[0].State);
            }
            else
            {
                run.Stop();
                Assert.Equal(PurchaseState.Uncertain, host.Data.ActiveRun!.Entries[0].State);
            }
        }

        var firstRun = host.Data.ActiveRun!.RunId;
        var doubts = state.StartsWith("confirmed", StringComparison.Ordinal) ? 0 : 1;

        // The client went away without a word (a crash). Character 2 shops.
        ShopAs2(host);

        // Character 1 is back.
        var back = New(game, host);
        back.Tick();

        Assert.Equal((true, doubts), (host.Data.ShoppingHistory.Any(r => r.Id == firstRun), back.Unresolved.Count));
    }

    [Fact]
    public void Without_another_run_the_first_one_is_recovered()
    {
        var (_, game, host) = InFlight();
        var firstRun = host.Data.ActiveRun!.RunId;
        var two = New(new FakeGame { ContentId = 2 }, host);
        two.Tick();
        var back = New(game, host);
        back.Tick();
        Assert.Equal((true, 1), (host.Data.ShoppingHistory.Any(r => r.Id == firstRun), back.Unresolved.Count));
    }

    [Fact]
    public void One_character_is_not_asked_about_anothers_purchase()
    {
        var (run, game, host) = InFlight();
        game.Gil -= 315;
        run.Stop();
        Assert.Single(run.Unresolved);
        var two = New(new FakeGame { ContentId = 2 }, host);
        two.Tick();
        Assert.Empty(two.Unresolved);
    }

    [Fact]
    public void A_recovered_run_in_doubt_stays_blocked_after_another_characters_run()
    {
        var (_, game, host) = InFlight();
        game.Gil -= 315;
        New(game, host).Tick();
        var record = Assert.Single(host.Data.ShoppingHistory);
        Assert.True(record.CutOff);
        ShopAs2(host);

        // The second character can't continue the first one's run while what it spent isn't known.
        Assert.False(host.Data.ActiveRun!.Blocked);
        Assert.False(RunLedgers.NothingInDoubt(host.Data, record));

        var back = New(game, host);
        back.Tick();
        Assert.True(host.Data.ActiveRun is { Blocked: true });
        Assert.Null(host.Data.OtherRuns);
        back.Resolve(back.Unresolved[0], false);
        Assert.True(RunLedgers.NothingInDoubt(host.Data, record));
    }

    [Fact]
    public void A_list_can_settle_another_characters_purchase_and_the_right_report_gains_it()
    {
        var (_, game, host) = InFlight();
        game.Gil -= 315;
        New(game, host).Tick();
        var two = New(new FakeGame { ContentId = 2 }, host);
        two.Tick();

        // Its pieces stay in doubt for the list, so the second character doesn't buy them again unasked.
        Assert.Equal(3, two.InDoubt(null, Chair));
        two.Resolve(Assert.Single(two.AllUnresolved), true);
        Assert.Equal((0, 3), (two.InDoubt(null, Chair), Assert.Single(host.Data.ShoppingHistory).Bought));
        Assert.Null(host.Data.OtherRuns);
    }

    [Fact]
    public void A_run_started_before_the_login_was_looked_at_keeps_the_first_ones_run()
    {
        var (_, _, host) = InFlight();
        var game = new FakeGame { ContentId = 2 };
        game.Market[Table] = [new Shopping.MarketListing(Table, 1, 50, 2, false)];
        New(game, host).Start(Plan([(Table, 1)]), cap: 10, goHome: false);
        Assert.Equal((2UL, 1UL), (host.Data.ActiveRun!.ContentId, Assert.Single(host.Data.OtherRuns!).ContentId));
    }

    [Fact]
    public void A_finished_run_of_another_character_is_not_kept()
    {
        var host = new FakeHost();
        ShopAs2(host);
        New(new FakeGame(), host).Tick();
        Assert.Null(host.Data.ActiveRun);
        Assert.Null(host.Data.OtherRuns);
    }

    private static ShoppingRun New(FakeGame game, FakeHost host) => new(null!, game, host, new ShoppingAutomation(true));

    private static void ShopAs2(FakeHost host)
    {
        var game = new FakeGame { ContentId = 2 };
        game.Market[Table] = [new Shopping.MarketListing(Table, 1, 50, 2, false)];
        var run = New(game, host);
        run.Tick();
        run.Start(Plan([(Table, 1)]), cap: 10, goHome: false);
        Tick(run, game, 60_000);
        Assert.Equal(1, game.ItemCount(Table));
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
