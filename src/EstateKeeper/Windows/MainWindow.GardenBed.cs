using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// One bed of a garden, opened (Renomaly approved the mock-ups, 2026-12-24): what grows in it, how far it is and what is
/// known about it. The player can say that it's been watered, and set right what EstateKeeper couldn't see.
/// </summary>
internal sealed partial class MainWindow
{
    private const string BedMenu = "##garden-bed-menu";
    private const string BedChange = "##garden-bed-change";
    private const string BedsPlanted = "##garden-beds-planted";

    // How long ago something was planted: a number of hours or of days, or nobody knows.
    private static readonly string[] PlantedUnits = ["hours ago", "days ago", "not known"];

    // The bed being set right, and what's chosen for it.
    private BedPlace? changingBed;
    private bool changeAsked;
    private int changeCrop;
    private string changeSearch = string.Empty;
    private int plantedNumber = 1;
    private int plantedUnit = 1;
    private bool plantedTouched;

    // Whether the player asked to say when all beds were planted.
    private bool plantedAsked;

    /// <summary>Whether an open bed has its place beside the patch. Elsewhere it's a small window of its own.</summary>
    private static bool BedsBeside(GardenPage page, float width) =>
        Theme.Display != DisplayOption.Minimal && width >= 740 && page.Garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) <= 1;

    /// <summary>What's known about a bed. Leaves the cursor under it.</summary>
    /// <param name="home">Its home.</param>
    /// <param name="page">Its garden.</param>
    /// <param name="spot">The bed.</param>
    /// <param name="width">The room for it.</param>
    /// <param name="tall">How far down its buttons go, or 0 to have them right under the rest.</param>
    private void DrawBedAbout(Estate home, GardenPage page, BedSpot spot, float width, float tall)
    {
        const float Picture = 64, Row = 32, Label = 104;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var bed = page.NameOf(spot);
        var where = page.Garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) > 1 && !spot.Pot ? $"{bed}, patch {spot.Planter.Number}" : bed;
        var none = spot.Reading.State is BedState.Empty or BedState.Unknown;
        var x = none ? 0 : Picture + 14;
        var y = none ? 0f : (Picture - 47.4f) / 2;
        if (!none)
        {
            Widgets.PiecePicture(IconOf(spot), pen.At(0, 0), Picture * scale);
        }

        pen.Write(fonts.Heading, x, y, 26.4f, Theme.Pale, pen.Fit(fonts.Heading, page.CropOf(spot), width - x - 26));
        pen.Write(fonts.Body, x, y + 26.4f, 21, Theme.Muted, where);
        ImGui.SetCursorScreenPos(pen.At(width - 22, -2));
        var close = ImGui.InvisibleButton("##close-bed", new Vector2(24) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.close-bed", ref close);
#endif
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        pen.Icon(FontAwesomeIcon.Times, width - 10, 10, 15, ImGui.IsItemHovered() ? Theme.Text : Theme.Muted);
        Widgets.Outline(pen.At(width - 22, -2), pen.At(width + 2, 22), 6 * scale);
        y = none ? 47.4f + 10 : Picture + 12;
        if (spot.Reading is { Grown: { } grown, State: not BedState.Ready })
        {
            DrawMeter(pen, 0, y, width, 8, grown, Theme.Surface, Theme.Pale);
            pen.Write(fonts.Note, 0, y + 13, 18.9f, Theme.Muted, $"{(int)(grown * 100)}% grown");
            pen.Right(fonts.Note, width, y + 13, 18.9f, Theme.Muted, page.LeftOf(spot));
            y += 13 + 18.9f + 10;
        }

        foreach (var fact in none ? [] : page.FactsOf(spot))
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            pen.Write(fonts.Note, 0, y, Row, Theme.Muted, fact.Name);
            var face = fact.Text.Tone == Tone.Plain ? fonts.Body : fonts.Strong;
            pen.Write(face, Label, y, Row, fact.Text.Tone == Tone.Plain ? Theme.Text : Theme.Of(fact.Text.Tone), pen.Fit(face, fact.Text.Words, width - Label));
            y += Row;
        }

        if (none)
        {
            var words = spot.Reading.State == BedState.Empty
                ? "Nothing grows here. What you plant shows up by itself."
                : $"Click the {(spot.Pot ? "flowerpot" : "bed")} in the game once, and EstateKeeper knows what grows in it.";
            foreach (var line in pen.Wrap(fonts.Body, words, width))
            {
                pen.Write(fonts.Body, 0, y, 21, Theme.Muted, line);
                y += 21;
            }

            y += 10;
        }

        // The buttons stand at the page's end when there's more above them.
        y = none ? y : Math.Max(y, tall - 12 - 28 - 18);
        Widgets.Rule(pen.At(0, y), width * scale);
        y += 12;
        using var low = new Widgets.Buttons(28);
        if (WateringOf(page).Contains(spot))
        {
            ImGui.SetCursorScreenPos(pen.At(0, y));
            if (GardenStanding() is { } here && here.Home.Id == home.Id && here.Outside != spot.Pot && plugin.Gardener is { On: true, Working: false })
            {
                var now = Widgets.PrimaryButton(spot.Pot ? "Water this flowerpot" : "Water this bed", icon: FontAwesomeIcon.Tint);
#if TEST_COMMANDS
                Qa.TestHook.Press("garden.water-bed", ref now);
#endif
                if (now)
                {
                    PressTend(home, new TendWay([new TendStep(spot.Planter, spot.Bed, TendJob.Water, spot.Bed.Growing)], null), TendQuestionHere);
                }

                ImGui.SameLine(0, 10 * scale);
            }

            var watered = Widgets.IconTextButton(FontAwesomeIcon.Tint, "Mark as watered");
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.watered", ref watered);
#endif
            if (watered)
            {
                MarkWatered(page, [spot]);
            }
        }

        var change = none ? "Set what grows here" : "Change";
        ImGui.SetCursorScreenPos(pen.At(width - (Widgets.LinkWidth(change) / scale), y + 3.5f));
        var asked = Widgets.LinkText(change);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.change-bed", ref asked);
