using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Travel;
using EstateKeeper.Core.Watchlist;

namespace EstateKeeper.Windows;

/// <summary>
/// A plot's details (Renomaly approved the Daylight mock-ups, 2026-12-23): its address on its own district, how to get there
/// and who enters, the chance and how the entries grow, then what the plot means for the player's goals and gil, with their
/// note. What is asked for less often is folded away under that. The details stand beside the list, fill the page in a
/// smaller window, or have a window of their own.
/// </summary>
internal sealed partial class MainWindow
{
    // The widest the details get on a page of their own, so that a line stays easy to follow.
    private const float PlotDetailsWide = 640;

    // Whether the details being drawn are the ones in a window of their own.
    private bool inPlotWindow;

    // The plot whose details show in the main window: another one starts at its top.
    private string? plotDetailsOf;

    /// <summary>Gets the window that shows a plot's details by themselves.</summary>
    internal PlotDetailsWindow Details { get; }

    /// <summary>The open plot beside the list, down to the window's foot.</summary>
    private void DrawPlotPanel(Vector2 at, Vector2 size, PlotSpot? open, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var edge = Math.Max(1, MathF.Round(scale));
        ImGui.GetWindowDrawList().AddRectFilled(at, at + size with { X = edge }, ImGui.GetColorU32(Theme.Border));
        if (open is not { } plot)
        {
            // The list says why it's empty.
            new Lettering(ImGui.GetWindowDrawList(), at).Write(plugin.Fonts.Note, 24, 16, 19, Theme.Muted, "A plot's details show here.");
            return;
        }

        at.X += edge;
        size.X -= edge;
        const float pad = 24;
        var tall = Theme.Display == DisplayOption.Immersive ? 136f : 118f;
        DrawPlotScene(plot, at, size.X / scale, tall, pad);
        DrawPlotScroll(plot, "beside", at + new Vector2(0, tall * scale), size - new Vector2(0, tall * scale), pad, now);
    }

    /// <summary>The open plot in place of the list, in a window too small for both. The page's header has its address.</summary>
    private void DrawPlotPage(PlotSpot plot, Vector2 at, Vector2 room, DateTimeOffset now) =>
        DrawPlotScroll(plot, "page", at, room, HuntSide(room.X / ImGuiHelpers.GlobalScale), now);

    /// <summary>What is known about a plot, in a part of the window that scrolls. The scrollbar stands in the margin.</summary>
    private void DrawPlotScroll(PlotSpot plot, string scope, Vector2 at, Vector2 room, float pad, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var width = Math.Min(PlotDetailsWide, (room.X / scale) - (2 * pad));
        ImGui.SetCursorScreenPos(at);
        ImGui.SetNextWindowContentSize(new Vector2((pad + width) * scale, 0));
        using var details = ImRaii.Child($"##plot-{scope}", room);
        if (!details)
        {
            return;
        }

        if (plotDetailsOf != plot.Key)
        {
            plotDetailsOf = plot.Key;
            ImGui.SetScrollY(0);
        }

        ImGui.SetScrollX(0);
        ImGui.Indent(pad * scale);
        Space(14);
        DrawPlotBody(plot, scope, width, now);
        Space(18);
    }

    /// <summary>A plot's details in a window of their own.</summary>
    internal void DrawDetailsWindow(PlotDetailsWindow window)
    {
        var now = DateTimeOffset.UtcNow;
        var state = plugin.Store.Clock.StateAt(now);
        RefreshHunt(state, now);
        var plot = new PlotSpot(window.World, window.District, window.Ward, window.Plot);
        var words = PlotWords(plot);
        switch (WindowHeader.DrawPlot("plot-details", (plot.District, plot.Ward, plot.Plot), words.Line, HuntNight, [new("copy", FontAwesomeIcon.Copy, "Copy the address", 14), WindowHeader.Close])?.Id)
        {
            case "copy":
                CopyAddress(plot.District, plot.Ward, plot.Plot);
                break;
            case "close":
                window.IsOpen = false;
                break;
        }

        var frame = WindowFrame.Of("plot-details");
        frame.Body(() =>
        {
            inPlotWindow = true;
            DrawPlotBody(plot, "window", Math.Min(PlotDetailsWide, ImGui.GetContentRegionAvail().X / ImGuiHelpers.GlobalScale), now);
            inPlotWindow = false;
        });

        // Its own Close button, as well as the one in the header.
        frame.Foot([], [new WindowFrame.Button("done", "Close", () => window.IsOpen = false)]);
    }

