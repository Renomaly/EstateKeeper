using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// What the player does with a project's furnishings: buying or crafting them, keeping them for the project, and moving or
/// removing them, which can be undone for a few seconds.
/// </summary>
internal sealed partial class MainWindow
{
    // The furnishing a menu is open for: where to move it, or which of its merchants to show on the map. A row asks, and
    // the page opens it, so the menu outlives the row's own.
    private (Guid Item, bool Asked)? moving;
    private (uint Item, bool Asked)? pickingMerchant;
    private string moveFilter = string.Empty;

    // What was just done, and how to take that back.
    private (string Text, Action Back, DateTimeOffset Until)? undo;

    /// <summary>Buys or crafts furnishings from now on.</summary>
    private void ChooseWay(DecorProject? project, IEnumerable<FurnishingRow> rows, bool craft)
    {
        foreach (var row in rows)
        {
            plugin.Plans.Choose(project, row.Item.ItemId, c => c.ForceSource = craft ? SourceKind.Craft : null);
        }

        SaveListChange();
    }

    /// <summary>The project's menu: what it's missing, bought or crafted all at once.</summary>
    private void DrawWayItems(DecorProject project)
    {
        var items = DecorProjects.ItemsOf(plugin.Store.Data.Wishlist, project.Id, plugin.Store.Data.DecorProjects).ToList();
        var open = PiecesOf(project, items).Rows.FindAll(r => r.Amount > 0 && r.CanChoose);
        var cheaper = open.FindAll(r => r.Way != GetBy.Craft && r.ToCraft < r.ToBuy);
        Line("Craft what's cheaper to craft", cheaper, craft: true);
        Line("Craft everything that has a recipe", open.FindAll(r => r.Way != GetBy.Craft), craft: true);
        Line("Buy everything", open.FindAll(r => r.Way == GetBy.Craft), craft: false);

        void Line(string words, List<FurnishingRow> rows, bool craft)
        {
            if (rows.Count == 0 || !ProjectLine(words))
            {
                return;
            }

            ChooseWay(project, rows, craft);
            OfferUndo(
                $"{Figure(rows.Count)} furnishing{(rows.Count == 1 ? " is" : "s are")} set to {(craft ? "Craft" : "Buy")}.",
                () => ChooseWay(project, rows, !craft));
        }
    }

    /// <summary>Keeps every piece of these furnishings a project needs for it alone, or lets go of them.</summary>
    private void Reserve(DecorProject? project, IEnumerable<WishlistItem> items, bool keep)
    {
        var data = plugin.Store.Data;
        foreach (var id in items.Select(i => i.ItemId).Where(i => i != 0).Distinct())
        {
            Reservations.Keep(data.DecorReservations, project?.Id, id, keep ? NeedOf(project?.Id, id) : 0);
        }

        SaveListChange();
    }

    /// <summary>The project's menu: keeping all it uses for itself, or none of it.</summary>
    private void DrawReserveItems(DecorProject project)
    {
        var data = plugin.Store.Data;
        var items = DecorProjects.ItemsOf(data.Wishlist, project.Id, data.DecorProjects).Where(i => i.ItemId != 0).ToList();
        var shared = items.FindAll(i => Reservations.Of(data.DecorReservations, project.Id, i.ItemId) == 0);
        Line("Reserve every piece it uses", shared, keep: true);
        Line("Stop reserving its pieces", items.Except(shared).ToList(), keep: false);

        void Line(string words, List<WishlistItem> changed, bool keep)
        {
            if (changed.Count == 0 || !ProjectLine(words))
            {
                return;
            }

            var before = ReservedNow();
            Reserve(project, changed, keep);
            OfferUndo(keep ? $"What {project.Name} uses is reserved for it now." : $"Other projects can use {project.Name}'s pieces again.", before);
        }
    }

    /// <summary>What a project keeps for itself follows how many it needs.</summary>
    private void KeepWhatItNeeds(DecorProject? project, uint itemId) =>
        Reservations.Follow(plugin.Store.Data.DecorReservations, project?.Id, itemId, NeedOf(project?.Id, itemId));

    private int NeedOf(Guid? project, uint itemId)
    {
        var data = plugin.Store.Data;
        return DecorProjects.ItemsOf(data.Wishlist, project, data.DecorProjects).Where(i => i.ItemId == itemId).Sum(i => i.Quantity);
    }

