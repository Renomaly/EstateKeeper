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

    /// <summary>A line of the project's menu, which tests can press by its words.</summary>
    /// <param name="words">What it says.</param>
    /// <param name="id">What tells it from another line with the same words, such as "##1".</param>
    /// <param name="chosen">Whether it's the one that is on.</param>
    /// <returns>Whether it was clicked.</returns>
    private static bool ProjectLine(string words, string id = "", bool chosen = false)
    {
        var clicked = ImGui.Selectable(words + id, chosen);
#if TEST_COMMANDS
        Qa.TestHook.MenuLine($"project-menu.{words.TrimEnd('…')}", ref clicked);
#endif
        return clicked;
    }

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
                        if (ProjectLine(other.Name, $"##open-{other.Id}", other.Id == project.Id))
                        {
                            OpenProjectPage(other.Id);
                        }
                    }
                }

                if (ProjectLine("New project for this home"))
                {
                    newProjectAsked = true;
                }

                if (ProjectLine("Import a layout for this home"))
                {
                    importAsked = true;
                }
            }

            Widgets.Divider();
        }

        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(10, 7) * scale))
        {
            if (ProjectLine("Add furnishings"))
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
        if (ProjectLine(home is null ? "Choose a home" : "Move to another home"))
        {
            homeAsked = true;
        }

        if (project.Source == DecorSource.ReMakePlace)
        {
            DrawUpdateFromFileItems(project);
        }

        DrawSplitItem(project);
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Lost))
        {
            if (ProjectLine("Delete project"))
            {
                deletePending = project.Id;
            }
        }
    }
}
