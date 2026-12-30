using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// A page with a list beside it, such as Shopping's lists or the homes and their projects (Renomaly approved the Daylight mock-ups,
/// 2026-12-23). A wide window has the list in a panel at its left. A smaller one gives the page the whole width, and the
/// open one's name has a small arrow that opens the same list under it. Every size here is at 100% UI scale.
/// </summary>
internal sealed partial class MainWindow
{
    private const string SideMenu = "##side-list";

    // A window this wide has the list beside the page.
    private const float BesideFrom = 980;

    // Whether the list stands beside the page that is being drawn, and what the menu under the name draws otherwise.
    private bool listBeside;

    // What the list is of. Homes and projects have their rows closer together.
    private SideKind sideKind;
    private Action? sideList;
    private IReadOnlyList<SideLink> sideLinks = [];

    // Set when a click in the list opens something else, so the menu it was in closes.
    private bool sidePicked;

    /// <summary>What the list beside a page is of. Each has its own width.</summary>
    private enum SideKind
    {
        /// <summary>What there is to shop for.</summary>
        Shopping,

        /// <summary>Homes and projects.</summary>
        Homes,

        /// <summary>The kinds of places furnishings can be in.</summary>
        Places,
    }

    /// <summary>A row of the list beside a page.</summary>
    /// <param name="Key">Its id.</param>
    /// <param name="Name">What it's called.</param>
    /// <param name="About">A few words under its name.</param>
    /// <param name="Brief">Fewer words, for when those don't fit.</param>
    /// <param name="Figure">The number at its right.</param>
    /// <param name="Gil">The gil under that number.</param>
    /// <param name="Chosen">Whether it's the open one.</param>
    /// <param name="Ticked">Whether it's ticked, or null for a row without a tick box.</param>
    /// <param name="Moves">Whether it can be dragged up and down.</param>
    /// <param name="Aside">A few words at its right in place of the number. Two-line rows only have room for one that's due.</param>
    /// <param name="Due">Whether those words say that something is due.</param>
    /// <param name="Tip">What it says when it's pointed at, or null for what doesn't fit on it.</param>
    /// <param name="Wide">Whether its picture is as wide as a house's. Minimal keeps the small ones.</param>
    /// <param name="Mark">An icon at its right in place of words that would cut its name off. Its tip has to say what it means.</param>
    private readonly record struct SideRow(string Key, string Name, string About, string? Brief, string Figure, string? Gil, bool Chosen, bool? Ticked = null, bool Moves = false, string? Aside = null, bool Due = false, string? Tip = null, bool Wide = false, FontAwesomeIcon? Mark = null);

    /// <summary>A row with only a name and a number, such as a page at the end of the list.</summary>
    /// <param name="Name">What it's called.</param>
    /// <param name="Figure">The number at its right.</param>
    /// <param name="Chosen">Whether it's the open one.</param>
    /// <param name="Open">Opens it.</param>
    /// <param name="Ink">The number's colour, or null for a quiet one.</param>
    /// <param name="Tip">What it says when it's pointed at.</param>
    private readonly record struct SideLink(string Name, string? Figure, bool Chosen, Action Open, Vector4? Ink = null, string? Tip = null);

    /// <summary>What the player did with a row: opened it, ticked it, or dragged it past a neighbour.</summary>
    private readonly record struct SideClick(bool Opened, bool Toggled, int Step);

    /// <summary>Draws a page and its list, over the window's full width.</summary>
    /// <param name="id">The page's id.</param>
    /// <param name="list">Draws the list's rows.</param>
    /// <param name="foot">A few words under the list.</param>
    /// <param name="page">Draws the page.</param>
    /// <param name="links">The pages at the list's end.</param>
    /// <param name="kind">What the list is of.</param>
    private void DrawBeside(string id, Action list, string? foot, Action page, IReadOnlyList<SideLink>? links = null, SideKind kind = SideKind.Shopping)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var window = ImGui.GetWindowSize();
        var wide = window.X / scale;
        var full = Theme.Display == DisplayOption.Immersive;
        listBeside = wide >= BesideFrom;
        sideKind = kind;
        sideList = list;
        sideLinks = links ?? [];