    /// <summary>Where a furnishing can be moved (Renomaly's mock-up F, 2026-12-19): one plain list.</summary>
    private void DrawMoveChoice()
    {
        const string Id = "##decor-move";
        if (moving is not { } move)
        {
            return;
        }

        if (move.Asked)
        {
            moving = (move.Item, false);
            ImGui.OpenPopup(Id);
        }

        using var popup = Widgets.Popup(Id);
        if (!popup || plugin.Store.Data.Wishlist.FirstOrDefault(w => w.Id == move.Item) is not { } item)
        {
            moving = null;
            return;
        }

        DrawMoveList(item);
    }

    private void DrawMoveList(WishlistItem item) => DrawProjectPick(
        "Move to",
        ref moveFilter,
        plugin.Store.Data.DecorProjects.Where(p => p.Id != item.ProjectId && !p.IsShoppingList),
        wishlist: item.ProjectId is not null,
        chosen: null,
        project => MoveItem(item, project?.Id));

    /// <summary>Projects to pick one of, with what each still misses, in a menu. Many of them have a search.</summary>
    /// <param name="title">What the menu is for.</param>
    /// <param name="search">What is typed in the search.</param>
    /// <param name="projects">The projects.</param>
    /// <param name="wishlist">Whether the unsorted wishlist can be picked as well.</param>
    /// <param name="chosen">The one that's picked now, if any.</param>
    /// <param name="pick">Picks one, or the wishlist with null.</param>
    private void DrawProjectPick(string title, ref string search, IEnumerable<DecorProject> projects, bool wishlist, Guid? chosen, Action<DecorProject?> pick)
    {
        const float Between = 28;
        var data = plugin.Store.Data;
        var scale = ImGuiHelpers.GlobalScale;
        List<(DecorProject? Project, string Name, string About)> places = [.. projects.Select(p => ((DecorProject?)p, p.Name, AboutProject(p)))];
        Widgets.GroupName(title);
        var field = places.Count > 6 ? 230 * scale : 0;
        if (field > 0)
        {
            ImGui.SetNextItemWidth(field);
            Widgets.SearchField("##project-filter", "Search projects", ref search, 60);
        }

        if (wishlist)
        {
            places.Add((null, "Unsorted wishlist", string.Empty));
        }

        var asked = search.Trim();
        places.RemoveAll(p => !p.Name.Contains(asked, StringComparison.OrdinalIgnoreCase));
        if (places.Count == 0)
        {
            Widgets.Note(asked.Length > 0 ? "No project has that name." : "There's no other project yet.");
            return;
        }

        // The names in one column, what each project still misses in another.
        var wide = Math.Max(field, places.Max(p => ImGui.CalcTextSize(p.Name).X + (p.About.Length > 0 ? (Between * scale) + Widgets.NoteWidth(p.About) : 0)));
        foreach (var (project, name, about) in places)
        {
            var start = ImGui.GetCursorPosX();
            if (ImGui.Selectable($"{name}##pick-{project?.Id}", (project?.Id ?? UnsortedProject) == chosen, ImGuiSelectableFlags.None, new Vector2(wide, 0)))
            {
                pick(project);
            }

            if (about.Length > 0)
            {
                ImGui.SameLine(start + wide - Widgets.NoteWidth(about));
                Widgets.Note(about);
            }
        }

        string AboutProject(DecorProject project)
        {
            var items = DecorProjects.ItemsOf(data.Wishlist, project.Id, data.DecorProjects).ToList();
            return items.Count == 0 ? "empty" : items.Sum(plugin.Plans.LeftAlone) is > 0 and var missing ? $"{Figure(missing)} missing" : "complete";
        }
    }

    /// <summary>Moves a furnishing to a project, or out of all of them.</summary>
    private void MoveItem(WishlistItem item, Guid? project)
    {
        var data = plugin.Store.Data;
        var target = project is null ? null : data.DecorProjects.FirstOrDefault(p => p.Id == project);
        var (from, goal, inLayout, trip) = (item.ProjectId, item.GoalId, item.InLayout, item.ThisTrip);
        var reserved = ReservedNow(item.ItemId);
        (item.ProjectId, item.InLayout, item.ThisTrip) = (project, null, null);
        item.GoalId = target is null ? goal : target.GoalId;
        FollowBoth();
        SaveListChange();
        OfferUndo($"{item.Name} is in {target?.Name ?? "Unsorted wishlist"} now.", () =>
        {
            (item.ProjectId, item.GoalId, item.InLayout, item.ThisTrip) = (from, goal, inLayout, trip);
            reserved();
        });

        void FollowBoth()
        {
            foreach (var id in new[] { from, project })
            {
                Reservations.Follow(data.DecorReservations, id, item.ItemId, NeedOf(id, item.ItemId));
            }
        }
    }

