using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Windows;

/// <summary>
/// Pieces Decorate projects and Shopping lists share (Decorate and Shopping restructure, phase 2; Renomaly 2026-12-19:
/// "Consolidate genuinely duplicated UI components ... preserve contextual differences"). Each tab still words them for
/// what it holds: furnishings in Decorate, any item in Shopping.
/// </summary>
internal sealed partial class MainWindow
{
    // The project or list waiting for the delete confirmation, from either tab.
    private Guid? deletePending;

    /// <summary>The "+ New project" or "+ New list" popup: a name box and Create.</summary>
    /// <param name="popupId">The popup's id, opened with ImGui.OpenPopup.</param>
    /// <param name="prompt">The line above the box.</param>
    /// <param name="hint">The example shown in the empty box.</param>
    /// <param name="name">The name being typed.</param>
    /// <returns>The trimmed name when Create (or Enter) was pressed, else null.</returns>
    private static string? DrawNamePopup(string popupId, string prompt, string hint, ref string name)
    {
        using var popup = ImRaii.Popup(popupId);
        if (!popup)
        {
            return null;
        }

        ImGui.TextColored(Theme.Muted, prompt);
        if (ImGui.IsWindowAppearing())
        {
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        var enter = ImGui.InputTextWithHint($"{popupId}-name", hint, ref name, 60, ImGuiInputTextFlags.EnterReturnsTrue);
#if TEST_COMMANDS
        Qa.TestHook.Text($"{popupId.Trim('#')}.name", ref name, ref enter, 60);
#endif
        ImGui.SameLine();
        using (ImRaii.Disabled(name.Trim().Length == 0))
        {
            enter |= Widgets.PrimaryButton("Create");
#if TEST_COMMANDS
            Qa.TestHook.Press($"{popupId.Trim('#')}.create", ref enter);
#endif
        }

        if (!enter || name.Trim().Length == 0)
        {
            return null;
        }

        var made = name.Trim();
        name = string.Empty;
        ImGui.CloseCurrentPopup();
        return made;
    }

    /// <summary>The name box in a project's or list's menu. Enter saves the new name and closes the menu.</summary>
    /// <param name="project">The project or list.</param>
    /// <param name="label">The line above the box.</param>
    /// <param name="buffer">The name being typed.</param>
    private void DrawRenameField(DecorProject project, string label, ref string buffer)
    {
        ImGui.TextColored(Theme.Muted, label);
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputText($"##rename-{project.Id}", ref buffer, 60, ImGuiInputTextFlags.EnterReturnsTrue) && buffer.Trim().Length > 0)
        {
            project.Name = buffer.Trim();
            plugin.Store.Save();
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>
    /// Asks before deleting a project or a list (Renomaly couldn't find how to delete one, 2026-12-13). A project can
    /// keep its items in the unsorted wishlist; a list's items go with it.
    /// </summary>
    private void DrawDeleteModal()
    {
        const string popupId = "###delete-project-or-list";
        var data = plugin.Store.Data;
        var project = deletePending is { } id ? data.DecorProjects.FirstOrDefault(p => p.Id == id) : null;
        if (deletePending is not null && project is null)
        {
            deletePending = null;
        }

        var kind = project?.IsShoppingList == true ? "list" : "project";
        if (project is not null && !ImGui.IsPopupOpen(popupId))
        {
            ImGui.OpenPopup($"Delete {kind}?{popupId}");
        }

        var open = true;
        using var modal = ImRaii.PopupModal($"Delete {kind}?{popupId}", ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings);
        if (!modal)
        {
            if (!open)
            {
                deletePending = null;
            }

            return;
        }

        if (project is null)
        {
            ImGui.CloseCurrentPopup();
            return;
        }

        var count = data.Wishlist.Count(w => w.ProjectId == project.Id);
        if (project.IsShoppingList)
        {
            ImGui.TextColored(Theme.Text, count == 0 ? $"Delete \"{project.Name}\"?" : $"Delete \"{project.Name}\" and its {(count == 1 ? "1 item" : $"{count} items")}?");
            ImGui.TextColored(Theme.Muted, count == 0 ? "It's empty." : "This can't be undone.");
        }
        else
        {
            ImGui.TextColored(Theme.Text, $"Delete \"{project.Name}\"?");
            ImGui.TextColored(Theme.Muted, count == 0 ? "It has no furnishings." : $"It has {count} furnishing{(count == 1 ? string.Empty : "s")} on its list.");
        }

        ImGuiHelpers.ScaledDummy(4f);
        using (ImRaii.PushColor(ImGuiCol.Button, Theme.Danger))
        {
            var label = project.IsShoppingList ? "Delete" : count == 0 ? "Delete project" : "Delete project and its list";
            var delete = ImGui.Button(label);
#if TEST_COMMANDS
            Qa.TestHook.Press($"delete-{kind}.confirm", ref delete);
#endif
            if (delete)
            {
                FinishDelete(project, keepItems: false);
            }
        }

        if (!project.IsShoppingList && count > 0)
        {
            ImGui.SameLine();
            if (ImGui.Button("Delete, keep items in the unsorted wishlist"))
            {
                FinishDelete(project, keepItems: true);
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            deletePending = null;
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>Deletes a project or list, and drops plans and selections that pointed at it.</summary>
    private void FinishDelete(DecorProject project, bool keepItems)
    {
        var data = plugin.Store.Data;

        // The sources ticked with the deleted one, read before it goes.
        var ticked = plugin.Planner.ExtrasOf(project.Id).ToList();
        var openId = shoppingOpen?.ProjectId;
        DecorProjects.Delete(data.DecorProjects, data.Wishlist, project, keepItems);
        if (decorProject == project.Id)
        {
            decorProject = UnsortedProject;
        }

        // Deleting the open source of a combined selection opens the next ticked one with the rest still ticked,
        // instead of an unrelated list on its own (Phase 7 open live checks, B5). A deleted extra just leaves it.
        if (openId == project.Id && ticked.Select(t => ShoppingSources.Find(t, data.DecorProjects)).FirstOrDefault(s => s is not null) is { } next)
        {
            SelectShoppingSource(next);
            plugin.Planner.SetExtras(next.ProjectId, ticked.Where(t => t != (next.ProjectId ?? Guid.Empty)));
        }
        else if (shoppingOpen is { } open && open.ProjectId != project.Id)
        {
            var extras = plugin.Planner.ExtrasOf(open.ProjectId);
            if (extras.Contains(project.Id))
            {
                plugin.Planner.SetExtras(open.ProjectId, extras.Where(e => e != project.Id).ToList());
            }
        }

        // The Shopping tab picks another source by itself next frame.
        deletePending = null;
        plugin.Store.Save();

        // A deleted project's plan was stale until the next change (restructure phase 2); lists already did this.
        plugin.Planner.Invalidate();
        plugin.Plans.Invalidate();
        ImGui.CloseCurrentPopup();
    }

    /// <summary>
    /// A Shopping source's title row: the name in the stat font and a grey subtitle, in the space the header buttons
    /// leave. The subtitle shortens first; when the name still doesn't fit, the buttons move to a second line
    /// (DalamudQA recheck of PR 35: "QA rec" under "Plan shopping for 3 pieces ›").
    /// </summary>
    /// <param name="name">The source's name.</param>
    /// <param name="subtitle">The grey line beside it.</param>
    /// <param name="buttons">The width of the buttons on the right, with their gaps.</param>
    /// <returns>Where the buttons go (their top) and where the row ends.</returns>
    private (float ButtonsY, Vector2 RowEnd) DrawSourceTitle(string name, string subtitle, float buttons)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var rowStart = ImGui.GetCursorScreenPos();
        var room = ImGui.GetContentRegionAvail().X - buttons - (12 * scale);
        float nameWidth;
        using (plugin.Fonts.Stat.Push())
        {
            nameWidth = ImGui.CalcTextSize(name).X;
        }

        var twoLines = nameWidth > room;
        if (twoLines)
        {
            room = ImGui.GetContentRegionAvail().X;
        }

        var shown = FitText(name, room, plugin.Fonts.Stat);
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, shown);
        }

        if (ImGui.IsItemHovered() && shown != name)
        {
            Widgets.Tooltip(name);
        }

        var subRoom = room - ImGui.GetItemRectSize().X - (12 * scale);
        if (subRoom > 40 * scale)
        {
            ImGui.SameLine(0, 12 * scale);
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ((ImGui.GetItemRectSize().Y - ImGui.GetTextLineHeight()) / 2));
            var sub = FitText(subtitle, subRoom);
            ImGui.TextColored(Theme.Muted, sub);
            if (ImGui.IsItemHovered() && sub != subtitle)
            {
                Widgets.Tooltip(subtitle);
            }
        }

        var end = Math.Max(ImGui.GetItemRectMax().Y, rowStart.Y + ImGui.GetFrameHeight());
        if (!twoLines)
        {
            return (rowStart.Y, new Vector2(rowStart.X, end));
        }

        var buttonsY = end + (4 * scale);
        return (buttonsY, new Vector2(rowStart.X, buttonsY + ImGui.GetFrameHeight()));
    }

    // Shortens text with "…" to fit, measured in the given font.
    private static string FitText(string text, float width, Dalamud.Interface.ManagedFontAtlas.IFontHandle font)
    {
        using (font.Push())
        {
            return FitText(text, width);
        }
    }

    // The header's main button: Plan shopping for N pieces, or Review (or Stop) on the Plan view.
    private static float HeaderActionWidth(int toBuy, bool plan, bool running)
    {
        var label = !plan ? $"Plan shopping for {toBuy.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} piece{(toBuy == 1 ? string.Empty : "s")} ›"
            : running ? "Stop run" : Features.AutomaticShopping ? "Review Shopping Run" : "Review plan";
        return ImGui.CalcTextSize(label).X + (ImGui.GetStyle().FramePadding.X * 2) + (8 * ImGuiHelpers.GlobalScale);
    }

    /// <summary>
    /// One row in an item search's results: the icon, the name, a short grey tag, and a note on the right. Returns
    /// whether it was clicked.
    /// </summary>
    /// <param name="key">A unique id for the row.</param>
    /// <param name="icon">The item's icon.</param>
    /// <param name="name">The item's name.</param>
    /// <param name="tag">A grey word after the name (such as "indoor"), or null.</param>
    /// <param name="note">The note on the right, or null.</param>
    /// <param name="noteColour">The note's colour.</param>
    /// <param name="width">The row width; 0 fills the line.</param>
    private static bool DrawItemPickRow(string key, uint icon, string name, string? tag, string? note, Vector4 noteColour, float width = 0)
    {
        var start = ImGui.GetCursorScreenPos();
        var clicked = ImGui.Selectable($"##{key}", false, ImGuiSelectableFlags.None, new Vector2(width, ImGui.GetFrameHeight()));
#if TEST_COMMANDS
        Qa.TestHook.Press(key, ref clicked);
#endif
        var end = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(start);
        DrawItemIcon(icon);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, name);
        if (tag is not null)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, tag);
        }

        if (note is not null)
        {
            Widgets.SameLineRight(ImGui.CalcTextSize(note).X + (8 * ImGuiHelpers.GlobalScale));
            ImGui.TextColored(noteColour, note);
        }

        ImGui.SetCursorScreenPos(end);
        return clicked;
    }
}
