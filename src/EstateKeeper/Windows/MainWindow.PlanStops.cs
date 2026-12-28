using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// The stops of a plan, in the order a run takes them: the retainers, merchants, exchanges, then each data centre's
/// worlds. A click opens a stop to its pieces, which can be left out one by one. What the trip doesn't buy, and why,
/// stands in a last row (Renomaly approved the Daylight mock-ups, 2026-12-23).
/// </summary>
internal sealed partial class MainWindow
{
    private enum StopKind
    {
        Retainers,
        Merchant,
        Exchange,
        World,
    }

    /// <summary>Some of an item that a stop buys.</summary>
    /// <param name="ItemId">The item.</param>
    /// <param name="Need">What the run buys it as: the item, or its high quality when it buys both (<see cref="MixedQuality"/>).</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Quantity">How many.</param>
    /// <param name="Each">What one costs, with tax.</param>
    /// <param name="Total">What they cost, with tax.</param>
    /// <param name="Currency">The currency the costs are in, or null for gil.</param>
    private sealed record StopPiece(uint ItemId, uint Need, string Name, int Quantity, long Each, long Total, string? Currency = null)
    {
        /// <summary>Gets or sets which lists it's for, when the trip shops for several.</summary>
        public string? For { get; set; }
    }

    /// <summary>One stop of a trip.</summary>
    private sealed record PlanStop(StopKind Kind, string Key, string Name, IReadOnlyList<StopPiece> Pieces)
    {
        /// <summary>Gets a few words after its name.</summary>
        public string Note { get; init; } = string.Empty;

        /// <summary>Gets fewer words for where those don't fit.</summary>
        public string Brief { get; init; } = string.Empty;

        /// <summary>Gets the line over it: the data centre it's the first world of.</summary>
        public string? Heading { get; init; }

        /// <summary>Gets a value indicating whether the player changes data centre to get there.</summary>
        public bool Transfer { get; init; }

        /// <summary>Gets the merchant or exchange, for the map.</summary>
        public ItemSources.Vendor? Vendor { get; init; }
    }

    /// <summary>A plan as its stops. It's made once for each plan the planner hands out.</summary>
    private sealed record PlannedTrip(ShoppingPlanner.View View, IReadOnlyList<PlanStop> Stops);

    /// <summary>
    /// Where a stop's parts go, at 100% UI scale and counted from the row's left. The number stands in a disc, pictures
    /// and gil end against their right edges.
    /// </summary>
    private readonly record struct StopShape(bool Narrow, float Width, float Height, float Disc, float Name, float Picture, int Pictures, float PicturesEnd, float GilEnd, float Heading, float Row)
    {
        /// <summary>Gets the shape for the room there is and the player's display option.</summary>
        public static StopShape For(float width, bool narrow)
        {
            var plain = Theme.Display == DisplayOption.Minimal;
            var (tall, disc, name, picture, heading, row) = (plain, narrow) switch
            {
                (true, true) => (36f, 22f, 32f, 24f, 24f, 28f),
                (true, false) => (32f, 22f, 32f, 22f, 24f, 28f),
                (false, true) => (44f, 26f, 38f, 28f, 28f, 32f),
                _ => (40f, 26f, 38f, 30f, 30f, 32f),
            };
            return narrow
                ? new StopShape(true, width, tall, disc, name, picture, 2, width - 108, width, heading, row)
                : new StopShape(false, width, tall, disc, name, picture, 3, width - 228, width - 104, heading, row);
        }

        /// <summary>Gets where a piece's own parts start: its tick, its picture and its name.</summary>
        public (float Tick, float Picture, float Name) Piece => (Name, Name + 28, Name + 62);

        /// <summary>Gets the most room an amount gets. A currency has a longer name than a coin, and gil can be written shorter.</summary>
        public float MostFor(string? currency) => currency is null ? 112 : Narrow ? 150 : 200;

        /// <summary>Gets where what stands before an amount ends: further left before a wide one.</summary>
        public float Before(float amount) => Math.Min(PicturesEnd, GilEnd - amount - 12);
    }

    private readonly HashSet<string> openStops = new(StringComparer.OrdinalIgnoreCase);

    // Pieces left out while their stop was open: they stay in it, dimmed, so the tick can be put back where it was.
    private readonly Dictionary<(string Selection, uint Need), (string Stop, StopPiece Piece)> leftOutAt = [];

    private PlannedTrip? planTrip;

    /// <summary>Gets the plan's stops. While another plan is worked out, that's the last one for the same lists, or null.</summary>
    private PlannedTrip? TripOf(List<SourceItems> sources, ShoppingPlanner.View view)
    {
        if (view.Planning)
        {
            return planTrip?.View.Key == view.Key ? planTrip : null;
        }

        if (!ReferenceEquals(planTrip?.View, view))
        {
            planTrip = MakeTrip(sources, view);
        }

        return planTrip;
    }

    private bool CollectsFirst => plugin.Configuration.ShoppingCollectFromRetainers && Features.AutomaticShopping;

    // Whether the run makes the stop: it only goes to the retainers itself when the player lets it.
    private bool OnTrip(PlanStop stop) => stop.Kind != StopKind.Retainers || CollectsFirst;

