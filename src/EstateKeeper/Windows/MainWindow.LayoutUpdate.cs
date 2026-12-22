using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Windows;

/// <summary>
/// Update a Re:MakePlace project from its file (Renomaly approved
/// estatekeeper/update-from-file/update-from-file-concept.png, 2026-12-21): the project ••• menu reads the file again,
/// a preview lists what's new, what changed amount and what's no longer in the design, and nothing changes until
/// "Update project". The project keeps its name, home, goal, shopping settings and choices on items still in it.
/// </summary>
internal sealed partial class MainWindow
{
    private const string LayoutUpdatePopup = "Update from file##layout-update";

    // The preview waiting to be shown or applied.
    private (Guid ProjectId, string Path, LayoutUpdate Update, List<string> LeftOut, List<DyedPiece> Dyed)? layoutUpdate;

    private void DrawUpdateFromFileItems(DecorProject project)
    {
        var path = project.FilePath;
        var known = path is { Length: > 0 } && File.Exists(path);
        if (known && ImGui.Selectable("Update from file…"))
        {
            StartLayoutUpdate(project, path!);
            ImGui.CloseCurrentPopup();
        }

        if (known)
        {
            var changed = DateTimeOffset.UtcNow - new DateTimeOffset(File.GetLastWriteTimeUtc(path!), TimeSpan.Zero);
            var note = $"{Path.GetFileName(path)} · changed {Core.Lottery.AlertMessages.Ago(changed)}";
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (10 * ImGuiHelpers.GlobalScale));
            ImGui.TextColored(Theme.Faint, note);
        }

