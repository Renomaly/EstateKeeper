#if QA_BUILD
using System.Numerics;
using System.Reflection;
using Dalamud.Plugin.Services;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Qa;

namespace EstateKeeper.Run.Tests;

/// <summary>
/// The real shopping run buying from merchants in the QA build's simulated game (general shopping step 2,
/// 2026-12-18): greetings, one or two menus, a menu the run can't read, large amounts, full bags and refusals.
/// Simulated results: they show what the run does with the merchant each scenario describes, not that every
/// merchant in the game behaves that way.
/// </summary>
public sealed class MerchantRunTests
{
    private const uint Ingot = 5530;
    private const uint Rivets = 5594;
    private const uint Nails = 5057;
    private const uint Camise = 2997;
    private const long Start = 10_000_000;

    static MerchantRunTests()
    {
        typeof(Plugin).GetProperty("Log", BindingFlags.Static | BindingFlags.NonPublic)!
            .SetValue(null, DispatchProxy.Create<IPluginLog, ShoppingRunTests.SilentLog>());
    }

    [Fact]
    public void A_shop_that_opens_at_once_is_bought_from()
    {
        var t = Run("merchant-direct", (Ingot, 3), (Rivets, 2));

        Assert.False(t.Run.Running);
        Assert.Equal((3, 2), (t.Sim.Held(Ingot), t.Sim.Held(Rivets)));
        Assert.Equal(1_000_000u - (3 * 14) - (2 * 9), t.Sim.Gil);
        Assert.Equal(["3x 5530 at 14 from Material Supplier: Taken", "2x 5594 at 9 from Material Supplier: Taken"], t.Buys);
        Assert.All(t.Run.Report!, l => Assert.Null(l.Problem));
    }

    [Fact]
    public void A_greeting_is_clicked_through_and_the_shop_line_picked()
    {
        var t = Run("merchant-greeting-menu", (Ingot, 3));

        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Contains(t.Sim.Actions, a => a is { What: "talk" });
        Assert.Equal(["Material Supplier: Purchase Items"], t.Menus);
    }

    [Fact]
    public void Two_menus_in_a_row_are_both_picked()
    {
        var t = Run("merchant-two-menus", (Ingot, 3));

        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Equal(["Material Supplier: Purchase Items", "Material Supplier: Purchase Materials"], t.Menus);
    }