        // Both reach the header, unless a notice stands above them.
        var top = ImGui.GetCursorPosY() <= ImGui.GetCursorStartPos().Y + 1 ? 0 : ImGui.GetCursorPosY();
        var at = ImGui.GetWindowPos() + new Vector2(0, top);
        var room = new Vector2(window.X, window.Y - top);
        ImGui.PushClipRect(at, at + room, false);
        var side = !listBeside ? 0 : scale * (kind switch
        {
            SideKind.Homes => 282,
            SideKind.Places => full ? 262 : 244,
            _ => full ? 298 : 272,
        });
        if (listBeside)
        {
            DrawSidePanel(id, at, new Vector2(side, room.Y), foot);
        }

        // Beside the panel the page starts 6 px closer to it than it ends at the window's edge.
        var (x, y) = listBeside ? (32, full ? 14 : 10) : wide < 700 ? (18, 10) : (32, 12);
        var left = listBeside ? side - (6 * scale) : 0;
        ImGui.SetCursorScreenPos(at + new Vector2(left, 0));
        using (var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(x, y) * scale))
        {
            using var main = ImRaii.Child($"##{id}-page", new Vector2(room.X - left, room.Y), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            padding.Pop();
            if (main)
            {
                page();
            }
        }

        ImGui.PopClipRect();
    }

    private void DrawSidePanel(string id, Vector2 at, Vector2 size, string? foot)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(Theme.Surface), 12 * scale, ImDrawFlags.RoundCornersBottomLeft);

        // The rows end 12 px before the page. Their names stand under the header's words.
        var (left, above) = sideKind switch
        {
            SideKind.Homes => (20, 8),
            SideKind.Places => (22, 12),
            _ => (20, 11),
        };
        var width = size.X - ((left + 12) * scale);
        var words = foot is null ? [] : new Lettering(draw, at).Wrap(plugin.Fonts.Note, foot, (width / scale) - 20);
        var low = (words.Count > 0 ? (words.Count * NoteTall) + 21 : sideLinks.Count > 0 ? (sideLinks.Count * SideLinkTall) + 16 : 0) * scale;
        ImGui.SetCursorScreenPos(at + new Vector2((left - 12) * scale, 0));
        using (var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(12, above) * scale))
        {
            // The rows keep their width when there are more than fit, with the scrollbar beside them.
            ImGui.SetNextWindowContentSize(new Vector2(width, 0));
            using var list = ImRaii.Child($"##{id}-list", new Vector2(width + (24 * scale), size.Y - low), false, ImGuiWindowFlags.AlwaysUseWindowPadding);
            padding.Pop();
            if (list)
            {
                ImGui.SetScrollX(0);
                using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
                sideList?.Invoke();
            }
        }

        var line = at + new Vector2(left * scale, size.Y - low);
        if (low > 0)
        {
            Widgets.Rule(line, width);
        }

        if (words.Count > 0)
        {
            var pen = new Lettering(draw, line);
            for (var i = 0; i < words.Count; i++)
            {
                pen.Write(plugin.Fonts.Note, 10, 9 + (i * NoteTall), NoteTall, Theme.Muted, words[i]);
            }
        }
        else
        {
            ImGui.SetCursorScreenPos(line + new Vector2(0, 7 * scale));
            DrawSideLinks(width);
        }
    }

    private const float SideLinkTall = 25;
    private const float NoteTall = 18.9f;

    /// <summary>The pages at the list's end, one under the other.</summary>
    private void DrawSideLinks(float width)
    {
        foreach (var link in sideLinks)
        {
            DrawSideLink("side-list", link, width, SideLinkTall);
        }
    }

    /// <summary>Draws a row with only a name and a number.</summary>
    /// <param name="list">What DalamudQA calls the list it's in.</param>
    /// <param name="link">What it says.</param>
    /// <param name="width">How wide it is, in pixels.</param>
    /// <param name="tall">How tall it is, at 100% UI scale.</param>
    private void DrawSideLink(string list, in SideLink link, float width, float tall)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, tall * scale);
        var clicked = ImGui.InvisibleButton($"##{list}-link-{link.Name}", size);
#if TEST_COMMANDS
        Qa.TestHook.Press($"{list}.{link.Name}", ref clicked, link.Chosen);
