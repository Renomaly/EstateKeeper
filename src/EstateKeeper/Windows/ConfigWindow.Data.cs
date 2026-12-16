using System.Globalization;
using System.Numerics;
using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Evaluation;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings › Data &amp; Privacy (settings-data-privacy-concept.png, 2026-12-16): the privacy disclosures in folds, where
/// the data lives with its backups and history tools, and the diagnostics that used to be Advanced and Live data.
/// Counting runs in the background on a snapshot, so a large history never stalls the game, and it's only redone when
/// the history or the measured performance changes.
/// </summary>
internal sealed partial class ConfigWindow
{
    private PredictionAnalytics? analytics;
    private HistoryStats? historyStats;
    private int analyticsVersion = -1;
    private object? analyticsPerformance;
    private bool analyticsRunning;
    private string? advancedMessage;

    private void DrawDataPrivacy()
    {
        switch (Tab)
        {
            case 0: DrawPrivacy(); break;
            case 1: DrawStorage(); break;
            default: DrawDiagnostics(); break;
        }
    }

    private void DrawPrivacy()
    {
        // The summary only repeats what the disclosures below say; every disclosure stays, word for word, in a fold.
        ImGui.TextColored(Theme.Entry, "No account, no analytics, no tracking.");
        Note("EstateKeeper never uploads your characters, entries, gil or anything else you record, and never updates PaissaDB.", Theme.Muted);
        ImGuiHelpers.ScaledDummy(4f);

        if (Fold("privacy-stores", "What EstateKeeper stores", "on your computer"))
        {
            Bullet("Your characters (name, home world, an account label if you set one), lottery entries, homes, watchlist, budgets, gil and furnishing wishlist.");
            Bullet("Everything is saved in EstateKeeper's own folder inside Dalamud's plugin config folder, and nowhere else. The lottery history has its own file there (lottery-history.json), next to your main data file.");
            Bullet("Diagnostics and history exports (Data & Privacy › Diagnostics) are only written when you click Export, into an exports folder there. Diagnostics contain no character names, gil, entries or houses.");
            if (LinkText("Open the folder from Storage"))
            {
                Open(Page.DataPrivacy, 1, "Data folder");
            }

            EndFold();
        }

        if (Fold("privacy-game", "What it reads from the game"))
        {
            Bullet("The logged-in character's name, home world and gil, and retainer gil when you open a summoning bell.");
            Bullet("The text of housing placards you open, which homes the game lists for each of your characters, the demolition notice in the game's Timers window, and whether you are at one of your homes (to time demolition reminders).");
            Bullet("For Decorate: the furnishings in your bags, retainers, storerooms and houses, to count what you already own.");
            EndFold();
        }

        if (Fold("privacy-fetch", "What it fetches from the internet", "PaissaDB, Universalis"))
        {
            Bullet("PaissaDB (the service behind PaissaHouse): open plots and entry counts for your watched worlds: each world is loaded once, then changes arrive over a live connection. Requests only name the world, and the live connection sends nothing.");
            Bullet("Universalis, only when you check furnishing prices: the item numbers and the world or region you picked.");
            Bullet("Universalis live prices, while a Decorate project or shopping run is open and Live price updates is on: a live connection told only which item numbers to follow.");
            EndFold();
        }

        if (Fold("privacy-sends", "What it sends out", "nothing you record"))
        {
            Bullet("PaissaDB and Universalis see your IP address, as any website would, and a label saying the request comes from EstateKeeper. Neither is sent your character names or anything you record.");
            EndFold();
        }

        if (Fold("privacy-shipped", "Shipped with EstateKeeper", "past lottery counts"))
        {
            Bullet("Past lottery counts for all worlds, so predictions and entry graphs don't start from nothing. They come from PaissaDB's public live data, recorded by one EstateKeeper collector with PaissaDB's maintainer's permission, and added to plugin updates as they build up. They contain plots, times and counts only, never players.");
            EndFold();
        }

        if (Fold("privacy-retention", "How long data is kept", "120 and 400 days"))
        {
            Bullet("Entry counts EstateKeeper has seen, kept for 120 days, and final lottery counts, kept for 400 days, to improve projected odds. Both include other worlds on your watched worlds' data centres, because PaissaDB's live connection already sends them; nothing extra is downloaded for them.");
            Bullet("To delete it all, close the game and delete EstateKeeper's folder (Storage has a button that opens it).");
            EndFold();
        }

        if (Fold("privacy-other", "Other plugins and notifications"))
        {
            Bullet("Travel to a plot asks Lifestream to go to the plot's address, and only when you click it. A shopping run, only when you start it, asks Lifestream to teleport and vnavmesh to walk to a merchant's position. Nothing else is shared with other plugins.");
            Bullet("Alerts appear in your game chat and as in-game toasts. Nothing is sent outside the game.");
            EndFold();
        }
    }

