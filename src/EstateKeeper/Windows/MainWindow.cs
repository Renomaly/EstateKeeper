using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>
/// The main EstateKeeper window: three places (House hunt, Homes, Shopping) and their pages, pinned over scrolling content.
/// The calendar button beside Settings opens the Schedule, and opens the page you were on when it's clicked again.
/// </summary>
internal sealed partial class MainWindow : Window
{
    private const string PredictionsLoadingText = "Working out predictions from your lottery history. Odds and expected entries appear in a moment.";

    private readonly Plugin plugin;
    private IDisposable? style;
#if TEST_COMMANDS

    /// <summary>Gets the open page's name, for DalamudQA's state snapshot.</summary>
    internal string QaTabName => page.ToString();

    /// <summary>Gets the open place's name, for DalamudQA's state snapshot.</summary>
    internal string QaPlaceName => Places.Of(page).ToString();

    /// <summary>Opens a page by the name in the snapshot, for DalamudQA.</summary>
    /// <param name="name">Such as "Decorate".</param>
    /// <returns>Whether there is such a page.</returns>
    internal bool QaOpenPage(string name)
    {
        if (!Enum.TryParse<MainTab>(name, out var next) || next.ToString() != name)
        {
            return false;
        }

        OpenPage(next);
        return true;
    }
#endif

    public MainWindow(Plugin plugin)
        : base("EstateKeeper###EstateKeeperMain")
    {
        this.plugin = plugin;
        BgAlpha = 0.98f;

        // No Dalamud ≡ window menu: its options live in Settings › Appearance (Renomaly, 2026-12-14).
        WindowOptions.NoMenu(this);
        Details = new PlotDetailsWindow(DrawDetailsWindow) { Closed = () => simulating = false, Colours = HuntPalette };
        GoToOpeningPage();

        // Only the page scrolls; the places and pages stay put.
        Flags = BaseFlags;
        Size = new Vector2(560, 680);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(460, 480),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    // The header stands where the title bar was. Only the page under it scrolls.
    private const ImGuiWindowFlags BaseFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

    public override void PreDraw()
    {
        RespectCloseHotkey = EscapeKey.ClosesWindows;
        WindowOptions.Apply(this, plugin.Configuration, BaseFlags);
        if (page == MainTab.Decorate)
        {
            // Before the page takes its project's colours.
            RestoreDecorProject();
        }

        style = Theme.Push(PagePalette(), ownHeader: true);
    }

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    // Whether a popup (a right-click or ••• menu) was open when this frame began. Choosing a menu item closes the popup
    // during the frame, and that same click must not also reach the row or card under it (Renomaly, 2026-12-11).
    private static bool popupAtFrameStart;

    /// <summary>A left click meant for the row or card under the mouse, not one that just chose a menu item.</summary>
    private static bool RowClick() => !popupAtFrameStart && ImGui.IsMouseClicked(ImGuiMouseButton.Left);

    private int mainFocusedFrame = -1;
    private bool settingsOnTop;

    // Whether the window being drawn is narrow enough for the small windows' header and margins.
    private static bool SmallWindow => HeaderShape.WidthOf(ImGui.GetWindowWidth() / ImGuiHelpers.GlobalScale) != WindowWidth.Wide;

    public override void Draw()
    {
#if DEV_BUILD || QA_BUILD
        // With the tab line below, splits a first-open hitch into the header and tabs, then the tab itself.
        var headerStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif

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

        // The page scrolls under the header, over the window's full width.
        DrawHeader(state, now);
        var side = SmallWindow ? 18 : 32;
        using var padding = Dalamud.Interface.Utility.Raii.ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(side, 12) * ImGuiHelpers.GlobalScale);

        // A page with a list beside it fills the window, and scrolls its parts by itself.
        var still = page is MainTab.Shopping or MainTab.Decorate ? ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse : ImGuiWindowFlags.None;
        using var content = Dalamud.Interface.Utility.Raii.ImRaii.Child("##tab-content", ImGui.GetWindowSize() - ImGui.GetCursorPos(), false, ImGuiWindowFlags.AlwaysUseWindowPadding | still);
        padding.Pop();
        if (!content)
        {
            return;
        }

#if DEV_BUILD || QA_BUILD
        PerfNote("main window header and tabs", headerStarted);
#endif
        DrawSaveProblem();

        // The first projection builds in the background: say so instead of showing blank or "not enough data" odds.
        if (!plugin.Store.PredictionsReady && page is MainTab.Overview or MainTab.Lottery or MainTab.Plots or MainTab.Planner)
        {
            Widgets.Hint(PredictionsLoadingText);
            ImGuiHelpers.ScaledDummy(2f);
        }

#if DEV_BUILD || QA_BUILD
        // Dev and QA builds name the tab behind a slow frame, to find the 190-260 ms first-open hitches DalamudQA saw on
        // Decorate and Shopping (open live checks, 2026-12-19). Never in a released build.
        var drawStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        switch (page)
        {
            case MainTab.Overview:
                DrawNotices(now);
                DrawCycleRow(state, now);
                DrawOverview(now, state);
                break;
            case MainTab.Lottery: DrawEntries(now, state); break;
            case MainTab.Plots: DrawPlots(); break;
            case MainTab.Planner: DrawPlanner(now, state); break;
            case MainTab.Estates: DrawYourEstates(now); break;
            case MainTab.Decorate: DrawDecorate(); break;
            case MainTab.AddressBook: DrawDirectory(now); break;
            case MainTab.Shopping: DrawShopping(); break;
            default:
                Widgets.Heading("Schedule");
                ImGuiHelpers.ScaledDummy(2f);
                DrawSchedule(now);
                break;
        }

#if DEV_BUILD || QA_BUILD
        var drawMs = System.Diagnostics.Stopwatch.GetElapsedTime(drawStarted).TotalMilliseconds;
        if (drawMs >= 50)
        {
            Plugin.Log.Information($"[perf] tab {(int)page} ({page}) drew in {drawMs:F0} ms");
        }
#endif

        DrawPlotHistory(now);
        ExpireFocus();
    }

