using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Windows;

/// <summary>
/// "Every choice" in the Guide: what each one does, when it's worth it and what it means for the player's own gardens, with the
/// choice itself. The question marks beside the choices of a new plan open the same words (Renomaly approved the mock-ups,
/// 2026-12-26).
/// </summary>
internal sealed partial class MainWindow
{
    private const string GuideTurnsOn = "guide-garden-on";

    private GardenChoice guideChoice = GardenChoice.Way;
    private string guideFind = string.Empty;

    // The choice was opened from somewhere else, so the list still has to show it.
    private bool guideShows;

    // A question mark that was pressed, until its answer opens.
    private GardenChoice? guideAsks;
    private float guideChoiceTall = 500;

    /// <summary>How a choice stands: in words, and whether that's nothing to notice, such as "Off".</summary>
    private readonly record struct ChoiceState(string Words, bool Quiet = false)
    {
        public static ChoiceState Of(bool on) => new(on ? "On" : "Off", !on);
    }

    /// <summary>Opens the Guide with one choice.</summary>
    private void OpenGuide(GardenChoice choice)
    {
        (guideChoice, guideFind, guideShows) = (choice, string.Empty, true);
        OpenGuide(GuidePart.Choices);
    }

    // What EstateKeeper can't do yet in this build isn't explained either.
    private bool Explains(ChoiceText choice) => plugin.Gardener.Possible || (choice.Part != ChoicePart.Automatic && choice.Id is not (GardenChoice.Care or GardenChoice.InRounds));

    private void DrawGuideChoicesPart(float width, bool small, float bottom, DateTimeOffset now)
    {
        const float Panel = 380, Gap = 32;
        var scale = ImGuiHelpers.GlobalScale;
        AutomationNotice.Draw(plugin, GuideTurnsOn);
        if (small)
        {
            DrawScroll(guideOpen ? $"##guide-choice-{guideChoice}" : "##guide-choices", bottom, () =>
            {
                if (guideOpen)
                {
                    DrawGuideBack("All choices");
                    DrawGuideChoice(width, now);
                }
                else
                {
                    DrawGuideChoices(width, small);
                }

                Space(12);
            });
            return;
        }

        var at = ImGui.GetCursorScreenPos();
        var left = width - Panel - Gap;
        DrawScroll("##guide-choices", bottom, () =>
        {
            DrawGuideChoices(left, small);
            Space(12);
        }, (left + 6) * scale);

        // The panel stands still while the list scrolls, and is as tall as its words.
        const float Pad = 20;
        var min = at + new Vector2((left + Gap) * scale, 0);
        var tall = Math.Min((guideChoiceTall + 38) * scale, bottom - at.Y);
        ImGui.GetWindowDrawList().AddRectFilled(min, min + new Vector2(Panel * scale, tall), ImGui.GetColorU32(Theme.Surface), 14 * scale);
        ImGui.SetCursorScreenPos(min + (new Vector2(Pad, 18) * scale));
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        using var panel = ImRaii.Child($"##guide-choice-{guideChoice}", new Vector2((Panel - (2 * Pad)) * scale, tall - (32 * scale)));
        if (panel)
        {
            using var ground = Theme.OnPanel();
            guideChoiceTall = DrawGuideChoice(Panel - (2 * Pad), now);
        }
    }

