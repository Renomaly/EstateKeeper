using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// A project's layout as a floor plan on paper, with the furnishings of the open floor under or beside it. It opens from
/// "Open the layout" and "See the layout" (Renomaly approved both with the Homes mock-ups, 2026-12-23). What's in the bags
/// has its picture on the plan, and every other piece is a dot.
/// </summary>
internal sealed partial class MainWindow
{
    // The furnishings of the project whose layout is open, worked out twice a second as those of the page are.
    private (long At, long Plans, Guid Project, Dictionary<uint, FurnishingRow> Rows)? layoutRows;

    // The floor the player was on when it was last looked at: the plan follows them to another one.
    private HouseFloor? layoutStoodOn;

    /// <summary>Gets the window that shows a project's layout.</summary>
    public LayoutWindow Layout { get; }

    /// <summary>A furnishing on the open floor.</summary>
    /// <param name="Item">Its item id.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Icon">Its picture.</param>
    /// <param name="Pieces">How many of it go on the floor.</param>
    /// <param name="Row">What the player has of it, or null when the project doesn't use it.</param>
    private sealed record LayoutPiece(uint Item, string Name, uint Icon, int Pieces, FurnishingRow? Row)
    {
        /// <summary>Gets whether some of it are ready to place.</summary>
        public bool Ready => Row?.Have.At(ProjectStep.Ready) > 0;
    }

    /// <summary>Opens a project's layout.</summary>
    /// <param name="project">The project.</param>
    /// <param name="item">A furnishing to point out, or null.</param>
    /// <param name="beside">The window it's opened from, or null for this one.</param>
    private void OpenLayout(DecorProject project, uint? item, (Vector2 At, Vector2 Size)? beside = null)
    {
        if (plugin.Layouts.Of(project) is not { } layout)
        {
            return;
        }

        layoutStoodOn = StandsOn(project, layout.Plan)?.Floor;
        var part = item is { } wanted ? FloorPlan.PartWith(layout.Plan, wanted) : null;
        part ??= FloorPlan.OpensOn(layout.Plan, LayoutRows(project).Where(r => r.Value.Have.At(ProjectStep.Ready) > 0).Select(r => r.Key).ToHashSet(), layoutStoodOn);
        Layout.Open(project.Id, item ?? 0, part.Value.Floor, beside ?? Bounds);
    }

    private Palette LayoutColours(Guid project) =>
        !plugin.Configuration.ColoursFollowHome ? Palette.Mist
        : plugin.Store.Data.DecorProjects.Find(p => p.Id == project) is { } open && HomeOf(open) is { } home ? Palette.For(home.District) : Palette.Project;