    /// <summary>The open plot's address over its own district.</summary>
    private void DrawPlotScene(PlotSpot plot, Vector2 at, float width, float tall, float pad)
    {
        var big = tall > 120;
        var fonts = plugin.Fonts;
        var night = HuntNight ? 1f : 0;
        var isle = big ? 0.5f : 0.44f;
        var draw = ImGui.GetWindowDrawList();
        var land = new Landscape(draw, at, width, tall) { Corner = 0 };
        land.Sky(Skies.For(plot.District), Skies.HomeNight, night);
        land.Isles("day", night, isle, 2, null, [(plot.District, width - (230 * isle) - 6)], near: true);

        var pen = new Lettering(draw, at) { Written = [] };
        var ink = Theme.Of(Palette.For(plot.District).Ink.Mix(new Rgb(255, 255, 255), night));
        var top = 14f;
        var end = pad;
        foreach (var line in AddressOf(plot, shortForm: false).Split(", ", 2) is [var district, var place] ? [district + ",", place] : Array.Empty<string>())
        {
            end = Math.Max(end, pen.Write(fonts.Heading, pad, top, 26.4f, ink, line));
            top += 26.4f;
        }

        if (OnRow(pen.At(pad, 14), pen.At(end, top)))
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip("Click to copy the address.");
            if (RowClick())
            {
                CopyAddress(plot.District, plot.Ward, plot.Plot);
            }
        }

        var (size, price, live) = PlotAt(plot);
        var what = price > 0 ? $"{size}, {Gil.Short(price)}" : size.ToString();
        var world = plugin.Configuration.WatchedWorlds.Count > 1 ? plot.World : null;
        top += 3;

        // A shallow picture has it all in one line, unless that would run into the island.
        var all = world is null ? what : $"{what}, {world}";
        var after = pen.Write(fonts.NoteStrong, pad, top, 18.9f, ink, all);
        if (live is not null)
        {
            Buyers.Draw(pen, after + 11, top + 9.5f, live, ink);
        }

        land.KeepClear(pen);

        var own = Details.Shows(plot.World, plot.District, plot.Ward, plot.Plot);
        List<WindowHeader.Button> buttons = [new("window", FontAwesomeIcon.ExternalLinkAlt, own ? "Close its own window" : "Open in a window of its own", 12, own)];
        if (CurrentPlotsView != PlotsView.Split)
        {
            buttons.Add(new WindowHeader.Button("close", FontAwesomeIcon.Times, "Close", 13));
        }

