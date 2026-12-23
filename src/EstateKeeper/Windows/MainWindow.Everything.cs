using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// Everything the player owns (Renomaly approved the Daylight mock-ups, 2026-12-23): each furnishing EstateKeeper has seen
/// in bags, storerooms, homes and with retainers, how many there are, where, and when that was last seen.
/// </summary>
internal sealed partial class MainWindow
{
    // How long the figures of what is owned and what is to retrieve are kept.
    private const int StockAgainMs = 500;

    // A place that wasn't seen for longer may not hold what it did.
    private static readonly TimeSpan SeenLately = TimeSpan.FromDays(14);

    private static readonly string[] OwnedSorts = ["Furnishing", "Own", "Where", "Last seen"];

    private static readonly (string Name, Func<StockPlace, bool> Holds)[] OwnedPlaces =
    [
        ("Everywhere", _ => true),
        ("In bags", p => p == StockPlace.Bags),
        ("With retainers", p => p == StockPlace.Retainer),
        ("In storerooms", p => p == StockPlace.Storeroom),
        ("Placed in homes", p => p is StockPlace.PlacedIndoors or StockPlace.PlacedOutdoors),
    ];

    private string ownedSearch = string.Empty;
    private int ownedPlace;
    private string? ownedKind;
    private int ownedSort = 1;
    private bool ownedDown = true;
    private (List<OwnedRow> All, (string, string?, int, int, bool) Asked, List<OwnedRow> Rows)? ownedShown;
    private Stock stock = new(0, 0, 0, HeaderWords.Owned(0, 0, 0, 0), [], [], 0, [], HeaderWords.ToRetrieve(0, 0, 0, 0));

    /// <summary>What is owned and what every project has to retrieve, for the lists, the links and the headers.</summary>
    /// <param name="At">When it was worked out, in the system's ticks.</param>
    /// <param name="Plans">The plans it was worked out for.</param>
    /// <param name="Pieces">Every piece.</param>
    /// <param name="Words">The header's words for them.</param>
    /// <param name="Rows">Every furnishing.</param>
    /// <param name="Needs">What every project counts as owned.</param>
    /// <param name="ToRetrieve">How many of those pieces have to be retrieved. One that two projects count is one piece.</param>
    /// <param name="From">Where they are.</param>
    /// <param name="RetrieveWords">The header's words for them.</param>
    private sealed record Stock(long At, long Plans, int Pieces, HeaderWords Words, List<OwnedRow> Rows, List<RetrievalLine> Needs, int ToRetrieve, IReadOnlyList<RetrievalPlace> From, HeaderWords RetrieveWords);

    /// <summary>A furnishing the player owns.</summary>
    /// <param name="itemId">The furnishing.</param>
    /// <param name="name">Its name.</param>
    /// <param name="icon">Its picture.</param>
    /// <param name="kind">What kind it is.</param>
    /// <param name="spare">How many more there are than every project and wish needs.</param>
    /// <param name="places">Where they are, the most first.</param>
    private sealed class OwnedRow(uint itemId, string name, uint icon, string kind, int spare, IReadOnlyList<StockLocation> places)
    {
        public string Name { get; } = name;

        public uint Icon { get; } = icon;

        public string Kind { get; } = kind;

        public int Spare { get; } = spare;

        public IReadOnlyList<StockLocation> Places { get; } = places;

        /// <summary>Gets how many there are.</summary>
        public int Count { get; } = places.Sum(p => p.Count);

        /// <summary>Gets where they are in a few words.</summary>
        public string Where { get; } = FurnishingInventory.Brief(places, Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0);

        /// <summary>Gets when the place that wasn't seen for longest was.</summary>
        public DateTimeOffset Seen { get; } = places.Min(p => p.Stock.SeenAt);

        /// <summary>Gets the row with only some of its places.</summary>
        public OwnedRow In(Func<StockPlace, bool> holds) => new(itemId, Name, Icon, Kind, Spare, [.. Places.Where(p => holds(p.Stock.Place))]);
    }

