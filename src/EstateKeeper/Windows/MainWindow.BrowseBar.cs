using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// What stands over the tiles in Browse furnishings: the search, the kinds, a few ticks, and the project that new
/// furnishings go into. A small window has the ticks, the order and the project in one menu.
/// </summary>
internal sealed partial class MainWindow
{
    private const string IntoMenu = "##browse-into";
    private const string IntoNewMenu = "##browse-new-project";
    private const string AllKinds = "All kinds";

    private static readonly string[] BrowseOrders = ["Newest first", "By name"];

    private string browseIntoSearch = string.Empty;

    // Set when a new project was asked for in the list of them, which has to close first.
    private bool browseNewProject;

    private void DrawBrowseBar(IReadOnlyList<string> kinds, in BrowseShape shape)
    {
        const float Between = 20, Beside = 22;
        var scale = ImGuiHelpers.GlobalScale;

        // The page starts a little lower in the largest view, and higher in a small window.
        var at = ImGui.GetCursorScreenPos() + new Vector2(0, (shape.Narrow ? -2 : shape.Roomy ? 3 : -1) * scale);
        var width = shape.Width * scale;
        var tall = shape.Roomy ? 36f : 28f;
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(13 * scale, ((tall * scale) - ImGui.GetTextLineHeight()) / 2));
        ImGui.SetCursorScreenPos(at);
        var filters = browseFilter.Ticks > 0 ? $"Filters {browseFilter.Ticks}" : "Filters";
        if (shape.Narrow)
        {
            // Search, the kind and one menu for all else.
            var gap = 14 * scale;
            var kind = Widgets.Fit(browseFilter.Kind ?? AllKinds, 116 * scale);
            var (kindWide, menuWide) = (Widgets.PlainComboWidth(kind), Widgets.PlainComboWidth(filters));
            var field = width - kindWide - menuWide - (gap * 2);
            DrawFindField("browse", "Search furnishings", ref browseSearch, field);
            ImGui.SetCursorScreenPos(at + new Vector2(field + gap, 0));
            DrawKindList("browse.kind", kind, kinds, all: true);
            ImGui.SetCursorScreenPos(at + new Vector2(width - menuWide, 0));
            DrawBrowseMenu(filters, whole: true);
            DrawNewIntoPopup();
            ImGui.SetCursorScreenPos(at + new Vector2(0, (tall + 7) * scale));
            return;
        }

        // The ticks stand beside the search where there's room, and in a menu where there isn't.
        const string Into = "Adding to";
        var (into, label) = (IntoWidth(tall), Widgets.NoteWidth(Into) + (10 * scale));
        var ticks = BrowseTicks().Sum(t => ImGui.CalcTextSize(t.Words).X + (27 * scale)) + (Between * 2 * scale);
        var room = width - into - label - (2 * Beside * scale);
        var apart = room - ticks >= 200 * scale;
        var find = Math.Min(310 * scale, room - (apart ? ticks : Widgets.PlainComboWidth(filters)));
        DrawFindField("browse", "Search, for example round table", ref browseSearch, find);
        ImGui.SetCursorScreenPos(at + new Vector2(find + (Beside * scale), 0));
        if (apart)
        {
            var x = ImGui.GetCursorScreenPos().X;
            foreach (var tick in BrowseTicks())
            {
                ImGui.SetCursorScreenPos(new Vector2(x, at.Y));
                DrawBrowseTick(tick);
                x += ImGui.CalcTextSize(tick.Words).X + ((27 + Between) * scale);
            }
        }
        else
        {
            DrawBrowseMenu(filters, whole: false);
        }

        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        pen.Write(plugin.Fonts.Note, (width - into - label) / scale, 0, tall, Theme.Muted, Into);
        ImGui.SetCursorScreenPos(at + new Vector2(width - into, 0));
        DrawInto(tall);
        DrawNewIntoPopup();

