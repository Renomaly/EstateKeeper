using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// Tend the garden (Renomaly approved the mock-ups, 2026-12-24): the button that has EstateKeeper water, harvest and plant, what
/// it's doing meanwhile with Stop and Pause, and what it did. Anywhere else the button travels to the garden first.
/// </summary>
internal sealed partial class MainWindow
{
    // The bar at the foot of a small window.
    private const float TendFoot = 52;

    // What there's to do at each home. It's looked up again now and then: the player's bags are part of it.
    private readonly Dictionary<Guid, (TendWay? Way, long At)> tendWays = [];

    // What waits for the player's answers, the homes it's about, and the window that asks.
    private (IReadOnlyList<Estate> Homes, Action Go, string Question)? tendAsked;

    /// <summary>What Tend the garden does at a home.</summary>
    /// <param name="Steps">What there is to do.</param>
    /// <param name="Trip">The way there first, or null when the player is at the garden.</param>
    /// <param name="Chosen">Whether the player chose these beds, rather than all there is to do.</param>
    private sealed record TendWay(IReadOnlyList<TendStep> Steps, Trip? Trip, bool Chosen = false)
    {
        public string Words => Trip is null ? TendPage.Press : TendPage.TravelFirst;

        public FontAwesomeIcon Icon => Trip is null ? FontAwesomeIcon.Seedling : TravelIcon;
    }

    /// <summary>Gets what the button does at a home, or null when there's nothing to do or no way to do it.</summary>
    private TendWay? TendWayOf(Estate home, DateTimeOffset now)
    {
        if (!plugin.Gardener.On || plugin.Gardener.Working)
        {
            return null;
        }

        var ticks = Environment.TickCount64;
        if (!tendWays.TryGetValue(home.Id, out var known) || ticks - known.At >= StandingAgainMs)
        {
            var here = GardenStanding() is { } at && at.Home.Id == home.Id ? at : ((Estate Home, bool Outside)?)null;
            var steps = plugin.Gardener.ToDo(home, here is { } there ? !there.Outside : null, now);
            var trip = here is null ? Trip.For(home) : null;
            tendWays[home.Id] = known = (steps.Count == 0 || (here is null && trip is null) ? null : new TendWay(steps, trip), ticks);
        }

        return known.Way;
    }

    /// <summary>Gets what automatic gardening is doing at a home, or null when it isn't.</summary>
    private (TendRun Run, TendPage Page)? TendingAt(Estate home, GardenPage page, DateTimeOffset now) =>
        plugin.Gardener.At(home, now) is { End: TendEnd.None } run ? (run, new TendPage(run, page, plugin.Gardener.Held)) : null;

    /// <summary>Starts, or asks first when it's the first time.</summary>
    /// <param name="question">The window's own question.</param>
    private void PressTend(Estate home, TendWay way, string question) => AskToTend([home], () => Tend(home, way), question, chosen: way.Chosen);

    /// <summary>
    /// Asks what isn't settled yet, then does it: the notice before the first time, what's allowed in a garden others share, and
    /// soil that's worth a lot.
    /// </summary>
    /// <param name="chosen">Whether the player chose the beds and the soil themselves.</param>
    private void AskToTend(IReadOnlyList<Estate> homes, Action go, string question, bool chosen = false)
    {
        soilsAnswered = chosen ? null : [];
        if (plugin.Gardener.Agreed && !Unsettled(homes))
        {
            go();
            return;
        }

        tendAsked = (homes, go, question);
        Question.Open(question);
    }

    private void Tend(Estate home, TendWay way)
    {
        tendWays.Clear();
        plugin.Rounds.Clear();
        if (way.Trip is null)
        {
            // What's allowed there may have been settled a moment ago.
            plugin.Gardener.Start(home, !way.Chosen && GardenStanding() is { } at && at.Home.Id == home.Id ? plugin.Gardener.ToDo(home, !at.Outside, DateTimeOffset.UtcNow) : way.Steps, chosen: way.Chosen);
            return;
        }

        // Without the planting there may be nothing left to go there for.
        if (!way.Chosen && !plugin.Gardener.Any(home, DateTimeOffset.UtcNow))
        {
            return;
        }

        plugin.Gardener.StartAfterTravel(home, DateTimeOffset.UtcNow, way.Chosen ? way.Steps : null);
        LifestreamTravel.Start(way.Trip.Place);
    }