        var shape = new WindowHeader.ButtonShape(26, 26, 3);
        switch (WindowHeader.Buttons(pen, "plots", width - 10 - shape.WidthOf(buttons.Count), 10, shape, ink, night, false, [.. buttons])?.Id)
        {
            case "window":
                Details.Toggle(plot.World, plot.District, plot.Ward, plot.Plot);
                break;
            case "close":
                openPlot = null;
                break;
        }
    }

    /// <summary>Gets a plot's size and price, and the plot itself while it's for sale.</summary>
    private (PlotSize Size, long Price, LivePlot? Live) PlotAt(PlotSpot plot)
    {
        if (plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot) is { } live)
        {
            return (live.Size, live.Price, live);
        }

        return WatchedAt(plot) is { } watched ? (watched.Size, watched.LastPrice, null) : (default, 0, null);
    }

    // Room between two parts, at 100% UI scale. Unlike a dummy it doesn't add the spacing between items.
    private static void Space(float tall, float wide = 0)
    {
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        ImGui.Dummy(new Vector2(wide, tall) * ImGuiHelpers.GlobalScale);
    }

    /// <summary>Everything about a plot, under its picture.</summary>
    /// <param name="spot">The plot.</param>
    /// <param name="scope">Which of the places that show it this is, so that the same plot can be open in two of them.</param>
    /// <param name="width">How wide it is, at 100% UI scale.</param>
    /// <param name="now">The time.</param>
    private void DrawPlotBody(PlotSpot spot, string scope, float width, DateTimeOffset now)
    {
        var store = plugin.Store;
        var live = store.FindLive(spot.World, spot.District, spot.Ward, spot.Plot);
        var outlook = live is null ? null : OutlookOf(live, now);
        var offer = live is null ? null : OpportunityOf(live, now);
        var ties = plotTies.GetValueOrDefault(spot.HuntKey) ?? [];
        var watched = WatchedAt(spot);
        var big = Theme.Display == DisplayOption.Immersive;
        using var id = ImRaii.PushId(scope);
        DrawPlotActions(spot, live, ties, watched, width, big ? 36 : 28, now);
        Space(13);
        if (live is not null)
        {
            var draw = ImGui.GetWindowDrawList();
            var pen = new Lettering(draw, ImGui.GetCursorScreenPos());
            var y = 0f;
            if (BadgesOf(spot, offer) is { Count: > 0 } badges)
            {
                var x = 0f;
                foreach (var badge in badges)
                {
                    x = DrawPlotBadge(pen, x, 11, badge, true) + 7;
                }

                y += 22 + 9;
            }

            DrawStatusStrip(draw, pen, 0, y, width, store.Status(live, now));
            Space(y + CardStrip + 12);
        }

        if (live is null)
        {
            DrawPlotWords("Not for sale right now", watched is { LastSeenAt: var seen } && seen != default
                ? $"It was last observed {OddsFormat.Ago(now - seen)}. It shows its entries and chance here once it's for sale again."
                : "It shows its entries and chance here once it's for sale again.", width);
        }
        else if (!live.IsLottery)
        {
            DrawPlotWords("No lottery", "PaissaDB lists this plot without a lottery. Check placard to confirm.", width);
        }
        else if (outlook is not null)
        {
            DrawPlotHeadline(outlook, ties, width);
            Space(8);
            DrawEntryGraph(live, outlook, width, mainWindow.X < 700 ? 140 : 146, now);
            DrawEntrySurge(live, outlook, width, now);
        }
        else if (!store.PredictionsReady)
        {
            DrawPlotWords("Working out the chance", "The odds and the entries to expect show here in a moment.", width);
        }
        else
        {
            var status = store.Status(live, now);
            var age = now - (status.ObservedAt ?? now);
            var seen = OddsFormat.Observed(age, status.Status == PlotAvailabilityStatus.AwaitingConfirmation)[0];
            DrawPlotWords(
                status.OpensAt is null ? "Competition unknown" : "No entries yet",
                status.OpensAt is { } from ? $"Entry count available when lottery opens, in {Core.Dashboard.PlaceNotes.Left(from - now)} ({LongLocal(from)})." : $"{status.Brief}. Check placard to confirm.",
                width,
                under: (seen, age > TimeSpan.FromDays(1) ? Theme.Caution : Theme.Muted));
        }

        Space(11.5f);
        DrawPlotFacts(offer, ties, width, big ? 34 : 28);
        DrawPlotNote(spot, watched, width);
        DrawPlotFolds(spot, live, outlook, offer, watched, width, now);
    }

    /// <summary>The way to the plot, who enters for it, its map and its star, in one row.</summary>
    private void DrawPlotActions(PlotSpot spot, LivePlot? live, IReadOnlyList<PlotEntrant> ties, WatchedPlot? watched, float width, float tall, DateTimeOffset now)
    {
        const string Who = "Who enters here";
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        using var shape = new Widgets.Buttons(tall);
        var left = 0f;
        if (LifestreamTravel.IsAvailable)
        {
            var look = live is not null && NeedsALook(plugin.Store.Status(live, now));
            DrawTravel(new TravelPlace(spot.World, spot.District, spot.Ward, spot.Plot), "##travel", TravelLook.Filled, look ? CheckPlacardTip : PlotTip, words: look ? CheckPlacard : "Travel");
#if QA_BUILD
            Qa.QaProbe.MarkItem("plots.travel");
#endif
            left = ((ImGui.GetItemRectMax().X - start.X) / scale) + 10;
        }

        // Who enters can only change while the plot can be entered for: in this lottery, or the next one for a plot that joins then.
        var state = plugin.Store.Clock.StateAt(now);
        DateTimeOffset? period = live is null || huntFrom is null ? null : PlotEntrants.PeriodOf(plugin.Store.Status(live, now), state);
        var said = HuntWords.Enters(ties);
        var need = said is { } s ? 4 + 15 + 8 + pen.Width(fonts.Medium, s.Text) : period is null ? 0 : Widgets.ButtonWidth(Who) / scale;

        // The map's word goes first where there isn't room for everything.
        var star = tall > 30 ? 41f : 34;
        var map = Widgets.IconTextButtonWidth(FontAwesomeIcon.Map, "Map") / scale;
        var brief = left + need > width - star - 10 - map - 10;
        map = brief ? star : map;
        var right = width - star - 10 - map;

        if (watched is not null || live is not null)
        {
            if (DrawPlotIcon(pen.At(width - star, 0), "star", FontAwesomeIcon.Star, new Vector2(star, tall), watched is null ? Theme.Muted : Theme.Accent, false))
            {
                ToggleWatched(spot, live, now);
            }

            Widgets.HoverTip(watched is null ? "Add to your watchlist" : "On your watchlist. Click to stop watching.");
        }

        var shown = PlotMap.IsShowing(spot.District, spot.Plot);
        bool toggled;
        if (brief)
        {
            toggled = DrawPlotIcon(pen.At(right, 0), "map", FontAwesomeIcon.Map, new Vector2(map, tall), shown ? Theme.OnAccent : Theme.Text, shown);
        }
        else
        {
            ImGui.SetCursorScreenPos(pen.At(right, 0));
            using var on = Theme.OnButton(shown);
            toggled = Widgets.IconTextButton(FontAwesomeIcon.Map, "Map##map");
#if TEST_COMMANDS
            Qa.TestHook.Press("plots.map", ref toggled, shown ? "on" : null);
#endif
        }

        if (toggled)
        {
            PlotMap.Toggle(spot.District, spot.Plot);
        }

        Widgets.HoverTip(shown ? "Close the map." : "Open the game's map of the district with a flag on this plot.");

        if (said is { } enters)
        {
            var ink = HuntInk(enters.Tone);
            var words = pen.Fit(fonts.Medium, enters.Text, right - 10 - left - 27);
            var x = left + 4;
            ImGui.SetCursorScreenPos(pen.At(x - 4, 0));
            var clicked = ImGui.InvisibleButton("##who", new Vector2(4 + 23 + pen.Width(fonts.Medium, words) + 4, tall) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press("plots.enters", ref clicked, enters.Text);
#endif
            var hovered = period is not null && ImGui.IsItemHovered();
            pen.Icon(FontAwesomeIcon.CheckCircle, x + 7.5f, tall / 2, 15, ink);
            var end = pen.Write(fonts.Medium, x + 23, 0, tall, ink, words);
            if (period is not null)
            {
                Widgets.Outline(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), 6 * scale);
            }

            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                ImGui.GetWindowDrawList().AddLine(pen.At(x + 23, (tall / 2) + 9), pen.At(end, (tall / 2) + 9), ImGui.GetColorU32(ink), scale);
            }

            Widgets.HoverTip((words == enters.Text ? string.Empty : enters.Text + "\n") + (period is null ? string.Empty : "Click to change who enters here."));
            if (clicked && period is not null)
            {
                ImGui.OpenPopup("##enters");
            }
        }
        else if (period is not null)
        {
            ImGui.SetCursorScreenPos(pen.At(left, 0));
            var choose = Widgets.Button($"{(left + need > right - 6 ? "Enter" : Who)}##who");
#if TEST_COMMANDS
            Qa.TestHook.Press("plots.enters", ref choose, "nobody");
#endif
            if (choose)
            {
                ImGui.OpenPopup("##enters");
            }

            Widgets.HoverTip("Pick the characters who enter for this plot, and see the odds.");
        }

        ImGui.SetCursorScreenPos(start);
        Space(tall);

        // The list opens under its button, as long as it stays on the page.
        var list = EntrantsWide + (ImGui.GetStyle().WindowPadding.X * 2 / scale);
        ImGui.SetNextWindowPos(pen.At(Math.Max(0, Math.Min(left, width - list)), tall + 6), ImGuiCond.Appearing);
        DrawPlotEntrants(live, period, now);
    }

    /// <summary>A small pill in the row of buttons with only an icon on it. Returns true when it's clicked.</summary>
    private static bool DrawPlotIcon(Vector2 at, string id, FontAwesomeIcon icon, Vector2 size, Vector4 ink, bool on)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetCursorScreenPos(at);
        bool clicked;
        using (Theme.OnButton(on))
        {
            clicked = ImGui.Button($"##{id}", size * scale);
        }