#endif
        if (clicked)
        {
            link.Open();
            sidePicked = true;
        }

        var hovered = ImGui.IsItemHovered();
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        if (link.Chosen || hovered)
        {
            ImGui.GetWindowDrawList().AddRectFilled(at, at + size, ImGui.GetColorU32(link.Chosen ? Theme.Surface2 : Theme.WithAlpha(Theme.Surface2, 0.45f)), 9 * scale);
        }

        Widgets.Outline(at, at + size, 9 * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (link.Tip is { } tip)
            {
                Widgets.Tooltip(tip);
            }
        }

        var end = (width / scale) - 10;
        end = link.Figure is { } figure ? pen.Right(fonts.Body, end, 0, tall, link.Ink ?? Theme.Muted, figure) - 8 : end;
        var font = link.Chosen ? fonts.Strong : fonts.Body;
        pen.Write(font, 10, 0, tall, Theme.Text, pen.Fit(font, link.Name, end - 10));
        ImGui.SetCursorScreenPos(at + new Vector2(0, size.Y));
    }

    /// <summary>
    /// The name of what's open, at the page's top left. Without the list beside it, it has a small arrow and opens the list.
    /// Leaves the cursor where the next thing on that line goes.
    /// </summary>
    /// <param name="names">The name, then shorter ways to say it, for where there's less room.</param>
    /// <param name="width">The room for it, at 100% UI scale.</param>
    /// <param name="all">What it says when it's pointed at, or null for the name when that had to be shortened.</param>
    /// <returns>How high the line is, at 100% UI scale.</returns>
    private float DrawOpenName(IReadOnlyList<string> names, float width, string? all = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var (font, tall) = listBeside || ImGui.GetWindowWidth() >= 700 * scale ? (plugin.Fonts.Heading, 26.4f) : (plugin.Fonts.Stat, 22.5f);
        var at = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var arrow = listBeside ? 0 : 20;
        var shown = pen.Fit(font, names, Math.Max(40, width - arrow));
        var end = pen.Write(font, 0, 0, tall, Theme.Pale, shown);
        var size = new Vector2(end + arrow, tall) * scale;
        var open = ImGui.InvisibleButton("##open-name", size) && !listBeside;
#if TEST_COMMANDS
        Qa.TestHook.Press("side-list.name", ref open);
#endif
        if (ImGui.IsItemHovered())
        {
            if (!listBeside)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            if (all is not null || shown != names[0])
            {
                Widgets.Tooltip(all ?? names[0]);
            }
        }

        if (!listBeside)
        {
            pen.Icon(FontAwesomeIcon.ChevronDown, end + 13, (tall / 2) + 1, 11, Theme.Pale);
            Widgets.Outline(at, at + size, 4 * scale);
            if (open)
            {
                ImGui.OpenPopup(SideMenu);
            }

            DrawSideMenu(at + new Vector2(0, size.Y + (4 * scale)));
        }

        ImGui.SetCursorScreenPos(at + new Vector2(size.X + (8 * scale), 0));
        return tall;
    }

    private void DrawSideMenu(Vector2 at)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var width = 292 * scale;
        var low = ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - at.Y;
        ImGui.SetNextWindowPos(at, ImGuiCond.Appearing);
        ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0), new Vector2(width, Math.Max(220 * scale, low - (10 * scale))));
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(10, 10) * scale);
        using var popup = Widgets.Popup(SideMenu);
        padding.Pop();
        if (!popup)
        {
            return;
        }

        sidePicked = false;
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
        {
            sideList?.Invoke();
            if (sideLinks.Count > 0)
            {
                var room = ImGui.GetContentRegionAvail().X;
                Widgets.Rule(ImGui.GetCursorScreenPos() + (new Vector2(10, 9) * scale), room - (20 * scale));
                ImGui.Dummy(new Vector2(0, 14 * scale));
                DrawSideLinks(room);
            }
        }

        if (sidePicked)
        {
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>The name of a group of rows in the side list, after a thin line when asked.</summary>
    /// <param name="name">The name.</param>
    /// <param name="ruled">Whether a thin line goes above it.</param>
    /// <param name="count">How many rows it has, for at its right.</param>
    /// <param name="above">The room above it, without a line.</param>
    private void DrawSideGroup(string name, bool ruled = false, int count = 0, float above = 0)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        if (ruled)
        {
            var gap = Theme.Display == DisplayOption.Immersive ? 7 : 5;
            Widgets.Rule(at + (new Vector2(10, gap) * scale), width - (20 * scale));
            above = gap + 7;
        }

        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        pen.Write(plugin.Fonts.NoteStrong, 10, above, 18.9f, Theme.Pale, name);
        if (count > 0)
        {
            pen.Right(plugin.Fonts.Note, (width / scale) - 10, above, 18.9f, Theme.Muted, Figure(count));
        }

        ImGui.Dummy(new Vector2(width, (above + 22) * scale));
    }

    /// <summary>A row of the side list that does something, such as making a project: an icon where the others have their picture.</summary>
    /// <param name="key">What to call it for a test.</param>
    /// <param name="words">What it does.</param>
    /// <param name="icon">Its icon.</param>
    /// <returns>Whether it was clicked.</returns>
    private bool DrawSideAction(string key, string words, FontAwesomeIcon icon)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var (tall, side) = Theme.Display switch
        {
            DisplayOption.Immersive => (31f, SidePicture(32)),
            DisplayOption.Compact => (31f, SidePicture(28)),
            _ => (26f, SidePicture(22)),
        };
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, tall * scale);
        var clicked = ImGui.InvisibleButton($"##side-do-{key}", size);
        LightAct(key);
