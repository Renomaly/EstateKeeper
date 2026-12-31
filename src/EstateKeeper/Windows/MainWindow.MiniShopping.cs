using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Windows;

/// <summary>
/// The mini window's Shopping (Renomaly approved the mock-up, 2026-12-24): the trip's next stop with what there is to buy,
/// or the run while one is under way, with Pause and Stop. It plans the trip that's ticked on the Shopping page.
/// </summary>
internal sealed partial class MainWindow
{
    private const float MiniStop = 27;
    private const float MiniPiece = 32;
    private const float MiniRun = 140;

    // A piece's row is lower than a character's, so there's room for one more.
    private const int MiniMost = MiniPicks.Most + 1;

    // How long a plan stands when nothing has changed. Prices and other players' purchases show with the next one.
    private const long MiniPlanMs = 15_000;

    /// <summary>The line over some pieces: where they are, and how many.</summary>
    /// <param name="Icon">What kind of place it is.</param>
    /// <param name="Name">The place.</param>
    /// <param name="About">A few quiet words after it, where they fit.</param>
    /// <param name="Here">Whether the player is there.</param>
    /// <param name="Count">What stands at its right end.</param>
    private readonly record struct MiniStopWords(FontAwesomeIcon Icon, string Name, string About, bool Here, string Count);

    /// <summary>A piece in the mini window.</summary>
    /// <param name="Key">What tells it from the others.</param>
    /// <param name="Item">The item.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Amount">How many of it, when that stands after its name.</param>
    /// <param name="About">A few quiet words after its name, where they fit.</param>
    /// <param name="Figure">What stands at its right end.</param>
    /// <param name="Tip">What else to know about it.</param>
    private readonly record struct MiniPieceWords(string Key, uint Item, string Name, string Amount, string About, string Figure, string? Tip);

    private long miniShoppingAt = long.MinValue;
    private bool miniRan;

    // What the last plan was made for, and when to make the next.
    private string miniPlanFor = string.Empty;
    private long miniPlanAt;

    private bool MiniShoppingIsDue(long ticks) => miniRan != plugin.ShoppingBusy || (!miniRan && ticks >= miniShoppingAt);

    private IReadOnlyList<MiniLine> MiniShopping(long ticks)
    {
        miniRan = plugin.ShoppingBusy;
        if (miniRan)
        {
            // How it goes changes all the time, so that's read as it's drawn.
            miniPlanFor = string.Empty;
            return [new(MiniRun, DrawMiniRun)];
        }

        miniShoppingAt = ticks + 1_000;
        var ticked = PickShoppingSources().Ticked;
        if (!plugin.CatalogsReady || ticked.Count == 0)
        {
            miniPlanFor = string.Empty;
            return [MiniLink(
                !plugin.CatalogsReady ? "Reading the game's items" : plugin.Store.Data.Wishlist.Count == 0 ? "Nothing on a list yet" : "Nothing left to buy",
                "shopping",
                () => OpenPage(MainTab.Shopping),
                quiet: true)];
        }

        // Planned again at once after an edit, a purchase or a journey. A purchase by hand isn't in the generation, and the
        // planner may still have the plan from just before it, so it's asked once more soon after.
        var world = Plugin.ObjectTable.LocalPlayer?.CurrentWorld.RowId ?? 0;
        var left = ticked.Sum(s => s.Items.Where(i => i.ItemId != 0).Sum(plugin.Plans.Left));
        var plan = $"{plugin.Plans.Generation} {world} {left} {string.Join(' ', ticked.Select(s => s.Source.Id))}";
        if (plan == miniPlanFor && ticks < miniPlanAt && miniLines[(int)MainPlace.Shopping] is { } same)
        {
            return same;
        }

        // Not through PrepareShoppingPreview: that one keeps the live price feed open, for whoever looks at the page.
        var first = ticked[0];
        var view = plugin.Planner.Get(first.Project, first.Items, FurnishingInventory.Totals(plugin.Store.Data.Furnishings), OthersOf(first.Project));
        miniPlanAt = ticks + (view.Planning ? 250 : plan == miniPlanFor ? MiniPlanMs : 2_500);
        miniShoppingAt = Math.Min(miniShoppingAt, miniPlanAt);
        miniPlanFor = plan;
        return TripOf(ticked, view) is { } trip ? MiniTrip(ticked, trip) : [MiniLink("Working out the route", "shopping", () => OpenPage(MainTab.Shopping), quiet: true)];
    }