    /// <summary>Every choice there is in Gardening, with what it's about and how it stands.</summary>
    private void DrawGuideChoices(float width, bool small)
    {
        const float Row = 48;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var y = 0f;
        foreach (var part in GuideChoices.Find(guideFind).Where(Explains).GroupBy(c => c.Part))
        {
            pen.Write(fonts.Stat, 0, y, 24, Theme.Pale, GuideChoices.NameOf(part.Key));
            y += 30;
            var before = false;
            foreach (var choice in part)
            {
                var (min, max) = (pen.At(small ? 0 : -9, y), pen.At(width, y + Row));
                ImGui.SetCursorScreenPos(min);
                var clicked = ImGui.InvisibleButton($"##guide-choice-{choice.Id}", max - min);
                var chosen = !small && choice.Id == guideChoice;
                var state = StateOf(choice);
#if TEST_COMMANDS
                Qa.TestHook.Press($"guide.choice.{choice.Id}".ToLowerInvariant(), ref clicked, state.Words);
#endif
                if (chosen && guideShows)
                {
                    ImGui.SetScrollHereY();
                    guideShows = false;
                }

                var hovered = ImGui.IsItemHovered();
                if (chosen || hovered)
                {
                    ImGui.SetMouseCursor(hovered ? ImGuiMouseCursor.Hand : ImGui.GetMouseCursor());
                    draw.AddRectFilled(min, max, ImGui.GetColorU32(chosen ? Theme.Surface2 : Theme.Surface), 10 * scale);
                }

                if (!chosen && !before)
                {
                    Widgets.Rule(pen.At(0, y), width * scale);
                }

                Widgets.Outline(min, max, 10 * scale);
                pen.Icon(FontAwesomeIcon.ChevronRight, width - 12, y + (Row / 2), 10, Theme.Muted);
                var to = pen.Right(fonts.Body, width - 28, y, Row, state.Quiet ? Theme.Muted : Theme.Text, pen.Fit(fonts.Body, state.Words, width * 0.45f)) - 14;
                pen.Write(fonts.Strong, 0, y + 4.5f, 20, Theme.Text, pen.Fit(fonts.Strong, choice.Name, to));
                pen.Write(fonts.Note, 0, y + 24, 18.9f, Theme.Muted, pen.Fit(fonts.Note, choice.Brief, to));
                if (clicked)
                {
                    (guideChoice, guideOpen) = (choice.Id, small);
                }

                before = chosen;
                y += Row;
            }

            y += 16;
        }

        if (y == 0)
        {
            pen.Write(fonts.Body, 0, 4, 21, Theme.Muted, "No choice fits that.");
            y = 30;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);
    }

    /// <summary>One choice: how it stands, what it means for the player's own gardens, what it does and when it's worth it. Returns how tall it is.</summary>
    private float DrawGuideChoice(float width, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
        var choice = GuideChoices.Of(guideChoice);
        var y = 0f;
        var title = pen.Wrap(fonts.Heading, choice.Name, width - (Switches(choice.Id) ? 100 : 0));
        if (Switches(choice.Id))
        {
            DrawGuideSwitch(choice, pen, width, y);
        }

        foreach (var line in title)
        {
            pen.Write(fonts.Heading, 0, y, 30, Theme.Pale, line);
            y += 28;
        }

        y += 4;
        pen.Write(fonts.Note, 0, y, 18.9f, Theme.Muted, GuideChoices.PartOf(choice.Part));
        y = DrawGuideControl(choice, pen, width, y + 28) + 4;
        var on = StateOf(choice) is { Quiet: false };
        if (GuidePage.ForYou(choice.Id, plugin.Adviser.Now(now).Facts, on, plugin.Crops.Names, plugin.Crops.Name) is var (head, words))
        {
            var lines = pen.Wrap(fonts.Note, words, width - 48);
            var box = 48 + (lines.Count * 19.5f);
            draw.AddRectFilled(pen.At(0, y), pen.At(width, y + box), ImGui.GetColorU32(Theme.Surface2), 10 * scale);
            pen.Icon(FontAwesomeIcon.Lightbulb, 19, y + 21, 14, Theme.Estimate);
            pen.Write(fonts.Strong, 36, y + 10, 22, Theme.Text, pen.Fit(fonts.Strong, head, width - 48));
            var top = y + 35;
            foreach (var line in lines)
            {
                pen.Write(fonts.Note, 36, top, 19.5f, Theme.Muted, line);
                top += 19.5f;
            }

            y += box + 14;
        }

        foreach (var (name, says) in choice.Says)
        {
            Widgets.Rule(pen.At(0, y), width * scale);
            y += 10;
            pen.Write(fonts.Strong, 0, y, 21, Theme.Text, name);
            y += 23;
            foreach (var line in pen.Wrap(fonts.Note, says, width))
            {
                pen.Write(fonts.Note, 0, y, 19.5f, Theme.Muted, line);
                y += 19.5f;
            }

            y += 11;
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(width, y) * scale);
        return y;
    }

