using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// The parts that long lists share, such as Shopping's To buy and Decorate's furnishings (Renomaly approved the Daylight
/// mock-ups, 2026-12-23): the bar with the search and the filters, headings that sort, rows that scroll between the page's
/// fixed parts, and the card under an open row. Every size here is at 100% UI scale unless it says pixels.
/// </summary>
internal sealed partial class MainWindow
{
    // The open row that has been scrolled into view: after that the list stays where the player scrolls it.
    private Guid? rowRevealed;

    // The last card that was drawn, in pixels. One above the row that opens is drawn once more in the same frame, then it's gone.
    private (int Frame, float Tall) lastCard;

    /// <summary>The tabs over a list: each shows some of its rows, and the first shows them all.</summary>
    /// <param name="Tabs">Their names, how many rows each shows, and what they say when they're pointed at.</param>
    /// <param name="Open">The open one.</param>
    /// <param name="Choose">Opens another.</param>
    private readonly record struct ListTabs(IReadOnlyList<(string Name, string Count, string Tip)> Tabs, int Open, Action<int> Choose);

    /// <summary>A choice in the bar over a list, such as one world or what the rows stand under.</summary>
    /// <param name="Id">What DalamudQA calls it.</param>
    /// <param name="Name">What it's about, for the menu.</param>
    /// <param name="Options">What there is to choose. The first is the usual one.</param>
    /// <param name="Chosen">The chosen one.</param>
    /// <param name="Choose">Chooses another.</param>
    /// <param name="Hides">Whether the others hide rows, so the menu counts it.</param>
    private sealed record ListChoice(string Id, string Name, IReadOnlyList<string> Options, int Chosen, Action<int> Choose, bool Hides = true);

    /// <summary>What a list is sorted by.</summary>
    /// <param name="Names">Everything it can be sorted by.</param>
    /// <param name="Chosen">What it's sorted by now.</param>
    /// <param name="Down">Whether the largest comes first.</param>
    /// <param name="Choose">Sorts it by something else, or the other way round.</param>
    private readonly record struct ListSort(IReadOnlyList<string> Names, int Chosen, bool Down, Action<int> Choose);

    /// <summary>
    /// Draws the bar over a list: its search, tabs that show some of its rows, and its choices. The search gives way a little
    /// first. What still doesn't fit goes into one menu, "Filters": the choices, then the tabs as well.
    /// </summary>
    /// <param name="list">What DalamudQA calls the list.</param>
    /// <param name="wide">How wide the bar is, at 100% UI scale.</param>
    /// <param name="narrow">Whether the window is a small one. There the search takes the room that's left.</param>
    /// <param name="find">How wide the search is in a larger one.</param>
    /// <param name="search">Draws the search, as wide as asked in pixels.</param>
    /// <param name="tabs">The tabs, or none.</param>
    /// <param name="choices">The choices.</param>
    /// <param name="sort">What the list is sorted by, for a small window that has no column headings.</param>
    private void DrawListBar(string list, float wide, bool narrow, float find, Action<float> search, ListTabs tabs, IReadOnlyList<ListChoice> choices, ListSort? sort)
    {
        const float Between = 18, Least = 170;
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var width = wide * scale;
        var tall = !narrow && Theme.Display == DisplayOption.Immersive ? 36f : 28f;
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(13 * scale, ((tall * scale) - ImGui.GetTextLineHeight()) / 2));

