using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>
/// The EstateKeeper dashboard: a pinned header and tabs over scrolling content. The Overview adds the lottery countdown and three summary tiles;
/// the other tabs show the countdown in the header's phase pill. Tabs: Overview, Lottery, Plots, Estates, Planner and Decorate; the Schedule opens from the calendar button beside Settings.
/// </summary>
internal sealed partial class MainWindow : Window
{
    private const string PredictionsLoadingText = "Working out predictions from your lottery history. Odds and expected entries appear in a moment.";

    private static readonly string[] Tabs = ["Overview", "Lottery", "Plots", "Estates", "Planner", "Decorate"];

    // The Schedule is no longer a tab (Renomaly, 2026-12-11): the calendar button beside Settings opens it, and opening it
    // again goes back to the tab you were on.
    private int tabBeforeSchedule;

    private readonly Plugin plugin;
    private IDisposable? style;
    private int tab;
#if TEST_COMMANDS

    /// <summary>Gets the open tab's name, for DalamudQA's state snapshot.</summary>
    internal string QaTabName => ((MainTab)tab).ToString();
#endif

    public MainWindow(Plugin plugin)
        : base("       EstateKeeper###EstateKeeperMain")
    {
        this.plugin = plugin;
        BgAlpha = 0.98f;

        // No Dalamud ≡ window menu: its options live in Settings › Appearance (Renomaly, 2026-12-14).
        WindowOptions.NoMenu(this);
        Details = new PlotDetailsWindow(DrawDetailsWindow) { Closed = () => simulating = false };

        // Only the tab content scrolls; the header and tabs stay put.
        Flags = BaseFlags;
        Size = new Vector2(560, 680);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(460, 480),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    // Only the tab content scrolls; the header and tabs stay put.
    private const ImGuiWindowFlags BaseFlags = ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

    public override void PreDraw()
    {
        GuardLayoutWindows();
        WindowOptions.Apply(this, plugin.Configuration, BaseFlags);
        style = Theme.Push();
    }

    public override void PostDraw()
    {
        DrawTitleLogo();
        style?.Dispose();
        style = null;
    }

    /// <summary>
    /// The small EstateKeeper logo left of the title (Renomaly, 2026-12-14, titlebar-logo-concept.png), open or folded
    /// up. Drawn after the window ends, onto its own draw list, because Draw doesn't run while the window is collapsed.
    /// The title starts with spaces that leave room for it, so logo and name stay centred together.
    /// </summary>
    private void DrawTitleLogo()
    {
        var wrap = Widgets.Logo();
        if (wrap is null)
        {
            return;
        }

        var window = ImGuiP.FindWindowByName(WindowName);
        if (window.IsNull)
        {
            return;
        }

        var height = window.TitleBarHeight();
        var size = MathF.Round(height * 0.95f);
        var name = WindowName.Split("###")[0];
        var lead = name.Length - name.TrimStart().Length;
        var textWidth = ImGui.CalcTextSize(name).X;
        var leadWidth = ImGui.CalcTextSize(name[..lead]).X;
        var pos = window.Pos;
        var width = window.Size.X;
        // Placed relative to the window's own position, the same way ImGui places the title, so the logo moves with the
        // title when the window is dragged instead of snapping a pixel either way (Renomaly saw it bounce, 2026-12-14).
        var offset = new Vector2(((width - textWidth) / 2) + leadWidth - size - (4 * ImGuiHelpers.GlobalScale), (height - size) / 2);
        var min = pos + offset;
        if (min.X < pos.X + height)
        {
            return;
        }

        var draw = window.DrawList;
        draw.PushClipRect(pos, pos + new Vector2(width, height), false);
        draw.AddImage(wrap.Handle, min, min + new Vector2(size, size));
        draw.PopClipRect();
    }

    // Whether a popup (a right-click or ••• menu) was open when this frame began. Choosing a menu item closes the popup
    // during the frame, and that same click must not also reach the row or card under it (Renomaly, 2026-12-11).
    private static bool popupAtFrameStart;

    /// <summary>A left click meant for the row or card under the mouse, not one that just chose a menu item.</summary>
    private static bool RowClick() => !popupAtFrameStart && ImGui.IsMouseClicked(ImGuiMouseButton.Left);

    private int mainFocusedFrame = -1;
    private bool settingsOnTop;

    public override void Draw()
    {
#if DEV_BUILD || QA_BUILD
        // With the tab line below, splits a first-open hitch into the header and tabs, then the tab itself.
        var headerStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        SaveTypedCounts();

        // Was Settings in front of this window before the click? The gear then closes it, otherwise brings it forward
        // (Renomaly, 2026-12-12). Latched while the mouse is down, because the click itself focuses this window.
        // The release frame counts as part of the click too: the button fires then, after this window took focus.
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && !ImGui.IsMouseReleased(ImGuiMouseButton.Left))
        {
            settingsOnTop = plugin.ConfigLastFocusedFrame > mainFocusedFrame;
        }

        if (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
        {
            mainFocusedFrame = ImGui.GetFrameCount();
        }

        popupAtFrameStart = ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
        using var contentStyle = Theme.PushContent();
        var now = DateTimeOffset.UtcNow;
        var state = plugin.Store.Clock.StateAt(now);

        // Pinned: a compact header and the tabs. The big countdown and stats only appear on the Overview.
        DrawHeader(state, compact: tab != 0);
        ImGuiHelpers.ScaledDummy(4f);
        using (plugin.Fonts.Stat.Push())
        {
            DrawMainTabs();
        }
        ImGuiHelpers.ScaledDummy(4f);

        using var content = Dalamud.Interface.Utility.Raii.ImRaii.Child("##tab-content", new Vector2(-1, -1), false);
        if (!content)
        {
            return;
        }

#if DEV_BUILD || QA_BUILD
        PerfNote("main window header and tabs", headerStarted);
#endif
        DrawSaveProblem();

        // The first projection builds in the background: say so instead of showing blank or "not enough data" odds.
        if (!plugin.Store.PredictionsReady && tab is 0 or 1 or 2 or 4)
        {
            Widgets.Hint(PredictionsLoadingText);
            ImGuiHelpers.ScaledDummy(2f);
        }

#if DEV_BUILD || QA_BUILD
        // Dev and QA builds name the tab behind a slow frame, to find the 190-260 ms first-open hitches DalamudQA saw on
        // Decorate and Shopping (open live checks, 2026-12-19). Never in a released build.
        var drawStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        switch (tab)
        {
            case 0:
                DrawNotices(now);
                DrawHero(state, now);
                ImGuiHelpers.ScaledDummy(4f);
                DrawOverview(now, state);
                break;
            case 1: DrawEntries(now, state); break;
            case 2: DrawPlots(); break;
            case 3: DrawEstates(); break;
            case 4: DrawPlanner(now, state); break;
            case 5: DrawDecorate(); break;
            case (int)MainTab.Shopping: DrawShopping(); break;
            default:
                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(Theme.Text, "Schedule");
                }

                ImGuiHelpers.ScaledDummy(2f);
                DrawSchedule(now);
                break;
        }

#if DEV_BUILD || QA_BUILD
        var drawMs = System.Diagnostics.Stopwatch.GetElapsedTime(drawStarted).TotalMilliseconds;
        if (drawMs >= 50)
        {
            Plugin.Log.Information($"[perf] tab {tab} drew in {drawMs:F0} ms");
        }
#endif

        DrawPlotHistory(now);
        ExpireFocus();
    }