    // Those that are only on or off.
    private static bool Switches(GardenChoice choice) => choice is GardenChoice.Automatic or GardenChoice.Water or GardenChoice.Harvest or GardenChoice.Plant or GardenChoice.Fertilise
        or GardenChoice.BeforeWilting or GardenChoice.Wilting or GardenChoice.BeforeDying or GardenChoice.EmptyBeds or GardenChoice.OnePerGarden;

    // What a round does is kept while automatic gardening is off, and can be seen.
    private bool Waits(ChoiceText choice) => choice.Part == ChoicePart.Automatic && choice.Id != GardenChoice.Automatic && !plugin.Configuration.AutomaticGardening;

    private void DrawGuideSwitch(ChoiceText choice, Lettering pen, float width, float y)
    {
        var state = StateOf(choice);
        var on = !state.Quiet;
        var clicked = false;
        using (ImRaii.Disabled(Waits(choice)))
        {
            ImGui.SetCursorScreenPos(pen.At(width - 38, y + 5));
            clicked = Widgets.Toggle("##guide-switch", ref on);
#if TEST_COMMANDS
            Qa.TestHook.Press("guide.switch", ref clicked, state.Words);
#endif
        }

        pen.Right(plugin.Fonts.Note, width - 48, y, 30, Theme.Muted, state.Words);
        if (clicked && !Waits(choice))
        {
            Turn(choice.Id, state.Quiet);
        }
    }

    private void Turn(GardenChoice choice, bool on)
    {
        var chosen = plugin.Configuration;
        switch (choice)
        {
            case GardenChoice.Automatic when on: AutomationNotice.Open(GuideTurnsOn); return;
            case GardenChoice.Automatic: chosen.AutomaticGardening = false; break;
            case GardenChoice.Water: chosen.GardeningWaters = on; break;
            case GardenChoice.Harvest: chosen.GardeningHarvests = on; break;
            case GardenChoice.Plant: chosen.GardeningPlants = on; break;
            case GardenChoice.Fertilise: chosen.GardeningFertilizes = on; break;
            case GardenChoice.BeforeWilting: chosen.GardenBeforeWilting = on; break;
            case GardenChoice.Wilting: chosen.GardenWilting = on; break;
            case GardenChoice.BeforeDying: chosen.GardenBeforeDying = on; break;
            case GardenChoice.EmptyBeds: chosen.GardenEmptyBeds = on; break;
            case GardenChoice.OnePerGarden: chosen.GardenOneReminder = on; break;
            default: return;
        }

        plugin.SaveConfiguration();
        plugin.Adviser.Changed();
    }

    /// <summary>What can be chosen here, or the way to where it's chosen. Returns where that ends.</summary>
    private float DrawGuideControl(ChoiceText choice, Lettering pen, float width, float y)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var chosen = plugin.Configuration;
        if (Waits(choice))
        {
            ImGui.SetCursorScreenPos(pen.At(0, y));
            if (Widgets.LinkText("Automatic gardening is off##guide-off"))
            {
                (guideChoice, guideShows) = (GardenChoice.Automatic, true);
            }

            return y + 28;
        }

        switch (choice.Id)
        {
            case GardenChoice.Start:
                return Picks(["When I press the button", "As soon as I'm in the yard"], (int)chosen.GardeningStarts, i => chosen.GardeningStarts = (TendStart)i);
            case GardenChoice.Ready:
                return Picks(["When a crop is ready", "Wait for the whole patch", "Off"], (int)chosen.GardenHarvest, i => chosen.GardenHarvest = (HarvestReminder)i);
            case GardenChoice.Button:
                return Picks([.. GardenButtonChoices.Select(c => c.Words)], Array.FindIndex(GardenButtonChoices, c => c.Choice == chosen.GardenButton), i => chosen.GardenButton = GardenButtonChoices[i].Choice);
            case GardenChoice.SoilUpTo:
                long gil = chosen.GardeningSoilUpTo;
                ImGui.SetCursorScreenPos(pen.At(0, y));
                if (Widgets.GilInput("##guide-soil", ref gil, 122 * scale))
                {
                    chosen.GardeningSoilUpTo = (int)Math.Clamp(gil, 0, 999_999);
                    plugin.SaveConfigurationSoon();
                }

                pen.Write(plugin.Fonts.Body, 133, y, ImGui.GetItemRectSize().Y / scale, Theme.Text, "gil");
                return y + (ImGui.GetItemRectSize().Y / scale) + 10;
        }

