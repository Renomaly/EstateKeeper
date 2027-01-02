using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings › Homes and Settings › Shopping (Renomaly approved the split, estatekeeper/restructure/E-settings-split.png,
/// 2026-12-19): Homes keeps what counts as owned; Shopping has every run default once. A run's own plan can change some of
/// them for its runs.
/// </summary>
internal sealed partial class ConfigWindow
{
    private void DrawHomes()
    {
        var replan = SwitchRow(
            "Pieces in retainers and storerooms",
            "Counted as owned and not bought again.",
            Config.DecorCountRetrieval,
            v => Config.DecorCountRetrieval = v,
            note: "shown as \"to retrieve\"");
        replan |= SwitchRow(
            "Pieces placed in another house",
            "On, pieces placed in your other houses count as owned.",
            Config.DecorCountPlacedElsewhere,
            v => Config.DecorCountPlacedElsewhere = v,
            note: "count as owned");
        replan |= SwitchRow(
            "Pieces on other characters",
            "On, pieces your other characters hold count as owned.",
            Config.DecorCountOtherCharacters,
            v => Config.DecorCountOtherCharacters = v,
            note: "count as owned");
        Note("These also decide what a shopping run counts as already owned, so it never buys them again.");
        SaveShopping(changed: false, replan);
    }

    private void DrawShopping()
    {
        var (changed, replan) = Tab switch
        {
            0 => DrawPurchasing(),
            1 => DrawTravel(),
            2 => (DrawRetainers(), false),
            _ => DrawPricing(),
        };
        SaveShopping(changed, replan);
    }

    private void SaveShopping(bool changed, bool replan)
    {
        if (changed || replan)
        {
            plugin.SaveConfiguration();
            plugin.Prices.Book.Rules = plugin.Prices.Rules;
            plugin.Planner.Invalidate();
        }
    }

    private string HomeRegion
    {
        get
        {
            var home = Plugin.PlayerState.IsLoaded ? plugin.Store.Characters.Find(Plugin.PlayerState.ContentId)?.HomeWorldName ?? string.Empty : string.Empty;
            return home.Length > 0 ? plugin.Worlds.RegionOf(home) ?? string.Empty : string.Empty;
        }
    }

    private (bool Changed, bool Replan) DrawPurchasing()
    {
        DrawAutomaticShopping();
#if PARTNER_TRIPS
        DrawRelicarium();
#endif
        var changed = NumberRow(
            "##decorate-tolerance",
            "Pay up to",
            "How far over the planned price the run may go, for one listing and for the whole run. 0 = only the planned prices. Listing prices are compared before tax; the run's limit and what it spends include the 5% market tax.",
            Config.ShoppingPriceCap,
            0,
            500,
            v => Config.ShoppingPriceCap = v,
            unit: "%",
            note: "over the planned price, before tax");
        changed |= FallbackRow();
        changed |= NumberRow(
            "##decorate-keep",
            "Always keep",
            "The run won't start, and stops buying, if it would leave you with less gil than this. 0 = spend it all.",
            Config.ShoppingMinGil,
            0,
            int.MaxValue,
            v => Config.ShoppingMinGil = v,
            unit: Gil);
        var replan = NumberRow(
            "##decorate-excess",
            "Extra pieces allowed",
            "How many more than you need the run may buy of one item.",
            Config.ShoppingMaxExcess,
            0,
            99,
            v => Config.ShoppingMaxExcess = v,
            note: "when only bigger stacks are for sale");
        Note("Listing prices are compared before tax. What a run spends, and its limit, include the 5% market tax.");
        return (changed, replan);
    }

    /// <summary>
    /// What another seller or world may charge when a planned listing is gone (Renomaly approved
    /// estatekeeper/continue-run-concept.png, 2026-12-15). A limited increase has its percentage beside it.
    /// </summary>
    private bool FallbackRow()
    {
        string[] rules = ["Keep the planned price ceiling", "Allow a limited increase", "Allow any price within the run's limit"];
        var rule = Math.Clamp(Config.ShoppingFallbackRule, 0, rules.Length - 1);
        var limited = rule == 1;
        var scale = ImGuiHelpers.GlobalScale;
        var frame = ImGui.GetFrameHeight();
        var list = Widgets.PlainComboWidth(rules[rule]);
        var box = 62 * scale;
        var after = limited ? (14 * scale) + box + UnitWidth("%") : 0;
        BeginRow(
            "When a planned listing is gone",
            "What another seller or world may charge for the same piece. The percentage counts from the price first planned, before tax, so several fallbacks can't raise it step by step. The run's total limit still applies.",
            "another seller or world",
            new Vector2(list + after, frame));
        var changed = false;
        using (var choices = Widgets.PlainCombo("##decorate-fallback", rules[rule]))
        {
            if (choices && PickFrom([rules[0], "Allow a limited increase (default)", rules[2]], ref rule))
            {
                Config.ShoppingFallbackRule = rule;
                changed = true;
            }
        }

        if (limited)
        {
            NextInRow(14, frame, FieldTall);
            changed |= NumberInput("##decorate-fallback-percent", box, Config.ShoppingFallbackPercent, 0, 500, v => Config.ShoppingFallbackPercent = v, "%");
        }

        EndRow();
        return changed;
    }

    private (bool Changed, bool Replan) DrawTravel()
    {
        var region = HomeRegion;
        Section("What a new run starts with", first: true);
        var replan = PickRow(
            "Strategy",
            "How a run picks where to buy. Maximum Savings visits every world that saves something, Fastest makes as few stops as it can, and Balanced only goes where it's worth the trip.",
            ["Maximum Savings", "Balanced", "Fastest"],
            Config.ShoppingStrategy,
            v => Config.ShoppingStrategy = v);
        replan |= PickRow(
            "Where to shop",
            "The worlds a run may go to.",
            ["Home world", "My data centre", region.Length > 0 ? region.Replace('-', ' ') : "Whole region"],
            Config.ShoppingScope,
            v => Config.ShoppingScope = v);

        Section("Every run");
        var changed = SwitchRow("Return home when done", "Goes back to your home world after the last market board.", Config.ShoppingReturnHome, v => Config.ShoppingReturnHome = v, note: "after the last market board");

        Section("Balanced strategy only");
        replan |= NumberRow("##decorate-world", "An extra world must save", "Balanced only adds a world to the route when it saves at least this much.", Config.ShoppingWorldThreshold, 0, 100_000_000, v => Config.ShoppingWorldThreshold = v, unit: Gil);
        replan |= NumberRow("##decorate-transfer", "A data centre transfer must save", "Balanced only travels to another data centre when it saves at least this much.", Config.ShoppingTransferThreshold, 0, 100_000_000, v => Config.ShoppingTransferThreshold = v, unit: Gil);

        Section("Excluded worlds");
        ImGuiHelpers.ScaledDummy(1f);
        if (MainWindow.WorldChips(Config.ShoppingExcludedWorlds, "decorate-skip", "Runs never go there. Click to allow it again.") is { } remove)
        {
            Config.ShoppingExcludedWorlds.Remove(remove);
            replan = true;
        }

        if (MainWindow.WorldPicker(plugin.Worlds, "##decorate-skip-add", region, Config.ShoppingExcludedWorlds) is { } added)
        {
            Config.ShoppingExcludedWorlds.Add(added);
            replan = true;
        }

        return (changed, replan);
    }

    private bool DrawRetainers()
    {
        var changed = SwitchRow(
            "Collect pieces from my retainers first",
            "Before buying, the run goes to your home world and takes the pieces this list needs from the retainers that were last seen holding them. Only those pieces are moved. The plan in Shopping lists them, and its Collect now button fetches them without a run.",
            Config.ShoppingCollectFromRetainers,
            v => Config.ShoppingCollectFromRetainers = v,
            note: "needs a trip home");
        changed |= SwitchRow(
            "Hand purchases to retainers and carry on",
            "The run goes to your home world, gives what it bought to your retainers at a summoning bell, then carries on. It never moves anything you already had. Off = the run stops when your inventory is full.",
            Config.ShoppingUseRetainers,
            v => Config.ShoppingUseRetainers = v,
            note: "when your bags are full");

        // Which retainers may take the purchases (Renomaly, 2026-12-14). None picked = any with room. Always shown, greyed
        // while hand-offs are off, so search never lands on a hidden row (DalamudQA on PR 46).
        using (ImRaii.Disabled(!Config.ShoppingUseRetainers))
        {
            const string name = "Retainers to use";
            var retainers = Shopping.GameReads.KnownRetainers(plugin);
            if (retainers.Count == 0)
            {
                BeginRow(name, "Ring a summoning bell once and your retainers show here.", "ring a summoning bell once and they show here", Vector2.Zero);
                EndRow();
            }
            else
            {
                ChipsAfter(name);
                var any = !retainers.Any(r => Config.ShoppingRetainers.Contains(r.Id));
                changed |= ChipRow(name,
                [
                    new("Any with room", "Purchases go to whichever retainer has room for them.", any, _ => Config.ShoppingRetainers.RemoveAll(id => retainers.Any(r => r.Id == id))),
                    .. retainers.Select(r => new RowChip(r.Name, $"Purchases may go to {r.Name}.", Config.ShoppingRetainers.Contains(r.Id), on =>
                    {
                        Config.ShoppingRetainers.Remove(r.Id);
                        if (on)
                        {
                            Config.ShoppingRetainers.Add(r.Id);
                        }
                    })),
                ]);
            }
        }

        return changed;
    }

    private (bool Changed, bool Replan) DrawPricing()
    {
        // The age limit for market prices (Renomaly approved estatekeeper/old-prices-concept.png, 2026-12-15).
        var hours = (int)Math.Round(Config.PriceHistoricalHours);
        var ages = Core.Decorating.PriceAge.Choices.Append(hours).Distinct().Order().ToList();
        var replan = PickRow(
            "Ignore market prices older than",
            "Older prices are often sold or undercut. A run that finds one gone moves to the next cheapest world. Prices up to 7 days old are still used when they save a trip that isn't worth it, except on lists with their own limit.",
            [.. ages.Select(age => age == 24 ? "24 hours (default)" : Core.Decorating.PriceAge.Label(age))],
            ages.IndexOf(hours),
            v =>
            {
                Config.PriceHistoricalHours = ages[v];
                Config.PriceStaleHours = Math.Min(Config.PriceStaleHours, ages[v]);
                Config.PriceWarnHours = Math.Min(Config.PriceWarnHours, Config.PriceStaleHours);
            });
        replan |= NumberRow(
            "##decorate-warn",
            "Warn when a price is older than",
            "Older prices are marked, and still used.",
            (long)Math.Round(Config.PriceWarnHours),
            1,
            168,
            v => Config.PriceWarnHours = v,
            unit: "hours",
            note: "marked, and still used");
        replan |= NumberRow(
            "##decorate-stale",
            "Treat as stale after",
            "Stale prices are used with a clear warning.",
            (long)Math.Round(Config.PriceStaleHours),
            1,
            168,
            v => Config.PriceStaleHours = Math.Clamp(v, Config.PriceWarnHours, Math.Max(Config.PriceWarnHours, Config.PriceHistoricalHours)),
            unit: "hours",
            note: "used with a clear warning");
        var live = SwitchRow(
            "Live price updates",
            "Keeps prices current from the Universalis live feed while a project is open.",
            Config.UniversalisLiveFeed,
            v => Config.UniversalisLiveFeed = v,
            note: "while a project is open");
        if (live)
        {
            plugin.Prices.Live.Refresh();
        }

        LeadRow("How the feed is doing", null, null, "Data services", () => Open(Page.Integrations, 0, "Universalis"));
        return (live, replan);
    }

    /// <summary>
    /// The automatic shopping (beta) switch, and the one-time warning that turning it on the first time shows (Renomaly,
    /// 2026-12-16: opt-in beta, off by default, acknowledged once).
    /// </summary>
    private void DrawAutomaticShopping()
    {
        var on = Features.AutomaticShopping;
        var changed = SwitchRow(
            "Automatic shopping",
            "Lets a shopping run travel, walk to merchants and market boards, buy and use your retainers for you. A beta: off until you turn it on. Lists, plans, map flags and Copy list work either way.",
            on,
            value =>
            {
                if (!value)
                {
                    Config.AutomaticShoppingOn = false;
                }
#if QA_BUILD
                else
                {
                    // The QA build never acts in the game, so the switch can't be turned on there.
                    Plugin.Log.Information("[shopping] automatic shopping stays off in the QA build");
                }
#else
                else if (Config.AutomaticShoppingAcknowledgedAt is not null)
                {
                    Config.AutomaticShoppingOn = true;
                }
                else
                {
                    plugin.ShowShoppingBeta(fromSwitch: true);
                }
#endif
            },
            note: "buys, travels and uses retainers for you",
            tag: "BETA");
        if (changed && Config.AutomaticShoppingOn != on)
        {
            plugin.SaveConfiguration();
            Plugin.Log.Information($"[shopping] automatic shopping (beta) turned {(Config.AutomaticShoppingOn ? "on" : "off")}");
        }

        if (!on)
        {
            Note("Off: lists, plans, map flags and Copy list still work; you buy by hand.");
            ImGuiHelpers.ScaledDummy(2f);
        }
    }

#if PARTNER_TRIPS
    private const string RelicariumRow = "Shopping for Relicarium";

    /// <summary>Only for players who have Relicarium: nobody else has a use for it.</summary>
    private void DrawRelicarium()
    {
        if (Partners.PartnerIpc.Installed && SwitchRow(
            RelicariumRow,
            "Lets Relicarium start a shopping trip for a list you confirm in its window. EstateKeeper checks the prices and your limit again, buys only from merchants and exchanges, and stops if anything has changed. No other plugin can start one. Needs automatic shopping.",
            Config.RelicariumShopping,
            value => Config.RelicariumShopping = value,
            note: "starts trips you confirm there"))
        {
            plugin.SaveConfiguration();
        }
    }
#endif
}
