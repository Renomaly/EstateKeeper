using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// Decorate's Retrieval view (Decorate and Shopping restructure, phase 4; Renomaly approved
/// estatekeeper/restructure/A-decorate-project-retrieval.png, 2026-12-18): what a project, or every project, already
/// counts as owned but has to be fetched from a retainer or a storeroom first. It reads the same availability as
/// Furnishings and the planner, so it updates by itself when the furnishing watcher sees the pieces move.
/// </summary>
internal sealed partial class MainWindow
{
    // How many rows a place shows before "+ N more".
    private const int RetrievalRows = 6;

    private bool retrievalByItem;
    private readonly HashSet<string> retrievalExpanded = [];

    /// <summary>Every Decorate project's retrieval in one view, so one retainer visit can serve every house.</summary>
    private void DrawAllRetrieval()
    {
        var data = plugin.Store.Data;
        var projects = data.DecorProjects.Where(p => !p.IsShoppingList).Select(p => (DecorProject?)p).Append(null).ToList();
        var lines = projects.SelectMany(p => RetrievalLinesOf(p, DecorProjects.ItemsOf(data.Wishlist, p?.Id, data.DecorProjects))).ToList();
        var names = projects.ToDictionary(p => p?.Id ?? Guid.Empty, p => p?.Name ?? "Unsorted wishlist");
        DrawRetrievalBody(null, lines, names);
    }

    /// <summary>One project's Retrieval view.</summary>
    private void DrawRetrieval(DecorProject? project, List<WishlistItem> items) =>
        DrawRetrievalBody(project, RetrievalLinesOf(project, items), null);

    /// <summary>Gets the pieces to fetch for a project's items, from the same lines Furnishings counts.</summary>
    private List<RetrievalLine> RetrievalLinesOf(DecorProject? project, IEnumerable<WishlistItem> items) =>
        [.. items.Where(i => i.ItemId != 0).Select(i => (Item: i, A: plugin.Plans.LineAlone(i).Availability))
            .Select(x => new RetrievalLine(project?.Id, x.Item.ItemId, x.Item.Name, x.A.ToRetrieve, x.A.Missing, x.A.Places))];

    private void DrawRetrievalBody(DecorProject? project, List<RetrievalLine> lines, Dictionary<Guid, string>? projectNames)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var places = Retrieval.ByPlace(lines);
        var pieces = places.Sum(p => p.Total);
        var items = places.SelectMany(p => p.Pieces).Select(p => p.ItemId).Distinct().Count();

