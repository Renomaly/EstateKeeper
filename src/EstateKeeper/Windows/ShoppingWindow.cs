using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace EstateKeeper.Windows;

/// <summary>
/// The shopping run's own window (Renomaly approved shopping-window-concept.png, 2026-12-13): pops out on Start with
/// Pause, Resume and Stop, the item being bought, what's next with Universalis links, and what's done. When the run
/// ends it shows the report. Closing it doesn't stop the run; "/estate shop" opens it again.
/// </summary>
internal sealed class ShoppingWindow : Window
{
    private readonly Plugin plugin;
    private string confirmedStamp = string.Empty;

    // Whether this review has said "the plan changed": its line keeps its space from then on.
    private bool keepPlanChangedLine;
    private IDisposable? style;

    // The window's width when it was last drawn, for the title.
    private float lastWidth;

    public ShoppingWindow(Plugin plugin)
        : base("EstateKeeper · Shopping run###estatekeeper-shopping", ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        Size = new Vector2(520, 560);
        SizeCondition = ImGuiCond.FirstUseEver;

        // Narrow enough to sit beside the game, wide enough that words, tiles and buttons stay whole. Dalamud scales it
        // (DalamudQA on PR 101 and PR 103: the tiles and the finished report needed 400).
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(400, 240),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        BgAlpha = 1f;
        WindowOptions.NoMenu(this);

        // Shows or hides the main window from the title bar (Renomaly, 2026-12-14), in place of a checkbox.
        TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.WindowRestore,
            IconOffset = new Vector2(-4, 1), // Leaves a clear gap before the close button (Renomaly, 2026-12-14).
            Click = _ => plugin.ToggleMainWindow(),
            ShowTooltip = () => ImGui.SetTooltip(plugin.MainWindowOpen ? "Hide the main EstateKeeper window" : "Show the main EstateKeeper window"),
        });
    }

    /// <summary>Gets or sets a value indicating whether the window shows the plan instead of the last report.</summary>
    public bool ShowPlan { get; set; }

    /// <summary>Gets or sets the past run whose report is on show ("View report" in Past runs); null shows the last run's.</summary>
    public Core.Decorating.ShoppingRunRecord? Viewing { get; set; }

    /// <summary>A run's time as the report and Past runs show it: "today 5:42 PM", "yesterday 9:15 PM", "12 Dec 8:02 PM".</summary>
    internal static string When(DateTimeOffset at, bool capital)
    {
        var local = TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local);
        var days = (TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.Local).Date - local.Date).Days;
        return days switch
        {
            0 => $"{(capital ? "Today" : "today")} {local:h:mm tt}",
            1 => $"{(capital ? "Yesterday" : "yesterday")} {local:h:mm tt}",
            _ => $"{local:d MMM h:mm tt}",
        };
    }

    public override void OnClose()
    {
        // Closing the review lets it follow the open list again. A retry or continued run waits with its own list
        // until it starts or the player plans the whole list (PR 31 live check, 2026-12-18: closing lost it).
        plugin.Planner.Unpin();
        Viewing = null;
        confirmedStamp = string.Empty;
        keepPlanChangedLine = false;
    }

    public override void PreDraw()
    {
        WindowOptions.Apply(this, plugin.Configuration, ImGuiWindowFlags.NoCollapse);
        var run = plugin.Shopping;
        var name = !run.Running && !ShowPlan && Viewing is { } viewing ? viewing.ProjectName
            : !run.Running && PlanShown(run) && plugin.ShoppingPreview is { } preview ? preview.ProjectName : run.ProjectName;
        // Automatic shopping is a beta (Renomaly, 2026-12-16): the window says so in its title.
        WindowName = FitTitle(name.Length > 0 ? $"EstateKeeper · Shopping run (Beta) · {name}" : "EstateKeeper · Shopping run (Beta)") + "###estatekeeper-shopping";
#if QA_BUILD
        Qa.QaMode.Mark(this);
#elif DEV_BUILD
        Dev.DevMode.Mark(this);
#endif
        style = Theme.Push();
    }

    // Shortens the title with "…" before the title bar's buttons, which cover the end of a long one (DalamudQA, 2026-12-23).
    private string FitTitle(string title)
    {
        var room = lastWidth - (4 * ImGui.GetFrameHeight());
#if QA_BUILD
        room -= ImGui.CalcTextSize(QA.QaIdentity.TitlePrefix).X; // added after this, by QaMode.Mark
#endif
        if (lastWidth <= 0 || ImGui.CalcTextSize(title).X <= room)
        {
            return title;
        }

        var length = title.Length;
        while (length > 1 && ImGui.CalcTextSize(title[..length].TrimEnd() + "…").X > room)
        {
            length--;
        }

        return title[..length].TrimEnd() + "…";
    }

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    public override void Draw()
    {
        lastWidth = ImGui.GetWindowWidth();
        var run = plugin.Shopping;
        var style = ImGui.GetStyle();

        if (!run.Running && run.Unresolved.Count > 0)
        {
            DrawCutOff(run);
            return;
        }

        if (run.Running)
        {
            Viewing = null;
        }
        else if (!ShowPlan && (Viewing ?? run.LastRecord) is { } record)
        {
            DrawReport(record);
            return;
        }

        if (!run.Running && PlanShown(run))
        {
            // The planner prepares the review while the main window draws it. When that window is closed, folded
            // or on another page, ask for it here, so the review never comes up empty.
            // A pinned review (opened from a list, or a retry or continued run) is prepared for its own selection,
            // whichever list the main window shows (restructure, Renomaly 2026-12-18).
            if (ShowPlan && (plugin.ShoppingPreview is null || !plugin.MainWindowOpen || !plugin.ShoppingTabPrepared || plugin.Planner.Pinned is not null))
            {
                try
                {
                    plugin.RefreshShoppingPreview();
                }
                catch (Exception ex)
                {
                    Plugin.Log.Warning(ex, "[shopping] the review could not be prepared");
                }
            }

            if (plugin.ShoppingPreview is { } preview)
            {
                DrawPlan(preview);
            }
            else
            {
                Widgets.Hint("No shopping run yet. Open a project or list in Shopping and click Review in its Plan.");
            }

            return;
        }

        // The running view (Renomaly approved estatekeeper/run-window-concept.png, 2026-12-14): headline, route line,
        // three tiles, an amber line only when something needs saying, then this stop, what's next and what's done.
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var (current, total) = run.Steps;
        var headAt = ImGui.GetCursorScreenPos();
        var headWidth = ImGui.GetContentRegionAvail().X;
        var inDoubt = run.Running && run.Unresolved.Count > 0;
        var pauseLabel = run.Paused ? "Resume" : run.PausePending ? "Pausing" : "Pause";
        var width = ImGui.CalcTextSize(pauseLabel).X + ImGui.CalcTextSize("Stop").X + (style.FramePadding.X * 4) + style.ItemSpacing.X;
        using (plugin.Fonts.Stat.Push())
        {
            // Wraps before the buttons, so a narrow window doesn't hide its end behind them (DalamudQA on PR 101).
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + headWidth - (run.Running ? width + (12 * scale) : 0));
            ImGui.TextColored(Theme.Text, inDoubt ? "Paused · needs your answer" : run.Headline);
            ImGui.PopTextWrapPos();
        }

        var afterHead = ImGui.GetCursorScreenPos();
        if (run.Running)
        {
            ImGui.SetCursorScreenPos(new Vector2(headAt.X + headWidth - width, headAt.Y));
            using (ImRaii.Disabled(run.PausePending || inDoubt))
            {
                var pause = run.Paused && !inDoubt ? Widgets.PrimaryButton(pauseLabel) : ImGui.Button(pauseLabel);
#if QA_BUILD
                Qa.TestHook.Press("run.pause", ref pause);
#endif
                if (pause)
                {
                    if (run.Paused)
                    {
                        run.Resume();
                    }
                    else
                    {
                        run.Pause();
                    }
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(inDoubt ? "Answer the question below first." : run.Paused ? "Carry on from the same item." : "Finishes the purchase in progress, then waits where you are.");
            }

            ImGui.SameLine();
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Danger))
            {
                var stop = ImGui.Button("Stop");
#if QA_BUILD
                Qa.TestHook.Press("run.stop", ref stop);
#endif
                if (stop)
                {
                    run.Stop();
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Ends the run. Everything bought so far stays bought.");
            }

            ImGui.SetCursorScreenPos(afterHead);
        }

        var status = run.Status ?? string.Empty;
        if (inDoubt)
        {
            var names = run.StopNames;
            var where = names.Count > 0 ? $" · {names[Math.Clamp(current - 1, 0, names.Count - 1)]}" : string.Empty;
            ImGui.TextColored(Theme.Results, $"Stop {current} of {total}{where}");
        }
        else if (run.Running)
        {
            var detail = status.Length > 0 ? $" · {status}" : string.Empty;
            ImGui.PushStyleColor(ImGuiCol.Text, run.Paused ? Theme.Results : Theme.Muted);
            ImGui.TextWrapped($"Stop {current} of {total}{detail}");
            ImGui.PopStyleColor();
        }
        else if (status.Length > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
            ImGui.TextWrapped(status);
            ImGui.PopStyleColor();
        }

        var results = run.Report ?? run.Results;
        var now = run.Now;
        var bought = results.Sum(r => r.Bought) + (now?.Bought ?? 0);
        var spent = run.Report is null && run.Running ? run.SpentThisRun : results.Where(r => r.Currency is null).Sum(r => r.Spent);
        var planned = run.Planned;

        // Route in one line, no hovering (Renomaly chose option B of estatekeeper/run-route-concept.png, 2026-12-14):
        // "N done", the last stop, this one and the next two, then "N more". Stops are dropped from the far end,
        // then the near end, until the row fits.
        var stops = run.StopNames;
        if (run.Running && stops.Count > 1)
        {
            ImGuiHelpers.ScaledDummy(4f);
            var at = ImGui.GetCursorScreenPos();
            var wide = ImGui.GetContentRegionAvail().X;
            var here = Math.Clamp(current - 1, 0, stops.Count - 1);
            var padX = 10 * scale;
            var gap = 6 * scale;
            var dash = 12 * scale;
            var high = ImGui.GetTextLineHeight() + (4 * scale);
            var from = Math.Max(0, here - 1);
            var to = Math.Min(stops.Count - 1, here + 2);

            List<(string Text, int Kind)> Row()
            {
                var row = new List<(string, int)>();
                if (from > 0)
                {
                    row.Add(($"{from} done", 0));
                }

                for (var i = from; i <= to; i++)
                {
                    row.Add((stops[i], i < here ? 1 : i == here ? 2 : 3));
                }

                if (to < stops.Count - 1)
                {
                    row.Add(($"{stops.Count - 1 - to} more", 4));
                }

                return row;
            }

            float Width(List<(string Text, int Kind)> row) =>
                row.Sum(c => ImGui.CalcTextSize(c.Text).X + (padX * 2)) + ((row.Count - 1) * (dash + (gap * 2)));

            var chips = Row();
            while (Width(chips) > wide && (to > here || from < here))
            {
                if (to > here)
                {
                    to--;
                }
                else
                {
                    from++;
                }

                chips = Row();
            }

            var x = at.X;
            for (var i = 0; i < chips.Count; i++)
            {
                var (text, kind) = chips[i];
                var size = ImGui.CalcTextSize(text);
                var chipWidth = size.X + (padX * 2);
                var fill = kind switch
                {
                    0 or 1 => Theme.WithAlpha(Theme.Entry, 0.14f),
                    2 => Theme.Accent,
                    _ => Theme.Surface2,
                };
                var ink = kind switch
                {
                    0 or 1 => Theme.Entry,
                    2 => Theme.OnAccent,
                    _ => Theme.Muted,
                };
                draw.AddRectFilled(new Vector2(x, at.Y), new Vector2(x + chipWidth, at.Y + high), ImGui.GetColorU32(fill), high / 2);
                var textAt = new Vector2(x + padX, at.Y + ((high - size.Y) / 2));
                draw.AddText(textAt, ImGui.GetColorU32(ink), text);
                if (kind == 2)
                {
                    draw.AddText(textAt + new Vector2(0.7f * scale, 0), ImGui.GetColorU32(ink), text);
                }

                x += chipWidth;
                if (i < chips.Count - 1)
                {
                    var mid = at.Y + (high / 2);
                    draw.AddLine(new Vector2(x + gap, mid), new Vector2(x + gap + dash, mid), ImGui.GetColorU32(Theme.Surface3), 2 * scale);
                    x += dash + (gap * 2);
                }
            }

            ImGui.Dummy(new Vector2(wide, high));
        }

        // Tiles: pieces, gil against the run's limit, free bag slots.
        ImGuiHelpers.ScaledDummy(4f);
        var free = FreeSlots();
        var left = Math.Max(0, planned.Pieces - bought);
        var gil = InventoryGil();
        {
            var at = ImGui.GetCursorScreenPos();
            var wide = ImGui.GetContentRegionAvail().X;
            var gap = 8 * scale;
            var pad = new Vector2(10 * scale, 8 * scale);
            var tile = (wide - (gap * 2)) / 3;
            float statHeight;
            using (plugin.Fonts.Stat.Push())
            {
                statHeight = ImGui.GetTextLineHeight();
            }

            var tight = run.Running && free is { } slotsFree && slotsFree < left;
            var limit = run.SpendLimit is > 0 and < long.MaxValue ? $" · limit {run.SpendLimit:N0}" : string.Empty;
            // A run that pays only in Poetics or scrips shows that currency in the money tile, not "0 of 0 gil"; a run
            // that pays in both keeps gil and names the currency underneath (DalamudQA recheck of PR 58).
            var currencyPlanned = run.PlannedCurrency;
            var currencySpent = run.CurrencySpentThisRun;
            var currencyLines = string.Join(" · ", currencyPlanned.Select(c => $"{currencySpent.GetValueOrDefault(c.Key):N0} of {c.Value:N0} {c.Key}"));
            var money = planned.Gil == 0 && currencyPlanned.Count == 1 && currencyPlanned.First() is var only
                ? ($"{currencySpent.GetValueOrDefault(only.Key):N0}", Theme.Text, $"of {only.Value:N0} {only.Key}", string.Empty, string.Empty)
                : ($"{spent:N0}", Theme.Text, $"of {planned.Gil:N0} gil", currencyPlanned.Count > 0 ? $"+ {currencyLines}" : limit.TrimStart(' ', '·').TrimStart(), string.Join(" ", new[] { gil is { } have ? $"You have {have:N0} gil." : string.Empty, limit.Length > 0 && currencyPlanned.Count > 0 ? $"Limit {run.SpendLimit:N0} gil." : string.Empty }.Where(t => t.Length > 0)));
            var tiles = new (string Figure, Vector4 Colour, string Line1, string Line2, string Hover)[]
            {
                ($"{bought} of {planned.Pieces}", Theme.Text, "pieces bought", string.Empty, string.Empty),
                money,
                (free is { } f ? $"{f} free" : "?", tight ? Theme.Danger : Theme.Text, "bag slots", run.Running && left > 0 ? $"{left} piece{(left == 1 ? string.Empty : "s")} to go" : string.Empty, "Furnishings take one slot each."),
            };
            var captionWide = tile - (pad.X * 1.5f);
            var high = (pad.Y * 2) + statHeight + (2 * scale) + tiles.Max(t => CaptionHeight(t.Line1, t.Line2, captionWide));
            for (var i = 0; i < tiles.Length; i++)
            {
                var corner = new Vector2(at.X + ((tile + gap) * i), at.Y);
                draw.AddRectFilled(corner, corner + new Vector2(tile, high), ImGui.GetColorU32(Theme.Surface2), 8 * scale);
                using (plugin.Fonts.Stat.Push())
                {
                    draw.AddText(corner + pad, ImGui.GetColorU32(tiles[i].Colour), tiles[i].Figure);
                }

                DrawCaption(draw, corner + pad + new Vector2(0, statHeight + (2 * scale)), tiles[i].Line1, tiles[i].Line2, captionWide);
                ImGui.SetCursorScreenPos(corner);
                ImGui.Dummy(new Vector2(tile, high));
                if (tiles[i].Hover.Length > 0 && ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(tiles[i].Hover);
                }
            }

            ImGui.SetCursorScreenPos(new Vector2(at.X, at.Y + high + style.ItemSpacing.Y));
        }

        // The amber line: only when something needs saying.
        var notice = run.Notice;
        if (notice is null && run.Running && free is { } room && room < left)
        {
            notice = room == 0
                ? plugin.Configuration.ShoppingUseRetainers
                    ? "Your bags are full. The run will take its purchases to your retainers before the next buy."
                    : "Your bags are full. The run will stop at the next buy."
                : plugin.Configuration.ShoppingUseRetainers
                    ? $"Only {room} free bag slot{(room == 1 ? string.Empty : "s")} for the {left} pieces left. The run will take its purchases to your retainers when the bags are full."
                    : $"Only {room} free bag slot{(room == 1 ? string.Empty : "s")} for the {left} pieces left. The run will stop when the bags are full.";
        }

        if (inDoubt)
        {
            DrawUnresolved(run, "EstateKeeper sent it but couldn't see the result. Check your bags. Nothing more is bought until you answer.");
        }
        else if (notice is not null)
        {
            var at = ImGui.GetCursorScreenPos();
            var wide = ImGui.GetContentRegionAvail().X;
            var pad = new Vector2(12 * scale, 8 * scale);
            var size = ImGui.CalcTextSize(notice, false, wide - (pad.X * 2));
            draw.AddRectFilled(at, at + new Vector2(wide, size.Y + (pad.Y * 2)), ImGui.GetColorU32(Theme.WithAlpha(Theme.Results, 0.16f)), 8 * scale);
            ImGui.SetCursorScreenPos(at + pad);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wide - (pad.X * 2));
            ImGui.TextColored(Theme.Results, notice);
            ImGui.PopTextWrapPos();
            ImGui.SetCursorScreenPos(new Vector2(at.X, at.Y + size.Y + (pad.Y * 2) + style.ItemSpacing.Y));
        }

        // One item as a card: name over a quiet line, a Universalis link on the right for items the market board sells;
        // the current one is outlined.
        void Card(string title, string under, uint itemId, string linkId, bool isCurrent, bool onMarket = true)
        {
            var at = ImGui.GetCursorScreenPos();
            var wide = ImGui.GetContentRegionAvail().X;
            var pad = new Vector2(12 * scale, 8 * scale);
            var linked = onMarket && plugin.Furniture.IsMarketable(itemId);

            // Long names and prices wrap before the link instead of running under it.
            var room = wide - (pad.X * 2) - (linked ? ImGui.CalcTextSize("Universalis").X + (12 * scale) : 0);
            var titleHigh = ImGui.CalcTextSize(title, false, room).Y;
            var high = (pad.Y * 2) + titleHigh + (2 * scale) + Math.Max(ImGui.GetTextLineHeight(), ImGui.CalcTextSize(under, false, room).Y);
            draw.AddRectFilled(at, at + new Vector2(wide, high), ImGui.GetColorU32(isCurrent ? Theme.WithAlpha(Theme.Accent, 0.14f) : Theme.Surface2), 8 * scale);
            if (isCurrent)
            {
                draw.AddRect(at, at + new Vector2(wide, high), ImGui.GetColorU32(Theme.Accent), 8 * scale);
                DrawWrapped(draw, at + pad + new Vector2(0.7f * scale, 0), Theme.Text, title, room);
            }

            DrawWrapped(draw, at + pad, Theme.Text, title, room);
            DrawWrapped(draw, at + pad + new Vector2(0, titleHigh + (2 * scale)), Theme.Muted, under, room);
            // The Universalis link opens the item's market board page, so an item only merchants sell gets none
            // (DalamudQA check of the merchant run, 2026-12-18: it read like a price source on merchant lines).
            // Nor does a line bought at a merchant or exchange (PR 36 QA: the Red Maggots exchange line had one).
            if (linked)
            {
                var link = ImGui.CalcTextSize("Universalis");
                ImGui.SetCursorScreenPos(new Vector2(at.X + wide - pad.X - link.X, at.Y + ((high - link.Y) / 2)));
                Link($"Universalis##{linkId}", itemId);
            }

            ImGui.SetCursorScreenPos(new Vector2(at.X, at.Y + high + (6 * scale)));
            ImGui.Dummy(Vector2.Zero);
        }

        // This stop.
        if (now is { } item)
        {
            Widgets.Eyebrow($"This stop · {item.Where}");
            var cheapest = run.CheapestSeen is { } seen ? $" · cheapest listing {seen:N0}" : string.Empty;
            var progress = item.Wanted > 1 ? $" · buying {Math.Min(item.Bought + 1, item.Wanted)} of {item.Wanted}" : string.Empty;
            Card($"{item.Name} ×{item.Wanted}", (item.Cap is { } cap ? $"pays up to {cap:N0}{(item.Currency is { } paidIn ? $" {paidIn}" : string.Empty)} each" : string.Empty) + progress + cheapest, item.ItemId, "now", true, !run.AtMerchant);
        }

        // Up next.
        var upcoming = run.Upcoming;
        var marketIds = run.MarketItemIds;
        if (upcoming.Count > 0)
        {
            Widgets.Eyebrow("Up next");
            foreach (var next in upcoming.Take(12))
            {
                Card($"{next.Name} ×{next.Quantity}", $"{next.Where} · pays up to {next.Cap:N0}{(next.Currency is { } paidIn ? $" {paidIn}" : string.Empty)}", next.ItemId, $"next-{next.ItemId}-{next.Where}", false, marketIds.Contains(next.ItemId));
            }

            if (upcoming.Count > 12)
            {
                ImGui.TextColored(Theme.Faint, $"and {upcoming.Count - 12} more");
            }
        }

        // Done.
        if (results.Count > 0)
        {
            Widgets.Eyebrow(run.Running ? $"Done · {spent:N0} gil" : $"Report · bought {results.Sum(r => r.Bought)} of {results.Sum(r => r.Wanted)} · {spent:N0} gil");
            using var table = ImRaii.Table("##shop-done", 3, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH);
            if (table)
            {
                ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 1.6f);
                ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 0.8f);
                ImGui.TableSetupColumn("Spent", ImGuiTableColumnFlags.WidthFixed, SpentWidth(results.Select(r => r.Currency)));
                foreach (var line in results.Reverse())
                {
                    var ok = line.Bought >= line.Wanted;
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();

                    // The font has no tick glyph, so it's drawn.
                    var mark = ImGui.GetCursorScreenPos();
                    var em = ImGui.GetTextLineHeight();
                    if (ok)
                    {
                        var colour = ImGui.GetColorU32(Theme.Entry);
                        draw.AddLine(mark + new Vector2(em * 0.10f, em * 0.55f), mark + new Vector2(em * 0.35f, em * 0.80f), colour, 1.6f * scale);
                        draw.AddLine(mark + new Vector2(em * 0.35f, em * 0.80f), mark + new Vector2(em * 0.80f, em * 0.25f), colour, 1.6f * scale);
                    }
                    else
                    {
                        draw.AddCircleFilled(mark + new Vector2(em * 0.45f, em * 0.5f), em * 0.2f, ImGui.GetColorU32(Theme.Results));
                    }

                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + em + (2 * scale));
                    ImGui.TextWrapped($"{line.Name} ×{line.Wanted}");
                    if (!ok)
                    {
                        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Results);
                        ImGui.TextWrapped($"{line.Bought} of {line.Wanted} · {line.Problem}");
                        ImGui.PopStyleColor();
                    }

                    ImGui.TableNextColumn();
                    MutedWrapped(line.Where);
                    ImGui.TableNextColumn();
                    var figure = line.Spent > 0 ? $"{line.Spent:N0}{(line.Currency is { } paidIn ? $" {paidIn}" : string.Empty)}" : "-";
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(figure).X));
                    ImGui.TextUnformatted(figure);
                }
            }
        }
    }

    /// <summary>
    /// A run's report (plan Phase 6; Renomaly approved estatekeeper/run-report-concept.png "Build both as shown",
    /// 2026-12-15): headline, three tiles, the list's progress, where the run went, what it didn't buy with
    /// "Retry remaining", then what it bought. Drawn from the saved record, so a past run reads the same.
    /// </summary>
    private void DrawReport(Core.Decorating.ShoppingRunRecord record)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var draw = ImGui.GetWindowDrawList();
        var line = ImGui.GetTextLineHeight();
        var missing = record.Unresolved();
        var missed = missing.Sum(m => m.Quantity);

        // "Collect now" buys nothing: its report is about the retainers (Renomaly, 2026-12-15).
        var collectOnly = record.Lines.Count == 0 && record.Collected.Count > 0;
        // A run of several lists can be picked up while any of them is left (restructure phase 5); it reopens on the first left.
        var projectExists = Core.Decorating.ShoppingSources.Reopen(record, plugin.Store.Data.DecorProjects) is not null;

        // Headline, with Back to planner on its right.
        var headAt = ImGui.GetCursorScreenPos();
        var headWidth = ImGui.GetContentRegionAvail().X;
        var headline = record.CutOff ? "Run interrupted"
            : collectOnly ? (record.StoppedBecause is not null ? "Collecting stopped" : "Collecting finished")
            : record.StoppedBecause is not null ? "Run stopped" : "Run finished";
        float headlineWide;
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, headline);
            headlineWide = ImGui.CalcTextSize(headline).X;
        }

        // "Continue run" (Renomaly approved estatekeeper/continue-run-concept.png, 2026-12-15): only on an
        // interrupted run with pieces still to buy, no purchase in doubt, and not continued already.
        var inDoubt = plugin.Store.Data.ActiveRun is { Blocked: true };
        var canContinue = Features.AutomaticShopping && record.CutOff && missed > 0 && !inDoubt && record.ContinuedAt is null && projectExists && missing.Any(m => m.ItemId != 0);

        var about = new[] { record.Strategy, record.Scope, Core.Decorating.ShoppingHistory.Took(record.Elapsed), When(record.Ended, capital: false) };
        MutedWrapped(string.Join(" · ", about.Where(a => a.Length > 0)));

        // A continued run keeps what was first agreed to and what the runs before it spent (Renomaly, 2026-12-15).
        if (record.OriginalLimit > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
            ImGui.TextWrapped($"Continued run · first limit {record.FirstLimit:N0} gil · {record.SpentBefore:N0} spent before this run · {record.SpentInAll:N0} in all"
                + (record.LimitRaised ? $" · limit raised by you to {record.Limit:N0} for this run" : string.Empty));
            ImGui.PopStyleColor();
        }

        // Why it was interrupted, when that is known (Renomaly, 2026-12-15).
        if (record.CutOff)
        {
            var why = record.StoppedBecause is { Length: > 0 } reason && !reason.Contains("cut off", StringComparison.OrdinalIgnoreCase)
                ? reason
                : Core.Decorating.ShoppingHistory.UnknownInterruption;
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Results);
            ImGui.TextWrapped(why == Core.Decorating.ShoppingHistory.UnknownInterruption
                ? "The reason wasn't recorded, which usually means a crash or a lost connection."
                : $"Interrupted because {why}.");
            ImGui.PopStyleColor();
            if (record.ContinuedAt is { } continuedAt)
            {
                ImGui.TextColored(Theme.Muted, $"Continued {When(continuedAt, capital: false)}.");
            }
        }

        var afterHead = ImGui.GetCursorScreenPos();
        var backWidth = ImGui.CalcTextSize("Back to planner").X + (style.FramePadding.X * 2);
        var continueWidth = canContinue ? ImGui.CalcTextSize("Continue run").X + (style.FramePadding.X * 2) + style.ItemSpacing.X : 0;
        if (headlineWide + (12 * scale) + backWidth + continueWidth > headWidth)
        {
            // A narrow window: the buttons go on a row of their own under the headline.
            ImGui.SetCursorScreenPos(afterHead);
            ImGui.Dummy(Vector2.Zero);
            Widgets.SameLineRight(backWidth + continueWidth);
            afterHead.Y += ImGui.GetFrameHeight() + style.ItemSpacing.Y;
        }
        else
        {
            ImGui.SetCursorScreenPos(new Vector2(headAt.X + headWidth - backWidth - continueWidth, headAt.Y + (2 * scale)));
        }

        if (canContinue)
        {
            var carryOn = Widgets.PrimaryButton("Continue run");
#if QA_BUILD
            Qa.TestHook.Press("run.continue", ref carryOn);
#endif
            if (carryOn)
            {
                var open = plugin.ReopenRun(record);
                plugin.Planner.Continue(record, open?.ProjectId);
                Viewing = null;
                plugin.ShowShoppingPlan();
            }

            ImGui.SameLine();
        }

        var back = ImGui.Button("Back to planner");