    /// <summary>Works out what is owned and what is to retrieve, twice a second and after every change to a list.</summary>
    private Stock CurrentStock()
    {
        var (now, plans) = (Environment.TickCount64, plugin.Plans.Generation);
        if (!plugin.CatalogsReady || (stock.At > 0 && now - stock.At < StockAgainMs && stock.Plans == plans))
        {
            return stock;
        }

        var data = plugin.Store.Data;
        var wanted = data.Wishlist.GroupBy(w => w.ItemId).ToDictionary(g => g.Key, g => g.Sum(w => w.Quantity));
        var places = new Dictionary<uint, List<StockLocation>>();
        foreach (var place in data.Furnishings)
        {
            foreach (var (item, count) in place.Items.Where(i => i.Value > 0))
            {
                if (!places.TryGetValue(item, out var some))
                {
                    places[item] = some = [];
                }

                some.Add(new StockLocation(place, count));
            }
        }

        List<OwnedRow> rows = [];
        foreach (var (item, where) in places)
        {
            if (plugin.Furniture.Find(item) is { } known)
            {
                var spare = wanted.TryGetValue(item, out var want) ? Math.Max(0, where.Sum(p => p.Count) - want) : 0;
                rows.Add(new OwnedRow(item, known.Name, known.Icon, known.Category, spare, [.. where.OrderByDescending(p => p.Count).ThenBy(p => p.Stock.Label, StringComparer.OrdinalIgnoreCase)]));
            }
        }

        var pieces = rows.Sum(r => r.Count);
        var holders = rows.SelectMany(r => r.Places).Select(p => p.Stock).Distinct().ToList();
        var words = HeaderWords.Owned(
            pieces,
            rows.Count,
            holders.Where(s => s.Place == StockPlace.Bags).Select(s => s.CharacterId).Distinct().Count(),
            holders.Count(s => s.Place == StockPlace.Retainer));

        var lines = data.DecorProjects.Where(p => !p.IsShoppingList).Append(null).SelectMany(p => RetrievalLinesOf(p, DecorProjects.ItemsOf(data.Wishlist, p?.Id, data.DecorProjects))).ToList();
        var from = Retrieval.ByPlace(lines);
        var pending = from.Sum(p => p.Total);
        var retrieve = HeaderWords.ToRetrieve(
            pending,
            lines.Where(l => l.ToRetrieve > 0).Select(l => l.ProjectId).Distinct().Count(),
            from.Count(p => p.Stock.Place == StockPlace.Retainer),
            from.Count(p => p.Stock.Place == StockPlace.Storeroom));
        return stock = new Stock(now, plans, pieces, words, rows, lines, pending, from, retrieve);
    }

    private void DrawEverythingOwned()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var all = CurrentStock().Rows;
        if (!listBeside)
        {
            // Beside the list the header's title is enough.
            var at = ImGui.GetCursorScreenPos();
            var tall = DrawOpenName("Everything you own", ImGui.GetContentRegionAvail().X / scale);
            ImGui.SetCursorScreenPos(at + new Vector2(0, (tall + 7) * scale));
        }

        if (all.Count == 0)
        {
            ImGuiHelpers.ScaledDummy(22f);
            Widgets.CentredText(Theme.Muted, "Nothing seen yet. EstateKeeper counts your furnishings as it sees them: go into your house and open its storeroom, stand in its yard, open your bags, or call a retainer. It reads nothing from other players.");
            return;
        }

        // Only kinds there are, and only what's in the chosen place.
        List<string> kinds = [.. all.Select(r => r.Kind).Distinct().Order(StringComparer.OrdinalIgnoreCase)];
        ownedKind = ownedKind is { } old && kinds.Contains(old) ? old : null;
        var rows = ShownOwned(all);
        var narrow = SmallPage;
        var width = ImGui.GetContentRegionAvail().X / scale;
        DrawListBar(
            "owned",
            width,
            narrow,
            290,
            room =>
            {
                ImGui.SetNextItemWidth(room);
                Widgets.SearchField("##owned-search", "Search what you own", ref ownedSearch, 60);
#if QA_BUILD
                Qa.QaProbe.MarkItem("owned.search");
#endif
            },
            new([], 0, _ => { }),
            [
                new("kind", "Kind", ["All kinds", .. kinds], ownedKind is null ? 0 : kinds.IndexOf(ownedKind) + 1, i => ownedKind = i == 0 ? null : kinds[i - 1]),
                new("place", "Where", [.. OwnedPlaces.Select(p => p.Name)], ownedPlace, i => ownedPlace = i),
            ],
            new(OwnedSorts, ownedSort, ownedDown, SortOwned));
        var shape = OwnedShape.For(width, narrow);
        if (!narrow)
        {
            DrawOwnedHeadings(shape);
        }

