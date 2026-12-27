using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Windows;

/// <summary>
/// A run's report (Renomaly approved the Daylight mock-ups, 2026-12-23): what it spent and saved, what it didn't buy and
/// why, then what it bought. The rest is behind "The whole report". Drawn from the saved record, so a past run reads the
/// same.
/// </summary>
internal sealed partial class ShoppingWindow
{
    // The report that is open in full.
    private Guid? whole;
    private long copiedAt;

    private void DrawReport(ShoppingRunRecord record)
    {
        var missing = record.Unresolved();
        var missed = missing.Sum(m => m.Quantity);
        var dear = missed > 0 ? plugin.OutOfReach(record) : [];

        // "Collect now" buys nothing: its report is about the retainers (Renomaly, 2026-12-15).
        var collected = record.Collected.Sum(c => c.Bought);
        var collectOnly = record.Lines.Count == 0 && record.Collected.Count > 0;

        // An interrupted run shows what it bought against what it planned, once the plan is known (Renomaly, 2026-12-15).
        var (got, wanted, did) = collectOnly
            ? (collected, record.Collected.Sum(c => c.Wanted), "collected")
            : (record.Bought, record.CutOff && record.PlannedPieces.Count == 0 ? 0 : record.Wanted, "bought");
        var title = wanted <= 0 || (got >= wanted && got == 1) ? $"{Pieces(got)} {did}" : got >= wanted ? $"All {got:N0} {did}" : $"{got:N0} of {wanted:N0} {did}";
        var time = ShoppingHistory.Took(record.Elapsed);
        var how = record.CutOff ? $"Interrupted after {time}" : record.StoppedBecause is not null ? $"Stopped after {time}" : $"Finished in {time}";
        var past = DateTimeOffset.UtcNow - record.Ended > TimeSpan.FromHours(1);
        DrawHeader(title, past ? $"{Capital(When(record.Ended, capital: true))}, {how[..1].ToLowerInvariant()}{how[1..]}" : how, past ? When(record.Ended, capital: false) : $"in {time}", record.ProjectName);

        Rows(() =>
        {
            Figures(FiguresOf(record, collectOnly));
            DrawWhy(record);
            if (missed > 0)
            {
                DrawMissed(record, missing, missed);
                if (Features.AutomaticShopping && record.ContinuedAt is null
                    && WhyOutOfReach(dear, missing.All(m => dear.ContainsKey(m.ItemId)), record.CutOff ? "Continue" : "Retry") is { } why)
                {
                    Say(Theme.Attention, why);
                }
            }

            var full = whole == record.Id;
            var others = record.Collected.Count > 0 && (collectOnly || full || record.Collected.Any(c => c.Bought < c.Wanted));
            if (others)
            {
                DrawCollected(record.Collected);
            }

            DrawBoughtOf(record, named: missed > 0 || others);
            EndRows();
            Gap(8);
            if (Widgets.LinkText(full ? "Show less" : "The whole report"))
            {
                whole = full ? null : record.Id;
            }

            Gap(9);
            if (full)
            {
                DrawDetails(record, collectOnly);
            }
        });
        DrawReportFoot(record, missing, missed, dear);
    }

    /// <summary>What "Continue" does with an interrupted run.</summary>
    internal const string ContinueTip = "Opens the review for what it didn't buy, with fresh prices.";