        List<string> labels = [.. tabs.Tabs.Select(t => t.Name)];
        List<string?> counts = [.. tabs.Tabs.Select(t => t.Count)];
        var gap = (narrow ? 14 : 22) * scale;
        var least = Math.Min(find, Least) * scale;
        var row = labels.Count > 0 ? gap + Widgets.TabsWidth(labels, Between, counts, filter: true) : 0;
        var lists = choices.Sum(c => Widgets.PlainComboWidth(c.Options[c.Chosen])) + (Math.Max(0, choices.Count - 1) * Between * scale);
        var apart = !narrow && least + row + gap + lists <= width;
        var set = apart ? 0 : choices.Count(c => c.Hides && c.Chosen > 0);
        var beside = apart ? lists : Widgets.PlainComboWidth(Menu(set));
        var tabsApart = !narrow && row > 0 && (apart || (choices.Any(c => c.Hides) && least + row + gap + beside <= width));
        var menu = Menu(!tabsApart && tabs.Open > 0 ? set + 1 : set);
        var menuWidth = !apart && ((!tabsApart && row > 0) || choices.Count > 0) ? Widgets.PlainComboWidth(menu) : 0;
        var sorting = sort is { } by && narrow ? by.Names[by.Chosen] : null;
        var sortWidth = sorting is null ? 0 : SortButtonWidth(sorting);
        var field = narrow ? width - (menuWidth > 0 ? menuWidth + gap : 0) - (sortWidth > 0 ? sortWidth + gap : 0)
            : Math.Min(find * scale, width - (tabsApart ? row : 0) - gap - (tabsApart || apart ? beside : menuWidth));
        search(field);
        if (tabsApart)
        {
            var open = tabs.Open;
            ImGui.SetCursorScreenPos(at + new Vector2(field + gap, (((tall - 30.5f) / 2) - 1.35f) * scale));
            if (Widgets.UnderlineTabs($"{list}-filter", labels, ref open, counts, between: Between, tips: [.. tabs.Tabs.Select(t => t.Tip)], filter: true))
            {
                tabs.Choose(open);
            }
        }

        if (apart)
        {
            var x = at.X + width - lists;
            foreach (var choice in choices)
            {
                ImGui.SetCursorScreenPos(new Vector2(x, at.Y));
                using var combo = Widgets.PlainCombo($"##{list}-{choice.Id}", choice.Options[choice.Chosen], ImGuiComboFlags.HeightLarge);
#if QA_BUILD
                Qa.QaProbe.MarkItem($"{list}.{choice.Id}");
#endif
                for (var i = 0; combo && i < choice.Options.Count; i++)
                {
                    if (ImGui.Selectable($"{choice.Options[i]}##{i}", i == choice.Chosen))
                    {
                        choice.Choose(i);
                    }
                }

                x += Widgets.PlainComboWidth(choice.Options[choice.Chosen]) + (Between * scale);
            }
        }
        else if (menuWidth > 0)
        {
            ImGui.SetCursorScreenPos(new Vector2(at.X + width - (sortWidth > 0 ? sortWidth + gap : 0) - menuWidth, at.Y));
            using var popup = Widgets.PlainCombo($"##{list}-filters", menu, ImGuiComboFlags.HeightLargest);
#if QA_BUILD
            Qa.QaProbe.MarkItem($"{list}.filters");
#endif
            if (popup)
            {
                DrawFilterMenu(tabsApart ? tabs with { Tabs = [] } : tabs, choices);
            }
        }

        if (sorting is not null && sort is { } sorts)
        {
            ImGui.SetCursorScreenPos(new Vector2(at.X + width - sortWidth, at.Y));
            if (DrawSortButton(list, tall, sorting, sorts.Down, sorts.Names) is { } picked)
            {
                sorts.Choose(picked);
            }
        }

        var under = narrow ? 8 : Theme.Display == DisplayOption.Immersive ? 7 : 5;
        ImGui.SetCursorScreenPos(at + new Vector2(0, (tall + under) * scale));

