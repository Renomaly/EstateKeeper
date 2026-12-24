using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;

namespace EstateKeeper.Windows;

/// <summary>
/// The menu under a project's name: the other projects of its home, and what can be done with this one.
/// </summary>
internal sealed partial class MainWindow
{
    private const string ProjectMenu = "##project-menu";

    private void DrawProjectMenu(Estate? home, DecorProject project)
    {
        using var menu = Widgets.Popup(ProjectMenu);
        if (!menu)
        {
            return;
        }

        var data = plugin.Store.Data;
        var scale = ImGuiHelpers.GlobalScale;
        if (home is not null)
        {
            using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 7) * scale))
            {
                if (ProjectsOf(home) is { Count: > 1 } projects)
                {
                    foreach (var other in projects)
                    {
                        if (ImGui.Selectable($"{other.Name}##open-{other.Id}", other.Id == project.Id))
                        {
                            OpenProjectPage(other.Id);
                        }
                    }
                }

                if (ImGui.Selectable("New project for this home"))
                {
                    newProjectAsked = true;
                }

                if (ImGui.Selectable("Import a layout for this home"))
                {
                    importAsked = true;
                }
            }

            Widgets.Divider();
        }

        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 7) * scale))
        {
            if (ImGui.Selectable("Add furnishings"))
            {
                OpenBrowse(project);
            }

            DrawWayItems(project);
            DrawReserveItems(project);
        }

        Widgets.Divider();
        DrawRenameField(project, "Name", ref renameProject);
        ImGui.TextColored(Theme.Muted, "Counts towards the goal");
        ImGui.SetNextItemWidth(220 * scale);
        using (var combo = Widgets.Combo("##project-goal", data.Budgets.FirstOrDefault(b => b.Id == project.GoalId)?.Name ?? "None"))
        {
            if (combo)
            {
                foreach (var goal in data.Budgets.Select(b => ((Guid?)b.Id, b.Name)).Prepend((null, "None")))
                {
                    if (ImGui.Selectable($"{goal.Name}##goal-{goal.Item1}", project.GoalId == goal.Item1))
                    {
                        project.GoalId = goal.Item1;
                        DecorProjects.SyncGoals(data.DecorProjects, data.Wishlist);
                        plugin.Store.Save();
                    }
                }
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 7) * scale);
        if (ImGui.Selectable(home is null ? "Choose a home" : "Move to another home"))
        {
            homeAsked = true;
        }

        if (project.Source == DecorSource.ReMakePlace)
        {
            DrawUpdateFromFileItems(project);
        }

        DrawSplitItem(project);
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Bad))
        {
            if (ImGui.Selectable("Delete project"))
            {
                deletePending = project.Id;
            }
        }
    }
}