    private void RemoveFurnishing(WishlistItem item)
    {
        var data = plugin.Store.Data;
        var at = data.Wishlist.IndexOf(item);
        if (at < 0)
        {
            return;
        }

        var reserved = ReservedNow(item.ItemId);
        data.Wishlist.RemoveAt(at);
        Reservations.Follow(data.DecorReservations, item.ProjectId, item.ItemId, NeedOf(item.ProjectId, item.ItemId));
        SaveListChange();
        OfferUndo($"{item.Name} is removed.", () =>
        {
            data.Wishlist.Insert(Math.Min(at, data.Wishlist.Count), item);
            reserved();
        });
    }

    // Puts back what every project keeps now, of one item or of all.
    private Action ReservedNow(uint? itemId = null)
    {
        var all = plugin.Store.Data.DecorReservations;
        var kept = all.Where(r => itemId is null || r.ItemId == itemId).Select(r => (r.ProjectId, r.ItemId, r.Count)).ToList();
        return () =>
        {
            all.RemoveAll(r => itemId is null || r.ItemId == itemId);
            all.AddRange(kept.Select(k => new DecorReservation { ProjectId = k.ProjectId, ItemId = k.ItemId, Count = k.Count }));
        };
    }

    // Six seconds were too short to read it and get there (DalamudQA on PR 126, 2026-12-24).
    private void OfferUndo(string text, Action back) => undo = (text, back, DateTimeOffset.UtcNow.AddSeconds(12));

    /// <summary>
    /// What was just done with "Undo" beside it, for a few seconds and for as long as the pointer is on it. It lies over the
    /// page's end, so no row moves when it comes and goes (DalamudQA on PR 55).
    /// </summary>
    private void DrawUndo()
    {
        if (undo is not { } last)
        {
            return;
        }

        if (DateTimeOffset.UtcNow > last.Until)
        {
            undo = null;
            return;
        }

        const float Line = 20, Side = 14, Gap = 18;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var page = ImGui.GetContentRegionAvail().X / scale;
        var back = ImGui.GetCursorScreenPos();
        var measure = new Lettering(ImGui.GetWindowDrawList(), back);
        var link = Widgets.LinkWidth("Undo") / scale;

        // On two lines in a small window, where it doesn't fit beside "Undo".
        var lines = measure.Wrap(fonts.Body, last.Text, page - (Side * 2) - Gap - link);
        var words = lines.Max(l => measure.Width(fonts.Body, l));
        var (wide, tall) = ((Side * 2) + words + Gap + link, 18 + (lines.Count * Line));
        var foot = footFrame == ImGui.GetFrameCount() ? PageFootHeight : 4;
        var at = new Vector2(ImGui.GetWindowPos().X + ImGui.GetCursorStartPos().X, ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - ((foot + 10 + tall) * scale));
        ImGui.SetCursorScreenPos(at);
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Surface2))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, 12 * scale))
        using (var toast = ImRaii.Child("##decor-undo", new Vector2(wide, tall) * scale, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (toast)
            {
                if (ImGui.IsWindowHovered() && DateTimeOffset.UtcNow.AddSeconds(3) is var later && later > last.Until)
                {
                    undo = last with { Until = later };
                }

                var pen = new Lettering(ImGui.GetWindowDrawList(), at);
                for (var i = 0; i < lines.Count; i++)
                {
                    pen.Write(fonts.Body, Side, 9 + (i * Line), Line, Theme.Text, lines[i]);
                }

                ImGui.SetCursorScreenPos(pen.At(Side + words + Gap, (tall - (ImGui.GetTextLineHeight() / scale)) / 2));
                var clicked = Widgets.LinkText("Undo");
#if TEST_COMMANDS
                Qa.TestHook.Press("decor.undo", ref clicked);
#endif
                if (clicked)
                {
                    undo = null;
                    last.Back();
                    SaveListChange();
                }
            }
        }

        ImGui.SetCursorScreenPos(back);
    }
}