    private void DrawReportFoot(ShoppingRunRecord record, IReadOnlyList<(uint ItemId, string Name, int Quantity)> missing, int missed, Dictionary<uint, (string Currency, long Held)> dear)
    {
        // What the player can't pay for one piece of stays out (DalamudQA on PR 157: Retry led to an empty review).
        List<(uint ItemId, string Name, int Quantity)> payable = [.. missing.Where(m => !dear.ContainsKey(m.ItemId))];
        var left = payable.Sum(m => m.Quantity);

        // A run of several lists can be picked up while any of them is left (restructure phase 5); it reopens on the first left.
        var reopen = ShoppingSources.Reopen(record, plugin.Store.Data.DecorProjects);
        var exists = reopen is not null;
        var again = Features.AutomaticShopping && missed > 0 && exists && payable.Any(m => m.ItemId != 0);
        var close = new WindowFrame.Button("close", "Close", () => IsOpen = false);
        var back = new WindowFrame.Button("back", exists ? "Back to the plan" : "Open Shopping", () =>
        {
            IsOpen = false;
            Viewing = null;
            if (reopen?.Open.ProjectId is { } list && plugin.Supplies.PlanOf(list) is not null)
            {
                // A growing plan goes on where it stood, on its own page.
                plugin.OpenReviewedPlan(list, true);
            }
            else if (exists)
            {
                plugin.ReopenRun(record);
            }
            else
            {
                plugin.OpenMain(NavTarget.Open(MainTab.Shopping));
            }
        }, Icon: FontAwesomeIcon.ShoppingCart);

        if (plugin.CanContinue(record))
        {
            frame.Foot([back with { Icon = null }], [new WindowFrame.Button("continue", $"Continue, {left:N0} left", () =>
            {
                Viewing = null;
                plugin.ContinueRun(record);
            }, ContinueTip, FontAwesomeIcon.Play, Main: true)]);
        }
        else if (again && !record.CutOff)
        {
            frame.Foot([back with { Icon = null }], [new WindowFrame.Button("retry", $"Retry, {left:N0} left", () =>
            {
                var open = plugin.ReopenRun(record);
                plugin.Planner.Retry(open?.ProjectId, payable.Select(m => m.ItemId));
                Viewing = null;
                plugin.ShowShoppingPlan();
            }, "Opens the review for just these pieces, with fresh prices.", FontAwesomeIcon.Redo, Main: true)]);
        }
        else if (missed == 0 && plugin.ReadyAfter(record) is { } ready)
        {
            // Nothing left to buy: the next thing is to put the pieces down.
            frame.Foot([close], [new WindowFrame.Button("ready", $"{ready.Pieces:N0} ready to place", () =>
            {
                IsOpen = false;
                Viewing = null;
                plugin.OpenReady(ready.Project);
            }, Icon: FontAwesomeIcon.Home, Main: true)]);
        }
        else
        {
            frame.Foot([close], [back with { Main = true }]);
        }
    }

    /// <summary>Gets the numbers that sum a run up: what it spent, what that saved or left, and what else it did.</summary>
    private List<(string Figure, string Note)> FiguresOf(ShoppingRunRecord record, bool collectOnly)
    {
        // Beside what it spent, as the limit covers purchases only (DalamudQA, 2026-12-24).
        List<(string Figure, string Note)> fees = record.TeleportFees is > 0 and var paid ? [(Sum(paid), "teleport fees, on top")] : [];
        if (collectOnly)
        {
            var (got, planned) = (record.Collected.Sum(c => c.Bought), record.Collected.Sum(c => c.Wanted));
            var holders = record.Collected.Select(c => c.Where).Distinct().Count();
            return planned > got
                ? [($"{got:N0}", "collected"), ($"{planned - got:N0}", "not collected"), ($"{holders}", holders == 1 ? "retainer" : "retainers"), .. fees]
                : [($"{got:N0}", "collected"), ($"{holders}", holders == 1 ? "retainer" : "retainers"), .. fees];
        }

        // An exchange-only run spent no gil: it says what it spent in its currency instead (DalamudQA live check of PR 25).
        List<(string Figure, string Note)> figures = [];
        var currencies = CurrencySpent(record);
        if (record.Spent > 0 || currencies.Count == 0)
        {
            figures.Add((Sum(record.Spent), "spent"));
        }

        figures.AddRange(currencies.Select(c => ($"{c.Spent:N0}", $"{c.Currency} spent")));
        figures.AddRange(fees);
        if (record.Savings is > 0 and var saved)
        {
            var home = plugin.Store.Characters.All.FirstOrDefault(c => c.ContentId == record.ContentId)?.HomeWorldName;
            figures.Add(($"{Gil.Short(saved)}{Lettering.Coin}", $"less than on {(home is { Length: > 0 } ? home : "your home world")}"));
        }
        else if (record.Limit is > 0 and < long.MaxValue && record.Spent > 0)
        {
            figures.Add((Sum(record.LimitLeft), "left of the limit"));
        }

        if (record.Collected.Sum(c => c.Bought) is > 0 and var pieces)
        {
            figures.Add(($"{pieces:N0}", "collected as well"));
        }

        return figures;
    }

