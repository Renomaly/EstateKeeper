using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// The shared prediction display: one compact line per plot (count, age, odds now, projected range and odds at the
/// close) that opens a property details panel. The plot browser, watchlist and Lottery tab all draw it from the same
/// <see cref="PlotOutlook"/>, so the numbers always agree.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>A plot to pop out once its row is drawn, after navigating to it.</summary>
    private string? pendingDetails;

    /// <summary>Gets the pop-out window that shows a plot's details card.</summary>
    internal PlotDetailsWindow Details { get; }
    private readonly HashSet<string> openDisclosures = new(StringComparer.Ordinal);

    /// <summary>Which details tab is open on each plot card, by card key.</summary>
    private readonly Dictionary<string, string> detailTabs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (DateTimeOffset At, EntryProjection Model, string Signature, PlotOutlook? Outlook)> outlookCache = new(StringComparer.OrdinalIgnoreCase);

    private const int OutlookBudgetPerFrame = 12;
    private int outlookFrame = -1;
    private int outlookBudget;

    private static string PlotKey(LivePlot plot) => $"{plot.World}|{plot.District}|{plot.Ward}|{plot.Plot}";

    /// <summary>Gets the outlook for a live plot, reusing it for a few seconds while nothing it depends on changes.</summary>
    private PlotOutlook? OutlookOf(LivePlot live, DateTimeOffset now)
    {
        if (plugin.Store.Projection(now) is not { } model)
        {
            return null; // Still building the first projection; the loading note explains.
        }

        var key = PlotKey(live);
        var assumption = plugin.Store.AssumptionFor(live.World, live.District, live.Ward, live.Plot, now);
        var mine = plugin.Store.Entries.InCycle(now).Count(e => live.IsAt(e.World, e.District, e.Ward, e.Plot));
        var signature = string.Create(CultureInfo.InvariantCulture, $"{live.Entries}|{live.LastUpdated.UtcTicks}|{live.Phase}|{live.PhaseUntil?.UtcTicks}|{plugin.Store.Status(live, now).Status}|{mine}|{assumption?.Submitted}|{assumption?.Planned}|{assumption?.Counted}");
        var found = outlookCache.TryGetValue(key, out var cached);
        if (found && ReferenceEquals(cached.Model, model) && cached.Signature == signature && now - cached.At < TimeSpan.FromSeconds(60))
        {
            return cached.Outlook;
        }

        // Spread recalculation over frames: a long list never rebuilds every plot in one frame. A plot whose count or
        // model changed is refreshed first time round; ones that only aged a minute can wait a frame or two.
        var frame = ImGui.GetFrameCount();
        if (frame != outlookFrame)
        {
            outlookFrame = frame;
            outlookBudget = OutlookBudgetPerFrame;
        }

        if (found && cached.Signature == signature && outlookBudget <= 0)
        {
            return cached.Outlook;
        }

        outlookBudget--;
        if (outlookCache.Count > 3000)
        {
            outlookCache.Clear();
        }

        var outlook = plugin.Store.Outlook(live, now);
        outlookCache[key] = (now, model, signature, outlook);
        return outlook;
    }

    /// <summary>How long after the first predictions are ready the warm-up waits, so it stays clear of the loading burst.</summary>
    private static readonly TimeSpan WarmDelay = TimeSpan.FromSeconds(20);

    /// <summary>A single warm-up outlook slower than this stops the warm-up for the session.</summary>
    private static readonly TimeSpan WarmTooSlow = TimeSpan.FromMilliseconds(20);

    private DateTimeOffset? warmFrom;
    private bool warmStopped;

    /// <summary>
    /// Runs every frame, even while the window is closed: builds the outlook of one watched-world lottery plot per frame
    /// that doesn't have one yet. An outlook takes about a millisecond, and the first draw of Plots used to build every
    /// plot's at once (QA on PR 49: a 180 ms hitch when the window opened on Plots). Once a plot has a cached outlook,
    /// later refreshes are already spread over frames by <see cref="OutlookBudgetPerFrame"/>.
    /// </summary>
    /// <remarks>
    /// QA on PR 49 then found a 2-3 s freeze about 3 s after loading, when the first warm-up outlook landed during the
    /// shopping catalog load. The first outlook is now built in the background with the projection
    /// (EstateStore.Prime), the warm-up waits <see cref="WarmDelay"/> after predictions are ready, builds
    /// one outlook per frame, and gives up for the session if one ever takes longer than <see cref="WarmTooSlow"/>.
    /// </remarks>
    public override void PreOpenCheck()
    {
        base.PreOpenCheck();
        if (warmStopped || !plugin.Store.PredictionsReady)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        warmFrom ??= now + WarmDelay;
        if (now < warmFrom)
        {
            return;
        }

        foreach (var world in plugin.Configuration.WatchedWorlds)
        {
            if (plugin.Store.LiveWorld(world) is not { } data)
            {
                continue;
            }

            foreach (var plot in data.Plots)
            {
                if (!plot.IsLottery || outlookCache.ContainsKey(PlotKey(plot)))
                {
                    continue;
                }

                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                OutlookOf(plot, now);
                var took = System.Diagnostics.Stopwatch.GetElapsedTime(started);
                if (took > WarmTooSlow)
                {
                    warmStopped = true;
#if DEV_BUILD || QA_BUILD
                    Plugin.Log.Information($"[perf] stopped warming plot outlooks: one took {took.TotalMilliseconds:F0} ms");
#else
                    Plugin.Log.Debug($"Stopped warming plot outlooks: one took {took.TotalMilliseconds:F0} ms.");
#endif
                }

                warmed++;
                return; // One per frame.
            }
        }

#if DEV_BUILD || QA_BUILD
        if (warmed > 0)
        {
            Plugin.Log.Information($"[perf] plot outlooks warmed: {warmed}");
        }
#endif
        warmed = 0;
    }

    // Outlooks the warm-up has built since it last found nothing to do; Dev and QA builds log the total once it's done.
    private int warmed;

    /// <summary>
    /// For a plot with no outlook (not confirmed in this lottery, or first come): its status, why EstateKeeper thinks so,
    /// and when PaissaDB last saw it. Nothing here is a count or a chance, because none belongs to this lottery.
    /// </summary>
    private void DrawAvailabilityOnly(LivePlot live, DateTimeOffset now)
    {
        var status = plugin.Store.Status(live, now);
        ImGui.TextColored(status.Confirmed ? Theme.Muted : Theme.Caution, status.Label);
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Theme.Muted, status.Explanation);
        ImGui.PopTextWrapPos();

        if (status.OpensAt is { } opens)
        {
            ImGui.TextColored(Theme.Faint, $"Opens for entries {LongLocal(opens)}.");
        }

        if (status.ObservedAt is { } seen)
        {
            ImGui.TextColored(Theme.Faint, $"PaissaDB last saw it {OddsFormat.Ago(now - seen)}.");
        }
    }

    // True while the details window shows the entry simulator instead of the plot's card.
    private bool simulating;

    // True while the Plots tab's side panel shows the entry simulator instead of the selected plot's details.
    private bool panelSimulating;

    /// <summary>Draws the details window: the plot's address by its district, its details or its entry simulator, and Close.</summary>
    private void DrawDetailsWindow(PlotDetailsWindow window)
    {
        var now = DateTimeOffset.UtcNow;
        var live = plugin.Store.FindLive(window.World, window.District, window.Ward, window.Plot);
        var outlook = live is null ? null : OutlookOf(live, now);
        DrawDetailsHeader(window, live, now);
        var frame = WindowFrame.Of("plot-details");
        frame.Body(() =>
        {
            if (live is null)
            {
                Widgets.WrappedText(Theme.Muted, "This plot isn't listed as open any more, so there are no details to show.");
            }
            else if (outlook is null && plugin.Store.PredictionsReady)
            {
                DrawPlotDetails(live, null, now, scope: "pop:");
            }
            else if (outlook is null)
            {
                ImGui.TextColored(Theme.Faint, PredictionsLoadingText);
            }
            else if (simulating && plugin.Simulator.Shows(live))
            {
                // The simulator takes over the window; Back returns to the plot's details.
                if (Widgets.BackLink("Back to the plot"))
                {
                    simulating = false;
                }

                ImGuiHelpers.ScaledDummy(4f);
                plugin.Simulator.Draw();
            }
            else
            {
                simulating = false;
                DrawPlotDetails(live, outlook, now, scope: "pop:");
            }
        });

        // Its own Close button, as well as the one in the header.
        frame.Foot([], [new WindowFrame.Button("done", "Close", () => window.IsOpen = false)]);
    }

    private void DrawDetailsHeader(PlotDetailsWindow window, LivePlot? live, DateTimeOffset now)
    {
        var line = string.Empty;
        List<WindowHeader.Button> buttons = [];
        if (live is not null)
        {
            var world = plugin.Configuration.WatchedWorlds.Count > 1 ? $", {live.World}" : string.Empty;
            line = $"{live.Size}, {Gil.Short(live.Price)}{Lettering.Coin}, {OpenToText(live, "Free Company")}{world}";
            var watched = plugin.Store.Watchlist.Find(live.World, ToPlacard(live)) is not null;
            buttons.Add(new("watch", FontAwesomeIcon.Star, watched ? "On your watchlist. Click to stop watching." : "Add to watchlist", On: watched));
            buttons.Add(new("copy", FontAwesomeIcon.Copy, "Copy the address", 14));
        }

        buttons.Add(WindowHeader.Close);
        switch (WindowHeader.DrawPlot("plot-details", (window.District, window.Ward, window.Plot), line, HuntNight, [.. buttons]))
        {
            case "watch":
                ToggleWatch(live!, now);
                break;
            case "copy":
                CopyAddress(window.District, window.Ward, window.Plot);
                break;
            case "close":
                window.IsOpen = false;
                break;
        }
    }

    private void ToggleWatch(LivePlot live, DateTimeOffset now)
    {
        if (plugin.Store.Watchlist.Find(live.World, ToPlacard(live)) is { } watched)
        {
            plugin.Store.Watchlist.Remove(watched.Id);
        }
        else
        {
            plugin.Store.Watchlist.Add(live.World, ToPlacard(live), now);
        }

        plugin.Store.Save();
    }

    /// <summary>
    /// Draws a plot's summary pieces on one line, most important first: the winning chance in the prediction colour,
    /// then neutral details, with only a stale count in amber behind a warning icon. Wraps to the next line when narrow.
    /// The pieces are one group, so the caller can treat the whole line as one item.
    /// </summary>
    private void DrawSummary(IReadOnlyList<SummaryPiece> pieces)
    {
        ImGui.BeginGroup();
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var separator = ", ";
        var lineStart = ImGui.GetCursorPosX();
        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            var caution = piece.Tone == SummaryTone.Caution;
            // A stale count gets the amber warning; a fresh one a quiet clock, as in "scanned 2 hours ago".
            FontAwesomeIcon? icon = caution ? FontAwesomeIcon.ExclamationTriangle : piece.Scan ? FontAwesomeIcon.Clock : null;
            float iconWidth = 0;
            if (icon is { } measure)
            {
                iconWidth = Widgets.IconWidth(measure) + (spacing / 2);
            }

            var width = ImGui.CalcTextSize((i > 0 ? separator : string.Empty) + piece.Text).X + iconWidth;
            if (i > 0)
            {
                ImGui.SameLine(0, 0);
                if (ImGui.GetContentRegionAvail().X < width)
                {
                    ImGui.NewLine();
                    ImGui.SetCursorPosX(lineStart);
                }
                else
                {
                    ImGui.TextColored(Theme.Faint, separator);
                    ImGui.SameLine(0, 0);
                }
            }

            if (icon is { } shownIcon)
            {
                Widgets.Icon(shownIcon, caution ? Theme.Caution : Theme.Faint);

                ImGui.SameLine(0, spacing / 2);
            }

            var colour = piece.Tone switch
            {
                SummaryTone.Prediction => Theme.Prediction,
                SummaryTone.Caution => Theme.Caution,
                SummaryTone.Faint => Theme.Faint,
                _ => Theme.Muted,
            };
            if (piece.Tone == SummaryTone.Prediction)
            {
                // Emphasised: drawn twice, a pixel apart, as a bold weight.
                var at = ImGui.GetCursorScreenPos();
                ImGui.GetWindowDrawList().AddText(at + new Vector2(1, 0), ImGui.GetColorU32(colour), piece.Text);
            }

            ImGui.TextColored(colour, piece.Text);
        }

        ImGui.EndGroup();
    }

    // Card heights measured on the previous frame, so cards fit their content without fixed sizes.
    private readonly Dictionary<string, float> cardHeights = new(StringComparer.Ordinal);

    /// <summary>A rounded card that sizes itself to its content (measured each frame, settles after one).</summary>
    /// <remarks>
    /// <paramref name="estimate"/> is the height used until the content has been measured once; <paramref name="height"/>
    /// draws the card at a given height instead (for side-by-side cards that should match), while still measuring.
    /// </remarks>
    private void AutoCard(string id, Vector4 background, Action body, float? estimate = null, float? height = null, float width = -1)
    {
        var pad = Widgets.CardPadding;
        var measured = MeasuredHeight(id, estimate);
        var drawn = height ?? measured;
        Widgets.Card(id, drawn, () =>
        {
            body();
            // Without the room that would follow the last line, so that the card's foot is as wide as its top.
            var needed = MathF.Ceiling(ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y + (pad.Y * 2));
            if (Math.Abs(needed - measured) > 0.5f)
            {
                cardHeights[id] = needed;
            }
        }, background, scroll: false, width);
    }

    /// <summary>The widest the plot details card's content gets, so every part of it shares the same edges.</summary>
    private const float DetailsWidth = 640f;

    /// <summary>A thin full-width rule with a little space under it.</summary>
    private static void DetailRule()
    {
        Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
        ImGuiHelpers.ScaledDummy(2f);
    }

    /// <summary>
    /// A plot's tag as a tinted pill: icon and text in the tag's colour, both centred in the pill. Drawn at
    /// <paramref name="at"/> without moving the layout cursor.
    /// </summary>
    private static void TagPill(PlotTag tag, Vector2 at)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var colour = ImGui.GetColorU32(TagColour(tag));
        var icon = TagIcon(tag.Kind).ToIconString();
        Vector2 iconSize;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            iconSize = ImGui.CalcTextSize(icon);
        }

        var textSize = ImGui.CalcTextSize(tag.Text);
        var pad = new Vector2(9, 3) * scale;
        var gap = 5 * scale;
        var size = new Vector2(iconSize.X + gap + textSize.X + (pad.X * 2), TagPillHeight());
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, ImGui.GetColorU32(Theme.WithAlpha(TagColour(tag), 0.12f)), size.Y / 2);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            draw.AddText(new Vector2(at.X + pad.X, at.Y + ((size.Y - iconSize.Y) / 2)), colour, icon);
        }

        draw.AddText(new Vector2(at.X + pad.X + iconSize.X + gap, at.Y + ((size.Y - textSize.Y) / 2)), colour, tag.Text);
        if (ImGui.IsMouseHoveringRect(at, at + size) && ImGui.IsWindowHovered() && tag.Description is { Length: > 0 } d)
        {
            Widgets.Tooltip(d);
        }
    }

    /// <summary>The height <see cref="TagPill"/> draws at.</summary>
    private static float TagPillHeight() => ImGui.GetTextLineHeight() + (6 * ImGuiHelpers.GlobalScale);

    /// <summary>The content height a card needed last frame, or <paramref name="estimate"/> (200 px) before it has been drawn.</summary>
    private float MeasuredHeight(string id, float? estimate = null) =>
        cardHeights.TryGetValue(id, out var known) ? known : estimate ?? (200 * ImGuiHelpers.GlobalScale);

    /// <summary>
    /// Draws the property details card for a plot whose status line is open: header with the watch star, the four
    /// key numbers, the supporting rows, the key insight, then the optional sections.
    /// </summary>
    /// <remarks>
    /// Its ImGui ids come from <paramref name="scope"/> plus the plot: the same plot drawn twice in one window with the
    /// same ids would share one child window, and the second card's content would be appended to the first.
    /// </remarks>
    /// <remarks>
    /// A plot without an outlook (not confirmed in this lottery, or first come) gets the same header and actions, then
    /// its status, explanation and last sighting instead of a count and chance (QA on PR 49).
    /// </remarks>
    private void DrawPlotDetails(LivePlot live, PlotOutlook? o, DateTimeOffset now, Opportunity? opportunity = null, string scope = "")
    {
        var key = scope + PlotKey(live);
        opportunity ??= OpportunityOf(live, now);
        var market = OpportunitiesOf(live.World, now);
        var buyer = Core.Money.HousingGoals.PrimaryOf(plugin.Store.Data.Budgets)?.Buyer;
        var rank = opportunity is null ? null : PlotInsights.Competition(opportunity, market, buyer);
        var buyerText = buyer switch
        {
            Core.Housing.BuyerType.Personal when live.AllowsPersonal => "open to personal buyers like you",
            Core.Housing.BuyerType.FreeCompany when live.AllowsFreeCompany => "open to Free Companies like yours",
            _ => "open to the same buyers",
        };

        // In a window of its own the plot stands in the header and the rest on the page. In the main window it's all on a card.
        var ownWindow = scope == "pop:";
        if (ownWindow)
        {
            Details();
            return;
        }

        // One width for the whole card: numbers, rows, callout, button and sections all share the same edges.
        ImGuiHelpers.ScaledDummy(2f);
        var cardWidth = Math.Min(ImGui.GetContentRegionAvail().X, (DetailsWidth * ImGuiHelpers.GlobalScale) + (Widgets.CardPadding.X * 2));
        AutoCard($"##details-{key}", Theme.Surface, () =>
        {
            Title();
            Details();
        }, width: cardWidth);

        // Plot details card (Renomaly's approved concept, 2026-12-11). Header like the plot cards: ward and plot (click to
        // copy) over size, price and buyers, one tag, the watch star.
        void Title()
        {
            var scale = ImGuiHelpers.GlobalScale;
            Widgets.DistrictTile(live.District);
            ImGui.SameLine();
            using (ImRaii.Group())
            {
                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(Theme.Text, $"Ward {live.Ward}, Plot {live.Plot}");
                }

                // The tag sits beside the address (Renomaly, 2026-12-11), centred on it.
                if (opportunity is not null && TagOf(opportunity) is { } tag)
                {
                    var nameMin = ImGui.GetItemRectMin();
                    var nameMax = ImGui.GetItemRectMax();
                    TagPill(tag, new Vector2(nameMax.X + (10 * scale), nameMin.Y + ((nameMax.Y - nameMin.Y - TagPillHeight()) / 2)));
                }

                var world = plugin.Configuration.WatchedWorlds.Count > 1 ? $", {live.World}" : string.Empty;
                ImGui.TextColored(Theme.Muted, $"{HousingInfo.ShortName(live.District)}, {live.Size}, {Gil.Short(live.Price)}{world}");
                ImGui.SameLine(0, 7 * scale);
                Widgets.BuyerIcons(live.AllowsPersonal, live.AllowsFreeCompany, Theme.Muted);
            }

            CopyAddressOnClick(live.District, live.Ward, live.Plot);

            var watched = plugin.Store.Watchlist.Find(live.World, ToPlacard(live));
            Widgets.SameLineRight(ImGui.GetFrameHeight());
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
            ImGui.PushStyleColor(ImGuiCol.Text, watched is null ? Theme.Faint : Theme.Accent);
            if (Widgets.IconButton($"##star-{key}", FontAwesomeIcon.Star))
            {
                ToggleWatch(live, now);
            }

            ImGui.PopStyleColor(2);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(watched is null ? "Add to watchlist" : "On your watchlist. Click to stop watching.");
            }

            ImGuiHelpers.ScaledDummy(4f);
        }

        void Details()
        {
            // Actions in one row under the header (Renomaly, 2026-12-11: Map and Travel are used most, so they must show
            // without scrolling): Simulate (primary), Map (accent while shown), Travel, Record my entry.
            var scale = ImGuiHelpers.GlobalScale;
            void Next(FontAwesomeIcon icon, string text)
            {
                ImGui.SameLine();
                if (ImGui.GetCursorPosX() + Widgets.IconTextButtonWidth(icon, text) > ImGui.GetWindowContentRegionMax().X)
                {
                    ImGui.NewLine();
                }
            }

            var first = true;
            if (o is { Count.EntriesOpen: true })
            {
                if (Widgets.PrimaryButton($"Simulate entries##sim-{key}", icon: FontAwesomeIcon.ChartLine))
                {
                    OpenSimulator(live, o, opportunity, market, inPanel: scope == "side:");
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Try what-ifs: more of your entries, a late rush, or spreading your entries over several plots.");
                }

                first = false;
            }

            if (!first)
            {
                Next(FontAwesomeIcon.MapMarkedAlt, "Map");
            }

            var mapShown = PlotMap.IsShowing(live.District, live.Plot);
            using (Theme.OnButton(mapShown))
            {
                if (Widgets.IconTextButton(FontAwesomeIcon.MapMarkedAlt, $"Map##map-{key}"))
                {
                    PlotMap.Toggle(live.District, live.Plot);
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(mapShown ? "Close the map." : "Open the game's map of the district with a flag on this plot.");
            }

            if (LifestreamTravel.IsAvailable)
            {
                Next(TravelIcon, "Travel");
                DrawTravel(new TravelPlace(live.World, live.District, live.Ward, live.Plot), $"##travel-{key}", TravelLook.Plain, PlotTip);
            }

            if (o is { Count.EntriesOpen: true })
            {
                Next(FontAwesomeIcon.Ticket, "Record my entry");
                if (Widgets.IconTextButton(FontAwesomeIcon.Ticket, $"Record my entry##record-{key}"))
                {
                    detailTabs[key] = "yours";
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Count the entries you've made on this plot, so the chances use them.");
                }
            }

            if (ownWindow && opportunity is not null && TagOf(opportunity) is { } tag)
            {
                Next(TagIcon(tag.Kind), tag.Text);
                ImGui.AlignTextToFramePadding();
                Widgets.Icon(TagIcon(tag.Kind), TagColour(tag));
                ImGui.SameLine(0, 6 * scale);
                ImGui.TextColored(TagColour(tag), tag.Text);
            }

            ImGuiHelpers.ScaledDummy(4f);
            if (o is null)
            {
                DetailRule();
                ImGuiHelpers.ScaledDummy(4f);
                DrawAvailabilityOnly(live, now);
                return;
            }

            // The two answers side by side (stacked when narrow): estimated chance, then competition.
            var stale = o.Freshness == CountFreshness.Stale;
            var spacing = ImGui.GetStyle().ItemSpacing.X;
            var startX = ImGui.GetCursorPosX();
            var readable = ImGui.GetContentRegionAvail().X;
            var rough = o.Confidence.Level is ConfidenceLevel.Low or ConfidenceLevel.InsufficientData;
            var narrow = readable < 360 * scale;
            DetailRule();
            using (var answers = ImRaii.Table($"##answers-{key}", narrow ? 1 : 2, ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchProp))
            {
                if (answers)
                {
                    if (!narrow)
                    {
                        ImGui.TableSetupColumn("chance", ImGuiTableColumnFlags.WidthStretch, 1.15f);
                        ImGui.TableSetupColumn("competition", ImGuiTableColumnFlags.WidthStretch, 1f);
                    }

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGuiHelpers.ScaledDummy(4f);
                    if (o.Count.EntriesOpen)
                    {
                        ImGui.TextColored(Theme.Faint, "Estimated chance");
                        var chance = o.ProjectedChance ?? o.CurrentChance;
                        using (plugin.Fonts.Hero.Push())
                        {
                            if (rough && chance is not null)
                            {
                                Widgets.Tilde(Theme.Faint);
                                ImGui.SameLine(0, 0);
                            }

                            ImGui.TextColored(chance is null ? Theme.Neutral : Theme.Text, chance is { } c ? OddsFormat.Percent(c) : "—");
                        }

                        if (ImGui.IsItemHovered())
                        {
                            Widgets.Tooltip((o.ProjectedChance is { } overall ? $"Your chance at the close: about {OddsFormat.Percent(overall)} overall, averaged over every likely final count.\n" : string.Empty)
                                + $"If entries closed now: {o.CurrentOddsText}.\n"
                                + "An estimate, not a guarantee." + (rough ? "\n~ rough estimate: little data so far." : string.Empty)
                                + (stale ? "\nThe entry count may be out of date, so this is likely a best case." : string.Empty));
                        }

                        var high = o.ProjectedChanceHigh ?? chance;
                        var top = new[] { 0.1, 0.2, 0.3, 0.5, 0.75 }.FirstOrDefault(step => (high ?? 0) <= step, 1.0);
                        ChanceBar(o.ProjectedChanceLow, o.ProjectedChanceHigh, chance, ImGui.GetContentRegionAvail().X * 0.92f, top);
                        if (o.ProjectedChanceLow is { } low && o.ProjectedChanceHigh is { } hi)
                        {
                            ImGui.TextColored(Theme.Muted, "Likely");
                            ImGui.SameLine(0, 4 * scale);
                            ImGui.TextColored(Theme.Text, $"{OddsFormat.Percent(low).TrimEnd('%')}–{OddsFormat.Percent(hi)}");
                        }

                        DrawEntriesAssumption(o);
                    }
                    else
                    {
                        ImGui.TextColored(Theme.Faint, "Your chance in the draw");
                        using (plugin.Fonts.Hero.Push())
                        {
                            ImGui.TextColored(Theme.Text, o.CurrentOddsText);
                        }

                        ImGui.TextColored(Theme.Muted, o.Yours.Submitted > 0 ? $"With your {o.Yours.Submitted} {(o.Yours.Submitted == 1 ? "entry" : "entries")}" : "No recorded entries on this plot");
                    }

                    ImGuiHelpers.ScaledDummy(4f);
                    ImGui.TableNextColumn();
                    if (!narrow)
                    {
                        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (8 * scale));
                    }

                    using (ImRaii.Group())
                    {
                        ImGuiHelpers.ScaledDummy(4f);
                        ImGui.TextColored(Theme.Faint, o.Count.EntriesOpen ? "Competition" : "Final entries");
                        var reported = o.Count.Reported;
                        using (plugin.Fonts.Hero.Push())
                        {
                            ImGui.TextColored(reported is null ? Theme.Neutral : Theme.Text, reported?.ToString(CultureInfo.InvariantCulture) ?? "—");
                        }

                        var numberHeight = ImGui.GetItemRectSize().Y;
                        ImGui.SameLine();
                        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, numberHeight - ImGui.GetTextLineHeight() - (3 * scale)));
                        ImGui.TextColored(Theme.Muted, reported == 1 ? "entry" : "entries");
                        if (reported is not null && o.CountAge is { } age)
                        {
                            var ageColour = age > TimeSpan.FromDays(1) ? Theme.Bad : stale ? Theme.Caution : Theme.Muted;
                            using (ImRaii.Group())
                            {
                                if (stale)
                                {
                                    Widgets.Icon(FontAwesomeIcon.ExclamationTriangle, ageColour);

                                    ImGui.SameLine(0, 4 * scale);
                                }

                                Widgets.Note(ShortAge(age), ageColour);
                            }
                        }
                        else
                        {
                            ImGui.TextColored(Theme.Faint, "Not scanned yet");
                        }

                        if (ImGui.IsItemHovered())
                        {
                            // The stale warning lives here now, not in a box under the graph (Renomaly, 2026-12-12).
                            var staleNote = !stale || o.CountAge is not { } scanned ? string.Empty
                                : $"\n\nScanned {OddsFormat.Ago(scanned)}. " + (rank is { Percentile: <= 33 }
                                    ? "This plot looks less competitive than similar plots, but newer entries may lower your chance."
                                    : "The real count is probably higher, so these chances are likely a best case.");
                            Widgets.Tooltip("Everyone's entries, as PaissaDB last had them. It only changes when someone using PaissaHouse opens the placard, so the real count can be higher." + staleNote);
                        }

                        ImGuiHelpers.ScaledDummy(3f);
                        if (o.Count.EntriesOpen)
                        {
                            var expectedRow = ImGui.GetCursorScreenPos();
                            var expected = o.ExpectedTotal is not null ? o.ProjectedText : "—";
                            var helps = ImGui.CalcTextSize("Expected at close" + expected).X + (28 * scale) <= ImGui.GetContentRegionAvail().X;
                            CompareValue("Expected at close", (expected, o.ExpectedTotal is not null ? Theme.Text : Theme.Faint),
                                "Everyone's entries when entries close. About half of lotteries finish inside this range.");
                            if (helps)
                            {
                                PredictionHelpIcon(expectedRow);
                            }
                        }

                        // "Limited history" says nothing useful on its own; the card stays shorter without it.
                        if (opportunity is not null && CompetitionLine(opportunity, PlotSort.BestOdds) is var (line, tone) && line != LimitedHistory)
                        {
                            // Wraps inside this column; 0 wrapped at the window's edge, so the column cut it off.
                            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
                            ImGui.TextColored(tone, line);
                            ImGui.PopTextWrapPos();
                            if (ImGui.IsItemHovered() && CompetitionHelp(opportunity) is { } help)
                            {
                                Widgets.Tooltip(help);
                            }
                        }
                    }
                }
            }

            // The bid graph (its own label names it, so no heading above it).
            DrawBidGraph(live, o, now);

            // A late surge still warrants a callout; a stale count is flagged beside the entry count instead.
            var surge = plugin.Store.Projection(now) is { } surgeModel ? PlotInsights.SurgeWarning(o, surgeModel.Growth, PlotTraits.Of(live)) : null;
            if (o.Count.EntriesOpen && surge is not null)
            {
                ImGuiHelpers.ScaledDummy(4f);
                AutoCard($"##insight-{key}", Theme.WithAlpha(Theme.Results, 0.10f), () =>
                {
                    Widgets.Icon(FontAwesomeIcon.ExclamationTriangle, Theme.Results);

                    ImGui.SameLine();
                    using (ImRaii.Group())
                    {
                        ImGui.TextColored(Theme.Results, "More entries are likely");
                        ImGui.PushTextWrapPos(0);
                        ImGui.TextColored(Theme.Muted, surge);
                        ImGui.PopTextWrapPos();
                    }
                });
            }

            ImGuiHelpers.ScaledDummy(6f);

            // Folded sections (Renomaly chose "Folded sections", 2026-12-12): each row shows its answer as a summary.
            var yours = o.Yours.Submitted > 0 ? $"{o.Yours.Submitted} submitted" : o.Yours.Planned > 0 ? $"{o.Yours.Planned} planned" : "None yet";
            var fitSummary = new List<(string, Vector4)>();
            if (opportunity is not null)
            {
                var eligible = EligibilityShort(opportunity.Eligibility.Status);
                fitSummary.Add(eligible);
                fitSummary.Add(opportunity.Budget is { Fits: true, Available: { } spare } ? ($"✓ {Gil.Short(spare)}", Theme.Good) : BudgetShort(opportunity.Budget));
            }

            fitSummary.Add(o.Yours.Submitted > 0 ? ($"{o.Yours.Submitted} entered", Theme.Good) : o.Yours.Planned > 0 ? ($"{o.Yours.Planned} planned", Theme.Muted) : ("no entries yet", Theme.Muted));
            if (DetailFold("fit", key, "Fit for you", fitSummary))
            {
                if (opportunity is not null)
                {
                    CompareValue("Can you enter", EligibilityShort(opportunity.Eligibility.Status), opportunity.Eligibility.Reason.Length > 0 ? opportunity.Eligibility.Reason : null);
                    var budget = opportunity.Budget is { Fits: true, Available: { } available } ? ($"✓ {Gil.Short(available)} available", Theme.Good) : BudgetShort(opportunity.Budget);
                    CompareValue("Budget", budget, BudgetTip(opportunity.Budget));
                }

                CompareValue("Your entries", (yours, o.Yours.Submitted > 0 ? Theme.Good : Theme.Muted));
                ImGuiHelpers.ScaledDummy(4f);
            }

            var sureSummary = new List<(string, Vector4)>();
            if (o.Count.EntriesOpen)
            {
                sureSummary.Add((PlotOutlook.Label(o.Confidence.Level), Theme.Muted));
                if (rank is not null)
                {
                    sureSummary.Add((rank.Text.Length > 0 ? char.ToLowerInvariant(rank.Text[0]) + rank.Text[1..] : rank.Text, rank.Percentile <= 33 ? Theme.Good : Theme.Muted));
                }
            }
            else
            {
                sureSummary.Add((PlotOutlook.Label(o.Popularity), Theme.Muted));
            }

            if (DetailFold("sure", key, "How sure", sureSummary))
            {
                if (o.Count.EntriesOpen)
                {
                    CompareValue("Confidence", (PlotOutlook.Label(o.Confidence.Level), Theme.Muted), string.Join("\n", o.Confidence.Reasons));
                }

                if (o.Count.EntriesOpen && rank is not null)
                {
                    CompareValue("Vs similar plots", (rank.Text, rank.Percentile <= 33 ? Theme.Good : Theme.Muted),
                        $"Expected competing entries compared with {rank.Compared} similar open plots on {live.World}: same size, {buyerText}.");
                }
                else
                {
                    CompareValue("Popularity", (PlotOutlook.Label(o.Popularity), Theme.Muted));
                }

                if (live.PhaseUntil is { } until)
                {
                    CompareValue(o.Count.EntriesOpen ? "Closes" : "Results close", (LongLocal(until), Theme.Text));
                }

                if (o.Insight.Length > 0)
                {
                    ImGuiHelpers.ScaledDummy(2f);
                    ImGui.PushTextWrapPos(0);
                    ImGui.TextColored(Theme.Muted, o.Insight);
                    ImGui.PopTextWrapPos();
                }

                ImGuiHelpers.ScaledDummy(4f);
            }

            DrawYourNotes(plugin.Store.Watchlist.Find(live.World, ToPlacard(live)), key, now, plugin.Store.Watchlist.FindKept(live.World, ToPlacard(live)));
            Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);

            // Supporting rows in the detail sections: label on the left, value on the right.
            void Row(string label, string value, Vector4 colour, string? tip = null, FontAwesomeIcon? icon = null)
            {
                ImGui.TextColored(Theme.Muted, label);
                var iconWidth = 0f;
                if (icon is { } i)
                {
                    iconWidth = Widgets.IconWidth(i) + spacing;
                }

                ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), startX + readable - ImGui.CalcTextSize(value).X - iconWidth));
                if (icon is { } shown)
                {
                    Widgets.Icon(shown, colour);

                    ImGui.SameLine();
                }

                ImGui.TextColored(colour, value);
                if (tip is not null && ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(tip);
                }
            }

            // Second layer: the details sit behind a row of tabs, so only one shows at a time and the card stays short.
            // None is open until asked for; clicking the open tab closes it again.
            ImGuiHelpers.ScaledDummy(6f);
            var reports = ReportsThisLottery(live, now);
            var tabs = new List<(string Id, string Label, int? Count, string Tip)>();
            if (o.Count.EntriesOpen)
            {
                tabs.Add(("yours", "Your entries", o.Yours.Total > 0 ? o.Yours.Total : null,
                    o.Yours.Total == 0 ? "No entries recorded yet."
                        : o.Yours.Planned > 0 ? $"{o.Yours.Submitted} submitted, {o.Yours.Planned} planned."
                        : $"{o.Yours.Submitted} submitted."));
            }

            tabs.Add(("why", "Why this plot?", null, "What matters when deciding to enter."));
            tabs.Add(("bidding", "Bidding", null, reports == 1 ? "1 report this lottery." : $"{reports} reports this lottery."));
            tabs.Add(("reliability", "Reliability", null, $"{PlotOutlook.Label(o.Confidence.Level)} confidence. How far to trust these numbers."));
            tabs.Add(("advanced", "Advanced", null, "The model's workings."));
            var tab = DetailTabs(key, tabs);

            // Your entries: they change the numbers above.
            if (tab == "yours")
            {
                DrawYourEntries(live, o, now);
            }

            // 1. Why this plot? A checklist of what matters when deciding to bid.
            if (tab == "why")
            {
                DrawWantRow(live);
                void Check(bool? good, string text, string? tip = null, bool critical = false)
                {
                    var (icon, colour) = good switch
                    {
                        true => (FontAwesomeIcon.CheckCircle, Theme.Entry),
                        false => (FontAwesomeIcon.ExclamationTriangle, critical ? Theme.Bad : Theme.Caution),
                        _ => (FontAwesomeIcon.InfoCircle, Theme.Faint),
                    };
                    Widgets.Icon(icon, colour);

                    ImGui.SameLine();
                    ImGui.TextColored(Theme.Text, text);
                    if (tip is not null && ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip(tip);
                    }
                }

                if (o.Count.EntriesOpen && rank is not null)
                {
                    Check(
                        rank.Percentile <= 33 ? true : rank.Percentile >= 67 ? false : null,
                        rank.Percentile <= 33 ? "Lower competition than most similar plots"
                            : rank.Percentile >= 67 ? "Busier than most similar plots"
                            : "About as busy as similar plots",
                        rank.Text);
                }

                if (opportunity is not null)
                {
                    Check(
                        opportunity.Budget.Fits,
                        opportunity.Budget.Fits switch
                        {
                            true => "Within your available budget",
                            false => "Over your available budget",
                            _ => "Gil not known yet",
                        },
                        BudgetTip(opportunity.Budget),
                        critical: true);
                    Check(
                        opportunity.Eligibility.Status switch
                        {
                            EligibilityStatus.Eligible => true,
                            EligibilityStatus.Ineligible => false,
                            _ => null,
                        },
                        EligibilityText(opportunity.Eligibility.Status).Text,
                        opportunity.Eligibility.Reason.Length > 0 ? opportunity.Eligibility.Reason : null,
                        critical: true);
                }

                if (o.Count.EntriesOpen && o.Count.Reported is not null)
                {
                    Check(!stale, stale ? "Entry count is outdated" : "Entry count is recent", o.UpdatedText);
                }

                if (opportunity is not null)
                {
                    ImGui.PushTextWrapPos(0);
                    foreach (var line in opportunity.Explanations)
                    {
                        Check(null, line);
                    }

                    ImGui.PopTextWrapPos();
                }
            }

            // 2. Bidding activity: how this lottery is going, the chart and comparable plots.
            if (tab == "bidding")
            {
                if (o.Count.EntriesOpen)
                {
                    Row("Bidding trend", PlotOutlook.Label(o.Trend), TrendColour(o.Trend), TrendMeaning(o.Trend), TrendIcon(o.Trend));
                }

                Row("Historical popularity", PlotOutlook.Label(o.Popularity), PopularityColour(o.Popularity),
                    "How busy this plot has been in past lotteries compared with plots of the same size and buyers. This is its history, not the current lottery.");
                if (o.Count.EntriesOpen)
                {
                    Row("Comparable plots open", o.SupplyText, Theme.Prediction,
                        (o.Supply is { Known: true }
                            ? "Other lottery plots on this world this period that compete for the same bidders: same size, open to the same buyers."
                                + (o.Supply.UsualComparable is null ? string.Empty : "\n\"Usually\" is the middle of past periods EstateKeeper has full data for.")
                            : "EstateKeeper only counts what's on offer from a full download of the world (your watched worlds). Plots it hasn't seen are never assumed to be unavailable.")
                        + "\nClick to list them.");
                    var comparableId = $"comparable-{key}";
                    if (ImGui.IsItemClicked() && !openDisclosures.Remove(comparableId))
                    {
                        openDisclosures.Add(comparableId);
                    }

                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    }

                    if (openDisclosures.Contains(comparableId) && opportunity is not null)
                    {
                        DrawComparable(opportunity, market, buyer);
                    }

                }

                if (opportunity is not null)
                {
                    DrawAlternatives(opportunity, market);
                }
            }

            // 3. Prediction reliability: how far to trust the numbers, in plain words. Accuracy only once it's measured.
            if (tab == "reliability")
            {
                foreach (var row in PredictionReliability.For(o, plugin.Store.Projection(now)?.Performance))
                {
                    Row(row.Label, row.Value, row.Tone switch
                    {
                        ReliabilityTone.Good => Theme.Good,
                        ReliabilityTone.Caution => Theme.Caution,
                        _ => Theme.Muted,
                    }, row.Tip);
                }

                if (o.Count.EntriesOpen)
                {
                    Row("Based on", o.BasisCount ?? "Current lottery activity", Theme.Text, o.Basis + (o.Notes.Count > 0 ? "\n" + string.Join("\n", o.Notes) : string.Empty));
                }

                ImGuiHelpers.ScaledDummy(2f);
                Widgets.Divider();
                ImGui.PushTextWrapPos(0);
                ImGui.TextColored(Theme.Faint, PredictionReliability.Footnote);
                ImGui.PopTextWrapPos();
            }

            // 4. Advanced model details: weighting, averaging, range calibration, supply, backtesting and confidence workings.
            if (tab == "advanced")
            {
                DrawAdvanced(o);
            }
        }
    }

    private static Vector4 PopularityColour(Popularity popularity) => popularity switch
    {
        Popularity.HighlySought or Popularity.Popular => Theme.Text,
        Popularity.Quiet or Popularity.VeryQuiet => Theme.Good,
        _ => Theme.Muted,
    };

    private static Vector4 TrendColour(BiddingTrend trend) => trend switch
    {
        BiddingTrend.Accelerating or BiddingTrend.LateSurgeExpected => Theme.Results,
        BiddingTrend.SlowerThanExpected => Theme.Entry,
        _ => Theme.Muted,
    };

    private static FontAwesomeIcon? TrendIcon(BiddingTrend trend) => trend switch
    {
        BiddingTrend.Accelerating => FontAwesomeIcon.ArrowUp,
        BiddingTrend.SlowerThanExpected => FontAwesomeIcon.ArrowDown,
        BiddingTrend.LateSurgeExpected => FontAwesomeIcon.Clock,
        _ => null,
    };

    /// <summary>The player's own entries on the plot: submitted, planned, and whether the count already has them.</summary>
    private void DrawYourEntries(LivePlot live, PlotOutlook o, DateTimeOffset now)
    {
        var store = plugin.Store;
        var id = PlotKey(live);
        var assumption = store.AssumptionFor(live.World, live.District, live.Ward, live.Plot, now);
        var recorded = store.Entries.InCycle(now).Count(e => live.IsAt(e.World, e.District, e.Ward, e.Plot));
        var width = 90 * ImGuiHelpers.GlobalScale;
        var changed = false;

        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Theme.Faint, "Count every entry you make on this plot: each of your characters and your Free Company. Entries already in the count are never counted twice.");
        ImGui.PopTextWrapPos();

        var submitted = assumption?.Submitted ?? recorded;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Submitted");
        ImGui.SameLine();
        if (Widgets.Stepper($"submitted-{id}", ref submitted, 0, 40, inForm: true))
        {
            store.EditAssumption(live.World, live.District, live.Ward, live.Plot, now).Submitted = submitted;
            changed = true;
        }

        ImGui.SameLine();
        if (assumption?.Submitted is not null)
        {
            if (Widgets.SmallButton($"Use Lottery tab ({recorded})##use-ledger-{id}"))
            {
                store.EditAssumption(live.World, live.District, live.Ward, live.Plot, now).Submitted = null;
                changed = true;
            }
        }
        else
        {
            ImGui.TextColored(Theme.Faint, "from your Lottery tab");
        }

        if (assumption is { Planned: > 0 } plan)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Muted, $"Planned: {plan.Planned}");
            ImGui.SameLine();
            if (Widgets.SmallButton($"Clear##clear-planned-{id}"))
            {
                store.EditAssumption(live.World, live.District, live.Ward, live.Plot, now).Planned = 0;
                changed = true;
            }

            ImGui.SameLine();
            ImGui.TextColored(Theme.Faint, "saved from Simulate entries");
        }

        var counted = assumption?.Counted ?? CountedChoice.Auto;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, "Your entries already in the count");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(170 * ImGuiHelpers.GlobalScale);
        string Name(CountedChoice c) => c switch
        {
            CountedChoice.Yes => "Yes, all of them",
            CountedChoice.No => "No, not yet",
            _ => $"Work it out ({o.Yours.SubmittedCounted} of {o.Yours.Submitted})",
        };
        using (var combo = Widgets.Combo($"##counted-{id}", Name(counted)))
        {
            if (combo)
            {
                foreach (var choice in Enum.GetValues<CountedChoice>())
                {
                    if (ImGui.Selectable(Name(choice), choice == counted))
                    {
                        store.EditAssumption(live.World, live.District, live.Ward, live.Plot, now).Counted = choice;
                        changed = true;
                    }
                }
            }
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("\"Work it out\" counts an entry as included when the count was scanned after you recorded the entry.");
        }

        if (changed)
        {
            store.Data.OddsAssumptions.RemoveAll(a => a.IsDefault);
            store.Save();
        }
    }

    private void DrawAdvanced(PlotOutlook o)
    {
        ImGui.PushTextWrapPos(0);
        if (o.OthersAtClose is { } p)
        {
            ImGui.TextColored(Theme.Muted, $"Most likely final count from other players: {p.Likely} (range {OddsFormat.CountRange(p.Low, p.High)}).");
            if (p.History is { } h)
            {
                ImGui.TextColored(Theme.Muted, $"Plots like this usually end with about {Math.Round(h.Typical)} ({OddsFormat.CountRange((int)Math.Round(h.Low), (int)Math.Round(h.High))}){(h.Basis.Length > 0 ? $", from {h.Basis}" : string.Empty)}.");
            }

            if (p.CountKnown)
            {
                ImGui.TextColored(Theme.Muted, $"How much this lottery's count decided it: {Math.Round(p.CurrentWeight * 100)}%; history did the rest.");
            }

            if (o.ProjectedChance is { } overall)
            {
                ImGui.TextColored(Theme.Muted, $"Overall chance at the close: {OddsFormat.Percent(overall)} (averaged over every likely final count).");
            }

            var measured = plugin.Store.Projection(DateTimeOffset.UtcNow)?.Performance?.For(p.HoursLeft);
            ImGui.TextColored(Theme.Muted, measured is { Reliable: true }
                ? $"Range width checked against {measured.Lotteries} finished lotteries at this stage of the lottery."
                : "Not enough finished lotteries yet to check range widths at this stage; ranges use the model's own spread.");
        }

        var model = plugin.Store.Projection(DateTimeOffset.UtcNow);
        foreach (var condition in o.Conditions)
        {
            ImGui.TextColored(Theme.Muted, condition);
        }

        ImGui.TextColored(Theme.Muted, o.OthersAtClose?.Supply is { Applied: true } supply
            ? $"Housing supply: {supply.Reason} (x{supply.Factor:0.00} on what history expects)."
            : model?.UsesSupply == true
                ? $"Housing supply: no adjustment. {o.OthersAtClose?.Supply?.Reason}"
                : "Housing supply: not used yet. It's only switched on once finished lotteries show it makes projections better.");

        ImGui.TextColored(Theme.Muted, "Confidence:");
        foreach (var reason in o.Confidence.Reasons)
        {
            ImGui.TextColored(Theme.Faint, "• " + reason);
        }

        ImGui.TextColored(Theme.Faint, $"Model {EntryProjection.ModelVersion}.");
        ImGui.SameLine();
        if (Widgets.LinkText("How predictions work"))
        {
            plugin.OpenPredictionsHelp();
        }
        ImGui.PopTextWrapPos();
    }

    /// <summary>
    /// Draws a row of tabs and returns the open tab's id, or null when none is open. Nothing is open at first; clicking the
    /// open tab closes it.
    /// </summary>
    private string? DetailTabs(string key, IReadOnlyList<(string Id, string Label, int? Count, string Tip)> tabs)
    {
        detailTabs.TryGetValue(key, out var open);
        var at = -1;
        for (var i = 0; i < tabs.Count; i++)
        {
            at = tabs[i].Id == open ? i : at;
        }

        Widgets.UnderlineTabs($"details-{key}", [.. tabs.Select(t => t.Label)], ref at,
            [.. tabs.Select(t => t.Count?.ToString(CultureInfo.InvariantCulture))], tips: [.. tabs.Select(t => t.Tip)], closes: true);
        if (at < 0)
        {
            detailTabs.Remove(key);
            return null;
        }

        return detailTabs[key] = tabs[at].Id;
    }

    /// <summary>How many entry counts have been reported for this plot so far this lottery.</summary>
    private int ReportsThisLottery(LivePlot live, DateTimeOffset now)
    {
        var cycle = plugin.Store.Clock.CycleAt(now);
        var seen = plugin.Store.History.Data.Observations
            .Count(x => x.IsUsable && x.Phase == ObservedPhase.Entry && x.CycleStart == cycle.EntryStartsAt && live.IsAt(x.World, x.District, x.Ward, x.Plot));
        return Math.Max(seen, live.Entries is null ? 0 : 1);
    }

    private static string TrendMeaning(BiddingTrend trend) => trend switch
    {
        BiddingTrend.Accelerating => "Entries are coming in faster than this plot's history expects at this point in the lottery.",
        BiddingTrend.SlowerThanExpected => "Entries are coming in slower than this plot's history expects at this point in the lottery.",
        BiddingTrend.LateSurgeExpected => "Plots like this have usually drawn a large share of their entries in the last day or two.",
        BiddingTrend.Steady => "Entries are coming in about as fast as history expects.",
        _ => "Needs two recent counts a couple of hours apart this period to judge.",
    };

    /// <summary>
    /// A small ? after the projected range that opens Settings › Help and about › Predictions at "Reading the numbers"
    /// (Renomaly approved, 2026-12-16). The explanation lives there only.
    /// </summary>
    private void PredictionHelpIcon(Vector2 min)
    {
        var label = ImGui.CalcTextSize("Expected at close");
        var size = new Vector2(16 * ImGuiHelpers.GlobalScale, label.Y);
        var at = min + new Vector2(label.X + (4 * ImGuiHelpers.GlobalScale), 0);
        var middle = at + new Vector2(size.X / 2, size.Y * 0.52f);
        var hovered = ImGui.IsMouseHoveringRect(at, at + size) && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows);
        Widgets.DrawIcon(FontAwesomeIcon.QuestionCircle, middle, 12 * ImGuiHelpers.GlobalScale, ImGui.GetColorU32(hovered ? Theme.Text : Theme.Faint));
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip("How expected entries and chances are worked out. Click to open the explanation.");
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                plugin.OpenPredictionsHelp();
            }
        }
    }
}
