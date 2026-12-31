using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// What the open list's trips may do, where that differs from the defaults in Settings. The three choices used most stand
/// on a line under the plan's routes, the rest behind "More" (Renomaly approved the Daylight mock-ups, 2026-12-23).
/// </summary>
internal sealed partial class MainWindow
{
    private const string MorePreferences = "##run-preferences";

    private static readonly int[] TolerancesOffered = [0, 5, 10, 20, 50];
    private static readonly long[] KeptOffered = [0, 100_000, 500_000, 1_000_000, 2_000_000, 5_000_000];

    // Which of the choices had no room on the line under the routes, so "More" has them too.
    private (bool Tolerance, bool Keep, bool Prices) planChoicesInMenu;

    /// <summary>How the line under the routes says its choices.</summary>
    private readonly record struct ChoiceWords(string Scope, string? Tolerance, string? Keep, string More);

    /// <summary>
    /// The line under the routes: where the trip shops, what it pays, what it leaves in the player's bags, more choices,
    /// and how old the prices are. What a small window has no room for is under "More".
    /// </summary>
    private void DrawPlanChoices(DecorProject? project, string name, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var prefs = view.Preferences;
        var small = SmallPage;
        var (above, below) = (Theme.Display, small) switch
        {
            (DisplayOption.Immersive, false) => (15, 14),
            (DisplayOption.Immersive or DisplayOption.Compact, true) => (10, 10),
            (DisplayOption.Compact, _) => (8, 8),
            _ => (4, 4),
        };
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var line = ImGui.GetTextLineHeight();
        var frame = ImGui.GetFrameHeight();
        var top = at.Y + (above * scale) - ((frame - line) / 2);
        var gap = (small ? 16 : 20) * scale;

        // The words in full, or as many as fit.
        var places = ScopesOf(view);
        var place = ShoppingRun.CanChangeWorld ? places[(int)prefs.Scope].Short : view.Current.Length > 0 ? view.Current : "this world";
        var within = ShoppingRun.CanChangeWorld && prefs.Scope != TravelScope.HomeWorld;
        var over = prefs.TolerancePercent;
        var changed = MoreChanged(project);
        var more = changed > 0 ? $"More {changed}" : "More";
        ReadOnlySpan<ChoiceWords> ways =
        [
            new($"Shop {(within ? "in" : "on")} {place}", over > 0 ? $"Pay up to {over}% over" : "Only the planned prices", $"Keep {Figure(prefs.KeepGil)} gil", more),
            new(place, over > 0 ? $"Up to {over}% over" : "Planned prices", $"Keep {ShortGil(prefs.KeepGil)}", more),
            new(place, over > 0 ? $"{over}% over" : "Planned prices", $"Keep {ShortGil(prefs.KeepGil)}", more),
            new(place, over > 0 ? $"{over}% over" : "Planned prices", null, more),
            new(place, null, null, more),
        ];
        var words = ways[^1];
        for (var i = small ? 1 : 0; i < ways.Length; i++)
        {
            if (Wide(ways[i]) <= width)
            {
                words = ways[i];

                // Shorter words for the same choices leave room for when the prices were checked.
                var beside = (12 * scale) + Widgets.NoteWidth(PricesAge(view)[^1]) + (12 * scale) + Widgets.LinkWidth("Refresh");
                for (var j = i; j < ways.Length && (ways[j].Tolerance is null, ways[j].Keep is null) == (words.Tolerance is null, words.Keep is null); j++)
                {
                    if (Wide(ways[j]) + beside <= width)
                    {
                        words = ways[j];
                        break;
                    }
                }

                break;
            }
        }

        // A trip that pays no gil has nothing to do with prices or what's kept in the bags (DalamudQA recheck of PR 157).
        // "More" still has the choices.
        var gil = !view.Run.PaysNoGil;
        if (!gil)
        {
            words = words with { Tolerance = null, Keep = null };
        }

        var x = at.X;
        Next(words.Scope);
        ChooseScope(project, view, words.Scope, places);
        if (words.Tolerance is { } tolerance)
        {
            Next(tolerance);
            ChooseTolerance(project, prefs, tolerance);
        }

        if (words.Keep is { } keep)
        {
            Next(keep);
            ChooseKeep(project, prefs, keep);
        }

        Next(words.More);
        var opens = Widgets.PlainMenu("##plan-more", words.More);
        LightAct("plan-more");
#if TEST_COMMANDS
        Qa.TestHook.Press("plan.more", ref opens);
#endif
        if (opens)
        {
            ImGui.OpenPopup(MorePreferences);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("When an extra world is worth it, extra pieces, what counts as owned and worlds to skip, for these trips only.");
        }

        // When the prices were checked, at the right, in as many words as there's room for. "Prices checked 5 minutes ago" is
        // longer than "Prices checked just now", so it was gone after a minute (DalamudQA on PR 178).
        const string refresh = "Refresh";
        var ages = gil ? PricesAge(view) : [string.Empty];
        var fetching = plugin.Prices.IsFetching;
        var link = !gil || fetching || view.Region.Length == 0 ? 0 : Widgets.LinkWidth(refresh);
        var room = at.X + width - x;
        var age = ages.FirstOrDefault(Fits) ?? ages[0];
        var told = Widgets.NoteWidth(age);
        var both = Fits(age);
        planChoicesInMenu = (words.Tolerance is null, words.Keep is null, !both);
        if (both && gil)
        {
            var pen = new Lettering(ImGui.GetWindowDrawList(), at);
            var end = (width - (link > 0 ? link + (12 * scale) : 0)) / scale;
            pen.Right(plugin.Fonts.Note, end, above, line / scale, Theme.Muted, age);
            Tell(pen, end - (told / scale), end, above + (line / scale) + below, PricesTip);
        }

        if (link > 0 && link <= room)
        {
            ImGui.SetCursorScreenPos(new Vector2(at.X + width - link, at.Y + (above * scale)));
            DrawRefreshLink(view, refresh, both ? null : age);
        }

        ImGui.SetCursorScreenPos(new Vector2(x, at.Y));
        DrawRunPreferences(project, name, view);
        ImGui.SetCursorScreenPos(at + new Vector2(0, line + ((above + below) * scale)));

        bool Fits(string t) => Widgets.NoteWidth(t) + (link > 0 ? (12 * scale) + link : 0) <= room;

        float Wide(ChoiceWords w) => new[] { w.Scope, w.Tolerance, w.Keep, w.More }.OfType<string>().Sum(t => Widgets.PlainComboWidth(t) + gap) - gap;

        void Next(string text)
        {
            ImGui.SetCursorScreenPos(new Vector2(x, top));
            x += Widgets.PlainComboWidth(text) + gap;
        }
    }

