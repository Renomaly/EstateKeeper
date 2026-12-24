using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// What a project, or every project, already counts as owned but has to be taken out of a retainer or a storeroom first
/// (Renomaly approved the Daylight mock-ups, 2026-12-23). It reads the same figures as the furnishings and the trip's plan,
/// so it changes by itself when the pieces are seen somewhere else.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly string[] RetrievalViews = ["By place", "By furnishing"];

    // Whether the page for every project has a row for each furnishing instead of one for each place.
    private bool retrievalByItem;

    /// <summary>What every project has to retrieve, so one visit to a retainer can serve them all.</summary>
    private void DrawAllRetrieval()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var have = CurrentStock();
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var views = Widgets.TabsWidth(RetrievalViews, 18);
        var tall = 26.4f;
        if (listBeside)
        {
            // The header's title says what this is, so the line says how much.
            var pen = new Lettering(ImGui.GetWindowDrawList(), at);
            pen.Write(plugin.Fonts.Body, 0, 0, tall, Theme.Muted, pen.Fit(plugin.Fonts.Body, "One visit to a retainer can serve them all.", ((width - views) / scale) - 20));
        }
        else
        {
            tall = DrawOpenName("To retrieve", ((width - views) / scale) - 20);
        }

        if (have.From.Count > 0)
        {
            DrawRetrievalViews(at + new Vector2(width - views, -2 * scale));
        }

        ImGui.SetCursorScreenPos(at + new Vector2(0, (tall + (retrievalByItem ? 11 : 8)) * scale));
        var data = plugin.Store.Data;
        DrawRetrievalRows(have.From, have.Needs, null, p => data.DecorProjects.FirstOrDefault(d => d.Id == p)?.Name ?? "Unsorted wishlist");
    }

    /// <summary>What one project has to retrieve.</summary>
    private void DrawRetrieval(DecorProject? project, List<WishlistItem> items)
    {
        var lines = RetrievalLinesOf(project, items);
        DrawRetrievalRows(Retrieval.ByPlace(lines), lines, project, null);
    }

    /// <summary>Gets what a project's furnishings have to be fetched for, from the same figures its rows show.</summary>
    private List<RetrievalLine> RetrievalLinesOf(DecorProject? project, IEnumerable<WishlistItem> items) =>
        [.. items.Where(i => i.ItemId != 0).Select(i => (Item: i, Have: plugin.Plans.LineAlone(i).Availability))
            .Select(x => new RetrievalLine(project?.Id, x.Item.ItemId, x.Item.Name, x.Have.At(ProjectStep.Retrieve), x.Have.Missing, x.Have.Places))];

    private void DrawRetrievalViews(Vector2 at)
    {
        ImGui.SetCursorScreenPos(at);
        var view = retrievalByItem ? 1 : 0;
        if (Widgets.UnderlineTabs("retrieval-views", RetrievalViews, ref view, between: 18))
        {
            retrievalByItem = view == 1;
        }
    }

    /// <summary>Draws the places with what to take out of each, or the furnishings with where they are.</summary>
    /// <param name="places">What to fetch, by place.</param>
    /// <param name="lines">The furnishings it's for.</param>
    /// <param name="project">The one project it's for.</param>
    /// <param name="nameOf">Gets a project's name, when it's for all of them.</param>
    private void DrawRetrievalRows(IReadOnlyList<RetrievalPlace> places, List<RetrievalLine> lines, DecorProject? project, Func<Guid?, string>? nameOf)
    {
        var scale = ImGuiHelpers.GlobalScale;
        DrawScroll("##retrieval-rows", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight(), () =>
        {
            if (places.Count == 0)
            {
                ImGuiHelpers.ScaledDummy(22f);
                Widgets.CentredText(Theme.Muted, plugin.Configuration.DecorCountRetrieval
                    ? "Nothing to take out. Pieces that count as yours but are with a retainer or in a storeroom show here."
                    : "Pieces with your retainers and in storerooms don't count as yours, so there's nothing to take out. Settings, Decorate says what counts.");
            }
            else if (nameOf is not null && retrievalByItem)
            {
                DrawRetrievalByItem(places, nameOf);
            }
            else
            {
                for (var i = 0; i < places.Count; i++)
                {
                    DrawRetrievalPlace(places[i], project, nameOf, first: i == 0);
                }
            }

            ImGui.Dummy(new Vector2(0, 9 * scale));
            using (plugin.Fonts.Note.Push())
            {
                if (places.Count > 0)
                {
                    Widgets.WrappedText(Theme.Muted, "Pieces tick themselves off as you take them out. They count as yours already, so a shopping run won't buy them again.");
                    if (!Features.AutomaticShopping)
                    {
                        Widgets.WrappedText(Theme.Muted, "With automatic shopping on, a trip can collect them for you.");
                    }
                }

                // Other characters' retainers don't count unless the settings say so.
                if (!plugin.Configuration.DecorCountOtherCharacters && Retrieval.OtherCharacters(lines) is > 0 and var others)
                {
                    Widgets.WrappedText(Theme.Muted, $"{Figure(others)} more {(others == 1 ? "is" : "are")} with other characters' retainers and {(others == 1 ? "doesn't" : "don't")} count. Settings, Decorate says what counts.");
                }
            }

            ImGui.Dummy(new Vector2(0, 12 * scale));
        });
    }

    /// <summary>A retainer or a storeroom, and what to take out of it.</summary>
    private void DrawRetrievalPlace(RetrievalPlace place, DecorProject? project, Func<Guid?, string>? nameOf, bool first)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var stock = place.Stock;
        var retainer = stock.Place == StockPlace.Retainer;

        // The project's own storeroom needs no walk: the pieces are where they go.
        var here = !retainer && project?.EstateId is { } home && stock.EstateId == home;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var (above, tall) = (first ? 0 : 12, Theme.Display == DisplayOption.Minimal ? 30f : 36f);
        var pen = new Lettering(ImGui.GetWindowDrawList(), start + new Vector2(0, above * scale));
        var end = width;

        // Collecting them is a step of the shopping run, for one project's plan (Renomaly, 2026-12-18).
        const string Collect = "Collect them for me";
        if (first && retainer && nameOf is null && Features.AutomaticShopping && Widgets.ButtonWidth(Collect) / scale < width * 0.55f)
        {
            end -= Widgets.ButtonWidth(Collect) / scale;
            var button = ImGui.GetFrameHeight() / scale;
            tall = Math.Max(tall, button + 12);
            ImGui.SetCursorScreenPos(pen.At(end, (tall - button) / 2));
            if (Widgets.PrimaryButton(Collect))
            {
                OpenShoppingSource(ShoppingSource.Of(project), 1);
            }

#if QA_BUILD
            Qa.QaProbe.MarkItem("retrieval.collect");
#endif
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Opens the plan in Shopping: a trip collects from your retainers before it buys.");
            }

            end -= 16;
        }

        var name = Capitalised(new OwnedPlace(new StockLocation(stock, 1), OwnershipState.NeedsRetrieval).Words());
        var foot = pen.Foot(fonts.Stat, tall);
        var after = pen.Stand(fonts.Stat, 0, foot, Theme.Pale, pen.Fit(fonts.Stat, name, end * 0.6f));
        var about = $"{Figure(place.Total)} piece{(place.Total == 1 ? string.Empty : "s")}, {(here ? "already in this house" : retainer ? $"a retainer at any summoning bell, seen {SeenAgo(stock.SeenAt)}" : $"seen {SeenAgo(stock.SeenAt)}")}";
        var brief = $"{Figure(place.Total)} piece{(place.Total == 1 ? string.Empty : "s")}, seen {SeenAgo(stock.SeenAt)}";
        pen.Stand(fonts.Note, after + 10, foot, Theme.Muted, pen.FitParts(fonts.Note, pen.Width(fonts.Note, about) <= end - after - 10 ? about : brief, end - after - 10));
        ImGui.SetCursorScreenPos(pen.At(0, tall));

        foreach (var piece in place.Pieces)
        {
            var known = plugin.Furniture.Find(piece.ItemId);
            var note = nameOf is not null ? $"for {string.Join(", ", piece.Also.Prepend(piece.ProjectId).Select(nameOf))}"
                : piece.StillNeeded > 0 ? $"{Figure(piece.StillNeeded)} more to get" : "complete with these";
            var shared = piece.Also.Count > 0 ? "They count for more than one project, so one of them will still need some." : null;
            DrawFetchRow(known?.Icon ?? 0, piece.Name, known?.Category ?? string.Empty, piece.Pieces, note, shared);
        }
    }

    /// <summary>The same pieces with one row for each furnishing: where they all are.</summary>
    private void DrawRetrievalByItem(IReadOnlyList<RetrievalPlace> places, Func<Guid?, string> nameOf)
    {
        foreach (var (id, name, total, where) in Retrieval.ByItem(places))
        {
            var known = plugin.Furniture.Find(id);
            var from = Capitalised(string.Join(", ", where.Select(w => $"{(w.Stock.Place == StockPlace.Retainer ? w.Stock.Label : $"{w.Stock.Label}'s storeroom")} {Figure(w.Pieces)}")));
            var projects = places.SelectMany(p => p.Pieces).Where(p => p.ItemId == id).SelectMany(p => p.Also.Prepend(p.ProjectId)).Distinct().Select(nameOf);
            DrawFetchRow(known?.Icon ?? 0, name, known?.Category ?? string.Empty, total, from, $"For {string.Join(", ", projects)}");
        }
    }

    /// <summary>A furnishing to take out: its name with how many, and a few words at the right, or under it in a small window.</summary>
    private void DrawFetchRow(uint icon, string name, string kind, int pieces, string about, string? tip)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var narrow = SmallPage;
        var shape = OwnedShape.For(ImGui.GetContentRegionAvail().X / scale, narrow);
        var tall = shape.Height;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(shape.Width, tall) * scale;
        ImGui.Dummy(size);
        if (!ImGui.IsRectVisible(start, start + size))
        {
            return;
        }

        Widgets.Rule(start, size.X);
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        Widgets.PiecePicture(icon, pen.At(0, (tall - shape.Picture) / 2), shape.Picture * scale);
        var (strong, body) = tall < 30 ? (fonts.NoteStrong, fonts.Note) : (fonts.Medium, fonts.Body);
        var amount = $"×{Figure(pieces)}";
        var room = shape.Width - shape.Name - 9 - pen.Width(body, amount);
        var (top, line) = shape.TwoLines ? ((tall - 39.9f) / 2, 21f) : (0f, tall);
        var beside = shape.TwoLines ? string.Empty : pen.Fit(fonts.Note, about, Math.Max(60, room * 0.55f));
        var shown = pen.Fit(strong, name, room - (beside.Length > 0 ? pen.Width(fonts.Note, beside) + 14 : 0));
        pen.Write(body, pen.Write(strong, shape.Name, top, line, Theme.Text, shown) + 9, top, line, Theme.Muted, amount);
        if (shape.TwoLines)
        {
            beside = pen.Fit(fonts.Note, about, shape.Width - shape.Name);
            pen.Write(fonts.Note, shape.Name, top + line, 18.9f, Theme.Muted, beside);
        }
        else
        {
            pen.Right(fonts.Note, shape.Width, 0, tall, Theme.Muted, beside);
        }

        var more = new[] { shown == name ? null : name, beside == about ? null : about, tip }.OfType<string>().ToList();
        Tell(pen, shape.Name, shape.Width, tall, more.Count > 0 ? string.Join('\n', more) : null);
        if (OnRow(pen.At(0, 0), pen.At(shape.Picture, tall)))
        {
            DrawPiecePreview(name, icon, kind);
        }
    }
}