        // Projects imported before the path was kept, or whose file moved, pick the file instead.
        if (ImGui.Selectable(known ? "Update from another file…" : "Update from file…"))
        {
            var id = project.Id;
            fileDialog.OpenFileDialog($"Update {project.Name} from a Re:MakePlace layout", "Layout files{.json},.*", (ok, picked) =>
            {
                if (ok && plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == id) is { } still)
                {
                    StartLayoutUpdate(still, picked);
                }
            });
            ImGui.CloseCurrentPopup();
        }
    }

    private void StartLayoutUpdate(DecorProject project, string path)
    {
        try
        {
            var (lines, leftOut, _, dyed) = ReadLayout(path, project.IncludeFixtures, project.Side);
            layoutUpdate = (project.Id, path, LayoutUpdate.Compare(plugin.Store.Data.Wishlist, project.Id, lines), leftOut, dyed);
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            importMessage = e is FormatException ? e.Message : "Couldn't read that file.";
        }
    }

    private void DrawLayoutUpdateModal()
    {
        if (layoutUpdate is not { } pending)
        {
            return;
        }

        var data = plugin.Store.Data;
        var project = data.DecorProjects.FirstOrDefault(p => p.Id == pending.ProjectId);
        if (project is null)
        {
            layoutUpdate = null;
            return;
        }

        if (!ImGui.IsPopupOpen(LayoutUpdatePopup))
        {
            ImGui.OpenPopup(LayoutUpdatePopup);
        }

        var scale = ImGuiHelpers.GlobalScale;
        var width = 560 * scale;
        var open = true;
        ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0), new Vector2(width, 640 * scale));
        using var modal = ImRaii.PopupModal(LayoutUpdatePopup, ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoTitleBar);
        if (!modal)
        {
            if (!open)
            {
                layoutUpdate = null;
            }

            return;
        }

        var update = pending.Update;
        var file = Path.GetFileName(pending.Path);
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, update.NoChanges ? project.Name : $"Update {project.Name}?");
        }

        ImGui.TextColored(Theme.Muted, update.NoChanges
            ? $"This file matches the project · {file}"
            : $"From {file} · {Furnishings(update.FileItems, update.FilePieces)} (was {update.ProjectItems:N0}, {update.ProjectPieces:N0})");

        var close = EscapePressedHere();
        if (!update.NoChanges)
        {
            // Long lists scroll; the buttons stay in view.
            var rows = update.Added.Count + update.Changed.Count + update.Removed.Count;
            var listHeight = Math.Min(rows * ImGui.GetTextLineHeightWithSpacing() * 1.1f + (110 * scale), 420 * scale);
            using (var list = ImRaii.Child("##layout-update-list", new Vector2(width - (ImGui.GetStyle().WindowPadding.X * 2), listHeight), false))
            {
                if (list)
                {
                    DrawUpdateGroup($"New · {Items(update.Added.Count)}", Theme.Entry, update.Added.Select(a => (a.Name, $"+{a.Count:N0}")));
                    DrawUpdateGroup($"Different amount · {Items(update.Changed.Count)}", Theme.Accent, update.Changed.Select(c => (c.Name, $"{c.From:N0} → {c.To:N0}")));
                    if (update.Removed.Count > 0)
                    {
                        DrawUpdateGroup($"No longer in the design · {Items(update.Removed.Count)}", Theme.Danger, update.Removed.Select(r => (r.Name, $"{r.From:N0} → removed")));
                        DrawRemovedOwned(update.Removed);
                    }
                }
            }

            ImGui.Separator();
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - (ImGui.GetStyle().WindowPadding.X * 2));
            ImGui.TextColored(Theme.Faint, "Kept as they are: the name, home, goal, shopping settings, and your choices on items still in the design.");
            if (pending.LeftOut.Count > 0)
            {
                ImGui.TextColored(Theme.Faint, LeftOutNote(pending.LeftOut).Trim());
            }

            ImGui.PopTextWrapPos();
        }

        ImGuiHelpers.ScaledDummy(4f);
        var style = ImGui.GetStyle();
        var primary = update.NoChanges ? "Close" : "Update project";
        var buttons = ImGui.CalcTextSize(primary).X + (style.FramePadding.X * 2)
            + (update.NoChanges ? 0 : ImGui.CalcTextSize("Cancel").X + (style.FramePadding.X * 2) + style.ItemSpacing.X);
        Widgets.SameLineRight(buttons);
        if (!update.NoChanges)
        {
            if (ImGui.Button("Cancel"))
            {
                close = true;
            }

            ImGui.SameLine();
        }

        if (Widgets.PrimaryButton(primary))
        {
            if (!update.NoChanges)
            {
                update.Apply(data.Wishlist, project, data.DecorReservations);
                project.FileName = file;
                project.FilePath = pending.Path;
                project.DyedPieces = pending.Dyed.Count > 0 ? pending.Dyed : null;
                plugin.Store.Save();
                plugin.Planner.Invalidate();
                var parts = new List<string>();
                if (update.Added.Count > 0)
                {
                    parts.Add($"{update.Added.Count} new {(update.Added.Count == 1 ? "item" : "items")}");
                }

                if (update.Changed.Count > 0)
                {
                    parts.Add($"{update.Changed.Count} {(update.Changed.Count == 1 ? "amount" : "amounts")} changed");
                }

                if (update.Removed.Count > 0)
                {
                    parts.Add($"{update.Removed.Count} removed");
                }

                importMessage = $"Updated {project.Name} from {file}: {string.Join(", ", parts)}.";
            }
            else
            {
                // Remember where the file is even when nothing changed, so the quick Update finds it next time. Which
                // pieces are dyed is kept too: a project imported before that was remembered gets it here.
                project.FilePath = pending.Path;
                project.DyedPieces = pending.Dyed.Count > 0 ? pending.Dyed : null;
                plugin.Store.Save();
            }

            close = true;
        }

        if (close)
        {
            layoutUpdate = null;
            ImGui.CloseCurrentPopup();
        }
    }

    private static string Items(int n) => n == 1 ? "1 item" : $"{n:N0} items";

    private static string Furnishings(int items, int pieces) =>
        $"{items:N0} {(items == 1 ? "furnishing" : "furnishings")}, {pieces:N0} {(pieces == 1 ? "piece" : "pieces")}";

    private static void DrawUpdateGroup(string title, Vector4 colour, IEnumerable<(string Name, string Amount)> rows)
    {
        var list = rows.ToList();
        if (list.Count == 0)
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(4f);
        ImGui.TextColored(colour, title.ToUpperInvariant());
        foreach (var (name, amount) in list)
        {
            ImGui.TextColored(Theme.Text, name);
            Widgets.SameLineRight(ImGui.CalcTextSize(amount).X);
            ImGui.TextColored(Theme.Muted, amount);
        }
    }

    // Removed items the player already owns get a note, so pieces bought for the old version don't quietly drop out of view.
    private void DrawRemovedOwned(IReadOnlyList<LayoutChange> removed)
    {
        var stocks = plugin.Store.Data.Furnishings;
        foreach (var item in removed)
        {
            var where = FurnishingInventory.Where(stocks, item.ItemId);
            var owned = where.Sum(l => l.Count);
            if (owned <= 0)
            {
                continue;
            }

            var text = $"You already own {owned:N0} {item.Name} ({FurnishingInventory.Describe(where)}). They stay yours and just stop counting for this project.";
            var wrap = ImGui.GetContentRegionAvail().X - (Widgets.CardPadding.X * 2);
            var height = ImGui.CalcTextSize(text, false, wrap).Y;
            ImGuiHelpers.ScaledDummy(2f);
            Widgets.Card($"##removed-owned-{item.ItemId}", Widgets.CardHeightFor(height), () =>
            {
                ImGui.PushTextWrapPos();
                ImGui.TextColored(Theme.Caution, text);
                ImGui.PopTextWrapPos();
            }, background: Theme.Caution with { W = 0.10f }, scroll: false);
        }
    }
}