    /// <summary>The stop that's next on a trip, and how much comes after it.</summary>
    private List<MiniLine> MiniTrip(List<SourceItems> ticked, PlannedTrip trip)
    {
        var view = trip.View;

        // What's left with the retainers for now isn't to be collected.
        var stops = trip.Stops
            .Select(s => s.Kind == StopKind.Retainers ? s with { Pieces = [.. s.Pieces.Where(p => !view.NotCollected.Contains(p.ItemId) && !view.BuyInstead.Contains(p.ItemId))] } : s)
            .Where(s => s.Pieces.Count > 0).ToList();
        var next = MiniPicks.NextStop([.. stops.Select(s => (s.Kind == StopKind.Retainers, s.Kind == StopKind.World ? s.Name : null))], view.Current, view.Home);
        if (next < 0)
        {
            // The planner leaves out what it has no listing for, so the lines themselves say why.
            var wanted = ticked.SelectMany(s => s.Items.Where(i => !LeftOutOf(s.Project, i.ItemId) && PiecesToBuy(s.Project, i, plugin.Plans.Line(i)) > 0)).ToList();
            var words = !ticked.Exists(s => s.Items.Exists(i => PiecesToBuy(s.Project, i, plugin.Plans.Line(i)) > 0)) ? $"Nothing left to buy{(ticked.Count == 1 ? $" for {ticked[0].Name}" : string.Empty)}"
                : wanted.Count == 0 ? "Nothing is ticked to buy"
                : wanted.TrueForAll(i => plugin.Plans.Line(i).Unresolved?.Reason == UnresolvedReason.OnlyLargerStacks) ? "For sale only in bigger stacks"
                : view.PricesFrom is null ? "Waiting for prices"
                : wanted.TrueForAll(i => view.SkippedOld.ContainsKey(i.ItemId)) ? "Only old prices right now"
                : "None of it is for sale now";
            return [MiniLink(words, "shopping", () => OpenPage(MainTab.Shopping), quiet: true)];
        }

        var stop = stops[next];
        var collects = stop.Kind == StopKind.Retainers;
        var here = stop.Kind == StopKind.World && stop.Name.Equals(view.Current, StringComparison.OrdinalIgnoreCase);
        var count = Figure(stop.Pieces.Sum(p => p.Quantity));
        var where = stop.Kind switch
        {
            StopKind.Retainers => "Any summoning bell on your home world.",
            StopKind.World => plugin.Worlds.DataCenterOf(stop.Name) is { Length: > 0 } centre ? $"On {centre}." : null,
            _ => stop.Note.Length > 0 ? $"{stop.Note}." : null,
        };
        var lists = ticked.Count == 1 ? $"For {ticked[0].Name}." : $"For {ticked.Count} lists:\n{string.Join('\n', ticked.Select(s => s.Name))}";
        void Open()
        {
            openStops.Add(stop.Key);
            OpenPage(MainTab.Shopping);
            ShowShoppingView(1);
        }

        var (shown, more) = MiniPicks.Few(stop.Pieces, most: MiniMost);
        List<MiniLine> lines =
        [
            new(MiniStop, (pen, y) => DrawMiniStop(
                pen,
                y,
                new(
                    collects ? FontAwesomeIcon.ConciergeBell : stop.Kind == StopKind.World ? FontAwesomeIcon.Globe : FontAwesomeIcon.Store,
                    collects ? "Your retainers" : stop.Name,
                    here ? MiniHere : collects ? "have some of it" : "is next",
                    here,
                    collects ? $"{count} to retrieve" : $"{count} to buy"),
                string.Join('\n', new[] { where, lists }.OfType<string>()),
                "stop",
                Open)),
            .. shown.Select(p => new MiniLine(MiniPiece, (pen, y) => DrawMiniPiece(
                pen,
                y,
                new(
                    p.Need.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    p.ItemId,
                    p.Name,
                    $"×{Figure(p.Quantity)}",
                    string.Empty,
                    collects ? string.Empty : Priced(pen, plugin.Fonts.Strong, p.Each, p.Currency, 104),
                    AboutMiniPiece(p, collects)),
                Open))),
        ];

        // As many as the page numbers: the retainers only when a run goes there itself.
        var after = stops.Count(s => s != stop && OnTrip(s));
        if (more > 0 || after > 0)
        {
            lines.Add(MiniLink(
                string.Join(", ", new[] { more > 0 ? $"{more} more here" : null, after > 0 ? $"{after} more stop{(after == 1 ? string.Empty : "s")}" : null }.OfType<string>()),
                "stops",
                Open));
        }

        return lines;
    }

