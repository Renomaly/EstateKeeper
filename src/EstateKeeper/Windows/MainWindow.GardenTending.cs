using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// Tend the garden (Renomaly approved the mock-ups, 2026-12-24): the button that has EstateKeeper water and harvest, what
/// it's doing meanwhile with Stop and Pause, and what it did. Anywhere else the button travels to the garden first.
/// </summary>
internal sealed partial class MainWindow
{
    // The bar at the foot of a small window.
    private const float TendFoot = 52;

    // What there's to do at each home. It's looked up again now and then: the player's bags are part of it.
    private readonly Dictionary<Guid, (TendWay? Way, long At)> tendWays = [];

    // What waits for the answer to "Let EstateKeeper garden for you?", and the window that asks.
    private (Guid Home, TendWay Way, string Question)? tendAsked;

    /// <summary>What Tend the garden does at a home.</summary>
    /// <param name="Steps">What there is to do.</param>
    /// <param name="Trip">The way there first, or null when the player is at the garden.</param>
    private sealed record TendWay(IReadOnlyList<TendStep> Steps, Trip? Trip)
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
        plugin.Gardener.At(home, now) is { End: TendEnd.None } run ? (run, new TendPage(run, page)) : null;

    /// <summary>Starts, or asks first when it's the first time.</summary>
    /// <param name="question">The window's own question.</param>
    private void PressTend(Estate home, TendWay way, string question)
    {
        if (plugin.Gardener.Agreed)
        {
            Tend(home, way);
            return;
        }

        tendAsked = (home.Id, way, question);
        Question.Open(question);
    }

    private void Tend(Estate home, TendWay way)
    {
        tendWays.Clear();
        if (way.Trip is null)
        {
            plugin.Gardener.Start(home, way.Steps);
            return;
        }

        plugin.Gardener.StartAfterTravel(home, DateTimeOffset.UtcNow);
        LifestreamTravel.Start(way.Trip.Place);
    }

