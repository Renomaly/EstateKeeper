using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// What leaves furnishings out in everything the player owns: the places beside the page, the search and the lists over it,
/// and the menu of one furnishing. A small window has the places and the lists in one menu.
/// </summary>
internal sealed partial class MainWindow
{
    private const string OwnedMenu = "##owned-menu";
    private const string OwnedPlacesMenu = "##owned-places";
    private const string Everyone = "Every character";
    private const string CopyList = "Copy the list";

    /// <summary>The places, each with how many of the pieces that were asked for are there, and what needs a review.</summary>
    private void DrawOwnedViews()
    {
        var list = OwnedNow();
        var (tall, above) = Theme.Display switch
        {
            DisplayOption.Immersive => (36f, 14f),
            DisplayOption.Compact => (32f, 9f),
            _ => (28f, 9f),
        };
        DrawSideGroup("Where it is");
        foreach (var view in OwnedRows.Places)
        {
            Row(view, null, null);
        }

        if (!list.Reviews)
        {
            return;
        }

        DrawSideGroup("Needs review", above: above);
        Row(OwnedView.NotSeenLately, Theme.Caution, "With a retainer you haven't opened for two weeks, or from a shopping run that stopped before it was confirmed.");
        Row(OwnedView.Reserved, Theme.Prediction, "Kept for one project, so the others don't count them.");

        void Row(OwnedView view, Vector4? ink, string? tip)
        {
            var pieces = list.Pieces[view];
            DrawSideLink("owned-views", new SideLink(OwnedRows.NameOf(view), Figure(pieces), view == ownedView, () => ownedView = view, pieces > 0 ? ink : null, tip), ImGui.GetContentRegionAvail().X, tall);
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ImGuiHelpers.GlobalScale);
        }
    }

    private void DrawOwnedBar(float width, bool narrow)
    {
        const float Between = 18, Least = 170;
        var scale = ImGuiHelpers.GlobalScale;
        var list = OwnedNow();
        var at = ImGui.GetCursorScreenPos();
        var tall = !narrow && Theme.Display == DisplayOption.Immersive ? 36f : 28f;
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(13 * scale, ((tall * scale) - ImGui.GetTextLineHeight()) / 2));

        // Beside the page the places have their own list. The kinds and characters give way before the search gets too small.
        var view = OwnedRows.NameOf(ownedView);
        var kind = ownedFilter.Kind ?? AllKinds;
        var who = plugin.Store.Characters.All.Count < 2 ? null : ownedFilter.Character == 0 ? Everyone : ShortNameOf(ownedFilter.Character);
        string[] lists = [.. listBeside ? (string[])[] : [view], kind, .. who is null ? (string[])[] : [who]];
        float copy;
        using (new Widgets.Buttons(tall))
        {
            copy = Widgets.ButtonWidth(CopyList) / scale;
        }

        var room = width - copy - lists.Sum(l => (Widgets.PlainComboWidth(l) / scale) + Between) - Between;
        if (!narrow && room >= Least)
        {
            var x = Math.Min(290, room);
            DrawFindField("owned", "Search what you own", ref ownedSearch, x * scale);
            x += Between;
            if (!listBeside)
            {
                Move(x);
                DrawOwnedPlacesMenu(list, view, whole: false);
                x += (Widgets.PlainComboWidth(view) / scale) + Between;
            }

            Move(x);
            using (var kinds = Widgets.PlainCombo("##owned-kind", kind, ImGuiComboFlags.HeightLargest))
            {
#if QA_BUILD
                Qa.QaProbe.MarkItem("owned.kind");
#endif
                if (kinds)
                {
                    DrawOwnedKinds(list);
                }
            }

            if (who is not null)
            {
                Move(x + (Widgets.PlainComboWidth(kind) / scale) + Between);
                using var characters = Widgets.PlainCombo("##owned-character", who, ImGuiComboFlags.HeightLargest);
#if QA_BUILD
                Qa.QaProbe.MarkItem("owned.character");
#endif
                if (characters)
                {
                    DrawOwnedCharacters();
                }
            }

            Move(width - copy);
            using var shape = new Widgets.Buttons(tall);
            var copies = Widgets.Button(CopyList);
#if QA_BUILD
            Qa.QaProbe.MarkItem("owned.copy");
#endif
            if (copies)
            {
                CopyOwned();
            }
        }
        else
        {
            // One menu has it all. It says how much it leaves out once that's more than a place.
            var set = (ownedFilter.Kind is null ? 0 : 1) + (ownedFilter.Character == 0 ? 0 : 1);
            var words = set == 0 ? view : $"Filters {set + (ownedView == OwnedView.Everywhere ? 0 : 1)}";
            var sort = narrow ? OwnedSorts[(int)ownedSort] : null;
            var gap = narrow ? 14 : Between;
            var sorting = sort is null ? 0 : (SortButtonWidth(sort) / scale) + gap;
            var menu = Widgets.PlainComboWidth(words) / scale;
            DrawFindField("owned", "Search what you own", ref ownedSearch, (width - menu - sorting - gap) * scale);
            Move(width - sorting - menu);
            DrawOwnedPlacesMenu(list, words, whole: true);
            if (sort is not null)
            {
                Move(width - sorting + gap);
                if (DrawSortButton("owned", tall, sort, ownedDown, OwnedSorts) is { } by)
                {
                    SortOwned((OwnedSort)by);
                }
            }
        }

        ImGui.SetCursorScreenPos(at + new Vector2(0, (tall + (narrow ? 9 : 0)) * scale));

        void Move(float x) => ImGui.SetCursorScreenPos(at + new Vector2(x * scale, 0));
    }

    /// <summary>The places in a menu, for a window without room for them beside the page.</summary>
    /// <param name="list">What the page shows.</param>
    /// <param name="words">What the menu is called.</param>
    /// <param name="whole">Whether it also has the kinds, the characters and the copy.</param>
    private void DrawOwnedPlacesMenu(OwnedList list, string words, bool whole)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var clicked = Widgets.PlainMenu("##owned-places-open", words);
