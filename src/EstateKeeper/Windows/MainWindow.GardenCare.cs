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

namespace EstateKeeper.Windows;

/// <summary>
/// What one garden is told to do (Renomaly approved the mock-ups, 2026-12-25): what its free beds get, beds with a rule of
/// their own, the plans that use it, and whether it's part of the rounds.
/// </summary>
internal sealed partial class MainWindow
{
    private const string BedRules = "garden-bed-rules";

    // The beds chosen for a rule of their own, and that rule.
    private readonly HashSet<BedPlace> ruleBeds = [];
    private TendRule? ruleChosen;
    private bool rulesAsked;

    /// <summary>The sections beside a garden's beds: what's being done, what the game still has to show, or what it's told to do.</summary>
    private void DrawGardenCare(AllGardens all, HomeGarden garden, float width, DateTimeOffset now)
    {
        var (home, page) = garden;
        if (TendingAt(home, page, now) is { } work)
        {
            DrawTendList(work.Page, width);
            return;
        }

        if (page.Learning)
        {
            DrawLearning(page, width);
            return;
        }

        var patches = page.Garden.Planters.Where(p => p.Kind != PlanterKind.Flowerpot).ToList();
        if (patches.Count == 0)
        {
            DrawGardenDays(page, width, page.Days);
            return;
        }

        var on = plugin.Gardener.On;
        DrawGuidesHere(all, garden, patches, width, now);
        if ((on ? plugin.Configuration.GardeningPlants : page.Garden.FreeBedsGet != 0) && patches.Any(p => all.Keeps(home, p) is null))
        {
            DrawFreeBedsCare(home, page, width, now);
            Space(20);
        }

        if (on)
        {
            DrawRuledBeds(home, page, width);
        }
        else
        {
            // What the player plants themselves stands among what there is to do today.
            var plants = OwnPlanting.Of(page, p => all.Keeps(home, p) is null, TasksAt(home, now), plugin.Gardener.Plans(now).Free, plugin.Crops.Name, plugin.Crops.Name);
            DrawGardenDays(page, width, OwnPlanting.With(page, plants));
        }

        DrawEarlyCrops(all, garden, width, now);
        DrawCrossIdeas(all, garden, width, now);
        DrawPlansHere(all, garden, patches, width);
    }

