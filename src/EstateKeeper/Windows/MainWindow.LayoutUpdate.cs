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
/// "Update project". The project keeps its name, home, goal, shopping settings and choices on items still in it, and what
/// the player added to it. A piece that's no longer in the design has a tick to keep it.
/// </summary>
internal sealed partial class MainWindow
{
    private const string LayoutUpdatePopup = "Update from file##layout-update";

    // The preview waiting to be shown or applied.
    private (Guid ProjectId, string Path, LayoutUpdate Update, LayoutFile File)? layoutUpdate;

    // How tall the preview's list was when it was last drawn.
    private float layoutUpdateTall;

    private void DrawUpdateFromFileItems(DecorProject project)
    {
        var path = project.FilePath;
        var known = path is { Length: > 0 } && File.Exists(path);
        if (known && ProjectLine("Update from file…"))
        {
            StartLayoutUpdate(project, path!);
            ImGui.CloseCurrentPopup();
        }

        if (known)
        {
            var changed = DateTimeOffset.UtcNow - new DateTimeOffset(File.GetLastWriteTimeUtc(path!), TimeSpan.Zero);
            var note = $"{Path.GetFileName(path)}, changed {Core.Lottery.AlertMessages.Ago(changed)}";
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (10 * ImGuiHelpers.GlobalScale));
            ImGui.TextColored(Theme.Faint, note);
        }

        // Projects imported before the path was kept, or whose file moved, pick the file instead.
        if (ProjectLine(known ? "Update from another file…" : "Update from file…"))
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
            var layout = ReadLayout(path, project.IncludeFixtures, project.Side);
            layoutUpdate = (project.Id, path, LayoutUpdate.Compare(plugin.Store.Data.Wishlist, project.Id, layout.Lines), layout);
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            SayImported(e is FormatException ? e.Message : "Couldn't read that file.");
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
        var update = pending.Update;
        var file = Path.GetFileName(pending.Path);
        var open = true;
        using var question = Question.Ask(LayoutUpdatePopup, update.NoChanges ? "Nothing to update" : $"Update {project.Name}?", 560, ref open);
        if (!question)
        {
            if (!open)
            {
                layoutUpdate = null;
            }

            return;
        }

        Question.Tell(!update.NoChanges ? $"From {file}, with {Furnishings(update.FileItems, update.FilePieces)} (was {update.ItemsBefore:N0}, {update.PiecesBefore:N0})."
            : update.Matches ? $"{project.Name} already matches {file}."
            : $"{file} has nothing new. What you added to {project.Name} or changed in it stays.");
        if (!update.NoChanges)
        {
            // Long lists scroll, sooner on a small screen, so the buttons stay in view.
            var tallest = Math.Clamp(ImGui.GetMainViewport().Size.Y - (260 * scale), 80 * scale, 420 * scale);
            using (var list = ImRaii.Child("##layout-update-list", new Vector2(ImGui.GetContentRegionAvail().X, Math.Clamp(layoutUpdateTall, 40 * scale, tallest)), false))
            {
                if (list)
                {
                    DrawUpdateGroup("New", update.Added.Select(a => (a.Name, $"+{a.Count:N0}")));
                    DrawUpdateGroup("Different amount", update.Changed.Select(c => (c.Name, $"{c.From:N0} → {c.To:N0}")));

                    // A project from before fixtures were left out still has them, and so has the file (DalamudQA on PR 127).
                    var removed = update.Removed.ToLookup(r => pending.File.Fixtures.Contains(r.ItemId));
                    DrawRemovedGroup("No longer in the design", $"{(update.KnowsOwn ? string.Empty : "EstateKeeper can't tell yet which of these you added yourself. ")}Take a tick off to keep a piece.", update, [.. removed[false]]);
                    DrawRemovedGroup("Fixtures, now left out", "They're still in the file, but EstateKeeper no longer imports a room's walls, floors and ceiling lights: designs often list ones the layout doesn't need. Take a tick off to keep one.", update, [.. removed[true]]);

                    DrawUpdateGroup("Added by you", update.Own.Select(o => (o.Name, Staying(o.To))));
                    layoutUpdateTall = ImGui.GetCursorPosY();
                }
            }

            Widgets.Divider();
            Question.Explain($"Kept as they are: the name, home, goal, shopping settings, {(update.KnowsOwn ? "amounts you changed, " : string.Empty)}and your choices on items still in the design.");
            if (pending.File.LeftOut.Count > 0)
            {
                Question.Explain(LeftOutNote(pending.File.LeftOut).Trim());
            }
        }

        if ((update.NoChanges
            ? Question.Answers(("Close", Answer.Next))
            : Question.Answers(("Cancel", Answer.Plain), ("Update project", Answer.Next))) is not { } answer)
        {
            return;
        }

        if (update.NoChanges)
        {
            // Remember where the file is even when nothing changed, so the quick Update finds it next time. What came from
            // it, which pieces are dyed, and where they go, is kept too: a project imported before that was remembered gets
            // it here.
            update.Apply(data.Wishlist, project, data.DecorReservations);
            (project.FilePath, project.LayoutSavedAt) = (pending.Path, pending.File.SavedAt);
            project.DyedPieces = pending.File.Dyed.Count > 0 ? pending.File.Dyed : null;
            pending.File.Plan.NoteOn(project, data.Wishlist);
            plugin.Store.Save();
        }
        else if (answer == 1)
        {
            update.Apply(data.Wishlist, project, data.DecorReservations);
            project.FileName = file;
            (project.FilePath, project.LayoutSavedAt) = (pending.Path, pending.File.SavedAt);
            project.DyedPieces = pending.File.Dyed.Count > 0 ? pending.File.Dyed : null;
            pending.File.Plan.NoteOn(project, data.Wishlist);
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

            var removed = update.Removed.Count(r => !update.Kept.Contains(r.ItemId));
            if (removed > 0)
            {
                parts.Add($"{removed} removed");
            }

            SayImported($"Updated {project.Name} from {file}{(parts.Count > 0 ? ": " : string.Empty)}{string.Join(", ", parts)}.");
        }

        layoutUpdate = null;
        ImGui.CloseCurrentPopup();
    }