        // The kinds and the order share the next line.
        var under = shape.Roomy ? 9f : 5;
        var order = Widgets.PlainComboWidth(BrowseOrders[browseFilter.ByName ? 1 : 0]);
        var line = at + new Vector2(0, (tall + under) * scale);
        ImGui.SetCursorScreenPos(line);
        DrawKindTabs(kinds, width - order - (24 * scale));
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(0, 4 * scale)))
        {
            ImGui.SetCursorScreenPos(line + new Vector2(width - order, 0));
            using var orders = Widgets.PlainCombo("##browse-order", BrowseOrders[browseFilter.ByName ? 1 : 0]);
#if QA_BUILD
            Qa.QaProbe.MarkItem("browse.order");
#endif
            if (orders)
            {
                DrawOrders();
            }
        }

        ImGui.SetCursorScreenPos(line + new Vector2(0, (29 + (shape.Roomy ? 13 : 9)) * scale));
    }

    /// <summary>The kinds as tabs. Those there's no room for are in a list at the end; the yard's furnishings always have a tab.</summary>
    private void DrawKindTabs(IReadOnlyList<string> kinds, float room)
    {
        const string All = "All", More = "More";
        const float Between = 20;
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var outdoor = kinds.Contains(OutdoorKind);
        List<string> inside = [.. kinds.Where(k => k != OutdoorKind)];
        var shown = inside.Count;
        while (shown > 0 && Width(shown) > room)
        {
            shown--;
        }

        var tabs = Tabs(shown);
        var open = browseFilter.Kind is { } kind ? tabs.IndexOf(kind) : 0;
        if (Widgets.UnderlineTabs("browse-kind", tabs, ref open, between: Between))
        {
            browseFilter = browseFilter with { Kind = open <= 0 ? null : tabs[open] };
        }

        if (shown < inside.Count)
        {
            var chosen = open < 0;
            using var font = chosen ? plugin.Fonts.Strong.Push() : null;
            using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(0, 4 * scale));
            using var ink = ImRaii.PushColor(ImGuiCol.Text, Theme.Muted, !chosen);
            var words = chosen ? browseFilter.Kind! : More;
            ImGui.SetCursorScreenPos(at + new Vector2(Widgets.TabsWidth(tabs, Between) + (Between * scale), 0));
            DrawKindList("browse.more", words, inside.Skip(shown), all: false);
        }

        List<string> Tabs(int count) => [All, .. inside.Take(count), .. outdoor ? [OutdoorKind] : (string[])[]];

        // The list at the end has room for the longest name in it, so the tabs stay when one is chosen.
        float Width(int count)
        {
            var wide = Widgets.TabsWidth(Tabs(count), Between);
            if (count == inside.Count)
            {
                return wide;
            }

            using var font = plugin.Fonts.Strong.Push();
            return wide + (Between * scale) + inside.Skip(count).Max(Widgets.PlainComboWidth);
        }
    }

    private void DrawKindList(string mark, string words, IEnumerable<string> kinds, bool all)
    {
        using var list = Widgets.PlainCombo($"##{mark}", words, ImGuiComboFlags.HeightLarge);
#if QA_BUILD
        Qa.QaProbe.MarkItem(mark);
#endif
        if (!list)
        {
            return;
        }

        using var font = plugin.Fonts.Body.Push();
        using var ink = ImRaii.PushColor(ImGuiCol.Text, Theme.Text);
        if (all && ImGui.Selectable(AllKinds, browseFilter.Kind is null))
        {
            browseFilter = browseFilter with { Kind = null };
        }

        foreach (var kind in kinds)
        {
            if (ImGui.Selectable(kind, browseFilter.Kind == kind))
            {
                browseFilter = browseFilter with { Kind = kind };
            }
        }
    }

    private (string Mark, string Words, bool On, Func<bool, BrowseFilter> Set)[] BrowseTicks() =>
    [
        ("own", "I own it", browseFilter.Owned, on => browseFilter with { Owned = on }),
        ("craft", "Can be crafted", browseFilter.Crafted, on => browseFilter with { Crafted = on }),
        ("merchant", "Sold by merchants", browseFilter.Merchant, on => browseFilter with { Merchant = on }),
    ];

    private void DrawBrowseTick((string Mark, string Words, bool On, Func<bool, BrowseFilter> Set) tick)
    {
        var on = tick.On;
        using var ink = ImRaii.PushColor(ImGuiCol.Text, tick.On ? Theme.Text : Theme.Muted);
        var clicked = Widgets.Checkbox($"{tick.Words}##browse", ref on);
#if TEST_COMMANDS
        Qa.TestHook.Press($"browse.{tick.Mark}", ref clicked, tick.On);
#endif
        if (clicked)
        {
            browseFilter = tick.Set(!tick.On);
        }
    }

    /// <summary>The ticks in one menu. In a small window it also has the order and the project.</summary>
    private void DrawBrowseMenu(string words, bool whole)
    {
        using var menu = Widgets.PlainCombo("##browse-filters", words, ImGuiComboFlags.HeightLargest);
#if QA_BUILD
        Qa.QaProbe.MarkItem("browse.filters");
#endif
        if (!menu)
        {
            return;
        }

        using var panel = Theme.OnPanel();
        foreach (var tick in BrowseTicks())
        {
            DrawBrowseTick(tick);
        }

        if (!whole)
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(2f);
        Widgets.GroupName("Order");
        DrawOrders();
        ImGuiHelpers.ScaledDummy(2f);
        Widgets.GroupName("Adding to");
        DrawInto(28);
        ImGuiHelpers.ScaledDummy(2f);
    }

    private void DrawOrders()
    {
        for (var i = 0; i < BrowseOrders.Length; i++)
        {
            if (ImGui.Selectable(BrowseOrders[i], browseFilter.ByName == (i == 1), ImGuiSelectableFlags.DontClosePopups))
            {
                browseFilter = browseFilter with { ByName = i == 1 };
            }
        }
    }

    private string IntoName(float tall) =>
        BrowseProject() is { } project ? Widgets.Fit(project.Name, (tall < 32 ? 150 : 190) * ImGuiHelpers.GlobalScale) : "Unsorted wishlist";

    // The button's ends, its icon and its arrow, with what's between them.
    private static float IntoRoom(float tall) => (tall < 32 ? 24 : 34) + 13 + 8 + 8 + 11;

    private float IntoWidth(float tall)
    {
        using var font = (tall < 32 ? plugin.Fonts.NoteStrong : plugin.Fonts.Strong).Push();
        return ImGui.CalcTextSize(IntoName(tall)).X + (IntoRoom(tall) * ImGuiHelpers.GlobalScale);
    }

    /// <summary>The button with the project that new furnishings go into, on the paper of plans, and the list it opens.</summary>
    /// <param name="tall">How tall it is, at 100% UI scale.</param>
    private void DrawInto(float tall)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var paper = Palette.Project;
        var (fill, ink) = (Theme.Of(paper.Pale), Theme.Of(paper.Panel));
        var at = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var wide = IntoWidth(tall) / scale;
        var size = new Vector2(wide, tall) * scale;
        var clicked = ImGui.InvisibleButton("##browse-into-button", size);
