using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// To retrieve: what a project already counts as owned but has to be taken out of a retainer or a storeroom first (Renomaly
/// approved the Homes mock-ups, 2026-12-23), and the same for every project, so one visit to a retainer can serve them all.
/// It reads the same figures as the furnishings and a trip's plan, so it changes by itself when pieces are seen elsewhere.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly string[] RetrievalViews = ["By place", "By furnishing"];

    // Whether every project's pieces show, and then a row for each furnishing instead of one for each place.
    private bool retrieveForAll;
    private bool retrieveByItem;

    private void DrawToRetrieve(DecorProject? project, List<WishlistItem> items)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pieces = PiecesOf(project, items);
        var every = CurrentStock();
        var own = pieces.From.Sum(p => p.Total);
        var all = false;
        if (every.ToRetrieve > own)
        {
            DrawRetrieveTabs(project, own, every.ToRetrieve);
            all = retrieveForAll;
        }

        KeepOpenOnly(all ? [] : pieces.From.SelectMany(f => f.Pieces.Select(p => (p.ItemId, f.Stock.Key))), pieces);
        DrawScroll("##retrieve-rows", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight(), () =>
        {
            var from = all ? every.From : pieces.From;
            if (from.Count == 0)
            {
                ImGuiHelpers.ScaledDummy(22f);
                Widgets.CentredText(Theme.Muted, plugin.Configuration.DecorCountRetrieval
                    ? "Nothing to take out. Pieces that count as yours but are with a retainer or in a storeroom show here."
                    : "Pieces with your retainers and in storerooms don't count as yours, so there's nothing to take out. Settings, Homes says what counts.");
            }
            else
            {
                // Every place has a heading over its rows, and a line about them ends the page.
                const float Heading = 56, Foot = 48;
                var byItem = all && retrieveByItem;
                var tall = byItem ? HasTallRows(Retrieval.ByItem(from).Count, RoomBelow() - Foot)
                    : HasTallRows(from.Sum(f => f.Pieces.Count), RoomBelow() - Foot - (from.Count * Heading));
                var shape = PieceShape.For(ImGui.GetContentRegionAvail().X / scale, SmallPage, tall);
                if (byItem)
                {
                    DrawRetrieveByItem(from, shape);
                }
                else
                {
                    DrawRetrieveByPlace(all ? null : pieces, from, project, shape);
                }
            }

            DrawRetrieveFoot(from.Count > 0, all ? OthersHave(every.Needs) : pieces.Others);
        });
    }

    /// <summary>Gets what a project's furnishings have to be fetched for, from the same figures its rows show.</summary>
    private List<RetrievalLine> RetrievalLinesOf(DecorProject? project, IEnumerable<WishlistItem> items) =>
        [.. items.Where(i => i.ItemId != 0).Select(i => (Item: i, Have: plugin.Plans.LineAlone(i).Availability))
            .Select(x => new RetrievalLine(project?.Id, x.Item.ItemId, x.Item.Name, x.Have.At(ProjectStep.Retrieve), x.Have.Missing, x.Have.Places))];

    // How many more pieces other characters' retainers have. They don't count unless the settings say so.
    private int OthersHave(IEnumerable<RetrievalLine> lines) => plugin.Configuration.DecorCountOtherCharacters ? 0 : Retrieval.OtherCharacters(lines);

    /// <summary>This project or all of them, and for all how the rows are put together.</summary>
    private void DrawRetrieveTabs(DecorProject? project, int own, int every)
    {
        const float Between = 18;
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        string?[] counts = [Figure(own), Figure(every)];
        var views = retrieveForAll ? Widgets.TabsWidth(RetrievalViews, Between) + (20 * scale) : 0;
        string[] names = [project is null ? "This list" : "This project", "All projects"];
        if (Widgets.TabsWidth(names, Between, counts, filter: true) + views > width)
        {
            names = [project is null ? "List" : "Project", "All"];
        }

        var open = retrieveForAll ? 1 : 0;
        if (Widgets.UnderlineTabs("retrieve", names, ref open, counts, between: Between, filter: true))
        {
            retrieveForAll = open == 1;
        }

        var next = ImGui.GetCursorScreenPos();
        if (views > 0)
        {
            ImGui.SetCursorScreenPos(at + new Vector2(width - views + (20 * scale), 0));
            var view = retrieveByItem ? 1 : 0;
            if (Widgets.UnderlineTabs("retrieve-views", RetrievalViews, ref view, between: Between))
            {
                retrieveByItem = view == 1;
            }
        }

        ImGui.SetCursorScreenPos(next + new Vector2(0, 6 * scale));
    }

    /// <summary>Each retainer or storeroom with what to take out of it.</summary>
    /// <param name="pieces">The project's furnishings, or null when it's for every project.</param>
    /// <param name="from">The places.</param>
    /// <param name="project">The project, or null for the furnishings that aren't in one.</param>
    /// <param name="shape">The rows' measures.</param>
    private void DrawRetrieveByPlace(ProjectPieces? pieces, IReadOnlyList<RetrievalPlace> from, DecorProject? project, PieceShape shape)
    {
        // One bell calls every retainer of a character, so the button stands once, by the logged-in character's if there is one.
        var retainers = from.Where(f => f.Stock.Place == StockPlace.Retainer).ToList();
        var bell = retainers.Find(f => f.Stock.CharacterId == LoggedInCharacter) ?? retainers.FirstOrDefault();
        foreach (var place in from)
        {
            DrawRetrieveHeading(place, pieces is null ? null : project, first: place == from[0], bell: place == bell, collects: pieces is not null);
            foreach (var piece in place.Pieces)
            {
                if (pieces is null)
                {
                    DrawPassiveRow(shape, piece.ItemId, piece.Name, piece.Pieces, $"for {string.Join(", ", piece.Also.Prepend(piece.ProjectId).Select(ProjectName))}", piece.Also.Count > 0 ? "They count for more than one project, so one of them will still need some." : null);
                }
                else if (pieces.Of(piece.ItemId) is { } row)
                {
                    DrawPieceRow(project, row, shape, "retrieve.row", place.Stock.Key, (pen, look) => DrawPiece(pen, shape, row, $"×{Figure(piece.Pieces)}", string.Empty, look.Tips));
                }
            }
        }
    }

    /// <summary>The same pieces with one row for each furnishing: where they all are.</summary>
    private void DrawRetrieveByItem(IReadOnlyList<RetrievalPlace> from, in PieceShape shape)
    {
        foreach (var (id, name, total, where) in Retrieval.ByItem(from))
        {
            var places = string.Join(", ", where.Select(w => $"{(w.Stock.Place == StockPlace.Retainer ? w.Stock.Label : LowerFirst(PlaceOf(w.Stock)))} {Figure(w.Pieces)}"));
            var projects = from.SelectMany(p => p.Pieces).Where(p => p.ItemId == id).SelectMany(p => p.Also.Prepend(p.ProjectId)).Distinct().Select(ProjectName);
            DrawPassiveRow(shape, id, name, total, Capitalised(places), $"For {string.Join(", ", projects)}");
        }
    }

    private string ShortNameOf(ulong character) =>
        plugin.Store.Characters.Find(character) is { } known ? CharacterNames.Short(known, plugin.Store.Characters.All) : "another character";

    private string ProjectName(Guid? id) => plugin.Store.Data.DecorProjects.Find(d => d.Id == id)?.Name ?? "Unsorted wishlist";

    private static string PlaceOf(FurnishingStock stock) => new OwnedPlace(new StockLocation(stock, 1), OwnershipState.NeedsRetrieval).Words();

    /// <summary>A row of the page for every project: it has no card, because its pieces can belong to several.</summary>
    private void DrawPassiveRow(in PieceShape shape, uint itemId, string name, int pieces, string note, string? tip)
    {
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(shape.Width, shape.Height) * ImGuiHelpers.GlobalScale;
        ImGui.Dummy(size);
        if (!ImGui.IsRectVisible(start, start + size))
        {
            return;
        }

        Widgets.Rule(start, size.X);
        var known = plugin.Furniture.Find(itemId);
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var hovered = OnRow(start, start + size);
        var named = DrawPiece(pen, shape, known?.Icon ?? 0, name, $"×{Figure(pieces)}", note, tip, hovered);
        if (hovered && OnRow(pen.At(0, 0), pen.At(named, shape.Height)) && Rests(new Guid((int)itemId, 0, 0, new byte[8])))
        {
            DrawPiecePreview(name, known?.Icon ?? 0, known?.Category ?? string.Empty);
        }
    }

    /// <summary>A retainer, a storeroom or another home, how much there is to take out, and the way there.</summary>
    /// <param name="place">The place.</param>
    /// <param name="project">The project the pieces are for, or null when it's for all of them.</param>
    /// <param name="first">Whether it's the first one.</param>
    /// <param name="bell">Whether the trip to a summoning bell stands here.</param>
    /// <param name="collects">Whether a shopping run can collect them: it's for one list's plan (Renomaly, 2026-12-18).</param>
    private void DrawRetrieveHeading(RetrievalPlace place, DecorProject? project, bool first, bool bell, bool collects)
    {
        const float Line = 22.5f;
        const string Collect = "Collect them for me";
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (stock, small) = (place.Stock, SmallPage);
        var button = small || !bell ? 28f : 36f;
        var home = stock.Place == StockPlace.Retainer ? null : plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).FirstOrDefault(e => e.Id == stock.EstateId);
        var here = home is not null && home.Id == project?.EstateId;
        var trip = home is null || here ? null : Trip.For(home);
        var tall = bell || trip is not null ? button : Line;
        var above = first ? 0 : small ? 10 : 13;
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start + new Vector2(0, above * scale));
        var end = ImGui.GetContentRegionAvail().X / scale;
        var name = PlaceOf(stock);
        var count = $"{Figure(place.Total)} piece{(place.Total == 1 ? string.Empty : "s")}";
        var least = pen.Width(fonts.Stat, name) + 10 + pen.Width(fonts.Note, count) + 16;
        using (new Widgets.Buttons(tall: button))
        {
            if (bell)
            {
                end -= Widgets.TravelButtonWidth(TravelIcon, BellWords) / scale;
                DrawBellTravel(pen.At(end, 0), stock.CharacterId);
                var width = Widgets.ButtonWidth(Collect) / scale;
                if (collects && Features.AutomaticShopping && end - 8 - width >= least)
                {
                    end -= 8 + width;
                    ImGui.SetCursorScreenPos(pen.At(end, 0));
                    DrawCollect(project, Collect);
                }

                end -= 16;
            }
            else if (trip is not null)
            {
                end -= TravelWidth(TravelLook.Plain) / scale;
                ImGui.SetCursorScreenPos(pen.At(end, 0));
                DrawTravel(trip.Place, $"##{stock.Key}", TravelLook.Plain, "Travel to its door", HomeText.Name(home!, brief: false));
                end -= 16;
            }
        }

        // What there is room for: the way to get them, and when they were last seen.
        var retainer = stock.Place == StockPlace.Retainer;
        var owner = retainer && stock.CharacterId != LoggedInCharacter ? ShortNameOf(stock.CharacterId) : null;
        var seen = $"{(retainer ? "last opened" : "seen")} {SeenAgo(stock.SeenAt)}";
        string[] notes = here ? [$"{count}, already in this house"]
            : owner is not null ? [$"{count}, {owner}'s retainer, {seen}", $"{count}, {owner}'s retainer"]
            : !bell ? [$"{count}, {seen}"]
            : SeenAgo(stock.SeenAt) == "today" ? [$"{count}, a retainer at any summoning bell"]
            : [$"{count}, a retainer at any summoning bell, {seen}", $"{count}, a retainer at any summoning bell"];
        var foot = pen.Foot(fonts.Stat, tall);
        var shown = pen.Fit(fonts.Stat, name, end - 10 - pen.Width(fonts.Note, count));
        var to = pen.Stand(fonts.Stat, 0, foot, Theme.Pale, shown) + 10;
        var note = notes.FirstOrDefault(n => to + pen.Width(fonts.Note, n) <= end) ?? count;
        to = pen.Stand(fonts.Note, to, foot, Theme.Muted, note);
        Tell(pen, 0, to, tall, shown == name && note == notes[0] ? null : $"{name}: {notes[0]}");
        ImGui.SetCursorScreenPos(start + new Vector2(0, (above + tall + 7) * scale));
    }

    private const string BellWords = "Travel to a bell";

    /// <summary>The trip to a summoning bell, where retainers are called. On the way there it's Stop.</summary>
    /// <param name="at">Its upper left corner on the screen.</param>
    /// <param name="owner">Whose retainers have the pieces.</param>
    private void DrawBellTravel(Vector2 at, ulong owner)
    {
        var going = LifestreamTravel.IsTravellingToBell;
        var blocked = going ? null
            : plugin.BellBlocked ?? (owner == LoggedInCharacter ? null : $"A bell only calls your own retainers. Log in as {ShortNameOf(owner)} to travel to one.");
        ImGui.SetCursorScreenPos(at);
        using (ImRaii.Disabled(blocked is not null))
        using (going ? Theme.StopButton() : Theme.MainButton())
        {
            if (Widgets.TravelButton(going, TravelIcon, "##bell", BellWords))
            {
                if (going)
                {
                    LifestreamTravel.Stop();
                }
                else
                {
                    LifestreamTravel.StartToBell();
                }
            }
        }

#if QA_BUILD
        Qa.QaProbe.MarkItem("retrieve.bell", blocked is null ? "on" : "off");
#endif
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(going ? "Stop travelling"
                : blocked ?? $"Walks you to a summoning bell nearby. With none around, it teleports you to Limsa Lominsa first{(LifestreamTravel.BellFee is { } fee ? $", for {Figure(fee)} gil" : string.Empty)}.");
        }
    }

    // Collecting them is a step of the shopping run.
    private void DrawCollect(DecorProject? project, string words)
    {
        var collect = Widgets.Button(words);
#if TEST_COMMANDS
        Qa.TestHook.Press("retrieve.collect", ref collect);
#endif
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Opens the plan in Shopping: a trip collects from your retainers before it buys.");
        }

        if (collect)
        {
            OpenShoppingSource(ShoppingSource.Of(project), 1);
        }
    }

    private void DrawRetrieveFoot(bool any, int others)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (any)
        {
            Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
        }

        ImGui.Dummy(new Vector2(0, 10 * scale));
        using (plugin.Fonts.Note.Push())
        {
            if (any)
            {
                Widgets.WrappedText(Theme.Muted, "Pieces tick themselves off as you take them out.");
                if (!Features.AutomaticShopping)
                {
                    Widgets.WrappedText(Theme.Muted, "With automatic shopping on, a trip can collect them for you.");
                }
            }

            if (others > 0)
            {
                Widgets.WrappedText(Theme.Muted, $"{Figure(others)} more {(others == 1 ? "is" : "are")} with other characters' retainers and {(others == 1 ? "doesn't" : "don't")} count. Settings, Homes says what counts.");
            }
        }

        ImGui.Dummy(new Vector2(0, 12 * scale));
    }
}