        static string Menu(int set) => set > 0 ? $"Filters {set}" : "Filters";
    }

    /// <summary>What the "Filters" menu holds: a click on something sets it and leaves the menu open.</summary>
    private static void DrawFilterMenu(ListTabs tabs, IReadOnlyList<ListChoice> choices)
    {
        const ImGuiSelectableFlags Stay = ImGuiSelectableFlags.DontClosePopups;
        for (var i = 0; i < tabs.Tabs.Count; i++)
        {
            var (name, count, tip) = tabs.Tabs[i];
            if (ImGui.Selectable($"{name} {count}###filter-{i}", tabs.Open == i, Stay))
            {
                tabs.Choose(i);
            }

            if (i > 0 && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(tip);
            }
        }

        foreach (var choice in choices)
        {
            ImGuiHelpers.ScaledDummy(2f);
            Widgets.GroupName(choice.Name);
            for (var i = 0; i < choice.Options.Count; i++)
            {
                if (ImGui.Selectable($"{choice.Options[i]}##{choice.Id}-{i}", i == choice.Chosen, Stay))
                {
                    choice.Choose(i == choice.Chosen ? 0 : i);
                }
            }
        }
    }

    private static float SortButtonWidth(string name) => ImGui.CalcTextSize(name).X + (17 * ImGuiHelpers.GlobalScale);

    /// <summary>What a list is sorted by, in a small window that has no column headings: "Total" and an arrow.</summary>
    /// <param name="list">What DalamudQA calls the list.</param>
    /// <param name="tall">How tall it is, at 100% UI scale.</param>
    /// <param name="chosen">What it's sorted by now.</param>
    /// <param name="down">Whether the largest comes first.</param>
    /// <param name="names">Everything it can be sorted by.</param>
    /// <returns>The place in those names of the one that was clicked.</returns>
    private int? DrawSortButton(string list, float tall, string chosen, bool down, IReadOnlyList<string> names)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(SortButtonWidth(chosen), tall * scale);
        if (ImGui.InvisibleButton($"##{list}-sort", size))
        {
            ImGui.OpenPopup($"##{list}-sort-menu");
        }

#if QA_BUILD
        Qa.QaProbe.MarkItem($"{list}.sort");