    private void Figures(IReadOnlyList<(string Figure, string Note)> figures)
    {
        var fonts = plugin.Fonts;
        var pen = Pen();
        var width = Room;
        var (font, line) = low ? (fonts.Heading, 26.4f) : (fonts.Hero, 31.4f);
        var (x, top) = (0f, 0f);
        foreach (var (figure, note) in figures)
        {
            var wide = Math.Max(pen.Width(font, figure), pen.Width(fonts.Note, note));
            if (x > 0 && x + wide > width)
            {
                (x, top) = (0, top + line + 27);
            }

            pen.Write(font, x, top, line, Theme.Pale, figure);
            pen.Write(fonts.Note, x, top + line, 18.9f, Theme.Muted, note);
            x += wide + 28;
        }

        ImGui.Dummy(new Vector2(width, top + line + 19) * Scale);
        Gap(4);
    }

    /// <summary>Says why a run ended early, when that is known (Renomaly, 2026-12-15).</summary>
    private void DrawWhy(ShoppingRunRecord record)
    {
        if (!record.CutOff && record.StoppedBecause is not { Length: > 0 })
        {
            return;
        }

        var why = record.StoppedBecause is { Length: > 0 } reason && !reason.Contains("cut off", StringComparison.OrdinalIgnoreCase) && reason != ShoppingHistory.UnknownInterruption
            ? $"{Capital(reason).TrimEnd('.')}."
            : "Why it was interrupted wasn't recorded, which usually means a crash or a lost connection.";
        Say(Theme.Attention, record.ContinuedAt is { } again ? $"{why} Continued {When(again, capital: false)}." : why);
        Gap(-7);
    }

    private void DrawMissed(ShoppingRunRecord record, IReadOnlyList<(uint ItemId, string Name, int Quantity)> missing, int missed)
    {
        Group(record.CutOff ? "Still to buy" : "Not bought", Pieces(missed));
        foreach (var item in missing)
        {
            var lines = record.Lines.Where(l => item.ItemId != 0 ? l.ItemId == item.ItemId : l.ItemId == 0 && l.Name == item.Name).ToList();
            var last = lines.LastOrDefault(l => l.Bought < l.Wanted) ?? lines.LastOrDefault();
            var had = lines.Sum(l => l.Bought);

            // Why the run stopped is said once, over the list (DalamudQA on PR 129).
            var why = last?.Reason ?? string.Empty;
            if (!record.CutOff && record.StoppedBecause is { Length: > 0 } stopped)
            {
                why = why == stopped ? string.Empty : why.StartsWith("not reached: ", StringComparison.Ordinal) ? "not reached" : why;
            }

            var where = last is not { Where.Length: > 0 } ? string.Empty
                : !record.CutOff || last.Bought > 0 ? Places(last.Where)
                : $"was planned {Places(last.Where)}";
            Piece(
                item.ItemId,
                item.Name,
                had > 0 ? $"{had} of {had + item.Quantity} bought" : $"×{item.Quantity}",
                Theme.Attention,
                under: [(Capital(why), Theme.Attention), (Capital(where), Theme.Muted)],
                market: true);
        }
    }

    // "on Siren", or "on Siren and Jenova" for a piece planned on several worlds.
    private string Places(string where)
    {
        var parts = where.Split(", ");
        return parts.Length > 1 && parts.All(w => plugin.Worlds.DataCenterOf(w) is { Length: > 0 }) ? $"on {string.Join(", ", parts[..^1])} and {parts[^1]}" : At(where);
    }

    private void DrawCollected(IReadOnlyList<RunRecordLine> collected)
    {
        Group("From your retainers", $"{collected.Sum(c => c.Bought):N0} of {Pieces(collected.Sum(c => c.Wanted))}");
        foreach (var piece in collected)
        {
            var all = piece.Bought >= piece.Wanted;
            Piece(
                piece.ItemId,
                piece.Name,
                all ? $"×{piece.Bought}" : $"{piece.Bought} of {piece.Wanted}",
                all ? null : Theme.Attention,
                under: [(piece.Where, Theme.Muted), (all ? string.Empty : Capital(piece.Reason ?? string.Empty), Theme.Attention)]);
        }
    }