#if QA_BUILD
        Qa.TestHook.Press("run.back", ref back);
#endif
        if (back)
        {
            IsOpen = false;
            Viewing = null;
            if (projectExists)
            {
                plugin.ReopenRun(record);
            }
            else
            {
                plugin.ShowMainWindow();
            }
        }

        ImGui.SetCursorScreenPos(afterHead);
        ImGuiHelpers.ScaledDummy(4f);

        // Tiles: pieces, gil against the estimate and limit, the saving against the home world.
        {
            var at = ImGui.GetCursorScreenPos();
            var wide = ImGui.GetContentRegionAvail().X;
            var gap = 8 * scale;
            var pad = new Vector2(10 * scale, 8 * scale);
            var tile = (wide - (gap * 2)) / 3;
            float statHeight;
            using (plugin.Fonts.Stat.Push())
            {
                statHeight = ImGui.GetTextLineHeight();
            }

            // A currency name too long for the tile is shortened ("Orange G. Scrips"): DalamudQA saw "Orange Gatherers"
            // with "Scrips" cut off at the default window width (2026-12-19).
            string TileName(string name) => ImGui.CalcTextSize(name).X <= tile - (pad.X * 1.5f)
                ? name
                : name.Replace("Gatherers' ", "G. ", StringComparison.Ordinal).Replace("Crafters' ", "C. ", StringComparison.Ordinal);
            var wanted = record.Wanted;
            var saving = record.Savings;
            // An exchange-only run spent no gil: the tile says what it spent in its currency instead (DalamudQA live
            // check of PR 25, 2026-12-18); with gil too, the currency goes under the gil.
            var currencySpent = CurrencySpent(record);
            var spentTile = record.Spent == 0 && currencySpent.Count > 0
                ? ($"{currencySpent[0].Spent:N0}", Theme.Text, TileName(currencySpent[0].Currency), string.Join(" · ", currencySpent.Skip(1).Select(c => $"{c.Spent:N0} {c.Currency}").Prepend("spent")))
                : ($"{record.Spent:N0}", Theme.Text, record.Estimate > 0 ? $"of {record.Estimate:N0} est." : "gil spent",
                    currencySpent.Count > 0 ? string.Join(" · ", currencySpent.Select(c => $"+ {c.Spent:N0} {c.Currency}"))
                    : record.Limit is > 0 and < long.MaxValue ? $"limit {record.Limit:N0}" : string.Empty);
            var tiles = new (string Figure, Vector4 Colour, string Line1, string Line2)[]
            {
                // An interrupted run shows what it bought against what it planned, once the plan is known (Renomaly, 2026-12-15).
                ((record.CutOff && record.PlannedPieces.Count == 0) || wanted <= 0 ? $"{record.Bought}" : $"{record.Bought} of {wanted}", Theme.Text, "pieces bought", string.Empty),
                spentTile,
                // The third tile is what is left of the run's limit (Renomaly, 2026-12-15); the saving, when it can be
                // said, sits under it. Both name gil, so a currency run's report doesn't read "1 / budget remaining"
                // (DalamudQA on PR 61).
                record.Limit is > 0 and < long.MaxValue
                    ? ($"{record.LimitLeft:N0}", Theme.Text, "gil left of budget", saving is > 0 and var kept ? $"saved {kept:N0} gil" : string.Empty)
                    : saving is { } saved
                        ? ($"{saved:N0}", Theme.Entry, "saved against", "home world")
                        : record.Spent == 0 && (currencySpent.Count > 0 || (record.Lines.Count > 0 && record.Lines.All(l => l.Currency is not null)))
                            ? ("0", Theme.Muted, "gil spent", "exchange only") // PR 36 QA: "not enough price data" read oddly here.
                            : ("-", Theme.Muted, "Not enough", "price data"),
            };
            if (collectOnly)
            {
                var planned = record.Collected.Sum(c => c.Wanted);
                var got = record.Collected.Sum(c => c.Bought);
                var holders = record.Collected.Select(c => c.Where).Distinct().Count();
                tiles =
                [
                    ($"{got} of {planned}", Theme.Text, "pieces collected", string.Empty),
                    ($"{planned - got}", planned > got ? Theme.Results : Theme.Muted, "not collected", string.Empty),
                    ($"{holders}", Theme.Text, holders == 1 ? "retainer" : "retainers", string.Empty),
                ];
            }

            var captionWide = tile - (pad.X * 1.5f);
            var high = (pad.Y * 2) + statHeight + (2 * scale) + tiles.Max(t => CaptionHeight(t.Line1, t.Line2, captionWide));
            for (var i = 0; i < tiles.Length; i++)
            {
                var corner = new Vector2(at.X + ((tile + gap) * i), at.Y);
                draw.AddRectFilled(corner, corner + new Vector2(tile, high), ImGui.GetColorU32(Theme.Surface2), 8 * scale);
                draw.PushClipRect(corner, corner + new Vector2(tile - (pad.X / 2), high), true);
                using (plugin.Fonts.Stat.Push())
                {
                    draw.AddText(corner + pad, ImGui.GetColorU32(tiles[i].Colour), tiles[i].Figure);
                }

                DrawCaption(draw, corner + pad + new Vector2(0, statHeight + (2 * scale)), tiles[i].Line1, tiles[i].Line2, captionWide);
                draw.PopClipRect();
            }

            ImGui.Dummy(new Vector2(wide, high));
        }

        // The list's progress: what was owned before in the accent colour, what this run added in green.
        void Progress(string title, int haveBefore, int haveAfter, int needed)
        {
            var at = ImGui.GetCursorScreenPos();
            var wide = ImGui.GetContentRegionAvail().X;
            var pad = new Vector2(12 * scale, 10 * scale);
            var bar = 5 * scale;
            var high = (pad.Y * 2) + line + (8 * scale) + bar;
            draw.AddRectFilled(at, at + new Vector2(wide, high), ImGui.GetColorU32(Theme.Surface2), 8 * scale);
            var before = $"{haveBefore:N0} owned before · ";
            var now = $"{haveAfter:N0} of {needed:N0}";
            const string Tail = " now";

            // A long list name gives way to the figures: shortened with "…", and in a narrow window the
            // "owned before" part goes, so the two never run into each other (DalamudQA on PR 43).
            var room = wide - (pad.X * 2) - ImGui.CalcTextSize(before + now + Tail).X - (12 * scale);
            if (room < ImGui.CalcTextSize(title).X && room < 90 * scale)
            {
                before = string.Empty;
                room = wide - (pad.X * 2) - ImGui.CalcTextSize(now + Tail).X - (12 * scale);
            }

            var shown = title;
            while (shown.Length > 1 && ImGui.CalcTextSize(shown).X > room)
            {
                shown = shown[..^2].TrimEnd() + "…";
            }

            draw.AddText(at + pad, ImGui.GetColorU32(Theme.Text), shown);
            var x = at.X + wide - pad.X - ImGui.CalcTextSize(before + now + Tail).X - (0.7f * scale);
            draw.AddText(new Vector2(x, at.Y + pad.Y), ImGui.GetColorU32(Theme.Muted), before);
            x += ImGui.CalcTextSize(before).X;
            draw.AddText(new Vector2(x, at.Y + pad.Y), ImGui.GetColorU32(Theme.Text), now);
            draw.AddText(new Vector2(x + (0.7f * scale), at.Y + pad.Y), ImGui.GetColorU32(Theme.Text), now);
            x += ImGui.CalcTextSize(now).X + (0.7f * scale);
            draw.AddText(new Vector2(x, at.Y + pad.Y), ImGui.GetColorU32(Theme.Muted), Tail);
            var barAt = new Vector2(at.X + pad.X, at.Y + pad.Y + line + (8 * scale));
            var barWide = wide - (pad.X * 2);
            var beforeWide = barWide * Math.Clamp(haveBefore / (float)needed, 0f, 1f);
            var afterWide = barWide * Math.Clamp(haveAfter / (float)needed, 0f, 1f);
            draw.AddRectFilled(barAt, barAt + new Vector2(barWide, bar), ImGui.GetColorU32(Theme.Surface3), bar / 2);
            if (afterWide > beforeWide)
            {
                draw.AddRectFilled(barAt, barAt + new Vector2(afterWide, bar), ImGui.GetColorU32(Theme.Entry), bar / 2);
            }

            if (beforeWide > 0)
            {
                draw.AddRectFilled(barAt, barAt + new Vector2(beforeWide, bar), ImGui.GetColorU32(Theme.Accent), bar / 2);
            }

            ImGui.Dummy(new Vector2(wide, high));
        }

        if (collectOnly)
        {
            // Pieces with a retainer already count as owned, so the bar never moves here (Renomaly, 2026-12-15).
        }
        else if (record.Projects.Count > 1)
        {
            // A run of several lists shows each one's progress (plan Phase 7).
            foreach (var part in record.Projects.Where(p => p.Needed > 0))
            {
                Progress(part.Name, part.HaveBefore, part.HaveAfter, part.Needed);
            }
        }
        else if (record.Needed > 0)
        {
            Progress(record.ProjectName, record.HaveBefore, record.HaveAfter, record.Needed);
        }

        // What the bar's colours mean, written out rather than behind a hover (Renomaly, 2026-12-15).
        if (!collectOnly && (record.Projects.Count > 1 ? record.Projects.Any(p => p.Needed > 0) : record.Needed > 0))
        {
            var at = ImGui.GetCursorScreenPos();
            var wide = ImGui.GetContentRegionAvail().X;
            var box = line * 0.55f;
            var x = at.X + (2 * scale);
            var y = at.Y;
            foreach (var (colour, text) in new[] { (Theme.Accent, "owned before"), (Theme.Entry, "added by this run"), (Theme.Surface3, "still needed") })
            {
                // Wraps like the chips below when the window is too narrow for one row.
                if (x > at.X + (2 * scale) && x + box + (5 * scale) + ImGui.CalcTextSize(text).X > at.X + wide)
                {
                    x = at.X + (2 * scale);
                    y += line + (2 * scale);
                }

                var top = y + ((line - box) / 2);
                draw.AddRectFilled(new Vector2(x, top), new Vector2(x + box, top + box), ImGui.GetColorU32(colour), 2 * scale);
                x += box + (5 * scale);
                draw.AddText(new Vector2(x, y), ImGui.GetColorU32(Theme.Faint), text);
                x += ImGui.CalcTextSize(text).X + (12 * scale);
            }

            ImGui.Dummy(new Vector2(wide, y + line - at.Y));
        }

        // Visited: the stops in the order the run reached them, as chips that wrap.
        var visited = new List<string>();
        // A line only says where the run meant to buy; unless something was bought there, it isn't proof of a visit (DalamudQA finding F6).
        foreach (var place in record.Lines.Where(l => l.Bought > 0).Select(l => l.Where).Concat(record.Worlds))
        {
            if (place.Length > 0 && !visited.Contains(place, StringComparer.OrdinalIgnoreCase))
            {
                visited.Add(place);
            }
        }

        if (record.ReturnedHome)
        {
            visited.Add("Home");
        }

        if (visited.Count > 0)
        {
            Widgets.Eyebrow("Visited");
            var at = ImGui.GetCursorScreenPos();
            var wide = ImGui.GetContentRegionAvail().X;
            var padX = 10 * scale;
            var high = line + (6 * scale);
            var gap = 6 * scale;
            var x = at.X;
            var y = at.Y;
            foreach (var place in visited)
            {
                var chip = ImGui.CalcTextSize(place).X + (padX * 2);
                if (x > at.X && x + chip > at.X + wide)
                {
                    x = at.X;
                    y += high + gap;
                }

                draw.AddRectFilled(new Vector2(x, y), new Vector2(x + chip, y + high), ImGui.GetColorU32(Theme.Surface2), high / 2);
                draw.AddText(new Vector2(x + padX, y + (3 * scale)), ImGui.GetColorU32(Theme.Muted), place);
                x += chip + gap;
            }

            ImGui.Dummy(new Vector2(wide, y + high - at.Y));
        }

        // Collected from retainers, before the buying.
        if (record.Collected.Count > 0)
        {
            var got = record.Collected.Sum(c => c.Bought);
            var planned = record.Collected.Sum(c => c.Wanted);
            Widgets.Eyebrow($"Collected · {got} of {planned} piece{(planned == 1 ? string.Empty : "s")}");
            var whereWide = record.Collected.Select(c => ImGui.CalcTextSize(c.Where).X).DefaultIfEmpty(0).Max();
            var beside = PlaceFitsBeside(whereWide, record.Collected.Select(c => $"{c.Name} {c.Bought} of {c.Wanted}"));
            using var table = ImRaii.Table("##report-collected", beside ? 2 : 1, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH);
            if (table)
            {
                ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
                if (beside)
                {
                    ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthFixed, whereWide);
                }

                foreach (var piece in record.Collected)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    if (piece.Bought >= piece.Wanted)
                    {
                        var mark = ImGui.GetCursorScreenPos();
                        var colour = ImGui.GetColorU32(Theme.Entry);
                        draw.AddLine(mark + new Vector2(line * 0.10f, line * 0.55f), mark + new Vector2(line * 0.35f, line * 0.80f), colour, 1.6f * scale);
                        draw.AddLine(mark + new Vector2(line * 0.35f, line * 0.80f), mark + new Vector2(line * 0.80f, line * 0.25f), colour, 1.6f * scale);
                        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + line + (2 * scale));
                        ImGui.TextWrapped($"{piece.Name} ×{piece.Bought}");
                        if (!beside)
                        {
                            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + line + (2 * scale));
                            MutedWrapped(piece.Where);
                        }
                    }
                    else
                    {
                        NameAndCount(piece.Name, $"{piece.Bought} of {piece.Wanted}");
                        if (!beside)
                        {
                            MutedWrapped(piece.Where);
                        }

                        if (piece.Reason is { Length: > 0 } reason)
                        {
                            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Results);
                            ImGui.TextWrapped(char.ToUpperInvariant(reason[0]) + reason[1..]);
                            ImGui.PopStyleColor();
                            ImGuiHelpers.ScaledDummy(3f);
                        }
                    }

                    if (beside)
                    {
                        ImGui.TableNextColumn();
                        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(piece.Where).X));
                        ImGui.TextColored(Theme.Muted, piece.Where);
                    }
                }
            }
        }

        // Not bought, with Retry remaining on the right.
        if (missed > 0)
        {
            ImGuiHelpers.ScaledDummy(4f);
            var at = ImGui.GetCursorScreenPos();
            var wide = ImGui.GetContentRegionAvail().X;
            var retryWidth = ImGui.CalcTextSize("Retry remaining").X + (style.FramePadding.X * 2);
            var rowHigh = ImGui.GetFrameHeight();
            draw.AddText(new Vector2(at.X, at.Y + ((rowHigh - line) / 2)), ImGui.GetColorU32(Theme.Faint), $"{(record.CutOff ? "STILL TO BUY" : "NOT BOUGHT")} · {missed} PIECE{(missed == 1 ? string.Empty : "S")}");
            ImGui.SetCursorScreenPos(new Vector2(at.X + wide - retryWidth, at.Y));
            var canRetry = projectExists && missing.Any(m => m.ItemId != 0);
            if (record.CutOff || !Features.AutomaticShopping)
            {
                // An interrupted run is carried on with "Continue run" at the top. With automatic shopping (beta) off
                // there is neither: retrying is an automatic run.
                ImGui.Dummy(new Vector2(retryWidth, rowHigh));
            }
            else
            {
                using (ImRaii.Disabled(!canRetry))
                {
                    var retry = Widgets.PrimaryButton("Retry remaining");
#if QA_BUILD
                    Qa.TestHook.Press("run.retry", ref retry);
#endif
                    if (retry)
                    {
                        var open = plugin.ReopenRun(record);
                        plugin.Planner.Retry(open?.ProjectId, missing.Select(m => m.ItemId));
                        Viewing = null;
                        plugin.ShowShoppingPlan();
                    }
                }

                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                {
                    Widgets.Tooltip(canRetry
                        ? "Opens the review for just these pieces, with fresh prices."
                        : "This run's project no longer exists.");
                }
            }

            string WhereOf(Core.Decorating.RunRecordLine l) => !record.CutOff || l.Bought > 0 || l.Where.Length == 0 ? l.Where
                : l.Where.Split(", ").All(w => plugin.Worlds.DataCenterOf(w) is { Length: > 0 }) ? $"was planned on {l.Where}"
                : $"was planned at {l.Where}";

            // The reason under a name can be long, so the world takes only the room it needs, and goes on a line of its
            // own when that would squeeze the names or reasons (DalamudQA on PR 103).
            var whereWide = record.Lines.Where(l => l.Bought < l.Wanted).Select(l => ImGui.CalcTextSize(WhereOf(l)).X).DefaultIfEmpty(0).Max();
            var beside = PlaceFitsBeside(whereWide, missing.Select(m => $"{m.Name} {(record.CutOff ? "bought " : string.Empty)}{m.Quantity} of {m.Quantity}"));
            using var table = ImRaii.Table("##report-missed", beside ? 2 : 1, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH);
            if (table)
            {
                ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
                if (beside)
                {
                    ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthFixed, whereWide);
                }

                foreach (var item in missing)
                {
                    var lines = record.Lines.Where(l => item.ItemId != 0 ? l.ItemId == item.ItemId : l.ItemId == 0 && l.Name == item.Name).ToList();
                    var wanted = lines.Sum(l => l.Bought) + item.Quantity;
                    var last = lines.LastOrDefault(l => l.Bought < l.Wanted) ?? lines[^1];
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    NameAndCount(
                        record.CutOff ? $"{item.Name} ×{item.Quantity}" : item.Name,
                        !record.CutOff ? $"{wanted - item.Quantity} of {wanted}" : wanted > item.Quantity ? $"bought {wanted - item.Quantity} of {wanted}" : string.Empty);
                    if (!beside && WhereOf(last).Length > 0)
                    {
                        MutedWrapped(WhereOf(last));
                    }

                    if (last.Reason is { Length: > 0 } reason)
                    {
                        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Results);
                        ImGui.TextWrapped(reason);
                        ImGui.PopStyleColor();

                        // Keeps the reason off the divider, so it doesn't read as the next item's (DalamudQA on PR 105).
                        ImGuiHelpers.ScaledDummy(3f);
                    }

                    if (beside)
                    {
                        ImGui.TableNextColumn();
                        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(WhereOf(last)).X));
                        ImGui.TextColored(Theme.Muted, WhereOf(last));
                    }
                }
            }
        }

        // Bought.
        var boughtLines = record.Lines.Where(l => l.Bought > 0).ToList();
        if (boughtLines.Count > 0)
        {
            var pieces = boughtLines.Sum(l => l.Bought);
            Widgets.Eyebrow($"Bought · {pieces} piece{(pieces == 1 ? string.Empty : "s")} · {record.Spent:N0} gil{string.Concat(CurrencySpent(record).Select(c => $" · {c.Spent:N0} {c.Currency}"))}");
            using var table = ImRaii.Table("##report-bought", 2, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH);
            if (table)
            {
                // Where sits under the item: side by side both wrapped over three lines at the default width (PR 37 QA).
                ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Spent", ImGuiTableColumnFlags.WidthFixed, SpentWidth(boughtLines.Select(l => l.Currency)));
                foreach (var bought in boughtLines)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    var mark = ImGui.GetCursorScreenPos();
                    var colour = ImGui.GetColorU32(Theme.Entry);
                    draw.AddLine(mark + new Vector2(line * 0.10f, line * 0.55f), mark + new Vector2(line * 0.35f, line * 0.80f), colour, 1.6f * scale);
                    draw.AddLine(mark + new Vector2(line * 0.35f, line * 0.80f), mark + new Vector2(line * 0.80f, line * 0.25f), colour, 1.6f * scale);
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + line + (2 * scale));
                    ImGui.TextWrapped($"{bought.Name} ×{bought.Bought}");
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + line + (2 * scale));
                    ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
                    ImGui.TextWrapped(bought.Where);
                    ImGui.PopStyleColor();
                    ImGui.TableNextColumn();
                    var figure = bought.Spent > 0 ? $"{bought.Spent:N0}{(bought.Currency is { } paidIn ? $" {paidIn}" : string.Empty)}" : "-";
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(figure).X));
                    ImGui.TextUnformatted(figure);
                }
            }
        }

        if (record.HandedToRetainers > 0)
        {
            ImGui.TextColored(Theme.Muted, $"{record.HandedToRetainers} of these pieces {(record.HandedToRetainers == 1 ? "is" : "are")} with your retainers.");
        }

        // Automatic shopping is a beta: a report anyone can paste into #bug-reports (Renomaly, 2026-12-16).
        ImGuiHelpers.ScaledDummy(6f);
        if (ImGui.SmallButton("Copy details for a bug report"))
        {
            ImGui.SetClipboardText(BugReport(record));
            copiedAt = Environment.TickCount64;
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Copies what this run did and why it stopped, with your shopping settings and EstateKeeper's version, to paste into #bug-reports on the EstateKeeper Discord. Character, retainer and list names are left out.");
        }

        if (Environment.TickCount64 - copiedAt < 3_000)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.Muted, "Copied");
        }
    }

    private long copiedAt;

    // A tile's two captions, each wrapped to the tile; never shorter than two lines, so tiles keep their usual height.
    private static float CaptionHeight(string line1, string line2, float wide) =>
        Math.Max(
            ImGui.GetTextLineHeight() * 2,
            ImGui.CalcTextSize(line1, false, wide).Y + (line2.Length > 0 ? ImGui.CalcTextSize(line2, false, wide).Y : 0));

    private static void DrawCaption(ImDrawListPtr draw, Vector2 at, string line1, string line2, float wide)
    {
        DrawWrapped(draw, at, Theme.Muted, line1, wide);
        DrawWrapped(draw, at + new Vector2(0, ImGui.CalcTextSize(line1, false, wide).Y), Theme.Muted, line2, wide);
    }

    private static void DrawWrapped(ImDrawListPtr draw, Vector2 at, Vector4 colour, string text, float wide)
    {
        if (text.Length > 0)
        {
            draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), at, ImGui.GetColorU32(colour), text, wide);
        }
    }

    private static void MutedWrapped(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    // Whether a report row has room for its place on the right: the widest name fits whole, and a reason under it isn't
    // wrapped into a thin column.
    private static bool PlaceFitsBeside(float placeWide, IEnumerable<string> names) =>
        ImGui.GetContentRegionAvail().X - placeWide - (ImGui.GetStyle().CellPadding.X * 4)
            >= names.Select(n => ImGui.CalcTextSize(n).X).Append(240 * ImGuiHelpers.GlobalScale).Max();

    // A name with its muted count after it, or under it when the row is too narrow for both.
    private static void NameAndCount(string name, string count)
    {
        var gap = ImGui.CalcTextSize(" ").X;
        var fits = ImGui.CalcTextSize(name).X + gap + ImGui.CalcTextSize(count).X <= ImGui.GetContentRegionAvail().X;
        ImGui.TextWrapped(name);
        if (count.Length > 0)
        {
            if (fits)
            {
                ImGui.SameLine(0, gap);
            }

            ImGui.TextColored(Theme.Muted, count);
        }
    }

    private string BugReport(Core.Decorating.ShoppingRunRecord record)
    {
        var config = plugin.Configuration;
        string[] strategies = ["Maximum Savings", "Balanced", "Fastest"];
        string[] fallbacks = ["keep planned ceiling", "limited increase", "any price within limit"];
        var context = new Core.Decorating.RunBugContext(
            typeof(ShoppingWindow).Assembly.GetName().Version?.ToString() ?? "unknown",
            Features.TestingBuild,
            Features.AutomaticShopping,
            LifestreamTravel.IsAvailable,
            NavmeshWalker.IsAvailable,
            [
                ("pay up to", $"{config.ShoppingPriceCap}%"),
                ("listing gone", config.ShoppingFallbackRule == 1 ? $"{fallbacks[1]} {config.ShoppingFallbackPercent}%" : fallbacks[Math.Clamp(config.ShoppingFallbackRule, 0, 2)]),
                ("price age", $"{config.PriceHistoricalHours:0} h"),
                ("keep", $"{config.ShoppingMinGil:N0} gil"),
                ("extra pieces", config.ShoppingMaxExcess.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("default strategy", strategies[Math.Clamp(config.ShoppingStrategy, 0, 2)]),
                ("return home", config.ShoppingReturnHome ? "on" : "off"),
                ("retainers first", config.ShoppingCollectFromRetainers ? "on" : "off"),
                ("hand to retainers", config.ShoppingUseRetainers ? "on" : "off"),
                ("excluded worlds", config.ShoppingExcludedWorlds.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ],
            plugin.Shopping.LastFailure);
        return Core.Decorating.RunBugReport.Build(record, context);
    }

    /// <summary>
    /// A run that ended with a purchase in doubt, after a crash, a reload or Stop (Renomaly approved
    /// estatekeeper/run-doubt-concept.png with "Bought / Not bought", 2026-12-14): the question first, then what the
    /// run is known to have bought.
    /// </summary>
    // The Spent column: room for gil, or for "1,500 Purple Crafters' Scrips" when a line was paid at an exchange.
    // What a run spent in each exchange currency, largest first.
    private static List<(string Currency, long Spent)> CurrencySpent(Core.Decorating.ShoppingRunRecord record) =>
        [.. record.Lines.Where(l => l.Currency is not null && l.Spent > 0).GroupBy(l => l.Currency!).Select(g => (g.Key, g.Sum(l => l.Spent))).OrderByDescending(c => c.Item2)];

    // Wide enough for a gil figure and for the currencies actually shown, so a short one like Poetics leaves the item
    // and place their room (DalamudQA live check of PR 25: the bought line was cut off).
    private static float SpentWidth(IEnumerable<string?> currencies) =>
        currencies.OfType<string>().Distinct().Select(c => ImGui.CalcTextSize($"0,000 {c}").X).Append(ImGui.CalcTextSize("00,000,000").X).Max();

    private void DrawCutOff(ShoppingRun run)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var done = run.Ledger?.Entries.Where(e => e.State == EstateKeeper.Core.Decorating.PurchaseState.Confirmed).ToList() ?? [];
        var pieces = done.Sum(e => e.Got);
        var spent = done.Where(e => e.Currency == 0).Sum(e => e.Paid);
        using (plugin.Fonts.Stat.Push())
        {
            ImGui.TextColored(Theme.Text, "Your last run was interrupted");
        }

        MutedWrapped($"{pieces} piece{(pieces == 1 ? string.Empty : "s")} bought · {spent:N0} gil spent");
        ImGuiHelpers.ScaledDummy(4f);
        DrawUnresolved(run, "The run was interrupted while it was being made. Check your bags. A new run can't start until you answer.");
        if (done.Count == 0)
        {
            return;
        }

        Widgets.Eyebrow($"Done · {spent:N0} gil");
        using var table = ImRaii.Table("##shop-cutoff-done", 3, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH);
        if (!table)
        {
            return;
        }

        var draw = ImGui.GetWindowDrawList();
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 1.6f);
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 0.8f);
        ImGui.TableSetupColumn("Spent", ImGuiTableColumnFlags.WidthFixed, SpentWidth(done.Select(e => e.CurrencyName)));
        foreach (var line in done.AsEnumerable().Reverse())
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var mark = ImGui.GetCursorScreenPos();
            var em = ImGui.GetTextLineHeight();
            var colour = ImGui.GetColorU32(Theme.Entry);
            draw.AddLine(mark + new Vector2(em * 0.10f, em * 0.55f), mark + new Vector2(em * 0.35f, em * 0.80f), colour, 1.6f * scale);
            draw.AddLine(mark + new Vector2(em * 0.35f, em * 0.80f), mark + new Vector2(em * 0.80f, em * 0.25f), colour, 1.6f * scale);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + em + (2 * scale));
            ImGui.TextWrapped($"{line.Name} ×{line.Got}");
            ImGui.TableNextColumn();
            MutedWrapped(line.Where);
            ImGui.TableNextColumn();
            var figure = $"{line.Paid:N0}{(line.CurrencyName is { } paidIn ? $" {paidIn}" : string.Empty)}";
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(figure).X));
            ImGui.TextUnformatted(figure);
        }
    }

    /// <summary>
    /// The amber box for purchases the run couldn't tell the outcome of (plan Phase 5): one row each with Bought and
    /// Not bought. Nothing more is bought until every one is answered.
    /// </summary>
    private static void DrawUnresolved(ShoppingRun run, string explanation)
    {
        var open = run.Unresolved;
        if (open.Count == 0)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var draw = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        var wide = ImGui.GetContentRegionAvail().X;
        var pad = 12 * scale;
        var line = ImGui.GetTextLineHeight();
        var inner = wide - (pad * 2);
        var title = open.Count == 1 ? "Was this item bought?" : "Were these items bought?";
        var explained = ImGui.CalcTextSize(explanation, false, inner);
        var rowHigh = Math.Max((line * 2) + (2 * scale), ImGui.GetFrameHeight());
        var rowGap = 10 * scale;
        var high = (pad * 2) + line + (2 * scale) + explained.Y + (open.Count * (rowHigh + rowGap));
        draw.AddRectFilled(at, at + new Vector2(wide, high), ImGui.GetColorU32(Theme.WithAlpha(Theme.Results, 0.12f)), 8 * scale);
        draw.AddRect(at, at + new Vector2(wide, high), ImGui.GetColorU32(Theme.Results), 8 * scale);

        var text = at + new Vector2(pad, pad);
        draw.AddText(text, ImGui.GetColorU32(Theme.Results), title);
        draw.AddText(text + new Vector2(0.7f * scale, 0), ImGui.GetColorU32(Theme.Results), title);
        ImGui.SetCursorScreenPos(text + new Vector2(0, line + (2 * scale)));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + inner);
        ImGui.TextColored(Theme.Muted, explanation);
        ImGui.PopTextWrapPos();

        var y = text.Y + line + (2 * scale) + explained.Y + rowGap;
        var buttons = ImGui.CalcTextSize("Bought").X + ImGui.CalcTextSize("Not bought").X + (style.FramePadding.X * 4) + style.ItemSpacing.X;
        foreach (var entry in open)
        {
            var name = $"{entry.Name} ×{entry.Quantity}";
            draw.AddText(new Vector2(text.X, y), ImGui.GetColorU32(Theme.Text), name);
            draw.AddText(new Vector2(text.X + (0.7f * scale), y), ImGui.GetColorU32(Theme.Text), name);
            draw.AddText(new Vector2(text.X, y + line + (2 * scale)), ImGui.GetColorU32(Theme.Muted), $"{entry.Where} · {entry.Price:N0} gil · you had {entry.CountBefore} before");
            ImGui.SetCursorScreenPos(new Vector2(at.X + wide - pad - buttons, y + ((rowHigh - ImGui.GetFrameHeight()) / 2)));
            var bought = Widgets.PrimaryButton($"Bought##{entry.Id}");
#if QA_BUILD
            Qa.TestHook.Press("run.bought", ref bought);
#endif
            if (bought)
            {
                run.Resolve(entry, true);
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("It's in your bags. Counts the piece and its gil as bought.");
            }

            ImGui.SameLine();
            var notBought = ImGui.Button($"Not bought##{entry.Id}");
#if QA_BUILD
            Qa.TestHook.Press("run.not-bought", ref notBought);
#endif
            if (notBought)
            {
                run.Resolve(entry, false);
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("It isn't in your bags. The run buys it again.");
            }

            y += rowHigh + rowGap;
        }

        ImGui.SetCursorScreenPos(new Vector2(at.X, at.Y + high + style.ItemSpacing.Y));
        ImGui.Dummy(Vector2.Zero);
    }

    private static unsafe int? FreeSlots()
    {
#if QA_BUILD
        // While a scenario is loaded the run shops with the simulated bags, so show those (DalamudQA finding F8).
        if (Qa.ShoppingSimulation.Active)
        {
            return (int)Qa.ShoppingSimulation.Game.FreeBagSlots;
        }

#endif
        if (!Plugin.ClientState.IsLoggedIn || Plugin.ObjectTable.LocalPlayer is null)
        {
            return null;
        }

        try
        {
            return (int)FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance()->GetEmptySlotsInBag();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>A project's run before it starts, handed over by the Decorate tab's Shopping Planner.</summary>
    internal sealed record Preview(ShoppingRun.RunPlan Plan, string ProjectName, ShoppingPlanner.View View, bool CanStart, Action Start)
    {
        /// <summary>Gets a line per list when the run shops for several (plan Phase 7): name, pieces, gil; else null.</summary>
        public IReadOnlyList<(string Name, int Pieces, long Gil)>? For { get; init; }

        /// <summary>Gets the pieces the run collects from retainers before buying (plan Phase 7); empty when it doesn't.</summary>
        public IReadOnlyList<Core.Decorating.CollectNeed> Collect { get; init; } = [];

        /// <summary>Gets the action behind the planner's "Collect now": fetch the pieces without buying anything.</summary>
        public Action? CollectNow { get; init; }
    }

    // Everything the review states about the run that Start would begin, as one text to compare.
    private string StampOf(Preview preview, long limit)
    {
        var view = preview.View;
        var plan = preview.Plan;
        var buys = plan.Merchants.Stops.Concat(plan.Exchanges.Stops).SelectMany(s => s.Items.Select(i => new Core.Decorating.ReviewedLine($"merchant:{s.Vendor.ShopId}:{s.Vendor.Vendor.Label}", i.ItemId, i.Quantity, i.UnitPrice)))
            .Concat(plan.Market.SelectMany(m => m.Items.Select(i => new Core.Decorating.ReviewedLine($"{m.DataCentre}:{m.World}", i.ItemId, i.Quantity, i.Price))));
        var terms = new List<string>
        {
            $"bags:{plugin.Configuration.ShoppingUseRetainers}",
            $"continues:{plugin.Planner.ContinuationFor(view)?.RunId}",
            $"retry:{view.Retrying}",
            $"selection:{view.Key}",
        };
        terms.AddRange(plugin.Planner.OverCeiling(view).Select(o => $"price:{o.ItemId}:{o.Now}:{o.Ceiling}:{plugin.Planner.PriceAccepted(o.ItemId, o.Now)}"));
        if (preview.For is { } lists)
        {
            terms.AddRange(lists.Select(l => $"for:{l.Name}:{l.Pieces}:{l.Gil}"));
        }

        return Core.Decorating.ReviewStamp.Of(
            preview.ProjectName,
            limit,
            view.Preferences,
            buys,
            preview.Collect.Select(c => (c.RetainerId, c.ItemId, c.Quantity)),
            plugin.Planner.Declined(view).Select(d => d.ItemId),
            terms);
    }

    // A checkbox whose label wraps instead of being cut off at the window's edge; clicking the label ticks it too.
    private static bool WrappedCheckbox(string id, string label, ref bool value)
    {
        var room = ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemInnerSpacing.X;
        if (ImGui.CalcTextSize(label).X <= room)
        {
            var ticked = ImGui.Checkbox($"{label}##{id}", ref value);
#if QA_BUILD
            Qa.TestHook.Tick($"run.{id}", ref value, ref ticked);
#endif
            return ticked;
        }

        var changed = ImGui.Checkbox($"##{id}", ref value);
#if QA_BUILD
        Qa.TestHook.Tick($"run.{id}", ref value, ref changed);
#endif
        ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
        ImGui.AlignTextToFramePadding();
        ImGui.TextWrapped(label);
        if (ImGui.IsItemClicked())
        {
            value = !value;
            changed = true;
        }

        return changed;
    }

    private bool PlanShown(ShoppingRun run) => ShowPlan || run.Report is null;

    /// <summary>
    /// "Review shopping run" (plan Phase 4; Renomaly approved estatekeeper/shopping-planner-concept.png, 2026-12-14):
    /// what the run buys, the most it may spend, which it enforces, and a tick before Start.
    /// </summary>
    private void DrawPlan(Preview preview)
    {
        var run = plugin.Shopping;
        var plan = preview.Plan;
        var view = preview.View;
        var prefs = view.Preferences;
        var style = ImGui.GetStyle();
        var auth = plugin.Planner.Authorise(view);
        using (plugin.Fonts.Stat.Push())
        {
            // Wraps like the rest of the review in a narrow window (DalamudQA on PR 98).
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Text);
            ImGui.TextWrapped("Review shopping run");
            ImGui.PopStyleColor();
        }

        var continuing = plugin.Planner.ContinuationFor(view);
        if (continuing is not null)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
            ImGui.TextWrapped($"Continuing the run that was interrupted {When(continuing.Ended, capital: false)}. Only what it didn't buy, at fresh prices.");
            ImGui.PopStyleColor();
        }
        else if (view.Retrying)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
            ImGui.TextWrapped("Only the pieces the last run missed, at fresh prices.");
            ImGui.PopStyleColor();
        }

        // The review keeps its own list; say so while the main window shows another (PR 31 QA suggestion).
        if (plugin.MainWindowOpen && plugin.Planner.ViewingOther(view.Key) is { } other)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Caution);
            ImGui.TextWrapped($"Planning for {preview.ProjectName}. The main window shows {other}; Start runs {preview.ProjectName}.");
            ImGui.PopStyleColor();
        }

        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Muted);
        ImGui.TextWrapped("Nothing is bought until you confirm.");
        ImGui.PopStyleColor();
        ImGuiHelpers.ScaledDummy(2f);

        var gil = InventoryGil();
        var refused = gil is { } have ? auth.RefuseStart(have) : null;
        var merchants = plan.Merchants.Stops.Select(st => (st.Vendor.Vendor.Name, st.Vendor.Vendor.Place)).Distinct().Count();
        var transfers = view.Route?.Transfers ?? 0;
        var route = new List<string>();
        if (merchants > 0)
        {
            route.Add($"{merchants} merchant{(merchants == 1 ? string.Empty : "s")}");
        }

        var exchanges = plan.Exchanges.Stops.Select(st => (st.Vendor.Vendor.Name, st.Vendor.Vendor.Place)).Distinct().Count();
        if (exchanges > 0)
        {
            route.Add($"{exchanges} exchange{(exchanges == 1 ? string.Empty : "s")} ({string.Join(", ", plan.CurrencyCosts.Select(c => $"{c.Value:N0} {c.Key}"))})");
        }

        if (plan.Market.Count > 0)
        {
            route.Add($"{plan.Market.Count} world{(plan.Market.Count == 1 ? string.Empty : "s")}");
            route.Add($"{transfers} data centre transfer{(transfers == 1 ? string.Empty : "s")}");
        }

        var scope = !ShoppingRun.CanChangeWorld ? "this world only" : prefs.Scope switch
        {
            Core.Decorating.TravelScope.HomeWorld => $"{view.Home} only",
            Core.Decorating.TravelScope.DataCentre => $"{plugin.Worlds.DataCenterOf(view.Home)} data centre",
            _ => view.Region.Replace('-', ' '),
        };
        var (needed, free) = InventorySpace(plan);
        var collectPieces = preview.Collect.Sum(c => c.Quantity);
        needed += collectPieces;
        var travels = plan.Market.Any(m => !m.World.Equals(view.Home, StringComparison.OrdinalIgnoreCase));
        using (var table = ImRaii.Table("##review", 2, ImGuiTableFlags.SizingStretchProp))
        {
            if (table)
            {
                ImGui.TableSetupColumn("What", ImGuiTableColumnFlags.WidthStretch, 0.9f);
                ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch, 1.1f);
                void Row(string label, string value, System.Numerics.Vector4? colour = null, bool strong = false)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    // Wraps in a narrow window, so a long label doesn't run into its value (DalamudQA on PR 97).
                    ImGui.PushStyleColor(ImGuiCol.Text, strong ? Theme.Text : Theme.Muted);
                    ImGui.TextWrapped(label);
                    ImGui.PopStyleColor();
                    ImGui.TableNextColumn();
                    ImGui.PushStyleColor(ImGuiCol.Text, colour ?? Theme.Text);
                    ImGui.TextWrapped(value);
                    ImGui.PopStyleColor();
                }

                Row("Strategy", $"{Core.Decorating.StrategyResult.Label(prefs.Strategy)} · {scope}");
                if (collectPieces > 0)
                {
                    var holders = preview.Collect.Select(c => c.RetainerId).Distinct().Count();
                    Row("Collects", $"{collectPieces} piece{(collectPieces == 1 ? string.Empty : "s")} from {holders} retainer{(holders == 1 ? string.Empty : "s")}, before buying");
                }

                Row("Buys", $"{view.Pieces} piece{(view.Pieces == 1 ? string.Empty : "s")} of {view.Items} item{(view.Items == 1 ? string.Empty : "s")}");
                if (preview.For is { Count: > 1 } lists)
                {
                    // One line per list when it fits; else the figures go under the name, so a number never breaks.
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Theme.Muted, "For");
                    ImGui.TableNextColumn();
                    // A ticked list this run buys nothing for isn't named (DalamudQA recheck on PR 39).
                    foreach (var l in lists.Where(l => l.Pieces > 0))
                    {
                        var figures = $"{l.Pieces} piece{(l.Pieces == 1 ? string.Empty : "s")} · {l.Gil:N0} gil";
                        if (ImGui.CalcTextSize($"{l.Name} · {figures}").X <= ImGui.GetContentRegionAvail().X)
                        {
                            ImGui.TextUnformatted($"{l.Name} · {figures}");
                        }
                        else
                        {
                            ImGui.TextUnformatted(l.Name);
                            ImGui.TextColored(Theme.Muted, figures);
                        }
                    }
                }

                Row("Route", route.Count > 0 ? string.Join(" · ", route) : "Nothing to buy");
                // The exchanges' Poetics and scrips sit beside the gil limit, so a currency-only run doesn't read as
                // "may spend 0 gil" (DalamudQA recheck of PR 58).
                var andCurrency = string.Concat(plan.CurrencyCosts.Select(c => $" · {c.Value:N0} {c.Key}"));
                Row("Estimated total", $"{auth.Estimate:N0} gil");
                Row("Price tolerance", $"+{prefs.TolerancePercent}% · on listing prices before tax");
                if (continuing is not null)
                {
                    Row(
                        "Spending limit",
                        auth.IsRaised
                            ? $"{auth.Limit:N0} gil{andCurrency} · raised by you from the {continuing.Left:N0} the first run left"
                            : $"{auth.Limit:N0} gil{andCurrency} · left of the last run's {continuing.LastLimit:N0}",
                        auth.CarriedTooLittle ? Theme.Danger : auth.IsRaised ? Theme.Results : null,
                        strong: true);
                }
                else
                {
                    Row("Most this run may spend", $"{auth.Limit:N0} gil{andCurrency}", strong: true);
                }

                if (gil is { } owned)
                {
                    Row("You have", $"{ShortGil(owned)} gil", refused is null ? null : Theme.Danger);
                }
                else
                {
                    Row("You have", "not known while logged out");
                }

                Row("Keeps at least", $"{prefs.KeepGil:N0} gil");
                if (free is { } slots)
                {
                    Row("Inventory space", $"{needed} slot{(needed == 1 ? string.Empty : "s")} needed · {slots} free", needed > slots ? Theme.Results : Theme.Entry);
                    if (needed > slots)
                    {
                        Row("When bags are full", plugin.Configuration.ShoppingUseRetainers ? "Hands purchases to your retainers, then carries on" : "The run stops");
                    }
                }

                Row("Afterwards", prefs.ReturnHome && travels && view.Home.Length > 0 ? $"Returns to {view.Home}" : "Stays where the run ends");
            }
        }

        void Box(string text, System.Numerics.Vector4 colour)
        {
            ImGuiHelpers.ScaledDummy(2f);
            var pad = new System.Numerics.Vector2(10, 7) * ImGuiHelpers.GlobalScale;
            var width = ImGui.GetContentRegionAvail().X;
            var size = ImGui.CalcTextSize(text, false, width - (pad.X * 2));
            var min = ImGui.GetCursorScreenPos();
            var max = min + new System.Numerics.Vector2(width, size.Y + (pad.Y * 2));
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.WithAlpha(colour, 0.10f)), style.ChildRounding);
            draw.AddRect(min, max, ImGui.GetColorU32(Theme.WithAlpha(colour, 0.55f)), style.ChildRounding);
            ImGui.SetCursorScreenPos(min + pad);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - (pad.X * 2));
            ImGui.TextColored(colour, text);
            ImGui.PopTextWrapPos();
            ImGui.SetCursorScreenPos(new System.Numerics.Vector2(min.X, max.Y));
            ImGuiHelpers.ScaledDummy(2f);
        }

        // A continued run keeps the first run's limit and price ceilings. Going past either takes a tick of its
        // own here: one for the limit, one per item for a price, so agreeing to one never moves another
        // (Renomaly, 2026-12-15).
        var over = continuing is null ? [] : plugin.Planner.OverCeiling(view);
        var tooLittle = continuing is not null && auth.Estimate > continuing.Left;
        var nothingLeft = continuing is not null && over.Count > 0 && preview.Collect.Count == 0 && !plugin.Planner.AnythingToBuy(view);
        if (continuing is not null && (tooLittle || over.Count > 0))
        {
            var names = view.Run.Market.SelectMany(m => m.Items.Select(i => (ItemId: i.Key, i.Name)))
                .Concat(view.Run.Merchants.Stops.SelectMany(s => s.Items.Select(i => (i.ItemId, i.Name))))
                .GroupBy(n => n.ItemId).ToDictionary(g => g.Key, g => g.First().Name);
            if (tooLittle)
            {
                var raised = plugin.Planner.LimitAccepted(view);
                Box($"The first run left {continuing.Left:N0} gil of its limit. These pieces are now estimated at {auth.Estimate:N0} gil. Without the tick below this run can't start.", raised ? Theme.Results : Theme.Danger);
                if (WrappedCheckbox("raise-limit", $"Raise this run's limit to {auth.Fresh:N0} gil", ref raised))
                {
                    plugin.Planner.AcceptLimit(view, raised);
                    confirmedStamp = string.Empty;
                }
            }

            if (over.Count > 0)
            {
                var open = over.Count(o => !plugin.Planner.PriceAccepted(o.ItemId, o.Now));
                Box(
                    $"{over.Count} item{(over.Count == 1 ? " costs" : "s cost")} more than the price ceiling first agreed to (both shown as you'd pay them, with tax). Tick the ones to buy at today's price. An unticked item is left out of this run and stays on your list.",
                    open > 0 ? Theme.Danger : Theme.Results);
                foreach (var item in over)
                {
                    var allowed = plugin.Planner.PriceAccepted(item.ItemId, item.Now);
                    if (WrappedCheckbox($"over-{item.ItemId}", $"{names.GetValueOrDefault(item.ItemId, "Item")} · now {item.Now:N0} · ceiling {item.Ceiling:N0}", ref allowed))
                    {
                        plugin.Planner.AcceptPrice(item.ItemId, item.Now, allowed);
                        confirmedStamp = string.Empty;
                    }
                }
            }

            ImGuiHelpers.ScaledDummy(2f);
        }

        if (refused is not null)
        {
            Box($"{refused} Lower \"Keep\" in the Shopping Planner, or leave items out.", Theme.Danger);
        }

        if (free is { } room && InventoryCapacityText(needed, room) is { } shortfall)
        {
            Box(
                plugin.Configuration.ShoppingUseRetainers
                    ? $"{shortfall} When your bags fill up, the run goes home and hands what it bought to your retainers, then carries on."
                    : $"{shortfall} The run stops when your inventory is full. Settings › Shopping › Retainers can have it hand purchases to your retainers instead.",
                Theme.Results);
        }

        if (view.PricesFrom is { } from && DateTimeOffset.UtcNow - from > TimeSpan.FromHours(Math.Max(0.1, plugin.Configuration.PriceWarnHours)))
        {
            Box("Some prices are over an hour old. The run checks every listing at the market board before paying.", Theme.Results);
        }

        if (plan.Unpriced.Count > 0 || plan.NotBuyable.Count > 0 || plan.Merchants.Unreachable.Count > 0)
        {
            var left = plan.Unpriced.Count + plan.NotBuyable.Count + plan.Merchants.Unreachable.Count;
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Results);
            ImGui.TextWrapped($"{left} item{(left == 1 ? " isn't" : "s aren't")} in this run. The planner lists {(left == 1 ? "it" : "them")}.");
            ImGui.PopStyleColor();
        }

        // What the limit covers (follow-up review, 2026-12-15): purchases, not the game's teleport fees.
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Faint);
        ImGui.TextWrapped("Price tolerances compare listing prices before tax. The estimate, the spending limit and the report are what you pay, with the 5% market tax. They count purchases only: teleport fees are paid on top and aren't included.");
        ImGui.PopStyleColor();
        ImGuiHelpers.ScaledDummy(2f);

        // The tick belongs to the run that was read (Renomaly's review, 2026-12-15): what it buys, how many, where,
        // in which order and at which planned price, what it collects and leaves out, and its terms. Anything that
        // changes, also with the same spending limit, has to be confirmed again.
        var stamp = StampOf(preview, auth.Limit);
        var confirmed = confirmedStamp == stamp;
        const string PlanChanged = "The plan changed after you ticked the box. Check it and tick again.";
        if (!confirmed && confirmedStamp.Length > 0)
        {
            keepPlanChangedLine = true;
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Results);
            ImGui.TextWrapped(PlanChanged);
            ImGui.PopStyleColor();
        }
        else if (keepPlanChangedLine)
        {
            // The line's space stays once it has shown, so ticking the box doesn't move Start from under the pointer
            // (DalamudQA on PR 96).
            ImGui.Dummy(new System.Numerics.Vector2(0, ImGui.CalcTextSize(PlanChanged, false, ImGui.GetContentRegionAvail().X).Y));
        }

        if (WrappedCheckbox("review-checked", "I've checked the route and the spending limit", ref confirmed))
        {
            confirmedStamp = confirmed ? stamp : string.Empty;
        }

        var startWidth = ImGui.CalcTextSize("Back to planner").X + ImGui.CalcTextSize("Start shopping run").X + (style.FramePadding.X * 4) + style.ItemSpacing.X;

        // Too narrow for both buttons: Start goes under Back to planner, so neither is cut off.
        var stackButtons = startWidth + style.ItemSpacing.X > ImGui.GetContentRegionAvail().X;
        if (!stackButtons)
        {
            ImGui.Dummy(System.Numerics.Vector2.Zero);
            Widgets.SameLineRight(startWidth);
        }

        var back = ImGui.Button("Back to planner");
