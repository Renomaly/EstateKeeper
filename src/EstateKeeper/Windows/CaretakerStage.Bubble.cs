using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Look.Caretaker;

namespace EstateKeeper.Windows;

/// <summary>What Caretaker says, in a bubble over its head: letter by letter, and then what there is to do about it.</summary>
internal sealed partial class CaretakerStage
{
    // How long it looks something up, so the player sees where it looks, and how long it waits after its last word.
    private const float LookSeconds = 0.95f;
    private const float Pause = 0.35f;

    // Around what's in the bubble, how wide its words can be, and how tall their lines are.
    private const float PadX = 20, PadY = 16;
    private const float Room = CaretakerPlace.BubbleWide - (2 * PadX);
    private const float SpeechLine = 27, AskedLine = 20, PlainRow = 37, FullRow = 50, ButtonTall = 38, ChipTall = 28, NoteLine = 19;

    // The field for questions: how tall it is, how far it stays away from the bubble's edges, and what's over it.
    private const float FieldTall = 38, FieldEdge = 14, FieldOver = 12;

    private CaretakerReply? reply;
    private string asked = string.Empty;

    // How long it has been looking something up, or null when it isn't, and how long it has been speaking.
    private float? looking;
    private float speaking;
    private float popped;

    /// <summary>Gets what it says now, for DalamudQA and tests.</summary>
    internal CaretakerReply? Reply => looking is null ? reply : null;

    private bool Said => reply is { } now && speaking >= now.Says.Seconds;

    private float Mouth => reply is { } now && looking is null && !Said ? now.Says.Mouth(now.Says.Said(speaking)) : 0;

    /// <summary>Asks it something, as if the player had written it.</summary>
    /// <param name="words">The question.</param>
    public void Ask(string words)
    {
        Come();
        light.Clear();
        if (Reply?.Hears is { } hears && Try(() => hears(words)) is { } heard)
        {
            Say(heard);
            return;
        }

        asked = words;
        Say(plugin.Answers.To(words));
    }

    /// <summary>Has it say something by itself, such as the next step of the tour.</summary>
    /// <param name="next">What it says.</param>
    /// <param name="about">What's over it in small words, or nothing.</param>
    public void Tell(CaretakerReply next, string about = "")
    {
        Come();
        light.Clear();
        asked = about;
        Say(next);
    }

    private void Greet()
    {
        if (reply is null)
        {
            Say(plugin.Answers.Greeting());
            if (!Unseen)
            {
                Met();
            }
        }
    }

    private void Say(CaretakerReply next)
    {
        if (reply is null)
        {
            popped = 0;
        }

        reply = next;
        looking = (next.Looks && Theme.Moving) || next.Once is not null ? 0 : null;
        speaking = Theme.Moving ? 0 : float.MaxValue;
        if (next.Opens is { } opens)
        {
            Do(opens);
        }
    }

    // Drawn by the game's frame itself, where an error would take every window of EstateKeeper with it. So it says so instead.
    private void Do(Action act)
    {
        try
        {
            act();
        }
        catch (Exception ex)
        {
            Say(plugin.Answers.Failed(ex));
        }
    }

    private CaretakerReply? Try(Func<CaretakerReply?> find)
    {
        try
        {
            return find();
        }
        catch (Exception ex)
        {
            return plugin.Answers.Failed(ex);
        }
    }

    private void Speak(float seconds)
    {
        popped += seconds;
        if (reply is not { } now)
        {
            return;
        }

        if (looking is { } time)
        {
            // Something that has to be looked up elsewhere takes as long as it takes, up to a limit.
            time += seconds;
            if (now.Once is { } once && Try(once) is { } known)
            {
                reply = known;
                looking = time < LookSeconds && Theme.Moving ? time : null;
                return;
            }

            looking = time < (now.Once is null ? LookSeconds : now.Patience) ? time : null;
            return;
        }

        speaking += seconds;
        var letters = now.Says.Said(speaking);
        foreach (var mark in now.Says.Marks)
        {
            if (mark.Start <= letters)
            {
                light.Show(mark.Keys);
            }
        }
    }

    private CaretakerAct Act()
    {
        if (reply is not { } now)
        {
            return CaretakerAct.Wait;
        }

        if (looking is not null)
        {
            return CaretakerAct.Think;
        }

        if (Feels(now) is { } mood)
        {
            return mood;
        }

        var after = speaking - now.Says.Seconds;
        if (now.Unsure && after < 1)
        {
            return CaretakerAct.Unsure;
        }

        return after < Pause ? light.Shows ? CaretakerAct.Show : CaretakerAct.Talk
            : now.Glad && after < Pause + CaretakerMotion.TwirlSeconds + 1.2f ? CaretakerAct.Delight
            : CaretakerAct.Wait;
    }

