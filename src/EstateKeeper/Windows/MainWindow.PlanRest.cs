using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// The last row of a plan: the pieces still missing that the trip doesn't bring, each with the reason, and what can be
/// done about them. Every missing piece is either at a stop or here.
/// </summary>
internal sealed partial class MainWindow
{
    private const string RestKey = "rest";

    /// <summary>Why a trip doesn't bring a piece, in the order the row counts them.</summary>
    private enum RestReason
    {
        LeftOut,
        Later,
        NotRetried,
        TooFar,
        OtherWorld,
        ShortOf,
        Locked,
        OldPrice,
        BiggerStacks,
        NoPrice,
        Craft,
        ByHand,
    }

    /// <summary>Some of an item that the trip doesn't bring.</summary>
    /// <param name="Row">The item.</param>
    /// <param name="Quantity">How many.</param>
    /// <param name="Reason">Why.</param>
    /// <param name="Words">The same in words, to stand after its name.</param>
    /// <param name="More">What else to know about it.</param>
    private sealed record RestPiece(BuyRow Row, int Quantity, RestReason Reason, string Words, string? More = null);

    private (PlannedTrip Trip, List<BuyRow> Rows, bool Fetching, List<RestPiece> Pieces)? planRest;

    private List<RestPiece> RestOf(PlannedTrip trip)
    {
        var fetching = plugin.Prices.IsFetching;
        if (planRest is not { } last || !ReferenceEquals(last.Trip, trip) || !ReferenceEquals(last.Rows, buyRows) || last.Fetching != fetching)
        {
            planRest = last = (trip, buyRows, fetching, FindRest(trip));
        }

        return last.Pieces;
    }