    private static string Furnishings(int items, int pieces) =>
        $"{items:N0} {(items == 1 ? "furnishing" : "furnishings")}, {pieces:N0} {(pieces == 1 ? "piece" : "pieces")}";

    private static void DrawUpdateGroup(string title, IEnumerable<(string Name, string Amount)> rows, Vector4? colour = null, int? count = null)
    {
        var list = rows.ToList();
        if ((count ?? list.Count) is not (> 0 and var items))
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(4f);
        Widgets.GroupName(title, colour);
        ImGui.SameLine();
        Widgets.Note(items == 1 ? "1 item" : $"{items:N0} items");
        foreach (var (name, amount) in list)
        {
            ImGui.TextColored(Theme.Text, name);
            Widgets.SameLineRight(ImGui.CalcTextSize(amount).X);
            ImGui.TextColored(Theme.Muted, amount);
        }
    }

    private static string Staying(int pieces) => $"{pieces:N0} {(pieces == 1 ? "stays" : "stay")}";

    private void DrawRemovedGroup(string title, string about, LayoutUpdate update, IReadOnlyList<LayoutChange> removed)
    {
        if (removed.Count == 0)
        {
            return;
        }

        DrawUpdateGroup(title, [], Theme.Lost, removed.Count);
        Question.Explain(about);
        DrawRemovedRows(update, removed);
        DrawRemovedOwned(removed.Where(r => !update.Kept.Contains(r.ItemId)));
    }

    private static void DrawRemovedRows(LayoutUpdate update, IReadOnlyList<LayoutChange> removed)
    {
        foreach (var item in removed)
        {
            var goes = !update.Kept.Contains(item.ItemId);
            var amount = goes ? $"{item.From:N0} → removed" : Staying(item.From);
            var clicked = Widgets.Checkbox($"{item.Name}##removes-{item.ItemId}", ref goes);
#if TEST_COMMANDS
            Qa.TestHook.Press($"layout-update.{item.Name}", ref clicked, update.Kept.Contains(item.ItemId) ? null : "ticked");
#endif
            if (clicked && !update.Kept.Remove(item.ItemId))
            {
                update.Kept.Add(item.ItemId);
            }

            Widgets.SameLineRight(ImGui.CalcTextSize(amount).X);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Muted, amount);
        }
    }

    // Removed items the player already owns get a note, so pieces bought for the old version don't quietly drop out of view.
    private void DrawRemovedOwned(IEnumerable<LayoutChange> removed)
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
                ImGui.TextColored(Theme.Attention, text);
                ImGui.PopTextWrapPos();
            }, background: Theme.Attention with { W = 0.10f }, scroll: false);
        }
    }
}