    private static string? AboutMiniPiece(StopPiece piece, bool collects)
    {
        var paid = piece.Currency ?? "gil";
        var cost = collects || piece.Quantity < 2 ? null : $"{Figure(piece.Each)} {paid} each, {Figure(piece.Total)} {paid} for {Figure(piece.Quantity)}.";
        var lists = piece.For is { } wants ? $"For {wants}." : null;
        return cost is null && lists is null ? null : string.Join('\n', new[] { cost, lists }.OfType<string>());
    }

    /// <summary>The line over some pieces. A click opens the page with all of them.</summary>
    private void DrawMiniStop(Lettering pen, float y, MiniStopWords stop, string? tip, string mark, Action open)
    {
        var fonts = plugin.Fonts;
        if (MiniOpens(pen, mark, y - 1, 24, MiniEnd, out var hovered))
        {
            open();
        }

        pen.Icon(stop.Icon, MiniPad + 7, y + 11, 13, stop.Here ? Theme.Good : Theme.Muted);
        var left = pen.Right(fonts.Note, MiniEnd, y + 1.5f, 18.9f, Theme.Text, stop.Count) - 8;
        var next = pen.Write(fonts.Strong, MiniPad + 22, y, 22, Theme.Text, pen.Fit(fonts.Strong, stop.Name, left - MiniPad - 22)) + 7;
        if (next + pen.Width(fonts.Note, stop.About) <= left)
        {
            pen.Write(fonts.Note, next, y + 1.5f, 18.9f, stop.Here ? Theme.Good : Theme.Muted, stop.About);
        }

        if (hovered && tip is not null)
        {
            Widgets.Tooltip(tip);
        }
    }

    /// <summary>A piece: its picture, its name, how many of it or a few words about it, and a figure at the right.</summary>
    private void DrawMiniPiece(Lettering pen, float y, MiniPieceWords piece, Action open)
    {
        const float Side = 24, From = MiniPad + Side + 10;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        using var id = ImRaii.PushId(piece.Key);
        var clicked = MiniOpens(pen, $"piece.{piece.Name}", y, MiniPiece, MiniEnd, out var hovered);

        var picture = pen.At(MiniPad, y + ((MiniPiece - Side) / 2));
        Widgets.PiecePicture(IconOf(piece.Item), picture, Side * scale);
        var left = piece.Figure.Length > 0 ? pen.Right(fonts.Strong, MiniEnd, y, MiniPiece, Theme.Text, piece.Figure) - 8 : MiniEnd;

        // How many always stands there. Anything else only where the whole name does too.
        var words = piece.Amount.Length > 0 ? piece.Amount : piece.About;
        var after = words.Length > 0 ? pen.Width(fonts.Note, words) + 6 : 0;
        var both = pen.Width(fonts.Body, piece.Name) + after <= left - From;
        var shown = both || piece.Amount.Length > 0;
        var name = pen.Fit(fonts.Body, piece.Name, left - From - (shown ? after : 0));
        var next = pen.Write(fonts.Body, From, y, MiniPiece, Theme.Text, name);
        if (shown)
        {
            pen.Write(fonts.Note, next + 6, y, MiniPiece, Theme.Muted, words);
        }

        // A click on its name copies it, for the market board's search, as on a plot's address. The rest opens the plan. The
        // row itself is pointed at, so only the place counts: ImGui says that the window isn't while the row is held down.
        var onName = hovered && ImGui.IsMouseHoveringRect(pen.At(From, y), pen.At(next, y + MiniPiece));
        if (clicked && onName)
        {
            CopyName(piece.Name);
        }
        else if (clicked)
        {
            open();
        }

        if (!hovered)
        {
            return;
        }

        if (onName)
        {
            pen.Link(fonts.Body, From, y + ((MiniPiece - 21) / 2), 21, name, hovered: true, quiet: false);
        }

        if (OnRow(picture, picture + new Vector2(Side * scale)))
        {
            DrawPiecePreview(piece.Name, IconOf(piece.Item), plugin.Furniture.Find(piece.Item)?.Category ?? plugin.Market.Find(piece.Item)?.Category ?? string.Empty);
        }
        else if (string.Join('\n', new[] { name != piece.Name ? piece.Name : null, !shown && piece.About.Length > 0 ? $"{Capitalised(piece.About)}." : null, piece.Tip, onName ? "Click to copy the name." : null }.OfType<string>()) is { Length: > 0 } tip)
        {
            Widgets.Tooltip(tip);
        }
    }

