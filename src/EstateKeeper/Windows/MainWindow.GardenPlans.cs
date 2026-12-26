using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// Gardening's plans (Renomaly approved the mock-ups, 2026-12-25): the crossbreeding plans the player uses, and the way to
/// a new one.
/// </summary>
internal sealed partial class MainWindow
{
    private bool HasCrosses => plugin.Crops.Crosses.Crossed.Any() || plugin.Store.Data.Crossbreeding is { Count: > 0 };

    private HeaderWords PlansWords => new("Plans", "Plans", "Plans");

    private HeaderWords GrowNewWords => CrossWords;

    private void OpenPlan(CrossUse use)
    {
        (plugin.Configuration.CrossTarget, plugin.Configuration.CrossWanted, plugin.Configuration.CrossGoal) = (use.Target, use.Wanted, use.Goal);
        plugin.SaveConfigurationSoon();
        crossing = null;
        OpenPage(MainTab.GardenPlans);
    }

    private void DrawGardenPlans() => DrawCrossbreed();

    /// <summary>The same on the page itself, where the player wants no pictures and there's no strip.</summary>
    private void DrawGardenActionsHere()
    {
        if (Theme.Display != DisplayOption.Minimal)
        {
            return;
        }

        const float Tall = 34;
        var scale = ImGuiHelpers.GlobalScale;
        var width = ImGui.GetContentRegionAvail().X / scale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        DrawGardenActions(pen, 0, width, 14, strip: false);
        ImGui.SetCursorScreenPos(pen.At(0, Tall));
    }

    /// <summary>What Gardening's own pages have at the right end of the strip under the picture.</summary>
    /// <param name="strip">Whether it's on that strip, and not on the page.</param>
    private void DrawGardenActions(Lettering pen, float from, float end, float middle, bool strip = true)
    {
        const float Tall = 28, Gap = 9;
        var scale = ImGuiHelpers.GlobalScale;
        var small = SmallWindow;
        using var low = new Widgets.Buttons(Tall);
        if (page != MainTab.GrowNew && plugin.Crops.Crosses.Crossed.Any())
        {
            const string Grow = "Create growing plan";
            var wide = Widgets.IconTextButtonWidth(FontAwesomeIcon.Plus, Grow) / scale;
            var brief = small || end - wide < from + 20;
            end -= brief ? Tall : wide;
            ImGui.SetCursorScreenPos(pen.At(end, middle - (Tall / 2)));
            using var stands = Theme.OnPanel(strip);
            var clicked = brief ? Widgets.IconButton("##grow-new", FontAwesomeIcon.Plus) : Widgets.IconTextButton(FontAwesomeIcon.Plus, $"{Grow}##grow-new");
#if TEST_COMMANDS
            Qa.TestHook.Press("gardens.grow", ref clicked);
#endif
            if (brief && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(Grow);
            }

            if (clicked)
            {
                OpenPage(MainTab.GrowNew);
            }

            end -= Gap;
        }

        if (page == MainTab.Gardens && !small && GardensNow() is var all && AsSections(all.Homes))
        {
            var words = all.Homes.Any(h => SectionOpen(all, h)) ? "Fold all" : "Open all";
            end -= Widgets.LinkWidth(words) / scale;
            ImGui.SetCursorScreenPos(pen.At(end, middle - 10.5f));
            var folds = Widgets.LinkText(words);
#if TEST_COMMANDS
            Qa.TestHook.Press("gardens.fold", ref folds);
#endif
            if (folds)
            {
                FoldGardens(all);
            }
        }
    }
}