#if TEST_COMMANDS
        Qa.TestHook.Press($"plots.{id}", ref clicked, on ? "on" : null);
#endif
        Widgets.DrawIcon(icon, at + (size * scale / 2), 14 * scale, ImGui.GetColorU32(ink));
        return clicked;
    }

    /// <summary>A few large words with an explanation, where a plot has no chance to show.</summary>
    private void DrawPlotWords(string title, string words, float width, Vector4? colour = null, (string Text, Vector4 Ink)? under = null)
    {
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var top = 0f;
        foreach (var line in pen.Wrap(fonts.Heading, title, width))
        {
            pen.Write(fonts.Heading, 0, top, 26.4f, colour ?? Theme.Text, line);
            top += 26.4f;
        }

        top += 3;
        if (under is { } note)
        {
            pen.Write(fonts.Note, 0, top - 1, 18.9f, note.Ink, note.Text);
            top += 24;
        }

        foreach (var line in pen.Wrap(fonts.Body, words, width))
        {
            pen.Write(fonts.Body, 0, top, 21, Theme.Muted, line);
            top += 21;
        }

        Space(top);
    }

    /// <summary>The chance as the largest number on the page, with whose it is and the count it comes from beside it.</summary>
    private void DrawPlotHeadline(PlotOutlook outlook, IReadOnlyList<PlotEntrant> ties, float width)
    {
        const float tall = 55;
        const float line = 18.4f;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var words = PlotHeadline.Of(outlook, ties);
        var x = 0f;
        if (words.Rough)
        {
            using var pushed = fonts.Display.Push();
            Widgets.DrawTilde(pen.At(0, tall / 2) - new Vector2(0, ImGui.GetTextLineHeight() / 2), Theme.Muted);
            x = Widgets.TildeWidth() / scale;
        }

        // The first digit has some room of its own at the left.
        var end = pen.Write(fonts.Display, x - 2, 0, tall, words.Known ? Theme.Text : Theme.Muted, words.Figure);
        if (outlook.Count.EntriesOpen && words.Known && OnRow(pen.At(0, 0), pen.At(end, tall)))
        {
            Widgets.Tooltip($"The chance when entries close, averaged over every count they may end at.\nIf they closed now: {outlook.CurrentOddsText}.\n"
                + (words.Rough ? "A rough estimate, little data so far." : "An estimate, not a promise.")
                + (outlook.Freshness == CountFreshness.Stale ? "\nThe entry count may be outdated, so this is likely a best case." : string.Empty));
        }

        var left = end + 18;
        bool Fits(string text) => pen.Width(fonts.Note, text) <= width - left;
        var count = Fits(words.Count) ? words.Count : words.Brief;
        var whose = words.Likely.Length == 0 ? words.Whose : $"{words.Whose}, {words.Likely}";
        List<(string Text, Vector4 Ink)> lines =
        [
            .. (Fits(whose) ? [whose] : words.Likely.Length == 0 ? pen.Wrap(fonts.Note, whose, width - left) : [words.Whose + ",", words.Likely]).Select(l => (l, Theme.Muted)),
            .. pen.Wrap(fonts.Note, count, width - left).Select(l => (l, QuietInk(words.Tone))),
        ];
        var top = (tall - (lines.Count * line)) / 2;
        foreach (var (text, ink) in lines)
        {
            pen.Write(fonts.Note, left, top, line, ink, text);
            top += line;
        }

        if (outlook.Count.EntriesOpen && OnRow(pen.At(left, tall / 2), pen.At(left + pen.Width(fonts.Note, count), tall)))
        {
            Widgets.Tooltip("Everyone's entries, as PaissaDB last had them. The count only changes when somebody with PaissaHouse opens the placard, so the real one can be higher.");
        }

        Space(tall);
    }

    /// <summary>Warns that most of the entries are still to come, for a plot whose number looks better than it is.</summary>
    private void DrawEntrySurge(LivePlot live, PlotOutlook outlook, float width, DateTimeOffset now)
    {
        if (!outlook.Count.EntriesOpen || plugin.Store.Projection(now) is not { } model || PlotInsights.SurgeWarning(outlook, model.Growth, PlotTraits.Of(live)) is not { } words)
        {
            return;
        }

        Space(8);
        var fonts = plugin.Fonts;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        pen.Icon(FontAwesomeIcon.Clock, 6, 9.5f, 12, Theme.Caution);
        var top = 0f;
        foreach (var line in pen.Wrap(fonts.Note, words, width - 20.5f))
        {
            pen.Write(fonts.Note, 20.5f, top, 18.9f, Theme.Caution, line);
            top += 18.9f;
        }

        Space(top);
    }

    /// <summary>What the plot means for the player, in a line each: the goal it's for, the gil, and the house that would move.</summary>
    private void DrawPlotFacts(Opportunity? offer, IReadOnlyList<PlotEntrant> ties, float width, float tall)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        Widgets.Rule(start, width * scale);
        if (offer is null)
        {
            return;
        }

        var top = 0f;
        void Row(FontAwesomeIcon icon, Vector4 ink, string text, string note, string? more = null, string? about = null)
        {
            var from = note.Length == 0 ? width : pen.Right(fonts.Note, width, top, tall, Theme.Muted, note);
            pen.Icon(icon, 6, top + (tall / 2), 12, ink);
            var shown = pen.Fit(fonts.Body, text, from - 12 - 20.5f);
            pen.Write(fonts.Body, 20.5f, top, tall, Theme.Text, shown);
            if ((about is not null || shown != text) && OnRow(pen.At(0, top), pen.At(width, top + tall)))
            {
                Widgets.Tooltip(about ?? text);
            }

            top += tall;
            foreach (var line in more is null ? [] : pen.Wrap(fonts.Note, more, width - 20.5f))
            {
                pen.Write(fonts.Note, 20.5f, top - 4, 18.9f, Theme.Muted, line);
                top += 18.9f;
            }

            top += more is null ? 0 : 4;
            Widgets.Rule(pen.At(0, top), width * scale);
        }

        // Whether a character can enter at all comes first. For a plot that's already somebody's it's no question any more.
        var fit = offer.Eligibility;
        if (fit.Status == EligibilityStatus.Ineligible)
        {
            Row(FontAwesomeIcon.Ban, Theme.Bad, EntryWords(fit.Status).Text, string.Empty, fit.Reason + ".");
        }
        else if (fit.Status == EligibilityStatus.Unknown && offer.Goals.Count == 0 && !ties.Any(t => t.Tie != PlotTie.Suggested))
        {
            Row(FontAwesomeIcon.QuestionCircle, Theme.Caution, EntryWords(fit.Status).Text, string.Empty, fit.Reason + ".");
        }

        foreach (var fact in PlotFactsOf(offer, ties))
        {
            var (icon, ink) = (fact.Kind, fact.Tone) switch
            {
                (FactKind.Move, _) => (FontAwesomeIcon.ExchangeAlt, Theme.Muted),
                (_, HuntTone.Done) => (FontAwesomeIcon.Check, Theme.Good),
                _ => (FontAwesomeIcon.ExclamationTriangle, Theme.Caution),
            };
            Row(icon, ink, fact.Text, fact.Note, about: fact.Kind == FactKind.Move ? AboutMove(offer.Relocation!) : null);
        }

        Space(top);
    }

    private IReadOnlyList<PlotFact> PlotFactsOf(Opportunity offer, IReadOnlyList<PlotEntrant> ties)
    {
        // Whoever enters here pays for it, or else the character being played would.
        var here = ties.FirstOrDefault(t => t.Tie is PlotTie.Entered or PlotTie.Chosen);
        var playing = plugin.Store.Characters.Find(LoggedInCharacter);
        var (id, name) = here is not null ? (here.CharacterId, here.First)
            : playing is not null && playing.HomeWorldName.Equals(offer.Plot.World, StringComparison.OrdinalIgnoreCase) ? (playing.ContentId, playing.Name.Split(' ')[0])
            : (0UL, null);
        var gil = plugin.Store.Data.Gil.FirstOrDefault(g => g.CharacterId == id)?.Total;
        return PlotFacts.Of(offer, name, gil, here?.Tie == PlotTie.Entered, home => home.Nickname.Length > 0 ? home.Nickname : HousingInfo.ShortName(home.District));
    }

    private static string AboutMove(RelocationMatch move) =>
        $"A win moves the house from {HomeText.Name(move.Estate, brief: false)} to this plot.\n"
        + $"About {Math.Round(RelocationMath.RefundShare * 100):0}% of the old plot's price comes off the new one.";

    // The watched plot whose note is being written in its details.
    private Guid? plotNoteEditing;
    private bool plotNoteFocus;

    /// <summary>The player's own note about a plot. A click on it opens it for writing.</summary>
    private void DrawPlotNote(PlotSpot spot, WatchedPlot? watched, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        Space(11);
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        if (watched is null)
        {
            // What the player wrote while they watched it is kept, and comes back with the star (Renomaly, 2026-12-12).
            var words = KeptAt(spot) is null ? "Star this plot to add your own note, a checklist and photos." : "Star it again to bring back your note, checklist and photos.";
            var y = 0f;
            foreach (var line in pen.Wrap(fonts.Note, words, width))
            {
                pen.Write(fonts.Note, 0, y, 18.9f, Theme.Muted, line);
                y += 18.9f;
            }

            Space(y + 11);
            return;
        }

        if (plotNoteEditing == watched.Id)
        {
            var note = watched.Note;
            if (plotNoteFocus)
            {
                ImGui.SetKeyboardFocusHere();
                plotNoteFocus = false;
            }

            if (ImGui.InputTextMultiline($"##plot-note-{watched.Id}", ref note, 500, new Vector2(width * scale, 74 * scale)))
            {
                watched.Note = note;
            }

            if (ImGui.IsItemDeactivated())
            {
                watched.Note = watched.Note.Trim();
                plotNoteEditing = null;
                plugin.Store.Save();
            }

            Space(11);
            return;
        }

        var empty = watched.Note.Length == 0;
        var x = empty ? 0 : pen.Write(fonts.Strong, 0, 0, 21, Theme.Text, "Your note") + 9;
        var top = 0f;
        if (empty)
        {
            x = pen.Write(fonts.Medium, 0, 0, 21, Theme.Accent, "Add a note");
            top = 21;
        }
        else
        {
            // It starts beside its name and goes on under it.
            var from = x;
            foreach (var part in watched.Note.Split('\n', StringSplitOptions.TrimEntries))
            {
                foreach (var line in WrapFrom(pen, part, from, width))
                {
                    pen.Write(fonts.Body, from, top, 21, Theme.Muted, line);
                    top += 21;
                    from = 0;
                }
            }

            x = width;
        }

        ImGui.SetCursorScreenPos(start);
        var edit = ImGui.InvisibleButton("##plot-note", new Vector2(Math.Max(1, x), top) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press("plots.note", ref edit);
#endif
        if (edit)
        {
            (plotNoteEditing, plotNoteFocus) = (watched.Id, true);
        }

        Widgets.Outline(start - new Vector2(3 * scale), start + (new Vector2(x + 3, top + 3) * scale), 5 * scale);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(empty ? ImGuiMouseCursor.Hand : ImGuiMouseCursor.TextInput);
            Widgets.Tooltip(empty ? "Only for you. It stays on your computer." : "Click to change your note");
        }

        ImGui.SetCursorScreenPos(start + new Vector2(0, top * scale));
        Space(11);
    }

    // Words on as many lines as they need, the first of which starts further to the right.
    private IEnumerable<string> WrapFrom(Lettering pen, string text, float from, float width)
    {
        var font = plugin.Fonts.Body;
        var first = pen.Wrap(font, text, width - from)[0];
        yield return first;
        if (first.Length < text.Length)
        {
            foreach (var line in pen.Wrap(font, text[first.Length..].TrimStart(), width))
            {
                yield return line;
            }
        }
    }

    private WatchedPlot? KeptAt(PlotSpot spot) =>
        plugin.Store.Watchlist.FindKept(spot.World, new PlacardInfo(spot.District, spot.Ward, spot.Plot, default, 0, false, false));
}
