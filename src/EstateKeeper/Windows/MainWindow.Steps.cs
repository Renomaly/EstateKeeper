using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// How far a project is (Renomaly approved the Daylight mock-ups, 2026-12-23): a bar in five colours, and under it the five
/// steps its pieces can be at. They open in any order, and one without pieces isn't shown.
/// </summary>
internal sealed partial class MainWindow
{
    private static Vector4 StepInk(ProjectStep step) => step switch
    {
        ProjectStep.Review => Theme.Caution,
        ProjectStep.Acquire => Theme.Plain,
        ProjectStep.Retrieve => Theme.Of(Meanings.Away),
        ProjectStep.Ready => Theme.Of(Meanings.Here),
        _ => Theme.Good,
    };

    /// <summary>A step on the page: its number, its name and a few words about it.</summary>
    private sealed record StepCell(ProjectStep Step, string Number, string Name, string Note)
    {
        /// <summary>Gets or sets how wide it is.</summary>
        public float Width { get; set; }
    }

    /// <summary>Draws the bar and the steps over the page's full width, and leaves the cursor under them.</summary>
    /// <param name="home">The project's home, or null.</param>
    /// <param name="project">The project, or null for the furnishings that aren't in one.</param>
    /// <param name="items">Its furnishings.</param>
    /// <param name="pieces">How many pieces are at each step.</param>
    /// <param name="open">The step that is open.</param>
    /// <param name="held">A step that shows without pieces too, or null.</param>
    /// <returns>The step the player wants.</returns>
    private ProjectStep DrawSteps(Estate? home, DecorProject? project, List<WishlistItem> items, ProjectBreakdown pieces, ProjectStep open, ProjectStep? held)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var small = SmallPage;
        var display = Theme.Display;
        var big = display == DisplayOption.Immersive && !small;
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        var shown = ProjectSteps.Shown(pieces, home is not null, held);
        var bar = big ? 10f : 7f;
        DrawStepsBar(pen, [.. shown.Where(s => pieces.At(s) > 0).Select(s => (pieces.At(s), StepInk(s)))], width, bar);

        // The names in full, then shorter, then under the numbers, whichever is the first that fits.
        var number = big ? fonts.Number : display == DisplayOption.Minimal ? fonts.Heading : fonts.Hero;
        string NoteOn(ProjectStep step) => ProjectSteps.Note(step, pieces, step == ProjectStep.Retrieve ? HoldersOf(project, items) : [], home is not null);
        List<StepCell> Cells(bool brief) =>
            [.. shown.Select(s => new StepCell(s, Figure(pieces.At(s)), ProjectSteps.Name(s, brief), big ? NoteOn(s) : string.Empty))];
        var cells = Cells(brief: small);
        var gap = small ? 8f : 22f;
        float Room(List<StepCell> all)
        {
            all.ForEach(c => c.Width = pen.Width(number, c.Number) + 8 + pen.Width(fonts.Strong, c.Name));
            return all.Sum(c => c.Width) + (gap * (all.Count - 1));
        }

        var stacked = small || (Room(cells) > width && Room(cells = Cells(brief: true)) > width);
        if (stacked)
        {
            (number, gap) = (display == DisplayOption.Immersive ? fonts.Hero : fonts.Heading, 8);
            cells.ForEach(c => c.Width = Math.Max(pen.Width(number, c.Number), pen.Width(fonts.NoteStrong, c.Name)));
        }

        // A wide page has a few words under each. The steps stand closer for them, and they're shortened where that isn't
        // enough.
        var noted = big && !stacked;
        if (noted)
        {
            gap = 12;
            var free = Math.Max(0, width - cells.Sum(c => c.Width) - (gap * (cells.Count - 1)));
            foreach (var cell in cells.OrderBy(c => pen.Width(fonts.Note, c.Note) - c.Width))
            {
                var more = Math.Clamp(pen.Width(fonts.Note, cell.Note) - cell.Width, 0, free);
                cell.Width += more;
                free -= more;
            }
        }