    private List<RestPiece> FindRest(PlannedTrip trip)
    {
        var view = trip.View;
        var plan = view.Run;
        var brought = trip.Stops.Where(s => s.Kind != StopKind.Retainers).SelectMany(s => s.Pieces).GroupBy(p => p.ItemId).ToDictionary(g => g.Key, g => g.Sum(p => p.Quantity));
        var tooFar = plan.Merchants.Unreachable.Concat(plan.Exchanges.Unreachable).Select(n => n.ItemId).ToHashSet();
        var otherWorld = plan.Unreachable.GroupBy(n => n.ItemId).ToDictionary(g => g.Key, g => g.First().World);
        var notBuyable = plan.NotBuyable.GroupBy(n => n.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var gaps = (view.Route?.Gaps ?? []).GroupBy(g => MixedQuality.ItemOf(g.ItemId)).ToDictionary(g => g.Key, g => g.First());
        List<RestPiece> rest = [];
        foreach (var row in buyRows)
        {
            // First what the player doesn't want on this trip or doesn't buy, then what the trip can't bring.
            var missing = row.Lines.Sum(l => plugin.Plans.Left(l.Item)) - brought.GetValueOrDefault(row.ItemId);
            var on = row.Lines.Where(l => !LeftOutOf(l.Source.Project, l.Item.ItemId)).ToList();
            var parts = on.Aggregate(default(MissingPieces), (sum, l) => sum + SplitOf(l.Source.Project, plugin.Plans.Line(l.Item)));
            foreach (var (pieces, why, name) in new[]
            {
                (row.Buyable ? row.Lines.Except(on).Sum(l => plugin.Plans.Left(l.Item)) : 0, RestReason.LeftOut, "left out"),
                (row.LeftOut ? 0 : row.Later, RestReason.Later, "for a later trip"),
                (parts.Buy > 0 ? parts.Craft : 0, RestReason.Craft, "you craft it"),
                (parts.Buy > 0 ? parts.Other : 0, RestReason.ByHand, "you get it yourself"),
            })
            {
                var some = Math.Min(pieces, missing);
                if (some > 0)
                {
                    rest.Add(new RestPiece(row, some, why, name));
                    missing -= some;
                }
            }

            if (missing > 0)
            {
                var (reason, words, more) = Why(row);
                rest.Add(new RestPiece(row, missing, reason, words, more));
            }
        }

        return [.. rest.OrderBy(r => r.Reason).ThenBy(r => r.Row.Name, StringComparer.CurrentCultureIgnoreCase)];

        (RestReason, string, string?) Why(BuyRow row)
        {
            var known = notBuyable.GetValueOrDefault(ItemSources.Name(row.ItemId));
            return view.Retried is { } only && !only.Contains(row.ItemId) ? (RestReason.NotRetried, "the last run didn't miss it", null)
                : tooFar.Contains(row.ItemId) ? (RestReason.TooFar, "a run can't get to who sells it", LifestreamTravel.IsAvailable ? null : "With Lifestream it might.")
                : otherWorld.TryGetValue(row.ItemId, out var world) ? (RestReason.OtherWorld, $"for sale on {world}", "Install Lifestream and a run can buy on other worlds.")
                : known is { ShortOfCurrency: true } ? (RestReason.ShortOf, $"not enough {known.ShortOf} for one", $"{char.ToUpperInvariant(known.How[0])}{known.How[1..]}.")
                : known?.Lock is { } needed ? (RestReason.Locked, $"a merchant sells it {needed.When}", needed.Hint)
                : view.SkippedOld.TryGetValue(row.ItemId, out var old) && !brought.ContainsKey(row.ItemId)
                    ? (RestReason.OldPrice, $"last seen at {Figure(MarketRun.WithTax(old.Unit))}{Lettering.Coin} on {old.World}, {PriceAge.Ago(old.Uploaded, DateTimeOffset.UtcNow)}", null)
                : gaps.TryGetValue(row.ItemId, out var gap) && gap.OnlyLargerStacks ? (RestReason.BiggerStacks, "only in bigger stacks", null)
                : !row.Buyable ? (row.Split.Craft > 0 ? RestReason.Craft : RestReason.ByHand, Quietly(row.Where), row.About)
                : row.Place == BuyPlace.NoPrice ? (RestReason.NoPrice, Quietly(row.Where), row.About)
                : brought.ContainsKey(row.ItemId) ? (RestReason.NoPrice, "not enough for sale", null)
                : (RestReason.NoPrice, plugin.Prices.IsFetching ? "fetching its price" : "no price right now", null);
        }

        // "Get it by hand" after a name: "get it by hand". A name such as "NQ" keeps its capitals.
        static string Quietly(string words) => words.Length > 1 && char.IsLower(words[1]) ? char.ToLowerInvariant(words[0]) + words[1..] : words;
    }

    // "28 left out, 9 without a price, 4 to craft"
    private static string CountOf(RestReason reason, int pieces) => reason switch
    {
        RestReason.LeftOut => $"{Figure(pieces)} left out",
        RestReason.Later => $"{Figure(pieces)} for a later trip",
        RestReason.NotRetried => $"{Figure(pieces)} not in this retry",
        RestReason.TooFar => $"{Figure(pieces)} out of reach",
        RestReason.OtherWorld => $"{Figure(pieces)} on other worlds",
        RestReason.ShortOf => $"{Figure(pieces)} short of a currency",
        RestReason.Locked => $"{Figure(pieces)} behind a quest or achievement",
        RestReason.OldPrice => $"{Figure(pieces)} with old prices",
        RestReason.BiggerStacks => $"{Figure(pieces)} in bigger stacks",
        RestReason.NoPrice => $"{Figure(pieces)} without a price",
        RestReason.Craft => $"{Figure(pieces)} to craft",
        _ => $"{Figure(pieces)} you get yourself",
    };

    private void DrawRest(List<SourceItems> sources, List<RestPiece> rest, ShoppingPlanner.View view, in StopShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (open, start, pen) = DrawOpenRow(RestKey, "plan.rest", shape);
        if (pen is not null)
        {
            var count = rest.Sum(r => r.Quantity);
            var title = count == 1 ? "1 piece isn't on this trip" : $"{Figure(count)} pieces aren't on this trip";
            var why = string.Join(", ", rest.GroupBy(r => r.Reason).Select(g => CountOf(g.Key, g.Sum(r => r.Quantity))));
            var free = shape.Width - (shape.Narrow ? 0 : 24) - shape.Name - 8;
            if (pen.Width(fonts.Strong, title) + pen.Width(fonts.Note, why) > free)
            {
                title = $"{Figure(count)} not on this trip";
            }

            pen.Icon(FontAwesomeIcon.InfoCircle, shape.Disc / 2, shape.Height / 2, 14, Theme.Muted);
            var end = pen.Write(fonts.Strong, shape.Name, 0, shape.Height, Theme.Text, title) + 8;
            var room = shape.Name + 8 + free - end;
            var fits = pen.Fit(fonts.Note, why, room);
            if (room > 60)
            {
                Tell(pen, end, pen.Write(fonts.Note, end, 0, shape.Height, Theme.Muted, fits), shape.Height, fits == why ? null : why);
            }
            else
            {
                Tell(pen, shape.Name, end, shape.Height, why);
            }

            if (!shape.Narrow)
            {
                DrawFoldArrow(pen, shape.Width - 7, shape.Height / 2, open);
            }

            ImGui.SetCursorScreenPos(start + new Vector2(0, shape.Height * scale));
        }

        if (!open)
        {
            return;
        }

        ImGuiHelpers.ScaledDummy(2f);
        foreach (var piece in rest)
        {
            DrawRestPiece(sources, piece, view, shape);
        }

        DrawRestActions(rest, view, shape);
    }

    private void DrawRestPiece(List<SourceItems> sources, RestPiece piece, ShoppingPlanner.View view, in StopShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var (tick, picture, name) = shape.Piece;
        var row = shape.Row;
        var amount = $"×{Figure(piece.Quantity)}";
        var amountWide = 8 + pen.Width(fonts.Body, amount);
        var shown = pen.Fit(fonts.Medium, piece.Row.Name, shape.Width - name - amountWide);
        var after = name + pen.Width(fonts.Medium, shown) + amountWide + 12;

        // The reason stands after the name, or under it when there's no room.
        var beside = after + pen.Width(fonts.Note, piece.Words) <= shape.Width;
        var lines = beside ? [] : pen.Wrap(fonts.Note, piece.Words, shape.Width - name);
        var size = new Vector2(shape.Width, row + (lines.Count > 0 ? (lines.Count * 18.9f) + 3 : 0)) * scale;
        if (!ImGui.IsRectVisible(start, start + size))
        {
            ImGui.Dummy(size);
            return;
        }

        var toggled = false;
        if (Declined(piece))
        {
            ImGui.SetCursorScreenPos(pen.At(tick - 6, 0));
            toggled = ImGui.InvisibleButton($"##rest-tick-{piece.Reason}-{piece.Row.ItemId}", new Vector2(30, row) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"plan.rest.tick.{piece.Row.Name}", ref toggled);
#endif
            var onTick = ImGui.IsItemHovered();
            Widgets.Outline(pen.At(tick, (row - 18) / 2), pen.At(tick + 18, (row + 18) / 2), 5 * scale);
            Widgets.Tick(pen.At(tick, (row - 18) / 2), 18 * scale, false, onTick);
            if (onTick)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip("Tick it to buy it on this trip.");
            }
        }

        var side = row >= 32 ? 24f : 22f;
        Widgets.PiecePicture(piece.Row.Icon, pen.At(picture, (row - side) / 2), side * scale);
        pen.Write(fonts.Body, pen.Write(fonts.Medium, name, 0, row, Theme.Text, shown) + 8, 0, row, Theme.Muted, amount);
        if (beside)
        {
            pen.Write(fonts.Note, after, 0, row, Theme.Muted, piece.Words);
        }

        for (var i = 0; i < lines.Count; i++)
        {
            pen.Write(fonts.Note, name, row - 2 + (i * 18.9f), 18.9f, Theme.Muted, lines[i]);
        }

        if (OnRow(pen.At(picture, 0), pen.At(picture + side, row)))
        {
            DrawPiecePreview(piece.Row.Name, piece.Row.Icon, piece.Row.Kind);
        }
        else if (OnRow(pen.At(name, 0), start + size))
        {
            var tip = string.Join('\n', new[] { shown == piece.Row.Name ? null : piece.Row.Name, piece.More }.OfType<string>());
            if (tip.Length > 0)
            {
                Widgets.Tooltip(WithGil(tip));
            }
        }

        if (toggled)
        {
            BuyAfterAll([piece], view);
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
    }

    // What isn't on the trip because the player said so.
    private static bool Declined(RestPiece piece) => piece.Reason is RestReason.LeftOut or RestReason.Later;

    /// <summary>Takes pieces the player didn't want on the trip in again.</summary>
    private void BuyAfterAll(List<RestPiece> pieces, ShoppingPlanner.View view)
    {
        foreach (var (row, reason) in pieces.Select(p => (p.Row, p.Reason)))
        {
            if (reason == RestReason.Later)
            {
                row.Lines.ToList().ForEach(l => l.Item.ThisTrip = null);
            }

            foreach (var gone in leftOutAt.Keys.Where(k => k.Selection == view.Key && MixedQuality.ItemOf(k.Need) == row.ItemId).ToList())
            {
                leftOutAt.Remove(gone);
            }
        }

        LeaveOut(pieces.Where(p => p.Reason == RestReason.LeftOut).SelectMany(p => LinesOf(p.Row)), false);
        SaveListChange();
    }

    /// <summary>What can be done about the pieces the trip leaves, and what would bring more of them.</summary>
    private void DrawRestActions(List<RestPiece> rest, ShoppingPlanner.View view, in StopShape shape)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var prices = plugin.Prices;
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        bool Any(params ReadOnlySpan<RestReason> reasons)
        {
            foreach (var piece in rest)
            {
                if (reasons.Contains(piece.Reason))
                {
                    return true;
                }
            }

            return false;
        }

        // A line for each kind of piece the player can do something about.
        List<string> advice = [];
        if (Any(RestReason.OldPrice))
        {
            advice.Add("Prices this old are often gone. To use older ones, raise \"Ignore market prices older than\" under More.");
        }

        if (Any(RestReason.BiggerStacks))
        {
            advice.Add("To buy a bigger stack than you need, allow extra pieces under More.");
        }

        advice.AddRange(rest.Where(r => r.Reason == RestReason.Locked).Select(r => r.More).OfType<string>().Distinct());
        var y = 4f;
        var room = shape.Width - shape.Name;
        foreach (var line in advice.SelectMany(a => pen.Wrap(plugin.Fonts.Note, a, room)))
        {
            pen.Write(plugin.Fonts.Note, shape.Name, y, 18.9f, Theme.Muted, line);
            y += 18.9f;
        }

        List<(string Words, Action Do)> actions = [];
        if (rest.Count(Declined) > 1)
        {
            actions.Add(("Buy them all", () => BuyAfterAll([.. rest.Where(Declined)], view)));
        }

        if (Any(RestReason.OldPrice, RestReason.NoPrice, RestReason.BiggerStacks) && !prices.IsFetching && view.Region.Length > 0)
        {
            actions.Add(("Refresh the prices", () => prices.RefreshDataCentre(view.Region)));
        }

        var crafted = rest.Where(r => r.Reason == RestReason.Craft).SelectMany(r => r.Row.Lines)
            .FirstOrDefault(l => l.Source.Source.FromDecorate && plugin.Plans.Line(l.Item).Lines.Any(p => p.Kind == SourceKind.Craft && p.Quantity > 0));
        if (crafted.Source is { } project)
        {
            actions.Add(("See the materials", () =>
            {
                OpenFurnishings(project.Project?.Id);
                (materialsOpen, materialsReveal) = (true, true);
            }));
        }

        y += advice.Count > 0 && actions.Count > 0 ? 4 : 0;
        using var id = ImRaii.PushId(RestKey);
        var x = shape.Name;
        foreach (var (words, act) in actions)
        {
            var wide = Widgets.LinkWidth(words) / scale;
            if (x > shape.Name && x + wide > shape.Width)
            {
                (x, y) = (shape.Name, y + 24);
            }

            ImGui.SetCursorScreenPos(pen.At(x, y));
            if (Widgets.LinkText(words))
            {
                act();
            }

            x += wide + 18;
        }

        ImGui.SetCursorScreenPos(pen.At(0, y + (actions.Count > 0 ? 21 : 0) + 9));
    }
}
