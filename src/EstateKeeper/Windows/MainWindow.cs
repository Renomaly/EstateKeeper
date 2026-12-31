using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The main EstateKeeper window: three places (House Hunt, Homes, Shopping) and their pages, pinned over scrolling content.
/// </summary>
internal sealed partial class MainWindow : FoldingWindow
{
    private const string PredictionsLoadingText = "Working out predictions from your lottery history. Odds and expected entries appear in a moment.";

    private readonly Plugin plugin;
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
        : base("EstateKeeper###EstateKeeperMain", "EstateKeeper")
    {
        this.plugin = plugin;
        browsePrices = new BrowsePrices(plugin);
        BgAlpha = 0.98f;

        // No Dalamud ≡ window menu: its options live in Settings › Appearance (Renomaly, 2026-12-14).
        WindowOptions.NoMenu(this);
        Details = new PlotDetailsWindow(DrawDetailsWindow) { Colours = HuntPalette };
        Layout = new LayoutWindow(DrawLayoutWindow) { Colours = LayoutColours };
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

    // What is worked out before the window first shows, a part in each frame; how many of them are left, and whether its header
    // has been drawn once.
    private const int Preparations = 5;
    private int toPrepare = Preparations;
    private bool headerReady;

    /// <summary>
    /// Whether the window shows in this frame. The first time, what the pages show is worked out before that, a part in
    /// each frame: .NET compiles much of it as it runs, and everything in one frame held the game up for longer (DalamudQA
    /// saw 113 to 122 ms on PRs 119 and 123).
    /// </summary>
    public override bool DrawConditions()
    {
        if (!base.DrawConditions())
        {
            return false;
        }

        if (toPrepare == 0)
        {
            return true;
        }

#if DEV_BUILD || QA_BUILD
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        var now = DateTimeOffset.UtcNow;
        var state = plugin.Store.Clock.StateAt(now);
        switch (--toPrepare)
        {
            case 4:
                // What the notes say about gardens takes longer than the rest of them together, so it has two frames of its own.
                foreach (var home in plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared))
                {
                    GardenOf(home, plugin.GardenTime.Now);
                }

                break;
            case 3:
                if (Features.Gardening)
                {
                    GardensNow();
                }

                break;
            case 2:
                RefreshPlaceNotes(state, now);
                break;
            case 1:
                WorkOutHunt(state, now);
                break;
            default:
                if (page == MainTab.Shopping)
                {
                    // Its plan, a third of what the page takes.
                    RefreshShoppingListPreview();
                }

                break;
        }

#if DEV_BUILD || QA_BUILD
        PerfNote($"main window first opening, part {Preparations - toPrepare}", started);
#endif
        return false;
    }

    // The places where a page has stopped already, whether one stopped in this frame, and whether the window has shown a whole
    // page yet.
    private readonly HashSet<string> stops = [];
    private bool stopped;
    private bool pageReady;

    /// <summary>
    /// A place where a page stops the first time it's drawn, to go on from there a frame later. .NET compiles what a page uses
    /// the first time it runs, which for a whole page at once held the game up for more than 100 ms. A few shorter frames
    /// aren't felt.
    /// </summary>
    /// <param name="place">The place's own name.</param>
    /// <returns>Whether the page goes on.</returns>
    private bool GoesOn(string place)
    {
        if (!stops.Add(place))
        {
            return true;
        }

        stopped = true;
        return false;
    }

    public override void PreDraw()
    {
        WindowOptions.Apply(this, plugin.Configuration, BaseFlags);
        if (page == MainTab.Decorate && !SettleHomePage())
        {
            // Before the page takes its home's colours. With nothing to open, Your homes says how to start.
            OpenPage(MainTab.Estates);
        }

        if (!Features.Gardening && Places.Of(page) == MainPlace.Gardening)
        {
            OpenPage(MainTab.Overview);
        }

        if (page == MainTab.Garden && GardenHome is null)
        {
            OpenPage(MainTab.Gardens);
        }

        base.PreDraw();
    }