    /// <summary>The places a trip can shop in, as the list says them and in a word.</summary>
    private (string Long, string Short)[] ScopesOf(ShoppingPlanner.View view)
    {
        var home = view.Home;
        var centre = home.Length > 0 ? plugin.Worlds.DataCenterOf(home) : string.Empty;
        var region = view.Region.Length > 0 ? view.Region.Replace('-', ' ') : "the whole region";
        return
        [
            (home.Length > 0 ? $"{home} only" : "Home world only", home.Length > 0 ? home : "home world"),
            (centre.Length > 0 ? $"{centre} data centre" : "My data centre", centre.Length > 0 ? centre : "my data centre"),
            (region, region),
        ];
    }

    private void ChooseScope(DecorProject? project, ShoppingPlanner.View view, string words, (string Long, string Short)[] places)
    {
        var can = ShoppingRun.CanChangeWorld;
        var opened = false;
        using (ImRaii.Disabled(!can))
        using (var list = Widgets.PlainCombo("##plan-shop-in", words))
        {
#if QA_BUILD
            Qa.QaProbe.MarkItem("plan.shop-in");
#endif
            opened = list;
            if (!opened)
            {
                LightAct("plan-shop-in");
            }

            for (var i = 0; opened && i < places.Length; i++)
            {
                if (ImGui.Selectable(places[i].Long, i == (int)view.Preferences.Scope))
                {
                    SetScope(project, (TravelScope)i);
                }
            }
        }

        if (!opened && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(can
                ? "How far the trip may go for a better price."
                : "Install Lifestream and a run can buy on other worlds. Without it, the plan only uses the world you're on.");
        }
    }

    private void SetScope(DecorProject? project, TravelScope scope) =>
        ChangeRun(project, (o, d) => o.Scope = scope == d.Scope ? null : scope);

    private void SetTolerance(DecorProject? project, int percent) =>
        ChangeRun(project, (o, d) => o.TolerancePercent = percent == d.TolerancePercent ? null : percent);