        var letters = Theme.Fonts.SizeOf(number);
        var line = stacked ? 3f : display == DisplayOption.Minimal ? 3f : 4f;
        var top = bar + (big ? 11 : 8);
        var foot = top + pen.Foot(number, letters);
        var under = stacked ? letters + 2 + 18.9f + 6 : letters + (noted ? 2 + 18.9f : 0) + (display == DisplayOption.Minimal ? 5 : 8);
        var rule = top + under + line - 1;
        Widgets.Rule(pen.At(0, rule), width * scale);
        var between = cells.Count > 2 ? Math.Max(gap, (width - cells.Sum(c => c.Width)) / (cells.Count - 1)) : gap;
        var x = 0f;
        foreach (var cell in cells)
        {
            var chosen = cell.Step == open;
            ImGui.SetCursorScreenPos(pen.At(x, top));
            var clicked = ImGui.InvisibleButton($"##step-{cell.Step}", new Vector2(cell.Width, under + line) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"steps.{ProjectSteps.Name(cell.Step)}", ref clicked, chosen);
#endif
            var hovered = ImGui.IsItemHovered();
            Widgets.Outline(pen.At(x - 4, top - 3), pen.At(x + cell.Width + 4, top + under), 6 * scale);
            var ink = StepInk(cell.Step);
            if (stacked)
            {
                pen.Stand(number, x, foot, ink, cell.Number);
                pen.Write(fonts.NoteStrong, x, top + letters + 2, 18.9f, Theme.Text, cell.Name);
            }
            else
            {
                pen.Stand(fonts.Strong, pen.Stand(number, x, foot, ink, cell.Number) + 8, foot, Theme.Text, cell.Name);
            }

            var note = noted ? pen.Fit(fonts.Note, cell.Note, cell.Width) : string.Empty;
            if (noted)
            {
                pen.Write(fonts.Note, x, top + letters + 2, 18.9f, Theme.Muted, note);
            }

            if (chosen || hovered)
            {
                ImGui.GetWindowDrawList().AddRectFilled(pen.At(x, top + under), pen.At(x + cell.Width, top + under + line), ImGui.GetColorU32(chosen ? Theme.Plain : Theme.Middle));
            }

            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (!noted || note != cell.Note)
                {
                    Widgets.Tooltip(noted ? cell.Note : $"{ProjectSteps.Name(cell.Step)}: {NoteOn(cell.Step)}");
                }
            }

            if (clicked && !chosen)
            {
                open = cell.Step;
                LeaveRow();
            }

            x += cell.Width + between;
        }

        ImGui.SetCursorScreenPos(pen.At(0, rule + 1 + (big ? 11 : 9)));
        return open;
    }

    /// <summary>The pieces of a project as a bar, each step's part in its colour. A small part still shows as a dot.</summary>
    private static void DrawStepsBar(Lettering pen, List<(int Pieces, Vector4 Ink)> parts, float width, float tall)
    {
        const float Gap = 3;
        var draw = ImGui.GetWindowDrawList();
        var whole = parts.Sum(p => p.Pieces);
        var room = width - (Gap * (parts.Count - 1));
        var least = Math.Min(tall, room / parts.Count);

        // The widest part gives the small ones their room.
        var wide = parts.Select(p => Math.Max(least, room * p.Pieces / whole)).ToArray();
        wide[Array.IndexOf(wide, wide.Max())] -= wide.Sum() - room;
        var x = 0f;
        for (var i = 0; i < parts.Count; i++)
        {
            var corners = (i == 0, i == parts.Count - 1) switch
            {
                (true, true) => ImDrawFlags.RoundCornersAll,
                (true, _) => ImDrawFlags.RoundCornersLeft,
                (_, true) => ImDrawFlags.RoundCornersRight,
                _ => ImDrawFlags.RoundCornersNone,
            };
            draw.AddRectFilled(pen.At(x, 0), pen.At(x + wide[i], tall), ImGui.GetColorU32(parts[i].Ink), tall / 2 * ImGuiHelpers.GlobalScale, corners);
            x += wide[i] + Gap;
        }
    }

    /// <summary>Names the retainers and storerooms a project's pieces have to be taken out of, the one with the most first.</summary>
    private List<string> HoldersOf(DecorProject? project, List<WishlistItem> items) =>
        [.. PiecesOf(project, items).From.Select(p => p.Stock.Place == StockPlace.Retainer ? p.Stock.Label : "storeroom").Distinct()];
}