#endif
        if (asked)
        {
            StartChange(home, spot);
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y + 28 + (tall > 0 ? 14 : 2)) * scale);
        if (close)
        {
            openBed = null;
        }
    }

    private void StartChange(Estate home, BedSpot spot)
    {
        (changingBed, changeAsked) = (PlaceOf(home, spot), true);
        (changeCrop, changeSearch, plantedTouched) = (spot.Bed.Crop, string.Empty, false);
        (plantedNumber, plantedUnit) = spot.Bed.PlantedAt is not { } planted ? (1, 2)
            : DateTimeOffset.UtcNow - planted is var ago && ago.TotalHours < 48 ? (Math.Max(0, (int)Math.Round(ago.TotalHours)), 0)
            : ((int)Math.Round(ago.TotalDays), 1);
    }

    /// <summary>The small windows of the garden's page: an open bed where it has no place on the page, and setting beds right.</summary>
    private void DrawBedPopups(Estate home, GardenPage page, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var beside = BedsBeside(page, ImGui.GetContentRegionAvail().X / scale);
        if (bedAsked)
        {
            bedAsked = false;
            if (!beside)
            {
                ImGui.OpenPopup(BedMenu);

                // It opens at the mouse, or in the window's middle when that's still at the garden button.
                var (at, size) = (ImGui.GetWindowPos(), ImGui.GetWindowSize());
                if (!ImGui.IsMouseHoveringRect(at, at + size, false))
                {
                    ImGui.SetNextWindowPos(at + (size / 2), ImGuiCond.Appearing, new Vector2(0.5f));
                }
            }
        }

        if (!beside && openBed is not null)
        {
            using var menu = Widgets.Popup(BedMenu);
            if (menu && OpenBed(home, page) is { } open)
            {
                DrawBedAbout(home, page, open, Math.Min(320, (ImGui.GetMainViewport().Size.X / scale) - 60), 0);
                if (changeAsked || openBed is null)
                {
                    ImGui.CloseCurrentPopup();
                }
            }
            else
            {
                openBed = null;
            }
        }

        if (changeAsked)
        {
            changeAsked = false;
            ImGui.OpenPopup(BedChange);
        }

        DrawBedChange(home, page, now);
        if (plantedAsked)
        {
            (plantedAsked, plantedNumber, plantedUnit) = (false, 1, 1);
            ImGui.OpenPopup(BedsPlanted);
        }

        DrawBedsPlanted(page, now);
    }

    /// <summary>Sets a bed right: what grows in it and when it was planted, or that it's empty.</summary>
    private void DrawBedChange(Estate home, GardenPage page, DateTimeOffset now)
    {
        const float Width = 280;
        using var popup = Widgets.Popup(BedChange);
        if (!popup || page.Spots.FirstOrDefault(s => PlaceOf(home, s) == changingBed) is not { } spot)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextColored(Theme.Muted, $"What grows in {(spot.Pot ? page.Where([spot]) : page.NameOf(spot).ToLowerInvariant())}?");
        ImGui.SetNextItemWidth(Width * scale);
        var chosen = Crops.Find(changeCrop);
        using (var list = Widgets.Combo("##bed-crop", chosen is null ? "Choose a crop" : plugin.Crops.Name(chosen), ImGuiComboFlags.HeightLarge))
        {
            if (list)
            {
                if (ImGui.IsWindowAppearing())
                {
                    ImGui.SetKeyboardFocusHere();
                }

                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##bed-crop-search", "Search crops", ref changeSearch, 40);
                foreach (var crop in Crops.All.Where(c => spot.Pot || !c.PotOnly).OrderBy(c => spot.Pot && !c.PotOnly).ThenBy(plugin.Crops.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var name = plugin.Crops.Name(crop);
                    if (name.Contains(changeSearch.Trim(), StringComparison.CurrentCultureIgnoreCase) && ImGui.Selectable($"{name}##crop-{crop.Id}", crop.Id == changeCrop))
                    {
                        changeCrop = crop.Id;
                    }
                }
            }
        }

        DrawPlantedAgo();
        ImGui.Dummy(new Vector2(0, 2 * scale));
        bool save;
        using (ImRaii.Disabled(chosen is null))
        {
            save = Widgets.PrimaryButton("Save");
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.save-bed", ref save);
#endif
        }

        if (save && chosen is not null)
        {
            var same = !plantedTouched && spot.Bed.Crop == chosen.Id;
            spot.Bed.Tell(chosen, same ? spot.Bed.PlantedAt : PlantedAgo(now), now);
            GardenChanged();
            ImGui.CloseCurrentPopup();
        }

        if (spot.Reading.State == BedState.Empty)
        {
            return;
        }

        ImGui.SameLine();
        var empty = Widgets.Button("It's empty");
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.empty-bed", ref empty);
#endif
        if (empty)
        {
            spot.Bed.Clear(now);
            GardenChanged();
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>Says when all the crops were planted that EstateKeeper found growing.</summary>
    private void DrawBedsPlanted(GardenPage page, DateTimeOffset now)
    {
        using var popup = Widgets.Popup(BedsPlanted);
        var beds = page.Spots.Where(s => s.Reading is { ReadyByThen: true, State: BedState.Growing or BedState.WaterSoon or BedState.Wilting } && s.Bed.Growing is not null).ToList();
        if (!popup || beds.Count == 0)
        {
            return;
        }

        ImGui.TextColored(Theme.Muted, HeaderWords.Capital(page.Where(beds)));
        DrawPlantedAgo(sure: true);
        ImGui.Dummy(new Vector2(0, 2 * ImGuiHelpers.GlobalScale));
        var save = Widgets.PrimaryButton("Save");
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.save-planted", ref save);
#endif
        if (!save)
        {
            return;
        }

        foreach (var spot in beds)
        {
            spot.Bed.Tell(spot.Bed.Growing!, PlantedAgo(now), now);
        }

        GardenChanged();
        ImGui.CloseCurrentPopup();
    }

    private DateTimeOffset? PlantedAgo(DateTimeOffset now) => plantedUnit switch
    {
        0 => now.AddHours(-plantedNumber),
        1 => now.AddDays(-plantedNumber),
        _ => null,
    };

    /// <summary>How long ago something was planted, as a number of hours or days.</summary>
    /// <param name="sure">Whether it has to be known.</param>
    private void DrawPlantedAgo(bool sure = false)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Planted");
        if (plantedUnit < 2)
        {
            ImGui.SameLine();
            plantedTouched |= Widgets.Stepper("planted-number", ref plantedNumber, 0, plantedUnit == 0 ? 72 : 30, inForm: true);
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(116 * ImGuiHelpers.GlobalScale);
        using var units = Widgets.Combo("##planted-unit", PlantedUnits[plantedUnit]);
        if (!units)
        {
            return;
        }

        for (var i = 0; i < (sure ? 2 : 3); i++)
        {
            if (ImGui.Selectable(PlantedUnits[i], i == plantedUnit))
            {
                (plantedUnit, plantedTouched) = (i, true);
            }
        }
    }
}