    /// <summary>The notice that's shown once, before the first time. Called every frame in the window that may ask it.</summary>
    private void DrawTendQuestion(string id)
    {
        if (tendAsked is not { } asked || asked.Question != id)
        {
            return;
        }

        if (plugin.Gardener.Agreed && asked.Homes.FirstOrDefault(TendRules.Asks) is { } shared)
        {
            DrawRuleQuestion(id, shared);
            return;
        }

        if (plugin.Gardener.Agreed && SoilToAsk(asked.Homes) is { } dear)
        {
            DrawSoilQuestion(id, dear.Home, dear.Soil);
            return;
        }

        var open = true;
        using var question = Question.Ask(id, "Let EstateKeeper garden for you?", 440, ref open);
        if (!question)
        {
            if (!open || !Question.IsOpen(id))
            {
                tendAsked = null;
            }

            return;
        }

        Question.Tell("It walks to your beds, waters the patches that need it, harvests what's ready and plants the free beds you chose a crop for.");
        ImGuiHelpers.ScaledDummy(2f);
        Question.Tell("Square Enix doesn't allow automation and can suspend an account for it. You can turn this off at any time in Settings, Gardening.");
        if (Question.Answers(("Only keep track", Answer.Plain), (TendPage.Press, Answer.Next)) is not { } answer)
        {
            return;
        }

        if (answer == 0)
        {
            tendAsked = null;
            Question.Close();
            plugin.Configuration.AutomaticGardening = false;
            plugin.SaveConfiguration();
            return;
        }

        plugin.Configuration.GardeningAcknowledgedAt = DateTimeOffset.UtcNow;
        plugin.SaveConfiguration();
        Answered(asked.Homes, asked.Go);
    }

    // The next question comes in the same window, or it starts.
    private void Answered(IReadOnlyList<Estate> homes, Action go)
    {
        soilAsked = default;
        if (Unsettled(homes))
        {
            return;
        }

        tendAsked = null;
        Question.Close();
        go();
    }

    // The gardens whose soil the player has answered about since they pressed the button, or null when there's nothing to ask.
    private HashSet<(Guid Home, uint Soil)>? soilsAnswered;

    // The soil that's asked about, looked up once for each question.
    private (long At, (Estate Home, (uint Item, int Beds, long Worth) Soil)? Dear) soilAsked;

    private bool Unsettled(IReadOnlyList<Estate> homes) => homes.Any(TendRules.Asks) || SoilToAsk(homes) is not null;

    private (Estate Home, (uint Item, int Beds, long Worth) Soil)? SoilToAsk(IReadOnlyList<Estate> homes)
    {
        if (soilsAnswered is not { } answered)
        {
            return null;
        }

        var ticks = Environment.TickCount64;
        if (soilAsked.At == 0 || ticks - soilAsked.At >= StandingAgainMs)
        {
            var now = DateTimeOffset.UtcNow;
            var dear = homes.SelectMany(h => plugin.Gardener.DearSoils(h, now).Select(s => (Home: h, Soil: s))).Where(d => !answered.Contains((d.Home.Id, d.Soil.Soil))).ToList();
            soilAsked = (ticks, dear.Count == 0 ? null : dear[0]);
        }

        return soilAsked.Dear;
    }

    /// <summary>Whether free beds may get soil that's worth more than the player's limit, asked once for each garden.</summary>
    private void DrawSoilQuestion(string id, Estate home, (uint Item, int Beds, long Worth) soil)
    {
        var (homes, go, _) = tendAsked!.Value;
        var open = true;
        var name = plugin.Crops.Name(soil.Item);
        using var question = Question.Ask(id, $"Use {name}?", 440, ref open);
        if (!question)
        {
            if (!open || !Question.IsOpen(id))
            {
                tendAsked = null;
            }

            return;
        }

        Question.Tell($"{(soil.Beds == 1 ? "One free bed" : $"{HeaderWords.Capital(HeaderWords.Spelled(soil.Beds))} free beds")} in {HomeText.Name(home, brief: false)} would get it. One is worth {soil.Worth:N0} gil. Your limit is {plugin.Configuration.GardeningSoilUpTo:N0} gil.");
        if (Question.Answers(("Skip planting", Answer.Plain), ("Use it", Answer.Next)) is not { } answer)
        {
            return;
        }

        soilsAnswered!.Add((home.Id, soil.Item));
        if (answer == 1)
        {
            (home.Garden!.SoilsAllowed ??= []).Add(soil.Item);
            GardenChanged();
        }

        tendWays.Clear();
        Answered(homes, go);
    }