    /// <summary>The notice that's shown once, before the first time. Called every frame in the window that may ask it.</summary>
    private void DrawTendQuestion(string id)
    {
        if (tendAsked is not { } asked || asked.Question != id)
        {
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

        Question.Tell("It walks to your beds, waters what would wilt and harvests what's ready.");
        ImGuiHelpers.ScaledDummy(2f);
        Question.Tell("Square Enix doesn't allow automation and can suspend an account for it. You can turn this off at any time in Settings, Housing, Garden.");
        if (Question.Answers(("Only keep track", Answer.Plain), (TendPage.Press, Answer.Next)) is not { } answer)
        {
            return;
        }

        tendAsked = null;
        Question.Close();
        if (answer == 0)
        {
            plugin.Configuration.AutomaticGardening = false;
            plugin.SaveConfiguration();
            return;
        }

        plugin.Configuration.GardeningAcknowledgedAt = DateTimeOffset.UtcNow;
        plugin.SaveConfiguration();
        if (plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).FirstOrDefault(h => h.Id == asked.Home) is { } home)
        {
            Tend(home, asked.Way);
        }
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

    /// <summary>What it's doing, in place of the numbers over the garden. Leaves the cursor under it.</summary>
    private void DrawTendWork(TendRun run, TendPage tending)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var small = SmallPage;
        var big = Theme.Display == DisplayOption.Immersive && !small;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var width = ImGui.GetContentRegionAvail().X / scale;
        var bar = big ? 10f : 7f;
        DrawStepsBar(pen, TendParts(tending), width, bar);

        var top = bar + (big ? 11 : 8);
        var (title, line) = big ? (fonts.Hero, 30.8f) : (fonts.Heading, 26.4f);
        var after = big ? 3f : 0f;
        var tall = line + after + 18.9f;
        var end = width;
        if (!small)
        {
            using var low = new Widgets.Buttons(big ? 36 : 28);
            end = DrawTendControls(run, pen, width, top + ((tall - (big ? 36 : 28)) / 2), "page") - 16;
        }

        pen.Write(title, 0, top, line, Theme.Pale, pen.Fit(title, tending.Title, end));
        pen.Write(fonts.Note, 0, top + line + after, 18.9f, Theme.Muted, pen.Fit(fonts.Note, tending.Line, end));
        ImGui.SetCursorScreenPos(pen.At(0, top + tall + (big ? 13 : 10)));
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

    /// <summary>What it did at a home a moment ago. Returns whether there was anything to say, and leaves the cursor under it.</summary>
    private bool DrawTendResult(Estate home, GardenPage page, float width, DateTimeOffset now)
    {
        if (plugin.Gardener.At(home, now) is not { } run || new TendPage(run, page).Result is not { } result || (result.Jobs.Count == 0 && result.Why.Length == 0))
        {
            return false;
        }

        const float Picture = 34, Indent = Picture + 11;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var tall = Theme.Display == DisplayOption.Compact ? 42f : 44f;
        pen.Write(fonts.Stat, 0, 0, 22.5f, Theme.Pale, result.Name);
        var y = 22.5f + 5;
        if (result.Why.Length > 0)
        {
            foreach (var words in pen.Wrap(fonts.Note, result.Why, width))
            {
                pen.Write(fonts.Note, 0, y - 3, 18.9f, run.End is TendEnd.BagsFull or TendEnd.NoAnswer ? Theme.Attention : Theme.Muted, words);
                y += 18.9f;
            }

            y += 3;
        }

        foreach (var job in result.Jobs)
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            var step = run.Items.First(i => i.Step.Bed == job.Beds[0].Bed).Step;
            Widgets.PiecePicture(step.Crop is { } crop ? plugin.Crops.Icon(crop) : 0, pen.At(0, y + ((tall - Picture) / 2)), Picture * scale);
            pen.Write(fonts.Strong, Indent, y + ((tall - 37.5f) / 2), 19.5f, job.When.Tone == Tone.Plain ? Theme.Text : Theme.Of(job.When.Tone), pen.Fit(fonts.Strong, job.Title, width - Indent));
            pen.Write(fonts.Note, Indent, y + ((tall - 37.5f) / 2) + 19.5f, 18, Theme.Muted, pen.Fit(fonts.Note, job.About, width - Indent));
            y += tall;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y + 9) * scale);
        ImGui.SetCursorScreenPos(pen.At(0, y + 9));
        return true;
    }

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

    /// <summary>The bar at the foot of a small window: the button and what it does, or how far it is.</summary>
    private void DrawTendFoot(Estate home, TendWay? way, (TendRun Run, TendPage Page)? tending)
    {
        const float Side = 18;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var width = ImGui.GetWindowWidth() / scale;
        var min = ImGui.GetWindowPos() + new Vector2(0, ImGui.GetWindowHeight() - (TendFoot * scale));
        var max = min + (new Vector2(width, TendFoot) * scale);
        draw.PushClipRect(min, max, false);
        draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Surface), 12 * scale, ImDrawFlags.RoundCornersBottom);
        Widgets.Rule(min, width * scale);
        draw.PopClipRect();
        footFrame = ImGui.GetFrameCount();

        var pen = new Lettering(draw, min);
        using var low = new Widgets.Buttons(28);
        const float Top = (TendFoot - 28) / 2;
        var end = width - Side;
        var words = string.Empty;
        if (tending is { } work)
        {
            end = DrawTendControls(work.Run, pen, end, Top, "foot");
            words = work.Page.Short;
        }
        else if (way is not null)
        {
            end -= TendButtonWidth(way) / scale;
            ImGui.SetCursorScreenPos(pen.At(end, Top));
            DrawTendButton(home, way, "##tend-foot", TendQuestionHere);
            words = TendPlan.Promise(way.Steps);
        }

        pen.Write(fonts.Note, Side, 0, TendFoot, Theme.Text, pen.Fit(fonts.Note, words, end - Side - 12));
    }

    // The question in EstateKeeper's window, and the one in the garden button's.
    private const string TendQuestionHere = "tend-the-garden", TendQuestionQuick = "tend-the-garden-quick";
}