    // Whether a popup (a right-click or ••• menu) was open when this frame began. Choosing a menu item closes the popup
    // during the frame, and that same click must not also reach the row or card under it (Renomaly, 2026-12-11).
    private static bool popupAtFrameStart;

    /// <summary>A left click meant for the row or card under the mouse, not one that just chose a menu item.</summary>
    private static bool RowClick() => !popupAtFrameStart && ImGui.IsMouseClicked(ImGuiMouseButton.Left);

    /// <summary>Gets the colours of the open page, for what stands beside the window.</summary>
    internal Palette? PageLook => PageColours;

    /// <summary>Gets the game's window, or null when this one was taken out of it.</summary>
    internal (Vector2 At, Vector2 Size)? OnScreen => Screen;

    private int mainFocusedFrame = -1;
    private bool settingsOnTop;

    // Whether the window being drawn is narrow enough for the small windows' header and margins.
    private static bool SmallWindow => HeaderShape.WidthOf(ImGui.GetWindowWidth() / ImGuiHelpers.GlobalScale) != WindowWidth.Wide;

    protected override void DrawWindow()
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

        popupAtFrameStart = Question.AnyOpen || ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
        using var contentStyle = Theme.PushContent();
        if (Folded)
        {
            DrawBar("window", HuntNight);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var state = plugin.Store.Clock.StateAt(now);

        RefreshPlaceNotes(state, now);
        RefreshHunt(state, now);
        mainWindow = ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;
        if (WinToShow(now) is { } win)
        {
            // The window is up already when this closes, and stays up.
            (headerReady, pageReady) = (true, true);
            DrawWin(win, now);
            return;
        }

        // The page scrolls under the header, over the window's full width.
        DrawHeader(state, now);
        if (!headerReady)
        {
            // The first time the header has a frame to itself too. Nothing shows until the page is whole.
            headerReady = true;
            ImGuiP.GetCurrentWindow().Hidden = true;
#if DEV_BUILD || QA_BUILD
            PerfNote("main window first header", headerStarted);
#endif
            return;
        }

        var window = ImGuiP.GetCurrentWindow();
        stopped = false;

        var side = SmallWindow ? 18 : 32;
        using var padding = Dalamud.Interface.Utility.Raii.ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(side, 12) * ImGuiHelpers.GlobalScale);

        // These pages fill the window and scroll their parts by themselves.
        var still = page is MainTab.Overview or MainTab.Plots or MainTab.Planner or MainTab.Shopping or MainTab.Decorate or MainTab.Browse or MainTab.Owned || Places.Of(page) == MainPlace.Gardening ? ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse : ImGuiWindowFlags.None;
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
        if (!plugin.Store.PredictionsReady && page is MainTab.Overview or MainTab.Plots or MainTab.Planner)
        {
            Widgets.Hint(PredictionsLoadingText);
            ImGuiHelpers.ScaledDummy(2f);
        }

#if DEV_BUILD || QA_BUILD
        // Dev and QA builds name the tab behind a slow frame, to find the 190-260 ms first-open hitches DalamudQA saw on
        // Decorate and Shopping (open live checks, 2026-12-19). Never in a released build.
        var drawStarted = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        if (page != MainTab.Shopping)
        {
            // Coming back, Shopping shows its lists again and not an old search.
            quickBuy = string.Empty;
        }