    private void DrawLayoutWindow(LayoutWindow window)
    {
        const float Beside = 640, List = 250;
        if (plugin.Store.Data.DecorProjects.Find(p => p.Id == window.Project) is not { } project)
        {
            window.IsOpen = false;
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var layout = plugin.Layouts.Of(project);
        var parts = layout is { } known ? FloorPlan.Parts(known.Plan) : [];
        var line = string.Join(", ", new[] { ProjectText.For(project.MadeFor), project.FileName }.Where(w => w is { Length: > 0 })!);
        if (WindowHeader.DrawSea("layout", project.Name, Capitalised(line), [WindowHeader.Close]) is not null)
        {
            window.IsOpen = false;
        }

        var frame = WindowFrame.Of("layout");
        var (pad, top) = (frame.Pad.X, ImGui.GetCursorPosY() + (frame.Pad.Y * scale));
        var (width, height) = ((ImGui.GetWindowWidth() / scale) - (2 * pad), (ImGui.GetWindowHeight() - top) / scale);
        ImGui.SetCursorPos(new Vector2(pad * scale, top));
        if (layout is not { } read)
        {
            ImGui.PushTextWrapPos(ImGui.GetWindowWidth() - (pad * scale));
            ImGui.TextColored(Theme.Muted, $"EstateKeeper can't read {project.FileName ?? "the layout's file"} anymore. If you moved it, choose \"Update from file…\" in the project's menu and pick it again.");
            ImGui.PopTextWrapPos();
            return;
        }

        FollowPlayer(window, project, read.Plan, parts);
        var open = Math.Max(0, parts.ToList().FindIndex(p => p.Floor == window.Floor));
        if (parts.Count > 1)
        {
            if (Widgets.UnderlineTabs("layout-floors", [.. parts.Select(p => p.Name)], ref open, [.. parts.Select(p => Figure(p.Pieces))], between: 18))
            {
                window.Floor = parts[open].Floor;
            }

            // The tabs end with the gap between two lines, and the plan stands a little further from them.
            ImGui.SetCursorPos(new Vector2(pad * scale, ImGui.GetCursorPosY() + (4 * scale)));
        }

        // The list stands beside the plan where there's room, and keeps at least a few rows under it otherwise.
        var floor = parts[open].Floor;
        var pieces = LayoutPieces(project, read.Plan, floor);
        var at = ImGui.GetCursorScreenPos();
        var left = height - ((at.Y - ImGui.GetWindowPos().Y - top) / scale);
        var beside = width >= Beside;
        var size = beside ? new Vector2(width - List - 22, left - frame.Pad.Y) : new Vector2(width, Math.Clamp(width * 0.86f, 120, Math.Max(120, left - 170)));
        var pointed = DrawFloor(window, project, read.Plan, floor, pieces, at, size);
        ImGui.SetCursorScreenPos(at + (beside ? new Vector2(size.X + 22, 0) : new Vector2(0, size.Y + 8)) * scale);
        DrawLayoutList(window, project, read.Written, pieces, pointed, beside ? List : width);
    }

    // Shows the floor the player is on once they come in or take the stairs. In between it stays on the one that's open.
    private void FollowPlayer(LayoutWindow window, DecorProject project, LayoutPlan plan, IReadOnlyList<PlanPart> parts)
    {
        var stands = StandsOn(project, plan)?.Floor;
        if (stands == layoutStoodOn)
        {
            return;
        }

        layoutStoodOn = stands;
        if (stands is not null && parts.Any(p => p.Floor == stands))
        {
            window.Floor = stands;
        }
    }

    /// <summary>Gets where the player stands in a project's home, or null while they're anywhere else.</summary>
    private (HouseFloor Floor, float East, float South)? StandsOn(DecorProject project, LayoutPlan plan) =>
        project.EstateId is { } home && HomeStandingIn()?.Id == home && Plugin.ObjectTable.LocalPlayer?.Position is { } at ? (plan.FloorAt(at.Y), at.X, at.Z) : null;

    // The furnishings of a project, by their item.
    private Dictionary<uint, FurnishingRow> LayoutRows(DecorProject project)
    {
        var (now, plans) = (Environment.TickCount64, plugin.Plans.Generation);
        if (layoutRows is not { } last || last.Project != project.Id || last.Plans != plans || now - last.At >= StockAgainMs)
        {
            var rows = new Dictionary<uint, FurnishingRow>();
            foreach (var item in plugin.Store.Data.Wishlist.Where(w => w.ProjectId == project.Id && w.ItemId != 0))
            {
                rows.TryAdd(item.ItemId, RowOf(project, item));
            }

            layoutRows = last = (now, plans, project.Id, rows);
        }

        return last.Rows;
    }

    /// <summary>Gets the furnishings that go on a floor: what's ready to place first, then the others by name.</summary>
    private List<LayoutPiece> LayoutPieces(DecorProject project, LayoutPlan plan, HouseFloor? floor)
    {
        var rows = LayoutRows(project);
        return
        [
            .. plan.Spots.Where(s => s.Floor == floor && s.ItemId != 0).GroupBy(s => s.ItemId)
                .Select(g => (g.Key, Pieces: g.Count(), Row: rows.GetValueOrDefault(g.Key), Known: plugin.Furniture.Find(g.Key)))
                .Select(p => new LayoutPiece(p.Key, p.Row?.Item.Name ?? p.Known?.Name ?? "Another piece", p.Known?.Icon ?? 0, p.Pieces, p.Row))
                .OrderByDescending(p => p.Ready).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>Draws a floor on paper. Returns the furnishing the pointer is on, or 0.</summary>
    private uint DrawFloor(LayoutWindow window, DecorProject project, LayoutPlan plan, HouseFloor? floor, List<LayoutPiece> pieces, Vector2 at, Vector2 size)
    {
        const float Line = 2;
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, at);
        var paper = Palette.Project;
        var ink = Theme.Of(paper.Panel);
        var fit = FloorPlan.Fit(plan, floor is null, size.X, size.Y);
        Vector2 On(float east, float south)
        {
            var (x, y) = fit.At(east, south);
            return pen.At(x, y);
        }

        ImGui.SetCursorScreenPos(at);
        var clicked = ImGui.InvisibleButton("##floor", size * scale);
        var hovered = ImGui.IsItemHovered();
        draw.AddRectFilled(at, at + (size * scale), ImGui.GetColorU32(Theme.Of(paper.Pale)), 14 * scale);
        draw.PushClipRect(at, at + (size * scale), true);

        // Squared paper, a line every two yalms.
        var faint = ImGui.GetColorU32(Theme.WithAlpha(Theme.Of(paper.Middle), 0.28f));
        for (var x = fit.X % (Line * fit.Yalm); x < size.X; x += Line * fit.Yalm)
        {
            draw.AddLine(pen.At(x, 0), pen.At(x, size.Y), faint, scale);
        }

        for (var y = fit.Y % (Line * fit.Yalm); y < size.Y; y += Line * fit.Yalm)
        {
            draw.AddLine(pen.At(0, y), pen.At(size.X, y), faint, scale);
        }

        // What isn't pointed out are dots, and what's ready or chosen has its picture over them.
        var spots = plan.Spots.Where(s => s.Floor == floor).ToList();
        var known = pieces.ToDictionary(p => p.Item);
        var chosen = known.ContainsKey(window.Chosen) ? window.Chosen : 0;
        var dot = Math.Clamp(fit.Yalm * 0.2f, 2.5f, 5f) * scale;
        var side = Math.Clamp(fit.Yalm * 0.95f, 14f, 26f);
        var mouse = ImGui.GetMousePos();
        var near = hovered ? spots.Select(s => (Spot: s, Far: Vector2.Distance(On(s.X, s.Y), mouse))).Where(s => s.Far <= Math.Max(dot, side / 2 * scale)).OrderBy(s => s.Far).Select(s => s.Spot).ToList() : [];
        var pointed = near.Count > 0 ? near[0].ItemId : 0;
        foreach (var spot in spots.Where(s => !Shown(s.ItemId)))
        {
            draw.AddCircleFilled(On(spot.X, spot.Y), dot, ImGui.GetColorU32(Theme.WithAlpha(ink, chosen == 0 ? 0.42f : 0.26f)));
        }

        foreach (var spot in spots.Where(s => Shown(s.ItemId)).OrderBy(s => Rank(s.ItemId)))
        {
            var big = Rank(spot.ItemId) > 0;
            var half = new Vector2((big ? Math.Max(side, 20) + 4 : side) / 2 * scale);
            var middle = On(spot.X, spot.Y);
            Widgets.PiecePicture(known[spot.ItemId].Icon, middle - half, half.X * 2);
            draw.AddRect(middle - half, middle + half, ImGui.GetColorU32(big ? ink : Theme.Of(Meanings.Here)), Math.Min(11 * scale, (4 * scale) + (half.X / 4)), ImDrawFlags.None, (big ? 2.5f : 1.5f) * scale);
        }

        if (floor is not null && StandsOn(project, plan) is { } stands && stands.Floor == floor)
        {
            var here = On(stands.East, stands.South);
            draw.AddCircleFilled(here, 7.5f * scale, ImGui.GetColorU32(Theme.Of(new Rgb(255, 255, 255))));
            draw.AddCircleFilled(here, 5.5f * scale, ImGui.GetColorU32(Theme.Of(Meanings.Here)));
            if (hovered && near.Count == 0 && Vector2.Distance(here, mouse) <= 9 * scale)
            {
                Widgets.Tooltip("You're here");
            }
        }

        draw.PopClipRect();
#if QA_BUILD
        Qa.QaProbe.MarkItem("layout.plan", $"{spots.Count} pieces");
#endif
        if (pointed != 0)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            const int Most = 6;
            var names = near.Where(s => known.ContainsKey(s.ItemId)).GroupBy(s => s.ItemId).Select(g => (known[g.Key].Name, Count: g.Count())).ToList();
            var lines = names.Take(Most).Select(n => n.Count > 1 ? $"{n.Name} ×{n.Count}" : n.Name).ToList();
            Widgets.Tooltip(string.Join('\n', names.Count > Most ? lines.Append($"and {names.Count - Most} more") : lines));
        }

        if (clicked)
        {
            (window.Chosen, window.Finds) = (pointed == chosen ? 0 : pointed, true);
        }

        return pointed;

        // A piece the pointer is on stays in front, then the chosen one.
        int Rank(uint item) => item == pointed ? 2 : item == chosen ? 1 : 0;
        bool Shown(uint item) => known.TryGetValue(item, out var piece) && (Rank(item) > 0 || (piece.Ready && chosen == 0));
    }

    /// <summary>The furnishings on the open floor. A click points one out on the plan.</summary>
    private void DrawLayoutList(LayoutWindow window, DecorProject project, DateTime written, List<LayoutPiece> pieces, uint pointed, float width)
    {
        // A name has the line to itself, so it's whole in the narrow list too.
        const float Tall = 46, Picture = 34, Name = Picture + 12, Line = 20, After = 10;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        DrawScroll("##layout-rows", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight(), () =>
        {
            foreach (var piece in pieces)
            {
                var start = ImGui.GetCursorScreenPos();
                var size = new Vector2(width, Tall) * scale;
                var chosen = piece.Item == window.Chosen;
                if (chosen && window.Finds)
                {
                    ImGui.SetScrollHereY(0.3f);
                    window.Finds = false;
                }

                var clicked = ImGui.InvisibleButton($"##{piece.Item}", size);
#if TEST_COMMANDS
                Qa.TestHook.Press($"layout.row.{piece.Name}", ref clicked, chosen);
#endif
                var hovered = ImGui.IsItemHovered();
                if (clicked)
                {
                    window.Chosen = chosen ? 0 : piece.Item;
                }

                if (!ImGui.IsRectVisible(start, start + size))
                {
                    continue;
                }

                if (chosen || hovered || piece.Item == pointed)
                {
                    Widgets.LightRow(start, start + size);
                }

                if (hovered)
                {
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                }

                Widgets.Rule(start, size.X);
                Widgets.Outline(start - new Vector2(8 * scale, 0), start + size, 10 * scale);
                var pen = new Lettering(ImGui.GetWindowDrawList(), start);
                var (words, state) = StateOf(piece);
                var amount = $"×{Figure(piece.Pieces)}";
                var name = pen.Fit(fonts.Medium, piece.Name, width - Name - After - pen.Width(fonts.Body, amount));
                Widgets.PiecePicture(piece.Icon, pen.At(0, (Tall - Picture) / 2), Picture * scale);
                var end = pen.Write(fonts.Medium, Name, 4, Line, Theme.Text, name);
                pen.Write(fonts.Body, end + After, 4, Line, Theme.Muted, amount);
                pen.Write(fonts.Note, Name, 4 + Line, 18, state, words);
                Tell(pen, Name, end, Tall, name == piece.Name ? null : piece.Name);
            }

            var changed = DateTimeOffset.UtcNow - new DateTimeOffset(written, TimeSpan.Zero);
            var foot = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
            var y = 9f;
            foreach (var line in foot.Wrap(fonts.Note, $"North is up. Drawn from {project.FileName}, changed {Core.Lottery.AlertMessages.Ago(changed)}.", width))
            {
                foot.Write(fonts.Note, 0, y, 18.9f, Theme.Muted, line);
                y += 18.9f;
            }

            ImGuiHelpers.ScaledDummy(y + 12);
        }, width * scale);
    }

    // Where most of a furnishing's pieces are on their way to the home, in the colour of that step.
    private static (string Words, Vector4 Ink) StateOf(LayoutPiece piece)
    {
        if (piece.Row is not { Have: var have })
        {
            return ("not in this project", Theme.Muted);
        }

        (ProjectStep Step, string Words)[] steps =
            [(ProjectStep.Ready, have.Typed == 0 ? "in your bags" : "ready to place"), (ProjectStep.Retrieve, "to retrieve"), (ProjectStep.Review, "to review"), (ProjectStep.Acquire, "to acquire")];
        foreach (var (step, words) in steps)
        {
            if (have.At(step) is > 0 and var some)
            {
                return ($"{some.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)} {words}", StepInk(step));
            }
        }

        return ("placed", Theme.Good);
    }
}