#if TEST_COMMANDS
        Qa.TestHook.Press("owned.places", ref clicked);
#endif
        if (clicked)
        {
            ImGui.OpenPopup(OwnedPlacesMenu);
        }

        ImGui.SetNextWindowPos(at + new Vector2(0, ImGui.GetFrameHeight() + (4 * scale)), ImGuiCond.Appearing);
        ImGui.SetNextWindowSizeConstraints(new Vector2(230 * scale, 0), new Vector2(230 * scale, float.MaxValue));
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(10, 10) * scale);
        using var popup = Widgets.Popup(OwnedPlacesMenu);
        padding.Pop();
        if (!popup)
        {
            return;
        }

        sidePicked = false;
        using (ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero))
        {
            DrawOwnedViews();
        }

        if (whole)
        {
            ImGuiHelpers.ScaledDummy(2f);
            Widgets.Divider();
            ImGuiHelpers.ScaledDummy(2f);
            ImGui.Indent(10 * scale);
            using (var kinds = ImRaii.Menu($"{ownedFilter.Kind ?? AllKinds}###owned-kinds"))
            {
                if (kinds)
                {
                    DrawOwnedKinds(list);
                }
            }

            if (plugin.Store.Characters.All.Count > 1)
            {
                using var characters = ImRaii.Menu($"{(ownedFilter.Character == 0 ? Everyone : ShortNameOf(ownedFilter.Character))}###owned-characters");
                if (characters)
                {
                    DrawOwnedCharacters();
                }
            }

            if (ImGui.Selectable(CopyList))
            {
                CopyOwned();
            }

            ImGui.Unindent(10 * scale);
        }

        if (sidePicked)
        {
            ImGui.CloseCurrentPopup();
        }
    }

    private void DrawOwnedKinds(OwnedList list)
    {
        if (ImGui.Selectable(AllKinds, ownedFilter.Kind is null))
        {
            ownedFilter = ownedFilter with { Kind = null };
        }

        foreach (var kind in list.Kinds)
        {
            if (ImGui.Selectable(kind, ownedFilter.Kind == kind))
            {
                ownedFilter = ownedFilter with { Kind = kind };
            }
        }
    }

    private void DrawOwnedCharacters()
    {
        if (ImGui.Selectable(Everyone, ownedFilter.Character == 0))
        {
            ownedFilter = ownedFilter with { Character = 0 };
        }

        foreach (var character in plugin.Store.Characters.All)
        {
            if (ImGui.Selectable($"{ShortNameOf(character.ContentId)}##{character.ContentId}", ownedFilter.Character == character.ContentId))
            {
                ownedFilter = ownedFilter with { Character = character.ContentId };
            }
        }
    }

    /// <summary>Copies the rows that show, such as "16x Riverside Crate", one on a line.</summary>
    private void CopyOwned()
    {
        var rows = OwnedNow().Rows;
        var text = new StringBuilder();
        foreach (var row in rows)
        {
            text.Append(OwnedRows.Figure(row, ownedView)).Append("x ").AppendLine(row.Name);
        }

        ImGui.SetClipboardText(text.ToString());
        Plugin.ChatGui.Print($"Copied {Figure(rows.Count)} furnishing{(rows.Count == 1 ? string.Empty : "s")}.", "EstateKeeper");
    }

    /// <summary>
    /// What a click on a row opens: where the pieces are, the question about those that may be gone, and what can be done with
    /// the furnishing.
    /// </summary>
    private void DrawOwnedMenu()
    {
        using var popup = Widgets.Popup(OwnedMenu);
        if (!popup || CurrentStock().Rows.Find(r => r.ItemId == pieceMenu.Item) is not { } row)
        {
            pieceMenu = default;
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        Widgets.Name(row.Name);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (300 * scale));
        var sure = row with { Places = [.. row.Places.Where(p => p.Sure)], InDoubt = 0 };
        if (sure.Count > 0)
        {
            Widgets.Note(Capitalised(InPlaces(sure)));
        }

        foreach (var holder in row.Holders)
        {
            using var font = plugin.Fonts.Note.Push();
            ImGui.TextColored(Theme.Prediction, $"{HeldFor(holder)}, reserved");
        }

        ImGui.PopTextWrapPos();
        foreach (var place in row.Places.Where(p => !p.Sure))
        {
            var stock = place.Location.Stock;
            if (Asked(InPlaces(row with { Places = [place], InDoubt = 0 }), stock.Key, place.Location.Count) is { } have)
            {
                var back = have ? FurnishingInventory.Vouch(stock, row.ItemId) : FurnishingInventory.Forget(stock, row.ItemId);
                SaveListChange();
                OfferUndo(have ? $"{row.Name} ×{Figure(place.Location.Count)} counts now." : $"{row.Name} ×{Figure(place.Location.Count)} is off the list.", back);
            }
        }

        if (row.InDoubt > 0 && Asked($"{Figure(row.InDoubt)} that a shopping run may have bought", "run", row.InDoubt) is { } bought)
        {
            SettlePurchase(row.ItemId, bought);
            SaveListChange();
        }

        ImGuiHelpers.ScaledDummy(2f);
        Widgets.Divider();
        ImGuiHelpers.ScaledDummy(2f);
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        ImGui.SetCursorScreenPos(pen.At(pen.Write(plugin.Fonts.Note, 0, 0, 28, Theme.Muted, "Adding to") + 10, 0));
        DrawInto(28);
        DrawNewIntoPopup();
        DrawAddSeveral(row.ItemId, row.Name);
        ImGuiHelpers.ScaledDummy(2f);
        Widgets.Divider();
        ImGuiHelpers.ScaledDummy(2f);
        var data = plugin.Store.Data;
        DrawPieceLinks(row.ItemId, [.. data.DecorProjects.Where(p => !p.IsShoppingList).Append(null).Select(p => (p, AskedFor(p, row.ItemId))).Where(n => n.Item2 is not null).Select(n => (n.p, n.Item2!)).Take(6)]);

        bool? Asked(string question, string key, int pieces)
        {
            ImGuiHelpers.ScaledDummy(2f);
            using (plugin.Fonts.Note.Push())
            {
                ImGui.TextColored(Theme.Caution, question);
            }

            using var shape = new Widgets.Buttons(tall: 28);
            bool yes;
            using (Theme.OnButton(true))
            {
                yes = Widgets.Button($"{(pieces == 1 ? "I have it" : "I have them")}##{key}");
            }

#if TEST_COMMANDS
            Qa.TestHook.Press($"owned.have.{row.Name}", ref yes);
#endif
            ImGui.SameLine();
            var no = Widgets.Button($"I don't##{key}");
#if TEST_COMMANDS
            Qa.TestHook.Press($"owned.dont.{row.Name}", ref no);
#endif
            return yes ? true : no ? false : null;
        }
    }
}