#endif
        var hovered = ImGui.IsItemHovered();
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var end = pen.Write(plugin.Fonts.Body, 0, 0, tall, Theme.Text, chosen);
        pen.Icon(down ? FontAwesomeIcon.ArrowDown : FontAwesomeIcon.ArrowUp, end + 11, tall / 2, 11, Theme.Text);
        Widgets.Outline(at, at + size, 4 * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        using var popup = Widgets.Popup($"##{list}-sort-menu");
        if (!popup)
        {
            return null;
        }

        Widgets.GroupName("Sort by");
        int? picked = null;
        for (var i = 0; i < names.Count; i++)
        {
            if (ImGui.Selectable(names[i], names[i] == chosen))
            {
                picked = i;
            }
        }

        return picked;
    }

    /// <summary>A column's heading: a click sorts the list by it, and a second one turns the list around.</summary>
    /// <param name="pen">Writes on the headings' line.</param>
    /// <param name="mark">What DalamudQA calls it.</param>
    /// <param name="text">What it says.</param>
    /// <param name="at">Where it starts, or where it ends for a column of figures.</param>
    /// <param name="right">Whether that's its end.</param>
    /// <param name="tall">How tall the line is.</param>
    /// <param name="on">Whether the list is sorted by it.</param>
    /// <param name="down">Whether the largest comes first.</param>
    /// <param name="about">What the column holds, for a heading that doesn't say it by itself.</param>
    private bool DrawSortHeading(Lettering pen, string mark, string text, float at, bool right, float tall, bool on, bool down, string? about = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var font = on ? plugin.Fonts.NoteStrong : plugin.Fonts.Note;
        var width = pen.Width(font, text) + 14;
        var left = right ? at - width : at;
        ImGui.SetCursorScreenPos(pen.At(left - 3, 0));
        var clicked = ImGui.InvisibleButton($"##{mark}", new Vector2(width + 6, tall) * scale);
#if TEST_COMMANDS
        NameHeading(mark, on, ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        var ink = on || hovered ? Theme.Text : Theme.Muted;
        pen.Write(font, left, 0, tall, ink, text);
        pen.Icon(!on ? FontAwesomeIcon.Sort : down ? FontAwesomeIcon.ArrowDown : FontAwesomeIcon.ArrowUp, left + width - 4.5f, tall / 2, on ? 11 : 10, on ? ink : Theme.Middle);
        Widgets.Outline(pen.At(left - 3, 2), pen.At(left + width + 3, tall - 2), 4 * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (about is not null)
            {
                Widgets.Tooltip(about);
            }
        }

        return clicked;
    }

    // A row in a list so short that its rows can have more room, and the picture in it.
    private const float TallRow = 62, TallPicture = 48;

    /// <summary>
    /// Gets whether a larger window's list is so short that its rows can be taller and say more, instead of leaving most of
    /// the page empty. They must all still show then.
    /// </summary>
    /// <param name="rows">How many there are before a search or a filter hides any, so they keep their height while the player types.</param>
    /// <param name="room">How much height there is for them, at 100% UI scale.</param>
    private bool HasTallRows(int rows, float room) =>
        !SmallPage && Theme.Display == DisplayOption.Immersive && rows * TallRow <= room;

    /// <summary>Gets how much height is left under the cursor, at 100% UI scale, however far the page has been scrolled.</summary>
    private static float RoomBelow() => (ImGui.GetWindowHeight() - ImGui.GetCursorPosY()) / ImGuiHelpers.GlobalScale;

    /// <summary>
    /// Draws what scrolls between a page's fixed parts, down to a height on the screen. It's as wide as they are, or as one
    /// of the page's columns, and its scrollbar stands in the margin beside it.
    /// </summary>
    /// <param name="id">Its ID.</param>
    /// <param name="bottom">That height.</param>
    /// <param name="draw">Draws what's in it.</param>
    /// <param name="column">The width of the column, or null.</param>
    private void DrawScroll(string id, float bottom, Action draw, float? column = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var reach = 16 * scale;
        var width = column ?? ImGui.GetContentRegionAvail().X;
        var at = ImGui.GetCursorScreenPos() - new Vector2(reach, 0);
        var size = new Vector2(column is null ? ImGui.GetWindowPos().X + ImGui.GetWindowWidth() - at.X : reach + width + reach, Math.Max(scale, bottom - at.Y));
        ImGui.PushClipRect(at, at + size, false);
        ImGui.SetCursorScreenPos(at);
        ImGui.SetNextWindowContentSize(new Vector2(reach + width, 0));
        float? free = null;
        using (var rows = ImRaii.Child(id, size))
        {
            if (rows)
            {
                // Indented, because a child clips what it draws in half of its padding, and an open row's card is wider than the rows.
                ImGui.SetScrollX(0);
                ImGui.Indent(reach);
                using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
                draw();

                // What scrolls out of sight goes under a line.
                if (ImGui.GetScrollY() > 0)
                {
                    Widgets.Rule(at + new Vector2(reach, 0), width);
                }
                else if (ImGui.GetScrollMaxY() <= 0)
                {
                    free = ImGui.GetCursorScreenPos().Y;
                }
            }
        }

        ImGui.PopClipRect();
        if (free is { } from && column is null)
        {
            var left = ImGui.GetWindowPos().X;
            DrawFootView(new Vector2(left, from), new Vector2(left + ImGui.GetWindowWidth(), at.Y + size.Y));
        }
    }

    // Says more about a part of a row while it's pointed at.
    private static void Tell(Lettering pen, float from, float to, float tall, string? text)
    {
        if (text is not null && OnRow(pen.At(from, 0), pen.At(to, tall)))
        {
            Widgets.Tooltip(text);
        }
    }

    // Tooltips have no coins.
    private static string WithGil(string text) => text.Replace(Lettering.Coin.ToString(), " gil", StringComparison.Ordinal);

    // An amount with its coin or its currency, shortened to "1.2M" when it doesn't fit.
    private static string Priced(Lettering pen, IFontHandle font, long amount, string? currency, float room)
    {
        if (currency is not null)
        {
            return pen.Fit(font, [$"{Figure(amount)} {currency}", $"{Core.Housing.Gil.Short(amount)} {currency}"], room);
        }

        var full = Figure(amount) + Lettering.Coin;
        return pen.Width(font, full) <= room ? full : Core.Housing.Gil.Short(amount) + Lettering.Coin;
    }

    /// <summary>A larger picture of an item, while its small one is pointed at.</summary>
    /// <param name="name">The item.</param>
    /// <param name="icon">Its picture.</param>
    /// <param name="kind">What kind it is.</param>
    /// <param name="more">Something else to know about it, such as how many the player owns.</param>
    /// <param name="beside">What to show it beside, or null to show it at the pointer.</param>
    private static void DrawPiecePreview(string name, uint icon, string kind, string? more = null, (Vector2 Min, Vector2 Max)? beside = null)
    {
        if (CaretakerLight.Takes(null))
        {
            return;
        }

        const float Side = 180, Around = 16;
        var scale = ImGuiHelpers.GlobalScale;
        var side = Side * scale;
        using var shape = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(Around, 14) * scale).Push(ImGuiStyleVar.WindowRounding, 14 * scale).Push(ImGuiStyleVar.PopupBorderSize, scale);
        if (beside is { } box)
        {
            // At the right where there's room, and not under the screen's edge.
            var screen = ImGui.GetWindowViewport();
            var end = screen.WorkPos + screen.WorkSize;
            var (gap, wide, tall) = (8 * scale, (Side + (Around * 2)) * scale, (Side + 130) * scale);
            var right = box.Max.X + gap + wide <= end.X;
            ImGui.SetNextWindowPos(new Vector2(right ? box.Max.X + gap : box.Min.X - gap, Math.Max(screen.WorkPos.Y, Math.Min(box.Min.Y, end.Y - tall))), ImGuiCond.Always, new Vector2(right ? 0 : 1, 0));
        }

        using var colours = ImRaii.PushColor(ImGuiCol.PopupBg, Theme.Surface).Push(ImGuiCol.Border, Theme.Middle);
        using var tip = ImRaii.Tooltip();
        using var lines = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(8, 1) * scale);
        Widgets.PiecePicture(icon, ImGui.GetCursorScreenPos(), side);
        ImGui.Dummy(new Vector2(side, side + (8 * scale)));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + side);
        Widgets.Name(name);
        if (kind.Length > 0)
        {
            Widgets.Note(kind);
        }

        if (more is not null)
        {
            Widgets.Note(more);
        }

        ImGui.PopTextWrapPos();
    }

    /// <summary>
    /// Draws the card under an open row: a larger picture, its parts beside each other where there's room, and what can be
    /// done with it as words under a line.
    /// </summary>
    /// <param name="list">What DalamudQA calls the list.</param>
    /// <param name="line">The row's item.</param>
    /// <param name="icon">Its picture.</param>
    /// <param name="wide">How wide the row is, at 100% UI scale.</param>
    /// <param name="row">How tall the row is, at 100% UI scale.</param>
    /// <param name="narrow">Whether the window is a small one.</param>
    /// <param name="parts">Each part, with the room it needs. The last one on a line has the rest of it.</param>
    /// <param name="actions">What can be done. What deletes something stands apart, at the right.</param>
    /// <param name="between">The room between two parts, at 100% UI scale.</param>
    private void DrawOpenCard(string list, Guid line, uint icon, float wide, float row, bool narrow, List<(float Wide, Func<CardPart, float> Draw)> parts, IReadOnlyList<(string Words, Action Do, bool Deletes)> actions, float between = 22)
    {
        const float Side = 16, Top = 13, Under = 12;
        var picture = narrow ? 72 : 104;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos() - new Vector2(8 * scale, 0);
        var width = wide + 16;
        var pen = new Lettering(draw, start);
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);
        using var panel = Theme.OnPanel();
        using var id = ImRaii.PushId($"{list}-{line}");
        Widgets.PiecePicture(icon, pen.At(Side, Top), picture * scale);

        // Parts that don't fit beside each other go on under them.
        float left = Side + picture + (narrow ? 16 : between), right = width - Side, x = left, y = Top, bottom = Top;
        for (var i = 0; i < parts.Count; i++)
        {
            // The last part on a line has the rest of it.
            var ends = i == parts.Count - 1 || x + parts[i].Wide + between + parts[i + 1].Wide > right;
            bottom = Math.Max(bottom, parts[i].Draw(new CardPart(pen, x, y, ends ? right - x : parts[i].Wide)));
            (x, y) = ends ? (left, bottom + Under) : (x + parts[i].Wide + between, y);
        }

        bottom = Math.Max(bottom, Top + picture);

        y = bottom + 11;
        draw.AddLine(pen.At(Side, y), pen.At(right, y), ImGui.GetColorU32(Theme.Border), scale);
        (x, y) = (Side, y + 10);
        foreach (var action in actions.OrderBy(a => a.Deletes))
        {
            var room = pen.Width(fonts.Medium, action.Words);
            if (x > Side && x + room > right)
            {
                (x, y) = (Side, y + 26);
            }

            if (DrawAction(list, pen, action.Deletes ? right - room : x, y, action.Words, action.Deletes ? Theme.Lost : Theme.Text))
            {
                action.Do();
            }

            x += room + 20;
        }

        var tall = y + 24 + Top;
        draw.ChannelsSetCurrent(0);
        draw.AddRectFilled(start, start + (new Vector2(width, tall) * scale), ImGui.GetColorU32(Theme.Surface), 12 * scale);
        draw.ChannelsMerge();

        // Opened near the foot, the list scrolls just far enough to show it all.
        var end = start.Y + ((tall + 9) * scale);
        var frame = ImGui.GetFrameCount();
        if (rowRevealed != line)
        {
            rowRevealed = line;
            var top = ImGui.GetWindowPos().Y;
            var closing = lastCard.Frame == frame ? lastCard.Tall : 0;
            ImGui.SetScrollY(OpeningRow.ScrollFor(ImGui.GetScrollY(), start.Y - (row * scale) - top, end - top, ImGui.GetWindowHeight(), closing));
        }

        lastCard = (frame, end - start.Y);

        ImGui.SetCursorScreenPos(new Vector2(start.X + (8 * scale), end));
    }

    /// <summary>Something that can be done, as words that are underlined while they're pointed at.</summary>
    private bool DrawAction(string list, Lettering pen, float x, float y, string words, Vector4 ink)
    {
        var (from, to) = (pen.At(x, y), pen.At(x + pen.Width(plugin.Fonts.Medium, words), y + 24));
        ImGui.SetCursorScreenPos(from);
        var clicked = ImGui.InvisibleButton($"##action-{words}", to - from);
#if TEST_COMMANDS
        NameAction(list, words, ref clicked);
#endif
        pen.Write(plugin.Fonts.Medium, x, y, 24, ink, words);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            var under = pen.At(x, y + 21.5f).Y;
            ImGui.GetWindowDrawList().AddLine(new Vector2(from.X, under), new Vector2(to.X, under), ImGui.GetColorU32(ink), ImGuiHelpers.GlobalScale);
        }

        Widgets.Outline(from, to, 4 * ImGuiHelpers.GlobalScale);
        return clicked;
    }

    /// <summary>A part of an open row: where it stands on the card and how wide it is, at 100% UI scale.</summary>
    private readonly record struct CardPart(Lettering Pen, float X, float Y, float Width)
    {
        private const float Line = 24;

        /// <summary>Writes the part's name. Like the other two it returns where the next line goes.</summary>
        public float Name(string text)
        {
            Pen.Write(Theme.Fonts.NoteStrong, X, Y, 18.9f, Theme.Pale, text);
            return Y + 22;
        }

        /// <summary>Writes a fact with its figure at the right.</summary>
        public float Fact(float y, string what, string figure, Vector4? ink = null, string? tip = null)
        {
            var font = Theme.Fonts.Body;
            var colour = ink ?? Theme.Text;
            var room = Pen.Right(font, X + Width, y, Line, colour, figure) - 10 - X;
            var fits = Pen.Fit(font, what, room);
            Pen.Write(font, X, y, Line, colour, fits);
            var more = string.Join('\n', new[] { fits == what ? null : what, tip }.OfType<string>());
            if (more.Length > 0 && OnRow(Pen.At(X, y), Pen.At(X + Width, y + Line)))
            {
                Widgets.Tooltip(more);
            }

            return y + Line;
        }

        /// <summary>Writes a note on as many lines as it needs.</summary>
        public float Note(float y, string text, Vector4? ink = null)
        {
            const float NoteLine = 18.9f;
            foreach (var line in Pen.Wrap(Theme.Fonts.Note, text, Width))
            {
                Pen.Write(Theme.Fonts.Note, X, y, NoteLine, ink ?? Theme.Muted, line);
                y += NoteLine;
            }

            return y + 3;
        }
    }
}