    private void DrawStorage()
    {
        var store = plugin.Store;
        var now = DateTimeOffset.UtcNow;
        var scale = ImGuiHelpers.GlobalScale;
        RefreshAnalytics(now);

        Widgets.Eyebrow("Where it is");
        var flash = FlashBegin("Data folder");
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, "Data folder");
        const string open = "Open the data folder";
        var buttonWidth = ImGui.CalcTextSize(open).X + (ImGui.GetStyle().FramePadding.X * 2);
        var note = "EstateKeeper's folder in Dalamud's plugin config folder";
        if (ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize("Data folder").X - buttonWidth - (40 * scale) >= ImGui.CalcTextSize(note).X)
        {
            ImGui.SameLine(0, 10 * scale);
            ImGui.TextColored(Theme.Faint, note);
        }

        Widgets.SameLineRight(buttonWidth + (18 * scale));
        if (ImGui.Button(open))
        {
            Dalamud.Utility.Util.OpenLink(Plugin.PluginInterface.GetPluginConfigDirectory());
        }

        RowRule();
        FlashEnd(flash);
        ValueRow("Your entries, houses, watchlist and plans", "estate-data.json");
        ValueRow("Lottery history", HistoryStorage.FileName + (historyStats?.FileBytes is { } bytes ? $" · {PredictionAnalytics.Size(bytes)}" : string.Empty),
            "Saved in the background every few minutes. Your entries, houses and settings are in a separate, small file.");
        ValueRow("Recorded projections", Number(historyStats?.Predictions ?? 0), "Projections kept so they can be checked once each lottery finishes.");
        ValueRow("Storage schema", analytics?.SchemaVersion.ToString(CultureInfo.InvariantCulture) ?? "…", "The layout of your saved data. Separate from the prediction model version.");

        ImGuiHelpers.ScaledDummy(4f);
        flash = FlashBegin("Backups");
        Widgets.Eyebrow("Backups");
        FlashEnd(flash);
        ValueRow("Safety copies", "made on every save", "estate-data.safety-copy.json and settings.safety-copy.json sit next to the files they copy, so an unreadable file can be recovered.");
        ValueRow("Version backups", "backups folder, newest 10", "When a different EstateKeeper version saves, the data and settings files are copied into the backups folder first.");
        ValueRow("Exports", "exports folder", "Written only when you click Export under Diagnostics.");

        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Eyebrow("Manage");
        flash = FlashBegin("Rebuild learning data");
        if (ImGui.Button("Rebuild learning data"))
        {
            var report = store.RebuildLearning(now);
            plugin.MeasureSoon();
            analytics = null;
            advancedMessage = $"Rebuilt from your {Number(store.History.Data.Observations.Count)} counts"
                + (report.InvalidRemoved + report.DuplicatesRemoved > 0 ? $" ({report.InvalidRemoved} invalid and {report.DuplicatesRemoved} duplicate records removed)." : ".")
                + " Projection performance is measured again shortly.";
        }

