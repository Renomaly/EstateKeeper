using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>Settings with a sidebar: Alerts, Worlds, Characters and Schedule.</summary>
internal sealed partial class ConfigWindow : Window
{
    // Pages that open with their own explanation have none here.
    private static readonly string?[] Descriptions =
    [
        "What EstateKeeper tells you about, and how.",
        "The worlds whose plots EstateKeeper watches.",
        null,
        "When the lottery opens and closes, in your time.",
        null,
        null,
        "Where live plot data comes from.",
        "How chances and entry estimates are worked out.",
        null,
        null,
        null,
        "What changed in each release.",
    ];

    private static readonly string[] Sections = ["Notifications", "Worlds", "Characters", "Schedule", "Windows", "Decorate", "Live data", "Predictions", "Recommended", "Privacy", "Advanced", "Changelog"];

    private readonly Plugin plugin;
    private IDisposable? style;
    private string worldFilter = string.Empty;
    private int worldRegion = -1;
    private int section;

    public ConfigWindow(Plugin plugin)
        : base("EstateKeeper Settings###EstateKeeperConfig")
    {
        this.plugin = plugin;
        BgAlpha = 0.98f;
        Size = new Vector2(560, 440);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(480, 360),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    private int alertsTab;
    private int decorateTab;

    private Configuration Config => plugin.Configuration;

    public override void PreDraw() => style = Theme.Push();

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    /// <summary>Gets the last frame Settings had focus, to tell whether it sits above the main window.</summary>
    internal int LastFocusedFrame { get; private set; } = -1;

    public override void Draw()
    {
        if (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
        {
            LastFocusedFrame = ImGui.GetFrameCount();
        }

        using var contentStyle = Theme.PushContent();
        var scale = ImGuiHelpers.GlobalScale;

        using (var nav = ImRaii.Child("##nav", new Vector2(130 * scale, -1), false))
        {
            if (nav)
            {
                DrawNav();
            }
        }

        var navLine = ImGui.GetItemRectMax();
        ImGui.GetWindowDrawList().AddLine(new Vector2(navLine.X + (8 * scale), ImGui.GetItemRectMin().Y), new Vector2(navLine.X + (8 * scale), navLine.Y), ImGui.GetColorU32(Theme.Border));
        ImGui.SameLine(0, 16 * scale);

        using var content = ImRaii.Child("##content", new Vector2(-1, -1), false);
        if (!content)
        {
            return;
        }

        using (plugin.Fonts.Title.Push())
        {
            ImGui.TextColored(Theme.Text, Sections[section]);
        }

        // Each page opens with a one-line description (underline-tabs-concept.png). Decorate writes its own.
        if (Descriptions[section] is { } description)
        {
            ImGui.TextColored(Theme.Faint, description);
        }

        ImGuiHelpers.ScaledDummy(4f);
        switch (section)
        {
            case 0: DrawAlerts(); break;
            case 1: DrawWorlds(); break;
            case 2: DrawCharacters(); break;
            case 3: DrawSchedule(); break;
            case 4: DrawWindows(); break;
            case 5: DrawDecorate(); break;
            case 6: DrawLiveData(); break;
            case 7: DrawPredictions(plugin); break;
            case 8: DrawRecommended(); break;
            case 9: DrawPrivacy(); break;
            case 10: DrawAdvanced(); break;
            default: DrawChangelog(); break;
        }
    }

    /// <summary>
    /// Settings › Decorate (plan Phase 4; Renomaly approved estatekeeper/decorate-settings-concept.png, 2026-12-14):
    /// every Decorate default once. A project's Shopping Planner can change them for its own runs.
    /// </summary>
    private void DrawDecorate()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var right = 18 * scale;
        Widgets.Hint("Defaults for every project. A run can change them for itself in the Shopping Planner.");
        var changed = false;
        var replan = false;

        // A hairline between rows and the quiet line under a label, as in the mock-up.
        void EndRow(string? under)
        {
            if (under is not null)
            {
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() - style.ItemSpacing.Y);
                ImGui.TextColored(Theme.Faint, under);
            }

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

        bool Number(string id, string label, string? under, string unit, long value, int min, int max, Action<int> set, string help)
        {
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

            EndRow(null);
            return edited;
        }

        bool Switch(string label, string help, string? under, bool value, Action<bool> set)
        {
            var edited = CompactSetting(label, help, value, set, under is null ? null : () =>
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Faint, under);
            });

            // CompactSetting draws the row's hairline itself.
            return edited;
        }

        // Dropdowns, not a row of buttons: the highlighted button read as a tab that owned the rows below it (Renomaly, 2026-12-14).
        bool Choice(string id, string label, string[] labels, int value, Action<int> set, string? under = null, float wide = 190)
        {
            Label(label);
            var width = wide * scale;
            Beside(under, width);
            Widgets.SameLineRight(width + right);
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

            EndRow(null);
            return edited;
        }

        var home = Plugin.PlayerState.IsLoaded ? plugin.Store.Characters.Find(Plugin.PlayerState.ContentId)?.HomeWorldName ?? string.Empty : string.Empty;
        var region = home.Length > 0 ? plugin.Worlds.RegionOf(home) ?? string.Empty : string.Empty;

        DrawAutomaticShopping();
        Widgets.UnderlineTabs("decorate-tabs", ["Buying", "Travel", "Retainers", "Owned and prices"], ref decorateTab);
        if (decorateTab == 0)
        {
            ImGuiHelpers.ScaledDummy(2f);
            DrawBuying();
        }

        if (decorateTab == 1)
        {
            DrawTravel();
        }

        if (decorateTab == 2)
        {
            ImGuiHelpers.ScaledDummy(2f);
            DrawRetainers();
        }

        if (decorateTab == 3)
        {
            DrawOwned();
        }

        void DrawBuying()
        {
            changed |= Number("##decorate-tolerance", "Pay up to", "over the planned price, before tax", "%", Config.ShoppingPriceCap, 0, 500, v => Config.ShoppingPriceCap = v,
                "How far over the planned price the run may go, for one listing and for the whole run. 0 = only the planned prices. Listing prices are compared before tax; the run's limit and what it spends include the 5% market tax.");

            // What another seller or world may charge when a planned listing is gone (Renomaly approved
            // estatekeeper/continue-run-concept.png, 2026-12-15). The percentage sits beside the dropdown and only
            // shows for a limited increase.
            {
                string[] rules = ["Keep the planned price ceiling", "Allow a limited increase", "Allow any price within the run's limit"];
                var rule = Math.Clamp(Config.ShoppingFallbackRule, 0, rules.Length - 1);
                var limited = rule == 1;
                var comboWide = 215 * scale;
                var percentWide = limited ? (56 * scale) + ImGui.CalcTextSize("%").X + style.ItemInnerSpacing.X + style.ItemSpacing.X : 0;
                Label("When a planned listing is gone");
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("What another seller or world may charge for the same piece. The percentage counts from the price first planned, before tax, so several fallbacks can't raise it step by step. The run's total limit still applies.");
                }

                Beside("another seller or world", comboWide + percentWide);
                Widgets.SameLineRight(comboWide + percentWide + right);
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

                EndRow(null);
            }