    private void DrawBubble()
    {
        var shown = phase == Phase.Here && reply is not null ? Theme.Moving ? Springy((popped + 0.02f) / 0.3f) : 1
            : phase == Phase.Back && reply is not null ? 1 - (since / 0.2f) : 0;
        var had = inField;
        (typing, inField) = (false, false);
        if (shown <= 0.02f || reply is not { } now || carried || flight is not null)
        {
            bubbleTall = carried ? bubbleTall : 0;
            return;
        }

        // What comes after the words slides in once they're said.
        var fonts = plugin.Fonts;
        var more = looking is not null ? 0 : Theme.Moving ? Math.Clamp((speaking - now.Says.Seconds - 0.1f) / 0.25f, 0, 1) : 1;
        more = more * more * (3 - (2 * more));
        var measure = new Lettering(ImGui.GetForegroundDrawList(), Vector2.Zero);
        var lines = Break(measure, now.Says);
        var head = (asked.Length > 0 ? AskedLine + 5 : 0) + (looking is null ? lines.Count * SpeechLine : 32);
        var foot = MoreTall(measure, now);
        const float Field = FieldOver + FieldTall + FieldEdge - PadY;
        var asks = rolled * rolled * (3 - (2 * rolled));
        var tall = MathF.Round(PadY + head + (foot * more) + (Field * asks) + PadY + 2);
        var wide = CaretakerPlace.BubbleWide;
        bubbleTall = (PadY + head + foot + (Field * asks) + PadY) * Scale;
        var (corner, side) = Unseen ? place.Alone(Scale) : place.Bubble(Scale);

        var size = new Vector2(wide, tall) * Scale;
        var from = Vector2.Round(corner - (size * side));
        ImGui.SetNextWindowPos(from, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        Choose();
        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero).Push(ImGuiStyleVar.WindowBorderSize, 0f).Push(ImGuiStyleVar.WindowMinSize, Vector2.One);
        if (ImGui.Begin(BubbleWindow, Loose | ImGuiWindowFlags.NoBackground))
        {
            using var content = Theme.PushContent();
            var draw = ImGui.GetWindowDrawList();
            var first = draw.VtxBuffer.Size;
            DrawPaper(draw, from, size);

            // A click beside the buttons would take the keyboard from the field, and what's typed next would go to the game's
            // chat (DalamudQA, 2026-12-30).
            var kept = had && ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Left);
            var pen = new Lettering(draw, from);
            var y = PadY;
            if (asked.Length > 0)
            {
                pen.Write(fonts.Note, PadX, y, AskedLine, Theme.Muted, pen.Fit(fonts.Note, asked, Room));
                y += AskedLine + 5;
            }

            if (looking is { } time)
            {
                DrawDots(draw, pen.At(PadX, y + 16), time);
            }
            else
            {
                DrawWords(pen, now.Says, lines, y);
                if (!Said && ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    speaking = Math.Max(speaking, now.Says.Seconds);
                }

                y += lines.Count * SpeechLine;
                if (more > 0)
                {
                    using var fade = ImRaii.PushStyle(ImGuiStyleVar.Alpha, more);
                    draw.PushClipRect(from, from + size, true);
                    DrawMore(pen, now, y + (8 * (1 - more)), more >= 0.5f);
                    draw.PopClipRect();
                }
            }

            if (asks > 0)
            {
                using var fade = ImRaii.PushStyle(ImGuiStyleVar.Alpha, asks);
                draw.PushClipRect(from, from + size, true);
                DrawQuestion(draw, from + new Vector2(FieldEdge * Scale, size.Y - ((FieldTall + FieldEdge) * asks * Scale)), new Vector2(wide - (2 * FieldEdge), FieldTall) * Scale, asks >= 1 && phase == Phase.Here);
                draw.PopClipRect();
                focusField |= kept && !inField && !ImGui.IsAnyItemHovered();
            }

            if (shown != 1)
            {
                Swell(draw, first, corner, shown);
            }
        }

