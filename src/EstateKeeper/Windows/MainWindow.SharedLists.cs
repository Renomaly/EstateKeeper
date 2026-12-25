using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Windows;

/// <summary>
/// Pieces projects and Shopping lists share (Decorate and Shopping restructure, phase 2; Renomaly 2026-12-19:
/// "Consolidate genuinely duplicated UI components ... preserve contextual differences"). Each place still words them for
/// what it holds: furnishings in Homes, any item in Shopping.
/// </summary>
internal sealed partial class MainWindow
{
    // The project or list waiting for the delete confirmation, from either place.
    private Guid? deletePending;

    /// <summary>The "+ New project" or "+ New list" popup: a name box and Create.</summary>
    /// <param name="popupId">The popup's id, opened with ImGui.OpenPopup.</param>
    /// <param name="prompt">The line above the box.</param>
    /// <param name="hint">The example shown in the empty box.</param>
    /// <param name="name">The name being typed.</param>
    /// <param name="save">What the button says.</param>
    /// <returns>The trimmed name when the button (or Enter) was pressed, else null.</returns>
    private static string? DrawNamePopup(string popupId, string prompt, string hint, ref string name, string save = "Create")
    {
        using var popup = Widgets.Popup(popupId);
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
        Qa.TestHook.Text($"{popupId.TrimStart('#')}.name", ref name, ref enter, 60);
#endif
        ImGui.SameLine();
        using (ImRaii.Disabled(name.Trim().Length == 0))
        {
            enter |= Widgets.PrimaryButton(save);
#if TEST_COMMANDS
            Qa.TestHook.Press($"{popupId.TrimStart('#')}.{save.ToLowerInvariant()}", ref enter);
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

    private const string RenameMenu = "##rename-project";
    private string renameProject = string.Empty;

    /// <summary>The pencil after a project's name, with the pop-up that renames it (Renomaly, 2026-12-25).</summary>
    /// <param name="pen">Draws on the line the name is on.</param>
    /// <param name="project">The project.</param>
    /// <param name="x">Where its button starts, at 100% UI scale.</param>
    /// <param name="top">Where the line starts.</param>
    /// <param name="line">How tall the line is.</param>
    /// <param name="size">How large the pencil is.</param>
    /// <param name="ink">Its colour.</param>
    /// <param name="below">Where the pop-up opens on the screen.</param>
    private void DrawPencil(Lettering pen, DecorProject project, float x, float top, float line, float size, Vector4 ink, Vector2 below)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var room = new Vector2(size + 12, line);
        ImGui.SetCursorScreenPos(pen.At(x, top));
        var clicked = ImGui.InvisibleButton("##project-pencil", room * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press("project.rename", ref clicked);
#endif
        var lit = ImGui.IsItemHovered();
        if (lit)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip("Rename this project");
        }

        Widgets.Outline(pen.At(x, top), pen.At(x + room.X, top + line), 4 * scale);
        pen.Icon(FontAwesomeIcon.Pen, x + (room.X / 2), top + (line / 2) + 1, size, lit ? ink : Theme.WithAlpha(ink, 0.75f));
        if (clicked)
        {
            renameProject = project.Name;
            ImGui.OpenPopup(RenameMenu);
        }

        ImGui.SetNextWindowPos(below, ImGuiCond.Appearing);
        if (DrawNamePopup(RenameMenu, "Rename the project", project.Name, ref renameProject, "Save") is { } name)
        {
            project.Name = name;
            plugin.Store.Save();
        }
    }

    // What was typed in a name box and isn't saved yet, and the last frame the box was drawn.
    private (DecorProject Project, string Name, int Frame)? renaming;

    /// <summary>The name box in a list's menu. Enter saves the new name and closes the menu, Escape keeps the old one.</summary>
    /// <param name="project">The project or list.</param>
    /// <param name="label">The line above the box.</param>
    /// <param name="buffer">The name being typed.</param>
    private void DrawRenameField(DecorProject project, string label, ref string buffer)
    {
        ImGui.TextColored(Theme.Muted, label);
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        var entered = ImGui.InputText($"##rename-{project.Id}", ref buffer, 60, ImGuiInputTextFlags.EnterReturnsTrue);
#if TEST_COMMANDS
        Qa.TestHook.Text("list-menu.name", ref buffer, ref entered, 60);
#endif
        var name = buffer.Trim();
        renaming = name.Length > 0 && name != project.Name && !Plugin.KeyState[VirtualKey.ESCAPE] ? (project, name, ImGui.GetFrameCount()) : null;
        if (entered && name.Length > 0)
        {
            SaveNewName();
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>Saves a new name once its menu has closed, also when that was a click beside it.</summary>
    private void SaveTypedName()
    {
        if (renaming is { } typed && ImGui.GetFrameCount() > typed.Frame + 1)
        {
            SaveNewName();
        }
    }

    private void SaveNewName()
    {
        if (renaming is { } typed)
        {
            renaming = null;
            typed.Project.Name = typed.Name;
            plugin.Store.Save();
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
        if (project is not null && !Question.IsOpen(popupId))
        {
            Question.Open(popupId);
        }

        var open = true;
        using var question = Question.Ask(popupId, $"Delete this {kind}?", 420, ref open);
        if (!question)
        {
            if (!open)
            {
                deletePending = null;
            }

            return;
        }

        if (project is null)
        {
            Question.Close();
            return;
        }

        var count = data.Wishlist.Count(w => w.ProjectId == project.Id);
        var things = project.IsShoppingList ? count == 1 ? "item" : "items" : count == 1 ? "furnishing" : "furnishings";
        Question.Tell(count == 0 ? $"{project.Name} is empty." : $"{project.Name} has {Figure(count)} {things} on its list.");
        if (count > 0)
        {
            Question.Explain("This can't be undone.");
        }

        // Keeping a project's furnishings is a choice of its own: they move to the unsorted wishlist.
        var keeps = !project.IsShoppingList && count > 0;
        var delete = project.IsShoppingList ? "Delete" : count == 0 ? "Delete project" : "Delete project and its list";
        var answer = keeps
            ? Question.Answers(("Delete, keep items in the unsorted wishlist", Answer.Plain), ("Cancel", Answer.Plain), (delete, Answer.Stop))
            : Question.Answers(("Cancel", Answer.Plain), (delete, Answer.Stop)) + 1;
        switch (answer)
        {
            case 0:
                FinishDelete(project, keepItems: true);
                break;
            case 1:
                deletePending = null;
                Question.Close();
                break;
            case 2:
                FinishDelete(project, keepItems: false);
                break;
        }
    }

    /// <summary>Deletes a project or list, and drops plans and selections that pointed at it.</summary>
    private void FinishDelete(DecorProject project, bool keepItems)
    {
        var data = plugin.Store.Data;

        // The sources ticked with the deleted one, read before it goes.
        var ticked = plugin.Planner.ExtrasOf(project.Id).ToList();
        var openId = shoppingOpen?.ProjectId;
        DecorProjects.Delete(data.DecorProjects, data.Wishlist, data.DecorReservations, project, keepItems);
        if (openProject == project.Id)
        {
            // Its home stays open. A project without one leaves nothing here, so the page goes back to all of them.
            (openHome, openProject) = (homePage.Home?.Id, UnsortedProject);
            if (openHome is null && page == Core.Dashboard.MainTab.Decorate)
            {
                OpenPage(Core.Dashboard.MainTab.Estates);
            }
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
        Question.Close();
    }

    private static void DrawItemIcon(uint icon)
    {
        var side = ImGui.GetFrameHeight();
        Widgets.PiecePicture(icon, ImGui.GetCursorScreenPos(), side);
        ImGui.Dummy(new Vector2(side));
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
        var end = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(start);
        DrawItemIcon(icon);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        Widgets.Name(name);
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