    /// <summary>Copies a furnishing's name and says so.</summary>
    private static void CopyName(string name)
    {
        ImGui.SetClipboardText(name);
        Plugin.NotificationManager.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
        {
            Title = "EstateKeeper",
            Content = $"Copied {name}",
            Type = Dalamud.Interface.ImGuiNotification.NotificationType.Success,
        });
    }

    /// <summary>The run as it goes: where it is, what it's buying, how far it got, and the two buttons it needs.</summary>
    private void DrawMiniRun(Lettering pen, float y)
    {
        if (!plugin.ShoppingBusy)
        {
            // It ended this very moment.
            return;
        }

        const float Side = 40, From = MiniPad + Side + 11;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var draw = ImGui.GetWindowDrawList();
        var run = plugin.Shopping;
        var (current, total) = run.Steps;
        var icon = run.AtRetainers ? FontAwesomeIcon.ConciergeBell : run.AtMerchant ? FontAwesomeIcon.Store : FontAwesomeIcon.Globe;
        DrawMiniStop(pen, y, new(icon, ShoppingWindow.WhereOf(run), string.Empty, Here: true, $"stop {current} of {total}"), "Open the run's own window.", "run.open", plugin.ShowShoppingWindow);

        // A purchase in doubt stands in place of the piece, as in the run's own window.
        y += 29;
        var asked = run.Unresolved;
        var item = asked.Count > 0 || run.AtRetainers ? null : run.Now;
        var status = ShoppingWindow.Plain(run.Status);
        var (picture, title) = asked.Count > 0 ? (asked[0].ItemId, asked.Count == 1 ? "Was this bought?" : $"{asked.Count} purchases to check")
            : (item?.ItemId ?? 0, item?.Name ?? run.Headline);
        var (words, ink) = asked.Count > 0 ? ($"{asked[0].Name} ×{Figure(asked[0].Quantity)}", Theme.Attention)
            : run.Paused ? ("Paused", Theme.Attention)
            : item is { } piece && run.AtCounter ? (piece.Wanted > 1 ? $"Buying {Math.Min(piece.Bought + 1, piece.Wanted)} of {piece.Wanted}" : "Buying one", Theme.Muted)
            : (status.Length > 0 && status != title ? status : string.Empty, Theme.Muted);
        if (picture != 0)
        {
            Widgets.PiecePicture(IconOf(picture), pen.At(MiniPad, y), Side * scale);
        }
        else
        {
            draw.AddRectFilled(pen.At(MiniPad, y), pen.At(MiniPad + Side, y + Side), ImGui.GetColorU32(Theme.Surface2), 9 * scale);
            pen.Icon(run.AtRetainers ? FontAwesomeIcon.ConciergeBell : FontAwesomeIcon.Ship, MiniPad + (Side / 2), y + (Side / 2), 16, Theme.Pale);
        }

        // With nothing to say under it, a longer title has both lines.
        var top = item is null ? y : y - 4;
        if (words.Length == 0 && pen.Wrap(fonts.Strong, title, MiniEnd - From) is { Count: <= 2 } lines)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                pen.Write(fonts.Strong, From, y + (Side / 2) + ((i - (lines.Count / 2f)) * 20), 20, Theme.Text, lines[i]);
            }
        }
        else
        {
            // Whose retainers they are stands over it.
            var name = pen.Fit(fonts.Strong, [title, title.Replace(" your ", " ", StringComparison.Ordinal)], MiniEnd - From);
            var about = pen.Fit(fonts.Note, words, MiniEnd - From);
            pen.Write(fonts.Strong, From, top, 21, Theme.Text, name);
            pen.Write(fonts.Note, From, top + 20, 18.9f, ink, about);
            if ((name != title || about != words) && HuntHovered(pen.At(From, top), pen.At(MiniEnd, top + 39)))
            {
                Widgets.Tooltip(words.Length > 0 ? $"{title}\n{words}" : title);
            }
        }

        if (item is { } now)
        {
            var share = Math.Clamp((now.Bought + (run.AtCounter ? 0.4f : 0)) / Math.Max(1, now.Wanted), 0, 1);
            draw.AddRectFilled(pen.At(From, y + 38), pen.At(MiniEnd, y + 43), ImGui.GetColorU32(Theme.Border), 2.5f * scale);
            draw.AddRectFilled(pen.At(From, y + 38), pen.At(From + Math.Max(5, (MiniEnd - From) * share), y + 43), ImGui.GetColorU32(Theme.Accent), 2.5f * scale);
        }

        y += Side + 12;
        if (run.Planned.Pieces > 0)
        {
            var bought = run.Results.Sum(r => r.Bought) + (run.Now?.Bought ?? 0);
            pen.Write(fonts.Note, MiniPad, y, 18.9f, Theme.Muted, $"{Figure(bought)} of {Figure(run.Planned.Pieces)} bought");

            // A trip for Poetics or scrips only spends no gil.
            var other = run.Planned.Gil == 0 && run.SpentThisRun == 0 ? run.PlannedCurrency.Keys.FirstOrDefault() : null;
            pen.Right(fonts.Note, MiniEnd, y, 18.9f, Theme.Muted, other is null
                ? $"{Figure(run.SpentThisRun)}{Lettering.Coin} spent"
                : pen.Fit(fonts.Note, $"{Figure(run.CurrencySpentThisRun.GetValueOrDefault(other))} {other} spent", 150));
        }

        DrawMiniRunButtons(pen, y + 27, run);
    }

    private void DrawMiniRunButtons(Lettering pen, float y, ShoppingRun run)
    {
        const float Between = 8, Half = (MiniEnd - MiniPad - Between) / 2;
        var scale = ImGuiHelpers.GlobalScale;
        var size = new Vector2(Half * scale, 0);
        (string Id, FontAwesomeIcon Icon, string Words, string Tip, Action Press) main = run.Unresolved.Count > 0
            ? ("answer", FontAwesomeIcon.QuestionCircle, "Answer", "Opens the run's window with the question. Nothing more is bought until you answer.", plugin.ShowShoppingWindow)
            : run.Paused ? ("resume", FontAwesomeIcon.Play, "Resume", "Carries on with the same piece.", run.Resume)
            : ("pause", FontAwesomeIcon.Pause, run.PausePending ? "Pausing" : "Pause", "Finishes the purchase in progress, then waits where you are.", run.Pause);
        using var shape = new Widgets.Buttons(MiniButton);
        ImGui.SetCursorScreenPos(pen.At(MiniPad, y));
        bool clicked;
        using (ImRaii.Disabled(run.PausePending && run.Unresolved.Count == 0))
        using (Theme.MainButton())
        {
            clicked = Widgets.IconTextButton(main.Icon, $"{main.Words}##mini-run", size);
#if TEST_COMMANDS
            Qa.TestHook.Press($"mini.run.{main.Id}", ref clicked);
#endif
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(main.Tip);
        }

        ImGui.SetCursorScreenPos(pen.At(MiniPad + Half + Between, y));
        var stop = Widgets.Button("Stop##mini-stop", size);
#if TEST_COMMANDS
        Qa.TestHook.Press("mini.run.stop", ref stop);
#endif
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Ends the run. Everything bought so far stays bought.");
        }

        if (stop)
        {
            run.Stop();
        }
        else if (clicked)
        {
            main.Press();
        }
    }
}