        var (pageFrom, pageSize) = (ImGui.GetWindowPos(), ImGui.GetWindowSize());
        switch (page)
        {
            case MainTab.Overview: DrawHunt(now, state); break;
            case MainTab.Lottery: DrawPastLotteries(now, state); break;
            case MainTab.Plots: DrawPlots(); break;
            case MainTab.Planner: DrawPlan(now, state); break;
            case MainTab.Estates: DrawYourHomes(now); break;
            case MainTab.Decorate: DrawHomePage(now); break;
            case MainTab.Browse: DrawBrowse(); break;
            case MainTab.Owned: DrawEverythingOwned(); break;
            case MainTab.Gardens: DrawGardensToday(plugin.GardenTime.Now); break;
            case MainTab.GardenPlans: DrawGardenPlans(plugin.GardenTime.Now); break;
            case MainTab.Research: DrawResearch(plugin.GardenTime.Now); break;
            case MainTab.Guide: DrawGuide(plugin.GardenTime.Now); break;
            case MainTab.GrowNew: DrawGrowNew(plugin.GardenTime.Now); break;
            case MainTab.Garden: DrawOneGarden(plugin.GardenTime.Now); break;
            case MainTab.AddressBook: DrawDirectory(now); break;
            case MainTab.Shopping: DrawShopping(); break;
            default: DrawAllDates(now); break;
        }

        if (still == ImGuiWindowFlags.None)
        {
            DrawFootView();
        }

        plugin.Caretaker.Light.DrawOver(Place.At, pageFrom, pageFrom + pageSize);

#if DEV_BUILD || QA_BUILD
        var drawMs = System.Diagnostics.Stopwatch.GetElapsedTime(drawStarted).TotalMilliseconds;
        if (drawMs >= 50)
        {
            Plugin.Log.Information($"[perf] tab {(int)page} ({page}) drew in {drawMs:F0} ms");
        }
#endif

        DrawPlotHistory(now);
        ExpireFocus();
        pageReady |= !stopped;
        window.Hidden |= !pageReady;
    }

    private static string LongLocal(DateTimeOffset instant)
    {
        var local = TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.Local);
        return $"{local:dddd, d MMMM}, {local:h:mm tt}";
    }

    private readonly Core.Storage.SaveBanner saveBanner = new();
    private float saveBannerHeight;

    /// <summary>A red banner on every tab while saving fails, with what's at risk and a Try again button.</summary>
    private void DrawSaveProblem()
    {
        var problems = plugin.Store.SaveHealth.Problems;
        var inUse = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)
            && (ImGui.GetIO().MouseDelta != System.Numerics.Vector2.Zero || ImGui.IsMouseDown(ImGuiMouseButton.Left) || ImGui.IsMouseReleased(ImGuiMouseButton.Left));
        if (!saveBanner.Update(problems.Count > 0, inUse, DateTimeOffset.UtcNow))
        {
            return;
        }

        if (problems.Count == 0)
        {
            // Solved, but the mouse is busy on the page: keep the banner's place until it rests.
            AutoCard("##save-problem", Theme.Surface3, () => ImGui.TextColored(Theme.Good, "EstateKeeper is saving again"), saveBannerHeight);
            ImGuiHelpers.ScaledDummy(4f);
            return;
        }

        var since = problems.Min(p => p.Since);
        var lines = problems.Select(p =>
            $"Saving {Core.Storage.SaveHealth.NameOf(p.File)} is failing: {p.Reason}. Your {Core.Storage.SaveHealth.WhatsAtRisk(p.File)} since {since.ToLocalTime().ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture)} may be lost if the game closes.").ToList();
        var height = saveBannerHeight = Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * (2.4f + (lines.Count * 2f)));
        AutoCard("##save-problem", Theme.Surface3, () =>
        {
            ImGui.TextColored(Theme.Lost, "EstateKeeper can't save right now");
            ImGui.PushTextWrapPos(0);
            foreach (var line in lines)
            {
                ImGui.TextColored(Theme.Text, line);
            }

            ImGui.PopTextWrapPos();
            if (Widgets.SmallButton("Try again"))
            {
                plugin.Store.Save(patient: true);
                plugin.Store.SaveHistoryNow();
                if (plugin.Store.SaveHealth.Problems.Count == 0)
                {
                    saveBanner.Close();
                }
            }

            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, "EstateKeeper also retries every 10 seconds.");
        }, height);
        ImGuiHelpers.ScaledDummy(4f);
    }
}