        return choice.Part switch
        {
            ChoicePart.Plan => PlansGoing switch
            {
                [var use] when choice.Id is GardenChoice.Goal or GardenChoice.Way or GardenChoice.PausedBeds => Leads("Open your plan", FontAwesomeIcon.Seedling, () => OpenPlan(use)),
                [var use] => Leads("Open its plan limits", FontAwesomeIcon.SlidersH, () =>
                {
                    OpenPlan(use);
                    AskPlan(PlanLimits, use);
                }),
                [] => Leads("Create growing plan", FontAwesomeIcon.Plus, () => OpenPage(MainTab.GrowNew), "new-plan"),
                _ => Leads("Open your plans", FontAwesomeIcon.Seedling, () => OpenPage(MainTab.GardenPlans)),
            },
            ChoicePart.Garden => plugin.CrossPlans.Homes.Where(h => h.Garden is { Any: true }).ToList() switch
            {
                [] => y,
                [var home] => Leads($"Open {HomeText.Name(home)}", FontAwesomeIcon.Home, () => OpenGarden(home)),
                _ => Leads("Choose a garden", FontAwesomeIcon.Home, () => OpenPage(MainTab.Gardens)),
            },
            _ => y,
        };

        float Picks(IReadOnlyList<string> words, int now, Action<int> pick)
        {
            ImGui.SetCursorScreenPos(pen.At(0, y));
            ImGui.SetNextItemWidth(Math.Min(width, 260) * scale);
            using (var list = Widgets.Combo("##guide-pick", words[now]))
            {
                for (var i = 0; list && i < words.Count; i++)
                {
                    if (ImGui.Selectable(words[i], i == now))
                    {
                        pick(i);
                        plugin.SaveConfiguration();
                        plugin.Adviser.Changed();
                    }
                }
            }

            return y + (ImGui.GetFrameHeight() / scale) + 10;
        }

