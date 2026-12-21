using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;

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
    /// Draws a plot's compact status line. For lottery plots it is clickable and opens or closes the details window.
    /// </summary>
    private void DrawPlotStatus(LivePlot live, PlotOutlook? outlook)
    {
        if (outlook is null)
        {
            ImGui.TextColored(Theme.Faint, LiveSummary(live));
            if (ImGui.IsItemHovered() && live.IsLottery)
            {
                Widgets.Tooltip(plugin.Store.Status(live, DateTimeOffset.UtcNow).Explanation);
            }

            return;
        }

        var open = Details.Shows(live);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextColored(open ? Theme.Accent : Theme.Faint, FontAwesomeIcon.ExternalLinkAlt.ToIconString());
        }

        var clicked = ImGui.IsItemClicked();
        ImGui.SameLine();
        DrawSummary(outlook.Summary);
        clicked |= ImGui.IsItemClicked();
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip(SummaryTooltip(outlook) + (open ? "\n\nClick to close the details window." : "\n\nClick to open details in their own window."));
        }

        if (clicked)
        {
            Details.Toggle(live);
        }
    }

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

    /// <summary>Draws the details window's content: the plot's card (or its entry simulator), then a Close button.</summary>
    private void DrawDetailsWindow(PlotDetailsWindow window)
    {
        var now = DateTimeOffset.UtcNow;
        var live = plugin.Store.FindLive(window.World, window.District, window.Ward, window.Plot);
        var outlook = live is null ? null : OutlookOf(live, now);
        var closeHeight = ImGui.GetFrameHeightWithSpacing() + (8 * ImGuiHelpers.GlobalScale);
        using (var body = ImRaii.Child("##details-body", new Vector2(-1, -closeHeight)))
        {
            if (body)
            {
                if (live is null)
                {
                    ImGui.TextColored(Theme.Muted, "This plot isn't listed as open any more, so there are no details to show.");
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
                    // The simulator takes over the window; Back returns to the plot's card.
                    using (ImRaii.PushFont(UiBuilder.IconFont))
                    {
                        ImGui.TextColored(Theme.Accent, FontAwesomeIcon.ArrowLeft.ToIconString());
                    }

                    var backClicked = ImGui.IsItemClicked();
                    ImGui.SameLine();
                    ImGui.TextColored(Theme.Accent, "Back to plot");
                    backClicked |= ImGui.IsItemClicked();
                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                    }

                    if (backClicked)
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
            }
        }

        // Its own Close button, as well as the title bar's X.
        ImGuiHelpers.ScaledDummy(4f);
        var width = 90 * ImGuiHelpers.GlobalScale;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - width));
        if (ImGui.Button("Close##details-close", new Vector2(width, 0)))
        {
            window.IsOpen = false;
            simulating = false;
        }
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
        var separator = " · ";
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
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    iconWidth = ImGui.CalcTextSize(measure.ToIconString()).X + (spacing / 2);
                }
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
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(caution ? Theme.Caution : Theme.Faint, shownIcon.ToIconString());
                }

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

    private static string SummaryTooltip(PlotOutlook o)
    {
        var lines = new List<string>
        {
            $"Entries: {o.ReportedText} ({o.UpdatedText.ToLowerInvariant()})",
        };
        if (!o.Count.EntriesOpen)
        {
            lines.Add("Entries have closed: this is the final count.");
            return string.Join("\n", lines);
        }

        lines.Add($"Expected competing entries: {o.CompetingText}");
        lines.Add($"Chance if entries closed now: {o.CurrentOddsText}");
        lines.Add($"Estimated winning chance: {o.ProjectedOddsText}");
        if (o.EntriesBasis.Length > 0)
        {
            lines.Add(o.EntriesBasis + ".");
        }
        lines.Add($"Prediction confidence: {PlotOutlook.Label(o.Confidence.Level)}");
        return string.Join("\n", lines);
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
            var needed = ImGui.GetCursorPosY() + (pad.Y * 2) + (2 * ImGuiHelpers.GlobalScale);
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
        var at = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(at, at + new Vector2(ImGui.GetContentRegionAvail().X, 0), ImGui.GetColorU32(Theme.Border), 1f);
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
        ImGuiHelpers.ScaledDummy(2f);
        // One width for the whole card: numbers, rows, callout, button and sections all share the same edges.
        var cardWidth = Math.Min(ImGui.GetContentRegionAvail().X, (DetailsWidth * ImGuiHelpers.GlobalScale) + (Widgets.CardPadding.X * 2));
        AutoCard($"##details-{key}", Theme.Surface, () =>
        {
            // Plot details card (Renomaly's approved concept, 2026-12-11). Header like the plot cards: Ward · Plot (click
            // to copy) over size, price and buyers, one tag, the watch star.
            var scale = ImGuiHelpers.GlobalScale;
            Widgets.DistrictTile(live.District);
            ImGui.SameLine();
            using (ImRaii.Group())
            {
                using (plugin.Fonts.Stat.Push())
                {
                    ImGui.TextColored(Theme.Text, $"Ward {live.Ward} · Plot {live.Plot}");
                }

                // The tag sits beside the address (Renomaly, 2026-12-11), centred on it.
                if (opportunity is not null && TagOf(opportunity) is { } tag)
                {
                    var nameMin = ImGui.GetItemRectMin();
                    var nameMax = ImGui.GetItemRectMax();
                    TagPill(tag, new Vector2(nameMax.X + (10 * scale), nameMin.Y + ((nameMax.Y - nameMin.Y - TagPillHeight()) / 2)));
                }

                var world = plugin.Configuration.WatchedWorlds.Count > 1 ? $" · {live.World}" : string.Empty;
                var district = Core.Housing.HousingInfo.Name(live.District);
                if (district.StartsWith("The ", StringComparison.Ordinal))
                {
                    district = district[4..];
                }

                ImGui.TextColored(Theme.Muted, $"{district} · {live.Size} · {Gil.Short(live.Price)}{world}");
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
                if (watched is null)
                {
                    plugin.Store.Watchlist.Add(live.World, ToPlacard(live), now);
                }
                else
                {
                    plugin.Store.Watchlist.Remove(watched.Id);
                }

                plugin.Store.Save();
            }

            ImGui.PopStyleColor(2);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(watched is null ? "Add to watchlist" : "On your watchlist. Click to stop watching.");
            }

            // Actions in one row under the header (Renomaly, 2026-12-11: Map and Travel are used most, so they must show
            // without scrolling): Simulate (primary), Map (accent while shown), Travel, Record my entry.
            ImGuiHelpers.ScaledDummy(4f);
            void Next(FontAwesomeIcon icon, string text)
            {
                ImGui.SameLine();
                if (ImGui.GetCursorPosX() + ImGuiComponents.GetIconButtonWithTextWidth(icon, text) > ImGui.GetWindowContentRegionMax().X)
                {
                    ImGui.NewLine();
                }
            }

            void Accent(bool on, Action draw)
            {
                if (on)
                {
                    ImGui.PushStyleColor(ImGuiCol.Button, Theme.Accent);
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.AccentHover);
                    ImGui.PushStyleColor(ImGuiCol.Text, Theme.OnAccent);
                }

                draw();
                if (on)
                {
                    ImGui.PopStyleColor(3);
                }
            }

            var first = true;
            if (o is { Count.EntriesOpen: true })
            {
                Accent(true, () =>
                {
                    if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.ChartLine, $"Simulate entries##sim-{key}"))
                    {
                        OpenSimulator(live, o, opportunity, market, inPanel: scope == "side:");
                    }
                });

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
            Accent(mapShown, () =>
            {
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.MapMarkedAlt, $"Map##map-{key}"))
                {
                    PlotMap.Toggle(live.District, live.Plot);
                }
            });

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(mapShown ? "Close the map." : "Open the game's map of the district with a flag on this plot.");
            }

            if (LifestreamTravel.IsAvailable)
            {
                var busy = LifestreamTravel.Travelling;
                Next(busy ? FontAwesomeIcon.Stop : FontAwesomeIcon.MapMarkerAlt, busy ? "Stop" : "Travel");
                if (ImGuiComponents.IconButtonWithText(busy ? FontAwesomeIcon.Stop : FontAwesomeIcon.MapMarkerAlt, (busy ? "Stop" : "Travel") + $"##travel-{key}"))
                {
                    if (busy)
                    {
                        LifestreamTravel.Abort();
                    }
                    else if (LifestreamTravel.GoTo(live.World, live.District, live.Ward, live.Plot))
                    {
                        Plugin.ChatGui.Print($"Travelling to {live.Label}, {live.World}{LifestreamTravel.How}.", "EstateKeeper");
                    }
                }
            }

            if (o is { Count.EntriesOpen: true })
            {
                Next(FontAwesomeIcon.Ticket, "Record my entry");
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Ticket, $"Record my entry##record-{key}"))
                {
                    detailTabs[key] = "yours";
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Count the entries you've made on this plot, so the chances use them.");
                }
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

                            ImGui.TextColored(chance is null ? Theme.Neutral : Theme.Prediction, chance is { } c ? OddsFormat.Percent(c) : "—");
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
                                    using (ImRaii.PushFont(UiBuilder.IconFont))
                                    {
                                        ImGui.TextColored(ageColour, FontAwesomeIcon.ExclamationTriangle.ToIconString());
                                    }

                                    ImGui.SameLine(0, 4 * scale);
                                }

                                ClockAge(ShortAge(age), ageColour);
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
                            CompareValue("Expected at close", o.ExpectedTotal is not null ? (o.ProjectedText, Theme.Text) : ("—", Theme.Faint),
                                "Everyone's entries when entries close. About half of lotteries finish inside this range.");
                            PredictionHelpIcon(expectedRow);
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

            DetailRule();

            // The bid graph (its own label names it, so no heading above it).
            DrawBidGraph(live, o, now);

            // A late surge still warrants a callout; a stale count is flagged beside the entry count instead.
            var surge = plugin.Store.Projection(now) is { } surgeModel ? PlotInsights.SurgeWarning(o, surgeModel.Growth, PlotTraits.Of(live)) : null;
            if (o.Count.EntriesOpen && surge is not null)
            {
                ImGuiHelpers.ScaledDummy(4f);
                AutoCard($"##insight-{key}", Theme.WithAlpha(Theme.Results, 0.10f), () =>
                {
                    using (ImRaii.PushFont(UiBuilder.IconFont))
                    {
                        ImGui.TextColored(Theme.Results, FontAwesomeIcon.ExclamationTriangle.ToIconString());
                    }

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
            var close = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddLine(close, close + new Vector2(ImGui.GetContentRegionAvail().X, 0), ImGui.GetColorU32(Theme.Border), 1f);

            // Supporting rows in the detail sections: label on the left, value on the right.
            void Row(string label, string value, Vector4 colour, string? tip = null, FontAwesomeIcon? icon = null)
            {
                ImGui.TextColored(Theme.Muted, label);
                var iconWidth = 0f;
                if (icon is { } i)
                {
                    using (ImRaii.PushFont(UiBuilder.IconFont))
                    {
                        iconWidth = ImGui.CalcTextSize(i.ToIconString()).X + spacing;
                    }
                }

                ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), startX + readable - ImGui.CalcTextSize(value).X - iconWidth));
                if (icon is { } shown)
                {
                    using (ImRaii.PushFont(UiBuilder.IconFont))
                    {
                        ImGui.TextColored(colour, shown.ToIconString());
                    }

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
            var tabs = new List<(string Id, string Label, string Tip)>();
            if (o.Count.EntriesOpen)
            {
                tabs.Add(("yours", o.Yours.Total > 0 ? $"Your entries ({o.Yours.Total})" : "Your entries",
                    o.Yours.Total == 0 ? "No entries recorded yet."
                        : o.Yours.Planned > 0 ? $"{o.Yours.Submitted} submitted, {o.Yours.Planned} planned."
                        : $"{o.Yours.Submitted} submitted."));
            }

            tabs.Add(("why", "Why this plot?", "What matters when deciding to enter."));
            tabs.Add(("bidding", "Bidding", reports == 1 ? "1 report this lottery." : $"{reports} reports this lottery."));
            tabs.Add(("reliability", "Reliability", $"{PlotOutlook.Label(o.Confidence.Level)} confidence. How far to trust these numbers."));
            tabs.Add(("advanced", "Advanced", "The model's workings."));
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
                    using (ImRaii.PushFont(UiBuilder.IconFont))
                    {
                        ImGui.TextColored(colour, icon.ToIconString());
                    }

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
                ImGui.Separator();
                ImGui.PushTextWrapPos(0);
                ImGui.TextColored(Theme.Faint, PredictionReliability.Footnote);
                ImGui.PopTextWrapPos();
            }

            // 4. Advanced model details: weighting, averaging, range calibration, supply, backtesting and confidence workings.
            if (tab == "advanced")
            {
                DrawAdvanced(o);
            }
        }, width: cardWidth);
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
        ImGui.SetNextItemWidth(width);
        if (ImGui.InputInt($"##submitted-{id}", ref submitted, 1))
        {
            store.EditAssumption(live.World, live.District, live.Ward, live.Plot, now).Submitted = Math.Clamp(submitted, 0, 40);
            changed = true;
        }

        ImGui.SameLine();
        if (assumption?.Submitted is not null)
        {
            if (ImGui.SmallButton($"Use Lottery tab ({recorded})##use-ledger-{id}"))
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
            if (ImGui.SmallButton($"Clear##clear-planned-{id}"))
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
        using (var combo = ImRaii.Combo($"##counted-{id}", Name(counted)))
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
    /// Draws a row of tabs over a thin line and returns the open tab's id, or null when none is open. Nothing is open
    /// at first; clicking the open tab closes it. Wraps onto a second row when the card is narrow.
    /// </summary>
    private string? DetailTabs(string key, IReadOnlyList<(string Id, string Label, string Tip)> tabs)
    {
        detailTabs.TryGetValue(key, out var open);
        if (open is not null && tabs.All(t => t.Id != open))
        {
            open = null;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var padX = 10 * scale;
        var height = ImGui.GetTextLineHeight() + (10 * scale);
        var draw = ImGui.GetWindowDrawList();
        var left = ImGui.GetCursorScreenPos().X;
        var right = left + ImGui.GetContentRegionAvail().X;
        var line = ImGui.GetColorU32(Theme.WithAlpha(Theme.Muted, 0.35f));
        var startX = ImGui.GetCursorPosX();
        for (var i = 0; i < tabs.Count; i++)
        {
            var (id, label, tip) = tabs[i];
            var width = ImGui.CalcTextSize(label).X + (padX * 2);
            if (i > 0)
            {
                ImGui.SameLine(0, 0);
                if (ImGui.GetCursorScreenPos().X + width > right)
                {
                    ImGui.NewLine();
                    ImGui.SetCursorPosX(startX);
                }
            }

            var at = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"##tab-{id}-{key}", new Vector2(width, height)))
            {
                open = open == id ? null : id;
            }

            var hovered = ImGui.IsItemHovered();
            var selected = open == id;
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip(selected ? tip + "\nClick to close." : tip);
            }

            var colour = selected ? Theme.Accent : hovered ? Theme.Text : Theme.Muted;
            draw.AddText(at + new Vector2(padX, 5 * scale), ImGui.GetColorU32(colour), label);
            draw.AddLine(new Vector2(at.X, at.Y + height - scale), new Vector2(at.X + width, at.Y + height - scale), line, scale);
            if (selected)
            {
                draw.AddRectFilled(new Vector2(at.X, at.Y + height - (2.5f * scale)), new Vector2(at.X + width, at.Y + height), ImGui.GetColorU32(Theme.Accent));
            }
        }

        // The thin line runs on to the card's right edge, so the row reads as one bar.
        var end = ImGui.GetItemRectMax();
        if (end.X < right)
        {
            draw.AddLine(new Vector2(end.X, end.Y - scale), new Vector2(right, end.Y - scale), line, scale);
        }

        if (open is null)
        {
            detailTabs.Remove(key);
        }
        else
        {
            detailTabs[key] = open;
            ImGuiHelpers.ScaledDummy(4f);
        }

        return open;
    }

    /// <summary>How many entry counts have been reported for this plot so far this lottery.</summary>
    private int ReportsThisLottery(LivePlot live, DateTimeOffset now)
    {
        var cycle = plugin.Store.Clock.CycleAt(now);
        var seen = plugin.Store.History.Data.Observations
            .Count(x => x.IsUsable && x.Phase == ObservedPhase.Entry && x.CycleStart == cycle.EntryStartsAt && live.IsAt(x.World, x.District, x.Ward, x.Plot));
        return Math.Max(seen, live.Entries is null ? 0 : 1);
    }

    private static Vector4 ConfidenceColour(ConfidenceLevel level) => level switch
    {
        ConfidenceLevel.High => Theme.Good,
        ConfidenceLevel.Moderate => Theme.Text,
        ConfidenceLevel.Low => Theme.Muted,
        _ => Theme.Faint,
    };

    private static string TrendMeaning(BiddingTrend trend) => trend switch
    {
        BiddingTrend.Accelerating => "Entries are coming in faster than this plot's history expects at this point in the lottery.",
        BiddingTrend.SlowerThanExpected => "Entries are coming in slower than this plot's history expects at this point in the lottery.",
        BiddingTrend.LateSurgeExpected => "Plots like this have usually drawn a large share of their entries in the last day or two.",
        BiddingTrend.Steady => "Entries are coming in about as fast as history expects.",
        _ => "Needs two recent counts a couple of hours apart this period to judge.",
    };

    /// <summary>
    /// A small ? after the projected range that opens Settings › Help &amp; About › Predictions at "Reading the numbers"
    /// (Renomaly approved, 2026-12-16). The explanation lives there only.
    /// </summary>
    private void PredictionHelpIcon(Vector2 min)
    {
        var label = ImGui.CalcTextSize("Expected at close");
        var hovered = false;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var glyph = FontAwesomeIcon.QuestionCircle.ToIconString();
            ImGui.SetWindowFontScale(0.8f);
            var size = ImGui.CalcTextSize(glyph);
            var after = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(new Vector2(min.X + label.X + (5 * ImGuiHelpers.GlobalScale), min.Y + ((label.Y - size.Y) / 2)));
            ImGui.TextColored(Theme.Faint, glyph);
            ImGui.SetWindowFontScale(1f);
            hovered = ImGui.IsItemHovered();
            ImGui.SetCursorScreenPos(after);
        }

        // The tooltip is drawn after the icon font is popped: inside it, its text came out as missing-glyph boxes.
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
