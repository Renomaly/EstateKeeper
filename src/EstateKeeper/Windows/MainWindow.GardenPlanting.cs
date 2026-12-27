using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// What a garden's free beds get when EstateKeeper gardens (Renomaly approved the mock-ups, 2026-12-25): the crop, and the
/// soil it's planted in, from the player's bags. Choosing plants nothing yet: the player plants now, or saves it for later.
/// </summary>
internal sealed partial class MainWindow
{
    private const string PlantFree = "garden-plant-free";

    // What the player is choosing: the crop, its soil, one bed or null for all free ones, and whether they get it again.
    private int plantCrop;
    private uint plantSoil = Soils.Potting;
    private BedPlace? plantBed;
    private bool plantAgain;
    private bool plantOwned = true;
    private string plantSearch = string.Empty;

    private void AskToPlant(Estate home, GardenPage page, BedSpot? bed = null)
    {
        var garden = page.Garden;
        (plantCrop, plantSoil) = bed?.Bed.Then is > 0 and var own ? (own, bed.Bed.ThenSoil) : (garden.FreeBedsGet, garden.FreeBedsSoil);
        (plantBed, plantAgain, plantSearch) = (bed is null ? null : PlaceOf(home, bed), garden.FreeBedsOnce is null, string.Empty);
        Question.Open(PlantFree);
    }

    // The beds that can be planted now: a plan keeps its own, and the player may want some left alone.
    private List<BedSpot> FreeSpots(Estate home, GardenPage page)
    {
        var all = GardensNow();
        var choices = plugin.Gardener.On ? plugin.Configuration.GardeningChoices() : TendChoices.ByHand;
        return [.. page.Spots.Where(s => !s.Pot && s.Reading.State == BedState.Empty && all.Keeps(home, s.Planter) is null && TendRules.Allow(TendJob.Plant, page.Garden, s.Bed, inPlan: false, choices))];
    }