    private PlannedTrip MakeTrip(List<SourceItems> sources, ShoppingPlanner.View view)
    {
        var plan = view.Run;
        List<PlanStop> stops = [];
        if (view.CollectAll.Count > 0)
        {
            stops.Add(RetainersStop(view));
        }

        foreach (var shop in plan.Merchants.Stops.GroupBy(s => (s.Vendor.Vendor.Name, s.Vendor.Vendor.Place, s.Vendor.Vendor.Territory)))
        {
            var vendor = shop.First().Vendor.Vendor;
            stops.Add(new PlanStop(StopKind.Merchant, $"merchant:{vendor.Name}:{vendor.Place}", vendor.Name, Sorted(shop.SelectMany(s => s.Items)
                .Select(i => new StopPiece(i.ItemId, i.ItemId, i.Name, i.Quantity, i.UnitPrice, i.Total)))) { Note = vendor.Place, Vendor = vendor });
        }

        // Tomestone and scrip exchanges, paid in their own currency.
        foreach (var shop in plan.Exchanges.Stops.GroupBy(s => (s.Vendor.Vendor.Name, s.Vendor.Vendor.Place, s.Vendor.Vendor.Territory)))
        {
            var vendor = shop.First().Vendor.Vendor;
            stops.Add(new PlanStop(StopKind.Exchange, $"exchange:{vendor.Name}:{vendor.Place}", vendor.Name, Sorted(shop.SelectMany(s => s.Items
                .Select(i => new StopPiece(i.ItemId, i.ItemId, i.Name, i.Quantity, i.UnitPrice, i.Total, s.Vendor.CurrencyName ?? "currency"))))) { Note = vendor.Place, Vendor = vendor });
        }

        AddWorlds(stops, view);

        // Which list each piece is for, when the trip shops for several: the first list ticked is filled first.
        if (view.Lists.Count > 1)
        {
            var names = view.Lists
                .Select(id => (Id: id ?? Guid.Empty, sources.FirstOrDefault(s => s.Project?.Id == id)?.Name))
                .Where(l => l.Name is not null).ToDictionary(l => l.Id, l => l.Name);
            var bought = stops.Where(s => s.Kind != StopKind.Retainers).SelectMany(s => s.Pieces).ToList();
            var lists = RunShares.Along(view.Shares, bought.Select(p => (p.Need, p.Quantity)));
            for (var i = 0; i < bought.Count; i++)
            {
                var wants = lists[i].Select(w => (Name: names.GetValueOrDefault(w.ProjectId ?? Guid.Empty), w.Quantity)).Where(w => w.Name is not null).ToList();
                bought[i].For = wants.Count == 0 ? null : wants.Count == 1 ? wants[0].Name : string.Join(", ", wants.Select(w => $"{w.Name} ×{w.Quantity}"));
            }
        }

        return new PlannedTrip(view, stops);
    }