#if TEST_COMMANDS
        Qa.TestHook.Press("browse.into", ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(hovered ? Vector4.Lerp(fill, ink, 0.18f) : fill), size.Y / 2);
        Widgets.Outline(at, at + size, size.Y / 2);
        var edge = tall < 32 ? 12f : 17;
        pen.Icon(FontAwesomeIcon.DraftingCompass, edge + 6.5f, tall / 2, 13, ink);
        pen.Write(tall < 32 ? plugin.Fonts.NoteStrong : plugin.Fonts.Strong, edge + 13 + 8, 0, tall, ink, IntoName(tall));
        pen.Icon(FontAwesomeIcon.ChevronDown, wide - edge - 5.5f, tall / 2, 11, ink);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.RowTooltip("Where furnishings go when you add them.");
        }

        if (clicked)
        {
            browseIntoSearch = string.Empty;
            ImGui.OpenPopup(IntoMenu);
        }

        ImGui.SetNextWindowPos(at + new Vector2(size.X, size.Y + (5 * scale)), ImGuiCond.Appearing, new Vector2(1, 0));
        DrawIntoList();
    }

    private void DrawIntoList()
    {
        using var popup = Widgets.Popup(IntoMenu);
        if (!popup)
        {
            return;
        }

        var into = BrowseProject();
        DrawProjectPick("Add furnishings to", ref browseIntoSearch, plugin.Store.Data.DecorProjects.Where(p => !p.IsShoppingList), wishlist: true, into?.Id ?? UnsortedProject, project => browseInto = project?.Id ?? UnsortedProject);
        ImGuiHelpers.ScaledDummy(2f);
        Widgets.Divider();
        ImGuiHelpers.ScaledDummy(2f);
        if (ImGui.Selectable("New project"))
        {
            browseNewProject = true;
        }

        if ((into is not null || HasWishes()) && ImGui.Selectable($"Open {into?.Name ?? "the wishlist"}"))
        {
            OpenProjectPage(into?.Id ?? UnsortedProject);
        }
    }

    // A new project from here is one without a home, and what's added next goes into it.
    private void DrawNewIntoPopup()
    {
        if (browseNewProject)
        {
            (browseNewProject, newProjectName) = (false, string.Empty);
            ImGui.OpenPopup(IntoNewMenu);
        }

        if (DrawNamePopup(IntoNewMenu, "Name the project", "Living room", ref newProjectName) is { } name)
        {
            browseInto = AddProject(name, null).Id;
        }
    }
}