    /// <summary>What goes into which bed of the patches that a plan plants here, when the player plants themselves.</summary>
    private void DrawGuidesHere(AllGardens all, HomeGarden garden, IReadOnlyList<Planter> patches, float width, DateTimeOffset now)
    {
        if (plugin.Gardener.On && plugin.Configuration.GardeningPlants)
        {
            return;
        }

        foreach (var use in patches.Select(p => all.Keeps(garden.Home, p)).OfType<CrossUse>().Distinct())
        {
            var view = PlanViewOf(use, PlansNow(now), now);
            foreach (var task in view.Tasks.Where(t => t is { Done: false, Guide: not null } && t.Homes[0] == garden.Home))
            {
                var scale = ImGuiHelpers.GlobalScale;
                var fonts = plugin.Fonts;
                var head = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
                var end = head.Right(fonts.NoteStrong, width, 0, 22.5f, Theme.Of(task.When.Tone), task.When.Words) - 12;
                head.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, head.Fit(fonts.Stat, task.Title, end));
                var tall = DrawPlantGuide(head, view.Bags, task, 0, 32, width, Theme.Surface);
                ImGui.SetCursorScreenPos(head.At(0, 0));
                ImGui.Dummy(new Vector2(width, 32 + tall) * scale);
                Space(20);
            }
        }
    }

    // A section's name. Returns the pen under it, at a line.
    private Lettering CareHead(string name, float width, (string Words, string Mark, Action Do)? link = null)
    {
        const float Tall = 30;
        var scale = ImGuiHelpers.GlobalScale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        pen.Write(plugin.Fonts.Stat, 0, 0, 22.5f, Theme.Pale, name);
        if (link is var (words, mark, open))
        {
            ImGui.SetCursorScreenPos(pen.At(width - (Widgets.LinkWidth(words) / scale), 1));
            var clicked = Widgets.LinkText(words);
#if TEST_COMMANDS
            Qa.TestHook.Press(mark, ref clicked);
#endif
            if (clicked)
            {
                open();
            }
        }

        Widgets.Rule(pen.At(0, Tall), width * scale);
        ImGui.SetCursorScreenPos(pen.At(0, Tall));
        return new Lettering(ImGui.GetWindowDrawList(), pen.At(0, Tall));
    }

    /// <summary>What the free beds get, and whether they get it again after each harvest.</summary>
    private void DrawFreeBedsCare(Estate home, GardenPage page, float width, DateTimeOffset now)
    {
        const float Row = 64, Picture = 44, Low = 46;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = CareHead("Free beds get", width);
        var garden = page.Garden;
        var chosen = Crops.Find(garden.FreeBedsGet);
        var planting = Planting.Of(garden, plugin.Gardener.Plans(now).Free);
        var words = chosen is null ? "Choose" : "Change";
        float end;
        using (new Widgets.Buttons(30))
        {
            end = width - (Widgets.ButtonWidth(words) / scale);
            ImGui.SetCursorScreenPos(pen.At(end, (Row - 30) / 2));
            var clicked = Widgets.Button($"{words}##free-beds");
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.free-beds", ref clicked);
#endif
            if (clicked)
            {
                AskToPlant(home, page);
            }
        }

        if (chosen is null)
        {
            pen.Write(fonts.Strong, 0, 11, 21, Theme.Text, "Nothing yet");
            pen.Write(fonts.Note, 0, 32, 18.9f, Theme.Muted, pen.Fit(fonts.Note, ["Tending leaves them free until you choose a crop", "They stay free until you choose"], end - 12));
        }
        else
        {
            const float From = Picture + 13;
            var missing = planting?.Missing(page, plugin.Crops.Name(garden.FreeBedsSoil)) ?? string.Empty;
            var soil = plugin.Crops.Name(garden.FreeBedsSoil);
            Widgets.PiecePicture(plugin.Crops.Icon(chosen), pen.At(0, (Row - Picture) / 2), Picture * scale);
            pen.Write(fonts.Strong, From, 11, 21, Theme.Text, pen.Fit(fonts.Strong, plugin.Crops.Name(chosen), end - From - 12));
            pen.Write(fonts.Note, From, 32, 18.9f, missing.Length > 0 ? Theme.Attention : Theme.Muted, missing.Length > 0
                ? pen.Fit(fonts.Note, HeaderWords.Capital(missing), end - From - 12)
                : pen.Fit(fonts.Note, [$"{soil}, enough for {HeaderWords.Counted(planting?.Beds ?? 0, "bed")}", soil], end - From - 12));
        }

        Widgets.Rule(pen.At(0, Row), width * scale);
        var again = garden.FreeBedsOnce is null;
        using (ImRaii.Disabled(chosen is null))
        {
            pen.Write(fonts.Body, 0, Row, Low, chosen is null ? Theme.Muted : Theme.Text, "Replant after each harvest");
            ImGui.SetCursorScreenPos(pen.At(width - 38, Row + ((Low - 22) / 2)));
            var turned = Widgets.Toggle("##replant", ref again);
#if TEST_COMMANDS
            Qa.TestHook.Press("garden.replant", ref turned, again);
#endif
            if (turned)
            {
                garden.FreeBedsOnce = again ? null : now;
                tendWays.Clear();
                GardenChanged();
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, Row + Low) * scale);
    }

    /// <summary>The beds that don't follow the garden's rule, or get a crop of their own.</summary>
    private void DrawRuledBeds(Estate home, GardenPage page, float width)
    {
        const float Row = 40, Picture = 28;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = CareHead("Beds with their own rule", width, ("Choose beds", "garden.choose-beds", () => (rulesAsked, ruleChosen) = (true, null)));
        var beds = page.Spots.Where(s => s.Bed.Rule is not null || s.Bed.Then is not null || s.Bed.Kept).ToList();
        var y = 0f;
        if (beds.Count == 0)
        {
            pen.Write(fonts.Note, 0, 0, Row, Theme.Muted, pen.Fit(fonts.Note, ["None. All beds follow what you set for the garden.", "None. All follow the garden."], width));
            y = Row;
        }

        foreach (var spot in beds)
        {
            if (y > 0)
            {
                Widgets.Rule(pen.At(0, y), width * scale);
            }

            var (min, max) = (pen.At(0, y), pen.At(width, y + Row));
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##ruled-{spot.Pot}-{spot.Planter.Number}-{spot.Bed.Number}", max - min);
#if TEST_COMMANDS
            Qa.TestHook.Press($"garden.ruled.{BedNameOf(page, spot)}", ref clicked);
#endif
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.LightRow(min, max);
            }

            Widgets.Outline(min, max, 6 * scale);
            Widgets.PiecePicture(IconOf(spot), pen.At(0, y + ((Row - Picture) / 2)), Picture * scale);
            var after = pen.Write(fonts.Body, Picture + 12, y, Row, Theme.Text, BedNameOf(page, spot)) + 12;
            pen.Right(fonts.Note, width, y, Row, Theme.Muted, pen.Fit(fonts.Note, RuleOf(spot.Bed), width - after));
            if (clicked)
            {
                (openBed, bedAsked) = (PlaceOf(home, spot), true);
            }

            y += Row;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);
    }

    private string RuleOf(Bed bed)
    {
        var then = bed.Kept ? "kept for crossing" : bed.Then switch { null => null, 0 => "stays free after", _ => Crops.Find(bed.Then.Value) is { } crop ? $"{(bed.Look == BedLook.Empty ? "gets" : "replant with")} {plugin.Crops.Name(crop)}" : null };
        var rule = bed.Rule is { } own ? own == TendRule.LeaveAlone ? "excluded from automation" : $"{char.ToLowerInvariant(TendRules.NameOf(own)[0])}{TendRules.NameOf(own)[1..]}" : null;
        return string.Join(", ", new[] { rule, then }.OfType<string>());
    }

    // "Bed 3", or "Bed 3, patch 2" where there are more patches.
    private static string BedNameOf(GardenPage page, BedSpot spot) =>
        page.Garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) > 1 && !spot.Pot ? $"{page.NameOf(spot)}, patch {spot.Planter.Number}" : page.NameOf(spot);

    /// <summary>The plans its patches are kept for, now or later.</summary>
    private void DrawPlansHere(AllGardens all, HomeGarden garden, IReadOnlyList<Planter> patches, float width)
    {
        const float Tall = 58, Picture = 36;
        var uses = patches.SelectMany(p => all.Plans.Queue(garden.Home.Id, p.Number)).Distinct().ToList();
        if (uses.Count == 0)
        {
            return;
        }

        Space(20);
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, uses.Count == 1 ? "The plan that uses it" : "Plans that use it");
        var y = 32f;
        foreach (var use in uses)
        {
            var (min, max) = (pen.At(0, y), pen.At(width, y + Tall));
            ImGui.SetCursorScreenPos(min);
            var clicked = ImGui.InvisibleButton($"##plan-here-{uses.IndexOf(use)}", max - min);
#if TEST_COMMANDS
            Qa.TestHook.Press($"garden.plan.{uses.IndexOf(use) + 1}", ref clicked);
#endif
            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), 12 * scale);
            }

            draw.AddRect(min, max, ImGui.GetColorU32(Theme.Pending), 12 * scale, ImDrawFlags.None, 1.5f * scale);
            Widgets.Outline(min, max, 12 * scale);
            if (Crops.Find(use.Target) is { } crop)
            {
                Widgets.PiecePicture(plugin.Crops.Icon(crop), pen.At(12, y + ((Tall - Picture) / 2)), Picture * scale);
            }

            const float From = 12 + Picture + 12;
            var progress = all.Plans.Plans.First(p => p.Use == use).Progress;
            var now = patches.Any(p => all.Keeps(garden.Home, p) == use);
            pen.Write(fonts.Strong, From, y + 9, 21, Theme.Text, pen.Fit(fonts.Strong, CrossPage.TitleOf(use, plugin.Crops.Names), width - From - 30));
            pen.Write(fonts.Note, From, y + 30, 18.9f, NeedsOk(use) ? Theme.Attention : Theme.Pending, pen.Fit(fonts.Note, now || use.Paused ? CrossPage.Now(use, progress, garden.Page.Clock) : "Next in line for this patch", width - From - 30));
            pen.Icon(FontAwesomeIcon.ChevronRight, width - 17, y + (Tall / 2), 11, hovered ? Theme.Text : Theme.Muted);
            if (clicked)
            {
                OpenPlan(use);
            }

            y += Tall + 8;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y - 8) * scale);
    }

    /// <summary>The garden's own choices: whether rounds go there, what may be done, and whether it reminds.</summary>
    private void DrawThisGarden(Estate home, GardenPage page, float width)
    {
        const float Row = 42;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var garden = page.Garden;
        var pen = CareHead("This garden", width, ("Open in Homes", "garden.home", () =>
        {
            homeView = HomeView.Decorate;
            OpenHome(home.Id);
        }));
        var y = 0f;
        if (plugin.Gardener.On)
        {
            var part = !garden.NotInRounds;
            if (Switch("Part of your rounds", "rounds", ref part))
            {
                garden.NotInRounds = !part;
                GardenChanged();
            }

            // Only for today: the switch above is the lasting choice.
            var today = !garden.SkippedToday(page.Clock);
            if (part && Switch($"In {page.Clock.Today}'s round", "round-today", ref today))
            {
                SkipToday(home, !today);
            }

            Line("Automatic care");
            var asks = TendRules.Asks(home);
            var says = asks ? "Asks you first" : TendRules.NameOf(garden.Rule ?? TendRule.Everything);
            using var font = fonts.Medium.Push();
            ImGui.SetCursorScreenPos(pen.At(width - (Widgets.PlainComboWidth(says) / scale), y + ((Row - (ImGui.GetFrameHeight() / scale)) / 2)));
            using (var list = Widgets.PlainCombo("##garden-rule", says, ImGuiComboFlags.HeightLarge))
            {
#if QA_BUILD
                Qa.QaProbe.MarkItem("garden.rule");
#endif
                foreach (var rule in list ? TendRules.All : [])
                {
                    if (ImGui.Selectable(TendRules.NameOf(rule), !asks && (garden.Rule ?? TendRule.Everything) == rule))
                    {
                        garden.Rule = rule;
                        tendWays.Clear();
                        GardenChanged();
                    }
                }
            }

            y += Row;
        }

        var reminds = !garden.NoReminders;
        if (Switch("Reminders", "reminders", ref reminds))
        {
            garden.NoReminders = !reminds;
            GardenChanged();
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);

        void Line(string words)
        {
            if (y > 0)
            {
                Widgets.Rule(pen.At(0, y), width * scale);
            }

            pen.Write(fonts.Body, 0, y, Row, Theme.Text, words);
        }

        bool Switch(string words, string mark, ref bool on)
        {
            Line(words);
            ImGui.SetCursorScreenPos(pen.At(width - 38, y + ((Row - 22) / 2)));
            var turned = Widgets.Toggle($"##garden-{mark}", ref on);
#if TEST_COMMANDS
            Qa.TestHook.Press($"garden.{mark}", ref turned, on);
#endif
            y += Row;
            return turned;
        }
    }

    /// <summary>The last harvests here.</summary>
    private void DrawLately(Estate home, GardenPage page, float width)
    {
        const float Row = 34;
        var harvests = (plugin.Store.Data.Harvests?.Latest ?? []).Where(h => h.Home == home.Id).Take(4).ToList();
        if (harvests.Count == 0)
        {
            return;
        }

        Space(18);
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = CareHead("Lately", width);
        var whens = harvests.Select(h => page.Clock.Days(h.At) >= -1 ? HeaderWords.Capital(page.Clock.Past(h.At)) : page.Clock.Date(h.At)).ToList();
        var from = whens.Max(w => pen.Width(fonts.Note, w)) + 18;
        var gave = harvests.Select(h => GoalWords.Listed([.. h.Crops.Where(c => c.Value > 0).Select(c => $"{c.Value} {(Crops.Find(c.Key) is { } crop ? c.Value == 1 ? plugin.Crops.Name(crop) : plugin.Crops.Names.Many(crop) : "crops")}")])).ToList();
        var full = harvests.Select((h, i) => gave[i].Length == 0 ? $"Harvested {HeaderWords.Counted(h.Beds, "bed")}" : $"Harvested {gave[i]}").ToList();

        // Where one of them is too long for its row, all of them only say what came of it.
        // What the player recorded or corrected themselves says so.
        const string Yours = "yours";
        var ends = harvests.Select(h => h.Each.Exists(e => e.Yours) ? width - pen.Width(fonts.Note, Yours) - 8 : width).ToList();
        var brief = full.Where((w, i) => pen.Width(fonts.Body, w) > ends[i] - from).Any();
        for (var i = 0; i < harvests.Count; i++)
        {
            if (i > 0)
            {
                Widgets.Rule(pen.At(0, i * Row), width * scale);
            }

            var words = brief && gave[i].Length > 0 ? gave[i] : full[i];
            pen.Write(fonts.Note, 0, i * Row, Row, Theme.Muted, whens[i]);
            pen.Write(fonts.Body, from, i * Row, Row, Theme.Text, pen.Fit(fonts.Body, words, ends[i] - from));
            if (ends[i] < width)
            {
                pen.Right(fonts.Note, width, i * Row, Row, Theme.Muted, Yours);
            }

            if (OnRow(pen.At(0, i * Row), pen.At(width, (i + 1) * Row)))
            {
                var seeds = GoalWords.Listed([.. harvests[i].Seeds.Select(s => $"{s.Value} {(Crops.Find(s.Key) is { } crop ? plugin.Crops.Name(crop.Seed) : "seeds")}")]);
                Widgets.Tooltip($"{full[i]}{(seeds.Length == 0 ? string.Empty : $"\nAnd {seeds}")}{(ends[i] < width ? "\nRecorded or corrected by you" : string.Empty)}");
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, harvests.Count * Row) * scale);
    }

    /// <summary>Chooses beds and gives them a rule of their own, all at once.</summary>
    private void DrawBedRules(Estate home, GardenPage page)
    {
        if (rulesAsked)
        {
            rulesAsked = false;
            ruleBeds.Clear();
            Question.Open(BedRules);
        }

        var open = true;
        using var question = Question.Ask(BedRules, "Beds with their own rule", 420, ref open);
        if (!question)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var many = page.Garden.Planters.Count(p => p.Kind != PlanterKind.Flowerpot) > 1;
        foreach (var planter in page.Garden.Planters.Where(p => p.Kind != PlanterKind.Flowerpot))
        {
            if (many)
            {
                ImGui.TextColored(Theme.Muted, $"Patch {planter.Number}");
            }

            var first = true;
            foreach (var bed in planter.Beds)
            {
                var place = new BedPlace(home.Id, false, planter.Number, bed.Number);
                var words = $"{bed.Number}##rule-{planter.Number}";
                if (!first)
                {
                    Widgets.Beside(Widgets.ChipWidth(words, tick: false), 6 * scale);
                }

                first = false;
                var on = ruleBeds.Contains(place);
                var clicked = Widgets.Chip(words, on, tick: false);
#if TEST_COMMANDS
                Qa.TestHook.Press($"garden.rule-bed.{planter.Number}-{bed.Number}", ref clicked, on);
#endif
                if (clicked && !ruleBeds.Remove(place))
                {
                    ruleBeds.Add(place);
                }
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
        foreach (var rule in new TendRule?[] { null }.Concat(TendRules.All.Skip(1).Select(r => (TendRule?)r)))
        {
            var words = rule is { } own ? TendRules.NameOf(own) : "Follow garden settings";
            var clicked = Widgets.Radio(words, ruleChosen == rule);
#if TEST_COMMANDS
            Qa.TestHook.Press($"garden.rule.{words}", ref clicked, ruleChosen == rule);
#endif
            if (clicked)
            {
                ruleChosen = rule;
            }
        }

        using var wait = ImRaii.Disabled(ruleBeds.Count == 0);
        if (Question.Answers((ruleBeds.Count == 0 ? "Choose beds first" : $"Save for {HeaderWords.Counted(ruleBeds.Count, "bed")}", Answer.Next)) is null || ruleBeds.Count == 0)
        {
            return;
        }

        foreach (var spot in page.Spots.Where(s => ruleBeds.Contains(PlaceOf(home, s))))
        {
            spot.Bed.Rule = ruleChosen;
        }

        tendWays.Clear();
        GardenChanged();
        Question.Close();
    }
}