    // The dearest first: that's what a stop is mostly about.
    private static IReadOnlyList<StopPiece> Sorted(IEnumerable<StopPiece> pieces) => [.. pieces.OrderByDescending(p => p.Total).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>
    /// "Retrieve from retainers" (plan Phase 7; Renomaly approved estatekeeper/retainer-collect-concept.png, 2026-12-15):
    /// the pieces the lists need that a retainer was last seen holding.
    /// </summary>
    private static PlanStop RetainersStop(ShoppingPlanner.View view)
    {
        var own = view.CollectAll.Where(c => !view.BuyInstead.Contains(c.ItemId)).ToList();
        var pieces = own.Sum(c => c.Quantity);
        var names = own.Select(c => c.Retainer).Distinct().ToList();
        var who = names.Count switch { 0 => string.Empty, 1 => names[0], 2 => $"{names[0]} and {names[1]}", _ => $"{names.Count} retainers" };
        return new PlanStop(StopKind.Retainers, "collect:retainers", "Retrieve from retainers", [.. view.CollectAll
            .GroupBy(c => c.ItemId)
            .OrderByDescending(g => g.Sum(c => c.Quantity))
            .Select(g => new StopPiece(g.Key, g.Key, g.First().Name, g.Sum(c => c.Quantity), 0, 0))])
        {
            Note = pieces == 0 ? "nothing to retrieve" : $"{who}, {Figure(pieces)} piece{(pieces == 1 ? string.Empty : "s")} you already own",
            Brief = who,
        };
    }

    // The worlds in the order the run visits them, with a line over the first of each data centre.
    private void AddWorlds(List<PlanStop> stops, ShoppingPlanner.View view)
    {
        var home = view.Home.Length > 0 ? plugin.Worlds.DataCenterOf(view.Home) : string.Empty;
        var previous = view.Current.Length > 0 ? plugin.Worlds.DataCenterOf(view.Current) : home;
        var first = true;
        foreach (var world in view.Run.Market)
        {
            var centre = world.DataCentre;
            var moves = !centre.Equals(previous, StringComparison.OrdinalIgnoreCase);
            var own = centre.Equals(home, StringComparison.OrdinalIgnoreCase);
            var heading = !first && !moves ? null
                : moves ? $"Transfer to {centre}{(own ? ", your data centre" : string.Empty)}"
                : own ? $"{centre}, your data centre" : $"{centre}, where you are";
            (first, previous) = (false, centre);

            var lines = view.Route?.Stops.FirstOrDefault(s => s.World.Equals(world.World, StringComparison.OrdinalIgnoreCase))?.Lines;
            var pieces = Sorted(world.Items.Select(i =>
            {
                var cost = lines?.FirstOrDefault(l => l.ItemId == i.Key)?.Cost ?? i.TotalWithTax;
                return new StopPiece(i.ItemId, i.Key, i.Name, i.Quantity, i.Quantity > 0 ? (long)Math.Round(cost / (double)i.Quantity) : 0, cost);
            }));
            var count = pieces.Sum(p => p.Quantity);
            stops.Add(new PlanStop(StopKind.World, $"world:{world.World}", world.World, pieces)
            {
                Note = world.World.Equals(view.Current, StringComparison.OrdinalIgnoreCase) ? "you are here"
                    : world.World.Equals(view.Home, StringComparison.OrdinalIgnoreCase) ? "your world"
                    : $"{Figure(count)} piece{(count == 1 ? string.Empty : "s")}",
                Heading = heading,
                Transfer = moves,
            });
        }
    }

    private void DrawPlanStops(List<SourceItems> sources, PlannedTrip? trip)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var width = ImGui.GetContentRegionAvail().X;
        var shape = StopShape.For(width / scale, SmallPage);
        if (trip is null)
        {
            Widgets.Rule(ImGui.GetCursorScreenPos(), width);
            ImGuiHelpers.ScaledDummy(26f);
            Widgets.CentredText(Theme.Muted, "Working out the route");
            return;
        }

        var number = 0;
        foreach (var stop in trip.Stops)
        {
            if (stop.Heading is { } heading)
            {
                DrawStopHeading(heading, stop.Transfer, shape);
            }

            var counts = OnTrip(stop);
            if (counts)
            {
                number++;
            }

            if (!DrawStop(stop, counts ? number : null, trip.View, shape))
            {
                continue;
            }

            if (stop.Kind == StopKind.Retainers)
            {
                DrawCollectPieces(sources, trip.View, shape);
            }
            else
            {
                DrawStopPieces(sources, stop, trip.View, shape);
            }
        }

        var rest = RestOf(trip);
        if (trip.Stops.Count == 0 && rest.Count == 0)
        {
            Widgets.Rule(ImGui.GetCursorScreenPos(), width);
            ImGuiHelpers.ScaledDummy(26f);
            Widgets.CentredText(Theme.Muted, "Nothing left to buy: you have everything for this.");
            return;
        }

        if (rest.Count > 0)
        {
            DrawRest(sources, rest, trip.View, shape);
        }

        Widgets.Rule(ImGui.GetCursorScreenPos(), width);
    }

    /// <summary>The line over a data centre's worlds, with a ship when the trip has to go there.</summary>
    private void DrawStopHeading(string words, bool transfer, in StopShape shape)
    {
        var at = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        if (transfer)
        {
            pen.Icon(FontAwesomeIcon.Ship, shape.Disc / 2, shape.Heading / 2, 14, Theme.Muted);
        }

        pen.Write(plugin.Fonts.Note, shape.Name - 2, 0, shape.Heading, Theme.Muted, words);
        ImGui.SetCursorScreenPos(at + new Vector2(0, shape.Heading * ImGuiHelpers.GlobalScale));
    }

