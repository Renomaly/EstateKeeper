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
/// Sets right what EstateKeeper missed, on a bed's page: what grows there, a harvest, and what came out of it (mock-ups 50
/// and 51, approved by Renomaly, 2026-12-26). Everything the player says stands under "Your records" and can be undone.
/// </summary>
internal sealed partial class MainWindow
{
    private const string BedChange = "garden-bed-change", HarvestAsk = "garden-harvest";
    private const float RecordRow = 38;

    // The bed being set right, and what's chosen for it.
    private BedPlace? changingBed;
    private int changeCrop;
    private uint changeSoil;
    private string changeSearch = string.Empty;

    // The harvest being written down, or the one whose numbers are corrected.
    private BedPlace? harvestBed;
    private BedHarvest? harvestOf;
    private int harvestCrop, harvestDays, harvestCrops, harvestSeed, harvestNow;

    // The player set something right, and every page follows it.
    private void Corrected()
    {
        tendWays.Clear();
        planViews.Clear();
        GardenChanged();
    }

    private void UndoRecord(OwnRecord record)
    {
        var all = plugin.CrossPlans.Undo(record);
        Corrected();
        if (!all)
        {
            Plugin.NotificationManager.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
            {
                Title = "EstateKeeper",
                Content = "Undone. What the game has shown since then stays.",
                Type = Dalamud.Interface.ImGuiNotification.NotificationType.Info,
            });
        }
    }

    /// <summary>What was just set right can be taken back for a few seconds here, and later on the bed's page.</summary>
    private void OfferUndo(string text, OwnRecord? record)
    {
        if (record is not null)
        {
            OfferUndo(text, () => UndoRecord(record));
        }
    }

    /// <summary>What can be set right about a bed. Returns where it ends.</summary>
    private float DrawBedCorrections(Estate home, GardenPage page, BedSpot spot, Lettering pen, float y, float width)
    {
        var bed = spot.Bed;
        var harvests = plugin.Store.Data.Harvests;
        var last = harvests?.LastOf(home.Id, spot.Planter, bed.Number);
        var missed = harvests is null ? bed.Had : harvests.Missed(home.Id, spot.Planter, bed);
        var grows = bed.Look is not (BedLook.Empty or BedLook.Unseen);
        List<(string About, string Does, string Mark, Action Do)> rows =
        [
            grows ? ("Crop, soil or planting date", "Change", "garden.change-bed", () => StartChange(home, spot)) : ("Something grows here", "Set crop", "garden.change-bed", () => StartChange(home, spot)),
        ];
        if (last is not null)
        {
            rows.Add(("Crops or seeds received", "Correct", "garden.correct-harvest", () => StartHarvest(home, page, spot, last)));
        }

        if (bed.Growing is not null || missed is not null)
        {
            rows.Add(("Harvest not recorded", "Record harvest", "garden.record-harvest", () => StartHarvest(home, page, spot, null)));
        }

        if (bed.Look != BedLook.Empty)
        {
            rows.Add(("Nothing grows here", "Mark as empty", "garden.empty-bed", () =>
            {
                var record = plugin.CrossPlans.Correct(c => c.Emptied(home, bed));
                Corrected();
                OfferUndo($"{BedNameOf(page, spot)} is marked as empty.", record);
            }));
        }

        y = RecordsHead(pen, "Corrections", y);
        Action? press = null;
        foreach (var (about, does, mark, act) in rows)
        {
            Widgets.Rule(pen.At(0, y), width * ImGuiHelpers.GlobalScale);
            var room = Widgets.LinkWidth(does) / ImGuiHelpers.GlobalScale;
            pen.Write(plugin.Fonts.Body, 0, y, RecordRow, Theme.Text, pen.Fit(plugin.Fonts.Body, about, width - room - 12));
            press = RecordLink(pen, does, mark, width - room, y + ((RecordRow - 21) / 2)) ? act : press;
            y += RecordRow;
        }

        press?.Invoke();
        return y + 16;
    }

    /// <summary>What the player set right about a bed, newest first, each with its undo. Returns where it ends.</summary>
    private float DrawBedRecords(Estate home, BedSpot spot, Lettering pen, float y, float width, GardenClock clock)
    {
        const float Row = 53, Undo = 40;
        var records = plugin.CrossPlans.Records.Where(r => r.IsAbout(home.Id, spot.Planter, spot.Bed.Number)).ToList();
        if (records.Count == 0)
        {
            return y;
        }

        var fonts = plugin.Fonts;
        OwnRecordText says = new(plugin.Crops.Names, plugin.Crops.Name, clock);
        y = RecordsHead(pen, "Your records", y);
        OwnRecord? undone = null;
        for (var i = 0; i < records.Count; i++)
        {
            Widgets.Rule(pen.At(0, y), width * ImGuiHelpers.GlobalScale);
            var title = says.Title(records[i]);
            var said = pen.Fit(fonts.Body, title, width - Undo - 12);
            pen.Write(fonts.Body, 0, y + 5, 22, Theme.Text, said);
            pen.Write(fonts.Note, 0, y + 27, 18.9f, Theme.Muted, says.When(records[i]));
            if (said != title && OnRow(pen.At(0, y), pen.At(width - Undo - 12, y + Row)))
            {
                Widgets.Tooltip(title);
            }

            undone = RecordLink(pen, $"Undo##record-{i}", $"garden.undo-record.{i + 1}", width - (Widgets.LinkWidth("Undo") / ImGuiHelpers.GlobalScale), y + ((Row - 21) / 2)) ? records[i] : undone;
            y += Row;
        }

        if (undone is not null)
        {
            UndoRecord(undone);
        }

        return y + 16;
    }

    private float RecordsHead(Lettering pen, string name, float y)
    {
        pen.Write(plugin.Fonts.Stat, 0, y, 22.5f, Theme.Pale, name);
        return y + 30;
    }

    private bool RecordLink(Lettering pen, string words, string mark, float x, float y)
    {
        // While EstateKeeper works there, the beds change by themselves.
        using var off = ImRaii.Disabled(plugin.Gardener.Working);
        ImGui.SetCursorScreenPos(pen.At(x, y));
        var clicked = Widgets.LinkText(words);
#if TEST_COMMANDS
        Qa.TestHook.Press(mark, ref clicked);
#endif
        return clicked;
    }

    private void StartChange(Estate home, BedSpot spot)
    {
        (changingBed, changeCrop, changeSoil, changeSearch, plantedTouched) = (PlaceOf(home, spot), spot.Bed.Crop, spot.Bed.Soil, string.Empty, false);
        (plantedNumber, plantedUnit) = spot.Bed.PlantedAt is not { } planted ? (1, spot.Bed.Growing is null ? 1 : 2)
            : plugin.GardenTime.Now - spot.Planter.Really(planted) is var ago && ago.TotalHours < 48 ? (Math.Max(0, (int)Math.Round(ago.TotalHours)), 0)
            : ((int)Math.Round(ago.TotalDays), 1);
        Question.Open(BedChange);
    }

    /// <summary>What grows in a bed, in which soil, and when it was planted.</summary>
    private void DrawBedChange(Estate home, GardenPage page, DateTimeOffset now)
    {
        if (page.Spots.FirstOrDefault(s => PlaceOf(home, s) == changingBed) is not { } spot)
        {
            return;
        }

        var open = true;
        using var question = Question.Ask(BedChange, spot.Bed.Look is BedLook.Empty or BedLook.Unseen ? "What grows here" : "Change this bed", 440, ref open);
        if (!question)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        Question.Explain(BedAt(home, page, spot));
        ChooseCrop("Crop", ref changeCrop, spot, "Choose a crop", none: null);
        var soil = changeSoil == 0 ? "Not known" : plugin.Crops.Name(changeSoil);
        LimitRow("Soil", string.Empty, Widgets.PlainComboWidth(soil) / scale, () =>
        {
            using var list = Widgets.PlainCombo("##bed-soil", soil, ImGuiComboFlags.HeightLarge);
            foreach (var item in list ? Soils.All.Append(0u) : [])
            {
                if (ImGui.Selectable(item == 0 ? "Not known" : plugin.Crops.Name(item), item == changeSoil))
                {
                    changeSoil = item;
                }
            }
        });

        // A day that's known is only replaced by another one.
        var known = spot.Bed.PlantedAt is not null && spot.Bed.Crop == changeCrop;
        var unit = PlantedUnits[plantedUnit];
        var number = plantedUnit < 2 ? Widgets.StepperWidth(plantedNumber) + ImGui.GetStyle().ItemSpacing.X : 0;
        LimitRow("Planted", string.Empty, (number + Widgets.PlainComboWidth(unit)) / scale, () =>
        {
            if (plantedUnit < 2)
            {
                plantedTouched |= Widgets.Stepper("planted-number", ref plantedNumber, 0, plantedUnit == 0 ? 72 : GardenCorrections.MostDays, inForm: true);
                ImGui.SameLine();
            }

            using var units = Widgets.PlainCombo("##planted-unit", unit);
            for (var i = 0; units && i < (known ? 2 : 3); i++)
            {
                if (ImGui.Selectable(PlantedUnits[i], i == plantedUnit))
                {
                    (plantedUnit, plantedTouched) = (i, true);
                }
            }
        });
        if (Crops.Find(changeCrop) is not { } crop || (crop == spot.Bed.Growing && changeSoil == spot.Bed.Soil && !plantedTouched))
        {
            Question.Answers();
            return;
        }

        Question.Explain(PlanAt(home, spot) is { } plan ? $"{CrossPage.TitleOf(plan, plugin.Crops.Names)} is recalculated within its limits." : "Its times are calculated again.");
        if (Question.Answers(("Cancel", Answer.Plain), ("Save changes", Answer.Next)) is not { } answer)
        {
            return;
        }

        if (answer == 0)
        {
            Question.Close();
            return;
        }

        var (item, planted) = (changeSoil, plantedTouched || !known ? PlantedAgo(now) : null);
        plugin.CrossPlans.Correct(c => c.Changed(home, spot.Planter, spot.Bed, crop, item, planted));
        Corrected();
        Question.Close();
    }

    private void StartHarvest(Estate home, GardenPage page, BedSpot spot, BedHarvest? each)
    {
        var bed = spot.Bed;
        var missed = plugin.Store.Data.Harvests is { } log ? log.Missed(home.Id, spot.Planter, bed) : bed.Had;
        (harvestBed, harvestOf, harvestNow, changeSearch) = (PlaceOf(home, spot), each, 0, string.Empty);
        harvestCrop = each?.Crop ?? missed?.Crop ?? bed.Crop;
        harvestCrops = each?.Crops ?? Crops.Find(harvestCrop)?.YieldIn(missed?.Soil ?? bed.Soil) ?? 1;
        harvestSeed = each?.Seed ?? 0;

        // Most likely it was as soon as it was ripe, or shortly before it was seen to be gone.
        var at = missed?.GoneAt ?? (bed.ReadyAt < page.Clock.Now ? bed.ReadyAt.Value : page.Clock.Now);
        harvestDays = (int)Math.Clamp((page.Clock.Now - at).TotalDays, 0, GardenCorrections.MostDays);
        Question.Open(HarvestAsk);
    }

    /// <summary>A harvest that EstateKeeper missed, or the right numbers for one it wrote down.</summary>
    private void DrawHarvestQuestion(Estate home, GardenPage page, DateTimeOffset now)
    {
        if (page.Spots.FirstOrDefault(s => PlaceOf(home, s) == harvestBed) is not { } spot)
        {
            return;
        }

        var open = true;
        using var question = Question.Ask(HarvestAsk, harvestOf is null ? "Record a harvest" : "Correct a harvest", 440, ref open);
        if (!question)
        {
            return;
        }

        var bed = spot.Bed;
        var records = plugin.CrossPlans.Correcting;
        Question.Explain(harvestOf is null ? BedAt(home, page, spot) : $"{BedAt(home, page, spot)}. Harvested {page.Clock.Past(harvestOf.At)}.");
        var before = harvestCrop;
        if (harvestOf is null)
        {
            ChooseCrop("Crop", ref harvestCrop, spot, "Choose a crop", none: null);
        }

        if (Crops.Find(harvestCrop) is not { } crop)
        {
            Question.Answers();
            return;
        }

        if (harvestCrop != before)
        {
            (harvestCrops, harvestSeed) = (crop.YieldIn(0), 0);
        }

        if (harvestOf is null)
        {
            var (from, to) = records.Span(home.Id, spot.Planter, bed, crop);
            var (least, most) = ((int)Math.Max(0, Math.Floor((now - to).TotalDays)), (int)Math.Clamp((now - from).TotalDays, 0, GardenCorrections.MostDays));
            harvestDays = Math.Clamp(harvestDays, least, Math.Max(least, most));
            StepRow("Harvested", harvestDays == 0 ? "Today" : harvestDays == 1 ? "Day ago" : "Days ago", "harvest-days", ref harvestDays, least, Math.Max(least, most));
        }

        StepRow("Crops received", harvestCrops == 1 ? plugin.Crops.Name(crop) : plugin.Crops.Names.Many(crop), "harvest-crops", ref harvestCrops, 0, 99);
        DrawSeedsReceived(records.SeedsOf(plugin.Crops.Crosses, home.Id, spot.Planter, bed, crop, harvestOf));

        // What stands there now is only asked for when that bed was the one harvested.
        if (harvestOf is null && records.Took(home.Id, spot.Planter, bed, crop))
        {
            ChooseCrop("The bed now", ref harvestNow, spot, "Empty", none: "Empty");
        }

        var plan = plugin.CrossPlans.All.FirstOrDefault(u => !spot.Pot && u.Grew(home.Id, spot.Planter.Number, bed.Number, harvestCrop));
        Question.Explain(OwnRecordText.Counts(plan is null ? null : CrossPage.TitleOf(plan, plugin.Crops.Names)));
        if (Question.Answers(("Cancel", Answer.Plain), (harvestOf is null ? "Save harvest" : "Save changes", Answer.Next)) is not { } answer)
        {
            return;
        }

        if (answer == 0)
        {
            Question.Close();
            return;
        }

        var (each, crops, seed, days, next) = (harvestOf, harvestCrops, harvestSeed, harvestDays, Crops.Find(harvestNow));
        plugin.CrossPlans.Correct(c => each is null ? c.Harvested(home, spot.Planter, bed, new(crop, now.AddDays(-days), crops, seed, next)) : c.Received(home, spot.Planter, each, crops, seed));
        Corrected();
        Question.Close();
    }

    /// <summary>The seeds a bed can have given: each with its number, or a list when nobody knows what stood beside it.</summary>
    private void DrawSeedsReceived(IReadOnlyList<int> seeds)
    {
        const int Few = 2;
        if (seeds.Count <= Few)
        {
            foreach (var gives in seeds)
            {
                var number = harvestSeed == gives ? 1 : 0;
                StepRow("Seeds received", plugin.Crops.Names.Seeds(Crops.Find(gives)!), $"harvest-seed-{gives}", ref number, 0, 1);
                harvestSeed = number == 1 ? gives : harvestSeed == gives ? 0 : harvestSeed;
            }

            return;
        }

        var says = Crops.Find(harvestSeed) is { } chosen ? plugin.Crops.Name(chosen.Seed) : "None";
        LimitRow("Seed received", string.Empty, Widgets.PlainComboWidth(says) / ImGuiHelpers.GlobalScale, () =>
        {
            using var list = Widgets.PlainCombo("##harvest-seed", says, ImGuiComboFlags.HeightLarge);
            if (list && ImGui.Selectable("None", harvestSeed == 0))
            {
                harvestSeed = 0;
            }

            foreach (var gives in seeds.OrderBy(s => plugin.Crops.Name(Crops.Find(s)!), StringComparer.CurrentCultureIgnoreCase))
            {
                if (list && ImGui.Selectable($"{plugin.Crops.Name(Crops.Find(gives)!.Seed)}##seed-{gives}", gives == harvestSeed))
                {
                    harvestSeed = gives;
                }
            }
        });
    }

    private void StepRow(string name, string note, string id, ref int value, int min, int max)
    {
        var number = value;
        LimitRow(name, note, Widgets.StepperWidth(number) / ImGuiHelpers.GlobalScale, () => Widgets.Stepper(id, ref number, min, max, inForm: true));
        value = number;
    }

    // A crop from a list that can be searched.
    private void ChooseCrop(string name, ref int crop, BedSpot spot, string without, string? none)
    {
        var chosen = crop;
        var says = Crops.Find(crop) is { } known ? plugin.Crops.Name(known) : without;
        LimitRow(name, string.Empty, Widgets.PlainComboWidth(says) / ImGuiHelpers.GlobalScale, () =>
        {
            using var list = Widgets.PlainCombo($"##crop-{name}", says, ImGuiComboFlags.HeightLarge);
            if (!list)
            {
                return;
            }

            if (ImGui.IsWindowAppearing())
            {
                changeSearch = string.Empty;
                ImGui.SetKeyboardFocusHere();
            }

            ImGui.SetNextItemWidth(Math.Max(220 * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X));
            ImGui.InputTextWithHint("##crop-search", "Search crops", ref changeSearch, 40);
            if (none is not null && changeSearch.Length == 0 && ImGui.Selectable(none, chosen == 0))
            {
                chosen = 0;
            }

            // What a plan of the player's grows comes first.
            var own = plugin.CrossPlans.All.SelectMany(u => u.Plantings).Select(p => p.Crop).ToHashSet();
            foreach (var one in Crops.All.Where(c => spot.Pot || !c.PotOnly).OrderBy(c => spot.Pot && !c.PotOnly).ThenBy(c => !own.Contains(c.Id)).ThenBy(plugin.Crops.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var called = plugin.Crops.Name(one);
                if (called.Contains(changeSearch.Trim(), StringComparison.CurrentCultureIgnoreCase) && ImGui.Selectable($"{called}##crop-{one.Id}", one.Id == chosen))
                {
                    chosen = one.Id;
                }
            }
        });
        crop = chosen;
    }

    private static string BedAt(Estate home, GardenPage page, BedSpot spot) => $"{HomeText.Name(home)}, {LowerFirst(BedNameOf(page, spot))}";

    // The plan a bed's crop belongs to.
    private CrossUse? PlanAt(Estate home, BedSpot spot) => spot.Pot || spot.Bed.Crop == 0 ? null : plugin.CrossPlans.All.FirstOrDefault(u => u.DoneAt is null && u.Grew(home.Id, spot.Planter.Number, spot.Bed.Number, spot.Bed.Crop));
}