    /// <summary>What may be done in a garden that others have too, asked once for each.</summary>
    private void DrawRuleQuestion(string id, Estate home)
    {
        var (homes, go, _) = tendAsked!.Value;
        var open = true;
        var name = HomeText.Name(home, brief: false);
        using var question = Question.Ask(id, home.Shared ? $"{name} is shared with you" : $"{name} is your Free Company's", 440, ref open);
        if (!question)
        {
            if (!open || !Question.IsOpen(id))
            {
                tendAsked = null;
            }

            return;
        }

        Question.Tell("Others may have planted in its garden too. What may EstateKeeper do there?");
        ImGuiHelpers.ScaledDummy(2f);
        Question.Tell("You can change it later on the garden's own page.");
        if (Question.Answers(("Leave it alone", Answer.Plain), (TendRules.NameOf(TendRule.OnlyWater), Answer.Plain), ("Everything", Answer.Next)) is not { } answer)
        {
            return;
        }

        home.Garden!.Rule = answer switch { 0 => TendRule.LeaveAlone, 1 => TendRule.OnlyWater, _ => TendRule.Everything };
        tendWays.Clear();
        GardenChanged();
        Answered(homes, go);
    }

    /// <summary>Draws the button at the cursor.</summary>
    /// <param name="id">Its id, starting with ##.</param>
    /// <param name="question">The window's own question.</param>
    /// <param name="main">Whether it's the page's main button.</param>
    private void DrawTendButton(Estate home, TendWay way, string id, string question, bool main = true)
    {
        if (way.Trip is { } trip)
        {
            DrawTravel(trip.Place, id, main ? TravelLook.Filled : TravelLook.Plain, $"{TendPlan.Promise(way.Steps)} once you're there", words: way.Words, instead: () => PressTend(home, way, question));
            return;
        }

        var clicked = main ? Widgets.PrimaryButton(way.Words + id, icon: way.Icon) : Widgets.IconTextButton(way.Icon, way.Words + id);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.tend", ref clicked);
#endif
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip($"{TendPlan.Promise(way.Steps)}. Move your character to take over.");
        }

        if (clicked)
        {
            PressTend(home, way, question);
        }
    }

    private static float TendButtonWidth(TendWay way) =>
        way.Trip is null ? Widgets.IconTextButtonWidth(way.Icon, way.Words) : Widgets.TravelButtonWidth(way.Icon, way.Words);

    /// <summary>Draws Stop and Pause, ending at the right. Returns where they start.</summary>
    private float DrawTendControls(TendRun run, Lettering pen, float end, float y, string id)
    {
        const float Gap = 12;
        var scale = ImGuiHelpers.GlobalScale;
        var (icon, words) = run.Pausing ? (FontAwesomeIcon.Play, "Resume") : (FontAwesomeIcon.Pause, "Pause");

        // The same width for both, so that it doesn't move under the mouse.
        var wide = Math.Max(Widgets.IconTextButtonWidth(FontAwesomeIcon.Pause, "Pause"), Widgets.IconTextButtonWidth(FontAwesomeIcon.Play, "Resume")) / scale;
        ImGui.SetCursorScreenPos(pen.At(end - wide, y));
        var pause = Widgets.PrimaryButton($"{words}##tend-pause-{id}", new Vector2(wide * scale, 0), icon);
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.tend-pause", ref pause, run.Pausing);
#endif
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(run.Pausing ? "Goes on with the next bed." : "Finishes this bed, then waits. You can walk about meanwhile.");
        }

        if (pause && run.Pausing)
        {
            run.Resume();
        }
        else if (pause)
        {
            run.Pause();
        }

        end -= wide + Gap + (Widgets.ButtonWidth("Stop") / scale);
        ImGui.SetCursorScreenPos(pen.At(end, y));
        var stop = Widgets.Button($"Stop##tend-stop-{id}");
#if TEST_COMMANDS
        Qa.TestHook.Press("garden.tend-stop", ref stop);