        Tip("Works out results, the model and its measured performance again from the counts you have. Nothing is deleted. Useful after a schedule change, or if something looks wrong.");
        FlashEnd(flash);
        ImGui.SameLine();
        flash = FlashBegin("Clear history");
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Danger);
        if (ImGui.Button("Clear history…"))
        {
            ImGui.OpenPopup("Clear lottery history?##clear-history");
        }

        ImGui.PopStyleColor();
        Tip("Deletes every entry count, result and recorded projection, so predictions start again from scratch. Asks first.");
        FlashEnd(flash);
        DrawClearHistory(now);
        Note("Clear history asks first and keeps a copy of the file. To delete everything, close the game and delete the data folder.");
        DrawAdvancedMessage();
    }

    private void DrawAdvancedMessage()
    {
        if (advancedMessage is { } message)
        {
            ImGuiHelpers.ScaledDummy(2f);
            Note(message, Theme.Muted);
        }
    }

    private void DrawDiagnostics()
    {
        var store = plugin.Store;
        var now = DateTimeOffset.UtcNow;
        Note("Counted on your computer from real data. Nothing is estimated or uploaded.");
        ImGuiHelpers.ScaledDummy(2f);

        RefreshAnalytics(now);
        var a = analytics;

        // Housing data: what has been seen. Collecting is not the same as learning from it or being right.
        if (Fold("diag-housing", "Housing data", a is null ? "counting…" : $"{Number(a.Observations)} counts · {Number(a.CompletedLotteries)} lotteries"))
        {
            if (a is null)
            {
                ImGui.TextColored(Theme.Muted, "Counting…");
            }
            else
            {
                ValueRow("Completed lotteries recorded", Number(a.CompletedLotteries), "Finished lottery periods with at least one confirmed final count.");
                ValueRow("Unique plots observed", Number(a.UniquePlots));
                ValueRow("Historical observations collected", Number(a.Observations) + (a.FlaggedObservations > 0 ? $" ({Number(a.FlaggedObservations)} flagged)" : string.Empty),
                    "Entry counts kept (120 days). Flagged counts, such as one that went down, are kept but never learned from.");
                ValueRow("Confirmed final results", Number(a.ConfirmedFinals) + (a.SharedFinals > 0 ? $" (+{Number(a.SharedFinals)} shipped)" : string.Empty),
                    "Final counts seen after entries closed. Only these teach the model and score its projections. Shipped results come with EstateKeeper; the rest you collected.");
                ValueRow("Housing supply snapshots", Number(a.SupplyCensuses), "Full lists of open plots on a world for one period, from complete world downloads.");
                ValueRow("Oldest count", a.OldestObservation is { } oldest ? Theme.LocalDate(oldest) : "None yet");
                if (plugin.Live.LastRecord is { } last && last.Rejected.Count > 0)
                {
                    ValueRow("Last update skipped", string.Join(", ", last.Rejected.OrderByDescending(r => r.Value).Select(r => $"{r.Value} {RejectText(r.Key)}")));
                }

                Note("Only final counts seen after entries close are learned from. A count seen shortly before the close is kept as \"at least this many\", and counts without a time, from an earlier period or that go down are never used.");
                if (a.Worlds.Count > 0 && Fold("diag-coverage", $"Coverage by world ({a.Worlds.Count})"))
                {
                    Table("##worlds", ["World", "Plots", "Counts", "Finals", "Lotteries"], a.Worlds.Select(w => new[]
                    {
                        w.World + (w.DataCentre is { } dc ? $" ({dc})" : string.Empty), Number(w.Plots), Number(w.Observations), Number(w.ConfirmedFinals), Number(w.Lotteries),
                    }));
                    EndFold();
                }

                if (a.Warnings.Count > 0)
                {
                    Widgets.Eyebrow("Data quality");
                    foreach (var warning in a.Warnings)
                    {
                        Bullet(warning);
                    }
                }
            }

            EndFold();
        }

        // Prediction diagnostics: what the model uses, and how its past projections did.
        if (Fold("diag-predictions", "Prediction diagnostics", a is null ? null : $"model {a.ModelVersion}"))
        {
            if (a is null)
            {
                ImGui.TextColored(Theme.Muted, "Counting…");
            }
            else
            {
                ValueRow("Prediction model", a.ModelVersion, "Changes when the way projections are worked out changes. Your data is kept across model changes.");
                ValueRow("Final results learned from", Number(a.LearningFinals));
                ValueRow("Bidding growth", a.GrowthLearned ? "Learned from your counts" : "Built-in curve (not enough counts yet)");
                ValueRow("Supply adjustments", a.SupplyOn ? "On" : "Off", a.Performance?.SupplyNote ?? "Only switched on once finished lotteries show they make projections better.");
                ImGuiHelpers.ScaledDummy(2f);
                if (a.Performance is not { } p || p.Forecasts == 0)
                {
                    Note(a.Performance is null
                        ? "Past projections aren't measured yet. Once lotteries finish, EstateKeeper checks the projections it would have made against the real final counts, automatically about once a day."
                        : "No finished lotteries with counts to check yet. Results appear here after the first lottery you've followed finishes.");
                }
                else
                {
                    Note("Replays finished lotteries using only what was known at the time. A result is only shown once there are at least 30 projections from 3 lotteries; before that it says how far along it is.");
                    ValueRow("Predictions evaluated", string.Create(CultureInfo.InvariantCulture, $"{Number(p.Forecasts)} from {p.Lotteries} {(p.Lotteries == 1 ? "lottery" : "lotteries")}"),
                        $"Measured {Theme.LocalDate(p.MeasuredAt)}.");
                    ValueRow("Average prediction error", p.Overall is { Reliable: true } o ? PredictionAnalytics.ErrorText(o.MeanLogError) : "Not enough data yet",
                        "How far the most likely final count was from the real one, typically.");
                    ValueRow("Prediction interval coverage", p.Overall is { Reliable: true, Coverage: { } c } ? $"{PredictionAnalytics.Percent(c)} (aim 50%)" : "Not enough data yet",
                        "How often the real final count landed inside the projected range. The range is meant to catch about half.");
                    Breakdown("By time remaining", p.Buckets);
                    Breakdown("By property size", p.BySize);
                    Breakdown("By buyer eligibility", p.ByBuyers);
                    if (p.Baselines.Count > 0 && Fold("diag-baselines", "Compared with simple methods"))
                    {
                        Note("The same projections made by simpler methods. If one of these does as well, the extra complexity isn't paying for itself.");
                        var rows = new List<string[]> { new[] { $"EstateKeeper ({a.ModelVersion})", PredictionAnalytics.Describe(p.Overall) } };
                        rows.AddRange(p.Baselines.Select(b => new[] { BaselineName(b.Name), PredictionAnalytics.Describe(b) }));
                        Table("##baselines-table", ["Method", "Result"], rows);
                        EndFold();
                    }
                }
            }

            EndFold();
        }

        // Connection diagnostics: the live services and plugins, as EstateKeeper sees them right now.
        var live = plugin.Live;
        if (Fold("diag-connection", "Connection diagnostics", live.IsConnected ? "PaissaDB connected" : "PaissaDB not connected"))
        {
            ValueRow("PaissaDB", live.Status, null, live.IsConnected ? Theme.Entry : Theme.Muted);
            if (live.LastError is { } error)
            {
                ValueRow("Last error", error, null, Theme.Danger);
            }

            ValueRow("Watched worlds loaded", $"{Config.WatchedWorlds.Count(w => store.LiveWorld(w) is not null)} of {Config.WatchedWorlds.Count}");
            ValueRow("Universalis", plugin.Prices.Live.Describe());
            ValueRow("Lifestream", LifestreamTravel.IsAvailable ? "available" : "not available");
            ValueRow("vnavmesh", Integrations.IsLoaded(Integrations.Vnavmesh) ? "loaded" : "not loaded");
            EndFold();
        }

        if (Fold("diag-tools", "Troubleshooting and exports"))
        {
            if (ImGui.Button("Export diagnostics") && a is not null)
            {
                advancedMessage = Export("diagnostics", ".md", writer => writer.Write(a.Diagnostics(DiagnosticSettings(), historyStats ?? HistoryStorage.Stats(new(), null), now)));
            }

            Tip("Writes a report you can share when asking for help: versions, prediction settings, data counts, measured results and warnings. No character names, gil, entries or houses.");
            ImGui.SameLine();
            if (ImGui.Button("Export history (CSV)"))
            {
                var snapshot = store.History.Data.Snapshot();
                var counts = Export("entry-counts", ".csv", writer => HistoryStorage.WriteObservations(snapshot, writer));
                var results = Export("lottery-results", ".csv", writer => HistoryStorage.WriteOutcomes(snapshot, writer));
                advancedMessage = $"{counts}\n{results}";
            }

            Tip("Writes every kept entry count and every lottery result as two spreadsheet files.");
            if (ImGui.GetContentRegionAvail().X > ImGui.CalcTextSize("Open exports folder").X + (40 * ImGuiHelpers.GlobalScale))
            {
                ImGui.SameLine();
            }

            if (ImGui.Button("Open exports folder"))
            {
                Dalamud.Utility.Util.OpenLink(ExportFolder());
            }

            Note("Type /estate backtest to check past projections against how your finished lotteries really ended.");
            DrawAdvancedMessage();
            EndFold();
        }

        if (Fold("diag-schedule", "Lottery schedule reference", plugin.Store.Clock.Anchor != Core.Lottery.LotteryClock.DefaultAnchor ? "corrected" : "default"))
        {
            DrawScheduleReference();
            EndFold();
        }
    }

    private void DrawClearHistory(DateTimeOffset now)
    {
        var open = true;
        ImGui.SetNextWindowSize(new Vector2(420, 0) * ImGuiHelpers.GlobalScale, ImGuiCond.Appearing);
        using var popup = ImRaii.PopupModal("Clear lottery history?##clear-history", ref open, ImGuiWindowFlags.NoResize);
        if (!popup)
        {
            return;
        }

        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(Theme.Text, $"This deletes {Number(plugin.Store.History.Data.Observations.Count)} entry counts and {Number(plugin.Store.History.Data.Outcomes.Count)} lottery results.");
        ImGui.TextColored(Theme.Muted, "Projections fall back to built-in guesses until new counts come in. Your entries, houses, goals, watchlist and settings are not touched. A copy of the history file is kept in the data folder.");
        ImGui.PopTextWrapPos();
        ImGuiHelpers.ScaledDummy(6f);
        ImGui.PushStyleColor(ImGuiCol.Button, Theme.WithAlpha(Theme.Danger, 0.35f));
        if (ImGui.Button("Clear history"))
        {
            var backup = plugin.Store.ClearHistory(now);
            plugin.MeasureSoon();
            analytics = null;
            advancedMessage = "Lottery history cleared." + (backup is null ? string.Empty : $" The old file was kept as {backup}.");
            ImGui.CloseCurrentPopup();
        }

        ImGui.PopStyleColor();
        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            ImGui.CloseCurrentPopup();
        }
    }

    /// <summary>Recounts in the background when the history or measured performance changed.</summary>
    private void RefreshAnalytics(DateTimeOffset now)
    {
        var store = plugin.Store;
        if (analyticsRunning || (analytics is not null && analyticsVersion == store.History.Version && ReferenceEquals(analyticsPerformance, store.Data.Performance)))
        {
            return;
        }

        if (store.Projection(now) is not { } projection)
        {
            return; // The first projection is still being built; try again next frame.
        }

        analyticsRunning = true;
        var version = store.History.Version;
        var performance = store.Data.Performance;
        var snapshot = store.History.Data.Snapshot();
        var shared = store.SharedOutcomes.ToList();
        var clock = store.Clock;
        var bytes = store.HistoryFileBytes;
        Task.Run(() =>
        {
            PredictionAnalytics? built = null;
            HistoryStats? stats = null;
            try
            {
                built = PredictionAnalytics.Build(snapshot, shared, projection, performance, clock, now);
                stats = HistoryStorage.Stats(snapshot, bytes);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Counting prediction analytics failed");
            }

            Plugin.Framework.RunOnFrameworkThread(() =>
            {
                analyticsRunning = false;
                analyticsVersion = version;
                analyticsPerformance = performance;
                analytics = built ?? analytics;
                historyStats = stats ?? historyStats;
            });
        });
    }

    private Dictionary<string, string> DiagnosticSettings()
    {
        var data = plugin.Store.Data;
        var on = (bool value) => value ? "on" : "off";
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["version.EstateKeeper"] = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown",
            ["Watched worlds"] = string.Join(", ", Config.WatchedWorlds),
            ["Characters tracked"] = Number(data.Characters.Count),
            ["Characters with an account label"] = Number(data.Characters.Count(c => !string.IsNullOrWhiteSpace(c.AccountTag))),
            ["Houses and rooms"] = Number(data.Estates.Count),
            ["Housing goals"] = Number(data.Budgets.Count),
            ["Watched plots"] = Number(data.Watchlist.Count),
            ["Lottery entries recorded"] = Number(data.Entries.Count),
            ["Alerts: only relevant"] = on(Config.OnlyRelevantAlerts),
            ["Alerts: watchlist opportunities"] = $"opens {on(Config.AlertWatchedOpens)}, competition {on(Config.AlertWatchedCompetition)}, favourable {on(Config.AlertWatchedFavourable)}, better match {on(Config.AlertBetterMatch)}",
            ["Live data"] = plugin.Live.Status,
            ["Lifestream available"] = on(LifestreamTravel.IsAvailable),
            ["Lottery schedule anchor"] = data.LotteryAnchor is { } anchor ? anchor.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC (changed)" : "default",
        };
    }

    private static string RejectText(Core.History.RejectReason reason) => reason switch
    {
        Core.History.RejectReason.NotLottery => "first-come plots",
        Core.History.RejectReason.UnknownCount => "with no count yet",
        Core.History.RejectReason.UnclearPhase => "between periods",
        Core.History.RejectReason.PhaseMismatch => "counted in an earlier period",
        Core.History.RejectReason.ScheduleMismatch => "off the lottery schedule",
        Core.History.RejectReason.MissingTimestamp or Core.History.RejectReason.FutureTimestamp => "with a bad timestamp",
        _ => "invalid",
    };

    private static string ExportFolder()
    {
        var folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "exports");
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>Writes a file to the exports folder and says what was written (by file name only: full paths hold the user name).</summary>
    private static string Export(string name, string extension, Action<StreamWriter> write)
    {
        try
        {
            var file = $"{name}-{DateTime.UtcNow:yyyyMMdd-HHmmss}{extension}";
            using (var writer = new StreamWriter(Path.Combine(ExportFolder(), file)))
            {
                write(writer);
            }

            return $"Saved {file} in EstateKeeper's exports folder.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Couldn't write the {name} file: {ex.GetType().Name}.";
        }
    }

    private void Breakdown(string title, IReadOnlyList<PerformanceBucket> buckets)
    {
        if (buckets.Count == 0 || !Fold($"diag-{title}", title))
        {
            return;
        }

        Table($"##{title}-table", ["", "Result"], buckets.Select(b => new[] { Capitalise(b.Name), PredictionAnalytics.Describe(b) }));
        EndFold();
    }

    private static void Table(string id, string[] headers, IEnumerable<string[]> rows)
    {
        using var table = ImRaii.Table(id, headers.Length, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH);
        if (!table)
        {
            return;
        }

        foreach (var header in headers)
        {
            ImGui.TableSetupColumn(header);
        }

        ImGui.TableHeadersRow();
        foreach (var row in rows)
        {
            ImGui.TableNextRow();
            foreach (var cell in row)
            {
                ImGui.TableNextColumn();
                ImGui.PushTextWrapPos(0);
                ImGui.TextColored(Theme.Muted, cell);
                ImGui.PopTextWrapPos();
            }
        }
    }

    private static void Tip(string text)
    {
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(text);
        }
    }

    private static string BaselineName(string name) => name switch
    {
        "current count" => "Last count only",
        "comparable average" => "Average of similar plots",
        "growth-1 (original)" => "EstateKeeper's first method",
        _ => Capitalise(name),
    };

    private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static string Number(int value) => value.ToString("N0", CultureInfo.CurrentCulture);
}