    /// <summary>Lists what a run bought: the dearest that fit, or all of it in the order it was bought and with where.</summary>
    private void DrawBoughtOf(ShoppingRunRecord record, bool named)
    {
        var bought = record.Lines.Where(l => l.Bought > 0).ToList();
        if (bought.Count == 0)
        {
            return;
        }

        if (named)
        {
            Group("Bought", $"{Pieces(record.Bought)}, {Paid(record.Spent, CurrencySpent(record))}");
        }
        else
        {
            Gap(GroupGap);
        }

        if (whole == record.Id)
        {
            foreach (var line in bought)
            {
                Piece(line.ItemId, line.Name, $"×{line.Bought}  {Sum(line.Spent, line.Currency)}", under: [(Capital(At(line.Where)), Theme.Muted)], market: true);
            }

            return;
        }

        var room = (ImGui.GetContentRegionAvail().Y / Scale) - 38;
        foreach (var line in bought.OrderByDescending(l => l.Currency is null ? l.Spent : 0).Take(Math.Max(3, (int)(room / PieceShape.Row))))
        {
            Piece(line.ItemId, line.Name, $"×{line.Bought}  {Sum(line.Spent, line.Currency)}", tip: Capital(At(line.Where)) + ".", market: true);
        }
    }

    private void DrawDetails(ShoppingRunRecord record, bool collectOnly)
    {
        // Pieces with a retainer already count as owned, so nothing changes on a run that only collects (Renomaly, 2026-12-15).
        List<(string Name, int Before, int After, int Needed)> lists = collectOnly ? []
            : record.Projects.Count > 1 ? [.. record.Projects.Select(p => (p.Name, p.HaveBefore, p.HaveAfter, p.Needed))]
            : [(record.ProjectName, record.HaveBefore, record.HaveAfter, record.Needed)];
        lists.RemoveAll(l => l.Needed <= 0);
        if (lists.Count > 0)
        {
            Group("What you have now");
            foreach (var (name, before, after, needed) in lists)
            {
                Progress(name, before, after, needed);
            }

            // Written out rather than behind a hover (Renomaly, 2026-12-15).
            Legend([(Theme.Middle, "owned before"), (Theme.Good, "added by this run"), (Theme.Border, "still needed")]);
            Gap(5);
        }

        Group("About this run");
        var scope = record.Scope.StartsWith("Home ", StringComparison.Ordinal) ? $"h{record.Scope[1..]}" : record.Scope;
        var about = string.Join(", ", new[] { record.Strategy, scope }.Where(a => a.Length > 0));
        if (about.Length > 0)
        {
            Fact("How it shopped", about);
        }

        Fact("When", $"{When(record.Ended, capital: true)}, {ShoppingHistory.Took(record.Elapsed)}");

        // A line only says where the run meant to buy; unless something was bought there, it isn't proof of a visit (DalamudQA finding F6).
        var visited = record.Lines.Where(l => l.Bought > 0).Select(l => l.Where).Concat(record.Worlds).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (record.ReturnedHome)
        {
            visited.Add("home");
        }

        if (visited.Count > 0)
        {
            Fact("Visited", visited.Count == 1 ? visited[0] : $"{string.Join(", ", visited.SkipLast(1))} and {visited[^1]}");
        }

        if (record.Estimate > 0)
        {
            Fact("Expected to cost", Sum(record.Estimate));
        }

        if (record.Limit is > 0 and < long.MaxValue)
        {
            Fact("Could spend up to", Sum(record.Limit), note: record.LimitRaised ? "raised by you for this run" : null);
            Fact("Left of that", Sum(record.LimitLeft));
        }

        // Like the figures at the top, it only names fees there were (DalamudQA, 2026-12-24).
        if (record.TeleportFees is > 0 and var fees)
        {
            Fact("Teleport fees, on top", Sum(fees));
            if (record.Spent > 0)
            {
                Fact("Spent with the fees", Sum(record.Spent + fees));
            }
        }

        // A continued run keeps what was first agreed to and what the runs before it spent (Renomaly, 2026-12-15).
        if (record.OriginalLimit > 0)
        {
            Fact("The first run's limit", Sum(record.FirstLimit));
            Fact("Spent before this run", Sum(record.SpentBefore));
            Fact("Spent in all", Sum(record.SpentInAll));
        }

        if (record.HandedToRetainers > 0)
        {
            Fact("With your retainers now", Pieces(record.HandedToRetainers));
        }

        EndRows();
        Gap(12);

        // Automatic shopping is a beta: a report anyone can paste into #bug-reports (Renomaly, 2026-12-16).
        if (Widgets.SmallButton(Environment.TickCount64 - copiedAt < 3_000 ? "Copied###copy-details" : "Copy details for a bug report###copy-details"))
        {
            ImGui.SetClipboardText(BugReport(record));
            copiedAt = Environment.TickCount64;
        }

        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Copies what this run did and why it stopped, with your shopping settings and EstateKeeper's version, to paste into #bug-reports on the EstateKeeper Discord. Character, retainer and list names are left out.");
        }