        float Leads(string words, FontAwesomeIcon icon, Action to, string act = "")
        {
            using var low = new Widgets.Buttons(28);
            ImGui.SetCursorScreenPos(pen.At(0, y));
            var clicked = Widgets.IconTextButton(icon, $"{pen.Fit(plugin.Fonts.NoteStrong, words, width - 50)}##guide-leads");
            LightAct(act);
#if TEST_COMMANDS
            Qa.TestHook.Press("guide.leads", ref clicked, words);
#endif
            if (clicked)
            {
                to();
            }

            return y + 38;
        }
    }

    /// <summary>How a choice stands now. A plan's own ones are shown while there's just one.</summary>
    private ChoiceState StateOf(ChoiceText choice)
    {
        var chosen = plugin.Configuration;
        return choice.Id switch
        {
            GardenChoice.Automatic => ChoiceState.Of(chosen.AutomaticGardening),
            GardenChoice.Water => ChoiceState.Of(chosen.GardeningWaters),
            GardenChoice.Harvest => ChoiceState.Of(chosen.GardeningHarvests),
            GardenChoice.Plant => ChoiceState.Of(chosen.GardeningPlants),
            GardenChoice.Fertilise => ChoiceState.Of(chosen.GardeningFertilizes),
            GardenChoice.Start => new(chosen.GardeningStarts == TendStart.InYard ? "As soon as I'm in the yard" : "When I press the button"),
            GardenChoice.SoilUpTo => new($"{chosen.GardeningSoilUpTo:N0} gil"),
            GardenChoice.BeforeWilting => ChoiceState.Of(chosen.GardenBeforeWilting),
            GardenChoice.Wilting => ChoiceState.Of(chosen.GardenWilting),
            GardenChoice.BeforeDying => ChoiceState.Of(chosen.GardenBeforeDying),
            GardenChoice.Ready => chosen.GardenHarvest switch { HarvestReminder.EachCrop => new("Each crop"), HarvestReminder.WholePatch => new("Whole patch"), _ => ChoiceState.Of(false) },
            GardenChoice.EmptyBeds => ChoiceState.Of(chosen.GardenEmptyBeds),
            GardenChoice.OnePerGarden => ChoiceState.Of(chosen.GardenOneReminder),
            GardenChoice.Button => new(GardenButtonChoices.First(c => c.Choice == chosen.GardenButton).Words, chosen.GardenButton == GardenButtonShown.Never),
            _ when choice.Part == ChoicePart.Garden => new("For each garden", true),
            _ => PlansGoing is [var use] ? StateOf(choice.Id, use) : new("For each plan", true),
        };
    }

    private ChoiceState StateOf(GardenChoice choice, CrossUse use)
    {
        ChoiceState none = new("Not in your plan", true);
        var limits = use.Limits is { Known: true } known ? known : null;
        return choice switch
        {
            GardenChoice.Goal => new(use.Keeps ? "Keep growing" : "Set number"),
            GardenChoice.Way => new(use.Way == CrossWayKind.Balanced ? "Recommended" : CrossPage.NameOf(use.Way)),
            GardenChoice.Limit when limits is not null => new($"{limits.Gil:N0} gil{(use.Keeps ? " a month" : string.Empty)}"),
            GardenChoice.Supplies => new(plugin.Supplies.BuysFor(use) ? "Buy them for me" : "I'll buy them"),
            GardenChoice.Gather => new(!use.Gathers ? "Buy them" : use.GathersForMe ? "Gather for me" : "I'll gather"),
            GardenChoice.Feeds => new(GrowPage.FedWords(use.Strategy.Feeds), use.Strategy.Feeds == CrossFeeding.None),
            GardenChoice.Enough when use.Keeps => use.Enough > 0 ? new($"When you have {use.Enough}") : ChoiceState.Of(false),
            GardenChoice.PlanPots when use.Keeps => ChoiceState.Of(use.Pots),
            GardenChoice.GrowIn when limits is not null => new(plugin.CrossPlans.Homes.Where(h => limits.Homes.Contains(h.Id)).ToList() is [var only] ? HomeText.Name(only) : HeaderWords.Capital(HeaderWords.Counted(limits.Homes.Count, "garden"))),
            GardenChoice.ReadyBy when limits is not null && !use.Keeps => new(new GardenClock(plugin.GardenTime.Now, TimeZoneInfo.Local).Date(limits.DoneBy)),
            GardenChoice.Dearest when limits is not null => new($"{limits.Each:N0} gil"),
            GardenChoice.PausedBeds => use.Paused ? new(use.KeepsBeds ? "Keeps them empty" : "Lends them") : new("Asked when you pause", true),
            _ => none,
        };
    }

    /// <summary>The small question mark beside a choice. It opens what the choice does, right there.</summary>
    /// <param name="pen">The card the choice is on.</param>
    /// <param name="x">Where the mark's middle is.</param>
    /// <param name="middle">And how far down.</param>
    /// <param name="choice">The choice.</param>
    private void DrawGuideMark(Lettering pen, float x, float middle, GardenChoice choice)
    {
        const float Half = 11;
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var at = pen.At(x, middle);
        ImGui.SetCursorScreenPos(at - new Vector2(Half * scale));
        var clicked = ImGui.InvisibleButton($"##guide-ask-{choice}", new Vector2(2 * Half * scale));
#if TEST_COMMANDS
        Qa.TestHook.Press($"guide.ask.{choice}".ToLowerInvariant(), ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        if (clicked || guideAsks == choice)
        {
            guideAsks = null;
            ImGui.OpenPopup(AnswerOf(choice));
        }

        // Beside the card the choice is on where there's room, and under the mark otherwise.
        var open = ImGui.IsPopupOpen(AnswerOf(choice));
        if (open)
        {
            var screen = ImGui.GetWindowViewport();
            var width = AnswerWide(scale);
            var half = (width / 2) + (8 * scale);
            var edge = pen.At(-8, 0).X;
            var beside = edge - width > screen.Pos.X;
            ImGui.SetNextWindowPos(beside ? new Vector2(edge, at.Y - (74 * scale)) : new Vector2(Math.Clamp(at.X, screen.Pos.X + half, Math.Max(screen.Pos.X + half, screen.Pos.X + screen.Size.X - half)), at.Y + (16 * scale)), ImGuiCond.Appearing, new Vector2(beside ? 1 : 0.5f, 0));
        }

        if (open)
        {
            draw.AddCircleFilled(at, 8.5f * scale, ImGui.GetColorU32(Theme.Plain));
        }
        else
        {
            draw.AddCircle(at, 8 * scale, ImGui.GetColorU32(hovered ? Theme.Text : Theme.Faint), 0, 1.25f * scale);
        }

        Widgets.Outline(at - new Vector2(Half * scale), at + new Vector2(Half * scale), Half * scale);
        pen.Icon(FontAwesomeIcon.Question, x, middle, 8.5f, open ? Theme.OnAccent : hovered ? Theme.Text : Theme.Muted);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }
    }

    private static string AnswerOf(GardenChoice choice) => $"##guide-answer-{choice}";

    // It never gets wider than the window it's opened from.
    private static float AnswerWide(float scale) => Math.Min(372 * scale, ImGui.GetWindowViewport().Size.X - (16 * scale));

    /// <summary>What a question mark opens. Drawn in the same window as the mark, which has to come first.</summary>
    /// <param name="choice">The choice.</param>
    /// <param name="here">What it means for the plan on the page, or nothing.</param>
    private void DrawGuideAnswer(GardenChoice choice, string here)
    {
        if (!ImGui.IsPopupOpen(AnswerOf(choice)))
        {
            return;
        }

        const float Pad = 18;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var wide = AnswerWide(scale);
        using var ground = ImRaii.PushColor(ImGuiCol.PopupBg, Theme.Surface3);
        using var round = ImRaii.PushStyle(ImGuiStyleVar.PopupRounding, 14 * scale).Push(ImGuiStyleVar.WindowPadding, new Vector2(Pad, 14) * scale).Push(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        using var popup = Widgets.Popup(AnswerOf(choice), ImGuiWindowFlags.NoMove);
        if (!popup)
        {
            return;
        }

        var text = GuideChoices.Of(choice);
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var room = (wide / scale) - (2 * Pad);
        pen.Write(fonts.Stat, 0, 0, 24, Theme.Pale, pen.Fit(fonts.Stat, text.Name, room - 24));
        ImGui.SetCursorScreenPos(pen.At(room - 18, 0));
        var closes = ImGui.InvisibleButton("##guide-answer-close", new Vector2(24 * scale));
        pen.Icon(FontAwesomeIcon.Times, room - 6, 12, 12, ImGui.IsItemHovered() ? Theme.Text : Theme.Muted);
        var y = 34f;

        // The choices say it all where there are some. Others need what they do and when they help.
        foreach (var (name, words) in text.Options.Count > 0 ? text.Options : text.Says)
        {
            pen.Write(fonts.Strong, 0, y, 22, Theme.Text, pen.Fit(fonts.Strong, name, room));
            y = Lines(words, y + 23) + 11;
        }

        if (here.Length > 0)
        {
            ImGui.GetWindowDrawList().AddRectFilled(pen.At(0, y), pen.At(room, y + 1), ImGui.GetColorU32(Theme.Faint));
            y += 11;
            pen.Icon(FontAwesomeIcon.Lightbulb, 6, y + 11, 12, Theme.Estimate);
            pen.Write(fonts.Strong, 20, y, 22, Theme.Text, "For this plan");
            y = Lines(here, y + 24) + 8;
        }

        ImGui.SetCursorScreenPos(pen.At(0, y));
        var more = Widgets.LinkText("More in the Guide##guide-answer-more");
#if TEST_COMMANDS
        Qa.TestHook.Press("guide.answer-more", ref more);
#endif
        if (more)
        {
            OpenGuide(choice);
        }

        if (more || closes)
        {
            ImGui.CloseCurrentPopup();
        }

        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(room, y + 24) * scale);

        float Lines(string words, float top)
        {
            foreach (var line in pen.Wrap(fonts.Note, words, room))
            {
                pen.Write(fonts.Note, 0, top, 19.5f, Theme.Text, line);
                top += 19.5f;
            }

            return top;
        }
    }
}