        if (pieces == 0)
        {
            ImGuiHelpers.ScaledDummy(4f);
            Widgets.Hint(plugin.Configuration.DecorCountRetrieval
                ? "Nothing to retrieve. Pieces a project counts as owned but that sit with a retainer or in a storeroom show here."
                : "Pieces with your retainers and in storerooms don't count as owned, so there's nothing to retrieve (Settings › Decorate › What counts as owned).");
        }
        else
        {
            // "42 pieces to retrieve · 14 items · 3 places", the numbers in the stat font.
            void Stat(string number, string label, bool first)
            {
                if (!first)
                {
                    ImGui.SameLine(0, 18 * scale);
                }

                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(Theme.Text, number);
                }

                var baseline = ImGui.GetItemRectMax().Y - ImGui.GetTextLineHeight() - (2 * scale);
                ImGui.SameLine(0, 5 * scale);
                ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, baseline));
                ImGui.TextColored(Theme.Muted, label);
            }

            Stat(pieces.ToString("N0", CultureInfo.InvariantCulture), pieces == 1 ? "piece to retrieve" : "pieces to retrieve", true);
            Stat(items.ToString("N0", CultureInfo.InvariantCulture), items == 1 ? "item" : "items", false);
            Stat(places.Count.ToString("N0", CultureInfo.InvariantCulture), places.Count == 1 ? "place" : "places", false);
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Theme.Muted, "These already count as owned, so a shopping run won't buy them again. Take them out before you decorate.");
            ImGui.PopTextWrapPos();
            ImGuiHelpers.ScaledDummy(2f);

            ImGui.Dummy(Vector2.Zero);
            if (FilterChip("##retrieval-by-place", "Group by place", places.Count, !retrievalByItem))
            {
                retrievalByItem = false;
            }

            if (FilterChip("##retrieval-by-item", "Group by item", items, retrievalByItem))
            {
                retrievalByItem = true;
            }

            ImGuiHelpers.ScaledDummy(3f);
            if (retrievalByItem)
            {
                DrawRetrievalByItem(places);
            }
            else
            {
                foreach (var place in places)
                {
                    DrawRetrievalPlace(project, place, projectNames);
                }
            }
        }

        // Other characters' retainers aren't counted unless the settings say so; the view says where that's changed.
        var options = new AvailabilityOptions();
        if (plugin.Store.Data.Wishlist.FirstOrDefault() is { } any)
        {
            options = plugin.Plans.CountingOf(any);
        }

        if (!options.OtherCharactersCount && Retrieval.OtherCharacters(lines) is > 0 and var others)
        {
            DrawRetrievalNote($"{others:N0} piece{(others == 1 ? string.Empty : "s")} with other characters' retainers · not counted (Settings › Decorate › What counts as owned)");
        }

        // Collecting by itself is a Shopping run step, behind the beta (owner, 2026-12-18): greyed with the reason without it.
        if (pieces > 0 && projectNames is null)
        {
            ImGuiHelpers.ScaledDummy(2f);
            var on = Features.AutomaticShopping;
            using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(!on))
            {
                if (ImGui.Button("Collect automatically ›##retrieval-collect"))
                {
                    OpenShoppingSource(ShoppingSource.Of(project), 1);
                }
            }

            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Faint, on ? "in Shopping: the trip's plan collects these first" : "in Shopping, with automatic shopping (beta) on");
        }
    }

    /// <summary>One retainer or storeroom: what to take from it, and what each piece is for.</summary>
    private void DrawRetrievalPlace(DecorProject? project, RetrievalPlace place, Dictionary<Guid, string>? projectNames)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var stock = place.Stock;
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var pad = new Vector2(10, 7) * scale;
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);
        ImGui.SetCursorScreenPos(start + pad);
        ImGui.BeginGroup();

        var title = stock.Place == StockPlace.Retainer ? $"Retainer {stock.Label}" : $"Storeroom · {stock.Label}";
        ImGui.TextColored(Theme.Text, title);
        var seen = stock.Place == StockPlace.Retainer && stock.SeenAt != default ? $" · last seen {SeenAgo(stock.SeenAt)}" : string.Empty;
        ImGui.SameLine(0, 6 * scale);
        ImGui.TextColored(Theme.Muted, $"{place.Items:N0} item{(place.Items == 1 ? string.Empty : "s")} · {place.Total:N0} piece{(place.Total == 1 ? string.Empty : "s")}{seen}");

        var inner = width - (pad.X * 2);
        var expanded = retrievalExpanded.Contains(stock.Key);
        var shown = expanded ? place.Pieces : place.Pieces.Take(RetrievalRows);
        foreach (var piece in shown)
        {
            var rowY = ImGui.GetCursorScreenPos().Y;
            var name = projectNames is not null && piece.ProjectId is var id ? $"{piece.Name} · {projectNames.GetValueOrDefault(id ?? Guid.Empty, "Unsorted wishlist")}" : piece.Name;
            ImGui.TextColored(Theme.Text, FitText(name, inner * 0.55f));
            ImGui.SameLine(start.X + pad.X + (inner * 0.58f) - ImGui.GetWindowPos().X + ImGui.GetScrollX());
            ImGui.TextColored(Theme.Text, piece.Pieces.ToString("N0", CultureInfo.InvariantCulture));

            // What's left once these are in: still to get, or nothing because this storeroom is in the project's house.
            var here = stock.Place == StockPlace.Storeroom && project?.EstateId is { } estate && stock.EstateId == estate;
            var note = here ? "already in this house" : piece.StillNeeded > 0 ? $"still needed here: {piece.StillNeeded:N0}" : "complete once retrieved";
            var noteX = start.X + width - pad.X - ImGui.CalcTextSize(note).X;
            draw.AddText(new Vector2(noteX, rowY), ImGui.GetColorU32(Theme.Faint), note);
        }

        if (place.Pieces.Count > RetrievalRows)
        {
            var more = expanded ? "Show fewer" : $"+ {place.Pieces.Count - RetrievalRows:N0} more";
            using var id = Dalamud.Interface.Utility.Raii.ImRaii.PushId($"more-{stock.Key}");
            if (Widgets.LinkText(more))
            {
                if (!retrievalExpanded.Remove(stock.Key))
                {
                    retrievalExpanded.Add(stock.Key);
                }
            }
        }

        ImGui.EndGroup();
        var end = new Vector2(start.X + width, ImGui.GetItemRectMax().Y + pad.Y);
        draw.ChannelsSetCurrent(0);
        draw.AddRectFilled(start, end, ImGui.GetColorU32(Theme.Surface2), 6 * scale);
        draw.ChannelsMerge();
        ImGui.SetCursorScreenPos(new Vector2(start.X, end.Y));
        ImGuiHelpers.ScaledDummy(4f);
    }

    /// <summary>"Group by item": one row per item, with its places.</summary>
    private void DrawRetrievalByItem(IReadOnlyList<RetrievalPlace> places)
    {
        const ImGuiTableFlags Flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.NoSavedSettings;
        using var table = Dalamud.Interface.Utility.Raii.ImRaii.Table("##retrieval-items", 3, Flags);
        if (!table)
        {
            return;
        }

        var font = ImGui.GetFontSize();
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 0.9f);
        ImGui.TableSetupColumn("Pieces", ImGuiTableColumnFlags.WidthFixed, font * 4f);
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 1.1f);
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        ImGui.TableNextColumn();
        ImGui.TextColored(Theme.Faint, "Item");
        ImGui.TableNextColumn();
        RightAlign("Pieces", Theme.Faint);
        ImGui.TableNextColumn();
        ImGui.TextColored(Theme.Faint, "Where");
        foreach (var (_, name, total, where) in Retrieval.ByItem(places))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Text, name);
            ImGui.TableNextColumn();
            RightAlign(total.ToString("N0", CultureInfo.InvariantCulture), Theme.Text);
            ImGui.TableNextColumn();
            var text = string.Join(" · ", where.Select(w => $"{(w.Stock.Place == StockPlace.Retainer ? w.Stock.Label : $"{w.Stock.Label} storeroom")} {w.Pieces:N0}"));
            ImGui.TextColored(Theme.Muted, FitText(text, ImGui.GetContentRegionAvail().X));
            if (ImGui.IsItemHovered() && FitText(text, ImGui.GetContentRegionAvail().X) != text)
            {
                Widgets.Tooltip(text);
            }
        }
    }

    /// <summary>A faint framed note under the places.</summary>
    private static void DrawRetrievalNote(string text)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var pad = new Vector2(10, 6) * scale;
        ImGui.SetCursorScreenPos(start + pad);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - (pad.X * 2));
        ImGui.TextColored(Theme.Faint, text);
        ImGui.PopTextWrapPos();
        var end = new Vector2(start.X + width, ImGui.GetItemRectMax().Y + pad.Y);
        ImGui.GetWindowDrawList().AddRect(start, end, ImGui.GetColorU32(Theme.Border), 6 * scale);
        ImGui.SetCursorScreenPos(new Vector2(start.X, end.Y));
        ImGuiHelpers.ScaledDummy(2f);
    }

    private static string SeenAgo(DateTimeOffset at)
    {
        var age = DateTimeOffset.UtcNow - at;
        return age.TotalHours < 20 ? "today" : age.TotalDays < 1.5 ? "yesterday" : $"{age.TotalDays:0} days ago";
    }
}