    private void SetKeep(DecorProject? project, long gil) =>
        ChangeRun(project, (o, d) => o.KeepGil = gil == d.KeepGil ? null : gil);

    private const string ToleranceHelp = "How far over the planned price a run may go, for one listing and for the whole run. Listings are compared before tax. The run's limit and what it spends include the market's 5% tax.";
    private const string KeepHelp = "A run doesn't start, and stops buying, when it would leave you with less gil than this.";

    private void ChooseTolerance(DecorProject? project, ShoppingPreferences prefs, string words)
    {
        var opened = false;
        using (var list = Widgets.PlainCombo("##plan-tolerance", words, ImGuiComboFlags.HeightLargest))
        {
#if QA_BUILD
            Qa.QaProbe.MarkItem("plan.tolerance");
#endif
            opened = list;
            if (!opened)
            {
                LightAct("plan-tolerance");
            }
            else
            {
                foreach (var percent in TolerancesOffered)
                {
                    if (ImGui.Selectable(percent == 0 ? "Only the planned prices" : $"Up to {percent}% over", percent == prefs.TolerancePercent))
                    {
                        SetTolerance(project, percent);
                    }
                }

                ImGuiHelpers.ScaledDummy(2f);
                Widgets.GroupName("Another amount");
                NumberWithUnit("##plan-tolerance-number", 70, prefs.TolerancePercent, 500, "% over", v => SetTolerance(project, (int)v));
            }
        }

        if (!opened && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(ToleranceHelp);
        }
    }

    private void ChooseKeep(DecorProject? project, ShoppingPreferences prefs, string words)
    {
        var opened = false;
        using (var list = Widgets.PlainCombo("##plan-keep", words, ImGuiComboFlags.HeightLargest))
        {
#if QA_BUILD
            Qa.QaProbe.MarkItem("plan.keep");
#endif
            opened = list;
            if (!opened)
            {
                LightAct("plan-keep");
            }
            else
            {
                foreach (var gil in KeptOffered)
                {
                    if (ImGui.Selectable(gil == 0 ? "Keep nothing back" : $"{Figure(gil)} gil", gil == prefs.KeepGil))
                    {
                        SetKeep(project, gil);
                    }
                }

                ImGuiHelpers.ScaledDummy(2f);
                Widgets.GroupName("Another amount");
                NumberWithUnit("##plan-keep-number", 120, prefs.KeepGil, int.MaxValue, "gil", v => SetKeep(project, v));
            }
        }

        if (!opened && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(KeepHelp);
        }
    }