        ImGui.End();
    }

    // The bubble with its tail towards Caretaker.
    private void DrawPaper(ImDrawListPtr draw, Vector2 from, Vector2 size)
    {
        var to = from + size;
        var round = 18 * Scale;
        var (fill, edge) = (ImGui.GetColorU32(Theme.Surface), ImGui.GetColorU32(Theme.Border));
        var thick = 1.5f * Scale;
        DrawShadow(draw, from, to, round, 0.9f);

        // It goes a little over its own size as it pops up.
        draw.PushClipRectFullScreen();
        draw.AddRectFilled(from, to, fill, round);
        draw.AddRect(from, to, edge, round, ImDrawFlags.None, thick);
        if (Unseen)
        {
            draw.PopClipRect();
            return;
        }

        Vector2 a, b, tip, bendA, bendB;
        if (place.BubbleBeside)
        {
            var x = place.Mirrored ? to.X : from.X;
            var way = place.Mirrored ? 1 : -1;
            var y = Math.Clamp(place.TailEnd(Scale) - (34 * Scale), from.Y + round, Math.Max(from.Y + round, to.Y - round - (30 * Scale)));
            (a, b, tip) = (new Vector2(x, y), new Vector2(x, y + (30 * Scale)), new Vector2(x + (way * 20 * Scale), y + (34 * Scale)));
            (bendA, bendB) = (new Vector2(x + (way * 8 * Scale), y + (22 * Scale)), new Vector2(x + (way * 6 * Scale), y + (34 * Scale)));
        }
        else
        {
            // Under it, over the head.
            var x = place.Mirrored ? to.X - (54 * Scale) : from.X + (54 * Scale);
            var way = place.Mirrored ? -1 : 1;
            (a, b, tip) = (new Vector2(x, to.Y), new Vector2(x + (way * 30 * Scale), to.Y), new Vector2(x - (way * 2 * Scale), to.Y + (21 * Scale)));
            (bendA, bendB) = (new Vector2(x + (way * 4 * Scale), to.Y + (12 * Scale)), new Vector2(x + (way * 22 * Scale), to.Y + (17 * Scale)));
        }

        // Over the bubble's edge, so the edge goes round both.
        var over = Vector2.Normalize(((a + b) / 2) - tip) * thick;
        Tail();
        draw.PathFillConvex(fill);
        draw.PathLineTo(a);
        draw.PathBezierQuadraticCurveTo(bendA, tip, 10);
        draw.PathBezierQuadraticCurveTo(bendB, b, 12);
        draw.PathStroke(edge, ImDrawFlags.None, thick);
        draw.PopClipRect();

        void Tail()
        {
            // Two halves would show a seam, and it's nearly convex.
            draw.PathLineTo(a + over);
            draw.PathLineTo(a);
            draw.PathBezierQuadraticCurveTo(bendA, tip, 10);
            draw.PathBezierQuadraticCurveTo(bendB, b, 12);
            draw.PathLineTo(b + over);
        }
    }

    // Three dots that jump one after the other while it looks something up.
    private static void DrawDots(ImDrawListPtr draw, Vector2 at, float time)
    {
        for (var i = 0; i < 3; i++)
        {
            var up = Math.Max(0, MathF.Sin((time * 9) - (i * 0.9f))) * 6;
            draw.AddCircleFilled(at + (new Vector2(5 + (i * 17), -up) * Scale), 4.5f * Scale, ImGui.GetColorU32(new Vector4(0.576f, 0.933f, 0.776f, 1)), 20);
        }
    }

    /// <summary>Lets everything that was just drawn grow out of a point.</summary>
    private static unsafe void Swell(ImDrawListPtr draw, int first, Vector2 from, float part)
    {
        for (var i = first; i < draw.VtxBuffer.Size; i++)
        {
            ref var corner = ref draw.VtxBuffer.Data[i];
            corner.Pos = from + ((corner.Pos - from) * part);
        }
    }

    /// <summary>One line of what it says: where it starts and ends in the text.</summary>
    private readonly record struct SpokenLine(int From, int To);

    private (CaretakerReply? Reply, float Scale, List<SpokenLine> Lines) broken = (null, 0, []);

    /// <summary>Breaks its words into lines, by the widths they really have.</summary>
    private List<SpokenLine> Break(Lettering pen, Core.Asking.Speech speech)
    {
        if (ReferenceEquals(broken.Reply, reply) && broken.Scale == Scale)
        {
            return broken.Lines;
        }

        List<SpokenLine> lines = [];
        var (from, last) = (0, 0);
        for (var i = 1; i <= speech.Text.Length; i++)
        {
            if (i < speech.Text.Length && speech.Text[i] is not (' ' or '\n'))
            {
                continue;
            }

            if (WidthOf(pen, speech, from, i) > Room && last > from)
            {
                lines.Add(new SpokenLine(from, last));
                from = last + 1;
            }

            last = i;
            if (i < speech.Text.Length && speech.Text[i] == '\n')
            {
                lines.Add(new SpokenLine(from, i));
                from = i + 1;
            }
        }

        if (from < speech.Text.Length)
        {
            lines.Add(new SpokenLine(from, speech.Text.Length));
        }

        broken = (reply, Scale, lines);
        return lines;
    }

    private float WidthOf(Lettering pen, Core.Asking.Speech speech, int from, int to)
    {
        var wide = 0f;
        foreach (var (text, strong) in Parts(speech, from, to))
        {
            wide += pen.Width(strong ? plugin.Fonts.SpeechStrong : plugin.Fonts.Speech, text);
        }

        return wide;
    }

    private void DrawWords(Lettering pen, Core.Asking.Speech speech, List<SpokenLine> lines, float y)
    {
        var said = speech.Said(speaking);
        foreach (var line in lines)
        {
            if (line.From >= said)
            {
                break;
            }

            var x = PadX;
            foreach (var (text, strong) in Parts(speech, line.From, Math.Min(line.To, said)))
            {
                x = pen.Write(strong ? plugin.Fonts.SpeechStrong : plugin.Fonts.Speech, x, y, SpeechLine, strong ? CaretakerLight.Warm : Theme.Text, text);
            }

            y += SpeechLine;
        }
    }

    // The words between two letters, name by name.
    private static List<(string Text, bool Strong)> Parts(Core.Asking.Speech speech, int from, int to)
    {
        List<(string, bool)> parts = [];
        foreach (var mark in speech.Marks)
        {
            var (start, end) = (Math.Max(mark.Start, from), Math.Min(mark.Start + mark.Length, to));
            if (start >= end)
            {
                continue;
            }

            if (start > from)
            {
                parts.Add((speech.Text[from..start], false));
            }

            parts.Add((speech.Text[start..end], true));
            from = end;
        }

        if (from < to)
        {
            parts.Add((speech.Text[from..to], false));
        }

        return parts;
    }

    private float MoreTall(Lettering pen, CaretakerReply now)
    {
        var tall = now.Rows.Sum(r => TallOf(pen, r) + 1);
        tall += now.Rows.Count > 0 ? 8 : 0;
        tall += now.Main is not null || now.Other is not null ? 12 + ButtonTall : 0;
        tall += now.Chips.Count > 0 ? 12 + (ChipLines(pen, now.Chips).Count * (ChipTall + 8)) - 8 : 0;
        return tall + (now.Note is { } note ? 10 + (pen.Wrap(plugin.Fonts.Note, note, Room).Count * NoteLine) : 0);
    }

    private float TallOf(Lettering pen, CaretakerRow row) => row.Note is null && row.Picture is null ? PlainRow : row is { Whole: true, Note: { } note } ? 32 + (pen.Wrap(plugin.Fonts.Note, note, Room - 28).Count * NoteLine) : FullRow;

    private List<List<CaretakerButton>> ChipLines(Lettering pen, IReadOnlyList<CaretakerButton> chips)
    {
        List<List<CaretakerButton>> lines = [];
        var x = float.MaxValue;
        foreach (var chip in chips)
        {
            var wide = pen.Width(plugin.Fonts.NoteStrong, chip.Words) + 24;
            if (x + wide > Room)
            {
                lines.Add([]);
                x = 0;
            }

            lines[^1].Add(chip);
            x += wide + 8;
        }

        return lines;
    }

    private void DrawMore(Lettering pen, CaretakerReply now, float y, bool ready)
    {
        light.Point([]);
        if (now.Rows.Count > 0)
        {
            y += 8;
            for (var i = 0; i < now.Rows.Count; i++)
            {
                DrawRow(pen, now.Rows[i], i, y, ready);
                y += TallOf(pen, now.Rows[i]);
                if (i < now.Rows.Count - 1)
                {
                    Widgets.Rule(pen.At(PadX, y), Room * Scale);
                }

                y += 1;
            }
        }

        if (now.Main is not null || now.Other is not null)
        {
            y += 12;
            var x = PadX;
            if (now.Main is { } main)
            {
                x = DrawPill(pen, main, x, y, true, ready) + 10;
            }

            if (now.Other is { } other)
            {
                DrawPill(pen, other, x, y, false, ready);
            }

            y += ButtonTall;
        }

        if (now.Chips.Count > 0)
        {
            y += 12;
            foreach (var line in ChipLines(pen, now.Chips))
            {
                ImGui.SetCursorScreenPos(pen.At(PadX, y));
                foreach (var chip in line)
                {
                    var pressed = Widgets.Chip($"{chip.Words}##caretaker", false, tick: false) && ready;
                    Press(chip, pressed, ready);
                    ImGui.SameLine(0, 8 * Scale);
                }

                y += ChipTall + 8;
            }

            y -= 8;
        }

        if (now.Note is { } note)
        {
            y += 10;
            foreach (var line in pen.Wrap(plugin.Fonts.Note, note, Room))
            {
                pen.Write(plugin.Fonts.Note, PadX, y, NoteLine, Theme.Muted, line);
                y += NoteLine;
            }
        }
    }

    private void DrawRow(Lettering pen, CaretakerRow row, int number, float y, bool ready)
    {
        var tall = TallOf(pen, row);
        var fonts = plugin.Fonts;
        var (from, to) = (pen.At(PadX - 8, y), pen.At(PadX + Room + 8, y + tall));
        ImGui.SetCursorScreenPos(from);
        var pressed = ImGui.InvisibleButton($"##caretaker-row-{number}", to - from) && ready && row.Run is not null;
        var hovered = ImGui.IsItemHovered();
#if TEST_COMMANDS
        if (row.Run is not null && ready)
        {
            Qa.TestHook.Press($"caretaker.row.{number + 1}", ref pressed, row.Title);
        }
#endif
        if (hovered && row.Run is not null)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.LightRow(from, to);
        }

        if (hovered)
        {
            light.Point(row.Keys);
        }

        var x = PadX + 28;
        if (row.Picture is { } picture)
        {
            Widgets.PiecePicture(picture, pen.At(PadX, y + 7), 36 * Scale);
            x = PadX + 48;
        }
        else
        {
            pen.Icon(row.Icon, PadX + 9, y + (row.Whole ? 16 : tall / 2), 13, row.Ink is { } ink ? Theme.Of(ink) : Theme.Muted);
        }

        var end = PadX + Room;
        if (row.Run is not null)
        {
            pen.Icon(FontAwesomeIcon.ChevronRight, end - 4, y + (tall / 2), 10, Theme.Faint);
            end -= 18;
        }

        if (row.Value is { } value)
        {
            var wide = pen.Width(fonts.Strong, value);
            pen.Write(fonts.Strong, end - wide, y, row.Note is null ? tall : 32, Theme.Of(row.Tone), value);
            end -= wide + 10;
        }

        if (row.Note is { } note)
        {
            pen.Write(fonts.Strong, x, y + 5, 21, Theme.Text, pen.Fit(fonts.Strong, row.Title, end - x));
            var lines = row.Whole ? pen.Wrap(fonts.Note, note, Room - 28) : [pen.Fit(fonts.Note, note, PadX + Room - (row.Run is null ? 0 : 18) - x)];
            for (var i = 0; i < lines.Count; i++)
            {
                pen.Write(fonts.Note, x, y + 26 + (i * NoteLine), NoteLine, Theme.Muted, lines[i]);
            }
        }
        else
        {
            pen.Write(fonts.Body, x, y, tall, Theme.Text, pen.Fit(fonts.Body, row.Title, end - x));
        }

        if (pressed)
        {
            Do(row.Run!);
        }
    }

    private float DrawPill(Lettering pen, CaretakerButton button, float x, float y, bool main, bool ready)
    {
        var wide = pen.Width(plugin.Fonts.Strong, button.Words) + 54;
        var (from, to) = (pen.At(x, y), pen.At(x + wide, y + ButtonTall));
        ImGui.SetCursorScreenPos(from);
        var pressed = ImGui.InvisibleButton($"##caretaker-{(main ? "main" : "other")}", to - from) && ready;
        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(from, to, ImGui.GetColorU32(main ? hovered ? Theme.AccentHover : Theme.Accent : hovered ? Theme.Surface3 : Theme.Surface2), ButtonTall / 2 * Scale);
        var ink = main ? Theme.OnAccent : Theme.Text;
        pen.Icon(button.Icon, x + 25, y + (ButtonTall / 2), 14, ink);
        pen.Write(plugin.Fonts.Strong, x + 38, y, ButtonTall, ink, button.Words);
        Widgets.Outline(from, to, ButtonTall / 2 * Scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Press(button, pressed, ready);
        return x + wide;
    }

    private void Press(CaretakerButton button, bool pressed, bool ready)
    {
#if TEST_COMMANDS
        if (button.Id is { } id && ready)
        {
            Qa.TestHook.Press($"caretaker.{id}", ref pressed);
        }
#endif
        if (!pressed)
        {
            return;
        }

        Do(button.Run);
        if (button.Ends)
        {
            asked = string.Empty;
            light.Clear();
        }
    }
}