    [Fact]
    public void A_menu_with_no_known_line_is_left_to_the_player_and_nothing_is_bought()
    {
        var t = Run("merchant-menu-unknown", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Empty(t.Buys);
        Assert.Empty(t.Menus);
        Assert.Contains(t.Sim.Chat, c => c.StartsWith("Pick the shop in Material Supplier's menu", StringComparison.Ordinal));
        Assert.Equal("Material Supplier's shop didn't open.", Assert.Single(t.Run.Report!).Problem);
    }

    [Fact]
    public void A_large_amount_is_bought_a_stack_at_a_time()
    {
        var t = Run("merchant-large-quantity", (Ingot, 250));

        Assert.Equal(250, t.Sim.Held(Ingot));
        Assert.Equal(
            ["99x 5530 at 14 from Material Supplier: Taken", "99x 5530 at 14 from Material Supplier: Taken", "52x 5530 at 14 from Material Supplier: Taken"],
            t.Buys);
        var line = Assert.Single(t.Run.Report!);
        Assert.Equal((250, 250, 250L * 14), (line.Wanted, line.Bought, line.Spent));
    }

    [Fact]
    public void Two_merchants_and_the_market_board_in_one_run()
    {
        var t = Run("merchant-and-market", [(Ingot, 2), (Nails, 1)], market: true);

        Assert.False(t.Run.Running);
        Assert.Equal((2, 1, 3), (t.Sim.Held(Ingot), t.Sim.Held(Nails), t.Sim.Held(Camise)));
        Assert.Equal(["2x 5530 at 14 from Material Supplier: Taken", "1x 5057 at 120 from Ironworks Vendor: Taken"], t.Buys);
        Assert.Contains(t.Sim.Actions, a => a is { What: "buy", Detail: "3x 2997 at 99 on Adamantoise: Taken" });
    }

    [Theory]
    [InlineData(RouteStrategy.Balanced)]
    [InlineData(RouteStrategy.Fastest)]
    public void A_merchant_is_used_instead_of_a_transfer_that_saves_a_few_gil(RouteStrategy strategy)
    {
        // DalamudQA on PR 95: the plan transferred to another data centre to save 3 gil.
        var need = new RouteNeed(Ingot, "Item 5530", 3, [new MarketListing("Famfrit", 3, 1, false, 0, DateTimeOffset.UnixEpoch)]) { MerchantUnit = 14 };
        var route = RoutePlanner.Plan([need], strategy, new RouteOptions
        {
            CurrentWorld = "Adamantoise",
            HomeWorld = "Adamantoise",
            DataCentreOf = w => w == "Famfrit" ? "Primal" : "Aether",
        });
        Assert.Empty(route.Stops);

        var bought = Assert.Single(route.Merchant);
        var t = Run("merchant-over-transfer", (bought.ItemId, bought.Quantity));
        Assert.False(t.Run.Running);
        Assert.Equal(["3x 5530 at 14 from Material Supplier: Taken"], t.Buys);
        Assert.DoesNotContain(t.Sim.Actions, a => a.Detail.Contains("Famfrit", StringComparison.Ordinal));
    }

    [Fact]
    public void Full_bags_stop_the_run_before_it_buys_from_a_merchant()
    {
        var t = Run("merchant-full-bags", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Empty(t.Buys);
        Assert.Equal(1_000_000u, t.Sim.Gil);
        Assert.Equal("your inventory is full.", Assert.Single(t.Run.Report!).Problem);
    }

    [Fact]
    public void A_refused_merchant_purchase_buys_nothing_and_says_so()
    {
        var t = Run("merchant-refused", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Equal(0, t.Sim.Held(Ingot));
        Assert.Equal(1_000_000u, t.Sim.Gil);
        Assert.NotNull(Assert.Single(t.Run.Report!).Problem);
    }

    [Fact]
    public void Starting_away_from_limsa_teleports_then_buys_from_the_merchant()
    {
        var t = Run("merchant-start-away", (Ingot, 3));

        Assert.Equal("teleport", t.Sim.Actions[1].What);
        Assert.Equal(3, t.Sim.Held(Ingot));
    }

    [Fact]
    public void A_merchant_only_run_started_on_another_world_stays_there()
    {
        // The review says "Stays where the run ends", but the run went home (DalamudQA check of PR 91, 2026-12-23).
        var t = Run("merchant-visiting-world", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Equal("Jenova", t.Sim.CurrentWorld);
        Assert.DoesNotContain(t.Sim.Actions, a => a.What == "world");
        Assert.DoesNotContain("Home", t.Run.StopNames);
        Assert.False(t.Run.LastRecord!.ReturnedHome);
    }

    [Fact]
    public void A_run_started_on_another_world_still_goes_home_for_the_market_board_there()
    {
        var t = Run("merchant-visiting-world", [(Ingot, 3)], market: true);

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Equal("Adamantoise", t.Sim.CurrentWorld);
    }

    [Fact]
    public void A_merchant_who_isnt_at_their_spot_stops_the_run_within_seconds()
    {
        // The planner's merchant stands where the simulation has nobody (DalamudQA live check, 2026-12-18: the run
        // walked in place for 4 minutes, logging every tick, before "couldn't reach").
        var t = Run("merchant-direct", [(Ingot, 3)], market: false, npcId: 1_009_999);

        Assert.False(t.Run.Running);
        Assert.Empty(t.Buys);
        Assert.True(t.Elapsed < 60_000, $"took {t.Elapsed} ms");
        Assert.StartsWith("Material Supplier isn't where the game's data puts them", Assert.Single(t.Run.Report!).Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_merchant_whose_shop_never_opens_is_skipped_and_the_run_carries_on()
    {
        // DalamudQA real run, 2026-12-18: Syneyhil's shop never opened and the whole run stopped, leaving the next
        // merchant's line unbought with Syneyhil's reason.
        var t = Run("merchant-shop-never-opens", (Ingot, 2), (Rivets, 1), (Nails, 1));

        Assert.False(t.Run.Running);
        Assert.Equal((2, 0, 1), (t.Sim.Held(Ingot), t.Sim.Held(Rivets), t.Sim.Held(Nails)));
        Assert.Equal(["2x 5530 at 14 from Material Supplier: Taken", "1x 5057 at 120 from Ironworks Vendor: Taken"], t.Buys);
        var skipped = Assert.Single(t.Run.Report!, l => l.Problem is not null);
        Assert.Equal(("Item 5594", 0, "Fishing Supplier's shop didn't open."), (skipped.Name, skipped.Bought, skipped.Problem));
        Assert.Contains(t.Sim.Chat, c => c.StartsWith("Skipped Fishing Supplier", StringComparison.Ordinal));
        Assert.Contains(t.Sim.Chat, c => c.StartsWith("Shopping run finished: bought 3 of 4", StringComparison.Ordinal));
        Assert.DoesNotContain(t.Sim.Chat, c => c.StartsWith("Shopping run stopped", StringComparison.Ordinal));
    }

    [Fact]
    public void Lines_the_run_never_reached_say_where_it_stopped_instead_of_taking_that_stops_reason()
    {
        var t = Run(
            "merchant-and-market",
            [(Ingot, 2), (Nails, 1)],
            market: true,
            stopWhen: t => t.Sim.Actions.Any(a => a is { What: "interact", Detail: "Material Supplier" }));
        t.Run.Stop();

        var report = t.Run.Report!;
        Assert.Equal("you stopped the run", report.Single(l => l.Name == "Item 5530").Problem);
        const string later = "not reached: the run stopped at Material Supplier (you stopped the run)";
        Assert.Equal(later, report.Single(l => l.Name == "Item 5057").Problem);
        Assert.Equal(later, report.Single(l => l.Name == "Hempen Camise").Problem);
    }

    [Fact]
    public void The_run_window_is_told_where_the_run_is_what_comes_next_and_for_how_much()
    {
        var t = Run(
            "merchant-and-market",
            [(Ingot, 2), (Nails, 1)],
            market: true,
            stopWhen: t => t.Run.AtCounter);

        Assert.Equal(["Material Supplier", "Ironworks Vendor", "Adamantoise"], t.Run.StopNames);
        Assert.Equal((1, 3), t.Run.Steps);
        Assert.Equal((Ingot, "Material Supplier"), (t.Run.Now!.Value.ItemId, t.Run.Now.Value.Where));
        Assert.True(t.Run.AtMerchant);
        Assert.False(t.Run.AtRetainers || t.Run.GoingHome);

        // What they should cost together, with the market board's tax, beside the most the run pays for one.
        Assert.Equal(
            [("Item 5057", Nails, 1, "Ironworks Vendor", 120L, 120L, null), ("Hempen Camise", Camise, 3, "Adamantoise", MarketRun.WithTax(110), MarketRun.WithTax(300), (string?)null)],
            t.Run.Upcoming);

        t.AdvanceUntil(() => t.Run.Results.Count > 0, 60_000);
        Assert.Equal(Ingot, t.Run.ItemOf(t.Run.Results[0]));
        Assert.Equal((2, 28L, "Material Supplier"), (t.Run.Results[0].Bought, t.Run.Results[0].Spent, t.Run.Results[0].Where.Split(',')[0]));

        t.AdvanceUntil(() => !t.Run.Running, 600_000);
        Assert.False(t.Run.AtCounter);
        Assert.Empty(t.Run.Upcoming);
    }

    [Fact]
    public void A_housing_merchant_above_the_nearest_shard_is_reached_from_the_other_division()
    {
        // Renomaly's run, 2026-12-22: starting beside the Goblet's subdivision shard, 8 yalms below the merchant.
        var t = Run("merchant-goblet-other-floor", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Equal(["Goblet Exchange"], Hops(t));
        Assert.True(t.Elapsed < 60_000, $"took {t.Elapsed} ms");
    }

    [Fact]
    public void A_shard_with_no_way_to_the_merchant_is_left_for_the_next_and_not_tried_again()
    {
        var t = Run("merchant-goblet-dead-end-shard", (Ingot, 3), (Rivets, 2));

        Assert.False(t.Run.Running);
        Assert.Equal((3, 2), (t.Sim.Held(Ingot), t.Sim.Held(Rivets)));
        Assert.Equal(["Goblet Exchange Subdivision", "Goblet Exchange"], Hops(t));
    }

    [Fact]
    public void A_housing_merchant_no_shard_leads_to_stops_the_run_instead_of_hopping_forever()
    {
        var t = Run("merchant-goblet-unreachable", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Empty(t.Buys);
        Assert.Equal(["Goblet Exchange Subdivision", "Goblet Exchange"], Hops(t));
        Assert.StartsWith("found no free way to the merchant", Assert.Single(t.Run.Report!).Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void From_a_house_the_run_rides_to_the_shard_it_can_get_to_even_when_it_is_over_60_yalms_away()
    {
        // Renomaly's run, 2026-12-22: 74 yalms from the nearest shard, it set off on foot round the whole ward. Here a
        // closer shard is on a floor there's no way to.
        var t = Run("merchant-goblet-from-house", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Equal(["Goblet Exchange"], Hops(t));
        Assert.StartsWith("to -713.5,", t.Sim.Actions.Last(a => a.What == "find path" && a.AtMs <= t.Sim.Actions.First(w => w.What == "walk along").AtMs).Detail, StringComparison.Ordinal);
        Assert.Contains(t.Sim.Actions, a => a.What == "mount");
        Assert.False(t.Sim.Mounted);
    }

    [Fact]
    public void From_a_yard_the_run_goes_to_the_gate_first_and_then_finds_a_shard()
    {
        // Live run of PR 88, 2026-12-22: the mesh leaves out plot yards, so every path from one failed and the run stood
        // there queueing the same walk to the merchant.
        var t = Run("merchant-goblet-from-yard", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Ingot));
        // Out of the yard, to the shard, and to the merchant: each in one go.
        var walks = t.Sim.Actions.Where(a => a.What == "walk along").ToList();
        Assert.Equal(3, walks.Count);
        Assert.EndsWith("points to -729.7,-23.7,-644.3", walks[0].Detail, StringComparison.Ordinal);
        Assert.Equal(["Goblet Exchange"], Hops(t));
        Assert.DoesNotContain(t.Sim.Actions, a => a.What == "ward");
    }

    [Fact]
    public void From_the_characters_own_yard_the_game_moves_the_run_to_the_gate()
    {
        // Renomaly, 2026-12-28: running into fences and the house is what everyone on the street sees.
        var t = Run("merchant-goblet-front-gate", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Single(t.Sim.Actions, a => a.What == "front gate");
        Assert.DoesNotContain(t.Sim.Actions, a => a.What is "ward" or "teleport");
    }

    [Fact]
    public void From_the_back_garden_the_run_goes_round_the_house_instead_of_paying_for_a_teleport()
    {
        // DalamudQA's Fish Meal run, 2026-12-28: one straight line to the gate, then 70 gil.
        var t = Run("merchant-goblet-from-back-garden", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Equal(3, t.Sim.Actions.Count(a => a.What == "walk along"));
        Assert.DoesNotContain(t.Sim.Actions, a => a.What is "ward" or "teleport");
    }

    [Theory]
    [InlineData("merchant-goblet-from-fenced-yard")]
    [InlineData("merchant-goblet-yard-unseen")]
    public void Without_a_way_out_of_a_yard_it_does_not_take_a_step_and_Lifestream_takes_the_trip_once(string scenario)
    {
        var t = Run(scenario, (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.DoesNotContain(t.Sim.Actions.TakeWhile(a => a.What != "ward"), a => a.What.StartsWith("walk", StringComparison.Ordinal));
        Assert.Single(t.Sim.Actions, a => a.What == "ward");
        Assert.True(t.Elapsed < 90_000, $"took {t.Elapsed} ms");
    }

    [Fact]
    public void With_no_way_out_of_a_yard_the_run_stops_and_says_what_to_do()
    {
        var t = Run("merchant-goblet-no-way-out", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Empty(t.Buys);
        Assert.Empty(Hops(t));
        Assert.DoesNotContain(t.Sim.Actions, a => a.What.StartsWith("walk", StringComparison.Ordinal));
        Assert.Contains("Go to an aethernet shard", Assert.Single(t.Run.Report!).Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Started_again_where_the_trip_to_the_ward_ended_the_run_does_not_pay_for_that_trip_again()
    {
        // DalamudQA on PR 150, 2026-12-27: Retry teleported to the ward the character was already in.
        var t = Run("merchant-goblet-no-way-from-entrance", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Single(t.Sim.Actions, a => a.What == "ward");

        t.Again();

        Assert.False(t.Run.Running);
        Assert.Single(t.Sim.Actions, a => a.What == "ward");
        Assert.Contains("Go to an aethernet shard", Assert.Single(t.Run.Report!).Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Across_the_city_from_its_aetheryte_the_aethernet_is_asked_only_once_the_teleport_has_loaded()
    {
        // DalamudQA's two runs, 2026-12-23: started in the zone the teleport lands in, the run asked Lifestream for the
        // aethernet between the cast and the loading screen, and Lifestream timed out.
        var t = Run("merchant-uldah-same-city", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Single(t.Sim.Actions, a => a.What == "teleport");
        Assert.Equal(["Sapphire Avenue Exchange"], CityHops(t));
        Assert.True(t.Elapsed < 60_000, $"took {t.Elapsed} ms");
    }

    [Fact]
    public void Beside_the_citys_aetheryte_the_run_takes_the_aethernet_without_paying_for_a_teleport()
    {
        var t = Run("merchant-uldah-beside-aetheryte", (Ingot, 3));

        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.DoesNotContain(t.Sim.Actions, a => a.What == "teleport");
        Assert.Equal(["Sapphire Avenue Exchange"], CityHops(t));
    }

    [Fact]
    public void A_hop_Lifestream_gives_up_on_is_asked_for_again_from_beside_the_aetheryte()
    {
        var t = Run("merchant-uldah-hop-fails-once", (Ingot, 3));

        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Equal(["Sapphire Avenue Exchange: times out", "Sapphire Avenue Exchange"], CityHops(t));
        var actions = t.Sim.Actions.ToList();
        var walk = actions.FindIndex(a => a is { What: "walk" } && a.Detail.StartsWith("to 0.0,0.0,0.0", StringComparison.Ordinal));
        Assert.InRange(walk, actions.FindIndex(a => a.What == "aethernet"), actions.FindLastIndex(a => a.What == "aethernet"));
    }

    [Fact]
    public void An_aethernet_that_never_works_stops_the_run_after_three_tries_and_says_what_to_do()
    {
        var t = Run("merchant-uldah-hop-never-works", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Empty(t.Buys);
        Assert.Equal(3, CityHops(t).Count);
        Assert.EndsWith("didn't work. Take it yourself, then start the run again.", Assert.Single(t.Run.Report!).Problem, StringComparison.Ordinal);
        Assert.True(t.Elapsed < 180_000, $"took {t.Elapsed} ms");
    }

    [Fact]
    public void A_hop_across_the_same_zone_that_Lifestream_ignores_is_walked_after_a_few_seconds()
    {
        // DalamudQA on PR 103 and PR 105: the run stood still for 20 seconds before it walked.
        var t = Run("merchant-same-zone-hop-ignored", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Equal(["Sapphire Avenue Exchange: not found"], CityHops(t));
        var actions = t.Sim.Actions.ToList();
        var asked = actions.Find(a => a.What == "aethernet")!;
        var walked = actions.Find(a => a.What == "walk" && a.AtMs > asked.AtMs)!;
        Assert.InRange(walked.AtMs - asked.AtMs, 1, 6_000);
    }

    [Fact]
    public void A_merchant_who_needs_a_quest_or_an_achievement_is_left_for_one_who_sells_now()
    {
        var t = Run("merchant-quest-locked", (Ingot, 2));

        Assert.False(t.Run.Running);
        Assert.Equal(2, t.Sim.Held(Ingot));
        Assert.DoesNotContain(t.Sim.Actions, a => a.What == "interact" && (a.Detail.StartsWith("Amalj'aa Vendor", StringComparison.Ordinal) || a.Detail.StartsWith("Achievement Merchant", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("merchant-way-round")]
    [InlineData("merchant-goblet-way-round")]
    public void Something_in_the_way_is_walked_round(string scenario)
    {
        // Asked again, vnavmesh answers with the same path, so a run stopped at the first fence its mesh doesn't know.
        // Plot travel had the way round first (DalamudQA on PR 118, 2026-12-23).
        var t = Run(scenario, (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Null(Assert.Single(t.Run.Report!).Problem);
        Assert.InRange(t.Sim.Actions.Count(a => a.What == "walk along"), 1, 3);
        Assert.True(t.Elapsed < 90_000, $"took {t.Elapsed} ms");
    }

    [Fact]
    public void In_a_district_the_way_round_is_known_before_the_first_step()
    {
        // The user's walk, 2026-12-29: it walked into something, straightened up and went on.
        var t = Run("merchant-goblet-way-round", (Ingot, 3));

        Assert.Equal(3, t.Sim.Held(Ingot));
        Assert.Equal(2, t.Sim.Actions.Count(a => a.What == "walk along"));
        Assert.DoesNotContain(t.Sim.Actions, a => a.What == "walk");
    }

    [Fact]
    public void In_a_district_it_stops_well_before_what_there_is_no_way_round()
    {
        var t = Run("merchant-goblet-street-blocked", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.DoesNotContain(t.Sim.Actions, a => a.What == "walk");
        Assert.Single(t.Sim.Actions, a => a.What == "walk along");
        Assert.True(Vector2.Distance(new Vector2(-713.5f, -705.5f), new Vector2(t.Sim.Position!.Value.X, t.Sim.Position.Value.Z)) > 10, $"stood at {t.Sim.Position}");
        Assert.Single(t.Sim.Actions, a => a.What == "mount");
        Assert.StartsWith("found no free way to the merchant", Assert.Single(t.Run.Report!).Problem, StringComparison.Ordinal);
        Assert.True(t.Elapsed < 120_000, $"took {t.Elapsed} ms");
    }

    [Theory]
    [InlineData("merchant-way-round-ended")]
    [InlineData("merchant-way-round-held")]
    public void A_walk_that_ended_at_something_is_not_asked_for_again(string scenario)
    {
        var t = Run(scenario, (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Equal(3, t.Sim.Held(Ingot));

        // The way round comes right after the walk that ended, not after the same walk once more.
        var walks = t.Sim.Actions.Where(a => a.What is "walk" or "walk along").Select(a => a.What).ToList();
        Assert.Equal(["walk", "walk along"], walks.Take(2));
        Assert.DoesNotContain(walks.Zip(walks.Skip(1)), w => w is ("walk", "walk"));

        // Pushing on, it only sees that it's stuck after a second and a half.
        Assert.True(LooksAfter(t) <= LooksAfter(Run("merchant-way-round", (Ingot, 3))) - 1_000);

        static long LooksAfter(Trial t) => t.Sim.Actions.First(a => a.What == "find path").AtMs - t.Sim.Actions.First(a => a.What == "walk").AtMs;
    }

    [Fact]
    public void With_no_way_round_the_run_stops_and_says_where()
    {
        var t = Run("merchant-way-blocked", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Empty(t.Buys);
        Assert.InRange(t.Sim.Actions.Count(a => a.What == "walk along"), 1, EstateKeeper.Core.Travel.WayRound.MostTries);
        Assert.StartsWith("got stuck on the way to the merchant", Assert.Single(t.Run.Report!).Problem, StringComparison.Ordinal);

        // It doesn't go on pushing after the last way it tried (DalamudQA on PR 129: 25 s).
        var pushed = t.Elapsed - t.Sim.Actions.Last(a => a.What == "walk along").AtMs;
        Assert.True(pushed < 8_000, $"stopped {pushed} ms after the last way it tried");
    }

    [Fact]
    public void A_walk_that_never_begins_stops_the_run_at_once()
    {
        // MappingTheRealm says yes to a walk before it knows there's no way (its source, 2026-12-26).
        var t = Run("merchant-no-way", (Ingot, 3));

        Assert.False(t.Run.Running);
        Assert.Empty(t.Buys);
        Assert.Equal(3, t.Sim.Actions.Count(a => a.What == "walk"));
        Assert.StartsWith("found no way to walk to the merchant", Assert.Single(t.Run.Report!).Problem, StringComparison.Ordinal);
        var asking = t.Elapsed - t.Sim.Actions.First(a => a.What == "walk").AtMs;
        Assert.True(asking < 8_000, $"stopped {asking} ms after the first walk");
    }

    [Theory]
    [InlineData("merchant-direct")]
    [InlineData("merchant-start-away")]
    [InlineData("merchant-visiting-world")]
    [InlineData("merchant-uldah-same-city")]
    [InlineData("merchant-uldah-beside-aetheryte")]
    [InlineData("merchant-same-zone-hop-ignored")]
    [InlineData("merchant-goblet-from-house")]
    [InlineData("merchant-goblet-from-yard")]
    [InlineData("merchant-goblet-other-floor")]
    [InlineData("merchant-and-market", true)]
    [InlineData("merchant-visiting-world", true)]
    public void The_review_announces_the_teleports_the_run_takes(string scenario, bool market = false)
    {
        // DalamudQA on PR 120: a run within Ul'dah teleported once and the review didn't say so.
        var t = Run(scenario, [(Ingot, 1)], market);

        Assert.Equal(1, t.Sim.Held(Ingot));
        Assert.Equal(t.Sim.Actions.Count(a => a.What is "teleport"), t.Teleports);
    }

    [Fact]
    public void A_purchase_that_landed_just_before_Stop_is_in_the_record()
    {
        var t = Run("merchant-direct", [(Ingot, 3), (Rivets, 2)], market: false, stopWhen: x => x.Host.Data.ActiveRun is { Entries.Count: > 0 });
        t.Run.Stop();
        var entry = Assert.Single(t.Host.Data.ActiveRun!.Entries);
        Assert.Equal(EstateKeeper.Core.Decorating.PurchaseState.Confirmed, entry.State);
        Assert.True(t.Run.LastRecord!.Bought == entry.Got, $"ledger {entry.Got} pieces for {entry.Paid} gil, record {t.Run.LastRecord.Bought} pieces for {t.Run.LastRecord.Spent}");
    }

    private static List<string> CityHops(Trial t) => [.. t.Sim.Actions.Where(a => a.What == "aethernet").Select(a => a.Detail)];

    private static List<string> Hops(Trial t) => [.. t.Sim.Actions.Where(a => a.What == "housing shard").Select(a => a.Detail)];

    private static Trial Run(string scenario, params (uint Item, int Quantity)[] wants) => Run(scenario, wants, market: false);

    private static Trial Run(string scenario, (uint Item, int Quantity)[] wants, bool market, uint? npcId = null, Func<Trial, bool>? stopWhen = null)
    {
        var trial = new Trial();
        var loaded = ShoppingScenario.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scenarios", scenario + ShoppingScenario.FileSuffix)));
        trial.Sim.Load(loaded);
        trial.Host.Shards.AddRange(trial.Sim.HousingShards(loaded.District?.Territory ?? 0));
        var stops = new List<ShoppingStop<ShoppingRun.Merchant>>();
        foreach (var merchant in loaded.Merchants.Where(m => m.Lock is null)) // As ItemSources.GilOffers leaves them out.
        {
            trial.Host.Spots[merchant.NpcId] = merchant.AllSpots;
            trial.Host.Labels[merchant.ShopId] = merchant.Labels.Count > 0 ? merchant.Labels : [.. merchant.Menus.Select(m => m.Opens)];
            trial.Host.Lines[merchant.ShopId] = [.. merchant.Items.Select(i => (i.ItemId, i.Name ?? $"Item {i.ItemId}"))];
            var needs = wants
                .Where(w => merchant.Items.Any(i => i.ItemId == w.Item) && !stops.SelectMany(s => s.Items).Any(n => n.ItemId == w.Item))
                .Select(w => new ShoppingNeed(w.Item, $"Item {w.Item}", w.Quantity, merchant.Items.First(i => i.ItemId == w.Item).Price))
                .ToList();
            if (needs.Count > 0)
            {
                var vendor = new ItemSources.Vendor(merchant.Name, "Limsa Lominsa Lower Decks", trial.Sim.MerchantTerritory, 0, merchant.X, merchant.Z, string.Empty, npcId ?? merchant.NpcId, merchant.Y);
                stops.Add(new ShoppingStop<ShoppingRun.Merchant>(new ShoppingRun.Merchant(vendor, merchant.ShopId), needs));
            }
        }

        IReadOnlyList<MarketStop> board = market
            ? [new MarketStop("Adamantoise", "Aether", [new MarketNeed(Camise, "Hempen Camise", 3, 100, "Adamantoise")])]
            : [];
        var plan = new ShoppingRun.RunPlan(
            new Dictionary<uint, IReadOnlyList<WorldPrice>>(),
            new ShoppingRoute<ShoppingRun.Merchant>(stops, []),
            board,
            [],
            false,
            [],
            [],
            market ? MarketListing.TaxOn(300) + 300 : 0);
        trial.Run = new ShoppingRun(null!, trial.Sim, trial.Host, new ShoppingAutomation(true));
        trial.Teleports = trial.Run.FeesFor(plan).Trips;
        trial.Plan = plan;
        trial.Run.Start(plan, cap: 10, goHome: true, keepAtLeast: 100_000);
        trial.AdvanceUntil(() => !trial.Run.Running || trial.Run.Paused || (stopWhen?.Invoke(trial) ?? false), 600_000);
        return trial;
    }

    private sealed class Trial
    {
        private long now = Start;

        public ShoppingRun.RunPlan Plan { get; set; } = null!;

        public void Again()
        {
            Run.Start(Plan, cap: 10, goHome: true, keepAtLeast: 100_000);
            AdvanceUntil(() => !Run.Running || Run.Paused, 600_000);
        }

        public long Elapsed => now - Start;

        /// <summary>Gets or sets how many teleports the run's review announced.</summary>
        public int Teleports { get; set; }

        public Trial()
        {
            Sim = new SimulatedShopping(() => now, (_, _) => { });
        }

        public SimulatedShopping Sim { get; }

        public FakeHost Host { get; } = new();

        public ShoppingRun Run { get; set; } = null!;

        public List<string> Buys => [.. Sim.Actions.Where(a => a.What == "shop buy").Select(a => a.Detail)];

        public List<string> Menus => [.. Sim.Actions.Where(a => a.What == "menu").Select(a => a.Detail)];

        public void AdvanceUntil(Func<bool> done, long limitMs)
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
