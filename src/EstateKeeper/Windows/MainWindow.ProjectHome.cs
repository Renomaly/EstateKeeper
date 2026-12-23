using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// Which of the player's homes a project is for. Pieces placed in that home count as owned; pieces placed in the player's
/// other homes follow Settings, Decorate.
/// </summary>
internal sealed partial class MainWindow
{
    private const string HomeMenu = "##project-home-menu";

    // The project the one-time question shows on, for as long as that project stays open.
    private Guid? homeHintProject;

    // Whether the page should open the list of homes: the project's menu and the question ask for it.
    private bool homeAsked;

    /// <summary>"Your apartment", "Your house", ... for an estate.</summary>
    private static string HomeKind(Estate estate) => estate.Kind switch
    {
        EstateKind.FreeCompanyHouse => "your FC house",
        EstateKind.Apartment => "your apartment",
        EstateKind.PrivateChamber => "your private chamber",
        _ => "your house",
    };

    /// <summary>Where a home is, such as "Mist, W12 P19" or "Goblet, Ward 3, Apartment 42".</summary>
    private static string HomeAddress(Estate estate) =>
        estate.Kind is EstateKind.Apartment or EstateKind.PrivateChamber ? estate.Label : HousingInfo.ShortAddress(estate.District, estate.Ward, estate.Plot);

