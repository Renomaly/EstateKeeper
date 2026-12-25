using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Windows;

/// <summary>
/// Importing a Re:MakePlace layout, and keeping its interior and exterior as separate projects (Renomaly approved
/// Option A of estatekeeper/interior-exterior/interior-exterior-concept.png, 2026-12-22). A layout with both asks what
/// to bring in; other layouts import straight away. A project's menu splits projects that hold both.
/// </summary>
internal sealed partial class MainWindow
{
    private const string LayoutImportPopup = "Import layout##layout-import";

    // The layout waiting for the player to say what to bring in, and the home it was asked for from.
    private (string Path, int Interior, int Exterior, Guid? Into)? layoutImport;

    // What's picked in the import window. It's only remembered for next time once the player imports.
    private LayoutImportChoice layoutImportChoice;

    // How the last import or update of a layout went, and the page that says it: the next one that's drawn while it's null.
    private (string Words, (MainTab Tab, Guid Of)? Page)? importNote;

    /// <summary>What one side of a layout file holds.</summary>
    /// <param name="Lines">Its furnishings and dyes.</param>
    /// <param name="LeftOut">The names of what EstateKeeper doesn't know.</param>
    /// <param name="Fixtures">The walls, floors and other fixtures in the file that aren't imported.</param>
    /// <param name="DyeCount">How many dyes it takes.</param>
    /// <param name="Dyed">Which furnishings take which colour.</param>
    /// <param name="Plan">What goes where.</param>
    private sealed record LayoutFile(List<LayoutLine> Lines, List<string> LeftOut, int DyeCount, List<DyedPiece> Dyed, LayoutPlan Plan, HashSet<uint> Fixtures, DateTimeOffset SavedAt);

    /// <summary>Imports a layout, after asking which side of it when it has both.</summary>
    /// <param name="path">The file.</param>
    /// <param name="into">The home whose page asked for it, or null.</param>
    private void StartImport(string path, Guid? into)
    {
        try
        {
            var lines = ReadLayout(path, includeFixtures: false).Lines;
            int Pieces(bool outdoor) => lines.Where(l => l.Outdoor == outdoor && plugin.Furniture.TakesSlot(l.ItemId)).Sum(l => l.Count);
            var (interior, exterior) = (Pieces(false), Pieces(true));
            if (interior > 0 && exterior > 0)
            {
                layoutImport = (path, interior, exterior, into);
                layoutImportChoice = plugin.Configuration.DecorImportChoice;
                return;
            }
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            SayImported(e is FormatException ? e.Message : "Couldn't read that file.");
            return;
        }

        ImportLayout(path, LayoutImportChoice.Together, into);
    }

    private void DrawImportModal()
    {
        if (layoutImport is not { } pending)
        {
            return;
        }

        if (!ImGui.IsPopupOpen(LayoutImportPopup))
        {
            ImGui.OpenPopup(LayoutImportPopup);
        }

        var open = true;
        using var question = Question.Ask(LayoutImportPopup, $"Import {Path.GetFileNameWithoutExtension(pending.Path)}", 460, ref open);
        if (!question)
        {
            if (!open)
            {
                layoutImport = null;
            }

            return;
        }

        Question.Tell("This layout has furnishings for inside and for the yard.");
        ImGuiHelpers.ScaledDummy(4f);

        var config = plugin.Configuration;
        void Option(LayoutImportChoice choice, string label, string count)
        {
            if (Widgets.Radio(label, layoutImportChoice == choice))
            {
                layoutImportChoice = choice;
            }

            Widgets.SameLineRight(ImGui.CalcTextSize(count).X);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Faint, count);
        }

        Option(LayoutImportChoice.Together, "One project with everything", $"{pending.Interior + pending.Exterior:N0} furnishings");
        Option(LayoutImportChoice.Separate, "Two projects, interior and exterior", $"{pending.Interior:N0} + {pending.Exterior:N0}");
        Option(LayoutImportChoice.Interior, "Interior only", $"{pending.Interior:N0} furnishings");
        Option(LayoutImportChoice.Exterior, "Exterior only", $"{pending.Exterior:N0} furnishings");

