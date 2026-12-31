#if QA_BUILD
using System.Reflection;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// The real shopping run against the QA build's simulated game, one scenario file each (DalamudQA Phase 3c). These
/// are simulated results: they show what the run does with the world the scenario describes, not that the game
/// behaves that way.
/// </summary>
public sealed class SimulatedRunTests
{
    private const uint Camise = 2997;
    private const long Start = 10_000_000;

    static SimulatedRunTests()
    {
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());
    }

    [Fact]
    public void Every_scenario_file_parses_and_names_itself()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Scenarios"), "*" + ShoppingScenario.FileSuffix);
        Assert.True(files.Length >= 18, $"only {files.Length} scenarios");
        foreach (var file in files)
        {
            var scenario = ShoppingScenario.Parse(File.ReadAllText(file));
            Assert.Equal(Path.GetFileName(file), scenario.Name + ShoppingScenario.FileSuffix);
            Assert.False(string.IsNullOrWhiteSpace(scenario.Description));
        }
    }

    [Fact]
    public void Success_buys_the_cheapest_listings_and_finishes()
    {
        var t = Run("success");

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Camise));
        Assert.Equal(1_000_000u - 314u, t.Sim.Gil);
        var line = Assert.Single(t.Run.Report!);
        Assert.Equal((3, 3, 314L, (string?)null), (line.Wanted, line.Bought, line.Spent, line.Problem));
        Assert.Equal(["1x 2997 at 99 on Adamantoise: Taken", "2x 2997 at 100 on Adamantoise: Taken"], t.Buys);
        Assert.Contains(t.Sim.Chat, c => c.StartsWith("Shopping run finished: bought all 3 pieces for 314 gil", StringComparison.Ordinal));
    }

    [Fact]
    public void Something_in_the_way_to_the_board_is_walked_round()
    {
        var t = Run("market-way-round");

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Camise));
        Assert.Null(Assert.Single(t.Run.Report!).Problem);
        Assert.Contains(t.Sim.Actions, a => a.What == "walk along");
    }

    [Fact]
    public void The_next_plan_does_not_count_on_listings_the_run_bought()
    {
        var t = Run("success");

        // What the page added up for 3 more pieces after this run: the 2 it had just bought, at 210 gil (DalamudQA,
        // 2026-12-23). The run now says that the board is empty.
        Assert.Equal([2], t.Host.Boards[^2].Listings.Select(l => l.Quantity));
        Assert.Empty(t.Host.Boards[^1].Listings);
        Assert.Equal((210L, 1), Quote(t.Host.Boards[^2].Listings));
        Assert.Equal(((long?)null, 3), Quote(t.Host.Boards[^1].Listings));

        static (long? Cost, int Short) Quote(IReadOnlyList<MarketListing> board)
        {
            var uploaded = DateTimeOffset.UtcNow.AddHours(-2);
            var book = new PriceBook();
            book.Add([new ItemMarket
            {
                ItemId = Camise,
                Scope = "North-America",
                Listings = [new MarketListing("Adamantoise", 1, 99, false, 0, uploaded), new MarketListing("Adamantoise", 2, 100, false, 0, uploaded)],
                WorldUploads = new Dictionary<string, DateTimeOffset> { ["Adamantoise"] = uploaded },
                LastUpload = uploaded,
                FetchedAt = uploaded,
            }]);
            book.Observe(Camise, "Adamantoise", board, DateTimeOffset.UtcNow);
            var quote = book.QuoteListings(Camise, 3, "North-America", DateTimeOffset.UtcNow);
            return (quote.Cost, quote.Cost is null ? 3 : quote.Short);
        }
    }

    [Fact]
    public void Partial_fill_buys_what_is_listed_and_reports_the_rest()
    {
        var t = Run("partial-fill");

        Assert.False(t.Run.Running);
        Assert.Equal(2, t.Sim.Held(Camise));
        var line = Assert.Single(t.Run.Report!);
        Assert.Equal((3, 2), (line.Wanted, line.Bought));
        Assert.Equal("no listings on Adamantoise", line.Problem);
    }

    [Fact]
    public void A_price_far_above_the_plan_buys_nothing_and_says_why()
    {
        var t = Run("price-changed");

        Assert.Empty(t.Buys);
        Assert.Equal(1_000_000u, t.Sim.Gil);
        var line = Assert.Single(t.Run.Report!);
        Assert.Equal(0, line.Bought);
        Assert.StartsWith("every listing was above", line.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void From_a_yard_the_run_leaves_by_the_gate_before_it_walks_to_the_wards_market_board()
    {
        // DalamudQA's real run, 2026-12-28: "Got stuck on the way to the market board, 59 yalms away".
        var t = Run("market-from-yard");

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Camise));
        Assert.Single(t.Sim.Actions, a => a.What == "walk along");
        Assert.StartsWith("to -719.0,", t.Sim.Actions.First(a => a.What == "walk").Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(t.Sim.Actions, a => a.What == "teleport");
    }

    [Fact]
    public void From_the_characters_own_yard_the_game_moves_the_run_to_the_gate_before_it_walks_to_the_market_board()
    {
        var t = Run("market-front-gate");

        Assert.Equal(3, t.Sim.Held(Camise));
        Assert.Single(t.Sim.Actions, a => a.What == "front gate");
        Assert.DoesNotContain(t.Sim.Actions, a => a.What is "walk along" or "teleport");
    }

    [Fact]
    public void From_the_back_garden_the_run_goes_round_the_house_to_the_wards_market_board()
    {
        var t = Run("market-from-back-garden");

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Camise));
        Assert.Single(t.Sim.Actions, a => a.What == "walk along");
        Assert.DoesNotContain(t.Sim.Actions, a => a.What == "teleport");
    }

    [Theory]
    [InlineData("market-from-fenced-yard")]
    [InlineData("market-yard-unseen")]
    public void From_a_yard_with_no_way_out_the_run_takes_the_market_board_in_Limsa_without_a_step(string scenario)
    {
        var t = Run(scenario);

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Camise));
        Assert.DoesNotContain(t.Sim.Actions.TakeWhile(a => a.What != "teleport"), a => a.What.StartsWith("walk", StringComparison.Ordinal));
        Assert.Single(t.Sim.Actions, a => a.What == "teleport");
        Assert.Single(t.Sim.Chat, c => c.Contains("Limsa Lominsa", StringComparison.Ordinal));
        Assert.True(t.Sim.Actions[^1].AtMs < 90_000, $"took {t.Sim.Actions[^1].AtMs} ms");
    }

    [Fact]
    public void A_world_found_too_dear_is_not_planned_again_on_a_redo()
    {
        var t = Run("redo-after-too-dear");

        Assert.Empty(t.Buys);
        var board = Assert.Single(t.Host.Boards);
        Assert.Equal((Camise, "Adamantoise"), (board.ItemId, board.World));
        Assert.Equal([(4, 300L), (2, 450L)], board.Listings.Select(l => (l.Quantity, l.Unit)));

        // Universalis still says 100 on Adamantoise; with the board read, the next plan goes to Midgardsormr instead.
        var uploaded = DateTimeOffset.UtcNow.AddHours(-2);
        var book = new PriceBook();
        book.Add([new ItemMarket
        {
            ItemId = Camise,
            Scope = "North-America",
            Listings = [new MarketListing("Adamantoise", 4, 100, false, 0, uploaded), new MarketListing("Midgardsormr", 4, 150, false, 0, uploaded)],
            ListingsCount = 2,
            WorldUploads = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase) { ["Adamantoise"] = uploaded, ["Midgardsormr"] = uploaded },
            LastUpload = uploaded,
            FetchedAt = uploaded,
        }]);
        Assert.Equal("Adamantoise", book.QuoteListings(Camise, 4, "North-America", DateTimeOffset.UtcNow).World);

        book.Observe(board.ItemId, board.World, board.Listings, DateTimeOffset.UtcNow);

        Assert.Equal("Midgardsormr", book.QuoteListings(Camise, 4, "North-America", DateTimeOffset.UtcNow).World);
    }

    [Fact]
    public void A_search_the_board_ignores_after_a_purchase_is_sent_again()
    {
        var t = Run("search-ignored");

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Camise));
        Assert.Equal(3, t.Buys.Count);
        Assert.Null(Assert.Single(t.Run.Report!).Problem);

        // One search went unanswered and was sent again.
        Assert.Equal(4, t.Sim.Actions.Count(a => a.What == "search"));
    }

    [Fact]
    public void A_board_that_never_answers_says_no_listings_after_asking_again()
    {
        var t = Run("search-never-answered");

        Assert.Empty(t.Buys);
        Assert.Equal("no listings on Adamantoise", Assert.Single(t.Run.Report!).Problem);
        Assert.Equal(3, t.Sim.Actions.Count(a => a.What == "search"));

        // A board that didn't answer isn't remembered as empty.
        Assert.Empty(t.Host.Boards);
    }

    [Fact]
    public void A_listing_someone_else_bought_first_costs_nothing_and_is_reported()
    {
        var t = Run("listing-gone");

        Assert.Single(t.Buys);
        Assert.Equal(1_000_000u, t.Sim.Gil);
        Assert.Equal(0, t.Sim.Held(Camise));
        var line = Assert.Single(t.Run.Report!);
        Assert.Equal(0, line.Bought);
        Assert.Equal("a purchase didn't go through (someone may have bought it first)", line.Problem);
    }

    [Fact]
    public void Too_little_gil_above_the_amount_to_keep_refuses_to_start()
    {
        var t = Run("insufficient-gil");

        Assert.False(t.Run.Running);
        Assert.Null(t.Run.Report);
        Assert.Equal(["load"], t.Sim.Actions.Select(a => a.What));
        Assert.Contains(t.Sim.Chat, c => c.Contains("keep at least 100,000", StringComparison.Ordinal));
    }

    [Fact]
    public void Full_bags_stop_the_run_before_it_buys()
    {
        var t = Run("full-bags");

        Assert.False(t.Run.Running);
        Assert.Empty(t.Buys);
        Assert.Equal(1_000_000u, t.Sim.Gil);
        Assert.Equal("your inventory is full.", Assert.Single(t.Run.Report!).Problem);
    }

    [Fact]
    public void A_purchase_the_game_refuses_buys_nothing()
    {
        var t = Run("purchase-refused");

        Assert.Equal(1_000_000u, t.Sim.Gil);
        Assert.Equal("the game refused the purchase", Assert.Single(t.Run.Report!).Problem);
    }

    [Fact]
    public void An_uncertain_purchase_holds_the_run_until_the_player_answers()
    {
        var t = Run("purchase-uncertain");

        Assert.True(t.Run.Running);
        Assert.True(t.Run.Paused);
        Assert.Single(t.Run.Unresolved);
        Assert.Single(t.Buys);
        Assert.Contains(t.Sim.Chat, c => c.Contains("can't tell whether Hempen Camise was bought", StringComparison.Ordinal));

        // Resume without answering: still nothing more is bought.
        t.Run.Resume();
        t.Advance(30_000);
        Assert.Single(t.Buys);
    }

    [Fact]
    public void Another_characters_run_leaves_a_question_open_for_the_first_one()
    {
        var t = Run("purchase-uncertain");
        t.Run.Stop();
        var asked = Assert.Single(t.Run.Unresolved);
        Assert.Contains(t.Sim.Chat, c => c.StartsWith("1 purchase is in doubt and not counted yet", StringComparison.Ordinal));

        // Another character logs in and shops.
        t.Run.Unload("you logged out");
        t.Sim.Load(Scenario("other-character"));
        t.Advance(1_000);
        Assert.Empty(t.Run.Unresolved);
        t.Run.Start(Plan("Adamantoise"), cap: 10, goHome: true, keepAtLeast: 100_000);
        t.AdvanceUntil(() => !t.Run.Running, 600_000);
        Assert.Equal(3, t.Sim.Held(Camise));

        // The first is back: the question is there, and no run starts before it is answered.
        t.Run.Unload("you logged out");
        t.Sim.Load(Scenario("purchase-uncertain"));
        t.Advance(1_000);
        Assert.Same(asked, Assert.Single(t.Run.Unresolved));
        t.Run.Start(Plan("Adamantoise"), cap: 10, goHome: true, keepAtLeast: 100_000);
        Assert.False(t.Run.Running);
        t.Run.Resolve(asked, bought: true);
        Assert.Contains(t.Sim.Chat, c => c.StartsWith("Hempen Camise counts as bought now (3 for", StringComparison.Ordinal));
        Assert.Equal([3, 3], t.Host.Data.ShoppingHistory.Select(r => r.Bought));
    }

    [Fact]
    public void The_gil_spent_counts_purchases_on_the_line_still_being_bought()
    {
        // Live Dev run, 2026-12-18: the run window showed 0 gil spent while the first line was part bought.
        var t = Begin("success");
        var start = t.Sim.Gil;
        t.AdvanceUntil(() => t.Run.Results.Count == 0 && t.Run.SpentThisRun > 0);

        Assert.True(t.Run.Running);
        Assert.Empty(t.Run.Results); // The line isn't finished, so it isn't in the results yet.
        Assert.Equal(start - t.Sim.Gil, t.Run.SpentThisRun);

        t.AdvanceUntil(() => !t.Run.Running, 600_000);
        Assert.Equal(start - t.Sim.Gil, t.Run.Report!.Sum(r => r.Spent));
    }

    [Fact]
    public void A_purchase_that_lands_after_the_next_one_is_not_bought_again_on_another_world()
    {
        // The first item's purchase times out, a second item is bought, the first lands, and the run is on its way to
        // another world for it.
        const uint Ingot = 5057;
        var trial = new Trial();
        trial.Sim.Load(Scenario("purchase-lands-after-next"));
        trial.Run = new ShoppingRun(null!, trial.Sim, trial.Host, new ShoppingAutomation(true));
        var plan = new ShoppingRun.RunPlan(
            new Dictionary<uint, IReadOnlyList<WorldPrice>> { [Camise] = [new() { World = "Adamantoise", Price = 100 }, new() { World = "Midgardsormr", Price = 100 }] },
            new ShoppingRoute<ShoppingRun.Merchant>([], []),
            [new MarketStop("Adamantoise", "Aether", [new MarketNeed(Camise, "Hempen Camise", 3, 100, "Adamantoise"), new MarketNeed(Ingot, "Iron Ingot", 3, 100, "Adamantoise")])],
            [],
            false,
            [],
            [],
            630);
        trial.Run.Start(plan, cap: 10, goHome: true, keepAtLeast: 100_000);
        trial.AdvanceUntil(() => !trial.Run.Running || trial.Run.Paused, 600_000);

        Assert.False(trial.Run.Running);
        Assert.Equal((3, 3), (trial.Sim.Held(Camise), trial.Sim.Held(Ingot)));
        Assert.Equal(["3x 2997 at 99 on Adamantoise: Slow", "3x 5057 at 99 on Adamantoise: Taken"], trial.Buys);

        // It landed on the way there. Its gil isn't a teleport fee, before the answer or after it.
        Assert.Equal(0, trial.Run.LastRecord!.TeleportFees);
        Assert.StartsWith("Shopping run stopped before Hempen Camise: ", Assert.Single(trial.Sim.Chat, c => c.StartsWith("Shopping run stopped", StringComparison.Ordinal)), StringComparison.Ordinal);
        trial.Run.Resolve(Assert.Single(trial.Run.Unresolved), bought: true);
        Assert.Equal((6, 1_000_000L - trial.Sim.Gil, (long?)0), (trial.Run.LastRecord!.Bought, trial.Run.LastRecord.Spent, trial.Run.LastRecord.TeleportFees));
        Assert.Equal((6, 1_000_000L - trial.Sim.Gil), (trial.Run.Report!.Sum(r => r.Bought), trial.Run.Report!.Sum(r => r.Spent)));
    }

    [Fact]
    public void A_slow_purchase_is_never_bought_twice()
    {
        var t = Run("purchase-slow");

        // The run gave up waiting after 8 seconds and moved on; the pieces land afterwards.
        Assert.False(t.Run.Running);
        Assert.Single(t.Buys);
        t.Advance(20_000);
        Assert.Equal(3, t.Sim.Held(Camise));
        Assert.Single(t.Buys);
    }

    [Fact]
    public void A_slow_purchase_that_lands_after_the_run_ends_is_counted_in_the_report()
    {
        // Phase 3c finding, fixed: the run watches the bags for a minute after it ends.
        var t = Run("purchase-slow");
        Assert.Equal(0, Assert.Single(t.Run.Report!).Bought);

        t.Advance(20_000);

        Assert.Equal(3, t.Sim.Held(Camise));
        var line = Assert.Single(t.Run.Report!);
        Assert.Equal(3, line.Bought);
        Assert.Null(line.Problem);
        Assert.Contains(t.Sim.Chat, c => c.Contains("arrived after the run had finished", StringComparison.Ordinal));
        Assert.Single(t.Buys);
    }

    [Fact]
    public void A_purchase_landing_after_the_watch_ends_is_left_alone()
    {
        var t = Run("purchase-slow");
        t.Wait(70_000); // The minute's watch is over before anything is looked at again.
        t.Advance(1_000);

        Assert.Equal(3, t.Sim.Held(Camise));
        Assert.Equal(0, Assert.Single(t.Run.Report!).Bought);
    }

    [Theory]
    [InlineData("travel-same-dc", "Midgardsormr")]
    [InlineData("travel-other-dc", "Famfrit")]
    public void Travel_buys_on_the_other_world_and_goes_home(string scenario, string world)
    {
        var t = Run(scenario, world);

        Assert.False(t.Run.Running);
        Assert.Equal("Adamantoise", t.Sim.CurrentWorld);
        Assert.Equal(3, t.Sim.Held(Camise));
        Assert.Equal([$"3x 2997 at 99 on {world}: Taken"], t.Buys);
        Assert.Equal([$"{world}: Arrive", "Adamantoise: Arrive"], t.Sim.Actions.Where(a => a.What == "world").Select(a => a.Detail));
        Assert.Contains(world, t.Run.LastRecord!.Worlds);
    }

    [Fact]
    public void A_trip_lifestream_refuses_skips_the_world()
    {
        var t = Run("travel-refused", "Midgardsormr");

        Assert.Empty(t.Buys);
        Assert.Equal("Adamantoise", t.Sim.CurrentWorld);
        Assert.StartsWith("Lifestream couldn't go to Midgardsormr", Assert.Single(t.Run.Report!).Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_cancelled_trip_is_retried_and_then_arrives()
    {
        var t = Run("travel-stall", "Midgardsormr");

        Assert.Equal(["Midgardsormr: Stall", "Midgardsormr: Arrive", "Adamantoise: Arrive"], t.Sim.Actions.Where(a => a.What == "world").Select(a => a.Detail));
        Assert.Equal(3, t.Sim.Held(Camise));
    }

    [Fact]
    public void A_trip_that_never_goes_through_is_given_up_after_three_retries()
    {
        var t = Run("travel-stall-forever", "Midgardsormr");

        Assert.Equal(4, t.Sim.Actions.Count(a => a is { What: "world", Detail: "Midgardsormr: Stall" }));
        Assert.Empty(t.Buys);
        Assert.Equal("the trip to Midgardsormr was interrupted 4 times.", Assert.Single(t.Run.Report!).Problem);

        // Finding F6: a world it never reached isn't listed as visited.
        Assert.DoesNotContain("Midgardsormr", t.Run.LastRecord!.Worlds);
    }

    [Fact]
    public void A_congested_world_is_skipped_and_remembered()
    {
        var t = Run("travel-congested", "Midgardsormr");

        Assert.Empty(t.Buys);
        Assert.Contains(t.Sim.Actions, a => a.What == "abort travel");
        Assert.Equal(["Midgardsormr"], t.Host.Congested);
        Assert.Equal("Midgardsormr is congested and isn't letting visitors in right now.", Assert.Single(t.Run.Report!).Problem);
    }

    [Fact]
    public void Landing_on_the_wrong_world_never_buys_there()
    {
        var t = Run("travel-wrong-world", "Midgardsormr");

        // Jenova lists the item at 1 gil; the run must not buy on a world it didn't plan.
        Assert.Empty(t.Buys);
        Assert.DoesNotContain(t.Sim.Actions, a => a.What is "search" or "interact");
        Assert.Equal("Adamantoise", t.Sim.CurrentWorld);
        // Finding F7: it says where it landed instead of calling it an interruption.
        Assert.Equal("the trip to Midgardsormr kept landing on Jenova instead (4 tries).", Assert.Single(t.Run.Report!).Problem);
        Assert.DoesNotContain("Jenova", t.Run.LastRecord!.Worlds);
    }

    [Fact]
    public void Starting_away_from_limsa_teleports_there_first()
    {
        var t = Run("start-away");

        Assert.Equal("teleport", t.Sim.Actions[1].What);
        Assert.Equal(3, t.Sim.Held(Camise));
    }

    [Fact]
    public void A_teleport_that_starts_late_is_not_sent_twice()
    {
        var t = Run("teleport-lag");

        Assert.Single(t.Sim.Actions, a => a.What == "teleport");
        Assert.Equal(3, t.Sim.Held(Camise));
    }

    [Fact]
    public void Combat_holds_the_run_before_it_buys()
    {
        var t = Run("combat");

        Assert.True(t.Run.Running);
        Assert.True(t.Run.Paused);
        Assert.Empty(t.Buys);
        Assert.Contains(t.Sim.Chat, c => c.Contains("you are in combat", StringComparison.Ordinal));
    }

    [Fact]
    public void Stopping_while_walking_stops_the_walk_and_buys_nothing()
    {
        var t = Begin("success");
        t.AdvanceUntil(() => t.Sim.NavMoving);
        Assert.True(t.Sim.NavMoving);

        t.Run.Stop();

        Assert.False(t.Run.Running);
        Assert.False(t.Sim.NavMoving);
        t.Advance(30_000);
        Assert.Empty(t.Buys);
        Assert.Equal("you stopped the run", Assert.Single(t.Run.Report!).Problem);
    }

    [Fact]
    public void Stopping_while_travelling_buys_nothing_on_arrival()
    {
        var t = Begin("travel-same-dc", "Midgardsormr");
        t.AdvanceUntil(() => t.Sim.TravelBusy);
        Assert.True(t.Sim.TravelBusy);

        t.Run.Stop();
        t.Advance(60_000);

        Assert.False(t.Run.Running);
        Assert.Empty(t.Buys);
        Assert.DoesNotContain(t.Sim.Actions, a => a.What is "interact" or "search");
    }

    [Fact]
    public void An_unload_mid_purchase_is_recovered_from_the_ledger_on_restart()
    {
        var t = Begin("purchase-slow");
        t.AdvanceUntil(() => t.Buys.Count > 0);
        t.Run.Unload("the plugin unloaded");
        t.Run.Dispose();

        // The pieces land while the plugin is away; the next start reads them from the ledger.
        t.Wait(20_000);
        var again = new ShoppingRun(null!, t.Sim, t.Host, new ShoppingAutomation(true));
        again.Tick();

        Assert.Null(again.LastFailure);
        Assert.False(again.Running);
        var line = Assert.Single(again.Report!);
        Assert.Equal((3, 312L), (line.Bought, line.Spent));
        Assert.Single(t.Buys);
    }

    [Fact]
    public void A_purchase_left_in_doubt_by_an_unload_blocks_the_next_run()
    {
        var t = Begin("purchase-uncertain");
        t.AdvanceUntil(() => t.Buys.Count > 0);
        t.Run.Unload("the plugin unloaded");
        t.Run.Dispose();
        t.Wait(5_000);

        var again = new ShoppingRun(null!, t.Sim, t.Host, new ShoppingAutomation(true));
        again.Tick();
        again.Start(Plan("Adamantoise"), cap: 10, goHome: true, keepAtLeast: 100_000);
        t.Advance(30_000, again);

        Assert.False(again.Running);
        Assert.Single(t.Buys);
        Assert.Contains(t.Sim.Chat, c => c.StartsWith("An earlier shopping run left a purchase in doubt", StringComparison.Ordinal));
    }

    [Fact]
    public void A_purchase_that_landed_just_before_Stop_is_in_the_record()
    {
        var t = Begin("success");
        t.AdvanceUntil(() => t.Buys.Count == 1);
        Assert.Equal(1, t.Sim.Held(Camise)); // Landed at once in this scenario.
        t.Run.Stop();
        t.Advance(70_000);
        var spent = 1_000_000 - t.Sim.Gil;
        var record = t.Run.LastRecord!;
        Assert.True((record.Bought, record.Spent) == (1, spent), $"ledger {t.Host.Data.ActiveRun!.Confirmed} gil confirmed, purse {spent} gil lighter, record {record.Bought} pieces and {record.Spent} gil");
    }

    [Fact]
    public void Combat_right_after_a_purchase_stops_the_run_and_the_report_has_the_piece()
    {
        var t = Run("combat-after-purchase");

        Assert.False(t.Run.Running);
        Assert.Single(t.Buys);
        Assert.Equal(1, t.Sim.Held(Camise));
        var line = Assert.Single(t.Run.Report!);
        Assert.Equal((3, 1, 1_000_000L - t.Sim.Gil), (line.Wanted, line.Bought, line.Spent));
        Assert.Equal((1, line.Spent), (t.Run.LastRecord!.Bought, t.Run.LastRecord.Spent));
        Assert.Equal(2, Assert.Single(t.Run.LastRecord.Unresolved()).Quantity);
    }

    [Fact]
    public void A_scenario_starts_with_only_its_own_bags()
    {
        var trial = new Trial();
        trial.Sim.Load(Scenario("already-own"));
        Assert.Equal(1, trial.Sim.Held(Camise));
        Assert.Equal(new Dictionary<uint, int> { [Camise] = 1 }, trial.Sim.HeldItems());

        trial.Sim.Load(Scenario("success"));
        Assert.Empty(trial.Sim.HeldItems());
    }

    [Fact]
    public void While_a_scenario_is_loaded_the_store_remembers_only_the_simulated_bags_and_gets_the_real_ones_back_after()
    {
        var real = new FurnishingStock { Key = "bags:1", Place = StockPlace.Bags, CharacterId = 1, Items = new() { [Camise] = 1 } };
        var retainer = new FurnishingStock { Key = "retainer:9", Place = StockPlace.Retainer, CharacterId = 1, Items = new() { [Camise] = 5 } };
        var stocks = new List<FurnishingStock> { real, retainer };
        ShoppingSimulation.ReadFolder(Path.Combine(AppContext.BaseDirectory, "Scenarios"));
        try
        {
            ShoppingSimulation.Use("success", running: false);
            ShoppingSimulation.IsolateStocks(stocks, 1);
            var only = Assert.Single(stocks);
            Assert.Equal(ShoppingSimulation.StockKey, only.Key);
            Assert.Equal(0, FurnishingInventory.Totals(stocks).GetValueOrDefault(Camise));

            // Switching scenario keeps the real stocks set aside and shows the new scenario's bags.
            ShoppingSimulation.Use("already-own", running: false);
            ShoppingSimulation.IsolateStocks(stocks, 1);
            Assert.Equal(1, FurnishingInventory.Totals(stocks)[Camise]);
            Assert.Single(stocks);
        }
        finally
        {
            ShoppingSimulation.Use("off", running: false);
            ShoppingSimulation.IsolateStocks(stocks, 1);
        }

        Assert.Equal([real, retainer], stocks);
        Assert.Equal(6, FurnishingInventory.Totals(stocks)[Camise]);
    }

    [Fact]
    public void A_piece_that_waits_for_review_is_not_bought_until_the_player_says_it_is_gone()
    {
        // The project needs 3. A retainer may still have one, so only the other two are missing.
        var stocks = StocksOf("pieces-to-review");
        var retainer = Assert.Single(stocks, s => s.Place == StockPlace.Retainer);
        Assert.All(stocks, s => Assert.True(ShoppingSimulation.IsSimulated(s)));
        var needed = Needed();
        Assert.Equal((1, 2), (needed.ToReview, needed.Missing));

        var t = Run("pieces-to-review", wanted: needed.Missing);
        Assert.Equal(["2x 2997 at 99 on Adamantoise: Taken"], t.Buys);
        var line = Assert.Single(t.Run.Report!);
        Assert.Equal((2, 2, (string?)null), (line.Wanted, line.Bought, line.Problem));

        // With those two in the bags there's nothing left to buy, but the question stays.
        stocks.Single(s => s.Place == StockPlace.Bags).Items = t.Sim.HeldItems();
        needed = Needed();
        Assert.Equal((1, 0, 2), (needed.ToReview, needed.Missing, needed.At(ProjectStep.Ready)));

        // "I have it" counts the piece, to collect from the retainer. "I don't" makes it one to buy.
        var takeBack = FurnishingInventory.Vouch(retainer, Camise);
        needed = Needed();
        Assert.Equal((0, 0, 1), (needed.ToReview, needed.Missing, needed.ToRetrieve));
        takeBack();
        FurnishingInventory.Forget(retainer, Camise);
        needed = Needed();
        Assert.Equal((0, 1, 0), (needed.ToReview, needed.Missing, needed.ToRetrieve));

        ItemAvailability Needed() => Availability.For(Camise, 3, stocks, 1, Guid.NewGuid(), null, [], new AvailabilityOptions { SureSince = DateTimeOffset.UtcNow - FurnishingInventory.SeenLately });
    }

    [Fact]
    public void Pieces_kept_for_one_project_of_a_trip_are_bought_for_the_other_only_when_the_player_wants_more()
    {
        var stocks = StocksOf("two-projects");
        var first = Guid.NewGuid();
        DecorReservation[] kept = [new() { ProjectId = first, ItemId = Camise, Count = 2 }];
        var theirs = Availability.For(Camise, 2, stocks, 1, first, null, kept, new AvailabilityOptions());
        Assert.Equal((2, 0), (theirs.Counted, theirs.Missing));

        // The second project needs 3. One is left in the bags, and it asks about the two that are kept for the first.
        var needed = Needed(more: false);
        Assert.Equal((1, 2, 0), (needed.Counted, needed.ToReview, needed.Missing));

        // "Get more" leaves those where they are.
        needed = Needed(more: true);
        Assert.Equal((1, 0, 2), (needed.Counted, needed.ToReview, needed.Missing));
        var t = Run("two-projects", wanted: needed.Missing);
        Assert.Equal(["2x 2997 at 99 on Adamantoise: Taken"], t.Buys);
        Assert.Equal(5, t.Sim.HeldItems()[Camise]);

        ItemAvailability Needed(bool more) => Availability.For(Camise, 3, stocks, 1, Guid.NewGuid(), null, kept, new AvailabilityOptions { GetsOwn = more }, before: [new UsedPieces(first, theirs.Used)]);
    }

    [Fact]
    public void A_trip_buys_only_the_amount_the_player_typed_and_the_rest_waits_for_the_next()
    {
        // The project needs 5 and one is in the bags.
        var stocks = StocksOf("fewer-this-trip");
        var line = new WishlistItem { ItemId = Camise, Quantity = 5 };
        Assert.Equal(4, Needed().Missing);
        Assert.False(BuyAmounts.Set(line, 2, all: 4, most: 99, ownList: false, Needed()));

        var t = Run("fewer-this-trip", wanted: TripAmount.Of(line, Needed())!.Value);
        Assert.Equal(["2x 2997 at 99 on Adamantoise: Taken"], t.Buys);
        Assert.Null(Assert.Single(t.Run.Report!).Problem);

        // One of the two would leave one for this trip. With both in the bags it's over, and the project still needs two.
        Assert.Equal(1, TripAmount.Of(line, Needed(bags: 2)));
        var held = t.Sim.HeldItems()[Camise];
        Assert.Equal(3, held);
        Assert.True(TripAmount.Settle([line], _ => Needed(held)));
        Assert.Equal((5, null, 2), (line.Quantity, line.ThisTrip, Needed(held).Missing));

        ItemAvailability Needed(int bags = 1)
        {
            stocks.Single(s => s.Place == StockPlace.Bags).Items = new() { [Camise] = bags };
            return Availability.For(Camise, line.Quantity, stocks, 1, Guid.NewGuid(), null, [], new AvailabilityOptions());
        }
    }

    /// <summary>Gets what the planner counts while a scenario is loaded.</summary>
    private static List<FurnishingStock> StocksOf(string scenario)
    {
        List<FurnishingStock> remembered = [], stocks;
        ShoppingSimulation.ReadFolder(Path.Combine(AppContext.BaseDirectory, "Scenarios"));
        try
        {
            ShoppingSimulation.Use(scenario, running: false);
            ShoppingSimulation.IsolateStocks(remembered, 1);
            stocks = [.. remembered];
        }
        finally
        {
            ShoppingSimulation.Use("off", running: false);
            ShoppingSimulation.IsolateStocks(remembered, 1);
        }

        Assert.Empty(remembered);
        return stocks;
    }

    [Fact]
    public void A_loaded_scenario_answers_the_planners_price_lookup_and_travel_question_then_puts_them_back()
    {
        var url = "https://universalis.app/api/v2/" + UniversalisMarket.ListingsPath("North-America", [Camise], PriceService.RegionListings);
        var fixture = new EstateKeeper.QA.SimulatedResponse(200, "{\"itemID\":2997,\"listings\":[]}");
        EstateKeeper.QA.SimulatedNetwork.Handler.Script("GET", url, fixture);
        ShoppingSimulation.ReadFolder(Path.Combine(AppContext.BaseDirectory, "Scenarios"));
        try
        {
            Assert.False(ShoppingRun.CanChangeWorld);
            ShoppingSimulation.Use("travel-same-dc", running: false);
            Assert.True(ShoppingRun.CanChangeWorld);
            Assert.True(ShoppingRun.CanWalk);
            var answer = EstateKeeper.QA.SimulatedNetwork.Handler.Scripted("GET", url);
            Assert.NotNull(answer);
            var market = UniversalisMarket.ParseListings(answer.Body, "North-America", DateTimeOffset.UtcNow, _ => null)[Camise];
            var listing = Assert.Single(market.Listings);
            Assert.Equal("Midgardsormr", listing.World);
            Assert.Equal(3, listing.Quantity);
            Assert.Equal(99, listing.Unit);

            // The planner asks for every list's items at once; the ones the scenario doesn't name have no listings.
            var together = "https://universalis.app/api/v2/" + UniversalisMarket.ListingsPath("North-America", [5057, Camise], PriceService.RegionListings);
            var many = EstateKeeper.QA.SimulatedNetwork.Handler.Fallback?.Invoke(together);
            Assert.NotNull(many);
            var markets = UniversalisMarket.ParseListings(many.Body, "North-America", DateTimeOffset.UtcNow, _ => null);
            Assert.Equal(99, Assert.Single(markets[Camise].Listings).Unit);
            Assert.Empty(markets[5057].Listings);
            Assert.Null(EstateKeeper.QA.SimulatedNetwork.Handler.Fallback?.Invoke(together.Replace("North-America", "Europe", StringComparison.Ordinal)));
        }
        finally
        {
            ShoppingSimulation.Use("off", running: false);
        }

        Assert.Null(EstateKeeper.QA.SimulatedNetwork.Handler.Fallback);
        Assert.Same(fixture, EstateKeeper.QA.SimulatedNetwork.Handler.Scripted("GET", url));
        Assert.False(ShoppingRun.CanChangeWorld);
        Assert.False(ShoppingRun.CanWalk);
        EstateKeeper.QA.SimulatedNetwork.Handler.Unscript("GET", url);
    }

    [Fact]
    public void A_home_world_behind_many_cheaper_listings_is_found_by_asking_for_it_and_bought_at()
    {
        static ItemMarket Ask(string scope, int limit)
        {
            var url = "https://universalis.app/api/v2/" + UniversalisMarket.ListingsPath(scope, [Camise], limit);
            var answer = EstateKeeper.QA.SimulatedNetwork.Handler.Scripted("GET", url) ?? EstateKeeper.QA.SimulatedNetwork.Handler.Fallback?.Invoke(url);
            return UniversalisMarket.ParseListings(answer!.Body, scope, DateTimeOffset.UtcNow, _ => null, limit)[Camise];
        }

        ShoppingSimulation.ReadFolder(Path.Combine(AppContext.BaseDirectory, "Scenarios"));
        try
        {
            ShoppingSimulation.Use("home-behind-cheaper-worlds", running: false);
            var region = Ask("North-America", PriceService.RegionListings);
            Assert.True(region.Misses("Adamantoise"));
            Assert.DoesNotContain(region.Listings, l => l.World == "Adamantoise");

            var home = Ask("Adamantoise", PriceService.PartListings);
            Assert.False(home.Cut);
            var whole = region.With(home, w => w == "Adamantoise");
            Assert.False(whole.Misses("Adamantoise"));
            Assert.Equal(99, Assert.Single(whole.Listings, l => l.World == "Adamantoise").Unit);
            Assert.Equal(70, Ask("Aether", PriceService.PartListings).Listings.Count(l => l.World == "Midgardsormr"));
        }
        finally
        {
            ShoppingSimulation.Use("off", running: false);
        }

        var t = Run("home-behind-cheaper-worlds");
        Assert.Equal(3, t.Sim.Held(Camise));
        Assert.Equal(["3x 2997 at 99 on Adamantoise: Taken"], t.Buys);
    }

    [Fact]
    public void With_no_scenario_loaded_the_qa_run_is_off_and_touches_nothing()
    {
        Assert.Null(ShoppingSimulation.Game.Scenario);
        Assert.False(ShoppingSimulation.Active);
        Assert.False(Features.AutomaticShopping);
        Assert.False(ShoppingSimulation.Game.IsLoggedIn);
    }

    [Fact]
    public void The_qa_build_has_no_code_that_acts_in_the_game()
    {
        var plugin = typeof(Plugin).Assembly;
        Assert.Equal("EstateKeeperQA", plugin.GetName().Name);
        Assert.Null(plugin.GetType("EstateKeeper.Shopping.GameShopping"));
        Assert.NotNull(plugin.GetType("EstateKeeper.Qa.SimulatedShopping"));
    }

    [Fact]
    public void A_teleport_costs_its_fee_on_top_of_the_purchases()
    {
        var trial = new Trial();
        trial.Sim.Load(Scenario("fees-to-market"));
        trial.Run = new ShoppingRun(null!, trial.Sim, trial.Host, new ShoppingAutomation(true));
        Assert.Equal(new TeleportFees(1, 70), trial.Run.FeesFor(Plan("Adamantoise")));

        trial.Run.Start(Plan("Adamantoise"), cap: 10, goHome: true, keepAtLeast: 100_000);
        trial.AdvanceUntil(() => !trial.Run.Running || trial.Run.Paused, 600_000);

        var line = Assert.Single(trial.Run.Report!);
        Assert.Equal((3, (string?)null), (line.Bought, line.Problem));
        Assert.Equal(1_000_000u - 70u - (uint)line.Spent, trial.Sim.Gil);
        Assert.Equal((line.Spent, (long?)70), (trial.Run.LastRecord!.Spent, trial.Run.LastRecord.TeleportFees));
    }

    [Theory]
    [InlineData("fees-same-city", 1, 215)]
    [InlineData("fees-beside-aetheryte", 0, 0)]
    public void The_fee_depends_on_how_near_the_aetheryte_is(string scenario, int trips, long gil)
    {
        var trial = new Trial();
        trial.Sim.Load(Scenario(scenario));
        trial.Run = new ShoppingRun(null!, trial.Sim, trial.Host, new ShoppingAutomation(true));
        var sold = Assert.Single(trial.Sim.Scenario!.Merchants);
        var vendor = new ItemSources.Vendor(sold.Name, "City", trial.Sim.MerchantTerritory, 0, sold.X, sold.Z, "simulated", sold.NpcId, sold.Y);
        var plan = Plan("Adamantoise") with
        {
            Market = [],
            Merchants = new ShoppingRoute<ShoppingRun.Merchant>([new ShoppingStop<ShoppingRun.Merchant>(new ShoppingRun.Merchant(vendor, sold.ShopId), [])], []),
        };

        Assert.Equal(new TeleportFees(trips, gil), trial.Run.FeesFor(plan));
    }

    private static ShoppingRun.RunPlan Plan(string world, int wanted = 3) => new(
        new Dictionary<uint, IReadOnlyList<WorldPrice>>(),
        new ShoppingRoute<ShoppingRun.Merchant>([], []),
        [new MarketStop(world, world == "Famfrit" ? "Primal" : "Aether", [new MarketNeed(Camise, "Hempen Camise", wanted, 100, world)])],
        [],
        false,
        [],
        [],
        MarketListing.TaxOn(wanted * 100) + (wanted * 100));

    private static ShoppingScenario Scenario(string name) =>
        ShoppingScenario.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scenarios", name + ShoppingScenario.FileSuffix)));

    private static Trial Begin(string scenario, string world = "Adamantoise", int wanted = 3)
    {
        var trial = new Trial();
        trial.Sim.Load(ShoppingScenario.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scenarios", scenario + ShoppingScenario.FileSuffix))));
        trial.Run = new ShoppingRun(null!, trial.Sim, trial.Host, new ShoppingAutomation(true));
        trial.Run.Start(Plan(world, wanted), cap: 10, goHome: true, keepAtLeast: 100_000);
        return trial;
    }

    private static Trial Run(string scenario, string world = "Adamantoise", int wanted = 3)
    {
        var trial = Begin(scenario, world, wanted);
        trial.AdvanceUntil(() => !trial.Run.Running || trial.Run.Paused, 600_000);
        return trial;
    }

    private sealed class Trial
    {
        private long now = Start;

        public Trial()
        {
            Sim = new SimulatedShopping(() => now, (_, _) => { });
        }

        public SimulatedShopping Sim { get; }

        public FakeHost Host { get; } = new();

        public ShoppingRun Run { get; set; } = null!;

        public List<string> Buys => [.. Sim.Actions.Where(a => a.What == "buy").Select(a => a.Detail)];

        public void Advance(long ms, ShoppingRun? run = null)
        {
            for (var end = now + ms; now < end;)
            {
                now += 250;
                (run ?? Run).Tick();
            }
        }

        /// <summary>Lets time pass with no run ticking, as while the plugin is unloaded.</summary>
        public void Wait(long ms) => now += ms;

        public void AdvanceUntil(Func<bool> done, long limitMs = 120_000)
        {
            for (var end = now + limitMs; now < end && !done();)
            {
                now += 250;
                Run.Tick();
            }
        }
    }
}
#endif