    private static string LongLocal(DateTimeOffset instant)
    {
        var local = TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.Local);
        return $"{local:dddd, d MMMM}, {local:h:mm tt}";
    }

    /// <summary>
    /// What this cycle means for the player, in a row under the header's countdown (Renomaly approved
    /// overview-round2-concept.png, 2026-12-14, and the Daylight mock-ups, 2026-12-23): their entries and deposits, and
    /// whether anything is left to do. It holds Customize too, and shows only while the countdown concerns the player.
    /// </summary>
    private void DrawCycleRow(LotteryState state, DateTimeOffset now)
    {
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
            // Nothing to do: a chip here instead of a card of its own (audit 2026-12-20, mock-up A).
            chips.Add(("✓ All caught up", Theme.Good, 3));
            heroCaughtUp = true;
        }

        if (chips.Count == 0)
        {
            return;
        }

        // When they don't all fit beside Customize, the least important go first (deposited, then entries, then refund
        // collected), so "All caught up" or "N need attention" stays.
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var room = ImGui.GetContentRegionAvail().X - Widgets.SmallButtonWidth("Customize") - spacing;
        while (chips.Count > 1 && chips.Sum(c => Widgets.PillWidth(c.Text)) + (spacing * (chips.Count - 1)) > room)
        {
            chips.Remove(chips.MinBy(c => c.Keep));
        }

        var at = ImGui.GetCursorPos();
        foreach (var chip in chips)
        {
            Widgets.Pill(chip.Text, chip.Color);
            ImGui.SameLine();
        }

        customizeSituation = situation;
        heroCustomize = true;
        ImGui.SetCursorPos(new Vector2(at.X, at.Y + ((Widgets.PillHeight - ImGui.GetTextLineHeight()) / 2)));
        DrawCustomizeLink(rightAligned: true);
        ImGui.SetCursorPos(new Vector2(at.X, at.Y + Widgets.PillHeight + ImGui.GetStyle().ItemSpacing.Y));
        ImGuiHelpers.ScaledDummy(2f);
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
            if (Widgets.SmallButton("Try again"))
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
