using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings, in a window of its own (Renomaly approved the Daylight mock-ups, 2026-12-23): eight pages in a side list,
/// each with its tabs beside its title and one setting to a row. In the smallest window the title opens the list of pages
/// instead. The search finds a row and lights it up.
/// </summary>
internal sealed partial class ConfigWindow : FoldingWindow
{
    /// <summary>The Settings pages, in the side list's order.</summary>
    internal enum Page
    {
        Housing,
        Notifications,
        Homes,
        Gardening,
        Shopping,
        Appearance,
        Integrations,
        DataPrivacy,
        Help,
    }

    /// <summary>How much room the window has.</summary>
    private enum Room
    {
        /// <summary>A side list with the search in it, and choices side by side.</summary>
        Wide,

        /// <summary>A smaller side list, and choices in drop-down lists.</summary>
        Small,

        /// <summary>No side list.</summary>
        Smallest,
    }

    // The words about a page show when the mouse is over its name, and beside the title of a page without tabs.
    private static readonly (string Name, FontAwesomeIcon Icon, string About, string[] Tabs)[] Pages =
    [
        ("Housing", FontAwesomeIcon.Home, "Your worlds, your characters and the lottery's schedule", ["Worlds", "Characters", "Schedule"]),
        ("Notifications", FontAwesomeIcon.Bell, "What EstateKeeper tells you about, and how", ["Lottery", "Homes", "Delivery"]),
        ("Homes", FontAwesomeIcon.Couch, "How projects count what you own", []),
        ("Gardening", FontAwesomeIcon.Seedling, "The garden button on the game screen", []),
        ("Shopping", FontAwesomeIcon.ShoppingCart, "What every shopping run starts with. A run's own plan can change some of it.", ["Purchasing", "Travel", "Retainers", "Pricing"]),
        ("Appearance", FontAwesomeIcon.Image, "How EstateKeeper's windows look and behave", []),
        ("Integrations", FontAwesomeIcon.Plug, "Services EstateKeeper reads from, and plugins it works with", ["Data services", "Companion plugins"]),
        ("Data and privacy", FontAwesomeIcon.ShieldAlt, "What EstateKeeper keeps, where, and how to check it", ["Privacy", "Storage", "Diagnostics"]),
        ("Help and about", FontAwesomeIcon.QuestionCircle, "How EstateKeeper works, and where to get help", ["About", "Getting started", "Predictions", "Changelog", "Support"]),
    ];

    private const string PageMenu = "##page-menu";

    private readonly Plugin plugin;
    private readonly int[] tabs = new int[Pages.Length];
    private Page page;
    private Room room;
    private bool resetScroll;

