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
/// Settings > Advanced: prediction analytics (data collected, what the model learns from, how past projections did),
/// diagnostics, and history controls. Counting runs in the background on a snapshot, so a large history never stalls
/// the game, and it's only redone when the history or the measured performance changes.
/// </summary>
internal sealed partial class ConfigWindow
{
    private PredictionAnalytics? analytics;
    private HistoryStats? historyStats;
    private int analyticsVersion = -1;
    private object? analyticsPerformance;
    private bool analyticsRunning;
    private string? advancedMessage;

    private void DrawAdvanced()
    {
        var store = plugin.Store;
        var now = DateTimeOffset.UtcNow;
        Widgets.Hint("For the curious, and for troubleshooting. Everything here is counted on your computer from real data; nothing is estimated or uploaded.");
        ImGuiHelpers.ScaledDummy(6f);

        RefreshAnalytics(now);
        if (analytics is not { } a)
        {
            ImGui.TextColored(Theme.Muted, "Counting…");
            return;
        }

        // 1. What has been seen.
        Widgets.Eyebrow("Data collected");
        Widgets.Hint("Entry counts and results EstateKeeper has seen. Collecting data is not the same as learning from it or being right: see the next two parts.");
        Row("Completed lotteries recorded", Number(a.CompletedLotteries), "Finished lottery periods with at least one confirmed final count.");
        Row("Unique plots observed", Number(a.UniquePlots));
        Row("Historical observations collected", Number(a.Observations) + (a.FlaggedObservations > 0 ? $" ({Number(a.FlaggedObservations)} flagged)" : string.Empty),
            "Entry counts kept (120 days). Flagged counts, such as one that went down, are kept but never learned from.");
        Row("Confirmed final results", Number(a.ConfirmedFinals) + (a.SharedFinals > 0 ? $" (+{Number(a.SharedFinals)} shipped)" : string.Empty),
            "Final counts seen after entries closed. Only these teach the model and score its projections.");
        Row("Housing supply snapshots", Number(a.SupplyCensuses), "Full lists of open plots on a world for one period, from complete world downloads.");
        Row("Oldest count", a.OldestObservation is { } oldest ? Theme.LocalDate(oldest) : "None yet");
        if (a.Worlds.Count > 0 && ImGui.TreeNode($"Coverage by world ({a.Worlds.Count})##coverage"))
        {
            Table("##worlds", ["World", "Plots", "Counts", "Finals", "Lotteries"], a.Worlds.Select(w => new[]
            {
                w.World + (w.DataCentre is { } dc ? $" ({dc})" : string.Empty), Number(w.Plots), Number(w.Observations), Number(w.ConfirmedFinals), Number(w.Lotteries),
            }));
            ImGui.TreePop();
        }

        // 2. What the model uses.
        ImGuiHelpers.ScaledDummy(6f);
        Widgets.Eyebrow("What predictions learn from");
        Row("Prediction model", a.ModelVersion, "Changes when the way projections are worked out changes. Your data is kept across model changes.");
        Row("Final results learned from", Number(a.LearningFinals));
        Row("Bidding growth", a.GrowthLearned ? "Learned from your counts" : "Built-in curve (not enough counts yet)");
        Row("Supply adjustments", a.SupplyOn ? "On" : "Off", a.Performance?.SupplyNote ?? "Only switched on once finished lotteries show they make projections better.");

        // 3. How it did.
        ImGuiHelpers.ScaledDummy(6f);
        Widgets.Eyebrow("How past projections did");
        if (a.Performance is not { } p || p.Forecasts == 0)
        {
            Widgets.Hint(a.Performance is null
                ? "Not measured yet. Once lotteries finish, EstateKeeper checks the projections it would have made against the real final counts, automatically about once a day."
                : "No finished lotteries with counts to check yet. Results appear here after the first lottery you've followed finishes.");
        }
        else
        {
            Widgets.Hint("Replays finished lotteries using only what was known at the time. A result is only shown once there are at least 30 projections from 3 lotteries; before that it says how far along it is.");
            Row("Predictions evaluated", string.Create(CultureInfo.InvariantCulture, $"{Number(p.Forecasts)} from {p.Lotteries} {(p.Lotteries == 1 ? "lottery" : "lotteries")}"),
                $"Measured {Theme.LocalDate(p.MeasuredAt)}.");
            Row("Average prediction error", p.Overall is { Reliable: true } o ? PredictionAnalytics.ErrorText(o.MeanLogError) : "Not enough data yet",
                "How far the most likely final count was from the real one, typically.");
            Row("Prediction interval coverage", p.Overall is { Reliable: true, Coverage: { } c } ? $"{PredictionAnalytics.Percent(c)} (aim 50%)" : "Not enough data yet",
                "How often the real final count landed inside the projected range. The range is meant to catch about half.");
            Breakdown("By time remaining", p.Buckets);
            Breakdown("By property size", p.BySize);
            Breakdown("By buyer eligibility", p.ByBuyers);
            if (p.Baselines.Count > 0 && ImGui.TreeNode("Compared with simple methods##baselines"))
            {
                Widgets.Hint("The same projections made by simpler methods. If one of these does as well, the extra complexity isn't paying for itself.");
                var rows = new List<string[]> { new[] { $"EstateKeeper ({a.ModelVersion})", PredictionAnalytics.Describe(p.Overall) } };
                rows.AddRange(p.Baselines.Select(b => new[] { BaselineName(b.Name), PredictionAnalytics.Describe(b) }));
                Table("##baselines-table", ["Method", "Result"], rows);
                ImGui.TreePop();
            }
        }

        if (a.Warnings.Count > 0)
        {
            ImGuiHelpers.ScaledDummy(6f);
            Widgets.Eyebrow("Data quality");
            foreach (var warning in a.Warnings)
            {
                Bullet(warning);
            }
        }

        // Storage and tools.
        ImGuiHelpers.ScaledDummy(6f);
        Widgets.Eyebrow("Storage");
        Row("Storage schema", a.SchemaVersion.ToString(CultureInfo.InvariantCulture), "The layout of your saved data. Separate from the prediction model version.");
        Row("History file", historyStats?.FileBytes is { } bytes ? PredictionAnalytics.Size(bytes) : "Not written yet",
            $"{HistoryStorage.FileName}, saved in the background every few minutes. Your entries, houses and settings are in a separate, small file.");
        Row("Recorded projections", Number(historyStats?.Predictions ?? 0), "Projections kept so they can be checked once each lottery finishes.");

        ImGuiHelpers.ScaledDummy(6f);
        Widgets.Eyebrow("Tools");
        if (ImGui.Button("Export diagnostics"))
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
        ImGui.SameLine();
        if (ImGui.Button("Open folder"))
        {
            Dalamud.Utility.Util.OpenLink(ExportFolder());
        }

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
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Danger);
        if (ImGui.Button("Clear history…"))
        {
            ImGui.OpenPopup("Clear lottery history?##clear-history");
        }

        ImGui.PopStyleColor();
        Tip("Deletes every entry count, result and recorded projection, so predictions start again from scratch. Asks first.");
        DrawClearHistory(now);

        if (advancedMessage is { } message)
        {
            ImGuiHelpers.ScaledDummy(2f);
            ImGui.PushTextWrapPos(0);
            ImGui.TextColored(Theme.Muted, message);
            ImGui.PopTextWrapPos();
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

    private static void Row(string label, string value, string? tip = null)
    {
        ImGui.TextColored(Theme.Muted, label);
        Widgets.SameLineRight(ImGui.CalcTextSize(value).X);
        ImGui.TextColored(Theme.Text, value);
        if (tip is not null && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(tip);
        }
    }

    private static void Breakdown(string title, IReadOnlyList<PerformanceBucket> buckets)
    {
        if (buckets.Count == 0 || !ImGui.TreeNode($"{title}##{title}"))
        {
            return;
        }

        Table($"##{title}-table", ["", "Result"], buckets.Select(b => new[] { Capitalise(b.Name), PredictionAnalytics.Describe(b) }));
        ImGui.TreePop();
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
            ImGui.SetTooltip(text);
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
