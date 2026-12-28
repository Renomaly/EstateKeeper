using System.Globalization;
using System.Text;

namespace EstateKeeper.Core.Decorating;

/// <summary>What the plugin knows about the game and itself when a bug report is copied.</summary>
/// <param name="Version">EstateKeeper's version.</param>
/// <param name="TestingBuild">Whether this is a testing build.</param>
/// <param name="BetaOn">Whether automatic shopping is on.</param>
/// <param name="Lifestream">Whether Lifestream is loaded.</param>
/// <param name="Walker">The plugin that does the walking, or null for none.</param>
/// <param name="Settings">The shopping settings, as label and value.</param>
/// <param name="LastFailure">The last unexpected error (type and EstateKeeper frames only), or null.</param>
public sealed record RunBugContext(
    string Version,
    bool TestingBuild,
    bool BetaOn,
    bool Lifestream,
    string? Walker,
    IReadOnlyList<(string Label, string Value)> Settings,
    string? LastFailure);

/// <summary>
/// The text "Copy details for a bug report" puts on the clipboard (Renomaly, 2026-12-16): enough to understand a run
/// that went wrong, for #bug-reports. It leaves out the character, retainer and project names and the run's ids: only
/// items, worlds, merchants, amounts, times and why things stopped.
/// </summary>
public static class RunBugReport
{
    /// <summary>Builds the report for one run.</summary>
    /// <param name="record">The run.</param>
    /// <param name="context">The plugin and its settings.</param>
    /// <returns>Markdown, ready to paste into Discord.</returns>
    public static string Build(ShoppingRunRecord record, RunBugContext context)
    {
        var c = CultureInfo.InvariantCulture;
        var text = new StringBuilder();
        text.AppendLine("**EstateKeeper shopping run report**");
        text.AppendLine(c, $"Version {context.Version} ({(context.TestingBuild ? "testing" : "stable")}), automatic shopping {(context.BetaOn ? "on" : "off")}, Lifestream {(context.Lifestream ? "loaded" : "not loaded")}, walking with {context.Walker ?? "nothing"}");
        var outcome = record.CutOff ? "interrupted" : record.StoppedBecause is not null ? "stopped" : "finished";
        text.AppendLine(c, $"Run {outcome}: {record.Started.UtcDateTime:yyyy-MM-dd HH:mm} to {record.Ended.UtcDateTime:HH:mm} UTC, {record.Strategy}, {record.Scope}, {record.Projects.Count switch { 0 or 1 => "1 list", var n => $"{n} lists" }}");
        if (record.StoppedBecause is { Length: > 0 } why)
        {
            text.AppendLine(c, $"Why it ended: {why}");
        }

        if (context.LastFailure is { Length: > 0 } failure)
        {
            text.AppendLine(c, $"Last error: {failure}");
        }

        text.AppendLine(c, $"Spent {record.Spent:N0} of limit {(record.Limit is > 0 and < long.MaxValue ? record.Limit.ToString("N0", c) : "none")} (estimate {record.Estimate:N0}{(record.SpentBefore > 0 ? $", earlier runs {record.SpentBefore:N0}" : string.Empty)}{(record.LimitRaised ? ", limit raised" : string.Empty)})");
        if (record.TeleportFees is { } fees)
        {
            text.AppendLine(c, $"Teleport fees {fees:N0}, on top");
        }

        text.AppendLine(c, $"Bought {record.Bought} of {record.Wanted} pieces; worlds {(record.Worlds.Count == 0 ? "none" : string.Join(", ", record.Worlds))}; returned home {(record.ReturnedHome ? "yes" : "no")}; handed to retainers {record.HandedToRetainers}");
        if (context.Settings.Count > 0)
        {
            text.AppendLine("Settings: " + string.Join(", ", context.Settings.Select(s => $"{s.Label} {s.Value}")));
        }

        if (record.Lines.Count > 0)
        {
            text.AppendLine("Lines (item · where · bought/wanted · spent · planned unit · note):");
            foreach (var line in record.Lines)
            {
                text.AppendLine(c, $"- {line.Name} · {line.Where} · {line.Bought}/{line.Wanted} · {line.Spent:N0} · {(line.Planned > 0 ? line.Planned.ToString("N0", c) : "-")}{(line.Reason is { Length: > 0 } r ? $" · {r}" : string.Empty)}");
            }
        }

        if (record.Collected.Count > 0)
        {
            text.AppendLine("Collected from retainers:");
            foreach (var line in record.Collected)
            {
                text.AppendLine(c, $"- {line.Name} · {line.Bought}/{line.Wanted}{(line.Reason is { Length: > 0 } r ? $" · {r}" : string.Empty)}");
            }
        }

        return text.ToString();
    }
}
