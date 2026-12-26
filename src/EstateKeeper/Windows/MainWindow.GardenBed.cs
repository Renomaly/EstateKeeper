using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Travel;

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
    private static bool BedsBeside(float width) => width >= CareBeside;

    /// <summary>What's known about a bed. Leaves the cursor under it.</summary>
    /// <param name="home">Its home.</param>
    /// <param name="page">Its garden.</param>
    /// <param name="spot">The bed.</param>
    /// <param name="width">The room for it.</param>
    private void DrawBedAbout(Estate home, GardenPage page, BedSpot spot, float width)
    {
        const float Picture = 64, Row = 32, Label = 104;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var bed = page.NameOf(spot);
        var where = BedNameOf(page, spot);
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
        if (spot.Reading is { Grown: { } grown, State: not (BedState.Ready or BedState.Stays) })
        {
            DrawMeter(pen, 0, y, width, 8, grown, Theme.Surface, Theme.Pale);
            pen.Write(fonts.Note, 0, y + 13, 18.9f, Theme.Muted, $"{(int)(grown * 100)}% grown");
            pen.Right(fonts.Note, width, y + 13, 18.9f, Theme.Muted, page.LeftOf(spot));
            y += 13 + 18.9f + 10;
        }

        List<BedFact> facts = none ? [] : [.. page.FactsOf(spot)];
        if (!none && spot.Bed.Soil != 0)
        {
            facts.Add(new("Soil", new StatusText(plugin.Crops.Name(spot.Bed.Soil), Tone.Plain)));
        }

        foreach (var fact in facts)
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            pen.Write(fonts.Note, 0, y, Row, Theme.Muted, fact.Name);
            var face = fact.Text.Tone == Tone.Plain ? fonts.Body : fonts.Strong;
            var end = width;
            if (fact.How is { } how)
            {
                // Others can water it too, so it says how sure this is.
                var (sign, ink, sure) = how switch
                {
                    Certainty.Seen => (FontAwesomeIcon.Check, Theme.Good, "confirmed"),
                    Certainty.Estimated => ((FontAwesomeIcon?)null, Theme.Estimate, "~ estimated"),
                    _ => (null, Theme.Muted, "unknown"),
                };
                end = pen.Right(fonts.NoteStrong, width, y, Row, ink, sure);
                if (sign is { } mark)
                {
                    end -= 14;
                    pen.Icon(mark, end + 5, y + (Row / 2) + 0.5f, 10, ink);
                }

                end -= 10;
            }

            var said = pen.Fit(face, fact.Text.Words, end - Label);
            pen.Write(face, Label, y, Row, fact.Text.Tone == Tone.Plain ? Theme.Text : Theme.Of(fact.Text.Tone), said);
            if (said != fact.Text.Words && OnRow(pen.At(0, y), pen.At(width, y + Row)))
            {
                Widgets.Tooltip(fact.Text.Words);
            }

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

        Widgets.Rule(pen.At(0, y), width * scale);
        y += 12;
        using var low = new Widgets.Buttons(28);
        var change = none ? "Set what grows here" : "Change";
        var room = width - (Widgets.LinkWidth(change) / scale) - 12;
        var along = 0f;
        if (BedJobOf(spot) is var (job, does, icon) && plugin.Gardener is { On: true, Working: false })
        {
            var here = GardenStanding() is { } stands && stands.Home.Id == home.Id ? stands.Outside != spot.Pot : (bool?)null;
            var trip = here is null ? Trip.For(home) : null;
            if (here == true || trip is not null)
            {
                does = trip is null ? does : $"Travel and {char.ToLowerInvariant(does[0])}{does[1..]}";
                ImGui.SetCursorScreenPos(pen.At(0, y));
                var pressed = Widgets.PrimaryButton($"{does}##bed-job", icon: icon);
#if TEST_COMMANDS
                Qa.TestHook.Press(job == TendJob.Water ? "garden.water-bed" : job == TendJob.Harvest ? "garden.harvest-bed" : "garden.plant-bed", ref pressed);
#endif
                if (pressed && job == TendJob.Plant)
                {
                    AskToPlant(home, page, spot);
                }
                else if (pressed)
                {
                    PressTend(home, new TendWay([new TendStep(spot.Planter, spot.Bed, job, spot.Bed.Growing)], trip, Chosen: true), TendQuestionHere);
                }

                along = (Widgets.IconTextButtonWidth(icon, does) / scale) + 10;
            }
        }

        if (WateringOf(page).Contains(spot))
        {
            const string Watered = "Mark as watered";
            if (along + (Widgets.IconTextButtonWidth(FontAwesomeIcon.Tint, Watered) / scale) > room)
            {
                (along, y) = (0, y + 36);
            }

            ImGui.SetCursorScreenPos(pen.At(along, y));
            var watered = Widgets.IconTextButton(FontAwesomeIcon.Tint, Watered);
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.watered", ref watered);
#endif
            if (watered)
            {
                MarkWatered(page, [spot]);
            }
        }

        ImGui.SetCursorScreenPos(pen.At(width - (Widgets.LinkWidth(change) / scale), y + 3.5f));
        var asked = Widgets.LinkText(change);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.change-bed", ref asked);
#endif
        if (asked)
        {
            StartChange(home, spot);
        }

        y += 28;
        if (plugin.Gardener.On)
        {
            y = DrawBedCare(page, spot, pen, y + 18, width);
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y + 2) * scale);
        if (close)
        {
            openBed = null;
        }
    }

    // What can be done to this bed alone, or null when it only grows.
    private static (TendJob Job, string Words, FontAwesomeIcon Icon)? BedJobOf(BedSpot spot) => spot.Reading switch
    {
        { State: BedState.Ready } => (TendJob.Harvest, "Harvest it", FontAwesomeIcon.HandPaper),
        { State: BedState.Empty } when !spot.Pot => (TendJob.Plant, "Plant it", FontAwesomeIcon.Seedling),
        { State: BedState.Wilting or BedState.WaterSoon } or { State: BedState.Growing, WaterBy: not null } or { State: BedState.Dead, Seen: false } => (TendJob.Water, "Water it", FontAwesomeIcon.Tint),
        _ => null,
    };

    /// <summary>What may be done to one bed, and what it gets after a harvest. Returns where it ends.</summary>
    private float DrawBedCare(GardenPage page, BedSpot spot, Lettering pen, float y, float width)
    {
        const float Row = 36, Reach = 7;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        pen.Write(fonts.Stat, 0, y, 22.5f, Theme.Pale, "Automatic care");
        y += 28;
        var garden = page.Garden.Rule ?? TendRule.Everything;
        foreach (var rule in new TendRule?[] { null }.Concat(TendRules.All.Skip(1).Select(r => (TendRule?)r)))
        {
            var (words, icon) = rule switch
            {
                null => ("Follow garden settings", FontAwesomeIcon.Seedling),
                TendRule.OnlyWater => (TendRules.NameOf(TendRule.OnlyWater), FontAwesomeIcon.Tint),
                TendRule.WaterAndFertilize => (TendRules.NameOf(TendRule.WaterAndFertilize), FontAwesomeIcon.Flask),
                TendRule.HarvestOnly => (TendRules.NameOf(TendRule.HarvestOnly), FontAwesomeIcon.HandPaper),
                _ => (TendRules.NameOf(TendRule.LeaveAlone), FontAwesomeIcon.Ban),
            };
            var on = spot.Bed.Rule == rule;
            var (min, max) = (pen.At(-Reach, y), pen.At(width + Reach, y + Row - 2));
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##bed-rule-{words}", max - min);
#if TEST_COMMANDS
            Qa.TestHook.Press($"garden.bed-rule.{words}", ref clicked, on);
#endif
            var hovered = ImGui.IsItemHovered();
            if (on || hovered)
            {
                ImGui.GetWindowDrawList().AddRectFilled(min, max, ImGui.GetColorU32(on ? Theme.Surface2 : Theme.Surface), 9 * scale);
            }

            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            Widgets.Outline(min, max, 9 * scale);
            pen.Icon(icon, 9, y + ((Row - 2) / 2), 13, on ? Theme.Text : Theme.Muted);
            var end = on && rule is null ? pen.Right(fonts.Note, width, y, Row - 2, Theme.Muted, garden == TendRule.LeaveAlone ? "excluded" : TendRules.NameOf(garden).ToLowerInvariant()) - 10 : width;
            var font = on ? fonts.Strong : fonts.Body;
            pen.Write(font, 28, y, Row - 2, Theme.Text, pen.Fit(font, words, end - 28));
            if (clicked && !on)
            {
                spot.Bed.Rule = rule;
                tendWays.Clear();
                GardenChanged();
            }

            y += Row;
        }

        if (spot.Pot)
        {
            return y;
        }

        // What it gets after its harvest.
        const float Last = 42;
        y += 4;
        Widgets.Rule(pen.At(0, y), width * scale);
        const string Label = "Replant with";
        pen.Write(fonts.Body, 0, y, Last, Theme.Text, Label);
        var same = Crops.Find(page.Garden.FreeBedsGet) is { } usual ? $"The garden's crop, {plugin.Crops.Name(usual)}" : "The garden's crop";
        var says = spot.Bed.Then switch { null => same, 0 => "Nothing", _ => Crops.Find(spot.Bed.Then.Value) is { } crop ? plugin.Crops.Name(crop) : same };
        using var medium = fonts.Medium.Push();
        var arrow = Widgets.PlainComboWidth(string.Empty) / scale;
        says = pen.Fit(fonts.Medium, [says, "The garden's crop"], width - pen.Width(fonts.Body, Label) - 16 - arrow);
        ImGui.SetCursorScreenPos(pen.At(width - (Widgets.PlainComboWidth(says) / scale), y + ((Last - (ImGui.GetFrameHeight() / scale)) / 2)));
        using var list = Widgets.PlainCombo("##bed-then", says, ImGuiComboFlags.HeightLarge);
#if QA_BUILD
        Qa.QaProbe.MarkItem("garden.bed-then");
#endif
        if (!list)
        {
            return y + Last;
        }

        if (ImGui.Selectable("The garden's crop", spot.Bed.Then is null))
        {
            Choose(null);
        }

        if (ImGui.Selectable("Nothing", spot.Bed.Then == 0))
        {
            Choose(0);
        }

        foreach (var crop in Crops.All.Where(c => !c.PotOnly && (plugin.Gardener.Held(c.Seed) > 0 || c.Id == spot.Bed.Then)).OrderBy(plugin.Crops.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            if (ImGui.Selectable($"{plugin.Crops.Name(crop)}, {HeaderWords.Counted(plugin.Gardener.Held(crop.Seed), "seed")}##then-{crop.Id}", spot.Bed.Then == crop.Id))
            {
                Choose(crop.Id);
            }
        }

        return y + Last;

        void Choose(int? crop)
        {
            spot.Bed.Then = crop;
            tendWays.Clear();
            GardenChanged();
        }
    }

    private void StartChange(Estate home, BedSpot spot)
    {
        (changingBed, changeAsked) = (PlaceOf(home, spot), true);
        (changeCrop, changeSearch, plantedTouched) = (spot.Bed.Crop, string.Empty, false);
        (plantedNumber, plantedUnit) = spot.Bed.PlantedAt is not { } planted ? (1, 2)
            : plugin.GardenTime.Now - planted is var ago && ago.TotalHours < 48 ? (Math.Max(0, (int)Math.Round(ago.TotalHours)), 0)
            : ((int)Math.Round(ago.TotalDays), 1);
    }

    /// <summary>The small windows of the garden's page: an open bed where it has no place on the page, and setting beds right.</summary>
    private void DrawBedPopups(Estate home, GardenPage page, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var beside = BedsBeside(ImGui.GetContentRegionAvail().X / scale);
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
                DrawBedAbout(home, page, open, Math.Min(340, (ImGui.GetMainViewport().Size.X / scale) - 60));
                if (changeAsked || openBed is null || Question.AnyOpen)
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
