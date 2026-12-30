using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// The Plots page's Cards layout (Renomaly's concept, 2026-12-11, and the approved mock-up of 2026-12-24): one card per plot with
/// its status, its chance, its competition and what can be done about it.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>"Tags  ↘ Low competition  ↗ High demand": the icons on the cards shown, in one line that wraps if needed.</summary>
    private static void DrawTagLegend(IEnumerable<PlotTag> shown)
    {
        var tags = shown.GroupBy(t => t.Kind).OrderBy(g => g.Key).Select(g => (Icon: TagIcon(g.Key), g.First().Text)).ToList();
        if (tags.Count == 0)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextColored(Theme.Faint, "Tags");
        foreach (var (icon, text) in tags)
        {
            var needed = Widgets.IconWidth(icon) + (5 * scale) + ImGui.CalcTextSize(text.Words).X;
            ImGui.SameLine(0, 16 * scale);
            if (ImGui.GetContentRegionAvail().X < needed)
            {
                ImGui.NewLine();
            }

            ImGui.BeginGroup();
            Widgets.Icon(icon, Theme.Quiet(text.Tone));
            ImGui.SameLine(0, 5 * scale);
            ImGui.TextColored(Theme.Muted, text.Words);
            ImGui.EndGroup();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(text.About);
            }
        }

        ImGuiHelpers.ScaledDummy(2f);
    }

    /// <summary>
    /// The card grid. Columns follow the space: as many as fit at a minimum usable card width, one in a narrow window, three
    /// or more in a wide one. Plots nobody has seen in this lottery come last, under a heading of their own, and after only a
    /// few come the next lottery's.
    /// </summary>
    private void DrawOpportunityCards(PlotsList list, PlotRowShape shape, float room, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var (side, sort) = (shape.Left, plugin.Store.Data.PlotFilter.Sort);
        List<Opportunity> shown = [.. list.Rows.Select(r => r.Offer!)];

        // The details can be closed elsewhere too, such as with their own Close.
        var kept = keptCard ?? (openPlot is null && cardsOpen is not null ? seenCard : null);
        (keptCard, seenCard, cardsOpen) = (null, null, openPlot);
        ImGuiHelpers.ScaledDummy(5f);
        ImGui.Indent(side * scale);

        // Said once above the cards rather than on each: the one-entry default, and what "~" means. Once entries have
        // closed, only the plots someone entered have a chance.
        if (shown.Any(o => o.Open))
        {
            Widgets.WrappedText(Theme.Faint, "Chances assume one entry until you enter or plan entries.");
            DrawRoughNote(shown.Any(IsRough), "is a rough estimate, little data so far");
            ImGuiHelpers.ScaledDummy(2f);
        }

        var spacing = ImGui.GetStyle().ItemSpacing.X;

        // The cards end where the toolbar over them does.
        var available = ImGui.GetContentRegionAvail().X - ((side > 18 ? 6 : 0) * scale);
        var minimum = CardMinWidth * scale;
        var columns = Math.Clamp((int)((available + spacing) / (minimum + spacing)), 1, 4);
        var width = (available - (spacing * (columns - 1))) / columns;
        var half = MathF.Floor(((width / scale) - 32) / 2) - 16;
        cardChanceScale = ChanceScaleFor(shown);

        var gap = (spacing * 0.25f) + (2 * ImGui.GetStyle().ItemSpacing.Y);
        var sure = shown.Where(o => !IsUnsure(o)).Chunk(columns).ToList();
        var unsure = shown.Where(IsUnsure).Chunk(columns).ToList();

        // With room under them, as many rows of the next lottery's as fit follow.
        var later = NextAfter(list, now).ConvertAll(r => r.Offer!);
        List<Opportunity[]> next = [];
        if (later.Count > 0)
        {
            var legend = shown.Concat(later).Any(o => CardTagsOf(o).Any()) ? 26 : 0;
            var free = RoomBelow() - legend - (unsure.Count > 0 ? 50 : 0) - NextTall - sure.Concat(unsure).Sum(HeightOf);
            next = [.. later.Chunk(columns).TakeWhile(row => (free -= HeightOf(row)) >= 0)];
        }

        DrawTagLegend(shown.Concat(next.SelectMany(r => r)).SelectMany(CardTagsOf));
        sure.ForEach(DrawRow);
        if (unsure.Count > 0)
        {
            DrawUnconfirmedHeading(unsure.Sum(r => r.Length), available / scale, first: sure.Count == 0);
            unsure.ForEach(DrawRow);
        }

        DrawNextHeading(shape, room, next.Sum(r => r.Length), later.Count);
        next.ForEach(DrawRow);
        ImGui.Unindent(side * scale);
        ImGuiHelpers.ScaledDummy(6f);

        // Cards in a row are as tall as the one with the most to say (Renomaly, 2026-12-24).
        float TallOf(Opportunity[] row) => row.Max(o => CardOf(o, sort, half, now).Tall);

        float HeightOf(Opportunity[] row) => CardBody + TallOf(row) + 12 + CardFoot + (gap / scale);

        void DrawRow(Opportunity[] row)
        {
            var tall = TallOf(row);
            var x = ImGui.GetCursorPosX();
            var high = (CardBody + tall + 12 + CardFoot) * scale;
            if (kept is { } stays && row.Any(o => stays.Plot.Is(PlotSpot.Of(o.Plot))))
            {
                KeepCard(stays.Down, high);
            }

            var down = ImGui.GetCursorScreenPos().Y - ImGui.GetWindowPos().Y;
            if (down > -high / 2 && down < ImGui.GetWindowHeight() - (high / 2))
            {
                // The open one while it can be seen, else the first that can.
                var open = Array.Find(row, o => openPlot is { } plot && plot.Is(PlotSpot.Of(o.Plot)));
                seenCard = open is not null || seenCard is null ? (PlotSpot.Of((open ?? row[0]).Plot), down) : seenCard;
            }

            var before = openPlot;
            for (var i = 0; i < row.Length; i++)
            {
                if (i > 0)
                {
                    ImGui.SameLine(x + ((width + spacing) * i));
                }

                DrawOpportunityCard(row[i], CardOf(row[i], sort, half, now).Words, now, width, high, half, tall);
            }

            if (openPlot != before && (openPlot ?? before) is { } moved)
            {
                keptCard = (moved, down);
            }

            ImGui.Dummy(new Vector2(0, spacing * 0.25f));
        }
    }

    /// <summary>The heading over the plots nobody has seen since the last lottery.</summary>
    private void DrawUnconfirmedHeading(int count, float width, bool first)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var top = first ? 2 : 14f;
        pen.Icon(FontAwesomeIcon.QuestionCircle, 8, top + 13, 15, Theme.Attention);
        var after = pen.Write(plugin.Fonts.Lead, 24, top, 26, Theme.Attention, $"{count} unconfirmed");
        pen.Write(plugin.Fonts.Note, after + 12, top + 1.5f, 26, Theme.Muted, pen.Fit(plugin.Fonts.Note, ["Nobody has checked these since the last lottery, so they may have been claimed. Check a placard to confirm.", "They may have been claimed. Check a placard to confirm.", "They may have been claimed."], width - after - 12));
        ImGui.Dummy(new Vector2(1, (top + 32) * scale));
    }

    /// <summary>What the drawn "~" before a chance means, after the line above or under it where there's no room.</summary>
    private static void DrawRoughNote(bool any, string means)
    {
        if (!any)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        Widgets.Beside(Widgets.TildeWidth() + ImGui.CalcTextSize(means).X + (4 * scale), 8 * scale);
        Widgets.Tilde(Theme.Faint);
        ImGui.SameLine(0, 4 * scale);
        ImGui.TextColored(Theme.Faint, means);
    }

    /// <summary>The narrowest a plot card gets, at 100% UI scale: room for the two halves and the buttons.</summary>
    private const float CardMinWidth = 396;

    // That nobody can enter is a badge on a card, so it's no tag there.
    private IEnumerable<PlotTag> CardTagsOf(Opportunity o) => TagsOf(o).Where(t => t.Kind != PlotTagKind.CantEnter);

    // The card whose Details was clicked and how far down it stood: the cards move together when the details open beside
    // them, and this one stays where the player looks.
    private (PlotSpot Plot, float Down)? keptCard;

    // The card that stays when the details close in another way, and the plot whose details were open, both as last drawn.
    private (PlotSpot Plot, float Down)? seenCard;
    private PlotSpot? cardsOpen;

    /// <summary>Scrolls the cards so that the row that's drawn next stands as far down as a card of it did.</summary>
    /// <param name="was">How far down that was, in pixels.</param>
    /// <param name="tall">How tall the row is, in pixels.</param>
    private static void KeepCard(float was, float tall)
    {
        var down = Math.Clamp(was, 0, Math.Max(0, ImGui.GetWindowHeight() - tall));
        ImGui.SetScrollY(Math.Max(0, ImGui.GetCursorPosY() - down));
    }

    private static string CardId(Opportunity o) => "##plot-card-" + PlotKey(o.Plot);

    /// <summary>The highest chance the cards' range bars show. Every card in the list shares it, so bars compare honestly.</summary>
    private double cardChanceScale = 0.2;

    /// <summary>The bar scale for a list: the highest forecast rounded up to 10, 20, 30, 50, 75 or 100%.</summary>
    private static double ChanceScaleFor(IEnumerable<Opportunity> shown)
    {
        var top = shown
            .Select(o => o.Outlook is { } ol ? (ol.Count.EntriesOpen ? ol.ProjectedChanceHigh ?? ol.ProjectedChance : null) ?? ol.CurrentChance : null)
            .Where(c => c is not null)
            .Select(c => c!.Value)
            .DefaultIfEmpty(0)
            .Max();
        return new[] { 0.1, 0.2, 0.3, 0.5, 0.75 }.FirstOrDefault(step => top <= step, 1.0);
    }

    // Which plot it is stands on its district's own picture (Renomaly chose "The plot on a banner", 2026-12-25), so that the
    // districts are told apart at a glance. Minimal has no pictures: there it's the round icon.
    private static float CardBanner => Theme.Display switch
    {
        DisplayOption.Immersive => 84,
        DisplayOption.Compact => 70,
        _ => 0,
    };

    // Where a card's parts start: its status under which plot it is, and what is known about it under that. The buttons stand
    // at its foot.
    private static float CardStatus => CardBanner > 0 ? CardBanner + 10 : 70;

    private const float CardStrip = 30;

    private static float CardBody => CardStatus + CardStrip + 11;

    private const float CardFoot = 65;

    // Between who enters and the star, whose own picture stands well inside its button.
    private const float CardStarGap = 4;

    /// <summary>
    /// One plot card: which plot it is, a strip with its status, what is known about it in that status, and the buttons. The
    /// parts stand in the same places on every card.
    /// </summary>
    /// <param name="o">The plot.</param>
    /// <param name="words">What the card says.</param>
    /// <param name="now">The time.</param>
    /// <param name="width">How wide the card is, in pixels.</param>
    /// <param name="height">How tall it is, in pixels.</param>
    /// <param name="half">How wide each half of what it says is, at 100% UI scale.</param>
    /// <param name="tall">How tall that is.</param>
    private void DrawOpportunityCard(Opportunity o, PlotCard words, DateTimeOffset now, float width, float height, float half, float tall)
    {
        var plot = o.Plot;
        var key = PlotKey(plot);
        var focused = BeginFocus(key);
        var scale = ImGuiHelpers.GlobalScale;
        var spot = PlotSpot.Of(plot);
        var shown = openPlot is { } open && open.Is(spot);
        var unsure = IsUnsure(o);
        if (Lantern.Any)
        {
            var corner = ImGui.GetCursorScreenPos();
            Lantern.Spot(RowKey(spot), corner, corner + new Vector2(width, height));
        }

        using (var background = ImRaii.PushColor(ImGuiCol.ChildBg, unsure && !shown ? Vector4.Zero : shown ? Theme.Surface2 : Theme.Surface))
        using (var card = ImRaii.Child(CardId(o), new Vector2(width, height), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            background.Pop();
            if (card)
            {
                var draw = ImGui.GetWindowDrawList();
                var at = ImGui.GetWindowPos();
                var pen = new Lettering(draw, at);
                var (w, h) = (width / scale, height / scale);
                var round = ImGui.GetStyle().ChildRounding;
                if (CardBanner > 0)
                {
                    DrawCardBanner(plot, draw, pen, w, round / scale);
                    DrawStatusStrip(draw, pen, 12, CardStatus, w - 24, StatusOf(o, now), (from, end) => DrawCardMarks(o, spot, pen, from, end, CardStatus + (CardStrip / 2)));
                }
                else
                {
                    Widgets.Disc(plot.District, pen.At(16, 14), 44 * scale);
                    var titled = DrawCardPlot(plot, pen, 72, 13, 38, plugin.Fonts.Stat, plugin.Fonts.Note, Theme.Text, Theme.Muted);
                    DrawCardMarks(o, spot, pen, titled + 14, w - 14, 25);
                    DrawStatusStrip(draw, pen, 12, CardStatus, w - 24, StatusOf(o, now));
                }

                DrawCardBody(o, words, pen, 16, CardBody, half, tall);
                Widgets.Rule(pen.At(16, h - CardFoot), (w - 32) * scale);
                ImGui.SetCursorScreenPos(pen.At(16, h - CardFoot + 16));
                using (unsure ? null : Theme.OnPanel())
                using (ImRaii.Child($"{CardId(o)}-foot", new Vector2((w - 32) * scale, 48 * scale), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
                {
                    DrawCardActions(o, key, shown, words.Reading.Action, now);
                }

                // Gold is for the few plots that one of the player's characters goes for (Renomaly, 2026-12-24).
                var pick = IsPick(spot);
                if (unsure)
                {
                    // The dashes go around what isn't certain, not over the picture.
                    draw.PushClipRect(pen.At(0, CardBanner), at + new Vector2(width, height), true);
                    Dashes(draw, at + new Vector2(scale), at + new Vector2(width, height) - new Vector2(scale), round, pick ? Theme.WithAlpha(Theme.Accent, 0.6f) : Theme.WithAlpha(Theme.Muted, 0.55f), scale);
                    draw.PopClipRect();
                }
                else if (pick)
                {
                    draw.AddRect(at + new Vector2(0.5f * scale), at + new Vector2(width, height) - new Vector2(0.5f * scale), ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, 0.6f)), round, ImDrawFlags.None, scale);
                }
            }
        }

        // Only the Details button opens the details; a click elsewhere on the card does nothing (Renomaly, 2026-12-12).
        PlotMenu($"card-{key}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label, clickable: false);
        EndFocus(focused);
    }

    // The plot's district over the card, with which plot it is on its sky.
    private void DrawCardBanner(LivePlot plot, ImDrawListPtr draw, Lettering pen, float width, float corner)
    {
        const float Wide = 374, Left = 16;
        var (fonts, night, tall) = (plugin.Fonts, HuntNight ? 1f : 0, CardBanner);
        var land = new Landscape(draw, pen.At(0, 0), width, tall) { Corner = corner };
        land.Sky(Skies.For(plot.District), Skies.HomeNight, night);

        // The painting comes up where the words end.
        var words = Left + pen.Width(fonts.NoteStrong, CardWhat(plot) + Gil.Short(plot.Price)) + 52;
        var picture = Picture.Home(plot.District, night: false);
        var from = Math.Max(words, width - Wide + 20);
        land.Place(picture, Picture.Home(plot.District, night: true), night, Wide / picture.Width, 14, from - 16, from + 84, clouds: false);

        var ink = Theme.Of(Palette.For(plot.District).Ink.Mix(new Rgb(255, 255, 255), night));
        var top = (tall - 60) / 2;
        DrawCardPlot(plot, pen, Left, top + 2, top + 32, fonts.Heading, fonts.NoteStrong, ink, ink);
    }

    private static string CardWhat(LivePlot plot) => $"{HousingInfo.ShortName(plot.District)}, {plot.Size}, ";

    // Writes which plot it is, what it costs and who can have it, and returns where its name ends. Only its name copies the
    // address (Renomaly, 2026-12-11).
    private float DrawCardPlot(LivePlot plot, Lettering pen, float x, float top, float second, IFontHandle name, IFontHandle about, Vector4 ink, Vector4 quiet)
    {
        var titled = pen.Write(name, x, top, 24, ink, $"Ward {plot.Ward}, Plot {plot.Plot}");
        var priced = pen.Write(about, x, second, 19, quiet, CardWhat(plot));
        var after = pen.Write(about, priced, second, 19, quiet, Gil.Short(plot.Price));
        PriceTip(pen.At(priced, second), pen.At(after, second + 19), plot.Price);
        Buyers.Draw(pen, after + 11, second + 9.5f, plot, quiet);
        CopyAddressAt(pen.At(x, top + 1), pen.At(titled, top + 24), plot);
        return titled;
    }

    // Draws what sets a plot apart for the player, in the same corner on every card, and returns where that starts.
    private float DrawCardMarks(Opportunity o, PlotSpot spot, Lettering pen, float from, float end, float middle)
    {
        List<PlotTag> tags = [.. CardTagsOf(o)];
        var start = DrawPlotBadgesTo(pen, from + (tags.Count * 24), end, middle, CardBadgesOf(spot, o));
        var corner = start - (start < end ? 14 : 16);
        foreach (var tag in tags.TakeWhile(_ => corner - 8 > from - 8))
        {
            pen.Icon(TagIcon(tag.Kind), corner, middle, 15, Theme.Quiet(tag.Text.Tone));
            if (OnRow(pen.At(corner - 12, middle - 11), pen.At(corner + 12, middle + 11)))
            {
                AboutTip(tag.Text, worded: false);
            }

            start = corner - 8;
            corner -= 24;
        }

        return start;
    }

    private PlotStatus StatusOf(Opportunity o, DateTimeOffset now) => o.Status ?? plugin.Store.Status(o.Plot, now);

    // Where the lines under a half's figure start, and how far apart they are.
    private const float PartLines = 51;
    private const float PartLine = 18.5f;

    // What the cards say and how much room that takes, worked out once a second: a world can have more than a hundred plots
    // for sale, and from one frame to the next nothing about them changes.
    private readonly Dictionary<Opportunity, (PlotCard Words, float Tall)> plotCards = new(ReferenceEqualityComparer.Instance);
    private (PlotSort Sort, float Half, long Second) plotCardsFor;

    private (PlotCard Words, float Tall) CardOf(Opportunity o, PlotSort sort, float half, DateTimeOffset now)
    {
        var wanted = (sort, half, now.ToUnixTimeSeconds());
        if (plotCardsFor != wanted)
        {
            plotCardsFor = wanted;
            plotCards.Clear();
        }

        if (!plotCards.TryGetValue(o, out var card))
        {
            var words = PlotCard.Of(o, StatusOf(o, now), sort, now, TimeZoneInfo.Local);
            var pen = new Lettering(ImGui.GetWindowDrawList(), Vector2.Zero);
            var lines = new[] { words.Left, words.Right }.Max(p => p.Lines.Sum(l => CardLines(pen, l, half).Count));
            card = plotCards[o] = (words, Math.Max(words.HasRange ? 104 : 0, PartLines + (lines * PartLine) + 1));
        }

        return card;
    }

    // Shorter words where there are some, else a second line.
    private IReadOnlyList<string> CardLines(Lettering pen, PlotCardLine line, float room)
    {
        var font = plugin.Fonts.Note;
        if (line.Ways.Count > 1)
        {
            return [pen.Fit(font, line.Ways, room)];
        }

        var lines = pen.Wrap(font, line.Ways[0], room);
        return lines.Count <= 2 ? lines : [lines[0], pen.Fit(font, string.Join(' ', lines.Skip(1)), room)];
    }

    /// <summary>Writes what is known about a plot, in two halves with a thin rule between them.</summary>
    private void DrawCardBody(Opportunity o, PlotCard card, Lettering pen, float x, float top, float half, float tall)
    {
        var fonts = plugin.Fonts;
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.GetWindowDrawList().AddLine(pen.At(x + half + 16, top + 3), pen.At(x + half + 16, top + tall - 2), ImGui.GetColorU32(Theme.Border), scale);
        Part(card.Left, x, card.Left.Large && card.HasRange && IsRough(o));
        Part(card.Right, x + half + 32, false);
        if (!card.HasRange || o.Outlook is not { } outlook)
        {
            return;
        }

        ImGui.SetCursorScreenPos(pen.At(x, top + 73));
        ChanceBar(outlook.ProjectedChanceLow, outlook.ProjectedChanceHigh, outlook.ProjectedChance ?? outlook.CurrentChance, half * scale, cardChanceScale);
        pen.Write(fonts.Note, x, top + 85, 19, Theme.Muted, PlotOutlook.ChanceNote(outlook));
        var end = $"{cardChanceScale * 100:0}%";
        pen.Right(fonts.Note, x + half, top + 85, 19, Theme.Faint, end);
        if (OnRow(pen.At(x, top + 70), pen.At(x + half, top + 104)))
        {
            Widgets.Tooltip($"The chance once entries close, and where it's likely to end up.\nEvery card's bar runs from 0% to {end}, so bars compare fairly.");
        }

        void Part(PlotCardPart part, float at, bool rough)
        {
            pen.Write(fonts.Note, at, top, 19, Theme.Faint, part.Label);
            var from = at;
            if (rough)
            {
                using var hero = fonts.Hero.Push();
                Widgets.DrawTilde(pen.At(at, top + 35) - new Vector2(0, ImGui.GetTextLineHeight() / 2), Theme.Faint);
                from += Widgets.TildeWidth() / scale;
            }

            // The figures of both halves stand on one line.
            var font = part.Large ? fonts.Hero : fonts.Stat;
            pen.Stand(font, from, top + 19 + pen.Foot(fonts.Hero, 32), Theme.Text, pen.Fit(font, part.Figure, half - (from - at)));
            var y = top + PartLines;
            foreach (var line in part.Lines)
            {
                var ink = Theme.Quiet(line.Tone);
                var (start, end, words) = (y, at, CardLines(pen, line, half));
                foreach (var said in words)
                {
                    end = Math.Max(end, pen.Write(fonts.Note, at, y, PartLine, ink, said));
                    y += PartLine;
                }

                // What didn't fit comes first, then what it means.
                var cut = words[^1].EndsWith('…') ? line.Ways[0] : null;
                if ((cut ?? line.About) is not null && OnRow(pen.At(at, start), pen.At(end, y)))
                {
                    Widgets.Tooltip(string.Join('\n', new[] { cut, line.About }.OfType<string>()));
                }
            }
        }
    }

    /// <summary>
    /// A track from 0 to the list's shared top with the forecast range shaded and a dot at the estimate. Without an estimate
    /// there's nothing to compare, and only its room is left, for the lines under it to stay level with the other cards'.
    /// </summary>
    private static void ChanceBar(double? low, double? high, double? chance, float width, double top)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var height = 6 * scale;
        var pos = ImGui.GetCursorScreenPos() + new Vector2(0, 2 * scale);
        ImGui.Dummy(new Vector2(width, height + (4 * scale)));
        if (chance is not { } estimate)
        {
            return;
        }

        var draw = ImGui.GetWindowDrawList();
        float X(double p) => pos.X + (float)(Math.Clamp(p / top, 0, 1) * width);

        draw.AddRectFilled(pos, pos + new Vector2(width, height), ImGui.GetColorU32(Theme.Surface3), height / 2);
        var step = top <= 0.2 ? 0.05 : top <= 0.5 ? 0.1 : 0.25;
        for (var tick = step; tick < top - 0.001; tick += step)
        {
            var x = X(tick);
            draw.AddLine(new Vector2(x, pos.Y + (1.5f * scale)), new Vector2(x, pos.Y + height - (1.5f * scale)), ImGui.GetColorU32(Theme.WithAlpha(Theme.Faint, 0.5f)), 1f);
        }

        if (low is { } l && high is { } h)
        {
            var from = X(l);
            var to = Math.Max(X(h), from + height);
            draw.AddRectFilled(new Vector2(from, pos.Y), new Vector2(to, pos.Y + height), ImGui.GetColorU32(Theme.WithAlpha(Theme.Estimate, 0.45f)), height / 2);
        }

        var dot = Math.Clamp(X(estimate), pos.X + (height / 2), pos.X + width - (height / 2));
        draw.AddCircleFilled(new Vector2(dot, pos.Y + (height / 2)), height * 0.85f, ImGui.GetColorU32(Theme.Plain));
    }

    /// <summary>Details (filled while open), Map and Travel, with who enters and the watch star at the end.</summary>
    private void DrawCardActions(Opportunity o, string key, bool shown, PlotAction action, DateTimeOffset now)
    {
        var plot = o.Plot;
        var look = action == PlotAction.CheckPlacard;
        var scale = ImGuiHelpers.GlobalScale;
        var tall = ImGui.GetFrameHeight() / scale;
        var icon = new Vector2(tall + 4, tall);
        var room = ImGui.GetContentRegionAvail().X;

        // Who enters and the star keep their places at the end. The map's word gives way where they leave too little room for
        // it, and then the buttons stand closer together.
        var period = CardPeriodOf(o, now);
        var ends = ImGui.GetFrameHeight() + (period is null ? 0 : (icon.X + CardStarGap) * scale);
        var go = LifestreamTravel.IsAvailable ? Widgets.IconTextButtonWidth(TravelIcon, look ? CheckPlacard : "Travel") : 0;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var gaps = go > 0 ? 3 : 2;
        var free = room - ends - go - Widgets.IconTextButtonWidth(FontAwesomeIcon.ListAlt, "Details");
        var brief = Widgets.IconTextButtonWidth(FontAwesomeIcon.MapMarkedAlt, "Map") + (gaps * gap) > free;
        if (brief)
        {
            gap = Math.Clamp((free - (icon.X * scale)) / gaps, 3 * scale, gap);
        }

        // Buttons run along one line and wrap when a large font leaves too little room.
        void Next(FontAwesomeIcon picture, string text)
        {
            ImGui.SameLine(0, gap);
            if (ImGui.GetCursorPosX() + Widgets.IconTextButtonWidth(picture, text) + ends > ImGui.GetWindowContentRegionMax().X + scale)
            {
                ImGui.NewLine();
            }
        }

        // Every plot has details: plots without an outlook show their status, explanation and last sighting there.
        using (Theme.OnButton(shown))
        {
            if (Widgets.IconTextButton(FontAwesomeIcon.ListAlt, $"Details##card-details-{key}"))
            {
                openPlot = shown ? null : PlotSpot.Of(plot);
            }
        }

        // Where nobody knows how a plot stands, the way there is to look at its placard, which EstateKeeper then reads.
        var place = new TravelPlace(plot.World, plot.District, plot.Ward, plot.Plot);
        if (!look || LifestreamTravel.IsAvailable)
        {
            ImGui.SameLine(0, gap);
            if (brief)
            {
                var open = PlotMap.IsShowing(plot.District, plot.Plot);
                if (DrawPlotIcon(ImGui.GetCursorScreenPos(), $"card-map-{key}", FontAwesomeIcon.MapMarkedAlt, icon, open ? Theme.OnAccent : Theme.Text, open))
                {
                    PlotMap.Toggle(plot.District, plot.Plot);
                }

                Widgets.HoverTip(open ? "Close the map" : "Open the game's map of the district with a flag on this plot");
            }
            else
            {
                DrawMapButton(plot.District, plot.Plot, $"##card-map-{key}");
            }
        }

        if (LifestreamTravel.IsAvailable)
        {
            var words = look ? CheckPlacard : "Travel";
            Next(TravelIcon, words);
            DrawTravel(place, $"##card-travel-{key}", TravelLook.Plain, look ? CheckPlacardTip : PlotTip, words: words);
        }
        else if (look)
        {
            Next(FontAwesomeIcon.MapMarkedAlt, CheckPlacard);
            DrawMapButton(plot.District, plot.Plot, $"##card-map-{key}", CheckPlacard, "Opens the district's map with a flag on this plot. Open its placard there, and EstateKeeper reads it.");
        }

        if (period is { } start)
        {
            ImGui.SameLine();
            ImGui.SetCursorPosX(ImGui.GetWindowContentRegionMax().X - ends);
            DrawCardEntrants(plot, start, key, icon, now);
        }

        ImGui.SameLine();
        ImGui.SetCursorPosX(ImGui.GetWindowContentRegionMax().X - ImGui.GetFrameHeight());
        var watched = plugin.Store.Watchlist.Find(plot.World, ToPlacard(plot));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.Text, watched is null ? Theme.Faint : Theme.Text);
        if (Widgets.IconButton($"##card-star-{key}", FontAwesomeIcon.Star))
        {
            ToggleWatched(plot, now);
        }

        ImGui.PopStyleColor(2);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(watched is null ? "Add to watchlist" : "On your watchlist. Click to stop watching.");
        }
    }

    private const string CheckPlacard = "Check placard";
    private const string CheckPlacardTip = "Travel to the plot. Open its placard there, and EstateKeeper reads whether it's still for sale.";

    /// <summary>The Map button (Renomaly, 2026-12-11): filled while the map shows this plot, and a second click closes it.</summary>
    private static void DrawMapButton(ResidentialDistrict district, int plot, string id, string words = "Map", string? tip = null)
    {
        var shown = PlotMap.IsShowing(district, plot);
        using (Theme.OnButton(shown))
        {
            if (Widgets.IconTextButton(FontAwesomeIcon.MapMarkedAlt, $"{words}{id}"))
            {
                PlotMap.Toggle(district, plot);
            }
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(shown ? "Close the map" : tip ?? "Open the game's map of the district with a flag on this plot");
        }
    }
}