#if QA_BUILD
        Qa.TestHook.Press("run.back", ref back);
#endif
        if (back)
        {
            // Back to the plan this review is for, in the Shopping tab, whichever tab was open (restructure phase 5).
            IsOpen = false;
            keepPlanChangedLine = false;
            var pinned = plugin.Planner.Pinned;
            plugin.Planner.Unpin();
            plugin.OpenReviewedPlan(pinned is { } pin ? pin.ProjectId : null, pinned is not null);
        }

        if (!stackButtons)
        {
            ImGui.SameLine();
        }

        using (ImRaii.Disabled(!Features.AutomaticShopping || gil is null || !confirmed || !preview.CanStart || refused is not null || auth.CarriedTooLittle || nothingLeft))
        {
            var start = Widgets.PrimaryButton("Start shopping run");
#if QA_BUILD
            Qa.TestHook.Press("run.start", ref start);
#endif
            if (start)
            {
                confirmedStamp = string.Empty;
                keepPlanChangedLine = false;
                preview.Start();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Widgets.Tooltip(!Features.AutomaticShopping ? Core.Decorating.ShoppingAutomation.Off
                : gil is null ? "Log in with your character first."
                : refused is not null ? refused
                : auth.CarriedTooLittle ? "The first run's remaining limit doesn't cover these pieces. Tick the box that raises it, or leave items out."
                : nothingLeft ? "Every piece is above its price ceiling and unticked, so there's nothing left to buy."
                : !preview.CanStart ? "There's nothing to buy yet."
                : !confirmed ? "Tick the box first."
                : "Buys from merchants and exchanges first, then travels to each world and buys from its market board. Stops on combat, low gil, a full inventory or Stop.");
        }

        // With the beta off the reason shows as a line too, not only on hover (DalamudQA on PR 35).
        if (!Features.AutomaticShopping)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Theme.Muted, Core.Decorating.ShoppingAutomation.Off);
            ImGui.PopTextWrapPos();
        }

        if (run.Report is { Count: > 0 } report)
        {
            ImGuiHelpers.ScaledDummy(4f);
            // The link goes on its own line when it doesn't fit beside the counts (DalamudQA on PR 101).
            var lastRun = $"Last run · bought {run.LastRecord?.Bought ?? report.Sum(r => r.Bought)} of {run.LastRecord?.Wanted ?? report.Sum(r => r.Wanted)}";
            var linkFits = ImGui.CalcTextSize($"{lastRun} ·See report").X + style.ItemSpacing.X <= ImGui.GetContentRegionAvail().X;
            ImGui.TextColored(Theme.Faint, linkFits ? $"{lastRun} ·" : lastRun);
            if (linkFits)
            {
                ImGui.SameLine();
            }

            ImGui.TextColored(Theme.Accent, "See report");
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            if (ImGui.IsItemClicked())
            {
                ShowPlan = false;
            }
        }
    }

    private static string? InventoryCapacityText(int needed, int free) => Core.Decorating.InventoryCapacity.Shortfall(needed, free);

    /// <summary>Gets the bag slots the run's purchases need and how many are free, or no free count when it can't be read.</summary>
    private static unsafe (int Needed, int? Free) InventorySpace(ShoppingRun.RunPlan plan)
    {
        var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>();
        var bought = plan.Merchants.Stops.Concat(plan.Exchanges.Stops).SelectMany(st => st.Items).Select(i => (i.ItemId, i.Quantity))
            .Concat(plan.Market.SelectMany(m => m.Items).Select(i => (i.ItemId, i.Quantity)))
            .GroupBy(i => i.ItemId)
            .Select(g => (g.Sum(i => i.Quantity), sheet.GetRowOrDefault(g.Key) is { } row ? Math.Max(1, (int)row.StackSize) : 1, 0));
        var needed = Core.Decorating.InventoryCapacity.SlotsNeeded(bought);
        return (needed, FreeSlots());
    }

    /// <summary>
    /// Gets how much of a currency (Poetics, scrips) the character holds, or null when not logged in. In the QA build
    /// with a scenario loaded, the simulated balance.
    /// </summary>
    internal static unsafe long? CurrencyHeld(uint currencyItemId)
    {
#if QA_BUILD
        if (Qa.ShoppingSimulation.Active)
        {
            return Qa.ShoppingSimulation.Game.CurrencyCount(currencyItemId);
        }

#endif
        if (!Plugin.ClientState.IsLoggedIn || Plugin.ObjectTable.LocalPlayer is null)
        {
            return null;
        }

        try
        {
            return Shopping.GameReads.CurrencyCount(currencyItemId);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static unsafe long? InventoryGil()
    {
#if QA_BUILD
        // While a scenario is loaded the run spends the simulated purse, so show that (DalamudQA finding F8).
        if (Qa.ShoppingSimulation.Active)
        {
            return Qa.ShoppingSimulation.Game.Gil;
        }

#endif
        // On the login screen and between characters the game reports 0 gil: that is "not known", not "none"
        // (Renomaly's report, 2026-12-15).
        if (!Plugin.ClientState.IsLoggedIn || Plugin.ObjectTable.LocalPlayer is null)
        {
            return null;
        }

        try
        {
            return FFXIVClientStructs.FFXIV.Client.Game.InventoryManager.Instance()->GetGil();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string ShortGil(long gil) => EstateKeeper.Core.Housing.Gil.Short(gil);

    private static void Link(string label, uint itemId)
    {
        var text = label.Split("##")[0];
        ImGui.TextColored(Theme.Accent, text);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        if (ImGui.IsItemClicked())
        {
            Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{itemId}");
        }
    }
}
