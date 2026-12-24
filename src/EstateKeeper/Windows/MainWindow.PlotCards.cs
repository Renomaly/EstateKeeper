using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// The Plots page's Cards layout (Renomaly's concept, 2026-12-11): one card per plot with its chance, its competition and what
/// can be done about it.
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
    /// The card grid. Columns follow the space: as many as fit at a minimum usable card width (set in font sizes,
    /// so it grows with the player's font), one in a narrow window, three or more in a wide one.
    /// </summary>
    private void DrawOpportunityCards(List<Opportunity> shown, float side, PlotSort sort, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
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
        var minimum = ImGui.GetFontSize() * CardMinWidthEms;
        var columns = Math.Clamp((int)((available + spacing) / (minimum + spacing)), 1, 4);
        var width = (available - (spacing * (columns - 1))) / columns;
        cardChanceScale = ChanceScaleFor(shown);
        DrawTagLegend(shown.Select(TagOf).OfType<PlotTag>(), "Tags");
        for (var i = 0; i < shown.Count; i += columns)
        {
            var row = shown.Skip(i).Take(columns).ToList();

            // Cards in a row share the tallest one's height, so the grid stays even.
            var height = row.Max(o => MeasuredHeight(CardId(o), ImGui.GetFontSize() * 14));
            var x = ImGui.GetCursorPosX();
            for (var j = 0; j < row.Count; j++)
            {
                if (j > 0)
                {
                    ImGui.SameLine(x + ((width + spacing) * j));
                }

                var o = row[j];
                DrawOpportunityCard(o, sort, now, width, height);
            }

            ImGui.Dummy(new Vector2(0, spacing * 0.25f));
        }

        ImGui.Unindent(side * scale);
        ImGuiHelpers.ScaledDummy(6f);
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

    /// <summary>The narrowest a plot card gets, in font sizes: room for the two columns and the three action buttons.</summary>
    private const float CardMinWidthEms = 24f;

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

    /// <summary>
    /// One plot card (Renomaly's concept, 2026-12-11), in four parts: identity (ward and plot, then district, size and
    /// price, one tag), estimated chance with its forecast range on a bar every card shares, competition (entries, scan
    /// age, one line against the usual count) and actions (Details, Map, Travel, star). Every card has the same
    /// rows, so they are all the same height.
    /// </summary>
    private void DrawOpportunityCard(Opportunity o, PlotSort sort, DateTimeOffset now, float width, float height)
    {
        var plot = o.Plot;
        var key = PlotKey(plot);
        var focused = BeginFocus(key);
        var dim = o.Eligibility.Status == EligibilityStatus.Ineligible;
        var start = ImGui.GetCursorScreenPos();
        var shown = openPlot is { } open && open.Is(PlotSpot.Of(plot));

        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, dim ? 0.55f : 1f))
        {
            AutoCard(CardId(o), shown ? Theme.Surface2 : Theme.Surface, () =>
            {
                var usual = ImGui.GetStyle().ItemSpacing;
                using var tight = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(usual.X, 3 * ImGuiHelpers.GlobalScale));
                // 1. Identity: the plot leads, the district sits under it with size and price. One tag on the right.
                Widgets.DistrictTile(plot.District);
                ImGui.SameLine();
                using (ImRaii.Group())
                {
                    using (plugin.Fonts.Stat.Push())
                    {
                        ImGui.TextColored(Theme.Text, $"Ward {plot.Ward}, Plot {plot.Plot}");
                    }

                    ImGui.TextColored(Theme.Muted, $"{HousingInfo.ShortName(plot.District)}, {plot.Size}, {Gil.Short(plot.Price)}");
                    ImGui.SameLine(0, 7 * ImGuiHelpers.GlobalScale);
                    Widgets.BuyerIcons(plot.AllowsPersonal, plot.AllowsFreeCompany, Theme.Muted);
                }

                // The plot name and the line under it only copy the address (Renomaly, 2026-12-11); they don't open details.
                CopyAddressOnClick(plot.District, plot.Ward, plot.Plot);

                if (TagOf(o) is { } tag)
                {
                    // Only the icon, so it never runs off the card; the legend above names it (Renomaly approved
                    // estatekeeper/plot-tag-legend-concept.png, 2026-12-17).
                    // Centred in a button-wide box at the right edge, so it lines up with the watch star below
                    // (Renomaly, 2026-12-17).
                    var box = ImGui.GetFrameHeight();
                    Widgets.SameLineRight(box);
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ((box - Widgets.IconWidth(TagIcon(tag.Kind))) / 2));
                    Widgets.Icon(TagIcon(tag.Kind), TagColour(tag));
                    if (ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip($"{tag.Text}\n{tag.Description}");
                    }
                }

                ImGuiHelpers.ScaledDummy(4f);

                // 2 and 3 side by side: chance on the left, competition on the right, a thin rule between.
                // A table keeps each column to its own width, so right-aligned text stays inside it.
                using (var body = ImRaii.Table($"##card-body-{key}", 2, ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchSame))
                {
                    if (body)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        DrawCardChance(o, ImGui.GetContentRegionAvail().X - ImGui.GetStyle().CellPadding.X);
                        ImGui.TableNextColumn();
                        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (6 * ImGuiHelpers.GlobalScale));
                        using (ImRaii.Group())
                        {
                            DrawCardCompetition(o, sort, ImGui.GetContentRegionAvail().X);
                        }
                    }
                }

                // 4. Actions, under a rule. The star sits at the far right. A card shorter than the tallest in its row moves
                // the rule and the buttons down to its foot, so every card's buttons line up; the measured height stays the
                // natural one. The buttons are centred between the rule and the card's foot (Renomaly, 2026-12-17): what is
                // over them, less what the card leaves under its last line.
                var lower = Math.Max(0, height - MeasuredHeight(CardId(o), height));
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + lower);
                ImGuiHelpers.ScaledDummy(3f);
                Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
                ImGuiHelpers.ScaledDummy(16f);
                DrawCardActions(o, key, shown, now);
                var foot = (19 * ImGuiHelpers.GlobalScale) - Widgets.CardPadding.Y + usual.Y - ImGui.GetStyle().ItemSpacing.Y;
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() - lower + foot);
            }, height: height, width: width);
        }

        // Only the Details button opens the details; a click elsewhere on the card does nothing (Renomaly, 2026-12-12).
        PlotMenu($"card-{key}", plot.World, plot.District, plot.Ward, plot.Plot, plot.Label, clickable: false);
        EndFocus(focused);
    }

    /// <summary>"Estimated chance", the % (a faint ~ when it's a rough estimate), the range bar and "Likely 9–15%".</summary>
    private void DrawCardChance(Opportunity o, float width)
    {
        var plot = o.Plot;
        var outlook = o.Outlook;
        ImGui.TextColored(Theme.Faint, "Estimated chance");
        if (!plot.IsLottery)
        {
            using (plugin.Fonts.Stat.Push())
            {
                ImGui.TextColored(Theme.Neutral, "First come");
            }

            ImGui.TextColored(Theme.Faint, "No lottery: first buyer wins");
            ChanceBar(null, null, null, width, cardChanceScale);
            return;
        }

        var projected = outlook is { Count.EntriesOpen: true } ? outlook.ProjectedChance : null;
        var chance = projected ?? outlook?.CurrentChance;
        var rough = outlook is { Count.EntriesOpen: true } && outlook.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
        using (plugin.Fonts.Hero.Push())
        {
            if (rough && chance is not null)
            {
                Widgets.Tilde(Theme.Faint);
                ImGui.SameLine(0, 0);
            }

            ImGui.TextColored(chance is null || o.Tier == OddsTier.Unknown ? Theme.Neutral : Theme.Text, chance is { } c ? OddsFormat.Percent(c) : "—");
        }

        // What the chance assumes about the player's own entries, on every card: one hypothetical entry until they
        // enter, then their real submitted (and planned) entries.
        DrawEntriesAssumption(outlook);

        var low = projected is not null ? outlook!.ProjectedChanceLow : null;
        var high = projected is not null ? outlook!.ProjectedChanceHigh : null;
        ChanceBar(low, high, chance, width, cardChanceScale);
        ImGui.TextColored(Theme.Muted, PlotOutlook.ChanceNote(outlook));
        if (chance is null)
        {
            return;
        }

        var end = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{cardChanceScale * 100:0}%");
        Widgets.SameLineRight(ImGui.CalcTextSize(end).X);
        ImGui.TextColored(Theme.Faint, end);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip($"Every card's bar runs from 0% to {end}, so bars compare fairly.");
        }
    }

    /// <summary>
    /// "1 hypothetical entry", or "✓ 2 submitted entries" / "1 planned entry" once the player has entered or plans to. Once
    /// entries have closed there's nothing left to suppose.
    /// </summary>
    private static void DrawEntriesAssumption(PlotOutlook? outlook)
    {
        static string Of(int n, string kind) => n == 1 ? $"1 {kind} entry" : $"{n} {kind} entries";
        if (outlook is null || outlook.Hypothetical)
        {
            ImGui.TextColored(Theme.Faint, outlook is { Count.EntriesOpen: false } ? "You didn't enter" : "With 1 hypothetical entry");
            return;
        }

        var yours = outlook.Yours;
        if (yours.Submitted > 0)
        {
            Widgets.Icon(FontAwesomeIcon.CheckCircle, Theme.Good);

            ImGui.SameLine(0, 4 * ImGuiHelpers.GlobalScale);
            ImGui.TextColored(Theme.Good, Of(yours.Submitted, "submitted"));
            if (yours.Planned > 0)
            {
                ImGui.SameLine(0, 0);
                ImGui.TextColored(Theme.Muted, $", {yours.Planned} planned");
            }

            return;
        }

        ImGui.TextColored(Theme.Accent, "With " + Of(yours.Planned, "planned"));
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
            draw.AddRectFilled(new Vector2(from, pos.Y), new Vector2(to, pos.Y + height), ImGui.GetColorU32(Theme.WithAlpha(Theme.Prediction, 0.45f)), height / 2);
        }

        var dot = Math.Clamp(X(estimate), pos.X + (height / 2), pos.X + width - (height / 2));
        draw.AddCircleFilled(new Vector2(dot, pos.Y + (height / 2)), height * 0.85f, ImGui.GetColorU32(Theme.Plain));
    }

    /// <summary>"Competition": the entries, the scan age on its own line, then one line against the typical count.</summary>
    private void DrawCardCompetition(Opportunity o, PlotSort sort, float width)
    {
        var plot = o.Plot;
        var outlook = o.Outlook;
        ImGui.TextColored(Theme.Faint, "Competition");
        var reported = plot.IsLottery ? outlook?.Count.Reported : null;
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(reported is null ? Theme.Neutral : Theme.Text, reported is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "—");
        }

        ImGui.SameLine();
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, ImGui.GetItemRectSize().Y - ImGui.GetTextLineHeight() - (2 * ImGuiHelpers.GlobalScale)));
        ImGui.TextColored(Theme.Muted, reported == 1 ? "entry" : "entries");

        // Scan age on its own line: amber when stale, red after a day.
        if (reported is not null && outlook?.CountAge is { } age)
        {
            var colour = age > TimeSpan.FromDays(1) ? Theme.Bad : outlook.Freshness == CountFreshness.Stale ? Theme.Caution : Theme.Muted;
            Widgets.Note(ShortAge(age), colour);
        }
        else if (plot.IsLottery && o.Status is { InCurrentLottery: false, ObservedAt: { } seen })
        {
            // Inferred status: when PaissaDB last saw the plot, so the player can judge how old the evidence is.
            Widgets.Note(LastSeenAge(plot) ?? "last " + ShortAge(DateTimeOffset.UtcNow - seen), Theme.Caution);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"PaissaDB last saw this plot {OddsFormat.Ago(DateTimeOffset.UtcNow - seen)}.");
            }
        }
        else
        {
            ImGui.TextColored(Theme.Faint, plot.IsLottery ? "No count yet" : "First come, first served");
        }

        // One line, always there, so every card is the same height.
        var (text, tone) = CompetitionLine(o, sort);
        var clipped = text;
        if (ImGui.CalcTextSize(text).X > width)
        {
            var cut = text;
            while (cut.Length > 1 && ImGui.CalcTextSize(cut + "…").X > width)
            {
                cut = cut[..^1];
            }

            clipped = cut.TrimEnd() + "…";
        }

        ImGui.TextColored(tone, clipped);
        if (ImGui.IsItemHovered() && CompetitionHelp(o) is { } help)
        {
            Widgets.Tooltip((clipped != text ? text + "\n\n" : string.Empty) + help);
        }
    }

    /// <summary>What the typical-competition line compares, with the expected final count it doesn't show.</summary>
    private static string? CompetitionHelp(Opportunity o)
    {
        if (o.Outlook is null && o.Plot.IsLottery && o.Status is { } status)
        {
            return status.Explanation;
        }

        if (o.Outlook is not { OthersAtClose.History: { Confidence: >= 0.3 } history } outlook)
        {
            return null;
        }

        var usual = (int)Math.Round(history.Typical);
        return outlook.Count.EntriesOpen
            ? outlook.OthersAtClose?.Likely is { } likely
                ? $"Compares the expected count when entries close (about {likely}) with this plot's usual final count (about {usual}), not today's count."
                : $"This plot usually ends with about {usual} entries."
            : $"Compares this lottery's final count with this plot's usual final count (about {usual}).";
    }

    /// <summary>The competition line when there isn't enough history to compare with.</summary>
    private const string LimitedHistory = "Limited history";

    /// <summary>How this lottery compares with the plot's usual count, or the relocation summary when sorting by it.</summary>
    private static (string Text, Vector4 Tone) CompetitionLine(Opportunity o, PlotSort sort)
    {
        if (sort == PlotSort.Relocation && o.Relocation is { } move)
        {
            return ($"{move.Describe(o.Plot.Size)}, about {Gil.Short(o.Budget.Cost)}", Theme.Muted);
        }

        var outlook = o.Outlook;
        if (!o.Plot.IsLottery || outlook is null)
        {
            return (o.Reason, ToneColour(o.Tone));
        }

        if (outlook.OthersAtClose?.History is not { Confidence: >= 0.3 } history)
        {
            return (LimitedHistory, Theme.Faint);
        }

        // Final against final: the projected count at the close (or the closed count) against the usual final count.
        // A half-way count is never compared with a finished one.
        var usual = (int)Math.Round(history.Typical);
        double? expected = outlook.Count.EntriesOpen ? outlook.OthersAtClose?.Likely : outlook.Count.Reported;
        if (expected is not { } final || usual <= 0)
        {
            return ($"Usually {usual} entries", Theme.Muted);
        }

        // Short enough for a plot card's Competition column even with a three-digit count. No "~": it sits high beside the number.
        var ratio = final / usual;
        return ratio < 0.8 ? ($"Quieter than usual ({usual})", Theme.Good)
            : ratio > 1.25 ? ($"Busier than usual ({usual})", Theme.Caution)
            : ($"About usual ({usual})", Theme.Muted);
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

        Next(FontAwesomeIcon.MapMarkedAlt, "Map");
        DrawMapButton(plot.District, plot.Plot, $"##card-map-{key}");
        if (LifestreamTravel.IsAvailable)
        {
            Next(TravelIcon, "Travel");
            DrawTravel(new TravelPlace(plot.World, plot.District, plot.Ward, plot.Plot), $"##card-travel-{key}", TravelLook.Plain, PlotTip);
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

    /// <summary>The Map button (Renomaly, 2026-12-11): filled while the map shows this plot, and a second click closes it.</summary>
    private static void DrawMapButton(ResidentialDistrict district, int plot, string id)
    {
        var shown = PlotMap.IsShowing(district, plot);
        using (Theme.OnButton(shown))
        {
            if (Widgets.IconTextButton(FontAwesomeIcon.MapMarkedAlt, $"Map{id}"))
            {
                PlotMap.Toggle(district, plot);
            }
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(shown ? "Close the map" : "Open the game's map of the district with a flag on this plot");
        }
    }
}