    private static string LongLocal(DateTimeOffset instant)
    {
        var local = TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.Local);
        return $"{local:dddd, d MMMM} · {local:h:mm tt}";
    }

    private void DrawHeader(LotteryState state, bool compact)
    {
        // The window's title bar already says EstateKeeper, so the header starts with the watched worlds.
        var worlds = plugin.Configuration.WatchedWorlds;
        var directory = plugin.Worlds;
        var label = worlds.Count == 0
            ? "No worlds watched. Add one in Settings."
            : string.Join("  ·  ", worlds.Distinct(StringComparer.OrdinalIgnoreCase).Select(w => directory.DataCenterOf(w) is { Length: > 0 } dc ? $"{w} · {dc}" : w));
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, label);

        // Away from the Overview, the countdown lives in the phase pill. Settings sits at the far right.
        var phase = state.Phase == LotteryPhase.Entry ? "Entry period" : "Results period";
        if (compact)
        {
            phase += $" · {AlertMessages.Countdown(state.Remaining)} left";
        }

        // The Overview shows the phase in its countdown, so the pill only appears on the other tabs (Renomaly, 2026-12-11).
        var buttons = (ImGui.GetStyle().ItemSpacing.X + ImGui.GetFrameHeight()) * 2;
        if (compact)
        {
            Widgets.SameLineRight(Widgets.PillWidth(phase) + buttons);
            Widgets.Pill(phase, Theme.PhaseColor(state.Phase));
            var closes = $"{(state.Phase == LotteryPhase.Entry ? "Entries close" : "Results close")} {LongLocal(state.PhaseEndsAt)}";
            if (ClickLastItem(closes + "\n\nClick to open the schedule."))
            {
                Navigate(NavTarget.Open(MainTab.Schedule));
            }

            ImGui.SameLine();
        }
        else
        {
            Widgets.SameLineRight(buttons - ImGui.GetStyle().ItemSpacing.X);
        }

        // The calendar opens the Schedule, in accent while it's showing; a second click goes back.
        var onSchedule = tab == (int)MainTab.Schedule;
        ImGui.PushStyleColor(ImGuiCol.Button, onSchedule ? Theme.Accent : new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.Text, onSchedule ? Theme.OnAccent : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]);
        if (Widgets.IconButton("##schedule", FontAwesomeIcon.CalendarAlt))
        {
            if (onSchedule)
            {
                tab = tabBeforeSchedule;
            }
            else
            {
                Navigate(NavTarget.Open(MainTab.Schedule));
            }
        }

        ImGui.PopStyleColor(2);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(onSchedule ? "Close the schedule" : "Schedule");
        }

        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        if (Widgets.IconButton("##settings", FontAwesomeIcon.Cog))
        {
            plugin.ToggleConfigUi(settingsOnTop);
        }

        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Settings");
        }
    }

    /// <summary>
    /// The countdown as a strip (Renomaly approved overview-tight-concept.png, 2026-12-13): the big time with the date
    /// beside it, entries and gil deposited as chips on the right, then one thin bar. The old stat tiles are gone; the
    /// attention count only shows here when the attention card itself is hidden.
    /// </summary>
    private void DrawHero(LotteryState state, DateTimeOffset now)
    {
        // Round 2 (Renomaly approved overview-round2-concept.png, 2026-12-14): the countdown follows the player. Results
        // close in only while an entry waits on the draw or a result; house hunters with nothing left see when entries
        // open again; everyone else sees no countdown. Customize sits on the strip's eyebrow row.
        heroCustomize = false;
        heroCaughtUp = false;
        var ledger = plugin.Store.Entries;
        var hunting = plugin.Store.Data.Budgets.Any(g => g.IsHouse && g.IsActive) || plugin.Store.Data.Watchlist.Count > 0;
        var (kind, refundCollected) = HeroCountdown.Choose(state.Phase, ledger.InCycle(now).Select(e => e.Outcome).ToList(), hunting);
        if (kind == HeroCountdownKind.Hidden)
        {
            return;
        }

        var chips = new List<(string Text, Vector4 Color, int Keep)>();
        if (refundCollected && kind == HeroCountdownKind.NextEntryOpens)
        {
            chips.Add(("✓ Refund collected", Theme.Good, 2));
        }

        // This cycle's figures, the same as the Lottery tab's This cycle card (QA on PR 90). Once every deposit is
        // settled there's nothing left to follow, so they go. Refunds due from earlier cycles are attention rows.
        var totals = ledger.CycleTotals(now);
        if (totals.Open)
        {
            chips.Add(($"{totals.Count} {(totals.Count == 1 ? "entry" : "entries")}", Theme.Muted, 1));
            if (totals.Deposited > 0)
            {
                chips.Add(($"{Gil.Short(totals.Deposited)} gil deposited", Theme.Muted, 0));
            }
        }

        var situation = Situation(now);
        if (!DashboardLayout.IsShown(situation, DashboardSection.Attention, DashboardChoices()))
        {
            var count = ledger.ActionItems(now).Count + EstateAttentionCount(now);
            if (count > 0)
            {
                chips.Add(($"{count} need{(count == 1 ? "s" : string.Empty)} attention", Theme.Results, 3));
            }
        }
        else if (AttentionRows(now).Count == 0)
        {
            // Nothing to do: a chip on the strip instead of a card of its own (audit 2026-12-20, mock-up A).
            chips.Add(("✓ All caught up", Theme.Good, 3));
            heroCaughtUp = true;
        }

        AutoCard("##hero", Theme.Surface, () =>
        {
            var color = Theme.PhaseColor(state.Phase);
            var style = ImGui.GetStyle();
            var scale = ImGuiHelpers.GlobalScale;

            // Compact strip (mock-up A): the big countdown on the left, with the eyebrow over the date beside it, so the
            // eyebrow no longer takes a row of its own. Customize sits top right, the chips bottom right.
            var top = ImGui.GetCursorPosY();
            var left = ImGui.GetCursorPosX();
            using (plugin.Fonts.Display.Push())
            {
                ImGui.TextColored(Theme.Text, AlertMessages.Countdown(state.Remaining));
            }

            var big = ImGui.GetItemRectSize().Y;
            var textX = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + (12 * scale);
            var line = ImGui.GetTextLineHeight();
            var dateY = top + big - line - (4 * scale);
            var eyebrowY = Math.Max(top, dateY - line - (2 * scale));
            ImGui.SetCursorPos(new Vector2(textX, eyebrowY));
            ImGui.TextColored(Theme.Muted, kind switch
            {
                HeroCountdownKind.EntriesClose => "ENTRIES CLOSE IN",
                HeroCountdownKind.NextEntryOpens => "NEXT ENTRY PERIOD OPENS IN",
                _ => "RESULTS CLOSE IN",
            });
            var eyebrowEnd = ImGui.GetItemRectMax().X;

            var local = TimeZoneInfo.ConvertTime(state.PhaseEndsAt, TimeZoneInfo.Local);
            ImGui.SetCursorPos(new Vector2(textX, dateY));
            ImGui.TextColored(Theme.Muted, $"{local:ddd d MMM} · {local:h:mm tt}");
            var dateEnd = ImGui.GetItemRectMax().X;

            customizeSituation = situation;
            heroCustomize = true;
            var customizeWidth = ImGui.CalcTextSize("Customize").X + (style.FramePadding.X * 2);
            if (ImGui.GetWindowPos().X + left + ImGui.GetContentRegionAvail().X - customizeWidth > eyebrowEnd + style.ItemSpacing.X)
            {
                ImGui.SetCursorPos(new Vector2(left, top));
                ImGui.SetCursorPosY(top);
                DrawCustomizeLink(rightAligned: true);
            }

            // Chips on the date's line, their words on its baseline (Renomaly, 2026-12-17). When they don't all fit,
            // the least important go first (deposited, then entries, then refund collected), so "All caught up" or
            // "N need attention" stays. If even that doesn't fit, the chips get a row of their own (QA on PR 67).
            var shown = chips.ToList();
            float Width(List<(string Text, Vector4 Color, int Keep)> list) =>
                list.Sum(c => Widgets.PillWidth(c.Text)) + (style.ItemSpacing.X * Math.Max(0, list.Count - 1));
            var right = ImGui.GetWindowPos().X + left + ImGui.GetContentRegionAvail().X;
            while (shown.Count > 1 && right - Width(shown) <= dateEnd + style.ItemSpacing.X)
            {
                shown.Remove(shown.MinBy(c => c.Keep));
            }

            var below = top + big + style.ItemSpacing.Y;
            if (shown.Count > 0)
            {
                var onDateLine = right - Width(shown) > dateEnd + style.ItemSpacing.X;
                var x = onDateLine ? right - Width(shown) - ImGui.GetWindowPos().X : left;
                var y = onDateLine ? dateY - (3 * scale) : below;
                if (!onDateLine)
                {
                    // Their own row: every chip that fits the width, most important first.
                    shown = [.. chips.OrderByDescending(c => c.Keep)];
                    while (shown.Count > 1 && Width(shown) > right - ImGui.GetWindowPos().X - left)
                    {
                        shown.RemoveAt(shown.Count - 1);
                    }
                }

                foreach (var chip in shown)
                {
                    ImGui.SetCursorPos(new Vector2(x, y));
                    Widgets.Pill(chip.Text, chip.Color);
                    x += Widgets.PillWidth(chip.Text) + style.ItemSpacing.X;
                }

                if (!onDateLine)
                {
                    below = ImGui.GetCursorPosY();
                }
            }

            ImGui.SetCursorPos(new Vector2(left, below));
            Widgets.ProgressLine(state.Progress, color);
        }, Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 3f));


        var when = kind switch
        {
            HeroCountdownKind.EntriesClose => "Entries close",
            HeroCountdownKind.NextEntryOpens => "Entries open",
            _ => "Results close",
        };
        if (ClickLastItem($"{when} {LongLocal(state.PhaseEndsAt)}\n\nClick to open the schedule."))
        {
            Navigate(NavTarget.Open(MainTab.Schedule));
        }
    }

    /// <summary>A red banner on every tab while saving fails, with what's at risk and a Try again button.</summary>
    private void DrawSaveProblem()
    {
        var problems = plugin.Store.SaveHealth.Problems;
        if (problems.Count == 0)
        {
            return;
        }

        var since = problems.Min(p => p.Since);
        var lines = problems.Select(p =>
            $"Saving {Core.Storage.SaveHealth.NameOf(p.File)} is failing: {p.Reason}. Your {Core.Storage.SaveHealth.WhatsAtRisk(p.File)} since {since.ToLocalTime().ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture)} may be lost if the game closes.").ToList();
        var height = Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * (2.4f + (lines.Count * 2f)));
        AutoCard("##save-problem", Theme.Surface3, () =>
        {
            ImGui.TextColored(Theme.Danger, "EstateKeeper can't save right now");
            ImGui.PushTextWrapPos(0);
            foreach (var line in lines)
            {
                ImGui.TextColored(Theme.Text, line);
            }

            ImGui.PopTextWrapPos();
            if (ImGui.SmallButton("Try again"))
            {
                plugin.Store.Save();
                plugin.Store.SaveHistoryNow();
            }

            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, "EstateKeeper also retries every minute.");
        }, height);
        ImGuiHelpers.ScaledDummy(4f);
    }
}