        // The projects count these too, so their totals are higher than the figures above (in-game check, 2026-12-22).
        Question.Explain(config.DecorImportFixtures ? "Plus the dyes and exterior fixtures they use." : "Plus the dyes they use.");
        if (Question.Answers(("Cancel", Answer.Plain), ("Import", Answer.Next)) is not { } answer)
        {
            return;
        }

        if (answer == 1)
        {
            config.DecorImportChoice = layoutImportChoice;
            plugin.SaveConfiguration();
            ImportLayout(pending.Path, layoutImportChoice, pending.Into);
        }

        layoutImport = null;
        ImGui.CloseCurrentPopup();
    }

    private void ImportLayout(string path, LayoutImportChoice choice, Guid? into)
    {
        try
        {
            var withFixtures = plugin.Configuration.DecorImportFixtures;
            var sides = LayoutSides.Of(choice);

            // Read every side before adding anything, so a file that can't be read never leaves half an import.
            var parts = sides.Select(side => (Side: side, Layout: ReadLayout(path, withFixtures, side))).ToList();
            var data = plugin.Store.Data;
            var name = LayoutSides.FreeName(
                Path.GetFileNameWithoutExtension(path),
                parts.Count > 1 ? sides : [LayoutSide.Both],
                data.DecorProjects.Where(p => !p.IsShoppingList));

            // Imported from a home's page, or while standing in one of your homes: the design is for it (approved mock-up,
            // 2026-12-21).
            var asked = into is { } id ? plugin.Store.Estates.Find(id) : null;
            var linked = asked ?? HomeStandingIn();
            var made = new List<DecorProject>();
            var items = 0;
            foreach (var (side, layout) in parts)
            {
                var project = new DecorProject
                {
                    Name = parts.Count > 1 ? LayoutSides.NameOf(name, side) : name,
                    Source = DecorSource.ReMakePlace,
                    FileName = Path.GetFileName(path),
                    FilePath = path,
                    LayoutSavedAt = layout.SavedAt,
                    IncludeFixtures = withFixtures,
                    Side = side,
                    DyedPieces = layout.Dyed.Count > 0 ? layout.Dyed : null,
                    EstateId = linked?.Id,
                    CreatedAt = DateTimeOffset.UtcNow,
                };

                // A new project no longer joins the first housing goal by itself: the player links it from the Planner.
                // Adding is an update of an empty project, so both paths fold repeated items the same way.
                var update = LayoutUpdate.Compare(data.Wishlist, project.Id, layout.Lines);
                if (update.Added.Count == 0)
                {
                    continue;
                }

                update.Apply(data.Wishlist, project, data.DecorReservations);
                layout.Plan.NoteOn(project, data.Wishlist);
                items += update.Added.Count;
                made.Add(project);
            }

            if (made.Count == 0)
            {
                SayImported("That layout has no furnishings EstateKeeper recognises.");
                return;
            }

            data.DecorProjects.InsertRange(0, made);
            OpenProjectPage(made[0].Id);
            plugin.Store.Save();
            var dyes = parts.Sum(p => p.Layout.DyeCount);
            var leftOut = parts.SelectMany(p => p.Layout.LeftOut).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var two = made.Count > 1 ? " into two projects" : string.Empty;
            var linkNote = linked is null || asked is not null ? string.Empty : $" It's for {(linked.Nickname.Length > 0 ? linked.Nickname : HomeKind(linked))} because you're inside it. The menu under the project's name can change that.";
            SayImported($"Imported {items} items{two}{DyeNote(dyes)}.{linkNote}{LeftOutNote(leftOut)}", (MainTab.Decorate, made[0].Id));
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            SayImported(e is FormatException ? e.Message : "Couldn't read that file.");
        }
    }

    // Says how an import went, on a page that's about to open or on the one that's open.
    private void SayImported(string words, (MainTab Tab, Guid Of)? page = null) => importNote = (words, page);

    /// <summary>
    /// How the last import went, over the page until it's closed. Another page isn't what it's about, so opening one closes
    /// it too (DalamudQA on PR 126, 2026-12-24).
    /// </summary>
    /// <param name="page">The page that is drawn.</param>
    private void DrawImportNote((MainTab Tab, Guid Of) page)
    {
        if (importNote is not { Words: var message } note)
        {
            return;
        }

        importNote = note.Page is { } its && its != page ? null : (message, page);
        if (importNote is null)
        {
            return;
        }

        const float Side = 14, Line = 21;
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var close = ImGui.GetFrameHeight() / scale;
        var draw = ImGui.GetWindowDrawList();
        var pen = new Lettering(draw, start);
        var lines = pen.Wrap(plugin.Fonts.Body, message, width - (Side * 2) - close - 8).ToList();
        var tall = Math.Max(close, lines.Count * Line) + 16;
        draw.AddRectFilled(start, pen.At(width, tall), ImGui.GetColorU32(Theme.Surface), 12 * scale);
        for (var i = 0; i < lines.Count; i++)
        {
            pen.Write(plugin.Fonts.Body, Side, ((tall - (lines.Count * Line)) / 2) + (i * Line), Line, Theme.Text, lines[i]);
        }

        ImGui.SetCursorScreenPos(pen.At(width - close - 6, 8));
        if (Widgets.IconButton("##import-note-close", FontAwesomeIcon.Times))
        {
            importNote = null;
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, (tall + 12) * scale));
    }

    private bool IsDye(uint itemId) => plugin.Furniture.Find(itemId)?.Category == FurnitureCatalog.DyeCategory;

    /// <summary>"Split interior and exterior" in the project menu, only for a project with both. Returns whether it shows.</summary>
    private bool DrawSplitItem(DecorProject project)
    {
        var data = plugin.Store.Data;
        if (!LayoutSides.CanSplit(project, data.Wishlist, IsDye))
        {
            return false;
        }

        // A run credits what it buys to the project it started from, so its list stays put until the run is settled.
        var busy = plugin.Shopping.Running || data.ActiveRun is { Blocked: true };
        using (ImRaii.Disabled(busy))
        {
            if (ProjectLine("Split interior and exterior"))
            {
                SplitProject(project);
                ImGui.CloseCurrentPopup();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(busy
                ? "Finish the shopping run first."
                : "Moves the yard's furnishings to a project of their own. Prices, owned counts, the home and the goal stay.");
        }

        return true;
    }

    private void SplitProject(DecorProject project)
    {
        var data = plugin.Store.Data;
        var name = project.Name;

        // A project keeps one count per dye, so its file says how many are for the yard.
        var yardDyes = new Dictionary<uint, int>();
        var sorted = false;
        if (project.FilePath is { Length: > 0 } path && File.Exists(path))
        {
            try
            {
                yardDyes = ReadLayout(path, false, LayoutSide.Exterior).Lines
                    .Where(l => IsDye(l.ItemId))
                    .GroupBy(l => l.ItemId)
                    .ToDictionary(g => g.Key, g => g.Sum(l => l.Count));
                sorted = true;
            }
            catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
            {
                // Without the file, the dyes stay with the interior and the message says so.
            }
        }

        var hasDyes = data.Wishlist.Any(w => w.ProjectId == project.Id && IsDye(w.ItemId));
        LayoutSides.Split(data.DecorProjects, data.Wishlist, data.DecorReservations, project, IsDye, yardDyes);
        plugin.Store.Save();
        plugin.Planner.Invalidate();
        plugin.Plans.Invalidate();
        var dyeNote = !hasDyes || sorted ? string.Empty
            : project.Source == DecorSource.ReMakePlace ? " Its dyes stayed with the interior; Update from file on each project sorts them."
            : " Its dyes stayed with the interior.";
        SayImported($"Split {name} into an interior and an exterior project.{dyeNote}");
    }
}