    /// <summary>A stop's row. Returns whether it's open.</summary>
    private bool DrawStop(PlanStop stop, int? number, ShoppingPlanner.View view, in StopShape shape)
    {
        const string collect = "Collect now";
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var collects = stop.Kind == StopKind.Retainers;
        var link = collects && !shape.Narrow ? Widgets.LinkWidth(collect) / scale : 0;
        var (open, start, pen) = DrawOpenRow(stop.Key, $"plan.stop.{stop.Key}", shape, link > 0 ? link + 12 : 0);
        if (pen is null)
        {
            return open;
        }

        ImGui.GetWindowDrawList().AddCircleFilled(pen.At(shape.Disc / 2, shape.Height / 2), shape.Disc / 2 * scale, ImGui.GetColorU32(Theme.Surface), 32);
        if (number is { } n)
        {
            var digits = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            pen.Write(fonts.NoteStrong, (shape.Disc - pen.Width(fonts.NoteStrong, digits)) / 2, 0, shape.Height, Theme.Text, digits);
        }
        else
        {
            pen.Icon(FontAwesomeIcon.ConciergeBell, shape.Disc / 2, shape.Height / 2, 12, Theme.Muted);
        }

        // The gil, or what the exchange takes.
        var pieces = stop.Pieces.Where(p => !LeftOutNow(p.ItemId)).ToList();
        var before = shape.PicturesEnd;
        if (collects)
        {
            pen.Right(fonts.Body, shape.GilEnd, 0, shape.Height, Theme.Muted, "no gil");
        }
        else
        {
            var paid = pieces.GroupBy(p => p.Currency).Select(g => (Currency: g.Key, Total: g.Sum(p => p.Total))).ToList();
            var text = paid.Count == 1 ? Priced(pen, fonts.Strong, paid[0].Total, paid[0].Currency, shape.MostFor(paid[0].Currency))
                : pen.Fit(fonts.Strong, string.Join(", ", paid.Select(p => $"{Figure(p.Total)} {p.Currency}")), shape.MostFor(string.Empty));
            pen.Right(fonts.Strong, shape.GilEnd, 0, shape.Height, stop.Kind == StopKind.Exchange ? CurrencyBlue : Theme.Text, text);
            before = shape.Before(pen.Width(fonts.Strong, text));
        }

        // Up to three pictures of what it buys, until it's open and its pieces show. They give way to the name.
        const float Between = 5;
        var shown = open ? [] : pieces.DistinctBy(p => p.ItemId).Take(shape.Pictures).ToList();
        var name = pen.Width(fonts.Strong, stop.Name);
        while (shown.Count > 0 && shape.Name + name + 12 > PicturesFrom(shown.Count, shape, before))
        {
            shown.RemoveAt(shown.Count - 1);
        }

        var x = PicturesFrom(shown.Count, shape, before);
        var end = shown.Count > 0 ? x - 12 : before;
        foreach (var piece in shown)
        {
            var top = (shape.Height - shape.Picture) / 2;
            Widgets.PiecePicture(IconOf(piece.ItemId), pen.At(x, top), shape.Picture * scale);
            if (OnRow(pen.At(x, top), pen.At(x + shape.Picture, top + shape.Picture)))
            {
                DrawPiecePreview(piece.Name, IconOf(piece.ItemId), $"×{Figure(piece.Quantity)}");
            }

            x += shape.Picture + Between;
        }

        // The name, then as many words after it as there's room for.
        var fits = pen.Fit(fonts.Strong, stop.Name, end - shape.Name);
        var after = pen.Write(fonts.Strong, shape.Name, 0, shape.Height, Theme.Text, fits) + 8;
        var note = new[] { stop.Note, stop.Brief }.FirstOrDefault(t => t.Length > 0 && after + pen.Width(fonts.Note, t) <= end);
        if (note is not null)
        {
            after = pen.Write(fonts.Note, after, 0, shape.Height, Theme.Muted, note) + 8;
        }

        var old = stop.Kind == StopKind.World && pieces.Exists(p => view.OldPrices.ContainsKey((stop.Name, p.ItemId)));
        if (old && note is not null && new[] { "prices seen over a day ago", "seen over a day ago" }.FirstOrDefault(t => after + pen.Width(fonts.Note, t) <= end) is { } seen)
        {
            after = pen.Write(fonts.Note, after, 0, shape.Height, Theme.Muted, seen) + 8;
        }

        if (fits != stop.Name || (note != stop.Note && stop.Note.Length > 0))
        {
            Tell(pen, shape.Name, after - 8, shape.Height, stop.Note.Length > 0 ? $"{stop.Name}, {stop.Note}" : stop.Name);
        }

        if (link > 0)
        {
            ImGui.SetCursorScreenPos(pen.At(shape.Width - link, (shape.Height - 21) / 2));
            DrawCollectNow(view, collect);
        }
        else if (!shape.Narrow)
        {
            DrawFoldArrow(pen, shape.Width - 7, shape.Height / 2, open);
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, shape.Height * scale));
        return open;
    }

    private static float PicturesFrom(int count, in StopShape shape, float end) => end - (count * shape.Picture) - ((count - 1) * 5);

    // The small arrow at the end of a row that opens: down, or up when it's open.
    private static void DrawFoldArrow(Lettering pen, float x, float y, bool open) =>
        pen.Icon(open ? FontAwesomeIcon.ChevronUp : FontAwesomeIcon.ChevronDown, x, y, 11, Theme.Muted);

    /// <summary>The part every row that opens shares: its line, its light while it's pointed at, and the click.</summary>
    /// <param name="key">What the row is remembered by.</param>
    /// <param name="mark">What DalamudQA calls it.</param>
    /// <param name="shape">Its sizes.</param>
    /// <param name="kept">Room at its right that something else on the row takes clicks in.</param>
    /// <returns>Whether it's open, where it starts, and what to draw on it with: null when it's out of sight.</returns>
    private (bool Open, Vector2 Start, Lettering? Pen) DrawOpenRow(string key, string mark, in StopShape shape, float kept = 0)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(shape.Width, shape.Height) * scale;
        var open = openStops.Contains(key);
        if (!ImGui.IsRectVisible(start, start + size))
        {
            ImGui.Dummy(size);
            return (open, start, null);
        }

        var clicked = ImGui.InvisibleButton($"##stop-{key}", new Vector2(shape.Width - kept, shape.Height) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press(mark, ref clicked, open ? "open" : null);
#endif
        if (clicked)
        {
            open = !open;
            if (!openStops.Remove(key))
            {
                openStops.Add(key);
            }
        }

        var draw = ImGui.GetWindowDrawList();
        var reach = new Vector2(8 * scale, 0);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            draw.AddRectFilled(start - reach, start + size + reach, ImGui.GetColorU32(Theme.WithAlpha(Theme.Surface, 0.6f)), 10 * scale);
        }

        Widgets.Rule(start, size.X);
        Widgets.Outline(start - reach, start + size, 10 * scale);
        return (open, start, new Lettering(draw, start));
    }

    // Whether every ticked list leaves the item out of its trips.
    private bool LeftOutNow(uint itemId) =>
        buyRows.Find(r => r.ItemId == itemId) is { } row && row.Lines.All(l => LeftOutOf(l.Source.Project, itemId));

    /// <summary>What an open stop buys, each with a tick that leaves it out, and the way to its merchant.</summary>
    private void DrawStopPieces(List<SourceItems> sources, PlanStop stop, ShoppingPlanner.View view, in StopShape shape)
    {
        ImGuiHelpers.ScaledDummy(2f);

        // A piece that was left out stays where it was, so another click puts it back.
        var held = leftOutAt.Where(l => l.Key.Selection == view.Key && l.Value.Stop == stop.Key && !stop.Pieces.Any(p => p.Need == l.Key.Need) && LeftOutNow(l.Value.Piece.ItemId)).Select(l => l.Value.Piece).ToList();
        foreach (var piece in held.Count == 0 ? stop.Pieces : Sorted(stop.Pieces.Concat(held)))
        {
            DrawStopPiece(sources, stop, piece, view, shape);
        }

        if (stop.Vendor is { Map: not 0 } vendor)
        {
            // Where it stands, for a player who goes there themselves.
            const string show = "Show on the map";
            var scale = ImGuiHelpers.GlobalScale;
            var at = ImGui.GetCursorScreenPos();
            var pen = new Lettering(ImGui.GetWindowDrawList(), at);
            var place = vendor.Coords.Length > 0 ? $"{vendor.Place} ({vendor.Coords})" : vendor.Place;
            var end = pen.Write(plugin.Fonts.Note, shape.Name, 0, 30, Theme.Muted, pen.Fit(plugin.Fonts.Note, place, shape.Width - shape.Name - 12 - (Widgets.LinkWidth(show) / scale)));
            ImGui.SetCursorScreenPos(pen.At(end + 12, 4.5f));
            using var id = ImRaii.PushId(stop.Key);
            if (Widgets.LinkText(show))
            {
                FlagVendor(vendor);
            }

            ImGui.SetCursorScreenPos(pen.At(0, 32));
        }
        else
        {
            ImGuiHelpers.ScaledDummy(6f);
        }
    }

    private void DrawStopPiece(List<SourceItems> sources, PlanStop stop, StopPiece piece, ShoppingPlanner.View view, in StopShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var leftOut = LeftOutNow(piece.ItemId);
        var (notes, under) = NotesOf(stop, piece, view, leftOut);
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var (tick, picture, name) = shape.Piece;

        // The amounts, from the right.
        var ink = piece.Currency is null ? Theme.Text : CurrencyBlue;
        var total = Priced(pen, fonts.Strong, piece.Total, piece.Currency, shape.MostFor(piece.Currency));
        var each = $"{(piece.Currency is null ? Priced(pen, fonts.Note, piece.Each, null, 88) : Figure(piece.Each))} each";
        var costAt = shape.GilEnd - pen.Width(fonts.Strong, total);
        var eachAt = shape.Before(shape.GilEnd - costAt) - pen.Width(fonts.Note, each);
        var showsEach = !shape.Narrow && piece.Quantity > 1;
        var end = (showsEach ? eachAt : costAt) - 12;

        // The name with how many, then the notes after it, or under it when they don't fit.
        var amount = $"×{Figure(piece.Quantity)}";
        var amountWide = 8 + pen.Width(fonts.Body, amount);
        var shown = pen.Fit(fonts.Medium, piece.Name, end - name - amountWide);
        var after = name + pen.Width(fonts.Medium, shown) + amountWide;
        if (after + notes.Sum(n => 12 + pen.Width(fonts.Note, n.Text)) > end)
        {
            under = [.. notes.Select(n => (n.Text, n.Ink)), .. under];
            notes = [];
        }

        var room = shape.GilEnd - name;
        List<(string Text, Vector4 Ink)> lines = [.. under.SelectMany(u => pen.Wrap(fonts.Note, u.Text, room).Select(l => (l, u.Ink)))];
        var row = shape.Row;
        var tall = row + (lines.Count > 0 ? (lines.Count * 18.9f) + 3 : 0);
        var size = new Vector2(shape.Width, tall) * scale;
        if (!ImGui.IsRectVisible(start, start + size))
        {
            ImGui.Dummy(size);
            return;
        }

        // The tick is as easy to hit as the row is tall.
        ImGui.SetCursorScreenPos(pen.At(tick - 6, 0));
        var toggled = ImGui.InvisibleButton($"##piece-tick-{stop.Key}-{piece.Need}", new Vector2(30, row) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"plan.piece.tick.{piece.Name}", ref toggled, leftOut ? null : "ticked");
#endif
        var onTick = ImGui.IsItemHovered();
        Widgets.Outline(pen.At(tick, (row - 18) / 2), pen.At(tick + 18, (row + 18) / 2), 5 * scale);
        Widgets.Tick(pen.At(tick, (row - 18) / 2), 18 * scale, !leftOut, onTick);
        if (onTick)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(leftOut ? "Left out of this trip. Tick it to buy it." : "Untick it to leave it out of this trip.");
        }

        // A click on what the market board sells opens its page on Universalis.
        var sold = stop.Kind == StopKind.World;
        ImGui.SetCursorScreenPos(pen.At(picture, 0));
        using (ImRaii.Disabled(!sold))
        {
            if (ImGui.InvisibleButton($"##piece-{stop.Key}-{piece.Need}", new Vector2(shape.GilEnd - picture, row) * scale))
            {
                Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{piece.ItemId}");
            }
        }

        var hovered = sold && ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.55f, leftOut))
        {
            var icon = IconOf(piece.ItemId);
            var side = shape.Row >= 32 ? 24f : 22f;
            Widgets.PiecePicture(icon, pen.At(picture, (row - side) / 2), side * scale);
            var nameEnd = pen.Write(fonts.Medium, name, 0, row, Theme.Text, shown);
            var x = pen.Write(fonts.Body, nameEnd + 8, 0, row, Theme.Muted, amount);
            foreach (var (text, colour) in notes)
            {
                x = pen.Write(fonts.Note, x + 12, 0, row, colour, text);
            }

            for (var i = 0; i < lines.Count; i++)
            {
                pen.Write(fonts.Note, name, row - 2 + (i * 18.9f), 18.9f, lines[i].Ink, lines[i].Text);
            }

            if (showsEach)
            {
                pen.Write(fonts.Note, eachAt, 0, row, Theme.Muted, each);
            }

            if (!leftOut)
            {
                pen.Write(fonts.Strong, costAt, 0, row, ink, total);
            }

            if (hovered)
            {
                if (OnRow(pen.At(picture, 0), pen.At(picture + side, row)))
                {
                    DrawPiecePreview(piece.Name, icon, plugin.Furniture.Find(piece.ItemId)?.Category ?? plugin.Market.Find(piece.ItemId)?.Category ?? string.Empty);
                }
                else if (OnRow(pen.At(name, 0), pen.At(nameEnd, row)))
                {
                    pen.Stand(fonts.Medium, name, pen.Foot(fonts.Medium, row), Theme.Text, shown);
                    ImGui.GetWindowDrawList().AddLine(pen.At(name, (row / 2) + 10), pen.At(nameEnd, (row / 2) + 10), ImGui.GetColorU32(Theme.Text), scale);
                    Widgets.Tooltip(shown == piece.Name ? "Open it on Universalis." : $"{piece.Name}\nOpen it on Universalis.");
                }
            }
        }

        if (toggled)
        {
            TickPiece(sources, view, piece.ItemId, !leftOut);
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
    }

    /// <summary>Leaves an item out of the trip, or takes it in again, and remembers which stops it was at.</summary>
    private void TickPiece(List<SourceItems> sources, ShoppingPlanner.View view, uint itemId, bool leaveOut)
    {
        foreach (var gone in leftOutAt.Keys.Where(k => k.Selection == view.Key && MixedQuality.ItemOf(k.Need) == itemId).ToList())
        {
            leftOutAt.Remove(gone);
        }

        if (leaveOut && planTrip is { } trip)
        {
            foreach (var stop in trip.Stops.Where(s => s.Kind != StopKind.Retainers))
            {
                foreach (var piece in stop.Pieces.Where(p => p.ItemId == itemId))
                {
                    leftOutAt[(view.Key, piece.Need)] = (stop.Key, piece);
                }
            }
        }

        LeaveOut(sources.Where(s => s.Items.Any(i => i.ItemId == itemId)).Select(s => (s.Project, itemId)), leaveOut);
    }

    /// <summary>
    /// What else there is to say about a piece: which lists it's for, that a retainer has it, or that its price is old
    /// (Renomaly approved estatekeeper/old-prices-concept.png, 2026-12-15). The second part always stands under it.
    /// </summary>
    private (List<(string Text, Vector4 Ink)> Notes, List<(string Text, Vector4 Ink)> Under) NotesOf(PlanStop stop, StopPiece piece, ShoppingPlanner.View view, bool leftOut)
    {
        List<(string, Vector4)> notes = [], under = [];
        if (leftOut)
        {
            return (notes, under);
        }

        if (piece.For is { } lists)
        {
            notes.Add(($"for {lists}", Theme.Muted));
        }

        if (view.BuyInstead.Contains(piece.ItemId))
        {
            notes.Add(("also with a retainer", Theme.Muted));
        }

        if (stop.Kind != StopKind.World)
        {
            return (notes, under);
        }

        var now = DateTimeOffset.UtcNow;
        if (view.OldPrices.TryGetValue((stop.Name, piece.ItemId), out var seen))
        {
            // One that saves a trip counts at what the trip would have paid (StrategyComparison.Compare).
            var line = view.Route?.Stops.FirstOrDefault(s => s.World.Equals(stop.Name, StringComparison.OrdinalIgnoreCase))?.Lines.FirstOrDefault(l => l.ItemId == piece.Need);
            notes.Add(($"price seen {PriceAge.Ago(seen, now)}", Theme.Muted));
            if (line?.Listings.Min(l => l.SeenAt) is { } less)
            {
                under.Add(($"Seen here for {Figure(MarketRun.WithTax(less))}{Lettering.Coin}, but that may be gone, so it counts at the price elsewhere", Theme.Muted));
            }
        }

        if (view.SkippedOld.TryGetValue(piece.ItemId, out var cheaper) && !cheaper.World.Equals(stop.Name, StringComparison.OrdinalIgnoreCase))
        {
            under.Add(($"{Figure(MarketRun.WithTax(cheaper.Unit))}{Lettering.Coin} on {cheaper.World}, seen {PriceAge.Ago(cheaper.Uploaded, now)}: too old to use", Theme.Muted));
        }

        // Planned on the market board while a merchant may sell it for less: worth a look before overpaying (DalamudQA on
        // PR 112: 96,600 gil on the board, 1,000 at a merchant).
        if (!MixedQuality.IsHq(piece.Need) && plugin.Sources.MerchantLockedBy(piece.ItemId) is { Hint: { } hint } needed
            && plugin.Sources.GilPrice(piece.ItemId) is { } atMerchant && atMerchant < piece.Each)
        {
            under.Add(($"{Figure(atMerchant)}{Lettering.Coin} at a merchant {needed.When}. {hint}", Theme.Pending));
        }

        return (notes, under);
    }

    // ── Retainers ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The words that send a run to the retainers alone, with nothing to buy (Renomaly, 2026-12-15).</summary>
    private void DrawCollectNow(ShoppingPlanner.View view, string words)
    {
        var run = plugin.Shopping;
        var pieces = view.Collect.Sum(c => c.Quantity);
        bool collect;
        using (ImRaii.Disabled(!Features.AutomaticShopping || run.Running || pieces == 0 || plugin.ShoppingPreview?.CollectNow is null))
        {
            collect = Widgets.LinkText(words);
        }

#if TEST_COMMANDS
        Qa.TestHook.Press("plan.collect-now", ref collect);
#endif
        if (collect)
        {
            plugin.ShoppingPreview?.CollectNow?.Invoke();
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(!Features.AutomaticShopping ? "Automatic shopping (beta) is off. Turn it on in Settings, Shopping, or take these pieces at a summoning bell."
                : run.Running ? "A run is going."
                : pieces == 0 ? "Tick at least one piece."
                : $"Goes to the summoning bell in Limsa on your home world and takes the {Figure(pieces)} ticked piece{(pieces == 1 ? string.Empty : "s")}. Nothing is bought.");
        }
    }

    /// <summary>
    /// The retainers' open stop: what each was last seen holding. An unticked piece stays there, unless the player asks to
    /// buy it instead (Renomaly approved estatekeeper/retainer-buy-instead-concept.png, 2026-12-15).
    /// </summary>
    private void DrawCollectPieces(List<SourceItems> sources, ShoppingPlanner.View view, in StopShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var running = plugin.Shopping.Running;
        ImGuiHelpers.ScaledDummy(2f);
        foreach (var need in view.CollectAll)
        {
            DrawCollectPiece(sources, need, view, shape);
        }

        // One click for all of them (Renomaly, 2026-12-15: "Add a button to untick all"); it ticks all again when none are.
        var any = view.Collect.Count > 0;
        var at = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), at);
        ImGui.SetCursorScreenPos(pen.At(shape.Name, 4.5f));
        using (ImRaii.Disabled(running))
        {
            if (Widgets.LinkText(any ? "Untick all" : "Tick all"))
            {
                var every = view.CollectAll.Select(c => c.ItemId).Distinct().ToList();
                ChangeRun(sources[0].Project, (o, _) =>
                {
                    o.NotCollected.RemoveAll(every.Contains);
                    if (any)
                    {
                        o.NotCollected.AddRange(every);
                    }
                });
            }
        }

        if (shape.Narrow)
        {
            ImGui.SameLine(0, 18 * scale);
            DrawCollectNow(view, "Collect now");
        }

        // Pieces in a storeroom can't be fetched for the player, so they're said apart.
        var items = view.CollectAll.Where(c => !view.BuyInstead.Contains(c.ItemId)).Select(c => c.ItemId).Distinct().Count();
        var stored = sources.SelectMany(s => s.Items).Where(i => i.ItemId != 0 && plugin.Plans.Line(i).Availability.ToRetrieve > 0).Select(i => i.ItemId).Distinct().Count() - items;
        if (stored > 0)
        {
            var text = $"{stored} more {(stored == 1 ? "is" : "are")} in a storeroom.";
            var wide = pen.Width(plugin.Fonts.Note, text);
            var x = ((ImGui.GetItemRectMax().X - at.X) / scale) + 14;
            if (x + wide <= shape.Width)
            {
                pen.Write(plugin.Fonts.Note, x, 4.5f, 21, Theme.Muted, text);
            }
        }

        ImGui.SetCursorScreenPos(pen.At(0, 34));
    }

    private void DrawCollectPiece(List<SourceItems> sources, CollectNeed need, ShoppingPlanner.View view, in StopShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var running = plugin.Shopping.Running;
        var project = sources[0].Project;
        var buying = view.BuyInstead.Contains(need.ItemId);
        var taken = !buying && !view.NotCollected.Contains(need.ItemId);
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var (tick, picture, name) = shape.Piece;
        using var id = ImRaii.PushId($"{need.ItemId}-{need.RetainerId}");

        // Who has it, at the right. An unticked piece says what happens to it, under its name where there's no room beside it.
        var who = $"{need.Retainer}, {RetainerCollection.Seen(need.SeenAt, DateTimeOffset.UtcNow)}";
        var whoAt = shape.Width - pen.Width(fonts.Note, who);
        var amount = $"×{Figure(need.Quantity)}";
        var amountWide = 8 + pen.Width(fonts.Body, amount);
        var shown = pen.Fit(fonts.Medium, need.Name, Math.Max(80, whoAt - 12 - name - amountWide));
        var after = name + pen.Width(fonts.Medium, shown) + amountWide + 12;
        var words = buying ? "Undo" : "Buy it instead";
        var about = taken ? string.Empty : buying ? AboutBuying(need.ItemId, view) : "stays with the retainer";
        var link = Widgets.LinkWidth(words) / scale;
        var beside = taken || after + pen.Width(fonts.Note, about) + 10 + link <= whoAt - 12;
        var row = shape.Row;
        var size = new Vector2(shape.Width, row + (beside ? 0 : 24)) * scale;
        if (!ImGui.IsRectVisible(start, start + size))
        {
            ImGui.Dummy(size);
            return;
        }

        ImGui.SetCursorScreenPos(pen.At(tick - 6, 0));
        bool toggled;
        using (ImRaii.Disabled(running))
        {
            toggled = ImGui.InvisibleButton("##collect-tick", new Vector2(30, row) * scale);
        }

#if TEST_COMMANDS
        Qa.TestHook.Press($"plan.collect.tick.{need.Name}", ref toggled, taken ? "ticked" : null);
#endif
        var onTick = ImGui.IsItemHovered();
        Widgets.Outline(pen.At(tick, (row - 18) / 2), pen.At(tick + 18, (row + 18) / 2), 5 * scale);
        Widgets.Tick(pen.At(tick, (row - 18) / 2), 18 * scale, taken, onTick);
        if (onTick)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(taken ? "Untick it to leave it with your retainer." : "Tick it to retrieve it.");
        }

        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.55f, !taken && !buying))
        {
            var side = row >= 32 ? 24f : 22f;
            Widgets.PiecePicture(IconOf(need.ItemId), pen.At(picture, (row - side) / 2), side * scale);
            pen.Write(fonts.Body, pen.Write(fonts.Medium, name, 0, row, Theme.Text, shown) + 8, 0, row, Theme.Muted, amount);
            pen.Write(fonts.Note, whoAt, 0, row, Theme.Muted, who);
            if (shown != need.Name)
            {
                Tell(pen, name, name + pen.Width(fonts.Medium, shown), row, need.Name);
            }
        }

        if (!taken)
        {
            var (x, y) = beside ? (after, 0f) : (name, row - 3);
            var line = beside ? row : 21;
            var fits = pen.Fit(fonts.Note, about, (beside ? whoAt - 12 : shape.Width) - x - 10 - link);
            var end = pen.Write(fonts.Note, x, y, line, buying ? Theme.Attention : Theme.Muted, fits);
            Tell(pen, x, end, y + line, fits == about ? null : WithGil(about));
            ImGui.SetCursorScreenPos(pen.At(end + 10, y + ((line - 21) / 2)));
            using (ImRaii.Disabled(running))
            {
                if (Widgets.LinkText(words))
                {
                    SetBuyInstead(sources, need.ItemId, !buying);
                }
            }
        }

        if (toggled)
        {
            ChangeRun(project, (o, _) =>
            {
                o.NotCollected.Remove(need.ItemId);
                if (taken)
                {
                    o.NotCollected.Add(need.ItemId);
                }
            });
            if (buying)
            {
                SetBuyInstead(sources, need.ItemId, false);
            }
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
    }

    /// <summary>What buying a piece costs that a retainer holds. The price is for every piece of the item the trip buys, so it says how many.</summary>
    private static string AboutBuying(uint itemId, ShoppingPlanner.View view)
    {
        var worlds = view.Run.Market.Select(m => (m.World, Items: m.Items.Where(i => i.ItemId == itemId).ToList())).Where(m => m.Items.Count > 0).ToList();
        var shops = view.Run.Merchants.Stops.SelectMany(s => s.Items).Where(i => i.ItemId == itemId).ToList();
        if (worlds.Count + shops.Count == 0)
        {
            return "buying it, but no price was found";
        }

        var gil = worlds.Sum(w => w.Items.Sum(i => i.TotalWithTax)) + shops.Sum(i => i.Total);
        var pieces = worlds.Sum(w => w.Items.Sum(i => i.Quantity)) + shops.Sum(i => i.Quantity);
        var where = (worlds.Count, shops.Count) switch
        {
            (1, 0) => $" on {worlds[0].World}",
            (0, _) => " from a merchant",
            ( > 1, 0) => $" on {worlds.Count} worlds",
            _ => string.Empty,
        };
        return $"buying it, {Figure(gil)}{Lettering.Coin} for {Figure(pieces)}{where}";
    }

    // "Buy it instead" is for every list ticked for the trip; each keeps its own, like the ticks.
    private void SetBuyInstead(List<SourceItems> sources, uint itemId, bool buy)
    {
        foreach (var source in sources.Where(s => s.Source.FromDecorate))
        {
            SetRun(source.Project, (o, _) =>
            {
                o.BuyInstead.Remove(itemId);
                if (buy)
                {
                    o.BuyInstead.Add(itemId);
                }
            });
        }

        plugin.Store.Save();
        plugin.Planner.Invalidate();
    }
}