    public ConfigWindow(Plugin plugin)
        : base("EstateKeeper Settings###EstateKeeperConfig", "Settings", WindowHeader.Flags)
    {
        this.plugin = plugin;
        BgAlpha = 0.98f;
        WindowOptions.NoMenu(this);
        Size = new Vector2(640, 460);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(480, 360),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    private Configuration Config => plugin.Configuration;

    private ref int Tab => ref tabs[(int)page];

    // Renomaly, 2026-12-17: Settings opened behind other windows. BringToFront alone isn't reliable for a window that
    // is only just opening, so focus it as it draws, as the shopping beta warning does.
    private bool focus;

    /// <summary>Opens Settings in front of every other window.</summary>
    internal void Raise()
    {
        OpenWhole();
        focus = true;
    }

    public override void PreDraw()
    {
        Flags = WindowHeader.Flags;
        base.PreDraw();
        if (focus)
        {
            focus = false;
            ImGui.SetNextWindowFocus();
        }
    }

    /// <summary>Gets the last frame Settings had focus, to tell whether it sits above the main window.</summary>
    internal int LastFocusedFrame { get; private set; } = -1;

    /// <summary>Opens Settings on a page and tab, optionally opening a fold and flashing one row.</summary>
    internal void Open(Page target, int tab = -1, string? flash = null, string? fold = null)
    {
        if (page != target)
        {
            resetScroll = true;
        }

        page = target;
        if (tab >= 0)
        {
            tabs[(int)target] = tab;
        }

        if (fold is not null)
        {
            openFolds.Add(fold);
        }

        flashLabel = flash;
        flashAt = ImGui.GetTime();
        flashScroll = flash is not null;
        Raise();
    }

    /// <summary>Opens Settings where worlds are added, from "Add a world" on This cycle.</summary>
    internal void OpenWorlds() => Open(Page.Housing, 0, "Add a world");

    /// <summary>Opens Settings on the Shopping page, from "Turn it on in Settings".</summary>
    internal void OpenShopping() => OpenShopping(0, "Automatic shopping");

    /// <summary>Opens Settings on one of the tabs of Shopping, at a row.</summary>
    internal void OpenShopping(int tab, string row) => Open(Page.Shopping, tab, row);

    /// <summary>Opens Settings on the Appearance page, from "More in Settings" behind the picture button.</summary>
    internal void OpenAppearance() => Open(Page.Appearance);

    /// <summary>Opens Settings on one of the tabs of Notifications.</summary>
    internal void OpenNotifications(int tab) => Open(Page.Notifications, tab);

    /// <summary>Opens Help and about › Predictions at "Reading the numbers", from the ? beside a plot's projections.</summary>
    internal void OpenPredictionsHelp() => Open(Page.Help, 2, "Reading the numbers", "help-reading");

    protected override void DrawWindow()
    {
        if (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
        {
            LastFocusedFrame = ImGui.GetFrameCount();
        }

        using var contentStyle = Theme.PushContent();
        if (Folded)
        {
            DrawBar("settings");
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        room = (ImGui.GetWindowWidth() / scale) switch { >= 800 => Room.Wide, >= 560 => Room.Small, _ => Room.Smallest };
        DrawWindowHeader();

        var below = ImGui.GetCursorPos();
        var size = ImGui.GetWindowSize() - below;
        var list = scale * room switch { Room.Wide => 236, Room.Small => 186, _ => 0 };
        if (list > 0)
        {
            DrawSideList(new Vector2(list, size.Y));
            ImGui.SetCursorPos(below + new Vector2(list, 0));
        }

        var pad = room switch { Room.Wide => new Vector2(29, 17), Room.Small => new Vector2(20, 12), _ => new Vector2(18, 11) };
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, pad * scale);
        using var content = ImRaii.Child("##content", new Vector2(size.X - list, size.Y), false, ImGuiWindowFlags.AlwaysUseWindowPadding);
        padding.Pop();
        if (!content)
        {
            return;
        }

        if (resetScroll)
        {
            ImGui.SetScrollY(0);
            resetScroll = false;
        }

        if (page == Page.Gardening && !HasGardens)
        {
            page = Page.Housing;
        }

        DrawTitle();
        switch (page)
        {
            case Page.Housing: DrawHousing(); break;
            case Page.Notifications: DrawAlerts(); break;
            case Page.Homes: DrawHomes(); break;
            case Page.Gardening: DrawGardening(); break;
            case Page.Shopping: DrawShopping(); break;
            case Page.Appearance: DrawAppearance(); break;
            case Page.Integrations: DrawIntegrations(); break;
            case Page.DataPrivacy: DrawDataPrivacy(); break;
            default: DrawHelp(); break;
        }

        ImGuiHelpers.ScaledDummy(6f);
    }

    private void DrawWindowHeader()
    {
        // The wide side list has the search in it. A smaller window has a button for it.
        List<WindowHeader.Button> buttons = room == Room.Wide ? [] : [new("search", FontAwesomeIcon.Search, "Search settings", 13)];
        if (CanFold)
        {
            buttons.Add(MinimiseButton);
        }

        buttons.Add(WindowHeader.Close);
        var clicked = WindowHeader.DrawSea("settings", "Settings", "Saved as you change them", [.. buttons]);
        FoldOn(clicked, ImGui.GetCursorPosY() / ImGuiHelpers.GlobalScale);
        switch (clicked?.Id)
        {
            case "search":
                ImGui.OpenPopup(SearchMenu);
                break;
            case "close":
                IsOpen = false;
                break;
        }

        DrawSearchMenu();
    }

    private void OpenPage(Page target)
    {
        if (page != target)
        {
            page = target;
            resetScroll = true;
        }
    }

    // Gardening is there once EstateKeeper knows of a garden.
    private IEnumerable<int> PagesShown() => Enumerable.Range(0, Pages.Length).Where(i => i != (int)Page.Gardening || HasGardens);

    // Without automatic gardening there's only the button to set.
    private string About(Page about) =>
        about == Page.Gardening && plugin.Gardener.Possible ? "What automatic gardening does, and the garden button" : Pages[(int)about].About;

    /// <summary>The pages, with the search above them in a wide window.</summary>
    private void DrawSideList(Vector2 size)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var wide = room == Room.Wide;
        var at = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddRectFilled(at, at + size, ImGui.GetColorU32(Theme.Surface), 12 * scale, ImDrawFlags.RoundCornersBottomLeft);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(wide ? 14 : 10, wide ? 14 : 12) * scale);
        using var list = ImRaii.Child("##pages", size, false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar);
        padding.Pop();
        if (!list)
        {
            return;
        }

        if (wide)
        {
            SearchInput(-1);
            ImGuiHelpers.ScaledDummy(2f);
            if (search.Trim().Length > 0)
            {
                DrawResults();
                return;
            }
        }

        var width = ImGui.GetContentRegionAvail().X;
        foreach (var i in PagesShown())
        {
            var row = ImGui.GetCursorScreenPos();
            DrawPageName(i, width, (wide ? 38 : 34) * scale);
            ImGui.SetCursorScreenPos(row + new Vector2(0, (wide ? 41 : 35) * scale));
        }
    }