        Gap(6);
    }

    /// <summary>Draws how far a list has come: what was owned before the run, and what the run added.</summary>
    private void Progress(string name, int before, int after, int needed)
    {
        var fonts = plugin.Fonts;
        var pen = Pen();
        var width = Room;
        var now = $"{after:N0} of {needed:N0}";
        var start = width - pen.Width(fonts.Strong, now);
        pen.Write(fonts.Strong, start, 0, 24, Theme.Text, now);
        pen.Write(fonts.Body, 0, 0, 24, Theme.Text, pen.Fit(fonts.Body, name, start - 14));
        var draw = ImGui.GetWindowDrawList();
        var (from, to) = (pen.At(0, 27), pen.At(width, 33));
        void Bar(float share, Vector4 colour)
        {
            if (share > 0)
            {
                draw.AddRectFilled(from, to with { X = from.X + Math.Max(6 * Scale, (to.X - from.X) * Math.Min(share, 1)) }, ImGui.GetColorU32(colour), 3 * Scale);
            }
        }

        Bar(1, Theme.Border);
        Bar(after > before ? after / (float)needed : 0, Theme.Good);
        Bar(before / (float)needed, Theme.Middle);
        ImGui.Dummy(new Vector2(width, 42) * Scale);
    }

    private void Legend(ReadOnlySpan<(Vector4 Colour, string Text)> parts)
    {
        var fonts = plugin.Fonts;
        var pen = Pen();
        var (x, top) = (0f, 0f);
        foreach (var (colour, text) in parts)
        {
            var wide = 16 + pen.Width(fonts.Note, text);
            if (x > 0 && x + wide > Room)
            {
                (x, top) = (0, top + 19);
            }

            ImGui.GetWindowDrawList().AddCircleFilled(pen.At(x + 4.5f, top + 9.5f), 4.5f * Scale, ImGui.GetColorU32(colour));
            pen.Write(fonts.Note, x + 16, top, 19, Theme.Muted, text);
            x += wide + 18;
        }

        ImGui.Dummy(new Vector2(Room, top + 19) * Scale);
    }

    // What a run spent in each exchange currency, largest first.
    internal static List<(string Currency, long Spent)> CurrencySpent(ShoppingRunRecord record) =>
        [.. record.Lines.Where(l => l.Currency is not null && l.Spent > 0).GroupBy(l => l.Currency!).Select(g => (g.Key, g.Sum(l => l.Spent))).OrderByDescending(c => c.Item2)];

    /// <summary>Gets a report for a run that ended without a saved record, from what it says it bought.</summary>
    private static ShoppingRunRecord? WithoutRecord(ShoppingRun run) => run.Report is not { } lines ? null : new ShoppingRunRecord
    {
        Id = Guid.Empty,
        ProjectName = run.ProjectName,
        Started = run.ReportAt ?? DateTimeOffset.UtcNow,
        Ended = run.ReportAt ?? DateTimeOffset.UtcNow,
        Spent = lines.Where(l => l.Currency is null).Sum(l => l.Spent),
        Lines = [.. lines.Select(l => new RunRecordLine { ItemId = run.ItemOf(l), Name = l.Name, Wanted = l.Wanted, Bought = l.Bought, Spent = l.Spent, Where = l.Where, Reason = l.Problem, Currency = l.Currency })],
    };

    private string BugReport(ShoppingRunRecord record)
    {
        var config = plugin.Configuration;
        string[] strategies = ["Maximum Savings", "Balanced", "Fastest"];
        string[] fallbacks = ["keep planned ceiling", "limited increase", "any price within limit"];
        var context = new RunBugContext(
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
        return RunBugReport.Build(record, context);
    }
}
