using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings › Decorate and Settings › Shopping (plan Phase 4; Renomaly approved estatekeeper/decorate-settings-concept.png,
/// 2026-12-14, the Purchasing / Travel / Inventory / Pricing split, 2026-12-16, and the Decorate / Shopping split,
/// estatekeeper/restructure/E-settings-split.png, 2026-12-19): Decorate keeps what counts as owned; Shopping has every
/// run default once. A run's Plan can change some of them for its own runs.
/// </summary>
internal sealed partial class ConfigWindow
{
    private void DrawDecorate()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var right = 18 * scale;
        var changed = false;
        var replan = false;

        // A hairline between rows, as in the mock-up.
        void EndRow()
        {
            var at = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddLine(at, at + new Vector2(ImGui.GetContentRegionAvail().X - right, 0), ImGui.GetColorU32(Theme.WithAlpha(Theme.Border, 0.6f)));
            ImGuiHelpers.ScaledDummy(2f);
        }

        void Label(string label)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, label);
        }

        // The quiet few words beside a setting's name, on the same line so a row stays one line tall (Renomaly
        // approved estatekeeper/decorate-settings-tabs-concept.png, 2026-12-15). Left out when the control needs the room.
        void Beside(string? note, float control)
        {
            if (note is null)
            {
                return;
            }

            ImGui.SameLine(0, 10 * scale);
            if (ImGui.GetContentRegionAvail().X - control - right - (10 * scale) >= ImGui.CalcTextSize(note).X)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Faint, note);
            }
            else
            {
                ImGui.Dummy(Vector2.Zero);
            }
        }

        // Puts a control on the label's line when it fits, else on the next line, right-aligned.
        void Place(float control)
        {
            ImGui.SameLine();
            var avail = ImGui.GetContentRegionAvail().X;
            if (avail < control + right + (8 * scale))
            {
                ImGui.NewLine();
                avail = ImGui.GetContentRegionAvail().X;
            }

            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, avail - control - right));
        }

        bool Number(string id, string label, string? under, string unit, long value, int min, int max, Action<int> set, string help)
        {
            var flash = FlashBegin(label);
            Label(label);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(help);
            }

            var unitWidth = unit.Length > 0 ? ImGui.CalcTextSize(unit).X + style.ItemInnerSpacing.X : 0;
            Beside(under, (90 * scale) + unitWidth);
            Widgets.SameLineRight((90 * scale) + unitWidth + right);
            ImGui.SetNextItemWidth(90 * scale);
            var number = (int)Math.Clamp(value, min, max);
            var edited = Widgets.NumberBox(id, ref number, min, max);
            if (edited)
            {
                set(Math.Clamp(number, min, max));
            }

            if (unit.Length > 0)
            {
                ImGui.SameLine(0, style.ItemInnerSpacing.X);
                ImGui.TextColored(Theme.Muted, unit);
            }

            EndRow();
            FlashEnd(flash);
            return edited;
        }

        bool Switch(string label, string help, string? under, bool value, Action<bool> set) => CompactSetting(label, help, value, set, note: under);

        // Dropdowns, not a row of buttons: the highlighted button read as a tab that owned the rows below it (Renomaly, 2026-12-14).
        bool Choice(string id, string label, string[] labels, int value, Action<int> set, float wide = 190)
        {
            var flash = FlashBegin(label);
            Label(label);
            var width = wide * scale;
            Place(width);
            ImGui.SetNextItemWidth(width);
            var picked = Math.Clamp(value, 0, labels.Length - 1);
            var edited = false;
            using (var combo = ImRaii.Combo(id, labels[picked]))
            {
                if (combo)
                {
                    for (var i = 0; i < labels.Length; i++)
                    {
                        if (ImGui.Selectable(labels[i], i == picked) && i != picked)
                        {
                            set(i);
                            edited = true;
                        }
                    }
                }
            }

            EndRow();
            FlashEnd(flash);
            return edited;
        }

        var home = Plugin.PlayerState.IsLoaded ? plugin.Store.Characters.Find(Plugin.PlayerState.ContentId)?.HomeWorldName ?? string.Empty : string.Empty;
        var region = home.Length > 0 ? plugin.Worlds.RegionOf(home) ?? string.Empty : string.Empty;

        if (page == Page.Decorate)
        {
            DrawOwned();
            Note("These also decide what a shopping run counts as already owned, so it never buys them again.");
            Widgets.Eyebrow("Shopping");
            Label("Prices, strategy, worlds and retainers");
            const string open = "Open Shopping settings ›";
            Widgets.SameLineRight(ImGui.CalcTextSize(open).X + right);
            if (LinkText(open))
            {
                Open(Page.Shopping);
            }

            EndRow();
        }
        else
        {
            DrawAutomaticShopping();
            Widgets.UnderlineTabs("shopping-tabs", Pages[(int)Page.Shopping].Tabs, ref Tab);
            ImGuiHelpers.ScaledDummy(2f);
            switch (Tab)
            {
                case 0: DrawPurchasing(); break;
                case 1: DrawTravel(); break;
                case 2: DrawRetainers(); break;
                default: DrawPricing(); break;
            }
        }

        void DrawPurchasing()
        {
            changed |= Number("##decorate-tolerance", "Pay up to", "over the planned price, before tax", "%", Config.ShoppingPriceCap, 0, 500, v => Config.ShoppingPriceCap = v,
                "How far over the planned price the run may go, for one listing and for the whole run. 0 = only the planned prices. Listing prices are compared before tax; the run's limit and what it spends include the 5% market tax.");

            // What another seller or world may charge when a planned listing is gone (Renomaly approved
            // estatekeeper/continue-run-concept.png, 2026-12-15). The percentage sits beside the dropdown and only
            // shows for a limited increase.
            {
                const string label = "When a planned listing is gone";
                var flash = FlashBegin(label);
                string[] rules = ["Keep the planned price ceiling", "Allow a limited increase", "Allow any price within the run's limit"];
                var rule = Math.Clamp(Config.ShoppingFallbackRule, 0, rules.Length - 1);
                var limited = rule == 1;
                var comboWide = 215 * scale;
                var percentWide = limited ? (56 * scale) + ImGui.CalcTextSize("%").X + style.ItemInnerSpacing.X + style.ItemSpacing.X : 0;
                Label(label);
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("What another seller or world may charge for the same piece. The percentage counts from the price first planned, before tax, so several fallbacks can't raise it step by step. The run's total limit still applies.");
                }

                Beside("another seller or world", comboWide + percentWide);
                Place(comboWide + percentWide);
                ImGui.SetNextItemWidth(comboWide);
                using (var combo = ImRaii.Combo("##decorate-fallback", rules[rule]))
                {
                    if (combo)
                    {
                        for (var i = 0; i < rules.Length; i++)
                        {
                            if (ImGui.Selectable(i == 1 ? "Allow a limited increase (default)" : rules[i], i == rule) && i != rule)
                            {
                                Config.ShoppingFallbackRule = i;
                                changed = true;
                            }
                        }
                    }
                }

                if (limited)
                {
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(56 * scale);
                    var percent = Math.Clamp(Config.ShoppingFallbackPercent, 0, 500);
                    if (Widgets.NumberBox("##decorate-fallback-percent", ref percent, 0, 500))
                    {
                        Config.ShoppingFallbackPercent = Math.Clamp(percent, 0, 500);
                        changed = true;
                    }

                    ImGui.SameLine(0, style.ItemInnerSpacing.X);
                    ImGui.TextColored(Theme.Muted, "%");
                }

                EndRow();
                FlashEnd(flash);
            }

            changed |= Number("##decorate-keep", "Always keep", null, "gil", Config.ShoppingMinGil, 0, int.MaxValue, v => Config.ShoppingMinGil = v,
                "The run won't start, and stops buying, if it would leave you with less gil than this. 0 = spend it all.");
            replan |= Number("##decorate-excess", "Extra pieces allowed", "when only bigger stacks are for sale", string.Empty, Config.ShoppingMaxExcess, 0, 99, v => Config.ShoppingMaxExcess = v,
                "How many more than you need the run may buy of one item.");
            Note("Listing prices are compared before tax. What a run spends, and its limit, include the 5% market tax.");
        }

        void DrawTravel()
        {
            Widgets.Eyebrow("What a new run starts with");
            replan |= Choice("##decorate-strategy", "Strategy", ["Maximum Savings", "Balanced", "Fastest"], Config.ShoppingStrategy, v => Config.ShoppingStrategy = v);
            replan |= Choice("##decorate-scope", "Where to shop", ["Home world", "My data centre", region.Length > 0 ? region.Replace('-', ' ') : "Whole region"], Config.ShoppingScope, v => Config.ShoppingScope = v);

            Widgets.Eyebrow("Every run");
            changed |= Switch("Return home when done", "Goes back to your home world after the last market board.", null, Config.ShoppingReturnHome, v => Config.ShoppingReturnHome = v);

            Widgets.Eyebrow("Balanced strategy only");
            replan |= Number("##decorate-world", "An extra world must save", null, "gil", Config.ShoppingWorldThreshold, 0, 100_000_000, v => Config.ShoppingWorldThreshold = v,
                "Balanced only adds a world to the route when it saves at least this much.");
            replan |= Number("##decorate-transfer", "A data centre transfer must save", null, "gil", Config.ShoppingTransferThreshold, 0, 100_000_000, v => Config.ShoppingTransferThreshold = v,
                "Balanced only travels to another data centre when it saves at least this much.");

            var flash = FlashBegin("Excluded worlds");
            Widgets.Eyebrow("Excluded worlds");
            FlashEnd(flash);
            string? remove = null;
            foreach (var world in Config.ShoppingExcludedWorlds)
            {
                if (MainWindow.WorldChip(world, "decorate-skip"))
                {
                    remove = world;
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Runs never plan this world. Click to remove.");
                }

                ImGui.SameLine();
            }

            if (remove is not null)
            {
                Config.ShoppingExcludedWorlds.Remove(remove);
                replan = true;
            }

            if (MainWindow.WorldPicker(plugin.Worlds, "##decorate-skip-add", region, Config.ShoppingExcludedWorlds) is { } added)
            {
                Config.ShoppingExcludedWorlds.Add(added);
                replan = true;
            }
        }

        void DrawOwned()
        {
            Widgets.Eyebrow("What counts as owned");
            replan |= Switch("Pieces in retainers and storerooms", "Counted as owned and not bought again.", "shown as \"to retrieve\"", Config.DecorCountRetrieval, v => Config.DecorCountRetrieval = v);
            replan |= Switch("Pieces placed in another house", "On = pieces placed in your other houses count as owned.", null, Config.DecorCountPlacedElsewhere, v => Config.DecorCountPlacedElsewhere = v);
            replan |= Switch("Pieces on other characters", "On = pieces your other characters hold count as owned.", null, Config.DecorCountOtherCharacters, v => Config.DecorCountOtherCharacters = v);
        }

        void DrawRetainers()
        {
            Widgets.Eyebrow("Retainers");
            changed |= Switch(
                "Collect pieces from my retainers first",
                "Before buying, the run goes to your home world and takes the pieces this list needs from the retainers that were last seen holding them. Only those pieces are moved. The Shopping Planner lists them, and its Collect now button fetches them without a run.",
                "needs a trip home",
                Config.ShoppingCollectFromRetainers,
                v => Config.ShoppingCollectFromRetainers = v);
            changed |= Switch(
                "Hand purchases to retainers and carry on",
                "The run goes to your home world, gives what it bought to your retainers at a summoning bell, then carries on. It never moves anything you already had. Off = the run stops when your inventory is full.",
                "when your bags are full",
                Config.ShoppingUseRetainers,
                v => Config.ShoppingUseRetainers = v);
            // Which retainers may take the purchases (Renomaly, 2026-12-14). None picked = any with room. Always shown,
            // greyed while hand-offs are off, so search never lands on a hidden row (DalamudQA on PR 46).
            using (ImRaii.Disabled(!Config.ShoppingUseRetainers))
            {
                var flash = FlashBegin("Retainers to use");
                Label("Retainers to use");
                var retainers = Shopping.GameReads.KnownRetainers(plugin);
                if (retainers.Count == 0)
                {
                    const string bell = "ring a summoning bell once and they show here";
                    ImGui.SameLine(0, 8 * scale);
                    if (ImGui.GetContentRegionAvail().X - right >= ImGui.CalcTextSize(bell).X)
                    {
                        ImGui.TextColored(Theme.Faint, bell);
                    }
                    else
                    {
                        ImGui.Dummy(Vector2.Zero);
                    }

                    if (ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip("Ring a summoning bell once and your retainers show here.");
                    }
                }
                else
                {
                    ImGui.SameLine(0, 12 * scale);
                    var any = !retainers.Any(r => Config.ShoppingRetainers.Contains(r.Id));
                    if (any ? Widgets.PrimaryButton("Any with room") : ImGui.Button("Any with room"))
                    {
                        Config.ShoppingRetainers.RemoveAll(id => retainers.Any(r => r.Id == id));
                        changed = true;
                    }

                    foreach (var (id, name) in retainers)
                    {
                        ImGui.SameLine();
                        var width = ImGui.CalcTextSize(name).X + (style.FramePadding.X * 2);
                        if (ImGui.GetContentRegionAvail().X - right < width)
                        {
                            ImGui.NewLine();
                        }

                        var picked = Config.ShoppingRetainers.Contains(id);
                        if (picked ? Widgets.PrimaryButton($"{name}##retainer-{id}") : ImGui.Button($"{name}##retainer-{id}"))
                        {
                            if (!Config.ShoppingRetainers.Remove(id))
                            {
                                Config.ShoppingRetainers.Add(id);
                            }

                            changed = true;
                        }
                    }
                }

                EndRow();
                FlashEnd(flash);
            }

            if (LinkText("What counts as owned is under Decorate ›"))
            {
                Open(Page.Decorate);
            }
        }

        void DrawPricing()
        {
            Widgets.Eyebrow("Market prices");
            {
                // The age limit for market prices (Renomaly approved estatekeeper/old-prices-concept.png, 2026-12-15).
                const string label = "Ignore market prices older than";
                var flash = FlashBegin(label);
                var hours = (int)Math.Round(Config.PriceHistoricalHours);
                var ages = Core.Decorating.PriceAge.Choices.Contains(hours) ? Core.Decorating.PriceAge.Choices.ToList() : [.. Core.Decorating.PriceAge.Choices.Append(hours).Order()];
                Label(label);
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Older prices are often sold or undercut. A run that finds one gone moves to the next cheapest world.");
                }

                var width = 190 * scale;
                Place(width);
                ImGui.SetNextItemWidth(width);
                using (var combo = ImRaii.Combo("##decorate-price-age", Core.Decorating.PriceAge.Label(hours)))
                {
                    if (combo)
                    {
                        foreach (var age in ages)
                        {
                            if (ImGui.Selectable(age == 24 ? "24 hours (default)" : Core.Decorating.PriceAge.Label(age), age == hours) && age != hours)
                            {
                                Config.PriceHistoricalHours = age;
                                Config.PriceStaleHours = Math.Min(Config.PriceStaleHours, age);
                                Config.PriceWarnHours = Math.Min(Config.PriceWarnHours, Config.PriceStaleHours);
                                replan = true;
                            }
                        }
                    }
                }

                EndRow();
                FlashEnd(flash);
            }

            replan |= Number("##decorate-warn", "Warn when a price is older than", null, "hours", (long)Math.Round(Config.PriceWarnHours), 1, 168, v => Config.PriceWarnHours = v,
                "Older prices are marked, and still used.");
            replan |= Number("##decorate-stale", "Treat as stale after", null, "hours", (long)Math.Round(Config.PriceStaleHours), 1, 168, v => Config.PriceStaleHours = Math.Clamp(v, Config.PriceWarnHours, Math.Max(Config.PriceWarnHours, Config.PriceHistoricalHours)),
                "Stale prices are used with a clear warning.");

            Widgets.Eyebrow("Updates");
            var live = Switch("Live price updates", "Keeps prices current from the Universalis live feed while a project is open.", "while a project is open", Config.UniversalisLiveFeed, v => Config.UniversalisLiveFeed = v);
            changed |= live;
            if (live)
            {
                plugin.Prices.Live.Refresh();
            }

            if (LinkText("The feed's status is under Integrations › Data services."))
            {
                Open(Page.Integrations, 0, "Universalis");
            }
        }

        if (changed || replan)
        {
            plugin.SaveConfiguration();
            plugin.Prices.Book.Rules = plugin.Prices.Rules;
            plugin.Planner.Invalidate();
        }
    }

    /// <summary>
    /// The automatic shopping (beta) switch above the Decorate tabs, and the one-time warning that turning it on the
    /// first time shows (Renomaly, 2026-12-16: opt-in beta, off by default, acknowledged once).
    /// </summary>
    private void DrawAutomaticShopping()
    {
        var on = Features.AutomaticShopping;
        var changed = CompactSetting(
            "Automatic shopping",
            "Lets a shopping run travel, walk to merchants and market boards, buy and use your retainers for you. A beta: off until you turn it on. Lists, plans, map flags and Export list work either way.",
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
            () =>
            {
                Widgets.Pill("BETA", Theme.Caution);
                var note = "buys, travels and uses retainers for you";
                // Leaves room for the switch itself (CompactSetting's toggle width), or a narrow window pushes it off the
                // right edge (DalamudQA on PR 46).
                var toggle = (ImGui.GetFrameHeight() * 0.8f * 1.8f) + (18 * ImGuiHelpers.GlobalScale);
                // Measured on the label's line, after the pill (DalamudQA recheck: measured before SameLine it saw the whole row).
                ImGui.SameLine(0, 8 * ImGuiHelpers.GlobalScale);
                if (ImGui.GetContentRegionAvail().X - toggle >= ImGui.CalcTextSize(note).X)
                {
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextColored(Theme.Faint, note);
                }
                else
                {
                    ImGui.Dummy(Vector2.Zero);
                }
            });
        if (changed && Config.AutomaticShoppingOn != on)
        {
            plugin.SaveConfiguration();
            Plugin.Log.Information($"[shopping] automatic shopping (beta) turned {(Config.AutomaticShoppingOn ? "on" : "off")}");
        }

        if (!on)
        {
            Note("Off: lists, plans, map flags and Export list still work; you buy by hand.");
        }
    }
}