    /// <summary>One page in the side list or in the title's menu. Returns true when it's clicked.</summary>
    private bool DrawPageName(int i, float width, float height)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var (name, icon, _, _) = Pages[i];
        var about = About((Page)i);
        var top = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##nav-{i}", new Vector2(width, height));
        if (clicked)
        {
            OpenPage((Page)i);
        }

        var chosen = i == (int)page;
#if QA_BUILD
        Qa.QaProbe.MarkItem($"settings.{(Page)i}", chosen ? "selected" : null);
#endif
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        if (chosen || hovered)
        {
            draw.AddRectFilled(top, top + new Vector2(width, height), ImGui.GetColorU32(chosen ? Theme.Surface2 : Theme.WithAlpha(Theme.Surface2, 0.45f)), 10 * scale);
        }

        // The icons stand in a column of their own, so every name starts at the same place (Renomaly, 2026-12-16).
        var pen = new Lettering(draw, top);
        var (font, line) = (chosen ? plugin.Fonts.Strong : plugin.Fonts.Body, height / scale);
        pen.Icon(icon, 19, line / 2, 14, chosen ? Theme.Text : Theme.Muted);
        pen.Write(font, 39, 0, line, Theme.Text, name);
        Widgets.Outline(top, top + new Vector2(width, height), 10 * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(about);
        }

        return clicked;
    }

    /// <summary>The page's name, with its tabs or a few words about it at the right. Without a side list it opens one.</summary>
    private void DrawTitle()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var (name, _, _, labels) = Pages[(int)page];
        var about = page == Page.Appearance ? "Any home can have its own, from the picture button" : About(page);
        var fonts = plugin.Fonts;
        var (font, high, below, between) = room switch
        {
            Room.Wide => (fonts.Hero, 31.4f, 11f, 21f),
            Room.Small => (fonts.Heading, 26.4f, 7f, 17f),
            _ => (fonts.Stat, 25f, 7f, 14f),
        };
        var at = ImGui.GetCursorScreenPos();
        var avail = ImGui.GetContentRegionAvail().X;
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var width = pen.Write(font, 0, 0, high, Theme.Pale, name);
        if (room == Room.Smallest)
        {
            pen.Icon(FontAwesomeIcon.ChevronDown, width + 14, (high / 2) + 1, 11, Theme.Pale);
            width += 22;
            if (ImGui.InvisibleButton("##page-title", new Vector2(width, high) * scale))
            {
                ImGui.OpenPopup(PageMenu);
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            Widgets.Outline(at, at + (new Vector2(width, high) * scale), 4 * scale);
            DrawPageMenu(at + new Vector2(-6 * scale, (high + 4) * scale));
        }

        width *= scale;
        var next = at + new Vector2(0, (high + below) * scale);
        if (labels.Length == 0)
        {
            ImGui.SetCursorScreenPos(next);
            var note = Widgets.NoteWidth(about);
            if (width + (24 * scale) + note <= avail)
            {
                pen.Right(fonts.Note, avail / scale, 0, high + 2, Theme.Muted, about);
            }

            return;
        }

        // Beside the title when they fit there, also with a scrollbar: opening a part of the page mustn't move them.
        // Shopping's tabs keep the name DalamudQA knows them by.
        var id = page == Page.Shopping ? "shopping-tabs" : $"tabs-{page}";
        var tabsWidth = Widgets.TabsWidth(labels, between);
        var bar = ImGui.GetScrollMaxY() > 0 ? 0 : ImGui.GetStyle().ScrollbarSize;
        if (width + (24 * scale) + tabsWidth <= avail - bar)
        {
            ImGui.SetCursorScreenPos(at + new Vector2(avail - tabsWidth, (((high - 10) * scale) - ImGui.GetTextLineHeight()) / 2));
            Widgets.UnderlineTabs(id, labels, ref Tab, between: between);
            ImGui.SetCursorScreenPos(next);
        }
        else
        {
            // A little closer together where that keeps them on one line.
            var spare = (avail - Widgets.TabsWidth(labels, 0)) / scale / (labels.Length - 1);
            ImGui.SetCursorScreenPos(at + new Vector2(0, (high + 1) * scale));
            Widgets.UnderlineTabs(id, labels, ref Tab, between: spare < 7 ? between : Math.Min(between, MathF.Floor(spare)));
        }
    }

    private void DrawPageMenu(Vector2 at)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowPos(at, ImGuiCond.Always);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(8) * scale);
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(0, 1) * scale);
        using var menu = Widgets.Popup(PageMenu);
        if (!menu)
        {
            return;
        }

        foreach (var i in PagesShown())
        {
            if (DrawPageName(i, 196 * scale, 34 * scale))
            {
                ImGui.CloseCurrentPopup();
            }
        }
    }
}