    /// <summary>The window that chooses a crop for the free beds: planted now, or saved for the next time the garden is tended.</summary>
    private void DrawPlantFree(Estate home, GardenPage page, DateTimeOffset now)
    {
        var open = true;
        using var question = Question.Ask(PlantFree, plantBed is null ? "Plant the free beds" : "Plant this bed", 400, ref open, tallest: 720);
        if (!question)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var free = plugin.Gardener.Plans(now).Free;
        var spots = FreeSpots(home, page);
        var beds = plantBed is { } one ? [.. spots.Where(s => PlaceOf(home, s) == one)] : spots;
        Question.Explain($"{HomeText.Name(home)}, {(plantBed is { } at && page.Spots.FirstOrDefault(s => PlaceOf(home, s) == at) is { } spot ? page.Where([spot]) : beds.Count > 0 ? page.Where(beds) : "no bed is free now")}");

        var width = ImGui.GetContentRegionAvail().X / scale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        pen.Write(fonts.Stat, 0, 2, 22.5f, Theme.Pale, "Seed");
        pen.Right(fonts.Note, width - 38 - 9, 2, 22, Theme.Muted, "Only what I own");
        ImGui.SetCursorScreenPos(pen.At(width - 38, 2));
        var owned = Widgets.Toggle("##plant-owned", ref plantOwned);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.plant.owned", ref owned, plantOwned);
#endif
        ImGui.SetCursorScreenPos(pen.At(0, 30));
        var crops = Crops.All
            .Where(c => !c.PotOnly && (!plantOwned || free(c.Seed) > 0 || c.Id == plantCrop))
            .OrderBy(c => c.Id == plantCrop ? 0 : 1).ThenBy(plugin.Crops.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (crops.Count > 5)
        {
            ImGui.SetNextItemWidth(-1);
            Widgets.SearchField("##plant-search", "Search seeds", ref plantSearch, 40);
            crops.RemoveAll(c => !plugin.Crops.Name(c).Contains(plantSearch.Trim(), StringComparison.CurrentCultureIgnoreCase));
        }

        if (crops.Count == 0)
        {
            Question.Explain(plantOwned && plantSearch.Length == 0 ? "There are no seeds in your bags." : "No seeds match.");
        }

        using (var list = ImRaii.Child("##plant-seeds", new Vector2(0, Math.Min(4.5f, crops.Count) * PickTall * scale)))
        {
            using var rows = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            foreach (var crop in list ? crops : [])
            {
                var held = Math.Max(0, free(crop.Seed));
                if (DrawPick($"seed-{crop.Id}", plugin.Crops.Icon(crop), plugin.Crops.Name(crop), crop.Id == plantCrop ? $"{held} in your bags" : $"{held}", crop.Id == plantCrop))
                {
                    plantCrop = crop.Id;
                }
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, "Soil");
        ImGui.SetCursorScreenPos(pen.At(0, 26));
        var soils = Soils.All.Where(s => s == plantSoil || s == Soils.Potting || free(s) > 0).ToList();
        using (var list = ImRaii.Child("##plant-soils", new Vector2(0, Math.Min(3.5f, soils.Count) * PickTall * scale)))
        {
            using var rows = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            foreach (var soil in list ? soils : [])
            {
                if (DrawPick($"soil-{soil}", plugin.Crops.Icon(soil), plugin.Crops.Name(soil), $"{Math.Max(0, free(soil)):N0}", soil == plantSoil, Soils.GoodFor(soil)))
                {
                    plantSoil = soil;
                }
            }
        }

        if (plantBed is null)
        {
            Widgets.Divider();
            pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
            pen.Write(fonts.Body, 0, 0, 24, Theme.Text, "Replant after each harvest");
            ImGui.SetCursorScreenPos(pen.At(width - 38, 1));
            var again = Widgets.Toggle("##plant-again", ref plantAgain);
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.plant.again", ref again, plantAgain);
#endif
            ImGui.SetCursorScreenPos(pen.At(0, 24));
            ImGui.Dummy(new Vector2(1, 4) * scale);
        }

        var chosen = Crops.Find(plantCrop);
        var some = chosen is null ? 0 : Math.Min(beds.Count, Math.Min(free(chosen.Seed), free(plantSoil)));
        var here = GardenStanding() is { } stands && stands.Home.Id == home.Id;
        var trip = here ? null : Trip.For(home);
        var plants = some > 0 && plugin.Gardener.On && !plugin.Gardener.Working && !plugin.Gathering.Going && (trip is not null || GardenStanding() is { Outside: true });
        ImGuiHelpers.ScaledDummy(4f);
        using (ImRaii.Disabled(chosen is null))
        {
            var save = plants ? "Only save this" : "Save";
            var number = plantBed is null ? HeaderWords.Counted(some, "bed") : "it";
            if (plants)
            {
                var plant = Widgets.PrimaryButton($"{(trip is null ? $"Plant {number} now" : $"Travel and plant {number}")}##plant-now", icon: FontAwesomeIcon.Seedling);
#if TEST_COMMANDS
                Qa.TestHook.Press("garden.plant.now", ref plant);
#endif
                if (plant)
                {
                    SavePlanting(home, page, now);
                    Question.Close();
                    PressTend(home, new TendWay([.. beds.Take(some).Select(s => new TendStep(s.Planter, s.Bed, TendJob.Plant, chosen, plantSoil))], trip, Chosen: true), TendQuestionHere);
                    return;
                }

                Widgets.Beside(Widgets.ButtonWidth(save), 8 * scale);
            }

            var saves = plants ? Widgets.Button(save) : Widgets.PrimaryButton(save);
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.plant.save", ref saves);
#endif
            if (saves)
            {
                SavePlanting(home, page, now);
                Question.Close();
                return;
            }
        }

        Question.Explain(plugin.Gardener.On ? "Choosing a seed plants nothing yet. Saved, it's planted the next time this garden is tended." : "Choosing a seed plants nothing. It becomes one of your tasks for this garden.");
        if (plantBed is null && page.Garden.FreeBedsGet != 0)
        {
            var none = Widgets.LinkText("Leave the free beds empty", quiet: true);
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.plant.none", ref none);
#endif
            if (none)
            {
                (page.Garden.FreeBedsGet, page.Garden.FreeBedsOnce) = (0, null);
                tendWays.Clear();
                GardenChanged();
                Question.Close();
            }
        }
    }

    private void SavePlanting(Estate home, GardenPage page, DateTimeOffset now)
    {
        if (plantBed is { } place)
        {
            if (page.Spots.FirstOrDefault(s => PlaceOf(home, s) == place) is { } spot)
            {
                spot.Bed.Choose(plantCrop, plantSoil);
            }
        }
        else
        {
            var garden = page.Garden;
            (garden.FreeBedsGet, garden.FreeBedsSoil, garden.FreeBedsOnce) = (plantCrop, plantSoil, plantAgain ? null : now);
        }

        tendWays.Clear();
        GardenChanged();
    }

    private const float PickTall = 42;

    /// <summary>One line of a list to pick from: its picture, its name and how many there are. Returns true when clicked.</summary>
    private bool DrawPick(string id, uint icon, string name, string note, bool on, string? tip = null)
    {
        const float Picture = 32;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var width = ImGui.GetContentRegionAvail().X / scale;
        var (min, max) = (pen.At(0, 1), pen.At(width, PickTall - 1));
        var clicked = ImGui.InvisibleButton($"##pick-{id}", new Vector2(width, PickTall) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"garden.pick.{name}", ref clicked, on);
#endif
        var hovered = ImGui.IsItemHovered();
        if (on || hovered)
        {
            ImGui.GetWindowDrawList().AddRectFilled(min, max, ImGui.GetColorU32(on ? Theme.Surface3 : Theme.Surface2), 9 * scale);
        }

        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (tip is not null)
            {
                Widgets.Tooltip(tip);
            }
        }

        Widgets.Outline(min, max, 9 * scale);
        Widgets.PiecePicture(icon, pen.At(6, (PickTall - Picture) / 2), Picture * scale);
        var end = width - 10;
        if (on)
        {
            pen.Icon(FontAwesomeIcon.Check, end - 6, PickTall / 2, 12, Theme.Text);
        }

        end = pen.Right(fonts.Note, end - (on ? 20 : 0), 0, PickTall, Theme.Muted, note) - 10;
        var font = on ? fonts.Strong : fonts.Body;
        pen.Write(font, 6 + Picture + 11, 0, PickTall, Theme.Text, pen.Fit(font, name, end - 6 - Picture - 11));
        return clicked;
    }
}