#if TEST_COMMANDS
        Qa.TestHook.Press($"side-list.{key}", ref clicked);
#endif
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.GetWindowDrawList().AddRectFilled(at, at + size, ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface2, 0.45f)), 10 * scale);
        }

        Widgets.Outline(at, at + size, 10 * scale);
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        pen.Icon(icon, 8 + (side / 2), tall / 2, 13, Theme.Text);
        pen.Write(plugin.Fonts.Medium, 8 + side + 10, 0, tall, Theme.Text, words);
        return clicked;
    }

    // How wide a house's picture is beside its name (Renomaly approved the mock-up, 2026-12-25). Minimal keeps the small round ones, for more words on its one line.
    private static float SidePicture(float tall) => Theme.Display == DisplayOption.Minimal ? tall : tall * 1.5f;

    /// <summary>Words in the side list where rows would be.</summary>
    private void DrawSideNote(string text, Vector4? colour = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        using var font = plugin.Fonts.Note.Push();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (10 * scale));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - (10 * scale));
        ImGui.TextColored(colour ?? Theme.Muted, text);
        ImGui.PopTextWrapPos();
        ImGui.Dummy(new Vector2(0, 4 * scale));
    }

    /// <summary>
    /// A row of the side list: a tick box when it has one, its picture, its name with a few words, and its figures. Shorter
    /// and on one line when the player wants more rows than pictures.
    /// </summary>
    /// <param name="row">What it says.</param>
    /// <param name="picture">Draws its picture, from a corner and with a size at 100% UI scale.</param>
    /// <param name="menu">Draws what a right click opens.</param>
    private SideClick DrawSideRow(in SideRow row, Action<Vector2, Vector2> picture, Action? menu = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (tall, side, two) = Theme.Display switch
        {
            DisplayOption.Immersive => (sideKind == SideKind.Homes ? 42f : 43f, 32f, true),
            DisplayOption.Compact => (36f, 28f, false),
            _ => (28f, 22f, false),
        };
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, tall * scale);
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var width = size.X / scale;
        var toggled = false;
        var onTick = false;
        var x = 8f;
        if (row.Ticked is { } ticked)
        {
            // The row's left end belongs to the tick box, the rest of it opens the row.
            toggled = ImGui.InvisibleButton($"##side-tick-{row.Key}", new Vector2(31, tall) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"side-list.tick.{row.Name}", ref toggled, ticked ? "ticked" : null);
#endif
            onTick = ImGui.IsItemHovered();
            Widgets.Outline(at, at + (new Vector2(31, tall) * scale), 8 * scale);
            ImGui.SameLine(0, 0);
            x += 28;
        }

        var opened = ImGui.InvisibleButton($"##side-{row.Key}", new Vector2(ImGui.GetContentRegionAvail().X, size.Y));
