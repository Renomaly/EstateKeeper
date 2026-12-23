using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Windows;

/// <summary>
/// Importing a Re:MakePlace layout, and keeping its interior and exterior as separate projects (Renomaly approved
/// Option A of estatekeeper/interior-exterior/interior-exterior-concept.png, 2026-12-22). A layout with both asks what
/// to bring in; other layouts import straight away. The project ••• menu splits projects that hold both.
/// </summary>
internal sealed partial class MainWindow
{
    private const string LayoutImportPopup = "Import layout##layout-import";

    // The layout waiting for the player to say what to bring in.
    private (string Path, int Interior, int Exterior)? layoutImport;

    // What's picked in the import window. It's only remembered for next time once the player imports.
    private LayoutImportChoice layoutImportChoice;

    // Escape, read once a frame from the game's keys.
    private bool escapeDown;
    private bool escapePressed;

    /// <summary>
    /// Escape in the import or update window closes that window only: EstateKeeper itself ignores the key while one is
    /// open, and until the key is let go (in-game check of PR 86, 2026-12-22). The key is read where Dalamud reads it for
    /// its own windows, because ImGui is only told about keys while a text box is being typed in.
    /// </summary>
    private void GuardLayoutWindows()
    {
        var down = Plugin.KeyState[VirtualKey.ESCAPE];
        escapePressed = down && !escapeDown;
        escapeDown = down;
        if (layoutImport is not null || layoutUpdate is not null)
        {
            RespectCloseHotkey = false;
        }
        else if (!down)
        {
            RespectCloseHotkey = true;
        }
    }

    /// <summary>Gets whether Escape was just pressed in the window being drawn. A press meant for the game doesn't count.</summary>
    private bool EscapePressedHere() => escapePressed && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);

    private void StartImport(string path)
    {
        try
        {
            var (lines, _, _, _) = ReadLayout(path, includeFixtures: false);
            int Pieces(bool outdoor) => lines.Where(l => l.Outdoor == outdoor && plugin.Furniture.TakesSlot(l.ItemId)).Sum(l => l.Count);
            var (interior, exterior) = (Pieces(false), Pieces(true));
            if (interior > 0 && exterior > 0)
            {
                layoutImport = (path, interior, exterior);
                layoutImportChoice = plugin.Configuration.DecorImportChoice;
                return;
            }
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            importMessage = e is FormatException ? e.Message : "Couldn't read that file.";
            return;
        }

        ImportLayout(path, LayoutImportChoice.Together);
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

        var width = 460 * ImGuiHelpers.GlobalScale;
        var open = true;
        ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0), new Vector2(width, float.MaxValue));
        using var modal = ImRaii.PopupModal(LayoutImportPopup, ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoTitleBar);
        if (!modal)
        {
            if (!open)
            {
                layoutImport = null;
            }

            return;
        }

        ImGui.PushTextWrapPos();
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, $"Import {Path.GetFileNameWithoutExtension(pending.Path)}");
        }

        ImGui.TextColored(Theme.Muted, "This layout has furnishings for inside and for the yard.");
        ImGui.PopTextWrapPos();
        ImGuiHelpers.ScaledDummy(4f);

        var config = plugin.Configuration;
        void Option(LayoutImportChoice choice, string label, string count)
        {
            if (ImGui.RadioButton(label, layoutImportChoice == choice))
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
        ImGui.TextColored(Theme.Faint, config.DecorImportFixtures ? "Plus the dyes and exterior fixtures they use." : "Plus the dyes they use.");

        ImGuiHelpers.ScaledDummy(4f);
        var style = ImGui.GetStyle();
        Widgets.SameLineRight(ImGui.CalcTextSize("Cancel").X + ImGui.CalcTextSize("Import").X + (style.FramePadding.X * 4) + style.ItemSpacing.X);
        var close = ImGui.Button("Cancel") || EscapePressedHere();
        ImGui.SameLine();
        if (Widgets.PrimaryButton("Import"))
        {
            config.DecorImportChoice = layoutImportChoice;
            plugin.SaveConfiguration();
            ImportLayout(pending.Path, layoutImportChoice);
            close = true;
        }

        if (close)
        {
            layoutImport = null;
            ImGui.CloseCurrentPopup();
        }
    }

    private void ImportLayout(string path, LayoutImportChoice choice)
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

            // Imported while standing in one of your homes: the design is for it (approved mock-up, 2026-12-21).
            var linked = HomeStandingIn();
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
                items += update.Added.Count;
                made.Add(project);
            }

            if (made.Count == 0)
            {
                importMessage = "That layout has no furnishings EstateKeeper recognises.";
                return;
            }

            data.DecorProjects.InsertRange(0, made);
            decorProject = made[0].Id;
            plugin.Configuration.DecorProjectView = 0;
            plugin.Store.Save();
            var dyes = parts.Sum(p => p.Layout.DyeCount);
            var leftOut = parts.SelectMany(p => p.Layout.LeftOut).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var into = made.Count > 1 ? " into two projects" : string.Empty;
            var linkNote = linked is null ? string.Empty : $" Linked to {HomeKind(linked)} because you're inside it; change it beside the project's name.";
            importMessage = $"Imported {items} items{into}{DyeNote(dyes)}.{linkNote}{LeftOutNote(leftOut)}";
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            importMessage = e is FormatException ? e.Message : "Couldn't read that file.";
        }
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
            if (ImGui.Selectable("Split interior and exterior"))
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
        importMessage = $"Split {name} into an interior and an exterior project.{dyeNote}";
    }
}