        DrawScroll("##owned-rows", ImGui.GetWindowPos().Y + ImGui.GetWindowHeight(), () =>
        {
            foreach (var row in rows)
            {
                DrawOwnedRow(row, shape);
            }

            if (rows.Count == 0)
            {
                ImGuiHelpers.ScaledDummy(22f);
                Widgets.CentredText(Theme.Muted, "Nothing you own matches.");
            }
            else
            {
                Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
            }

            ImGui.Dummy(new Vector2(0, 9 * scale));
            using (plugin.Fonts.Note.Push())
            {
                Widgets.WrappedText(Theme.Muted, "Counted as you open your bags, retainers and storerooms, and while you're at your homes.");
            }

            ImGui.Dummy(new Vector2(0, 12 * scale));
        });
    }

    /// <summary>Gets the rows that the search and the choices show, in order. They're kept until one of those changes.</summary>
    private List<OwnedRow> ShownOwned(List<OwnedRow> all)
    {
        var asked = (ownedSearch, ownedKind, ownedPlace, ownedSort, ownedDown);
        if (ownedShown is { } last && last.All == all && last.Asked == asked)
        {
            return last.Rows;
        }

        var holds = OwnedPlaces[ownedPlace].Holds;
        var words = ownedSearch.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var some = all
            .Where(r => (ownedKind is null || r.Kind == ownedKind) && Array.TrueForAll(words, w => r.Name.Contains(w, StringComparison.OrdinalIgnoreCase)) && r.Places.Any(p => holds(p.Stock.Place)))
            .Select(r => ownedPlace == 0 ? r : r.In(holds))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase);
        List<OwnedRow> rows = (ownedSort, ownedDown) switch
        {
            (0, true) => [.. some.Reverse()],
            (0, false) => [.. some],
            (1, true) => [.. some.OrderByDescending(r => r.Count)],
            (1, false) => [.. some.OrderBy(r => r.Count)],
            (2, true) => [.. some.OrderByDescending(r => r.Where, StringComparer.OrdinalIgnoreCase)],
            (2, false) => [.. some.OrderBy(r => r.Where, StringComparer.OrdinalIgnoreCase)],
            (_, true) => [.. some.OrderByDescending(r => r.Seen)],
            _ => [.. some.OrderBy(r => r.Seen)],
        };
        ownedShown = (all, asked, rows);
        return rows;
    }

    private void SortOwned(int by)
    {
        // Counts start with the most, names with A, and dates with the ones not seen for longest.
        ownedDown = by == ownedSort ? !ownedDown : by == 1;
        ownedSort = by;
    }

    /// <summary>Where a row's parts go, at 100% UI scale and counted from the row's left.</summary>
    private readonly record struct OwnedShape(bool Narrow, bool TwoLines, float Width, float Height, float Picture, float Name, float Own, float Where)
    {
        public static OwnedShape For(float width, bool narrow)
        {
            var (row, side) = (narrow, Theme.Display) switch
            {
                (false, DisplayOption.Immersive) => (42f, 34f),
                (false, DisplayOption.Compact) => (36f, 28f),
                (false, _) => (28f, 22f),
                (true, DisplayOption.Immersive) => (50f, 36f),
                (true, DisplayOption.Compact) => (42f, 28f),
                _ => (34f, 22f),
            };
            var own = MathF.Round(width * 0.42f);
            return new OwnedShape(narrow, row >= 50, width, row, side, side + (narrow ? 11 : 14), own, own + 14);
        }
    }

    private void DrawOwnedHeadings(in OwnedShape shape)
    {
        var tall = shape.Height < 30 ? 22f : 26f;
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        Heading(0, shape.Name, false);
        Heading(1, shape.Own, true);
        Heading(2, shape.Where, false);
        Heading(3, shape.Width, true);
        ImGui.SetCursorScreenPos(start + new Vector2(0, tall * ImGuiHelpers.GlobalScale));

        void Heading(int by, float at, bool right)
        {
            if (DrawSortHeading(pen, $"owned.sort.{OwnedSorts[by]}", OwnedSorts[by], at, right, tall, ownedSort == by, ownedDown))
            {
                SortOwned(by);
            }
        }
    }

    private void DrawOwnedRow(OwnedRow row, in OwnedShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(shape.Width, shape.Height) * scale;
        ImGui.Dummy(size);
        if (!ImGui.IsRectVisible(start, start + size))
        {
            return;
        }

        Widgets.Rule(start, size.X);
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var tall = shape.Height;
        Widgets.PiecePicture(row.Icon, pen.At(0, (tall - shape.Picture) / 2), shape.Picture * scale);
        var old = DateTimeOffset.UtcNow - row.Seen > SeenLately;
        var seen = SeenAgo(row.Seen);
        var exact = $"{FurnishingInventory.Describe(row.Places)}.";
        var spare = row.Spare > 0 ? $"{Figure(row.Spare)} spare" : null;
        if (shape.Narrow)
        {
            var end = pen.Right(fonts.Stat, shape.Width, 0, tall, Theme.Text, Figure(row.Count)) - 10;
            if (old)
            {
                end = pen.Right(fonts.Note, end, 0, tall, Theme.Caution, seen) - 10;
            }
            else if (spare is not null)
            {
                end = pen.Right(fonts.Note, end, 0, tall, Theme.Muted, spare) - 10;
            }

            var top = shape.TwoLines ? (tall - 39.9f) / 2 : 0;
            var line = shape.TwoLines ? 21 : tall;
            var name = pen.Fit(fonts.Strong, row.Name, end - shape.Name);
            var after = pen.Write(fonts.Strong, shape.Name, top, line, Theme.Text, name);
            if (shape.TwoLines)
            {
                pen.Write(fonts.Note, shape.Name, top + line, 18.9f, Theme.Muted, pen.Fit(fonts.Note, row.Where, end - shape.Name));
            }
            else if (end - after > 70)
            {
                pen.Write(fonts.Note, after + 9, 0, tall, Theme.Muted, pen.Fit(fonts.Note, row.Where, end - after - 9));
            }

            Tell(pen, shape.Name, shape.Width, tall, $"{(name == row.Name ? string.Empty : $"{row.Name}\n")}{exact}\nLast seen {seen}.");
        }
        else
        {
            var dense = tall < 30;
            var strong = dense ? fonts.NoteStrong : fonts.Medium;
            var end = shape.Own - 46;
            var name = pen.Fit(strong, row.Name, end - shape.Name);
            var after = pen.Write(strong, shape.Name, 0, tall, Theme.Text, name);
            if (spare is not null && after + 9 + pen.Width(fonts.Note, spare) <= end)
            {
                pen.Write(fonts.Note, after + 9, 0, tall, Theme.Muted, spare);
            }

            Tell(pen, shape.Name, end, tall, string.Join('\n', new[] { name == row.Name ? null : row.Name, spare is null ? null : $"{spare}: you own more than your projects need." }.OfType<string>()) is { Length: > 0 } tip ? tip : null);
            pen.Right(dense ? fonts.NoteStrong : fonts.Strong, shape.Own, 0, tall, Theme.Text, Figure(row.Count));
            var left = pen.Right(fonts.Note, shape.Width, 0, tall, old ? Theme.Caution : Theme.Muted, seen);
            Tell(pen, left, shape.Width, tall, old ? "It may have changed since. Open the place again to count it." : null);
            pen.Write(fonts.Note, shape.Where, 0, tall, Theme.Muted, pen.Fit(fonts.Note, row.Where, shape.Width - 110 - shape.Where));
            Tell(pen, shape.Where, shape.Width - 110, tall, exact);
        }

        if (OnRow(pen.At(0, 0), pen.At(shape.Picture, tall)))
        {
            DrawPiecePreview(row.Name, row.Icon, row.Kind);
        }
    }

    private static string SeenAgo(DateTimeOffset at)
    {
        var age = DateTimeOffset.UtcNow - at;
        return age.TotalHours < 20 ? "today" : age.TotalDays < 1.5 ? "yesterday" : $"{age.TotalDays:0} days ago";
    }
}
