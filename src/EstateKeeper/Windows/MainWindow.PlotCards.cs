using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// The Plots page's Cards layout (Renomaly's concept, 2026-12-11, and the approved mock-up of 2026-12-24): one card per plot with
/// its status, its chance, its competition and what can be done about it.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>"Tags  ♥ Dream plot  ◎ Matches your goal …": the tags on the cards shown, in one line that wraps if needed.</summary>
    private static void DrawTagLegend(IEnumerable<PlotTag> shownTags, string title, (FontAwesomeIcon Icon, Vector4 Colour, string Text, string Description)[]? extra = null)
    {
        var tags = shownTags.GroupBy(t => t.Kind).OrderBy(g => g.Key)
            .Select(g => (Icon: TagIcon(g.Key), Colour: TagColour(g.First()), g.First().Text, g.First().Description))
            .Concat(extra ?? [])
            .ToList();
        if (tags.Count == 0)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextColored(Theme.Faint, title);
        foreach (var tag in tags)
        {
            var needed = Widgets.IconWidth(tag.Icon) + (5 * scale) + ImGui.CalcTextSize(tag.Text).X;
            ImGui.SameLine(0, 16 * scale);
            if (ImGui.GetContentRegionAvail().X < needed)
            {
                ImGui.NewLine();
            }

            ImGui.BeginGroup();
            Widgets.Icon(tag.Icon, tag.Colour);
            ImGui.SameLine(0, 5 * scale);
            ImGui.TextColored(Theme.Muted, tag.Text);
            ImGui.EndGroup();
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(tag.Description);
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
            var legend = shown.Concat(later).Any(o => TagOf(o) is not null) ? 26 : 0;
            var free = RoomBelow() - legend - (unsure.Count > 0 ? 50 : 0) - NextTall - sure.Concat(unsure).Sum(HeightOf);
            next = [.. later.Chunk(columns).TakeWhile(row => (free -= HeightOf(row)) >= 0)];
        }

        DrawTagLegend(shown.Concat(next.SelectMany(r => r)).Select(TagOf).OfType<PlotTag>(), "Tags");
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
            for (var i = 0; i < row.Length; i++)
            {
                if (i > 0)
                {
                    ImGui.SameLine(x + ((width + spacing) * i));
                }

                DrawOpportunityCard(row[i], CardOf(row[i], sort, half, now).Words, now, width, (CardBody + tall + 12 + CardFoot) * scale, half, tall);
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
        pen.Icon(FontAwesomeIcon.QuestionCircle, 8, top + 13, 15, Theme.Caution);
        var after = pen.Write(plugin.Fonts.Lead, 24, top, 26, Theme.Caution, $"{count} unconfirmed");
        pen.Write(plugin.Fonts.Note, after + 12, top + 1.5f, 26, Theme.Muted, pen.Fit(plugin.Fonts.Note, ["Nobody has seen these since the last lottery, so they may have been claimed. Check a placard to confirm.", "They may have been claimed. Check a placard to confirm.", "They may have been claimed."], width - after - 12));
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

    // Where a card's parts start: its status under which plot it is, and what is known about it under that. The buttons stand
    // at its foot.
    private const float CardStatus = 70;
    private const float CardStrip = 30;
    private const float CardBody = CardStatus + CardStrip + 11;
    private const float CardFoot = 65;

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
        var dim = o.Eligibility.Status == EligibilityStatus.Ineligible;
        var shown = openPlot is { } open && open.Is(PlotSpot.Of(plot));
        var unsure = IsUnsure(o);
        var goal = FitsGoalWords(o);
        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, dim ? 0.55f : 1f))
        using (var background = ImRaii.PushColor(ImGuiCol.ChildBg, unsure && !shown ? Vector4.Zero : shown ? Theme.Surface2 : Theme.Surface))
        using (var card = ImRaii.Child(CardId(o), new Vector2(width, height), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            background.Pop();
            if (card)
            {
                var draw = ImGui.GetWindowDrawList();
                var at = ImGui.GetWindowPos();
                var pen = new Lettering(draw, at);
                var fonts = plugin.Fonts;
                var (w, h) = (width / scale, height / scale);
                var round = ImGui.GetStyle().ChildRounding;

                // Which plot it is, what it costs and who can have it. Only its name copies the address (Renomaly, 2026-12-11).
                Widgets.Disc(plot.District, pen.At(16, 14), 44 * scale);
                var titled = pen.Write(fonts.Stat, 72, 13, 24, Theme.Text, $"Ward {plot.Ward}, Plot {plot.Plot}");
                var priced = pen.Write(fonts.Note, 72, 38, 19, Theme.Muted, $"{HousingInfo.ShortName(plot.District)}, {plot.Size}, ");
                var after = pen.Write(fonts.Note, priced, 38, 19, Theme.Muted, Gil.Short(plot.Price));
                PriceTip(pen.At(priced, 38), pen.At(after, 57), plot.Price);
                Buyers.Draw(pen, after + 11, 47.5f, plot, Theme.Muted);
                CopyAddressAt(pen.At(72, 14), pen.At(titled, 37), plot);

                // What sets it apart for the player, in the same corner on every card.
                var corner = DrawPlotBadgesTo(pen, titled + 14, w - 14, 25, BadgesOf(PlotSpot.Of(plot), o));
                if (TagOf(o) is { } tag && corner - 20 > titled + 8)
                {
                    pen.Icon(TagIcon(tag.Kind), corner - (corner < w - 14 ? 14 : 16), 25, 15, TagColour(tag));
                    if (OnRow(pen.At(corner - 26, 14), pen.At(corner - 2, 36)))
                    {
                        Widgets.Tooltip($"{tag.Text}\n{tag.Description}");
                    }
                }

                DrawStatusStrip(draw, pen, 12, CardStatus, w - 24, StatusOf(o, now));
                DrawCardBody(o, words, pen, 16, CardBody, half, tall);
                Widgets.Rule(pen.At(16, h - CardFoot), (w - 32) * scale);
                ImGui.SetCursorScreenPos(pen.At(16, h - CardFoot + 16));
                using (unsure ? null : Theme.OnPanel())
                using (ImRaii.Child($"{CardId(o)}-foot", new Vector2((w - 32) * scale, 48 * scale), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
                {
                    DrawCardActions(o, key, shown, now);
                }

                if (unsure)
                {
                    Dashes(draw, at + new Vector2(scale), at + new Vector2(width, height) - new Vector2(scale), round, goal is null ? Theme.WithAlpha(Theme.Muted, 0.55f) : Theme.WithAlpha(Theme.Accent, 0.6f), scale);
                }
                else if (goal is not null)
                {
                    draw.AddRect(at + new Vector2(0.5f * scale), at + new Vector2(width, height) - new Vector2(0.5f * scale), ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, 0.6f)), round, ImDrawFlags.None, scale);
                }
            }
        }

        // Only the Details button opens the details; a click elsewhere on the card does nothing (Renomaly, 2026-12-12).
        PlotMenu($"card-{key}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label, clickable: false);
        EndFocus(focused);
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
                var ink = QuietInk(line.Tone);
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

    /// <summary>Gets whether a plot's status needs a look at its placard: nobody has seen it in this lottery.</summary>
    private static bool NeedsALook(PlotStatus? status) => status is { Confirmed: false };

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
            draw.AddRectFilled(new Vector2(from, pos.Y), new Vector2(to, pos.Y + height), ImGui.GetColorU32(Theme.WithAlpha(Theme.Prediction, 0.45f)), height / 2);
        }

        var dot = Math.Clamp(X(estimate), pos.X + (height / 2), pos.X + width - (height / 2));
        draw.AddCircleFilled(new Vector2(dot, pos.Y + (height / 2)), height * 0.85f, ImGui.GetColorU32(Theme.Plain));
    }

    /// <summary>Details (accent while open), Map, Travel and the watch star.</summary>
    private void DrawCardActions(Opportunity o, string key, bool shown, DateTimeOffset now)
    {
        var plot = o.Plot;

        // Buttons run along one line and wrap when a large font leaves too little room, keeping space for the star.
        void Next(FontAwesomeIcon icon, string text)
        {
            ImGui.SameLine();
            var needed = Widgets.IconTextButtonWidth(icon, text) + ImGui.GetStyle().ItemSpacing.X + ImGui.GetFrameHeight();
            if (ImGui.GetCursorPosX() + needed > ImGui.GetWindowContentRegionMax().X)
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
        var look = NeedsALook(o.Status);
        var place = new TravelPlace(plot.World, plot.District, plot.Ward, plot.Plot);
        if (!look || LifestreamTravel.IsAvailable)
        {
            // The map's word gives way where all three don't fit beside the star.
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var go = LifestreamTravel.IsAvailable ? Widgets.IconTextButtonWidth(TravelIcon, look ? CheckPlacard : "Travel") + gap : 0;
            ImGui.SameLine();
            if (ImGui.GetCursorPosX() + Widgets.IconTextButtonWidth(FontAwesomeIcon.MapMarkedAlt, "Map") + gap + go + ImGui.GetFrameHeight() > ImGui.GetWindowContentRegionMax().X)
            {
                var tall = ImGui.GetFrameHeight() / ImGuiHelpers.GlobalScale;
                var at = ImGui.GetCursorScreenPos();
                var open = PlotMap.IsShowing(plot.District, plot.Plot);
                if (DrawPlotIcon(at, $"card-map-{key}", FontAwesomeIcon.MapMarkedAlt, new Vector2(tall + 4, tall), open ? Theme.OnAccent : Theme.Text, open))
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

        Widgets.SameLineRight(ImGui.GetFrameHeight());
        var watched = plugin.Store.Watchlist.Find(plot.World, ToPlacard(plot));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.Text, watched is null ? Theme.Faint : Theme.Accent);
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
