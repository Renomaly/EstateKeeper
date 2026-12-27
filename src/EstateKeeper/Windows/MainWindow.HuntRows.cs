using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// The characters on House Hunt's first page (Renomaly approved the Daylight mock-ups, 2026-12-23). A large window has a
/// column for each under their island, and a smaller one a row. Both have the same parts: who, how they stand, their plot,
/// the chance, and the next thing to do. Every size here is at 100% UI scale.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>What a character's next step looks like.</summary>
    private enum HuntDeedKind
    {
        /// <summary>The Travel button.</summary>
        Travel,

        /// <summary>A white button, for the plot EstateKeeper would pick.</summary>
        Use,

        /// <summary>A plain button.</summary>
        Button,

        /// <summary>A tick and a word: it's done.</summary>
        Done,

        /// <summary>A few quiet words, when it takes another character.</summary>
        Words,
    }

    /// <summary>A character's next step.</summary>
    /// <param name="Kind">What it looks like.</param>
    /// <param name="Id">What DalamudQA calls it.</param>
    /// <param name="Text">Its words.</param>
    /// <param name="Brief">Its words where there's little room, if they are others.</param>
    /// <param name="Do">What it does.</param>
    /// <param name="Place">Where Travel goes.</param>
    /// <param name="Tip">What it says when it's pointed at.</param>
    /// <param name="Tone">What it means for the player that there's nothing left to do.</param>
    private readonly record struct HuntDeed(HuntDeedKind Kind, string Id, string Text, string? Brief = null, Action? Do = null, TravelPlace? Place = null, string? Tip = null, Tone Tone = Tone.Plain);

    /// <summary>Where the parts of a row are.</summary>
    /// <param name="Width">The window's width.</param>
    /// <param name="Side">The margin.</param>
    /// <param name="Height">The row's height.</param>
    /// <param name="Heading">How tall a goal's heading is.</param>
    /// <param name="Wide">Whether every part has a column of its own.</param>
    /// <param name="OneLine">Whether the row is a single line.</param>
    /// <param name="Picture">How large the picture of the district is: its house, or its round icon where there's only room for that.</param>
    /// <param name="Name">Where the name starts.</param>
    /// <param name="NameEnd">Where it has to end.</param>
    /// <param name="Status">Where the status starts, when it has a column of its own.</param>
    /// <param name="Address">Where the plot starts.</param>
    /// <param name="AddressEnd">Where it has to end.</param>
    /// <param name="Chance">Where the chance ends.</param>
    /// <param name="Count">Where the entries start, or 0 when there's no room for them.</param>
    /// <param name="Action">How much room the buttons have.</param>
    private readonly record struct HuntShape(float Width, float Side, float Height, float Heading, bool Wide, bool OneLine, Vector2 Picture, float Name, float NameEnd, float Status, float Address, float AddressEnd, float Chance, float Count, float Action)
    {
        /// <summary>Gets where the row's parts end.</summary>
        public float End => Width - Side;
    }

    // Narrower than this, a row has two short lines and one button.
    private const float HuntWideFrom = 800;

    /// <summary>Gets where a row's parts are.</summary>
    /// <param name="width">The window's width.</param>
    /// <param name="many">Whether there are more than a few characters, whose rows are lower.</param>
    /// <param name="figures">How wide the widest chance is.</param>
    /// <param name="names">How wide the longest name is, for the rows that are a single line.</param>
    /// <param name="stands">How wide the longest status is, for those rows too.</param>
    private static HuntShape HuntShapeFor(float width, bool many, float figures, float names, float stands)
    {
        var minimal = Theme.Display == DisplayOption.Minimal;
        var low = many || Theme.Display != DisplayOption.Immersive;
        var roomy = width >= 980;
        var side = HuntSide(width);
        if (width < HuntWideFrom)
        {
            var tiny = width < 520;
            var (picture, gap, action) = minimal ? (new Vector2(24), 10f, tiny ? 84f : 112f) : tiny ? (new Vector2(44, 30), 10f, 84f) : (new Vector2(54, 34), 12f, 118f);
            var chance = width - side - action - gap;
            var name = side + picture.X + gap;
            figures = Math.Max(minimal ? 40 : 46, figures);
            var addressEnd = chance - figures - (tiny ? 6 : gap);
            var nameEnd = minimal ? name + (tiny ? 80 : Math.Clamp(names, 92, 120)) : addressEnd;
            return new HuntShape(width, side, minimal ? 40 : tiny || low ? 50 : 56, 36, false, minimal, picture, name, nameEnd, 0, minimal ? nameEnd + gap : name, addressEnd, chance, 0, action);
        }

        if (minimal)
        {
            const float gap = 12;
            figures = Math.Max(54, figures);
            var (name, count, action) = (side + 22 + gap, roomy ? 150f : 0f, roomy ? 160f : 118f);
            names = Math.Clamp(names, 116, roomy ? 170 : 116);
            stands = Math.Clamp(stands, 132, 200);
            var status = name + names + gap;
            var countAt = width - side - action - gap - count;
            var chance = countAt - gap;
            return new HuntShape(width, side, 32, 36, true, true, new Vector2(22), name, name + names, status, status + stands + gap, chance - figures - gap, chance, roomy ? countAt : 0, action);
        }
        else
        {
            // The name and the plot share what the others leave.
            var (gap, count, action) = roomy ? (18f, 150f, 236f) : (14f, 112f, 130f);
            var picture = low ? new Vector2(56, 34) : new Vector2(66, 40);
            figures = Math.Max(62, figures);
            var share = (width - (2 * side) - (5 * gap) - picture.X - figures - count - action) / 2.35f;
            var name = side + picture.X + gap;
            var address = name + share + gap;
            var chance = address + (share * 1.35f) + gap + figures;
            return new HuntShape(width, side, low ? 50 : 60, low ? 41 : 42, true, false, picture, name, name + share, 0, address, address + (share * 1.35f), chance, chance + gap, action);
        }
    }

    /// <summary>The goals one after the other, each with a row for every character who enters for it.</summary>
    private void DrawHuntRows(float width, LotteryState state, DateTimeOffset now)
    {
        var measure = new Lettering(ImGui.GetWindowDrawList(), Vector2.Zero);
        var font = Theme.Display == DisplayOption.Minimal ? plugin.Fonts.Stat : plugin.Fonts.Heading;
        var shape = HuntShapeFor(
            width,
            huntCells.Count + huntEarlier.Count > 3,
            huntReads.Values.Select(r => HuntChanceWidth(measure, font, r)).DefaultIfEmpty(0).Max(),
            huntCells.Concat(huntEarlier).Select(c => c.Row is { } row ? measure.Width(plugin.Fonts.Strong, row.Name) : 0).DefaultIfEmpty(0).Max(),
            huntCells.Concat(huntEarlier).Select(c => c.Row is { } row ? measure.Width(plugin.Fonts.Note, HuntWords.Status(row).Words) : 0).DefaultIfEmpty(0).Max());

        // A deposit that is lost within the week comes before this lottery.
        var urgent = huntEarlier.Any(c => c.Row?.DueAt is { } due && due - now < TimeSpan.FromDays(7));
        if (urgent)
        {
            DrawEarlierRows(shape, state);
        }

        HuntGroup? last = null;
        foreach (var cell in huntCells)
        {
            if (!ReferenceEquals(cell.Group, last))
            {
                last = cell.Group;
                var start = ImGui.GetCursorScreenPos();
                DrawHuntHeading(cell, new Lettering(ImGui.GetWindowDrawList(), start), shape.Side, shape.End, shape.Heading, state);
                HuntLine(start, shape.Width, shape.Heading);
            }

            if (cell.Row is null)
            {
                DrawNobody(cell, shape);
            }
            else
            {
                DrawHuntRow(cell, shape, state);
            }
        }

        if (!urgent)
        {
            DrawEarlierRows(shape, state);
        }
    }

    // Moves on to the next part, with a thin line at the foot of this one.
    private static void HuntLine(Vector2 start, float width, float tall)
    {
        var scale = ImGuiHelpers.GlobalScale;
        Widgets.Rule(start + new Vector2(0, (tall - 0.5f) * scale), width * scale);
        ImGui.SetCursorScreenPos(start + new Vector2(0, tall * scale));
    }

    /// <summary>What is left to do from earlier lotteries.</summary>
    private void DrawEarlierRows(in HuntShape shape, LotteryState state)
    {
        if (huntEarlier.Count == 0)
        {
            return;
        }

        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        pen.Write(plugin.Fonts.Stat, shape.Side, 0, shape.Heading, Theme.Text, "From earlier lotteries");
        HuntLine(start, shape.Width, shape.Heading);
        foreach (var cell in huntEarlier)
        {
            DrawHuntRow(cell, shape, state);
        }
    }

    /// <summary>
    /// A goal's name, with how its characters stand at the other end. The name opens who enters for it while entries are open.
    /// </summary>
    private void DrawHuntHeading(HuntCell cell, Lettering pen, float left, float right, float tall, LotteryState state)
    {
        const string NewGoal = "New goal";
        var fonts = plugin.Fonts;
        var scale = ImGuiHelpers.GlobalScale;
        var goal = cell.Group.Goal;
        var none = goal is null && !plugin.Store.Data.Budgets.Exists(g => g.IsHouse && g.IsActive);
        var title = goal?.Name ?? (none ? "No goal set yet" : "Other entries");
        var opens = goal is not null && state.Phase == LotteryPhase.Entry;
        var room = right - left - (opens ? 19 : 0);
        var wide = pen.Width(fonts.Stat, title);
        var note = none ? NewGoal : new[] { cell.Note, cell.Brief }.FirstOrDefault(n => wide + 14 + pen.Width(fonts.Note, n) <= room) ?? string.Empty;
        var noteWidth = note.Length == 0 ? 0 : pen.Width(none ? fonts.Medium : fonts.Note, note);
        var top = (tall - 22.5f) / 2;
        var foot = top + pen.Foot(fonts.Stat, 22.5f);
        var name = pen.Fit(fonts.Stat, title, noteWidth > 0 ? room - noteWidth - 14 : room);
        var end = pen.Stand(fonts.Stat, left, foot, Theme.Text, name);
        if (none)
        {
            ImGui.SetCursorScreenPos(new Vector2(pen.At(right - noteWidth, 0).X, pen.At(0, tall / 2).Y - (ImGui.GetTextLineHeight() / 2)));
            var add = Widgets.LinkText($"{NewGoal}##hunt-heading");
#if TEST_COMMANDS
            Qa.TestHook.Press("hunt.new-goal", ref add);
#endif
            if (add)
            {
                ImGui.OpenPopup("##new-goal");
            }

            DrawNewGoalMenu(plugin.Store.Data.Budgets);
        }
        else if (note.Length > 0)
        {
            pen.Stand(fonts.Note, right - noteWidth, foot, Theme.Muted, note);
        }

        if (!opens)
        {
            return;
        }

        var id = $"##hunt-goal-{goal!.Id}";
        ImGui.SetCursorScreenPos(pen.At(left - 4, 3));
        var clicked = ImGui.InvisibleButton(id, new Vector2(end - left + 26, tall - 6) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"hunt.goal.{goal.Name}", ref clicked);
#endif
        if (clicked)
        {
            ImGui.OpenPopup(id + "-menu");
        }

        var hovered = ImGui.IsItemHovered();
        Widgets.Outline(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), 6 * scale);
        pen.Icon(FontAwesomeIcon.ChevronDown, end + 12, foot - 5.5f, 10, hovered ? Theme.Text : Theme.Muted);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(name == title ? "Who enters for this goal" : $"{title}\nWho enters for this goal");
        }

        DrawHuntGoalMenu(cell.Group, id + "-menu");
    }

    /// <summary>A goal that none of the player's characters enters for yet.</summary>
    private void DrawNobody(HuntCell cell, in HuntShape shape)
    {
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var font = shape.Wide && !shape.OneLine ? plugin.Fonts.Body : plugin.Fonts.Note;
        var (words, deeds) = NobodyFor(cell.Group);
        var left = DrawHuntDeeds(pen, deeds, shape.End, shape.Height / 2, shape is { Wide: true, OneLine: false, Width: >= 980 } ? 36 : 28, HuntAlign.Right, cell, shape.Action);
        pen.Write(font, shape.Side, 0, shape.Height, Theme.Muted, pen.Fit(font, words, left - 14 - shape.Side));
        HuntLine(start, shape.Width, shape.Height);
    }

    private (string Words, List<HuntDeed> Deeds) NobodyFor(HuntGroup group)
    {
        if (group.Others.Count > 0)
        {
            return ("Nobody enters for this yet.", [new HuntDeed(HuntDeedKind.Button, "add", "Add someone", "Add", () => ImGui.OpenPopup($"##hunt-goal-{group.Goal!.Id}-menu"))]);
        }

        // Whoever could enter for it has entered for a plot that doesn't reach it, or for another goal.
        var characters = plugin.Store.Characters.All;
        var could = characters.Where(c => HuntBoard.CanEnterFor(group.Goal!, c, characters)).ToList();
        return (could.Count switch
        {
            0 => "None of your characters can enter for this one.",
            1 => $"{could[0].Name.Split(' ')[0]} has entered for another plot.",
            _ => "Your characters have entered for other plots.",
        }, []);
    }

    /// <summary>One character's row.</summary>
    private void DrawHuntRow(HuntCell cell, in HuntShape shape, LotteryState state)
    {
        var row = cell.Row!;
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        var end = start + (new Vector2(shape.Width, shape.Height) * scale);
        var focused = row.Entry is { } entry ? BeginFocus(NavTarget.EntryKey(entry.Id)) : null;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, start);
        var hovered = HuntHovered(start, end);
        if (hovered)
        {
            draw.AddRectFilled(start, end, ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface, 0.6f)));
        }

        var picture = pen.At(shape.Side, (shape.Height - shape.Picture.Y) / 2);
        if (row.Plot is { } plot)
        {
            DrawRowPicture(plot.District, picture, shape.Picture);
        }
        else
        {
            var round = shape.Picture.X > shape.Picture.Y ? 7 : shape.Picture.Y / 2;
            draw.AddRectFilled(picture, picture + (shape.Picture * scale), ImGui.GetColorU32(Theme.Surface2), round * scale);
        }

        var big = shape is { Wide: true, OneLine: false, Width: >= 980 };
        var after = row.Step is not (HuntStep.NoPlot or HuntStep.ToEnter or HuntStep.Entered);
        var deeds = HuntDeedsOf(cell, two: big, tight: !shape.Wide);
        var room = shape.Action;
        if (after && !shape.Wide && shape.Width >= 520 && deeds is [{ Kind: HuntDeedKind.Words } words])
        {
            // What there is to do and by when. Whom to log in as for it is in the tooltip.
            (deeds, room) = ([words with { Text = HuntWords.ToDoShort(row, TimeZoneInfo.Local) }], 190);
        }

        var left = DrawHuntDeeds(pen, deeds, shape.End, shape.Height / 2, big ? 36 : 28, HuntAlign.Right, cell, room);
        var onAddress = shape.Wide ? DrawWideRow(cell, shape, pen, after, left) : DrawNarrowRow(cell, shape, pen, after, left, deeds.Exists(d => d.Kind is HuntDeedKind.Travel or HuntDeedKind.Button));
        HuntClicks(cell, hovered && !onAddress, state);
        HuntLine(start, shape.Width, shape.Height);
        if (focused is { } from)
        {
            EndFocus((from.Start + (new Vector2(shape.Side - 4, 4) * scale), (shape.Width - (2 * shape.Side) + 8) * scale));
        }
    }

    // What tells a row from the others: the same character can have an entry from an earlier lottery as well.
    private static string HuntKey(HuntCell cell) =>
        cell.Row?.Entry?.Id.ToString()
        ?? cell.Row?.CharacterId.ToString(System.Globalization.CultureInfo.InvariantCulture)
        ?? cell.Group.Goal?.Id.ToString()
        ?? string.Empty;

    // A click on a character that isn't on a button or the address opens what can be done about them, and so does the right
    // mouse button.
    private void HuntClicks(HuntCell cell, bool hovered, LotteryState state)
    {
        var row = cell.Row!;
        var menu = row.Entry is { } entry ? $"##entry-menu-{entry.Id}" : $"##hunt-pick-{row.CharacterId}";
        if (hovered && !ImGui.IsAnyItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (RowClick() || ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            {
                ImGui.OpenPopup(menu);
            }
        }

        if (row.Entry is not null)
        {
            DrawEntryMenu(row.Entry);
        }
        else
        {
            DrawHuntPicker(cell, state);
        }
    }

    /// <summary>A row in a wide window: the name, the plot, the chance and the entries, each in a column. Returns whether the pointer is on the address.</summary>
    private bool DrawWideRow(HuntCell cell, in HuntShape shape, Lettering pen, bool after, float left)
    {
        var row = cell.Row!;
        var fonts = plugin.Fonts;
        var status = HuntWords.Status(row);
        var ink = Theme.Quiet(status.Tone);
        var tall = shape.Height;
        var on = false;

        // What is left to do once results are out starts where the chance would be, or earlier when it needs the room. With
        // nothing left to do, the plot has all of it.
        var todo = after && row.Plot is not null ? HuntWords.ToDoShort(row, TimeZoneInfo.Local) : string.Empty;
        var gap = shape.OneLine ? 12 : 18;
        var todoAt = Math.Max(Math.Min(shape.AddressEnd + gap, left - 14 - pen.Width(fonts.Note, todo)), shape.Address + 170);
        var end = todo.Length > 0 ? Math.Min(shape.AddressEnd, todoAt - gap) : after ? left - 14 : shape.AddressEnd;
        if (shape.OneLine)
        {
            pen.Write(fonts.Strong, shape.Name, 0, tall, Theme.Text, HuntName(pen, fonts.Strong, row, shape.NameEnd - shape.Name));
            pen.Write(fonts.Note, shape.Status, 0, tall, ink, pen.Fit(fonts.Note, status.Ways, shape.Address - 8 - shape.Status));
            if (row.Plot is { } plot)
            {
                on = DrawHuntAddress(plot, pen, fonts.Strong, shape.Address, 0, tall, end, out var next);
                var (about, aboutInk) = HuntAbout(plot, row, brief: true);
                if (next + 10 + pen.Width(fonts.Note, about) <= end)
                {
                    pen.Write(fonts.Note, next + 10, 0, tall, aboutInk, about);
                }
            }
        }
        else
        {
            var top = (tall - 41.4f) / 2;
            pen.Write(fonts.Stat, shape.Name, top, 22.5f, Theme.Pale, HuntName(pen, fonts.Stat, row, shape.NameEnd - shape.Name));
            pen.Write(fonts.Note, shape.Name, top + 22.5f, 18.9f, ink, pen.Fit(fonts.Note, status.Ways, shape.NameEnd - shape.Name));
            if (row.Plot is { } plot)
            {
                top = (tall - 39.9f) / 2;
                on = DrawHuntAddress(plot, pen, fonts.Strong, shape.Address, top, 21, end, out _);
                var (about, aboutInk) = HuntAbout(plot, row);
                pen.Write(fonts.Note, shape.Address, top + 21, 18.9f, aboutInk, pen.Fit(fonts.Note, about, end - shape.Address));
            }
        }

        if (row.Plot is null)
        {
            pen.Write(fonts.Note, shape.Address, 0, tall, Theme.Muted, pen.Fit(fonts.Note, HuntWords.NoPlot(row, cell.Group.Goal is not null), left - 14 - shape.Address));
            return false;
        }

        if (after)
        {
            pen.Write(fonts.Note, todoAt, 0, tall, Theme.Text, pen.Fit(fonts.Note, todo, left - 14 - todoAt));
            return on;
        }

        var read = huntReads.GetValueOrDefault(row.CharacterId);
        DrawHuntChance(pen, shape.OneLine ? fonts.Stat : fonts.Heading, shape.Chance, 0, tall, read, HuntAlign.Right);
        if (shape.Count == 0 || read is null)
        {
            return on;
        }

        var (countInk, ageInk) = (Theme.Quiet(read.CountTone), Theme.Quiet(read.AgeTone));
        if (read.Age.Count == 0)
        {
            pen.Write(fonts.Note, shape.Count, 0, tall, countInk, pen.Fit(fonts.Note, read.Count, left - 10 - shape.Count));
        }
        else if (shape.OneLine)
        {
            var next = pen.Write(fonts.Note, shape.Count, 0, tall, countInk, read.Count + ", ");
            pen.Write(fonts.Note, next, 0, tall, ageInk, pen.Fit(fonts.Note, read.Age, left - 10 - next));
        }
        else
        {
            pen.Write(fonts.Note, shape.Count, (tall / 2) - 18.4f, 18.9f, countInk, read.Count);
            pen.Write(fonts.Note, shape.Count, (tall / 2) - 0.5f, 18.9f, ageInk, pen.Fit(fonts.Note, read.Age, left - 10 - shape.Count));
        }

        return on;
    }

    /// <summary>A row in a small window: the name and how they stand over the plot, or with the least picture both on one line. Returns whether the pointer is on the address.</summary>
    private bool DrawNarrowRow(HuntCell cell, in HuntShape shape, Lettering pen, bool after, float left, bool acts)
    {
        var row = cell.Row!;
        var fonts = plugin.Fonts;
        var status = HuntWords.Status(row);
        var ink = Theme.Quiet(status.Tone);
        var tall = shape.Height;
        if (!after)
        {
            DrawHuntChance(pen, shape.OneLine ? fonts.Stat : fonts.Heading, shape.Chance, 0, tall, huntReads.GetValueOrDefault(row.CharacterId), HuntAlign.Right);
        }

        var end = after ? left - 11 : shape.AddressEnd;
        if (shape.OneLine)
        {
            // The plot when it's settled, otherwise what is missing.
            pen.Write(fonts.Strong, shape.Name, 0, tall, Theme.Text, HuntName(pen, fonts.Strong, row, shape.NameEnd - shape.Name));
            if (row is { Plot: { } at, Step: HuntStep.Entered or HuntStep.ToEnter, HeldUp: false })
            {
                return DrawHuntAddress(at, pen, fonts.Note, shape.Address, 0, tall, end, out _, shortForm: true);
            }

            pen.Write(fonts.Note, shape.Address, 0, tall, ink, pen.Fit(fonts.Note, status.Ways, end - shape.Address));
            return false;
        }

        var top = (tall - 39.9f) / 2;
        var foot = top + pen.Foot(fonts.Strong, 21);
        var room = end - shape.Name;
        var statusWidth = pen.Width(fonts.Note, status.Words);
        var name = pen.Width(fonts.Strong, row.Name) + 8 + statusWidth <= room ? row.Name
            : pen.Fit(fonts.Strong, row.First, Math.Max(room - statusWidth - 8, room * 0.4f));
        var next = pen.Stand(fonts.Strong, shape.Name, foot, Theme.Text, name) + 8;
        pen.Stand(fonts.Note, next, foot, ink, pen.Fit(fonts.Note, status.Ways, end - next));
        if (row.Plot is not { } plot)
        {
            pen.Write(fonts.Note, shape.Name, top + 21, 18.9f, Theme.Muted, pen.Fit(fonts.Note, HuntWords.NoPlot(row, cell.Group.Goal is not null), room));
            return false;
        }

        var on = DrawHuntAddress(plot, pen, fonts.Note, shape.Name, top + 21, 18.9f, end, out next, shortForm: true);
        var size = plot.Size is { } s ? row.Suggested ? s.ToString().ToLowerInvariant() : s.ToString() : null;
        var dueWords = after && acts && row.Step == HuntStep.NotWon ? HuntWords.ToDoShort(row, TimeZoneInfo.Local) : string.Empty;
        string[] about = size is null ? row.News switch
            {
                PlotNews.Awaited => [", waiting for PaissaDB", ", waiting"],
                PlotNews.NotWatched => [$", {row.World} isn't watched", ", not watched"],
                _ => [", not for sale now", ", gone"],
            }
            : dueWords.Length > 0 ? [", " + char.ToLowerInvariant(dueWords[0]) + dueWords[1..], string.Empty]
            : [$", {size}, {Gil.Short(plot.Price)}", ", " + size, string.Empty];
        var words = about.FirstOrDefault(a => next + pen.Width(fonts.Note, a) <= end, about[^1]);
        pen.Write(fonts.Note, next, top + 21, 18.9f, HuntAbout(plot, row).Ink, pen.Fit(fonts.Note, words, end - next));
        return on;
    }

    // The whole name where it fits, otherwise the first one.
    private static string HuntName(Lettering pen, IFontHandle font, HuntRow row, float room) =>
        pen.Width(font, row.Name) <= room ? row.Name : pen.Fit(font, row.First, room);

    /// <summary>Gets the words about the size and price of a character's plot, such as "Medium, 16M", "Best small plot left, 3.2M" or "Favourite small plot, 3.2M".</summary>
    private static (string Words, Vector4 Ink) HuntAbout(HuntPlot plot, HuntRow row, bool brief = false)
    {
        if (plot.Size is not { } size)
        {
            return HuntWords.Unknown(row.News, row.World) is { } why ? (why, Theme.Muted) : ("Not for sale", Theme.Attention);
        }

        var price = plot.Price > 0 ? $", {Gil.Short(plot.Price)}" : string.Empty;
        var small = size.ToString().ToLowerInvariant();
        return (!row.Suggested || brief ? size + price : row.Favourite ? $"Favourite {small} plot{price}" : $"Best {small} plot left{price}", Theme.Muted);
    }

    /// <summary>Writes a plot's address, shorter when there's little room. A click copies it. Returns whether the pointer is on it.</summary>
    private static bool DrawHuntAddress(HuntPlot plot, Lettering pen, IFontHandle font, float x, float top, float line, float end, out float after, bool shortForm = false)
    {
        var words = pen.FitAddress(font, plot.District, plot.Ward, plot.Number, end - x, shortForm);
        var strong = font == Theme.Fonts.Strong;
        var (from, to) = (pen.At(x, top), pen.At(x + pen.Width(font, words), top + line));
        var hovered = HuntHovered(from, to);
        after = pen.Write(font, x, top, line, strong || hovered ? Theme.Text : Theme.Muted, words);
        if (!hovered)
        {
            return false;
        }

        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        CopyTip(plot.District, plot.Ward, plot.Number, words);
        if (RowClick())
        {
            CopyAddress(plot.District, plot.Ward, plot.Number);
        }

        return true;
    }

    /// <summary>Gets what can be done about a character, the main thing first.</summary>
    /// <param name="cell">The character.</param>
    /// <param name="two">Whether there's room for a second button.</param>
    /// <param name="tight">Whether there's only room for a word or two.</param>
    private List<HuntDeed> HuntDeedsOf(HuntCell cell, bool two, bool tight)
    {
        var row = cell.Row!;
        void Open() => ImGui.OpenPopup($"##hunt-pick-{row.CharacterId}");
        void Say(EntryOutcome outcome)
        {
            plugin.Store.Entries.SetOutcome(row.Entry!.Id, outcome);
            HuntChanged();
        }

        if (HuntWords.Settled(row.Step) is { } settled)
        {
            return [new(HuntDeedKind.Done, "settled", settled.Words, settled.Brief, Tip: settled.About, Tone: settled.Tone)];
        }

        List<HuntDeed> deeds = row.Step switch
        {
            HuntStep.NoPlot when row.Plot?.Live is { } live =>
            [
                new(HuntDeedKind.Use, "use", "Use this plot", "Use it", () => ChooseHuntPlot(cell.Group.Goal, row.CharacterId, live), Tip: $"Enter here with {row.First}"),
                new(HuntDeedKind.Button, "choose", "Choose", Do: Open),
            ],
            HuntStep.NoPlot when row.News == PlotNews.NotWatched => [new(HuntDeedKind.Button, "add-world", "Add a world", "Add", plugin.OpenWorldSettings)],
            HuntStep.NoPlot => [new(HuntDeedKind.Button, "choose", "Choose", Do: Open)],
            HuntStep.ToEnter when row is { Plot.Live: null, News: PlotNews.Known } => [new(HuntDeedKind.Button, "choose", "Choose another", "Choose", Open)],
            HuntStep.ToEnter when row.Playing && row.Plot is { } plot =>
            [
                new(HuntDeedKind.Travel, "travel", "Travel", Place: new TravelPlace(plot.World, plot.District, plot.Ward, plot.Number), Tip: "Travel to the plot and enter at its placard"),
                new(HuntDeedKind.Button, "change", "Change", Do: Open),
            ],
            HuntStep.ToEnter => [new(HuntDeedKind.Words, "log-in", $"Log in as {row.First} to enter", "Log in", Tip: $"Log in as {row.Name} to enter for this plot.")],
            HuntStep.Won or HuntStep.NotWon or HuntStep.ToCheck => AtPlacard(),
            HuntStep.ToRecord or HuntStep.ClaimOver when tight => [new(HuntDeedKind.Button, "say", "Say how", Do: () => ImGui.OpenPopup($"##entry-menu-{row.Entry!.Id}"))],
            HuntStep.ToRecord => [new(HuntDeedKind.Button, "won", "Won", Do: () => Say(EntryOutcome.Won)), new(HuntDeedKind.Button, "not-won", "Not won", Do: () => Say(EntryOutcome.Lost))],
            HuntStep.ClaimOver => [new(HuntDeedKind.Button, "claimed", "Claimed", Do: () => Say(EntryOutcome.Claimed)), new(HuntDeedKind.Button, "not-claimed", "Not claimed", Do: () => Say(EntryOutcome.Forfeited))],
            _ => [],
        };
        return two || deeds.Count < 2 || row.Step is HuntStep.ToRecord or HuntStep.ClaimOver ? deeds : [deeds[0]];

        // Only the character who entered can do anything at the placard.
        List<HuntDeed> AtPlacard() => Trip.For(row.Entry!) is not { } trip ? []
            : trip.Suits(LoggedInCharacter)
                ? [new(HuntDeedKind.Travel, "travel", row.Step == HuntStep.Won ? "Travel to claim" : "Travel", "Travel", Place: trip.Place, Tip: PlotTip)]
                : [new(HuntDeedKind.Words, "log-in", LogInNote(trip, brief: false), LogInNote(trip, brief: true), Tip: $"{LogInNote(trip, brief: false)}. {trip.Why}")];
    }

    /// <summary>Draws what can be done about a character on one line, and returns its other end.</summary>
    /// <param name="pen">What to write with.</param>
    /// <param name="deeds">What can be done, the main thing first.</param>
    /// <param name="x">Where they start, or end.</param>
    /// <param name="middle">The middle of the line.</param>
    /// <param name="tall">The buttons' height.</param>
    /// <param name="align">Which end <paramref name="x"/> is.</param>
    /// <param name="cell">The character, or the goal when nobody enters for it.</param>
    /// <param name="room">How much room there is. Where the words don't fit, the brief ones take their place.</param>
    private float DrawHuntDeeds(Lettering pen, List<HuntDeed> deeds, float x, float middle, float tall, HuntAlign align, HuntCell cell, float room)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (gap, mark, gapInMark, strong) = tall > 30 ? (10, 16, 7, fonts.Strong) : (8, 14, 6, fonts.NoteStrong);
        using var shape = new Widgets.Buttons(tall);
        float WidthOf(HuntDeed deed) => deed.Kind switch
        {
            HuntDeedKind.Travel => Widgets.TravelButtonWidth(TravelIcon, deed.Text) / scale,
            HuntDeedKind.Done => mark + gapInMark + pen.Width(strong, deed.Text),
            HuntDeedKind.Words => pen.Width(fonts.Note, deed.Text),
            _ => Widgets.ButtonWidth(deed.Text) / scale,
        };
        float FullWidth() => deeds.Sum(WidthOf) + (Math.Max(0, deeds.Count - 1) * gap);
        if (FullWidth() > room)
        {
            deeds = deeds.ConvertAll(d => d with { Text = d.Brief ?? d.Text });
        }

        var full = FullWidth();
        var at = align == HuntAlign.Left ? x : x - full;
        var from = at;
        var who = HuntKey(cell);
        foreach (var deed in deeds)
        {
            var wide = WidthOf(deed);
            var tip = deed.Tip;
            ImGui.SetCursorScreenPos(pen.At(at, middle - (tall / 2)));
            switch (deed.Kind)
            {
                case HuntDeedKind.Travel:
                    // The first one is the page's main button. It says by itself what it does, and why it can't.
                    DrawTravel(deed.Place!, $"##hunt-travel-{who}", huntLed ? TravelLook.Plain : TravelLook.Filled, tip ?? PlotTip, words: deed.Text);
#if QA_BUILD
                    Qa.QaProbe.MarkItem($"hunt.{deed.Id}.{cell.Row?.First ?? cell.Group.Goal?.Name}");
#endif
                    huntLed = true;
                    tip = null;
                    break;
                case HuntDeedKind.Done or HuntDeedKind.Words:
                    if (deed.Kind == HuntDeedKind.Done)
                    {
                        Widgets.DrawIcon(FontAwesomeIcon.CheckCircle, pen.At(at + (mark / 2f), middle), mark * scale, ImGui.GetColorU32(Theme.Of(deed.Tone)));
                        pen.Write(strong, at + mark + gapInMark, middle - (tall / 2), tall, Theme.Of(deed.Tone), deed.Text);
                    }
                    else
                    {
                        pen.Write(fonts.Note, at, middle - (tall / 2), tall, Theme.Muted, deed.Text);
                    }

                    if (tip is { Length: > 0 } && HuntHovered(pen.At(at, middle - (tall / 2)), pen.At(at + wide, middle + (tall / 2))))
                    {
                        Widgets.Tooltip(tip);
                    }

                    break;
                default:
                    bool clicked;
                    using (Theme.OnButton(deed.Kind == HuntDeedKind.Use))
                    {
                        clicked = Widgets.Button($"{deed.Text}##hunt-{deed.Id}-{who}");
                    }

#if TEST_COMMANDS
                    Qa.TestHook.Press($"hunt.{deed.Id}.{cell.Row?.First ?? cell.Group.Goal?.Name}", ref clicked);
#endif
                    if (clicked)
                    {
                        deed.Do?.Invoke();
                    }

                    if (tip is not null && ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip(tip);
                    }

                    break;
            }

            at += wide + gap;
        }

        return align == HuntAlign.Left ? from + full : from;
    }

    // The columns' width in the mock-ups. A wider one keeps its words together under its island.
    private const float HuntColumn = 400;

    /// <summary>A column for every character, each under their island, below their goal's heading.</summary>
    private void DrawHuntColumns(float width, LotteryState state, DateTimeOffset now)
    {
        const float heading = 42;
        var count = huntCells.Count;

        // The only character has the page's left side when there are more plots to show beside them.
        var options = OptionsBeside.Count > 0;
        var column = options ? width * OptionsStart : width / count;
        var inset = options ? 32 : 32 + Math.Max(0, (column - HuntColumn) / 2);
        var room = options ? column - 64 : Math.Min(column, HuntColumn) - 56;
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, start);
        var line = ImGui.GetColorU32(Theme.Border);
        for (var i = 0; i < count;)
        {
            var next = i;
            while (next < count && ReferenceEquals(huntCells[next].Group, huntCells[i].Group))
            {
                next++;
            }

            DrawHuntHeading(huntCells[i], pen, (i * column) + inset, (next * column) - inset + 8, heading, state);
            if (i > 0)
            {
                draw.AddLine(pen.At(i * column, 0), pen.At(i * column, heading), line, scale);
            }

            i = next;
        }

        HuntLine(start, width, heading);
        var lines = huntCells.Max(c => HuntLinesOf(pen, c, room).Count);
        var tall = state.Phase == LotteryPhase.Entry && lines == 0 ? 194f : 155.3f + (Math.Max(2, lines) * 21);
        for (var i = 0; i < count; i++)
        {
            DrawHuntColumn(huntCells[i], start + (new Vector2(i * column, heading) * scale), column, inset, room, tall, state);
            if (i > 0)
            {
                draw.AddLine(pen.At(i * column, heading), pen.At(i * column, heading + tall), line, scale);
            }
        }

        if (options)
        {
            var goal = huntCells[0].Group.Goal;
            draw.AddLine(pen.At(column, 0), pen.At(column, heading + tall), line, scale);
            pen.Write(plugin.Fonts.Stat, column + 32, 0, heading, Theme.Text, goal is null ? BestWords : "More plots that fit");
            DrawHuntOptions(new Lettering(draw, pen.At(0, heading)), column + 32, width - 32, 0, 42, goal);
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, (heading + tall) * scale));
    }

    // What is left to do once results are out, in the place of the chance.
    private IReadOnlyList<string> HuntLinesOf(Lettering pen, HuntCell cell, float room)
    {
        var words = cell.Row is not { } row ? string.Empty : HuntWords.ToDo(row, TimeZoneInfo.Local);
        return words.Length == 0 ? [] : pen.Wrap(plugin.Fonts.Body, words, room);
    }

    /// <summary>One character's column.</summary>
    /// <param name="cell">The character.</param>
    /// <param name="corner">The column's top left corner on the screen.</param>
    /// <param name="wide">The column's width.</param>
    /// <param name="inset">Where its words start.</param>
    /// <param name="room">How much width its words have.</param>
    /// <param name="tall">The column's height.</param>
    /// <param name="state">The lottery now.</param>
    private void DrawHuntColumn(HuntCell cell, Vector2 corner, float wide, float inset, float room, float tall, LotteryState state)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var end = corner + (new Vector2(wide, tall) * scale);
        var pen = new Lettering(draw, corner + new Vector2(inset * scale, 0));
        var middle = tall - 15 - 18;
        if (cell.Row is not { } row)
        {
            var (words, some) = NobodyFor(cell.Group);
            pen.Write(fonts.Body, 0, 13, 26.4f, Theme.Muted, pen.Fit(fonts.Body, words, room));
            DrawHuntDeeds(pen, some, 0, middle, 36, HuntAlign.Left, cell, room);
            return;
        }

        var hovered = HuntHovered(corner, end);
        if (hovered)
        {
            draw.AddRectFilled(corner, end, ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface, 0.45f)));
        }

        var focused = row.Entry is { } entry ? BeginFocus(NavTarget.EntryKey(entry.Id)) : null;
        var status = HuntWords.Status(row);
        var foot = 13 + pen.Foot(fonts.Heading, 26.4f);
        var name = HuntName(pen, fonts.Heading, row, room - 9 - pen.Width(fonts.Note, status.Words));
        var after = pen.Stand(fonts.Heading, 0, foot, Theme.Pale, name) + 9;
        pen.Stand(fonts.Note, after, foot, Theme.Quiet(status.Tone), pen.Fit(fonts.Note, status.Ways, room - after));
        var onAddress = false;
        if (row.Plot is { } plot)
        {
            onAddress = DrawHuntAddress(plot, pen, fonts.Strong, 0, 43.4f, 21, room, out _);
            var (about, ink) = HuntAbout(plot, row);
            pen.Write(fonts.Note, 0, 64.4f, 18.9f, ink, pen.Fit(fonts.Note, about, room));
            var lines = HuntLinesOf(pen, cell, room);
            for (var i = 0; i < lines.Count; i++)
            {
                pen.Write(fonts.Body, 0, 92.3f + (i * 21), 21, Theme.Text, lines[i]);
            }

            if (row.Step is HuntStep.NoPlot or HuntStep.ToEnter or HuntStep.Entered)
            {
                var read = huntReads.GetValueOrDefault(row.CharacterId);
                var x = DrawHuntChance(pen, fonts.Title, 0, 91.3f, 42, read, HuntAlign.Left) + 13;
                pen.Write(fonts.Note, x, 93.4f, 18.9f, Theme.Muted, "chance to win");
                if (read is { Age.Count: 0 })
                {
                    pen.Write(fonts.Note, x, 112.3f, 18.9f, Theme.Quiet(read.CountTone), pen.Fit(fonts.Note, read.Count, room - x));
                }
                else if (read is not null)
                {
                    x = pen.Write(fonts.Note, x, 112.3f, 18.9f, Theme.Quiet(read.CountTone), read.Count + ", ");
                    pen.Write(fonts.Note, x, 112.3f, 18.9f, Theme.Quiet(read.AgeTone), pen.Fit(fonts.Note, read.Age, room - x));
                }
            }
        }
        else
        {
            var y = 43.4f;
            foreach (var part in pen.Wrap(fonts.Body, HuntWords.NoPlotYet(row, cell.Group.Goal is not null), room))
            {
                pen.Write(fonts.Body, 0, y, 21, Theme.Muted, part);
                y += 21;
            }
        }

        DrawHuntDeeds(pen, HuntDeedsOf(cell, two: true, tight: false), 0, middle, 36, HuntAlign.Left, cell, room);
        HuntClicks(cell, hovered && !onAddress, state);
        if (focused is not null)
        {
            ImGui.SetCursorScreenPos(new Vector2(corner.X, end.Y - (8 * scale)));
            EndFocus((corner + (new Vector2(8, 8) * scale), (wide - 16) * scale));
        }
    }
}