#endif
        if (stop)
        {
            plugin.Gardener.Stop(DateTimeOffset.UtcNow);
        }

        return end;
    }

    private static List<(int Pieces, Vector4 Ink)> TendParts(TendPage tending)
    {
        var (done, now, left) = tending.Parts;
        return [.. new[] { (done, Theme.Good), (now, Theme.Accent), (left, Theme.Surface2) }.Where(p => p.Item1 > 0)];
    }

    /// <summary>The beds it goes to, by what it does there.</summary>
    private void DrawTendList(TendPage tending, float width)
    {
        const float Picture = 30, Indent = Picture + 11, Row = 38;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var y = 0f;
        foreach (var group in tending.Groups)
        {
            y += y > 0 ? 9 : 0;
            pen.Write(fonts.Stat, 0, y, 22.5f, Theme.Pale, group.Name);
            y += 22.5f + 5;
            foreach (var row in group.Rows)
            {
                Widgets.Rule(pen.At(0, y), width * scale);
                Widgets.PiecePicture(row.Step.Crop is { } crop ? plugin.Crops.Icon(crop) : 0, pen.At(0, y + ((Row - Picture) / 2)), Picture * scale);
                var end = width;
                if (row.Word.Length > 0)
                {
                    var (sign, ink) = TendSign(row);
                    end = pen.Right(fonts.NoteStrong, width, y, Row, ink, row.Word) - 17;
                    pen.Icon(sign, end + 6, y + (Row / 2) + 0.5f, 11, ink);
                    end -= 10;
                }

                var after = pen.Write(fonts.Strong, Indent, y, Row, Theme.Text, pen.Fit(fonts.Strong, row.Name, end - Indent)) + 8;
                if (end - after > 40)
                {
                    pen.Write(fonts.Note, after, y, Row, Theme.Muted, pen.Fit(fonts.Note, row.Crop, end - after));
                }

                y += Row;
            }
        }

        Widgets.Rule(pen.At(0, y + 9), width * scale);
        foreach (var words in pen.Wrap(fonts.Note, TendPage.AlsoStops, width))
        {
            pen.Write(fonts.Note, 0, y + 17, 18.9f, Theme.Muted, words);
            y += 18.9f;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y + 26) * scale);
    }

    // The sign and the colour of what was done to a bed, or is being done.
    private static (FontAwesomeIcon Sign, Vector4 Ink) TendSign(TendRow row) => row.Stand switch
    {
        TendStand.Now => (row.Step.Job switch { TendJob.Water => FontAwesomeIcon.Tint, TendJob.Harvest => FontAwesomeIcon.HandPaper, _ => FontAwesomeIcon.Seedling }, Theme.Accent),
        TendStand.LeftAlone => (FontAwesomeIcon.ExclamationTriangle, Theme.Attention),
        _ => (FontAwesomeIcon.Check, Theme.Good),
    };

    /// <summary>The button under the beds in the garden button's window, or how far it is.</summary>
    private void DrawQuickTend(Estate home, (TendRun Run, TendPage Page)? tending, float width, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos() + new Vector2(0, 5 * scale));
        float tall;
        if (tending is { } work)
        {
            using var low = new Widgets.Buttons(28);
            DrawStepsBar(pen, TendParts(work.Page), width, 7);
            var end = DrawTendControls(work.Run, pen, width, 7 + 11, "quick");
            pen.Write(fonts.Note, 0, 7 + 11, 28, Theme.Muted, pen.Fit(fonts.Note, work.Page.Short, end - 12));
            tall = 7 + 11 + 28;
        }
        else if (TendWayOf(home, now) is { } way)
        {
            tall = 36;
            var end = width - (TendButtonWidth(way) / scale);
            ImGui.SetCursorScreenPos(pen.At(end, 0));
            DrawTendButton(home, way, "##tend-quick", TendQuestionQuick);
            var lines = pen.Wrap(fonts.Note, TendPlan.Promise(way.Steps), end - 12);
            var y = (tall - (lines.Count * 18.9f)) / 2;
            foreach (var line in lines)
            {
                pen.Write(fonts.Note, 0, y, 18.9f, Theme.Muted, line);
                y += 18.9f;
            }
        }
        else
        {
            return;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, tall + 6) * scale);
    }

    // The question in EstateKeeper's window, and the one in the garden button's.
    private const string TendQuestionHere = "tend-the-garden", TendQuestionQuick = "tend-the-garden-quick";
}
