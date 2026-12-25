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

    /// <summary>What there is to say about a garden's free beds.</summary>
    /// <param name="Chooses">Whether the player chooses a crop for them. Only for patches, and not those a crossbreeding plan uses.</param>
    /// <param name="Cross">Which step the plan is at, such as "Crossbreeding, step 2 of 4", or nothing when it doesn't use the garden.</param>
    /// <param name="Missing">What the player still needs, such as "No seeds in your bags", or nothing.</param>
    private readonly record struct FreeBeds(bool Chooses, string Cross, string Missing)
    {
        public bool Any => Chooses || Cross.Length > 0;

        // The choice has the first line, and whatever else there is comes under it.
        public int Lines => (Chooses ? 1 : 0) + (Cross.Length > 0 ? 1 : 0) + (Missing.Length > 0 ? 1 : 0);
    }

    private FreeBeds FreeBedsOf(Estate home, GardenPage page, DateTimeOffset now)
    {
        if (!plugin.Gardener.On || !plugin.Configuration.GardeningPlants)
        {
            return default;
        }

        var plans = plugin.Gardener.Plans(now);
        var crosses = plans.In(home, harvests: false, plugin.Store.Data.Holiday?.At(home, now));
        var progress = plans.Plans.FirstOrDefault(p => p.Progress.Patches.Any(at => at.Home == home.Id)).Progress;
        var chooses = page.Garden.Planters.Any(p => p.Kind != PlanterKind.Flowerpot && !crosses.Patches.Contains(p.Number));
        var missing = crosses.Lacks != 0 ? $"no {plugin.Crops.Name(crosses.Lacks)} in your bags"
            : chooses ? Planting.Of(page.Garden, plans.Free)?.Missing(page, plugin.Crops.Name(page.Garden.FreeBedsSoil)) ?? string.Empty
            : string.Empty;
        return new(chooses, progress is not null ? $"{CrossPage.Title}, {CrossPage.StepOf(progress)}" : string.Empty, missing.Length > 0 ? HeaderWords.Capital(missing) : string.Empty);
    }

    // Opens the plan the player uses, whichever they looked at last.
    private void OpenCrossInUse()
    {
        if (plugin.Store.Data.Crossbreeding is [var use, ..])
        {
            (plugin.Configuration.CrossTarget, plugin.Configuration.CrossWanted, plugin.Configuration.CrossGoal) = (use.Target, use.Wanted, use.Goal);
            plugin.SaveConfigurationSoon();
            crossing = null;
            OpenPage(MainTab.Crossbreed);
        }
    }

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