    internal static string Capitalised(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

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

    private static string HomeWords(Estate? home) => home is null ? "Not for a home yet" : $"For {HomeKind(home)}";

    /// <summary>Gets how wide <see cref="DrawProjectHome"/> is, in pixels.</summary>
    private float ProjectHomeWidth(DecorProject project) => Widgets.PlainComboWidth(HomeWords(HomeOf(project)));

    /// <summary>Which home a project is for, beside its name, with a menu to choose another.</summary>
    private void DrawProjectHome(DecorProject project)
    {
        var home = HomeOf(project);
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Muted))
        {
            if (Widgets.PlainMenu("##project-home", HomeWords(home)))
            {
                ImGui.OpenPopup(HomeMenu);
            }
        }

#if QA_BUILD
        Qa.QaProbe.MarkItem("project.home");
#endif
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip($"{(home is null ? string.Empty : $"{home.Label}\n")}Pieces placed in the home a project is for count as yours.");
        }
    }

    /// <summary>The homes a project can be for. It's opened by the project's page, its menu or the question about it.</summary>
    private void DrawHomePopup(DecorProject project)
    {
        if (homeAsked)
        {
            homeAsked = false;
            ImGui.OpenPopup(HomeMenu);
        }

        using var popup = Widgets.Popup(HomeMenu);
        if (!popup)
        {
            return;
        }

        const float Side = 28, Tall = 40;
        var scale = ImGuiHelpers.GlobalScale;
        var width = 300 * scale;
        var homes = plugin.Store.Estates.All;
        Widgets.GroupName("Which home is it for?");
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
        {
            foreach (var estate in homes)
            {
                var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
                if (ImGui.Selectable($"##home-{estate.Id}", project.EstateId == estate.Id, ImGuiSelectableFlags.None, new Vector2(width, Tall * scale)))
                {
                    LinkHome(project, estate);
                }

                Widgets.Disc(estate.District, pen.At(4, (Tall - Side) / 2), Side * scale);
                pen.Write(plugin.Fonts.Strong, Side + 14, 1, 20, Theme.Text, Capitalised(HomeKind(estate)));
                pen.Write(plugin.Fonts.Note, Side + 14, 20, 17.6f, Theme.Muted, pen.Fit(plugin.Fonts.Note, estate.Label, 300 - Side - 20));
            }

            if (ImGui.Selectable("##home-none", HomeOf(project) is null, ImGuiSelectableFlags.None, new Vector2(width, 32 * scale)))
            {
                LinkHome(project, null);
            }

            var min = ImGui.GetItemRectMin();
            new Lettering(ImGui.GetWindowDrawList(), min).Write(plugin.Fonts.Body, homes.Count > 0 ? Side + 14 : 6, 0, 32, Theme.Text, "Not for a home yet");
        }

        ImGuiHelpers.ScaledDummy(2f);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
        Widgets.Note(homes.Count == 0
            ? "EstateKeeper hasn't seen any of your homes yet. Go to one, and it shows here."
            : "Pieces placed in that home count as yours. Settings, Decorate says if those in your other homes do.");
        ImGui.PopTextWrapPos();
    }

    /// <summary>
    /// Asks once ever which home a project is for: on the first one opened without a home, for as long as it stays open
    /// (Renomaly 2026-12-21: "Hint should only popup once").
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

        if (homeHintProject != project.Id || HomeOf(project) is not null || SuggestedHome() is not { } suggested)
        {
            // Once its project is left or has a home, the question is gone for good.
            homeHintProject = Guid.Empty;
            return;
        }

        const float Pad = 14;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var several = plugin.Store.Estates.All.Count > 1;
        var question = $"Is this for {HomeKind(suggested)}, {HomeAddress(suggested)}?";
        const string why = "Pieces placed there then count as yours.";
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, start);
        using var panel = Theme.OnPanel();

        // The answers stand at the right where there's room for the question beside them.
        string[] answers = several ? ["Yes", "Another home", "Not now"] : ["Yes", "Not now"];
        var gap = ImGui.GetStyle().ItemSpacing.X > 0 ? ImGui.GetStyle().ItemSpacing.X / scale : 10;
        var buttons = answers.Sum(a => Widgets.ButtonWidth(a) / scale) + (gap * (answers.Length - 1));
        var words = Math.Max(pen.Width(fonts.Strong, question), pen.Width(fonts.Note, why));
        var beside = Pad + words + 24 + buttons + Pad <= width;
        var lines = pen.Wrap(fonts.Strong, question, width - (Pad * 2)).ToList();
        var tall = 10 + (lines.Count * 21) + 19 + (beside ? 10 : 8 + (ImGui.GetFrameHeight() / scale) + 12);
        draw.AddRectFilled(start, pen.At(width, tall), ImGui.GetColorU32(Theme.Surface), 12 * scale);
        var y = 10f;
        foreach (var line in lines)
        {
            pen.Write(fonts.Strong, Pad, y, 21, Theme.Text, line);
            y += 21;
        }

        pen.Write(fonts.Note, Pad, y, 18.9f, Theme.Muted, pen.Fit(fonts.Note, why, width - (Pad * 2)));
        var x = beside ? width - Pad - buttons : Pad;
        y = beside ? (tall - (ImGui.GetFrameHeight() / scale)) / 2 : y + 27;
        foreach (var answer in answers)
        {
            ImGui.SetCursorScreenPos(pen.At(x, y));
            if (answer == "Yes" ? Widgets.PrimaryButton(answer) : Widgets.Button(answer))
            {
                switch (answer)
                {
                    case "Yes":
                        LinkHome(project, suggested);
                        break;
                    case "Another home":
                        homeAsked = true;
                        break;
                    default:
                        homeHintProject = Guid.Empty;
                        break;
                }
            }

#if QA_BUILD
            Qa.QaProbe.MarkItem($"home-hint.{answer}");
#endif
            x += (Widgets.ButtonWidth(answer) / scale) + gap;
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, tall + 10) * scale);
    }

    /// <summary>
    /// A house's size from the game's plot data (HousingLandSet: one row per district, in the same order as
    /// <see cref="ResidentialDistrict"/>; the subdivision mirrors the main ward when the row lists only 30 plots).
    /// </summary>
    private static PlotSize? HouseSize(Estate estate)
    {
        if (estate.Kind is not (EstateKind.PersonalHouse or EstateKind.FreeCompanyHouse) || estate.Plot < 1)
        {
            return null;
        }

        if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.HousingLandSet>().GetRowOrDefault((uint)estate.District) is not { } row)
        {
            return null;
        }

        var plots = row.LandSet;
        if (plots.Count == 0)
        {
            return null;
        }

        var index = (estate.Plot - 1) % plots.Count;
        return plots[index].PlotSize switch
        {
            0 => PlotSize.Small,
            1 => PlotSize.Medium,
            2 => PlotSize.Large,
            _ => null,
        };
    }

    /// <summary>
    /// "This design places 412 indoor furnishings, but an apartment holds 100." over the rows, only when the project's home
    /// can't hold it (Renomaly approved it, 2026-12-21).
    /// </summary>
    private void DrawPlacementWarning(DecorProject? project, List<WishlistItem> items)
    {
        if (project is null || HomeOf(project) is not { } home)
        {
            return;
        }

        var counted = items.Where(i => plugin.Furniture.TakesSlot(i.ItemId)).ToList();
        var indoor = counted.Where(i => !i.Outdoor).Sum(i => i.Quantity);
        var outdoor = counted.Where(i => i.Outdoor).Sum(i => i.Quantity);
        var warnings = PlacementLimits.Warnings(home.Kind, HouseSize(home), indoor, outdoor);
        if (warnings.Count == 0)
        {
            return;
        }

        using (plugin.Fonts.Note.Push())
        {
            Widgets.WrappedText(Theme.Caution, $"{string.Join(" ", warnings)} You'll only be able to place part of it here.");
        }

        ImGuiHelpers.ScaledDummy(8f);
    }
}
