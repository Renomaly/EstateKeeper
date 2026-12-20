using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Windows;

/// <summary>
/// Which of the player's homes a Decorate project is for (Renomaly approved
/// estatekeeper/project-home/project-home-concept.png, 2026-12-21). Pieces placed in that home count as owned; pieces
/// placed in the player's other homes follow Settings › Decorate. Before this, a project's home couldn't be set, so
/// pieces collected from retainers and placed stopped counting once they left the bags.
/// </summary>
internal sealed partial class MainWindow
{
    // The project the one-time hint is showing on, for as long as that project stays open.
    private Guid? homeHintProject;

    /// <summary>"Your apartment", "Your house", ... for an estate.</summary>
    private static string HomeKind(Estate estate) => estate.Kind switch
    {
        EstateKind.FreeCompanyHouse => "your FC house",
        EstateKind.Apartment => "your apartment",
        EstateKind.PrivateChamber => "your private chamber",
        _ => "your house",
    };

    /// <summary>A short address, such as "Goblet W3 · Apt 42" or "Mist W12 · Plot 19".</summary>
    private static string HomeShortAddress(Estate estate)
    {
        var district = HousingInfo.Name(estate.District);
        if (district.StartsWith("The ", StringComparison.Ordinal))
        {
            district = district[4..];
        }

        return estate.Kind switch
        {
            EstateKind.Apartment => $"{district} W{estate.Ward} · Apt {estate.Room}",
            EstateKind.PrivateChamber => $"{district} W{estate.Ward} · Room {estate.Room}",
            _ => $"{district} W{estate.Ward} · Plot {estate.Plot}",
        };
    }

    private static string Capitalised(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>The project's home, or null when unset or the home was removed from Estates.</summary>
    private Estate? HomeOf(DecorProject project) => project.EstateId is { } id ? plugin.Store.Estates.Find(id) : null;

    /// <summary>The player's home they're standing in, or null.</summary>
    private Estate? HomeStandingIn() =>
        EstateTracker.HomeInside() is { } inside ? plugin.Store.Estates.HomeAt(inside.World, inside.Address) : null;

    /// <summary>The hint's suggestion: the home you're in, else your only home, else the first one.</summary>
    private Estate? SuggestedHome() => HomeStandingIn() ?? plugin.Store.Estates.All.FirstOrDefault();

    private void LinkHome(DecorProject project, Estate? estate)
    {
        if (project.EstateId == estate?.Id)
        {
            return;
        }

        project.EstateId = estate?.Id;
        plugin.Store.Save();
        plugin.Planner.Invalidate();
    }

    /// <summary>The "for [home ▾]" dropdown in the project header, as tall as a line of text.</summary>
    private void DrawProjectHome(DecorProject project)
    {
        var home = HomeOf(project);
        var label = home is null ? "Not decided yet" : $"{Capitalised(HomeKind(home))} · {home.Label}";
        var popupId = $"##project-home-{project.Id}";
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(6 * ImGuiHelpers.GlobalScale, 0)))
        using (ImRaii.PushColor(ImGuiCol.Text, home is null ? Theme.Muted : Theme.Text))
        using (ImRaii.PushColor(ImGuiCol.Button, Theme.Surface2))
        using (ImRaii.PushColor(ImGuiCol.ButtonHovered, Theme.Surface3))
        {
            if (CaretButton(label, $"home-{project.Id}", primary: false))
            {
                ImGui.OpenPopup(popupId);
            }
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Which home this design is for. Pieces placed there count as owned.");
        }