            {
                // The age limit for market prices (Renomaly approved estatekeeper/old-prices-concept.png, 2026-12-15). It
                // replaces the "Don't plan with prices older than" number that sat under Prices.
                var hours = (int)Math.Round(Config.PriceHistoricalHours);
                var ages = Core.Decorating.PriceAge.Choices.Contains(hours) ? Core.Decorating.PriceAge.Choices.ToList() : [.. Core.Decorating.PriceAge.Choices.Append(hours).Order()];
                Label("Ignore market prices older than");
                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Older prices are often sold or undercut. A run that finds one gone moves to the next cheapest world.");
                }

                var width = 190 * scale;
                Widgets.SameLineRight(width + right);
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

                EndRow(null);
            }

            changed |= Number("##decorate-keep", "Always keep", null, "gil", Config.ShoppingMinGil, 0, int.MaxValue, v => Config.ShoppingMinGil = v,
                "The run won't start, and stops buying, if it would leave you with less gil than this. 0 = spend it all.");
            replan |= Number("##decorate-excess", "Extra pieces allowed", "when only bigger stacks are for sale", string.Empty, Config.ShoppingMaxExcess, 0, 99, v => Config.ShoppingMaxExcess = v,
                "How many more than you need the run may buy of one item.");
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

            Widgets.Eyebrow("Excluded worlds");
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

        void DrawRetainers()
        {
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
            if (Config.ShoppingUseRetainers)
            {
                // Which retainers may take the purchases (Renomaly, 2026-12-14). None picked = any with room.
                Label("Retainers to use");
                var retainers = ShoppingRun.KnownRetainers(plugin);
                if (retainers.Count == 0)
                {
                    ImGui.SameLine(0, 8 * scale);
                    ImGui.TextColored(Theme.Faint, "ring a summoning bell once and they show here");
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

                EndRow(null);
            }
        }

        void DrawOwned()
        {
            Widgets.Eyebrow("What counts as owned");
            replan |= Switch("Pieces in retainers and storerooms", "Counted as owned and not bought again.", "shown as \"needs retrieval\"", Config.DecorCountRetrieval, v => Config.DecorCountRetrieval = v);
            replan |= Switch("Pieces placed in another house", "On = pieces placed in your other houses count as owned.", null, Config.DecorCountPlacedElsewhere, v => Config.DecorCountPlacedElsewhere = v);
            replan |= Switch("Pieces on other characters", "On = pieces your other characters hold count as owned.", null, Config.DecorCountOtherCharacters, v => Config.DecorCountOtherCharacters = v);

            Widgets.Eyebrow("Prices");
            var live = Switch("Live price updates", "Keeps prices current from the Universalis live feed while a project is open.", "while a project is open", Config.UniversalisLiveFeed, v => Config.UniversalisLiveFeed = v);
            changed |= live;
            if (live)
            {
                plugin.Prices.Live.Refresh();
            }

            replan |= Number("##decorate-warn", "Warn when a price is older than", null, "hours", (long)Math.Round(Config.PriceWarnHours), 1, 168, v => Config.PriceWarnHours = v,
                "Older prices are marked, and still used.");
            replan |= Number("##decorate-stale", "Treat as stale after", null, "hours", (long)Math.Round(Config.PriceStaleHours), 1, 168, v => Config.PriceStaleHours = Math.Clamp(v, Config.PriceWarnHours, Math.Max(Config.PriceWarnHours, Config.PriceHistoricalHours)),
                "Stale prices are used with a clear warning.");
        }

        if (changed || replan)
        {
            plugin.SaveConfiguration();
            plugin.Prices.Book.Rules = plugin.Prices.Rules;
            plugin.Planner.Invalidate();
        }
    }

    private void DrawWindows()
    {
        Widgets.Hint("For the main EstateKeeper window and the shopping run window.");
        ImGuiHelpers.ScaledDummy(6f);
        var changed = false;
        changed |= CompactSetting("Lock position and size", "The windows stay where they are and can't be moved or resized by accident.", Config.WindowsLocked, v => Config.WindowsLocked = v, note: "can't be moved by accident");
        changed |= CompactSetting("Click through", "Clicks pass through the windows to the game, so you can keep one open while you play. Turn it off here when you want to use them again.", Config.WindowsClickThrough, v => Config.WindowsClickThrough = v, note: "clicks go to the game");
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, "Background opacity");
        var opacity = (int)Math.Round(Math.Clamp(Config.WindowOpacity, 0.2f, 1f) * 100);
        Widgets.SameLineRight((180 + 18) * ImGuiHelpers.GlobalScale);
        ImGui.SetNextItemWidth(180 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt("##window-opacity", ref opacity, 20, 100, "%d%%"))
        {
            Config.WindowOpacity = opacity / 100f;
            changed = true;
        }

        RowRule();

        if (changed)
        {
            plugin.SaveConfiguration();
        }
    }

    private void DrawPrivacy()
    {
        Widgets.Hint("EstateKeeper has no account, no analytics and no tracking. It never uploads your characters, entries, gil or anything else you record.");
        ImGuiHelpers.ScaledDummy(6f);

        Widgets.Eyebrow("Stored on your computer");
        Bullet("Your characters (name, home world, an account label if you set one), lottery entries, homes, watchlist, budgets, gil and furnishing wishlist.");
        Bullet("Entry counts EstateKeeper has seen, kept for 120 days, and final lottery counts, kept for 400 days, to improve projected odds. Both include other worlds on your watched worlds' data centres, because PaissaDB's live connection already sends them; nothing extra is downloaded for them.");
        Bullet("Everything is saved in EstateKeeper's own folder inside Dalamud's plugin config folder, and nowhere else. The lottery history has its own file there (lottery-history.json), next to your main data file.");
        Bullet("Diagnostics and history exports (Settings > Advanced) are only written when you click Export, into an exports folder there. Diagnostics contain no character names, gil, entries or houses.");
        if (ImGui.Button("Open the data folder"))
        {
            Dalamud.Utility.Util.OpenLink(Plugin.PluginInterface.GetPluginConfigDirectory());
        }

        ImGui.SameLine();
        ImGui.TextColored(Theme.Faint, "To delete it all, close the game and delete that folder.");
        ImGuiHelpers.ScaledDummy(8f);

        Widgets.Eyebrow("Shipped with EstateKeeper");
        Bullet("Past lottery counts for all worlds, so predictions and entry graphs don't start from nothing. They come from PaissaDB's public live data, recorded by one EstateKeeper collector with PaissaDB's maintainer's permission, and added to plugin updates as they build up. They contain plots, times and counts only, never players.");
        ImGuiHelpers.ScaledDummy(8f);

                Widgets.Eyebrow("Read from the game");
        Bullet("The logged-in character's name, home world and gil, and retainer gil when you open a summoning bell.");
        Bullet("The text of housing placards you open, which homes the game lists for each of your characters, the demolition notice in the game's Timers window, and whether you are at one of your homes (to time demolition reminders).");
        ImGuiHelpers.ScaledDummy(8f);

        Widgets.Eyebrow("Fetched from the internet");
        Bullet($"PaissaDB (the service behind PaissaHouse): open plots and entry counts for your watched worlds: each world is loaded once, then changes arrive over a live connection. Requests only name the world, and the live connection sends nothing.");
        Bullet("Universalis, only when you check furnishing prices: the item numbers and the world or region you picked.");
        Bullet("Both see your IP address, as any website would, and a label saying the request comes from EstateKeeper. Neither is sent your character names or anything you record.");
        ImGuiHelpers.ScaledDummy(8f);

        Widgets.Eyebrow("Other plugins");
        Bullet("Travel to a plot asks Lifestream to go to the plot's address, and only when you click it. A shopping run, only when you start it, asks Lifestream to teleport and vnavmesh to walk to a merchant's position. Nothing else is shared with other plugins.");
        ImGuiHelpers.ScaledDummy(8f);

        Widgets.Eyebrow("Notifications");
        Bullet("Alerts appear in your game chat and as in-game toasts. Nothing is sent outside the game.");
    }

    private static void DrawPredictions(Plugin plugin)
    {
        Widgets.Eyebrow("How accurate it has been");
        Bullet(plugin.Store.Projection(DateTimeOffset.UtcNow) is { } model
            ? Core.Planning.PlotInsights.AccuracySummary(model.Performance)
            : "Predictions are still being worked out from your lottery history.");
        ImGuiHelpers.ScaledDummy(8f);

        Widgets.Hint("Projected entries and odds are EstateKeeper's best guess at how many people will have entered a plot's lottery when entries close. They are estimates, not guarantees.");
        ImGuiHelpers.ScaledDummy(8f);

        Widgets.Eyebrow("What it uses");
        Bullet("The current entry count for each plot, from PaissaDB's live data.");
        Bullet("How many entries plots ended with in past lotteries: this plot, the same plot in other wards, and plots like it (same size, same buyers, same area) across your data centre.");
        Bullet("How entries usually build up over the five days, including plots that tend to get a rush near the end.");
        ImGuiHelpers.ScaledDummy(8f);

        Widgets.Eyebrow("Early vs late in the lottery");
        Bullet("Early on, most people haven't entered yet, so the guess leans on how plots like this usually end up. A plot with only a few entries on day one can still be projected to get busy.");
        Bullet("As the close gets nearer, the current count matters more and more, until it is nearly the whole answer.");
        Bullet("If the latest count is a few hours old, EstateKeeper allows for entries that may have come in since.");
        ImGuiHelpers.ScaledDummy(8f);

        Widgets.Eyebrow("Reading the numbers");
        Bullet("Entries is the count PaissaDB last had, everyone's entries including any of yours it already counts, with when it was scanned. Older counts are marked as possibly out of date, because the real count only goes up.");
        Bullet("Expected competing entries, such as 30–45, is how many entries other players will probably have made when entries close. It never includes yours. About half of lotteries finish inside the range; it is wider when less is known.");
        Bullet("Chance if entries closed now is your chance if entries closed right now. Estimated winning chance is your chance at the real close, worked out over every likely final count. Neither is a guarantee. With no entries recorded, both assume you enter once; once you have entries (or plan more under Your entries) they use those instead, and the card says which.");
        Bullet("Prediction confidence (High, Moderate, Low or Insufficient data) says how far to trust the range. It looks at how much relevant history there is, how recent and consistent it is, how fresh the count is, the time left and, once there are enough finished lotteries, how close past projections were. High is only shown when that evidence is there.");
        Bullet("Historical popularity (High demand, Popular, Average, Quiet, Very quiet) compares the plot's past lotteries with similar plots. The bidding trend (Accelerating, Steady, Slower than expected, Late surge expected) is about this lottery only.");
        Bullet("Comparable plots open counts the other lottery plots on the world this period of the same size, open to the same buyers. When few are open, bidders tend to bunch up; when many are, they spread out. EstateKeeper only lets this change its projections once finished lotteries show it helps, and only from full world data.");
        Bullet("Click a plot's odds line to open its details in their own window: the key numbers and a plain-language insight, with tabs for your entries, why the plot suits you, bidding activity, reliability and the model's workings. Use Your entries to add your own entries: several characters or your Free Company on one plot, and whether the count already includes them.");
        ImGuiHelpers.ScaledDummy(8f);

        Widgets.Eyebrow("Housing opportunities");
        Bullet("The Plots tab ranks open plots by your best projected odds at the close, not by the current entry count alone. Click the filter line to sort by other things: lowest projected or current competition, lowest historical demand, highest confidence, best odds within budget, competition compared with similar plots, or plots that could replace a house you own.");
        Bullet("Each plot shows one reason, such as \"Lower competition than comparable plots\" (green), \"Accelerating bidding activity\" (amber) or \"Historically sought-after location\" (grey). \"Favourable opportunity\" means good odds backed by a recent count and a moderate or high confidence prediction; \"Possible opportunity\" means it looks good but the evidence is thin. Uncertain predictions are ranked by their cautious end.");
        Bullet("EstateKeeper uses what you've already set up: your characters' home worlds and account labels, your houses, and your housing goals (size, buyers, districts, world, budget, and a house to replace). If an account already owns a private house on that world, a win moves that house (the game relocates it), so those plots are shown as relocations. When it can't tell (for example Free Company membership), it says eligibility is unknown rather than guessing.");
        Bullet("Watchlist alerts for opportunities are optional and off until you turn them on in Alerts.");
        Bullet("Plot details also show how a plot's expected competition compares with similar open plots, similar plots with a better chance, a warning when a count is early and most entries usually come later, and an entry graph: this lottery's entries over the entry period, the expected range at the close and the plot's last few lotteries.");
        Bullet("Mark watched plots as Favourite, Would like or Backup. The entry planner weighs that against the chance: favourites count double, backups half.");
        Bullet("The Entry simulator (Simulate entries on a plot's details) is a what-if calculator: change your entries, other players' entries and a late rush, and compare stacking your entries on one plot with spreading them.");
        ImGuiHelpers.ScaledDummy(8f);

        Widgets.Eyebrow("It gets better over time");
        Bullet("Every finished lottery EstateKeeper sees teaches it more about each plot, so new installs and rarely seen plots start with rougher guesses that sharpen over the following lotteries. EstateKeeper also checks its own past projections against finished lotteries and adjusts how wide its ranges are.");
        Bullet("Everything is worked out on your computer. Type /estate backtest to check past projections against how your finished lotteries really ended.");
    }

    private static void Bullet(string text)
    {
        ImGui.TextColored(Theme.Faint, "•");
        ImGui.SameLine();
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Theme.Muted, text);
        ImGui.PopTextWrapPos();
    }

    private void DrawNav()
    {
        // The open page: bright text with an accent bar on its left, no filled box (Renomaly approved
        // underline-tabs-concept.png, 2026-12-15).
        var width = ImGui.GetContentRegionAvail().X;
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var height = ImGui.GetFrameHeight() * 1.2f;
        var pad = 10 * scale;
        for (var i = 0; i < Sections.Length; i++)
        {
            var at = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"##nav-{i}", new Vector2(width, height)))
            {
                section = i;
            }

            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            var active = i == section;
            var colour = ImGui.GetColorU32(active ? Theme.Text : hovered ? Theme.WithAlpha(Theme.Text, 0.85f) : Theme.Muted);
            var text = at + new Vector2(pad, (height - ImGui.GetTextLineHeight()) / 2);
            draw.AddText(text, colour, Sections[i]);
            if (active)
            {
                draw.AddText(text + new Vector2(Math.Max(0.6f, 0.6f * scale), 0), colour, Sections[i]);
                draw.AddRectFilled(at + new Vector2(0, 3 * scale), at + new Vector2(2 * scale, height - (3 * scale)), ImGui.GetColorU32(Theme.Accent), scale);
            }
        }

        ImGuiHelpers.ScaledDummy(12f);
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
        if (ImGui.Button("Run setup again", new Vector2(width, ImGui.GetFrameHeight() * 1.2f)))
        {
            plugin.Setup.Open();
        }

        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Answer a few questions and EstateKeeper sets up the Overview and alerts to match.");
        }
    }

    /// <summary>
    /// One option row (underline-tabs-concept.png, 2026-12-15): the label and an optional short grey note on the left,
    /// the chips right-aligned, filled when on and plain grey when off. Chips drop under the label when they don't fit.
    /// </summary>
    private static bool ChipLine(string? label, (string Text, string Tip, bool Value, Action<bool> Set)[] chips, string? note = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var gap = 6 * scale;
        var right = 18 * scale;
        var width = chips.Sum(c => ChipWidth(c.Text)) + (gap * (chips.Length - 1));
        var startX = ImGui.GetCursorPosX();
        var avail = ImGui.GetContentRegionAvail().X - right;
        var labelWidth = 0f;
        if (label is not null)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, label);
            labelWidth = ImGui.CalcTextSize(label).X;
            if (note is not null && labelWidth + ImGui.CalcTextSize(note).X + (10 * scale) + width + (16 * scale) <= avail)
            {
                ImGui.SameLine(0, 10 * scale);
                ImGui.TextColored(Theme.Faint, note);
                labelWidth += ImGui.CalcTextSize(note).X + (10 * scale);
            }
        }

        var oneLine = labelWidth + width + (16 * scale) <= avail;
        if (label is not null && oneLine)
        {
            ImGui.SameLine();
        }

        var changed = false;
        var x = startX + Math.Max(0, avail - width);
        for (var i = 0; i < chips.Length; i++)
        {
            var (text, tip, value, set) = chips[i];
            var chipWidth = ChipWidth(text);
            if (i > 0)
            {
                ImGui.SameLine(0, gap);
                if (ImGui.GetCursorPosX() + chipWidth > startX + avail + 0.5f)
                {
                    ImGui.NewLine();
                    ImGui.SetCursorPosX(startX);
                }
            }
            else
            {
                ImGui.SetCursorPosX(width <= avail ? x : startX);
            }

            if (Chip($"{text}##chip-{label}-{i}", text, tip, value, chipWidth))
            {
                set(!value);
                changed = true;
            }
        }

        RowRule();
        return changed;
    }

    private static float ChipWidth(string text) => ImGui.CalcTextSize(text).X + (20 * ImGuiHelpers.GlobalScale);

    /// <summary>A rounded option chip: filled with the accent when on, plain grey when off. Returns true when clicked.</summary>
    private static bool Chip(string id, string text, string tip, bool on, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var height = ImGui.GetFrameHeight();
        var at = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var fill = on ? (hovered ? Theme.AccentHover : Theme.Accent) : hovered ? Theme.Surface3 : Theme.Surface2;
        draw.AddRectFilled(at, at + new Vector2(width, height), ImGui.GetColorU32(fill), 6 * scale);
        var textY = at.Y + ((height - ImGui.GetTextLineHeight()) / 2);
        draw.AddText(new Vector2(at.X + (10 * scale), textY), ImGui.GetColorU32(on ? Theme.OnAccent : Theme.Muted), text);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(tip + (on ? "\n\nOn. Click to turn off." : "\n\nOff. Click to turn on."));
        }

        return clicked;
    }

    /// <summary>A one-line setting: label with its explanation on hover, switch on the right.</summary>
    /// <summary>Opens Settings on the Decorate page, from "Turn it on in Settings".</summary>
    internal void OpenDecorate()
    {
        section = Array.IndexOf(Sections, "Decorate");
        IsOpen = true;
        BringToFront();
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
            "Lets a shopping run travel, walk to merchants and market boards, buy and use your retainers for you. A beta: off until you turn it on. The Shopping Planner, map flags and Export list work either way.",
            on,
            value =>
            {
                if (!value)
                {
                    Config.AutomaticShoppingOn = false;
                }
                else if (Config.AutomaticShoppingAcknowledgedAt is not null)
                {
                    Config.AutomaticShoppingOn = true;
                }
                else
                {
                    plugin.ShowShoppingBeta(fromSwitch: true);
                }
            },
            () =>
            {
                Widgets.Pill("BETA", Theme.Caution);
                ImGui.SameLine(0, 8 * ImGuiHelpers.GlobalScale);
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Faint, "buys, travels and uses retainers for you");
            });
        if (changed && Config.AutomaticShoppingOn != on)
        {
            plugin.SaveConfiguration();
            Plugin.Log.Information($"[shopping] automatic shopping (beta) turned {(Config.AutomaticShoppingOn ? "on" : "off")}");
        }

        if (!on)
        {
            ImGui.TextColored(Theme.Faint, "Off: the Shopping Planner, map flags and Export list still work; you buy by hand.");
        }

    }

    private static bool CompactSetting(string label, string help, bool value, Action<bool> set, Action? extra = null, string? note = null)
    {
        // Kept clear of the scrollbar, so every switch on the page lines up in one column. A short grey note can sit
        // beside the name, and a hairline ends the row (underline-tabs-concept.png, 2026-12-15).
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, label);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(help);
        }

        if (note is not null && extra is null)
        {
            ImGui.SameLine(0, 10 * scale);
            ImGui.TextColored(Theme.Faint, note);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(help);
            }
        }

        if (extra is not null)
        {
            ImGui.SameLine(0, 10 * scale);
            extra();
        }

        Widgets.SameLineRight(ImGui.GetFrameHeight() * 0.8f * 1.8f + (18 * scale));
        var current = value;
        var changed = Widgets.Toggle($"##{label}", ref current);
        if (changed)
        {
            set(current);
        }

        RowRule();
        return changed;
    }

    /// <summary>The hairline under a settings row.</summary>
    private static void RowRule()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos() + new Vector2(0, 2 * scale);
        ImGui.GetWindowDrawList().AddLine(at, at + new Vector2(ImGui.GetContentRegionAvail().X - (18 * scale), 0), ImGui.GetColorU32(Theme.WithAlpha(Theme.Border, 0.6f)));
        ImGuiHelpers.ScaledDummy(5f);
    }

    private bool CornerCombo()
    {
        string[] corners = ["Bottom right", "Top right", "Bottom left", "Top left"];
        var corner = (int)Config.AlertCorner;
        var changed = false;
        ImGui.SetNextItemWidth(130 * ImGuiHelpers.GlobalScale);
        using var combo = ImRaii.Combo("##alert-corner", corners[Math.Clamp(corner, 0, corners.Length - 1)]);
        if (ImGui.IsItemHovered() && !combo)
        {
            Widgets.Tooltip("Which corner of the screen pop-ups appear in.");
        }

        if (combo)
        {
            for (var i = 0; i < corners.Length; i++)
            {
                if (ImGui.Selectable(corners[i], i == corner))
                {
                    Config.AlertCorner = (AlertCorner)i;
                    changed = true;
                }
            }
        }

        return changed;
    }

    private bool DemolitionDay(bool day) => Config.DemolitionWarnings && day;

    // The day chips sit on top of the old on/off switch: turning one on from all-off starts with only that day,
    // and turning the last one off turns demolition warnings off.
    private void SetDemolitionDay(bool on, Action set)
    {
        if (on && !Config.DemolitionWarnings)
        {
            Config.DemolitionWarn30 = Config.DemolitionWarn40 = Config.DemolitionWarn44 = false;
            Config.DemolitionWarnings = true;
        }

        set();
        if (!Config.DemolitionWarn30 && !Config.DemolitionWarn40 && !Config.DemolitionWarn44)
        {
            Config.DemolitionWarnings = false;
        }
    }

    // Same idea for visitors: the two sound chips replace the Visitor alerts switch.
    private void SetVisitorSound(bool on, Action set)
    {
        if (on && !Config.VisitorAlerts)
        {
            Config.VisitorArrivals = Config.VisitorDepartures = false;
            Config.VisitorAlerts = true;
        }

        set();
        if (!Config.VisitorArrivals && !Config.VisitorDepartures)
        {
            Config.VisitorAlerts = false;
        }
    }

    private void DrawAlerts()
    {
        var changed = false;

        // Three tabs (underline-tabs-concept.png, 2026-12-15): what the alerts are about, then how they reach you.
        Widgets.UnderlineTabs("alert-tabs", ["Lottery", "Property Management", "How they reach you"], ref alertsTab);
        if (alertsTab == 0)
        {
            // Timeline chips (Renomaly chose this layout, 2026-12-12): each phase is one line of tick-chips for
            // when to be reminded; each chip's sentence is its hover.
            Widgets.Eyebrow("Remind me");
            changed |= ChipLine("Entries",
            [
                ("Open", "When a new 5-day entry period opens.", Config.AlertEntryOpens, v => Config.AlertEntryOpens = v),
                ("24h before close", "A day's notice to place any remaining entries.", Config.AlertEntryCloseDay, v => Config.AlertEntryCloseDay = v),
                ("1h before close", "A last call before entries close.", Config.AlertEntryCloseHour, v => Config.AlertEntryCloseHour = v),
            ]);
            changed |= ChipLine("Results",
            [
                ("Open", "When results are in. With entries recorded, you get one per entry instead.", Config.AlertResultsOpen, v => Config.AlertResultsOpen = v),
                ("24h before close", "A day's notice before the results period ends.", Config.AlertResultsCloseDay, v => Config.AlertResultsCloseDay = v),
                ("1h before close", "A last call before the results period ends.", Config.AlertResultsCloseHour, v => Config.AlertResultsCloseHour = v),
            ]);
            changed |= ChipLine("Don't miss",
            [
                ("Unclaimed win", "A day and an hour before a won plot is forfeited, while it's still marked as won.", Config.AlertUnclaimedWin, v => Config.AlertUnclaimedWin = v),
                ("Uncollected refund", "A week and a day before a losing entry's refund expires.", Config.AlertUncollectedRefund, v => Config.AlertUncollectedRefund = v),
            ], note: "wins and refunds");

            ImGuiHelpers.ScaledDummy(4f);
            Widgets.Eyebrow("Watchlist");
            changed |= ChipLine("Alert me when",
            [
                ("Plot opens", "When a plot on your watchlist starts taking lottery entries.", Config.AlertWatchedOpens, v => Config.AlertWatchedOpens = v),
                ("Competition changes", "When a watched plot's projected competition falls or rises a lot. Only from recent counts and confident predictions.", Config.AlertWatchedCompetition, v => Config.AlertWatchedCompetition = v),
                ("Favourable on the last day", "When a watched plot looks unusually favourable on the last day of entries, once counts mean something. Once per lottery.", Config.AlertWatchedFavourable, v => Config.AlertWatchedFavourable = v),
                ("Better match", "When another open plot fits the same housing goal with clearly better odds. Once per lottery.", Config.AlertBetterMatch, v => Config.AlertBetterMatch = v),
            ], note: "on your watched plots");
            ImGui.TextColored(Theme.Faint, "At most one watchlist alert per plot every 6 hours, and a few per lottery.");

            ImGuiHelpers.ScaledDummy(4f);
            Widgets.Eyebrow("Options");
            changed |= CompactSetting("Only when it's relevant to me", "Skips entry reminders once all your characters have entered, and results reminders when you have no outstanding entries. Anything you miss while offline is shown when you next log in.", Config.OnlyRelevantAlerts, v => Config.OnlyRelevantAlerts = v);
            changed |= CompactSetting("Offer to watch plots from placards", "When you open a For Sale placard, offer to add the plot to your watchlist.", Config.AskToWatchPlacards, v => Config.AskToWatchPlacards = v);
            changed |= CompactSetting("Offer to attach screenshots to watched plots", "When you take a screenshot with the game's screenshot key within 15 minutes of opening a watched plot's placard, an EstateKeeper card shows the picture and offers to attach it to that plot.", Config.OfferPlotPhotos, v => Config.OfferPlotPhotos = v);
        }

        if (alertsTab == 1)
        {
            // Same chip style as Lottery (Renomaly approved the mock-up, 2026-12-12).
            Widgets.Eyebrow("Your homes");
            changed |= ChipLine("No visit for",
            [
                ("30 days", "A first notice that a home hasn't had a visit from your characters for 30 days. Houses can be demolished at 45. Treat these as a backup to the game's own Timers notice.", DemolitionDay(Config.DemolitionWarn30), v => SetDemolitionDay(v, () => Config.DemolitionWarn30 = v)),
                ("40 days", "A reminder at 40 days without a visit. Houses can be demolished at 45.", DemolitionDay(Config.DemolitionWarn40), v => SetDemolitionDay(v, () => Config.DemolitionWarn40 = v)),
                ("44 days", "A last call. Houses can be demolished at 45 days without a visit.", DemolitionDay(Config.DemolitionWarn44), v => SetDemolitionDay(v, () => Config.DemolitionWarn44 = v)),
            ], note: "houses can go at 45 days");

            if (Features.VisitorAlerts)
            {
                ImGuiHelpers.ScaledDummy(4f);
                Widgets.Eyebrow("Visitors");
                changed |= ChipLine("Play a sound",
                [
                    ("Someone arrives", "While you're inside one of your homes, play EstateKeeper's doorbell when another player arrives.", Config.VisitorAlerts && Config.VisitorArrivals, v => SetVisitorSound(v, () => Config.VisitorArrivals = v)),
                    ("Someone leaves", "While you're inside one of your homes, play a soft chime when another player leaves.", Config.VisitorAlerts && Config.VisitorDepartures, v => SetVisitorSound(v, () => Config.VisitorDepartures = v)),
                ], note: "while you're home");
                changed |= CompactSetting("Name visitors", "Shows who arrived or left in your chat log and on an EstateKeeper card, visible only to you.", Config.VisitorChat, v => Config.VisitorChat = v, note: "only you see it");
            }
        }

        if (alertsTab == 2)
        {
            Widgets.Eyebrow("Notification method");
            var cornerChanged = false;
            changed |= CompactSetting("Chat message", "Printed in your chat log, visible only to you.", Config.AlertsInChat, v => Config.AlertsInChat = v, note: "only you see it");
            changed |= CompactSetting("Pop-up notification", "An EstateKeeper card in a corner of the screen. Click it to open what it's about.", Config.AlertsAsToast, v => Config.AlertsAsToast = v, Config.AlertsAsToast ? () => cornerChanged = CornerCombo() : null);
            changed |= cornerChanged;
            changed |= CompactSetting("Sound notification", "Plays EstateKeeper's own sound for each kind of alert: opportunities, deadlines, homes at risk and everything else. You'll hear it even with the game muted.", Config.AlertsWithSound, v => Config.AlertsWithSound = v, note: "plays even with the game muted");
        }

        if (changed)
        {
            plugin.SaveConfiguration();
        }

        if (!Config.AlertsReachPlayer)
        {
            ImGuiHelpers.ScaledDummy(6f);
            Widgets.Pill("Alerts are off", Theme.Results);
        }
    }

    /// <summary>Plugins that work well alongside EstateKeeper, all from Dalamud's main plugin list.</summary>
    private static readonly (string Name, string InternalName, string Why)[] Recommended =
    [
        ("PaissaHouse", "autoSweep", "Finds open plots and lottery entry counts as you walk the wards, and shares them with PaissaDB, which feeds EstateKeeper's live data."),
        ("Lifestream", "Lifestream", "Lets you right-click a plot in EstateKeeper and travel there: it teleports, changes world, picks the ward and walks to the plot. The shopping run also uses it to reach merchants in housing districts. Comes from its author's own plugin repository."),
        ("vnavmesh", "vnavmesh", "Walks your character to each merchant on a Decorate shopping run. Without it, EstateKeeper teleports and flags the merchant for you to walk to. Comes from the Puni.sh plugin repository."),
    ];

    private void DrawRecommended()
    {
        Widgets.Hint("These plugins work well alongside EstateKeeper. Install opens Dalamud's plugin installer on that plugin, where you click Install.");
        ImGuiHelpers.ScaledDummy(4f);

        var installed = Plugin.PluginInterface.InstalledPlugins.ToList();
        foreach (var (name, internalName, why) in Recommended)
        {
            // Match the display name too: a plugin's internal name isn't always what its author calls it.
            var plugin = installed
                .Where(p => p.InternalName.Equals(internalName, StringComparison.OrdinalIgnoreCase) || p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(p => p.IsLoaded)
                .FirstOrDefault();
            var gap = 18 * ImGuiHelpers.GlobalScale;
            // Every state uses the same size so the buttons line up down the list.
            var buttonWidth = new[] { "Install", "Installed", "Enable" }.Max(l => ImGui.CalcTextSize(l).X) + (ImGui.GetStyle().FramePadding.X * 4);
            var buttonSize = new Vector2(buttonWidth, ImGui.GetFrameHeight());
            var startX = ImGui.GetCursorPosX();

            ImGui.BeginGroup();
            ImGui.PushTextWrapPos(startX + ImGui.GetContentRegionAvail().X - buttonWidth - (gap * 2));
            ImGui.TextColored(Theme.Text, name);
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Faint);
            ImGui.TextWrapped(why);
            ImGui.PopStyleColor();
            ImGui.PopTextWrapPos();
            ImGui.EndGroup();

            Widgets.SameLineRight(buttonWidth + gap);
            if (plugin is { IsLoaded: true })
            {
                Widgets.Tag("Installed", Theme.Entry, buttonSize);
            }
            else if (plugin is null ? Widgets.PrimaryButton($"Install##{internalName}", buttonSize) : ImGui.Button($"Enable##{internalName}", buttonSize))
            {
                Plugin.PluginInterface.OpenPluginInstallerTo(
                    plugin is null ? PluginInstallerOpenKind.AllPlugins : PluginInstallerOpenKind.InstalledPlugins,
                    name);
            }

            ImGuiHelpers.ScaledDummy(6f);
        }
    }

    private void DrawChangelog()
    {
        foreach (var update in Core.Updates.Changelog.Entries)
        {
            WhatsNewWindow.DrawEntry(update, change => WhatsNewWindow.IsNew(Config, update, change));
            ImGuiHelpers.ScaledDummy(10f);
        }
    }

    private void DrawLiveData()
    {
        var now = DateTimeOffset.UtcNow;
        var live = plugin.Live;

        ImGui.TextColored(Theme.Text, "Live plot data from PaissaDB");
        ImGui.TextColored(Theme.Muted, "Open plots and lottery entry counts for your watched worlds, from the service behind PaissaHouse.");
        ImGuiHelpers.ScaledDummy(2f);

        Widgets.Hint("EstateKeeper only reads from PaissaDB and never uploads anything. As PaissaDB's maintainer asked, it loads each watched world once, then stays connected and receives only the changes as they happen, the same way the PaissaHouse website does. Entry counts are only as fresh as the last time someone running PaissaHouse passed the plot, so older counts say how old they are. Installing PaissaHouse too keeps the data fresh for everyone.");
        ImGuiHelpers.ScaledDummy(6f);

        Widgets.Eyebrow("Status");
        ImGui.TextColored(live.IsConnected ? Theme.Entry : Theme.Muted, live.Status);
        foreach (var world in Config.WatchedWorlds)
        {
            var data = plugin.Store.LiveWorld(world);
            ImGui.TextColored(Theme.Text, world);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, data is null
                ? "not loaded yet"
                : $"{data.Plots.Count} open plots · last change {Core.Lottery.AlertMessages.Ago(now - data.FetchedAt)}");
        }

        if (live.LastError is { } error)
        {
            ImGui.TextColored(Theme.Danger, error);
        }

        ImGuiHelpers.ScaledDummy(4f);
        using (ImRaii.Disabled(!live.CanRefreshNow(now)))
        {
            if (ImGui.Button(live.IsFetching ? "Connecting…" : live.IsConnected ? "Connected" : "Reconnect"))
            {
                live.RefreshNow(now);
            }
        }

        DrawHistoryStatus();
    }

    // What the lottery history holds, so players can see how much the odds have to learn from.
    private void DrawHistoryStatus()
    {
        // Counting a large history every frame is slow; the full breakdown lives in Advanced, counted in the background.
        ImGuiHelpers.ScaledDummy(8f);
        Widgets.Eyebrow("Lottery history");
        ImGui.TextColored(Theme.Muted, $"{plugin.Store.History.Data.Observations.Count:N0} entry counts and {plugin.Store.History.Data.Outcomes.Count:N0} lottery results kept. Details in Advanced.");
        if (plugin.Live.LastRecord is { } last && last.Rejected.Count > 0)
        {
            var skipped = string.Join(", ", last.Rejected.OrderByDescending(r => r.Value).Select(r => $"{r.Value} {RejectText(r.Key)}"));
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(Theme.Faint, $"Last update skipped: {skipped}.");
            ImGui.PopTextWrapPos();
        }

        Widgets.Hint("Only final counts seen after entries close are learned from. A count seen shortly before the close is kept as \"at least this many\", and counts without a time, from an earlier period or that go down are never used.");
    }

    private static string RejectText(Core.History.RejectReason reason) => reason switch
    {
        Core.History.RejectReason.NotLottery => "first-come plots",
        Core.History.RejectReason.UnknownCount => "with no count yet",
        Core.History.RejectReason.UnclearPhase => "between periods",
        Core.History.RejectReason.PhaseMismatch => "counted in an earlier period",
        Core.History.RejectReason.ScheduleMismatch => "off the lottery schedule",
        Core.History.RejectReason.MissingTimestamp or Core.History.RejectReason.FutureTimestamp => "with a bad timestamp",
        _ => "invalid",
    };

    private void DrawWorlds()
    {
        var worlds = plugin.Worlds;

        Widgets.Eyebrow("Watching");
        if (Config.WatchedWorlds.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "No worlds yet. Pick one below.");
        }

        string? remove = null;
        foreach (var world in Config.WatchedWorlds)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, world);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, worlds.DataCenterOf(world));
            Widgets.SameLineRight(ImGui.GetFrameHeight());
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##remove-{world}", FontAwesomeIcon.Times))
            {
                remove = world;
            }

            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"Stop watching {world}");
            }
        }

        if (remove is not null)
        {
            Config.WatchedWorlds.Remove(remove);
            plugin.SaveConfiguration();
        }

        ImGuiHelpers.ScaledDummy(6f);
        Widgets.Eyebrow("Add a world");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##world-filter", "Search worlds or data centres", ref worldFilter, 32);

        // Region tabs like the official server status page (Renomaly, 2026-12-12); a search looks across every region.
        var directory = plugin.Worlds;
        if (worldRegion < 0)
        {
            var home = Plugin.PlayerState.HomeWorld is { IsValid: true } hw ? hw.Value.Name.ToString() : Config.WatchedWorlds.FirstOrDefault() ?? string.Empty;
            var homeRegion = directory.RegionOf(home);
            worldRegion = Math.Max(0, Array.FindIndex(WorldRegions, r => r.Key == homeRegion));
            if (homeRegion is null)
            {
                worldRegion = 2;
            }
        }

        var labels = WorldRegions.Select(r => r.Label).ToList();
        var counts = WorldRegions.Select(r =>
        {
            var watched = Config.WatchedWorlds.Count(w => directory.RegionOf(w) == r.Key);
            return watched > 0 ? watched.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        }).ToList();
        var searching = worldFilter.Trim().Length > 0;
        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, searching ? 0.45f : 1f))
        {
            Widgets.UnderlineTabs("world-region", labels, ref worldRegion, counts);
        }

        ImGuiHelpers.ScaledDummy(4f);
        using (var list = ImRaii.Child("##world-list", new Vector2(-1, ImGui.GetContentRegionAvail().Y), false))
        {
            if (list)
            {
                DrawWorldList();
            }
        }
    }

    private static readonly (string Key, string Label)[] WorldRegions =
        [("Europe", "Europe"), ("Oceania", "Oceania"), ("North-America", "North America"), ("Japan", "Japan")];

    private void DrawWorldList()
    {
        var directory = plugin.Worlds;
        var scale = ImGuiHelpers.GlobalScale;
        var filter = worldFilter.Trim();
        var region = WorldRegions[Math.Clamp(worldRegion, 0, WorldRegions.Length - 1)].Key;
        var centres = directory.Worlds
            .Where(w => filter.Length > 0
                ? w.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || w.DataCenter.Contains(filter, StringComparison.OrdinalIgnoreCase)
                : Core.Money.UniversalisPrices.RegionName(w.DataCenter, w.Region) == region)
            .GroupBy(w => w.DataCenter)
            .ToList();
        if (centres.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, filter.Length > 0 ? "No world or data centre matches." : "No worlds in this region.");
            return;
        }

        // One card per data centre, as many across as fit (1 to 4).
        var avail = ImGui.GetContentRegionAvail().X;
        var gap = 10 * scale;
        // Cards keep a narrow fixed width (Renomaly: "don't make the rows too wide"), as many across as fit.
        var cardWidth = Math.Min(avail, 200 * scale);
        var columns = Math.Clamp((int)((avail + gap) / (cardWidth + gap)), 1, 4);
        var line = ImGui.GetTextLineHeight();
        var header = line + (12 * scale);
        var rowHeight = line + (10 * scale);
        var draw = ImGui.GetWindowDrawList();
        string? add = null;
        var origin = ImGui.GetCursorScreenPos();
        var rowTop = origin.Y;
        var rowTallest = 0f;
        for (var i = 0; i < centres.Count; i++)
        {
            var column = i % columns;
            if (column == 0 && i > 0)
            {
                rowTop += rowTallest + gap;
                rowTallest = 0;
            }

            var centre = centres[i];
            var worlds = centre.ToList();
            var at = new Vector2(origin.X + (column * (cardWidth + gap)), rowTop);
            var height = header + (worlds.Count * rowHeight) + (4 * scale);
            rowTallest = Math.Max(rowTallest, height);
            var rounding = 8 * scale;
            draw.AddRectFilled(at, at + new Vector2(cardWidth, height), ImGui.GetColorU32(Theme.Surface), rounding);
            draw.AddRect(at, at + new Vector2(cardWidth, height), ImGui.GetColorU32(Theme.Border), rounding);
            draw.AddRectFilled(at, at + new Vector2(cardWidth, header), ImGui.GetColorU32(Theme.Surface3), rounding, ImDrawFlags.RoundCornersTop);
            var title = centre.Key;
            var titleWidth = ImGui.CalcTextSize(title).X;
            draw.AddText(new Vector2(at.X + ((cardWidth - titleWidth) / 2), at.Y + ((header - line) / 2)), ImGui.GetColorU32(Theme.Text), title);

            for (var r = 0; r < worlds.Count; r++)
            {
                var world = worlds[r];
                var top = new Vector2(at.X, at.Y + header + (r * rowHeight));
                if (r > 0)
                {
                    draw.AddLine(top + new Vector2(8 * scale, 0), top + new Vector2(cardWidth - (8 * scale), 0), ImGui.GetColorU32(Theme.Border), 1f);
                }

                var watching = Config.WatchedWorlds.Contains(world.Name, StringComparer.OrdinalIgnoreCase);
                ImGui.SetCursorScreenPos(top + new Vector2(1, 1));
                var clicked = ImGui.InvisibleButton($"##add-{world.Name}", new Vector2(cardWidth - 2, rowHeight - 2));
                var hovered = ImGui.IsItemHovered();
                if (hovered && !watching)
                {
                    draw.AddRectFilled(top + new Vector2(1, 1), top + new Vector2(cardWidth - 1, rowHeight - 1), ImGui.GetColorU32(Theme.Surface2));
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    Widgets.Tooltip($"Watch {world.Name}");
                }
                else if (hovered)
                {
                    Widgets.Tooltip("Already watching. Remove it from the list above.");
                }

                var textY = top.Y + ((rowHeight - line) / 2);
                draw.AddText(new Vector2(top.X + (12 * scale), textY), ImGui.GetColorU32(Theme.Text), world.Name);
                var mark = watching ? "✓ Watching" : "+";
                var markWidth = ImGui.CalcTextSize(mark).X;
                draw.AddText(new Vector2(top.X + cardWidth - markWidth - (12 * scale), textY), ImGui.GetColorU32(watching ? Theme.Good : Theme.Accent), mark);
                if (clicked && !watching)
                {
                    add = world.Name;
                }
            }
        }

        ImGui.SetCursorScreenPos(new Vector2(origin.X, rowTop + rowTallest));
        ImGuiHelpers.ScaledDummy(4f);
        if (add is not null)
        {
            Config.WatchedWorlds.Add(add);
            plugin.SaveConfiguration();
        }
    }

    private void DrawCharacters()
    {
        var registry = plugin.Store.Characters;
        Widgets.Hint("Give characters on the same service account the same label, such as \"Main\". The game doesn't share this. EstateKeeper uses it to warn when one account would try for more than one private house on the same world. Free Company houses are counted separately, and moving a house you already own is planned as a relocation in Planner → Relocation.");
        ImGuiHelpers.ScaledDummy(6f);

        var characters = registry.All;
        if (characters.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "No characters yet. Log in with each one once.");
            return;
        }

        ulong? forget = null;
        var labelWidth = 130 * ImGuiHelpers.GlobalScale;
        foreach (var character in characters)
        {
            var id = character.ContentId;

            Widgets.Avatar(character.Name, Theme.Accent);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Text, character.Name);
            ImGui.TextColored(Theme.Faint, character.HomeWorldName);
            ImGui.EndGroup();

            Widgets.SameLineRight(labelWidth + ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
            var tag = character.AccountTag ?? string.Empty;
            ImGui.SetNextItemWidth(labelWidth);
            if (ImGui.InputTextWithHint($"##tag-{id}", "Account label", ref tag, 32))
            {
                registry.SetAccountTag(id, tag);
            }

            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                plugin.Store.Save();
            }

            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            if (Widgets.IconButton($"##forget-{id}", FontAwesomeIcon.TrashAlt))
            {
                forget = id;
            }

            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Forget this character");
            }

            ImGuiHelpers.ScaledDummy(4f);
        }

        if (forget is { } forgetId)
        {
            registry.Remove(forgetId);
            plugin.Store.Save();
        }
    }

    private void DrawSchedule()
    {
        var clock = plugin.Store.Clock;

        // Use the next real boundary, not the anchor: the anchor's date may fall in a different
        // daylight-saving period for the player and would show a time an hour off.
        var next = clock.StateAt(DateTimeOffset.UtcNow).PhaseEndsAt;
        var local = TimeZoneInfo.ConvertTime(next, TimeZoneInfo.Local);

        Widgets.Eyebrow("Lottery cycle");
        ImGui.TextColored(Theme.Text, "5 days of entries, then 4 days of results");
        ImGui.TextColored(Theme.Muted, $"Phases switch at {local:h:mm tt} your time.");
        Widgets.Hint("The switch time can move by an hour when your clocks change for daylight saving.");

        ImGuiHelpers.ScaledDummy(6f);
        Widgets.Eyebrow("Schedule");
        var cycles = Config.ScheduleCycles;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, "Cycles shown");
        ImGui.SameLine(0, 10 * ImGuiHelpers.GlobalScale);
        ImGui.TextColored(Theme.Faint, "in the schedule window");
        Widgets.SameLineRight((160 + 18) * ImGuiHelpers.GlobalScale);
        ImGui.SetNextItemWidth(160 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt("##schedule-cycles", ref cycles, 2, 8))
        {
            Config.ScheduleCycles = cycles;
            plugin.SaveConfiguration();
        }

        RowRule();

        ImGuiHelpers.ScaledDummy(6f);
        Widgets.Eyebrow("Reference");
        ImGui.TextColored(Theme.Muted, $"Counted from the entry period that opened {TimeZoneInfo.ConvertTime(clock.Anchor, TimeZoneInfo.Local):d MMM yyyy, h:mm tt}.");
        if (clock.Anchor != LotteryClock.DefaultAnchor)
        {
            Widgets.Pill("Corrected from live data", Theme.Results);
        }
    }
}
