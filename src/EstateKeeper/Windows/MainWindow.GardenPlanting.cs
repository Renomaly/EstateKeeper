using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Windows;

/// <summary>
/// What a garden's free beds get when EstateKeeper gardens (Renomaly approved the mock-ups, 2026-12-24): the crop, and the
/// soil it's planted in, from the player's bags. Nothing until the player picks a crop.
/// </summary>
internal sealed partial class MainWindow
{
    private const string FreeBedsLabel = "Free beds get";

    // Only patches: what a flowerpot gets isn't part of the plan.
    private bool ChoosesFreeBeds(GardenPage page) =>
        plugin.Gardener.On && plugin.Configuration.GardeningPlants && page.Garden.Planters.Any(p => p.Kind != PlanterKind.Flowerpot);

    // What the player still needs for it, such as "No seeds in your bags", or nothing.
    private string FreeBedsMiss(GardenPage page) =>
        ChoosesFreeBeds(page) && Planting.Of(page.Garden, plugin.Gardener.Held)?.Missing(page, plugin.Crops.Name(page.Garden.FreeBedsSoil)) is { Length: > 0 } missing ? HeaderWords.Capital(missing) : string.Empty;

    private string FreeBedsWords(GardenPage page) => Crops.Find(page.Garden.FreeBedsGet) is { } crop ? plugin.Crops.Name(crop) : "nothing";

    private float FreeBedsWidth(GardenPage page, Lettering pen)
    {
        using var font = plugin.Fonts.NoteStrong.Push();
        return pen.Width(plugin.Fonts.Note, FreeBedsLabel) + 7 + (Widgets.PlainComboWidth(FreeBedsWords(page)) / ImGuiHelpers.GlobalScale);
    }

    /// <summary>The choice at the left of the garden's last line.</summary>
    private void DrawFreeBeds(GardenPage page, Lettering pen, float tall, float end)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var from = pen.Write(fonts.Note, 0, 0, tall, Theme.Muted, FreeBedsLabel) + 7;
        using var font = fonts.NoteStrong.Push();
        var arrow = Widgets.PlainComboWidth(string.Empty) / scale;
        ImGui.SetCursorScreenPos(pen.At(from, (tall - (ImGui.GetFrameHeight() / scale)) / 2));
        using var list = Widgets.PlainCombo("##free-beds", pen.Fit(fonts.NoteStrong, FreeBedsWords(page), end - from - arrow), ImGuiComboFlags.HeightLarge);
#if QA_BUILD
        Qa.QaProbe.MarkItem("garden.free-beds");
#endif
        if (list)
        {
            DrawFreeBedChoices(page.Garden);
        }
        else if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(Planting.Of(page.Garden, plugin.Gardener.Held) is not { } planting
                ? $"{TendPage.Press} plants the crop you choose here, with seeds and soil from your bags."
                : $"{HeaderWords.Counted(planting.Seeds, "seed")} and {planting.Soils:N0} {plugin.Crops.Name(planting.Soil)} in your bags");
        }
    }

    /// <summary>The crops with seeds in the player's bags, and the soils.</summary>
    private void DrawFreeBedChoices(Garden garden)
    {
        using var font = plugin.Fonts.Body.Push();
        using var ink = ImRaii.PushColor(ImGuiCol.Text, Theme.Text);
        var held = plugin.Gardener.Held;
        if (ImGui.Selectable("Nothing", garden.FreeBedsGet == 0))
        {
            Choose(0, garden.FreeBedsSoil);
        }

        var crops = Planting.Choices(garden, held).OrderBy(c => plugin.Crops.Name(c.Crop), StringComparer.CurrentCulture).ToList();
        foreach (var (crop, seeds) in crops)
        {
            if (ImGui.Selectable($"{plugin.Crops.Name(crop)}, {HeaderWords.Counted(seeds, "seed")}##crop-{crop.Id}", garden.FreeBedsGet == crop.Id))
            {
                Choose(crop.Id, garden.FreeBedsSoil);
            }
        }

        if (crops.Count == 0)
        {
            ImGui.TextColored(Theme.Muted, "There are no seeds in your bags.");
            return;
        }

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.TextColored(Theme.Muted, "Planted in");
        foreach (var (soil, count) in Planting.SoilChoices(garden, held))
        {
            if (ImGui.Selectable($"{plugin.Crops.Name(soil)}, {count:N0}##soil-{soil}", garden.FreeBedsSoil == soil))
            {
                Choose(garden.FreeBedsGet, soil);
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(Soils.GoodFor(soil));
            }
        }

        void Choose(int crop, uint soil)
        {
            (garden.FreeBedsGet, garden.FreeBedsSoil) = (crop, soil);
            tendWays.Clear();
            GardenChanged();
        }
    }
}