        DrawHomePopup(project, popupId);
    }

    private void DrawHomePopup(DecorProject project, string popupId)
    {
        using var popup = ImRaii.Popup(popupId);
        if (!popup)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var width = 330 * scale;
        Widgets.Eyebrow("Which home is this design for?");
        var homes = plugin.Store.Estates.All;
        if (homes.Count == 0)
        {
            ImGui.TextColored(Theme.Faint, "EstateKeeper hasn't seen any of your homes yet.");
        }

        foreach (var estate in homes)
        {
            var picked = project.EstateId == estate.Id;
            var start = ImGui.GetCursorPos();
            if (ImGui.Selectable($"##home-pick-{estate.Id}", picked, ImGuiSelectableFlags.None, new Vector2(width, 0)))
            {
                LinkHome(project, estate);
            }

            ImGui.SetCursorPos(start);
            Widgets.DistrictIcon(estate.District);
            ImGui.SameLine(0, 6 * scale);
            ImGui.TextColored(Theme.Text, Capitalised(HomeKind(estate)));
            var address = HomeShortAddress(estate) + (picked ? "  ✓" : string.Empty);
            ImGui.SameLine(start.X + width - ImGui.CalcTextSize(address).X);
            ImGui.TextColored(Theme.Faint, address);
        }

        ImGui.Separator();
        if (ImGui.Selectable("Not decided yet", project.EstateId is null || HomeOf(project) is null, ImGuiSelectableFlags.None, new Vector2(width, 0)))
        {
            LinkHome(project, null);
        }

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        ImGui.TextColored(Theme.Faint, "Pieces placed in the chosen home count as owned. Pieces placed in your other homes follow Settings › Decorate.");
        ImGui.PopTextWrapPos();
    }

    /// <summary>
    /// "Which home is this design for?" above the summary. It shows once ever, on the first project opened without a
    /// home, and stays while that project is open (Renomaly 2026-12-21: "Hint should only popup once").
    /// </summary>
    private void DrawHomeHint(DecorProject? project)
    {
        if (project is null || project.IsShoppingList)
        {
            return;
        }

        if (homeHintProject is null)
        {
            if (plugin.Configuration.DecorHomeHintShown || HomeOf(project) is not null || plugin.Store.Estates.All.Count == 0)
            {
                return;
            }

            homeHintProject = project.Id;
            plugin.Configuration.DecorHomeHintShown = true;
            plugin.SaveConfiguration();
        }

        if (homeHintProject != project.Id || HomeOf(project) is not null)
        {
            // Once its project is left or linked, the hint is done for good.
            homeHintProject = Guid.Empty;
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var suggested = SuggestedHome();
        var button = suggested is null ? null : $"{Capitalised(HomeKind(suggested))} · {HomeShortAddress(suggested)}";
        const string text = "Which home is this design for? Pieces already placed there will count as owned once you pick it.";
        const string later = "Not now";
        var style = ImGui.GetStyle();
        var buttonWidth = button is null ? 0 : CaretButtonWidth(button);
        var tail = buttonWidth + style.ItemSpacing.X + ImGui.CalcTextSize(later).X;
        var inner = ImGui.GetContentRegionAvail().X - (Widgets.CardPadding.X * 2);
        var oneLine = ImGui.CalcTextSize(text).X + style.ItemSpacing.X + tail <= inner;
        var height = oneLine
            ? ImGui.GetFrameHeight()
            : ImGui.CalcTextSize(text, false, inner).Y + style.ItemSpacing.Y + ImGui.GetFrameHeight();
        var popupId = $"##home-hint-{project.Id}";
        Widgets.Card("##home-hint", Widgets.CardHeightFor(height) - (8 * scale), () =>
        {
            if (oneLine)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Text, text);
                Widgets.SameLineRight(tail);
            }
            else
            {
                ImGui.PushTextWrapPos();
                ImGui.TextColored(Theme.Text, text);
                ImGui.PopTextWrapPos();
            }

            if (button is not null && CaretButton(button, $"home-hint-{project.Id}", primary: true))
            {
                ImGui.OpenPopup(popupId);
            }

            DrawHomePopup(project, popupId);
            ImGui.SameLine();
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ImGui.GetStyle().FramePadding.Y);
            if (Widgets.LinkText(later))
            {
                homeHintProject = Guid.Empty;
            }
        }, background: Theme.Accent with { W = 0.10f }, scroll: false);
        ImGuiHelpers.ScaledDummy(2f);
    }

    // The game font has no ▾ (DalamudQA on PR 55), so the caret is drawn.
    private static float CaretButtonWidth(string label) =>
        ImGui.CalcTextSize(label).X + (ImGui.GetStyle().FramePadding.X * 2) + (ImGui.GetTextLineHeight() * 0.9f);

    private static bool CaretButton(string label, string id, bool primary)
    {
        var caret = ImGui.GetTextLineHeight() * 0.9f;
        using var align = ImRaii.PushStyle(ImGuiStyleVar.ButtonTextAlign, new Vector2(0, 0.5f));
        var clicked = primary
            ? Widgets.PrimaryButton($"{label}##{id}", new Vector2(CaretButtonWidth(label), 0))
            : ImGui.Button($"{label}##{id}", new Vector2(CaretButtonWidth(label), 0));
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var colour = primary ? ImGui.GetColorU32(Theme.OnAccent) : ImGui.GetColorU32(ImGuiCol.Text);
        var size = caret * 0.32f;
        var centre = new Vector2(max.X - ImGui.GetStyle().FramePadding.X - (caret * 0.4f), (min.Y + max.Y) / 2);
        ImGui.GetWindowDrawList().AddTriangleFilled(
            centre + new Vector2(-size, -size * 0.5f),
            centre + new Vector2(size, -size * 0.5f),
            centre + new Vector2(0, size * 0.6f),
            colour);
        return clicked;
    }
}