    /// <summary>A box for a whole number with its unit after it, or a coin when that's gil.</summary>
    private static void NumberWithUnit(string id, float box, long value, int max, string? unit, Action<long> set)
    {
        using var onPanel = Theme.OnPanel();
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextItemWidth(box * scale);
        var number = (int)Math.Clamp(value, 0, max);
        if (Widgets.NumberBox(id, ref number, 0, max))
        {
            set(Math.Clamp(number, 0, max));
        }

        if (unit is null)
        {
            return;
        }

        ImGui.SameLine(0, 8 * scale);
        if (unit == "gil")
        {
            var side = 14 * scale;
            var at = ImGui.GetCursorScreenPos();
            Widgets.Coin(ImGui.GetWindowDrawList(), at + new Vector2(0, (ImGui.GetFrameHeight() - side) / 2), side);
            ImGui.Dummy(new Vector2(side, ImGui.GetFrameHeight()));
        }
        else
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Muted, unit);
        }
    }

    // ── Prices ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// When the plan's prices were fetched, in a few words. It isn't how old they are: a world's listings can be days old on
    /// Universalis when they were fetched just now, which its stop says (DalamudQA on PR 171).
    /// The longest words come first.
    /// </summary>
    private string[] PricesAge(ShoppingPlanner.View view)
    {
        if (plugin.Prices.IsFetching)
        {
            return ["Fetching prices", "Fetching"];
        }

        if (view.PricesFrom is not { } from)
        {
            return [view.Region.Length > 0 ? "No prices yet" : "Log in for prices"];
        }

        var age = DateTimeOffset.UtcNow - from;
        if (age.TotalMinutes < 1.5)
        {
            return ["Prices checked just now", "Checked just now", "Just now"];
        }

        var brief = age.TotalMinutes < 90 ? $"{age.TotalMinutes:0} min ago" : age.TotalHours < 36 ? $"{age.TotalHours:0} h ago" : $"{age.TotalDays:0} d ago";
        return [$"Prices checked {Ago(age)}", $"Checked {Ago(age)}", $"Checked {brief}", brief];
    }

    private string PricesTip => plugin.Prices.Live.Connected
        ? "Prices come from Universalis. They load when you open a list, and its live feed keeps them current while it's open."
        : "Prices come from Universalis. They load when you open a list, and again when they're over an hour old.";

    /// <summary>The words that fetch every item's prices again.</summary>
    private void DrawRefreshLink(ShoppingPlanner.View view, string words, string? about = null)
    {
        var refresh = Widgets.LinkText(words);
        LightAct("plan-refresh");
#if TEST_COMMANDS
        Qa.TestHook.Press("plan.refresh", ref refresh);
#endif
        if (refresh)
        {
            plugin.Prices.RefreshDataCentre(view.Region);
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip($"{(about is null ? string.Empty : $"{about}.\n")}Looks up every item's listings on all {view.Region.Replace('-', ' ')} worlds now.");
        }
    }

    /// <summary>"Prices updated 6 minutes ago, live", for a tooltip.</summary>
    private string PricesText(ShoppingPlanner.View view)
    {
        var prices = plugin.Prices;
        var text = prices.IsFetching ? "Fetching prices"
            : view.PricesFrom is { } from ? $"Prices updated {(DateTimeOffset.UtcNow - from < TimeSpan.FromMinutes(1) ? "just now" : Ago(DateTimeOffset.UtcNow - from))}"
            : view.Region.Length > 0 ? "Prices from Universalis" : "Log in to fetch prices";
        return prices.Live.Connected ? text + ", live" : text;
    }

    private static string Ago(TimeSpan age) => age.TotalMinutes < 1.5 ? "a minute ago"
        : age.TotalMinutes < 90 ? $"{age.TotalMinutes:0} minutes ago"
        : age.TotalHours < 36 ? $"{age.TotalHours:0} hours ago"
        : $"{age.TotalDays:0} days ago";

    // ── More ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Changes one of a list's run preferences. The unsorted wishlist keeps its own, like a project (Renomaly,
    /// 2026-12-14: it "should act as its own random item shopping list").
    /// </summary>
    private void ChangeRun(DecorProject? project, Action<RunOverrides, ShoppingPreferences> change)
    {
        SetRun(project, change);
        plugin.Store.Save();
        plugin.Planner.Invalidate();
    }

    // Changes them without saving, for several at once.
    private void SetRun(DecorProject? project, Action<RunOverrides, ShoppingPreferences> change)
    {
        var data = plugin.Store.Data;
        var overrides = plugin.Planner.OverridesOf(project) ?? new RunOverrides();
        change(overrides, plugin.Planner.Defaults);
        if (project is null)
        {
            data.UnsortedShopping = overrides.IsEmpty ? null : overrides;
        }
        else
        {
            project.Shopping = overrides.IsEmpty ? null : overrides;
        }
    }

    /// <summary>Gets how many of the preferences under "More" differ from the defaults.</summary>
    private int MoreChanged(DecorProject? project) => plugin.Planner.OverridesOf(project) is not { } set ? 0
        : new[]
        {
            set.WorldThreshold is not null, set.TransferThreshold is not null, set.ReturnHome is not null, set.MaxExcess is not null,
            set.CountRetrieval is not null, set.CountPlacedElsewhere is not null, set.MaxPriceAgeHours is not null,
            set.Fallback is not null || set.FallbackPercent is not null, set.ExcludedWorlds.Count > 0,
        }.Count(c => c);

    /// <summary>What isn't on the line under the routes, for this list's trips only.</summary>
    private void DrawRunPreferences(DecorProject? project, string name, ShoppingPlanner.View view)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowSize(new Vector2(500 * scale, 0));
        using var popup = Widgets.Popup(MorePreferences);
        if (!popup)
        {
            return;
        }

        var defaults = plugin.Planner.Defaults;
        var prefs = view.Preferences;
        var set = plugin.Planner.OverridesOf(project);
        var frame = ImGui.GetFrameHeight();
        Widgets.Heading("For these trips");
        Widgets.Note($"{name}. Your defaults in Settings stay as they are.");
        ImGuiHelpers.ScaledDummy(3f);
        if (planChoicesInMenu.Tolerance)
        {
            Number("##run-tolerance", "Pay up to", set?.TolerancePercent is not null, prefs.TolerancePercent, 500, "% over", ToleranceHelp,
                (o, d, v) => o.TolerancePercent = v == d.TolerancePercent ? null : (int)v);
        }

        if (planChoicesInMenu.Keep)
        {
            Number("##run-keep", "Always keep", set?.KeepGil is not null, prefs.KeepGil, int.MaxValue, "gil", KeepHelp,
                (o, d, v) => o.KeepGil = v == d.KeepGil ? null : v);
        }

        Number("##run-world", "An extra world must save", set?.WorldThreshold is not null, prefs.WorldThreshold, 100_000_000, "gil",
            "Balanced only adds a world to the route when it saves at least this much.",
            (o, d, v) => o.WorldThreshold = v == d.WorldThreshold ? null : v);
        Number("##run-transfer", "A data centre transfer must save", set?.TransferThreshold is not null, prefs.TransferThreshold, 100_000_000, "gil",
            "Balanced only travels to another data centre when it saves at least this much.",
            (o, d, v) => o.TransferThreshold = v == d.TransferThreshold ? null : v);
        Switch("##run-home", "Return home when done", set?.ReturnHome is not null, prefs.ReturnHome,
            "Goes back to your home world after the last market board.",
            (o, d, v) => o.ReturnHome = v == d.ReturnHome ? null : v);
        Number("##run-excess", "Extra pieces allowed", set?.MaxExcess is not null, prefs.MaxExcess, 99, null,
            "How many more than you need the run may buy of one item, when only bigger stacks are for sale.",
            (o, d, v) => o.MaxExcess = v == d.MaxExcess ? null : (int)v);

        // What another world may charge when a planned listing is gone (Renomaly approved
        // estatekeeper/continue-run-concept.png, 2026-12-15).
        List("##run-fallback", "When a planned listing is gone", set?.Fallback is not null, FallbackCeiling.Labels, (int)prefs.Fallback,
            "What another seller or world may charge for the same piece. The run's total limit always applies.",
            v => ChangeRun(project, (o, d) => o.Fallback = (FallbackRule)v == d.Fallback ? null : (FallbackRule)v));
        if (prefs.Fallback == FallbackRule.Limited)
        {
            Number("##run-fallback-percent", "Another seller or world may cost", set?.FallbackPercent is not null, prefs.FallbackPercent, 500, "% more",
                "Above the price first planned, compared before tax. Never above an earlier fallback.",
                (o, d, v) => o.FallbackPercent = v == d.FallbackPercent ? null : (int)v);
        }

        // The list's own age limit for market prices (Renomaly approved estatekeeper/old-prices-concept.png, 2026-12-15).
        var hours = (int)Math.Round(prefs.MaxPriceAgeHours);
        List<int> ages = [.. PriceAge.Choices.Append(hours).Append((int)Math.Round(defaults.MaxPriceAgeHours)).Distinct().Order()];
        List("##run-price-age", "Ignore market prices older than", set?.MaxPriceAgeHours is not null, [.. ages.Select(a => PriceAge.Label(a))], ages.IndexOf(hours),
            "Older prices are often sold or undercut. A run that finds one gone moves to the next cheapest world. Until you pick a limit for this list, prices up to 7 days old are used when they save a trip that isn't worth it.",
            v => ChangeRun(project, (o, _) => o.MaxPriceAgeHours = ages[v]), own: set?.MaxPriceAgeHours is not null);
        Switch("##run-retrieval", "Count pieces to retrieve as owned", set?.CountRetrieval is not null, prefs.CountRetrieval,
            "Pieces in retainers and storerooms. Off buys them again.",
            (o, d, v) => o.CountRetrieval = v == d.CountRetrieval ? null : v);
        Switch("##run-placed", "Count pieces placed in another house", set?.CountPlacedElsewhere is not null, prefs.CountPlacedElsewhere,
            "On counts pieces placed in your other houses as owned, so the run doesn't buy them.",
            (o, d, v) => o.CountPlacedElsewhere = v == d.CountPlacedElsewhere ? null : v);

        Row("Worlds to skip", "The trip never goes there.", set?.ExcludedWorlds.Count > 0, Vector2.Zero, () => { });
        foreach (var world in defaults.ExcludedWorlds)
        {
            Widgets.Chip($"{world}##run-default-skip", false);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("From your defaults. Change it in Settings, Shopping.");
            }

            ImGui.SameLine(0, 6 * scale);
        }

        if (WorldChips(set?.ExcludedWorlds ?? [], "run-skip", "Skipped on this list's trips. Click to go there again.") is { } remove)
        {
            ChangeRun(project, (o, _) => o.ExcludedWorlds.Remove(remove));
        }

        if (WorldPicker(plugin.Worlds, "##run-skip-add", view.Region, prefs.ExcludedWorlds) is { } added)
        {
            ChangeRun(project, (o, _) => o.ExcludedWorlds.Add(added));
        }

        if (planChoicesInMenu.Prices)
        {
            Row(PricesAge(view)[0], PricesTip, false, new Vector2(Widgets.LinkWidth("Refresh"), ImGui.GetTextLineHeight()), () => DrawRefreshLink(view, "Refresh"));
        }

        ImGuiHelpers.ScaledDummy(8f);
        DrawPreferenceButtons(project, prefs, set);

        // A thin line, the name at the left and the control at the right, or under the name when there's no room beside it.
        void Row(string label, string help, bool changed, Vector2 control, Action draw)
        {
            var at = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            var tall = frame + (4 * scale);
            Widgets.Rule(at, width);
            var pen = new Lettering(ImGui.GetWindowDrawList(), at);
            var end = pen.Write(plugin.Fonts.Medium, 0, 0, tall / scale, Theme.Text, label);
            if (changed)
            {
                end = pen.Write(plugin.Fonts.Note, end + 8, 0, tall / scale, Theme.Muted, "changed");
            }

            ImGui.Dummy(new Vector2(end * scale, tall));
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(help);
            }

            var beside = (end + 12) * scale <= width - control.X;
            ImGui.SetCursorScreenPos(at + new Vector2(width - control.X, beside ? (tall - control.Y) / 2 : tall - (3 * scale)));
            draw();
            ImGui.SetCursorScreenPos(at + new Vector2(0, tall + (beside ? 0 : control.Y + scale)));
        }

        void Number(string id, string label, bool changed, long value, int max, string? unit, string help, Action<RunOverrides, ShoppingPreferences, long> apply)
        {
            var box = max > 1000 ? 110 : 70;
            var after = unit is null ? 0 : (8 * scale) + (unit == "gil" ? 14 * scale : ImGui.CalcTextSize(unit).X);
            Row(label, help, changed, new Vector2((box * scale) + after, frame), () => NumberWithUnit(id, box, value, max, unit, v => ChangeRun(project, (o, d) => apply(o, d, v))));
        }

        void Switch(string id, string label, bool changed, bool value, string help, Action<RunOverrides, ShoppingPreferences, bool> apply) =>
            Row(label, help, changed, new Vector2(38, 22) * scale, () =>
            {
                var on = value;
                if (Widgets.Toggle(id, ref on))
                {
                    ChangeRun(project, (o, d) => apply(o, d, on));
                }
            });

        // A choice that means more than the default it equals (own is false until it's made) can be picked as it stands.
        void List(string id, string label, bool changed, IReadOnlyList<string> choices, int chosen, string help, Action<int> apply, bool own = true) =>
            Row(label, help, changed, new Vector2(Widgets.PlainComboWidth(choices[chosen]), frame), () =>
            {
                using var list = Widgets.PlainCombo(id, choices[chosen]);
                for (var i = 0; list && i < choices.Count; i++)
                {
                    if (ImGui.Selectable(choices[i], i == chosen) && (i != chosen || !own))
                    {
                        apply(i);
                    }
                }
            });
    }

    private void DrawPreferenceButtons(DecorProject? project, ShoppingPreferences prefs, RunOverrides? set)
    {
        const string reset = "Reset to my defaults", save = "Save as my defaults", done = "Done";
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var changed = MoreChanged(project) > 0 || set is { Strategy: not null } or { Scope: not null } or { TolerancePercent: not null } or { KeepGil: not null };
        using (ImRaii.Disabled(!changed))
        {
            if (Widgets.Button(reset))
            {
                ChangeRun(project, (o, _) => ClearPreferences(o));
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                Widgets.Tooltip("Drops everything changed for this list, here and under the routes. Items you left out stay left out.");
            }

            ImGui.SameLine();
            if (Widgets.Button(save))
            {
                SaveAsDefaults(prefs);
                ChangeRun(project, (o, _) => ClearPreferences(o));
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip("Uses these for every list from now on. You find them in Settings, Shopping.");
        }

        ImGui.SameLine(0, spacing);
        Widgets.SameLineRight(Widgets.ButtonWidth(done));
        if (Widgets.PrimaryButton(done))
        {
            ImGui.CloseCurrentPopup();
        }
    }

    private void SaveAsDefaults(ShoppingPreferences prefs)
    {
        var config = plugin.Configuration;
        config.ShoppingStrategy = (int)prefs.Strategy;
        config.ShoppingScope = (int)prefs.Scope;
        config.ShoppingWorldThreshold = prefs.WorldThreshold;
        config.ShoppingTransferThreshold = prefs.TransferThreshold;
        config.ShoppingPriceCap = prefs.TolerancePercent;
        config.ShoppingMinGil = prefs.KeepGil;
        config.ShoppingMaxExcess = prefs.MaxExcess;
        config.ShoppingReturnHome = prefs.ReturnHome;
        config.DecorCountRetrieval = prefs.CountRetrieval;
        config.PriceHistoricalHours = prefs.MaxPriceAgeHours;
        config.PriceStaleHours = Math.Min(config.PriceStaleHours, config.PriceHistoricalHours);
        config.PriceWarnHours = Math.Min(config.PriceWarnHours, config.PriceStaleHours);
        config.DecorCountPlacedElsewhere = prefs.CountPlacedElsewhere;
        config.ShoppingFallbackRule = (int)prefs.Fallback;
        config.ShoppingFallbackPercent = prefs.FallbackPercent;
        config.ShoppingExcludedWorlds = [.. prefs.ExcludedWorlds];
        plugin.SaveConfiguration();
    }

    private static void ClearPreferences(RunOverrides overrides)
    {
        overrides.Strategy = null;
        overrides.Scope = null;
        overrides.WorldThreshold = null;
        overrides.TransferThreshold = null;
        overrides.TolerancePercent = null;
        overrides.KeepGil = null;
        overrides.MaxExcess = null;
        overrides.ReturnHome = null;
        overrides.CountRetrieval = null;
        overrides.CountPlacedElsewhere = null;
        overrides.MaxPriceAgeHours = null;
        overrides.Fallback = null;
        overrides.FallbackPercent = null;
        overrides.ExcludedWorlds.Clear();
    }

    /// <summary>
    /// Worlds a run stays away from, each with a cross that takes it off the list, on as many lines as they need. The
    /// next item goes on the last line. Returns the one whose cross was clicked.
    /// </summary>
    internal static string? WorldChips(IReadOnlyCollection<string> worlds, string id, string tip)
    {
        string? removed = null;
        foreach (var world in worlds)
        {
            if (Widgets.RemovableChip($"##{id}-{world}", string.Empty, world, tip))
            {
                removed = world;
            }

            ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
            if (ImGui.GetContentRegionAvail().X < Widgets.RemovableChipWidth(string.Empty, worlds.Last()) + (40 * ImGuiHelpers.GlobalScale))
            {
                ImGui.NewLine();
            }
        }

        return removed;
    }

    /// <summary>"+ Add a world": the region's worlds that aren't picked yet. Returns the one chosen.</summary>
    internal static string? WorldPicker(WorldDirectory worlds, string id, string region, IReadOnlyCollection<string> taken)
    {
        string? chosen = null;
        ImGui.SetNextItemWidth(Widgets.ButtonWidth("+ Add a world") + ImGui.GetFrameHeight());
        using var combo = Widgets.Combo(id, "+ Add a world", ImGuiComboFlags.HeightLarge);
        if (!combo)
        {
            return null;
        }

        foreach (var centre in worlds.Worlds
            .Where(w => region.Length == 0 || string.Equals(worlds.RegionOf(w.Name), region, StringComparison.OrdinalIgnoreCase))
            .Where(w => !taken.Contains(w.Name, StringComparer.OrdinalIgnoreCase))
            .GroupBy(w => w.DataCenter)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            Widgets.GroupName(centre.Key);
            foreach (var world in centre.OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (ImGui.Selectable($"{world.Name}##{id}-{world.Name}"))
                {
                    chosen = world.Name;
                }
            }
        }

        return chosen;
    }
}