#if TEST_COMMANDS
        Qa.TestHook.Press($"side-list.{row.Name}", ref opened, row.Chosen);
#endif
        var hovered = ImGui.IsItemHovered();
        var step = 0;
        if (row.Moves && ImGui.IsItemActive() && !hovered && ImGui.GetMouseDragDelta(ImGuiMouseButton.Left).Y is var dragged && dragged != 0)
        {
            step = dragged < 0 ? -1 : 1;
        }

        var draw = ImGui.GetWindowDrawList();
        if (row.Chosen || hovered || onTick)
        {
            draw.AddRectFilled(at, at + size, ImGui.GetColorU32(row.Chosen ? Theme.Surface2 : Theme.WithAlpha(Theme.Surface2, 0.45f)), 10 * scale);
        }

        Widgets.Outline(at, at + size, 10 * scale);
        if (menu is not null)
        {
            ImGui.OpenPopupOnItemClick($"##side-menu-{row.Key}", ImGuiPopupFlags.MouseButtonRight);
        }

        if (row.Ticked is { } on)
        {
            Widgets.Tick(pen.At(8, (tall - 18) / 2), 18 * scale, on, onTick);
        }

        var across = row.Wide ? SidePicture(side) : side;
        picture(pen.At(x, (tall - side) / 2), new Vector2(across, side));
        x += across + 10;
        var name = row.Chosen ? fonts.Strong : fonts.Medium;
        var end = width - 10;
        string shown;
        var about = row.About;
        const float First = 19.2f, Second = 17.6f;
        var top = (tall - First - Second) / 2;
        if (row.Mark is { } mark)
        {
            pen.Icon(mark, end - 9, two ? top + (First / 2) + 1 : tall / 2, 14, Theme.Attention);
        }

        if (two)
        {
            var figure = row.Mark is null ? pen.Right(fonts.Strong, end, top, First, Theme.Text, row.Figure) : end - 18;
            var gil = row.Gil is { } amount ? pen.Right(fonts.Note, end, top + First, Second, Theme.Muted, amount) : end;
            if (row is { Due: true, Aside: { } due })
            {
                // Beside the words under the name, or beside the name when only that is short enough.
                var most = end - x - 8 - pen.Width(fonts.Note, due);
                var below = pen.Width(fonts.Note, about) <= most || pen.Width(name, row.Name) > most;
                var from = pen.Right(fonts.Note, end, below ? top + First : top, below ? Second : First, Theme.Attention, due);
                (figure, gil) = below ? (figure, from) : (from, gil);
            }

            shown = pen.Fit(name, row.Name, figure - x - 8);
            pen.Write(name, x, top, First, Theme.Text, shown);
            var room = gil - x - 8;
            about = pen.Fit(fonts.Note, row.Brief is { } brief && pen.Width(fonts.Note, about) > room ? brief : about, room);
            pen.Write(fonts.Note, x, top + First, Second, Theme.Muted, about);
        }
        else
        {
            var figure = row.Mark is not null ? end - 18
                : row.Aside is { } aside
                ? pen.Right(fonts.Note, end, 0, tall, row.Due ? Theme.Attention : Theme.Muted, aside)
                : pen.Right(fonts.Strong, end, 0, tall, Theme.Text, row.Figure);
            shown = pen.Fit(name, row.Name, figure - x - 8);
            pen.Write(name, x, 0, tall, Theme.Text, shown);
        }

        if (hovered || onTick)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        if (onTick)
        {
            Widgets.Tooltip(row.Ticked == true ? "Take this out of the trip." : "Shop for this on the same trip.");
        }
        else if (hovered && row.Tip is { } tip)
        {
            Widgets.Tooltip(tip);
        }
        else if (hovered && !two)
        {
            Widgets.Tooltip(string.Join('\n', new[] { shown == row.Name ? null : row.Name, row.About, row.Gil?.Replace(Lettering.Coin.ToString(), " gil", StringComparison.Ordinal) }.Where(t => !string.IsNullOrEmpty(t))));
        }
        else if (hovered && (shown != row.Name || about != row.About))
        {
            Widgets.Tooltip(string.Join('\n', new[] { shown == row.Name ? null : row.Name, about == row.About ? null : row.About }.OfType<string>()));
        }

        if (menu is not null)
        {
            using var popup = Widgets.Popup($"##side-menu-{row.Key}");
            if (popup)
            {
                using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 7) * scale);
                menu();
            }
        }

        sidePicked |= opened;
        ImGui.Dummy(new Vector2(0, sideKind == SideKind.Homes ? 0 : scale));
        return new SideClick(opened, toggled, step);
    }

    /// <summary>The picture of a project in a list: its home's district, or a drawing when it isn't for one yet.</summary>
    private void DrawProjectPicture(DecorProject? project, Vector2 at, float side)
    {
        if (project is not null && HomeOf(project) is { } home)
        {
            Widgets.Disc(home.District, at, side);
            return;
        }

        DrawPaperPicture(project is null ? FontAwesomeIcon.Heart : FontAwesomeIcon.DraftingCompass, at, side);
    }

    /// <summary>A project's picture in a list: its home, or a drawing when it isn't for one yet.</summary>
    /// <param name="project">The project, or null for the furnishings that are in none.</param>
    /// <param name="at">The picture's upper left corner on the screen.</param>
    /// <param name="size">Its size, at 100% UI scale.</param>
    private void DrawProjectPicture(DecorProject? project, Vector2 at, Vector2 size)
    {
        if (project is not null && HomeOf(project) is { } home)
        {
            DrawHomePicture(home, at, size);
            return;
        }

        DrawPaperPicture(project is null ? FontAwesomeIcon.Heart : FontAwesomeIcon.DraftingCompass, at, size);
    }

    /// <summary>A home's picture in a list: the player's own, or its district's house. Its round icon where there's no room for one.</summary>
    /// <param name="home">The home.</param>
    /// <param name="at">The picture's upper left corner on the screen.</param>
    /// <param name="size">Its size, at 100% UI scale.</param>
    private void DrawHomePicture(Estate home, Vector2 at, Vector2 size)
    {
        if (size.X > size.Y && plugin.HomePictures.Shown(plugin.Configuration.LookOf(home.Look)) is { } own)
        {
            new Landscape(ImGui.GetWindowDrawList(), at, size.X, size.Y) { Corner = 7, Whole = true }.Photo(own, Theme.Of(Palette.For(home.District).Raised));
            return;
        }

        DrawRowPicture(home.District, at, size);
    }

    /// <summary>A sheet of paper with an icon on it, as wide as a house's picture where there's room for one.</summary>
    private static void DrawPaperPicture(FontAwesomeIcon icon, Vector2 at, Vector2 size)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (size.X <= size.Y)
        {
            DrawPaperPicture(icon, at, size.Y * scale);
            return;
        }

        ImGui.GetWindowDrawList().AddRectFilled(at, at + (size * scale), ImGui.GetColorU32(Theme.Of(Palette.Project.Pale)), 7 * scale);
        Widgets.DrawIcon(icon, at + (size * scale / 2), size.Y * 0.56f * scale, ImGui.GetColorU32(Theme.Of(Palette.Project.Panel)));
    }

    /// <summary>A furnishing's picture in a list, in the middle of a ground as wide as a house's picture.</summary>
    private static void DrawPiecePicture(uint icon, Vector2 at, Vector2 size)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (size.X > size.Y)
        {
            ImGui.GetWindowDrawList().AddRectFilled(at, at + (size * scale), ImGui.GetColorU32(Theme.Of(Rgb.Parse("#5F574E"))), 7 * scale);
        }

        Widgets.PiecePicture(icon, at + new Vector2((size.X - size.Y) / 2 * scale, 0), size.Y * scale);
    }

    /// <summary>A sheet of paper with an icon on it, for what has no picture of its own.</summary>
    private static void DrawPaperPicture(FontAwesomeIcon icon, Vector2 at, float side)
    {
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + new Vector2(side), ImGui.GetColorU32(Theme.Of(Palette.Project.Pale)), side / 5);
        Widgets.DrawIcon(icon, at + new Vector2(side / 2), side * 0.52f, ImGui.GetColorU32(Theme.Of(Palette.Project.Panel)));
    }
}
