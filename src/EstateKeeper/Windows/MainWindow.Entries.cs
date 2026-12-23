using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.History;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Prediction;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>Lottery tab: record entries, then mark results, claims and refunds.</summary>
internal sealed partial class MainWindow
{
    private EntryDraft? draft;
    private string? entryError;

    private ulong? historyCharacter;
    private BuyerType? historyBuyer;

    /// <summary>
    /// The Lottery tab (mock-up B, Renomaly's refinement, 2026-12-20): a strip that says where the cycle is, a To do card
    /// while a claim or refund is due, this cycle's entries as a table, the history of earlier cycles with the draw result
    /// and what happened to the deposit in separate columns, and lifetime stats as one quiet row at the bottom.
    /// </summary>
    private void DrawEntries(DateTimeOffset now, LotteryState state)
    {
        var ledger = plugin.Store.Entries;
        var all = ledger.All;
        var thisCycle = state.Cycle.EntryStartsAt;
        var current = all.Where(e => e.CycleStart == thisCycle).OrderBy(e => e.RecordedAt).ToList();
        var earlier = all.Where(e => e.CycleStart != thisCycle).OrderByDescending(e => e.CycleStart).ThenByDescending(e => e.RecordedAt).ToList();
        var todo = ledger.ActionItems(now);

        DrawPlacardOffer(now, state);
        DrawLotteryStrip(state, current, todo.Count);
        ImGuiHelpers.ScaledDummy(2f);
        if (draft is not null)
        {
            DrawEntryForm(now);
            ImGuiHelpers.ScaledDummy(4f);
        }

        if (todo.Count > 0)
        {
            DrawToDo(todo, state, now);
            ImGuiHelpers.ScaledDummy(2f);
        }

        DrawThisCycle(current, all.Count, state, now);
        ImGuiHelpers.ScaledDummy(2f);
        DrawHistory(earlier, now);

        if (all.Count > 0)
        {
            ImGuiHelpers.ScaledDummy(2f);
            DrawLifetime(all);
        }
    }

    /// <summary>
    /// The Lottery tab's strip: the countdown that matters now, where the cycle is (entries, results, next entries), and
    /// Record an entry during entries or how many things are to do in the results period.
    /// </summary>
    private void DrawLotteryStrip(LotteryState state, IReadOnlyList<LotteryEntry> current, int todo)
    {
        var isEntry = state.Phase == LotteryPhase.Entry;
        var (kind, _) = HeroCountdown.Choose(state.Phase, current.Select(e => e.Outcome).ToList(), hunting: true);
        var eyebrow = kind switch
        {
            HeroCountdownKind.EntriesClose => "ENTRIES CLOSE IN",
            HeroCountdownKind.ResultsClose => "RESULTS CLOSE IN",
            _ => "NEXT ENTRY PERIOD OPENS IN",
        };
        var phaseColour = Theme.PhaseColor(state.Phase);
        AutoCard("##lottery-strip", Theme.Surface, () =>
        {
            var scale = ImGuiHelpers.GlobalScale;
            ImGui.TextColored(Theme.Muted, eyebrow);

            // Where the cycle is: "● Entries → Results Tue 22 Dec → Next entries Sat 26 Dec", the current part coloured.
            var results = TimeZoneInfo.ConvertTime(state.Cycle.ResultsStartAt, TimeZoneInfo.Local);
            var next = TimeZoneInfo.ConvertTime(state.Cycle.EndsAt, TimeZoneInfo.Local);
            var parts = new[]
            {
                (Text: "Entries", Now: isEntry),
                (Text: isEntry ? $"Results {results:ddd d MMM}" : "Results", Now: !isEntry),
                (Text: $"Next entries {next:ddd d MMM}", Now: false),
            };
            const string Arrow = "  ›  ";
            var dot = 7 * scale;
            var trackWidth = parts.Sum(p => ImGui.CalcTextSize(p.Text).X) + (ImGui.CalcTextSize(Arrow).X * 2) + dot + (5 * scale);
            if (Widgets.FreeAfterLastItem() >= trackWidth + (12 * scale))
            {
                Widgets.SameLineRight(trackWidth);
                for (var i = 0; i < parts.Length; i++)
                {
                    if (i > 0)
                    {
                        ImGui.SameLine(0, 0);
                        ImGui.TextColored(Theme.Faint, Arrow);
                        ImGui.SameLine(0, 0);
                    }

                    if (parts[i].Now)
                    {
                        var at = ImGui.GetCursorScreenPos();
                        ImGui.GetWindowDrawList().AddCircleFilled(at + new Vector2(dot / 2, ImGui.GetTextLineHeight() / 2), dot / 2, ImGui.GetColorU32(phaseColour));
                        ImGui.Dummy(new Vector2(dot, ImGui.GetTextLineHeight()));
                        ImGui.SameLine(0, 5 * scale);
                    }

                    ImGui.TextColored(parts[i].Now ? phaseColour : Theme.Faint, parts[i].Text);
                }
            }

            var top = ImGui.GetCursorPosY();
            using (plugin.Fonts.Display.Push())
            {
                ImGui.TextColored(Theme.Text, AlertMessages.Countdown(state.Remaining));
            }

            var big = ImGui.GetItemRectSize().Y;
            var local = TimeZoneInfo.ConvertTime(state.PhaseEndsAt, TimeZoneInfo.Local);
            ImGui.SameLine(0, 10 * scale);
            ImGui.SetCursorPosY(top + big - ImGui.GetTextLineHeight() - (4 * scale));
            ImGui.TextColored(Theme.Muted, $"{local:ddd d MMM} · {local:h:mm tt}");

            if (isEntry && draft is null)
            {
                const string Record = "+  Record an entry";
                const string Hint = "or open the plot's placard in game";
                var buttonWidth = ImGui.CalcTextSize(Record).X + (ImGui.GetStyle().FramePadding.X * 2);
                var hintWidth = ImGui.CalcTextSize(Hint).X + ImGui.GetStyle().ItemSpacing.X;
                var free = Widgets.FreeAfterLastItem();
                var showHint = free > buttonWidth + hintWidth + (24 * scale);
                var y = top + ((big - ImGui.GetFrameHeight()) / 2);
                if (free >= buttonWidth)
                {
                    Widgets.SameLineRight(buttonWidth + (showHint ? hintWidth : 0));
                }
                else
                {
                    // Too narrow beside the date: the button takes its own line.
                    y = ImGui.GetCursorPosY();
                }

                if (showHint)
                {
                    ImGui.SetCursorPosY(y + ImGui.GetStyle().FramePadding.Y);
                    ImGui.TextColored(Theme.Faint, Hint);
                    ImGui.SameLine();
                }

                ImGui.SetCursorPosY(y);
                if (Widgets.PrimaryButton(Record))
                {
                    draft = EntryDraft.For(plugin, Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0);
                    entryError = null;
                }
            }
            else if (!isEntry && todo > 0)
            {
                var chip = $"{todo} to do";
                if (Widgets.FreeAfterLastItem() >= Widgets.PillWidth(chip))
                {
                    Widgets.SameLineRight(Widgets.PillWidth(chip));
                    ImGui.SetCursorPosY(top + big - ImGui.GetTextLineHeight() - (4 * scale));
                    Widgets.Pill(chip, Theme.Caution);
                }
            }
            else if (!isEntry)
            {
                var text = $"You can record entries from {next:ddd d MMM}";
                if (Widgets.FreeAfterLastItem() >= ImGui.CalcTextSize(text).X + (24 * scale))
                {
                    Widgets.SameLineRight(ImGui.CalcTextSize(text).X);
                    ImGui.SetCursorPosY(top + big - ImGui.GetTextLineHeight() - (4 * scale));
                    ImGui.TextColored(Theme.Faint, text);
                }
            }

            ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), top + big + ImGui.GetStyle().ItemSpacing.Y));
            Widgets.ProgressLine(state.Progress, phaseColour);
        }, Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 4.2f));
    }

    /// <summary>
    /// What needs doing (mock-up B2): claim a won plot, collect a refund, or check or record a result. Each row says
    /// what, where, by when and for whom, with Travel to the plot and the matching action under •••.
    /// </summary>
    private void DrawToDo(IReadOnlyList<ActionItem> items, LotteryState state, DateTimeOffset now)
    {
        var line = ImGui.GetTextLineHeightWithSpacing();
        AutoCard("##lottery-todo", Theme.Surface, () =>
        {
            var thisPeriod = state.Phase == LotteryPhase.Results && items.All(i => i.Entry.CycleStart == state.Cycle.EntryStartsAt);
            DashCardTitle(thisPeriod ? "To do this results period" : "To do", null, null, null);
            foreach (var item in items)
            {
                Rule();
                var focused = BeginFocus(NavTarget.EntryKey(item.Entry.Id));
                DrawToDoRow(item, now);
                EndFocus(focused);
            }

            ImGuiHelpers.ScaledDummy(2f);
            Widgets.WrappedText(Theme.Faint, "Results and refunds update by themselves when EstateKeeper sees them at the placard. If it missed one, use ••• to mark it.");
        }, estimate: Widgets.CardHeightFor(line * (2.8f + (items.Count * 2.3f))));
    }

    private void DrawToDoRow(ActionItem item, DateTimeOffset now)
    {
        var entry = item.Entry;
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var name = plugin.Store.Characters.Find(entry.CharacterId)?.Name ?? "Unknown character";
        var address = $"{ShortDistrict(entry.District)} · Ward {entry.Ward} · Plot {entry.Plot}";
        var due = item.DueAt is { } at ? TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local) : (DateTimeOffset?)null;
        var (title, detail, colour) = item.Kind switch
        {
            ActionKind.ClaimPlot => ("Claim your plot", $"Claim deadline in {AlertMessages.Countdown(item.DueAt!.Value - now)} · {name}", Theme.Danger),
            ActionKind.CollectRefund => ($"Collect your {Gil.Short(entry.Deposit)} refund", $"From the placard, before {due:ddd d MMM} · {name}", Theme.Caution),
            ActionKind.CheckResult => ("Check your result", $"Results are out: look at the placard · {name}", Theme.Muted),
            _ => ("Record the result", $"The cycle ended without a result · {name}", Theme.Faint),
        };

        // Right: Travel, or who has to log in for it, then Won / Not won while a result is wanted, otherwise the result and •••.
        var trip = Trip.For(entry);
        var wantsResult = item.Kind is ActionKind.CheckResult or ActionKind.RecordResult;
        var (pill, pillColour) = StatusPill(entry, LotteryPhase.Results);
        var resultWidth = wantsResult
            ? ImGui.CalcTextSize("Won").X + ImGui.CalcTextSize("Not won").X + (style.FramePadding.X * 4) + style.ItemSpacing.X
            : Widgets.PillWidth(pill) + ImGui.GetFrameHeight() + style.ItemSpacing.X;
        var others = trip is null ? resultWidth : resultWidth + style.ItemSpacing.X;

        var start = ImGui.GetCursorPosY();
        var twoLines = (ImGui.GetTextLineHeight() * 2) + style.ItemSpacing.Y;
        ImGui.SetCursorPosY(start + ((twoLines - ImGui.GetTextLineHeight()) / 2));
        var textX = ImGui.GetCursorPosX() + (ImGui.GetTextLineHeight() * 1.15f) + (10 * scale);
        Widgets.DistrictIcon(entry.District);

        // At a large UI scale or in a narrow window the words and the buttons don't fit side by side: the address takes a
        // line of its own, and if that isn't enough the buttons go under the words, so they are never cut off (QA on PR 90).
        // The words start their own line instead of following the icon with SameLine: that would keep the icon's lower line,
        // and the address and the detail would sit below where they belong.
        ImGui.SetCursorPos(new Vector2(textX, start));
        var room = ImGui.GetContentRegionAvail().X;
        var oneLine = ImGui.CalcTextSize(title + " · " + address).X;
        var detailWidth = ImGui.CalcTextSize(detail).X;
        var addressBeside = true;
        var (beside, brief) = PlaceActions(trip, Math.Max(oneLine, detailWidth), others, room);
        if (!beside)
        {
            (beside, brief) = PlaceActions(trip, Math.Max(Math.Max(ImGui.CalcTextSize(title).X, ImGui.CalcTextSize(address).X), detailWidth), others, room);
            addressBeside = !beside && oneLine <= room;
        }

        var actionsWidth = others + (trip is null ? 0 : TripWidth(trip, brief));
        using (ImRaii.Group())
        {
            ImGui.TextColored(Theme.Text, title);
            if (addressBeside)
            {
                ImGui.SameLine(0, 0);
            }

            ImGui.TextColored(Theme.Muted, addressBeside ? " · " + address : address);
            CopyAddressOnClick(entry.District, entry.Ward, entry.Plot);
            var shownDetail = FitText(detail, room);
            ImGui.TextColored(colour, shownDetail);
            if (shownDetail != detail && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(detail);
            }
        }

        var textHeight = ImGui.GetItemRectSize().Y;
        var mid = beside ? start + ((textHeight - ImGui.GetFrameHeight()) / 2) : start + textHeight + style.ItemSpacing.Y;
        ImGui.SetCursorPos(new Vector2(beside ? textX + room - actionsWidth : textX, mid));
        if (trip is not null)
        {
            if (DrawTrip(trip, $"##todo-travel-{entry.Id}", brief, TravelLook.Filled, PlotTip) is { } why)
            {
                Widgets.Tooltip(why);
            }

            ImGui.SameLine();
            ImGui.SetCursorPosY(mid);
        }

        if (wantsResult)
        {
            if (ImGui.Button($"Won##todo-{entry.Id}"))
            {
                plugin.Store.Entries.SetOutcome(entry.Id, EntryOutcome.Won);
                plugin.Store.Save();
            }

            ImGui.SameLine();
            ImGui.SetCursorPosY(mid);
            if (ImGui.Button($"Not won##todo-{entry.Id}"))
            {
                plugin.Store.Entries.SetOutcome(entry.Id, EntryOutcome.Lost);
                plugin.Store.Save();
            }
        }
        else
        {
            ImGui.SetCursorPosY(mid + ((ImGui.GetFrameHeight() - ImGui.GetTextLineHeight()) / 2));
            Widgets.Pill(pill, pillColour);
            ImGui.SameLine();
            ImGui.SetCursorPosY(mid);
            DrawMoreButton(entry);
        }

        ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), start + textHeight + style.ItemSpacing.Y));
    }

    /// <summary>
    /// This cycle's entries as a table (mock-up B): plot, deposit, entries with the count's age, chance with how much to
    /// trust it, and the status. Won / Not won are marked from the To do card once results are out, never during entries.
    /// </summary>
    private void DrawThisCycle(List<LotteryEntry> current, int allCount, LotteryState state, DateTimeOffset now)
    {
        var line = ImGui.GetTextLineHeightWithSpacing();
        var rows = current.Select(e => EntryRow.Of(this, e, now, state)).ToList();
        AutoCard("##lottery-cycle", Theme.Surface, () =>
        {
            string? note = null;
            string? info = null;
            if (current.Count > 0)
            {
                var deposited = current.Sum(e => e.Deposit);
                note = $"{current.Count} {(current.Count == 1 ? "entry" : "entries")} · {Gil.Short(deposited)} gil deposited";
                var waiting = rows.Where(r => r.Entry.Outcome == EntryOutcome.Entered).ToList();
                if (waiting.Count > 1 && EntryStage.AtLeastOneWins(waiting.Select(r => r.Chance).ToList()) is { } any)
                {
                    note += $" · chance at least one wins {OddsFormat.Percent(any)}";
                }

                info = "Chances use your submitted entries. A wavy mark before a chance means it is a rough estimate: there isn't enough history for this plot yet."
                    + "\nClick an address to open the plot. ••• holds Open plot details, Correct the result and Delete.";
            }

            DashCardTitle("This cycle", note, info, null);
            if (current.Count == 0)
            {
                ImGui.TextColored(Theme.Faint, allCount == 0
                    ? "Nothing recorded yet. EstateKeeper tracks each entry's deposit, result, claim deadline and refund window."
                    : state.Phase == LotteryPhase.Entry ? "No entries this cycle yet." : "No entries this cycle.");
                return;
            }

            DrawCycleTable(rows, state);
        }, estimate: Widgets.CardHeightFor(line * (1.6f + (Math.Max(1, current.Count) * 2.4f) + (current.Count > 0 ? 1.2f : 0))));
    }

    private void DrawCycleTable(List<EntryRow> rows, LotteryState state)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var wide = ImGui.GetContentRegionAvail().X >= 700 * scale;
        var columns = wide ? 5 : 3;
        using var table = ImRaii.Table("##lottery-cycle-table", columns, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX);
        if (!table)
        {
            return;
        }

        ImGui.TableSetupColumn("Plot", ImGuiTableColumnFlags.WidthStretch, 3f);
        if (wide)
        {
            ImGui.TableSetupColumn("Deposit", ImGuiTableColumnFlags.WidthStretch, 1.1f);
            ImGui.TableSetupColumn("Entries", ImGuiTableColumnFlags.WidthStretch, 1.1f);
        }

        ImGui.TableSetupColumn("Chance", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableSetupColumn("##status", ImGuiTableColumnFlags.WidthFixed, StatusColumnWidth());
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextColored(Theme.Faint, "Plot");
        if (wide)
        {
            ImGui.TableNextColumn();
            RightText("Deposit", Theme.Faint);
            ImGui.TableNextColumn();
            RightText("Entries", Theme.Faint);
        }

        ImGui.TableNextColumn();
        RightText("Chance", Theme.Faint);
        ImGui.TableNextColumn();

        foreach (var row in rows)
        {
            var entry = row.Entry;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var focused = BeginFocus(NavTarget.EntryKey(entry.Id));
            DrawCyclePlot(entry, wide);

            var waiting = entry.Outcome == EntryOutcome.Entered;
            if (wide)
            {
                ImGui.TableNextColumn();
                RightText(Gil.Short(entry.Deposit), Theme.Text);
                FitRightText(DepositNote(EntryStage.DepositOf(entry.Outcome, state.Cycle, state.At), forThisCycle: true), Theme.Faint);

                ImGui.TableNextColumn();
                if (waiting && row.Count is { } n)
                {
                    var count = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    var stale = row.Stale ? " stale" : string.Empty;
                    var x = ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(count + stale).X);
                    ImGui.SetCursorPosX(x);
                    ImGui.TextColored(Theme.Text, count);
                    if (stale.Length > 0)
                    {
                        ImGui.SameLine(0, 0);
                        ImGui.TextColored(Theme.Caution, stale);
                    }

                    if (row.Age is { } age)
                    {
                        var ageColour = age > TimeSpan.FromDays(1) ? Theme.Bad : row.Stale ? Theme.Caution : Theme.Faint;
                        var counted = "counted " + ShortAge(age);
                        if (ClockAgeWidth(counted) <= ImGui.GetContentRegionAvail().X)
                        {
                            ClockAge(counted, ageColour, rightAlign: true);
                        }
                        else
                        {
                            FitRightText(ShortAge(age), ageColour);
                        }
                    }
                }
                else if (waiting)
                {
                    RightText("—", Theme.Faint);
                    FitRightText("no count yet", Theme.Faint);
                }
            }

            ImGui.TableNextColumn();
            DrawCycleChance(row, state);

            ImGui.TableNextColumn();
            var (pill, colour) = StatusPill(entry, state.Phase);
            var pillX = ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - Widgets.PillWidth(pill));
            ImGui.SetCursorPosX(pillX);
            Widgets.Pill(pill, colour);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight()));
            DrawMoreButton(entry);
            EndFocus(focused);
        }
    }

    /// <summary>The plot cell: icon, "District · Ward · Plot ›" (opens the plot), then size, ownership and who entered.</summary>
    private void DrawCyclePlot(LotteryEntry entry, bool wide)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorPosY();
        var twoLines = (ImGui.GetTextLineHeight() * 2) + ImGui.GetStyle().ItemSpacing.Y;
        ImGui.SetCursorPosY(start + ((twoLines - ImGui.GetTextLineHeight()) / 2));
        Widgets.DistrictIcon(entry.District);
        ImGui.SameLine(0, 10 * scale);
        ImGui.SetCursorPosY(start);
        using (ImRaii.Group())
        {
            // The address is the link (a "›" after it sat below the baseline in the game font, QA on PR 68).
            ImGui.TextColored(Theme.Text, $"{ShortDistrict(entry.District)} · Ward {entry.Ward} · Plot {entry.Plot}");
            if (ClickArea(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), "Open this plot's details"))
            {
                Navigate(NavTarget.Plot(entry.World, entry.District, entry.Ward, entry.Plot));
            }

            var character = plugin.Store.Characters.Find(entry.CharacterId)?.Name ?? "Unknown character";
            var details = $"{entry.Size} · {HousingInfo.Name(entry.Buyer)} · {character}" + (wide ? string.Empty : $" · {Gil.Short(entry.Deposit)}");
            if (ImGui.CalcTextSize(details).X > ImGui.GetContentRegionAvail().X)
            {
                details = $"{entry.Size} · {(entry.Buyer == BuyerType.FreeCompany ? "FC" : "Personal")} · {character}" + (wide ? string.Empty : $" · {Gil.Short(entry.Deposit)}");
            }

            ImGui.TextColored(Theme.Faint, details);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"{entry.Size} · {HousingInfo.Name(entry.Buyer)} · entered by {character} · {Gil.Short(entry.Deposit)} deposit");
            }
        }
    }

    /// <summary>The chance cell: the chance (with a drawn tilde when rough) over how much to trust it.</summary>
    private void DrawCycleChance(EntryRow row, LotteryState state)
    {
        if (row.Entry.Outcome != EntryOutcome.Entered)
        {
            return;
        }

        if (row.Chance is not { } chance)
        {
            RightText("—", Theme.Faint);
            FitRightText("no chance yet", Theme.Faint);
            return;
        }

        var text = OddsFormat.Percent(chance);
        var width = ImGui.CalcTextSize(text).X + (row.Rough ? Widgets.TildeWidth() : 0);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - width));
        if (row.Rough)
        {
            Widgets.Tilde(Theme.Prediction);
            ImGui.SameLine(0, 0);
        }

        ImGui.TextColored(Theme.Prediction, text);
        if (row.Low is { } low && row.High is { } high && ImGui.IsItemHovered())
        {
            Widgets.Tooltip($"Likely {OddsFormat.Percent(low).TrimEnd('%')}–{OddsFormat.Percent(high)}");
        }

        var (label, dot) = ConfidenceWords(row.Level, state.Phase);
        var scale = ImGuiHelpers.GlobalScale;
        var dotSize = 6 * scale;
        // Too narrow for the words: just the dot, with the words in its hover.
        var showLabel = ImGui.CalcTextSize(label).X + dotSize + (4 * scale) <= ImGui.GetContentRegionAvail().X;
        var labelWidth = showLabel ? ImGui.CalcTextSize(label).X + dotSize + (4 * scale) : dotSize;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - labelWidth));
        var at = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddCircleFilled(at + new Vector2(dotSize / 2, ImGui.GetTextLineHeight() / 2), dotSize / 2, ImGui.GetColorU32(dot));
        if (showLabel)
        {
            ImGui.SetCursorScreenPos(at + new Vector2(dotSize + (4 * scale), 0));
            ImGui.TextColored(Theme.Faint, label);
        }
        else
        {
            ImGui.Dummy(new Vector2(dotSize, ImGui.GetTextLineHeight()));
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(label);
            }
        }
    }

    /// <summary>The status pill: waiting for the draw during entries, then the result and what's left to do.</summary>
    private static (string Text, Vector4 Colour) StatusPill(LotteryEntry entry, LotteryPhase phase) => entry.Outcome switch
    {
        EntryOutcome.Entered when phase == LotteryPhase.Entry => ("Waiting for draw", Theme.Accent),
        EntryOutcome.Entered => ("Check the placard", Theme.Caution),
        EntryOutcome.Won => ("Won", Theme.Good),
        EntryOutcome.Lost => ("Not won", Theme.Muted),
        EntryOutcome.Claimed => ("Claimed", Theme.Good),
        EntryOutcome.Forfeited => ("Not claimed", Theme.Danger),
        EntryOutcome.Refunded => ("✓ Refunded", Theme.Good),
        _ => (OutcomeLabel(entry.Outcome), Theme.Muted),
    };

    private static float StatusColumnWidth() =>
        new[] { "Waiting for draw", "Check the placard", "✓ Refunded", "Not claimed" }.Max(Widgets.PillWidth);

    /// <summary>What happened to the deposit, in words.</summary>
    private static string DepositNote(DepositState state, bool forThisCycle) => state switch
    {
        DepositState.Held => forThisCycle ? "refunded if not won" : "held",
        DepositState.ClaimDue => forThisCycle ? "paid when you claim" : "Not marked claimed",
        DepositState.PaidForPlot => forThisCycle ? "paid for the plot" : "Paid for plot",
        DepositState.HalfKept => forThisCycle ? "half kept as a fee" : "Half kept as a fee",
        DepositState.RefundDue => forThisCycle ? "refund waiting" : "Not collected yet",
        DepositState.Refunded => forThisCycle ? "refunded" : "✓ Refunded",
        DepositState.RefundExpired => forThisCycle ? "refund expired" : "Refund expired",
        _ => string.Empty,
    };

    private static Vector4 DepositColour(DepositState state) => state switch
    {
        DepositState.Refunded => Theme.Good,
        DepositState.RefundDue or DepositState.ClaimDue => Theme.Caution,
        DepositState.HalfKept => Theme.Danger,
        DepositState.RefundExpired => Theme.Faint,
        _ => Theme.Text,
    };

    /// <summary>Right-aligned text that never spills out of its column: cut with "…" when it doesn't fit, whole in the hover.</summary>
    private static void FitRightText(string text, Vector4 colour)
    {
        var avail = ImGui.GetContentRegionAvail().X;
        var shown = text;
        if (ImGui.CalcTextSize(shown).X > avail)
        {
            while (shown.Length > 1 && ImGui.CalcTextSize(shown + "…").X > avail)
            {
                shown = shown[..^1];
            }

            shown = shown.TrimEnd() + "…";
        }

        RightText(shown, colour);
        if (shown != text && ImGui.IsItemHovered())
        {
            Widgets.Tooltip(text);
        }
    }

    private void DrawMoreButton(LotteryEntry entry)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        if (Widgets.IconButton($"##more-{entry.Id}", FontAwesomeIcon.EllipsisH))
        {
            ImGui.OpenPopup($"##entry-menu-{entry.Id}");
        }

        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
        {
            // An icon-only button says what it does on hover (phase 6).
            Widgets.Tooltip("More: open the plot, correct the result or delete");
        }
        DrawEntryMenu(entry);
    }

    /// <summary>
    /// The ••• menu (and right-click menu in History): the next step when one is due (mark claimed, mark refunded), open
    /// the plot, correct the result to anything else, or delete the record.
    /// </summary>
    private void DrawEntryMenu(LotteryEntry entry)
    {
        using var popup = ImRaii.Popup($"##entry-menu-{entry.Id}");
        if (!popup)
        {
            return;
        }

        var ledger = plugin.Store.Entries;
        (EntryOutcome Outcome, string Label)[] steps = entry.Outcome switch
        {
            EntryOutcome.Won => new[] { (EntryOutcome.Claimed, "Mark claimed"), (EntryOutcome.Forfeited, "Mark not claimed in time") },
            EntryOutcome.Lost => [(EntryOutcome.Refunded, "Mark refunded")],
            _ => [],
        };
        foreach (var (outcome, label) in steps)
        {
            if (ImGui.Selectable($"{label}##{entry.Id}-step-{outcome}"))
            {
                ledger.SetOutcome(entry.Id, outcome);
                plugin.Store.Save();
            }
        }

        if (ImGui.Selectable($"Open plot details##{entry.Id}-open"))
        {
            Navigate(NavTarget.Plot(entry.World, entry.District, entry.Ward, entry.Plot));
        }

        if (ImGui.BeginMenu($"Correct the result##{entry.Id}-correct"))
        {
            foreach (var outcome in EntryStage.Corrections(entry.Outcome))
            {
                if (ImGui.Selectable($"{CorrectionLabel(outcome)}##{entry.Id}-set-{outcome}"))
                {
                    ledger.Correct(entry.Id, outcome);
                    plugin.Store.Save();
                }
            }

            ImGui.EndMenu();
        }

        // Delete asks once more (QA on PR 68): it sits next to Correct and can't be undone.
        ImGui.Separator();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Danger);
        if (ImGui.BeginMenu($"Delete this record##{entry.Id}-delete"))
        {
            ImGui.PopStyleColor();
            ImGui.TextColored(Theme.Muted, "This can't be undone.");
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Danger);
            if (ImGui.Selectable($"Yes, delete it##{entry.Id}-delete-yes"))
            {
                ledger.Remove(entry.Id);
                plugin.Store.Save();
            }

            ImGui.EndMenu();
        }

        ImGui.PopStyleColor();
    }

    private static string CorrectionLabel(EntryOutcome outcome) => outcome switch
    {
        EntryOutcome.Entered => "Waiting for the draw",
        EntryOutcome.Won => "Won, not claimed yet",
        EntryOutcome.Lost => "Not won, refund not collected",
        EntryOutcome.Claimed => "Won and claimed",
        EntryOutcome.Forfeited => "Won, not claimed in time",
        EntryOutcome.Refunded => "Not won, refunded",
        _ => outcome.ToString(),
    };

    /// <summary>
    /// Earlier cycles, newest first (mock-up B): the draw result and what happened to the deposit in their own columns,
    /// with character and ownership filters shown only when there's more than one of either.
    /// </summary>
    private void DrawHistory(List<LotteryEntry> earlier, DateTimeOffset now)
    {
        var line = ImGui.GetTextLineHeightWithSpacing();
        var characters = earlier.Select(e => e.CharacterId).Distinct().ToList();
        var buyers = earlier.Select(e => e.Buyer).Distinct().ToList();
        if (historyCharacter is { } c && !characters.Contains(c))
        {
            historyCharacter = null;
        }

        if (historyBuyer is { } b && !buyers.Contains(b))
        {
            historyBuyer = null;
        }

        var shown = EntryStage.Filter(earlier, historyCharacter, historyBuyer).ToList();
        AutoCard("##lottery-history", Theme.Surface, () =>
        {
            var scale = ImGuiHelpers.GlobalScale;
            using (plugin.Fonts.Stat.Push())
            {
                ImGui.TextColored(Theme.Text, "History");
            }

            var middle = ImGui.GetItemRectMin().Y + (ImGui.GetItemRectSize().Y / 2);
            var cycles = shown.Select(e => e.CycleStart).Distinct().Count();
            var note = shown.Count == 0 ? null : $"· {shown.Count} {(shown.Count == 1 ? "entry" : "entries")} in {cycles} {(cycles == 1 ? "cycle" : "cycles")}";

            // The filters, right-aligned on the title line; the note gives way first.
            var characterLabel = historyCharacter is { } id ? plugin.Store.Characters.Find(id)?.Name ?? "Unknown character" : "All characters";
            var buyerLabel = historyBuyer switch
            {
                BuyerType.Personal => "Personal",
                BuyerType.FreeCompany => "Free Company",
                _ => "Personal + FC",
            };
            var comboWidth = (string text) => ImGui.CalcTextSize(text).X + ImGui.GetFrameHeight() + (ImGui.GetStyle().FramePadding.X * 2);
            var filtersWidth = (characters.Count > 1 ? comboWidth(characterLabel) + ImGui.GetStyle().ItemSpacing.X : 0)
                + (buyers.Count > 1 ? comboWidth(buyerLabel) + ImGui.GetStyle().ItemSpacing.X : 0);
            var free = Widgets.FreeAfterLastItem();
            if (note is not null && ImGui.CalcTextSize(note).X + (8 * scale) + filtersWidth <= free)
            {
                ImGui.SameLine(0, 8 * scale);
                ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, middle - (ImGui.GetTextLineHeight() / 2)));
                ImGui.TextColored(Theme.Faint, note);
            }

            if (filtersWidth > 0)
            {
                var onTitle = filtersWidth <= Widgets.FreeAfterLastItem();
                if (onTitle)
                {
                    Widgets.SameLineRight(filtersWidth - ImGui.GetStyle().ItemSpacing.X);
                    ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, middle - (ImGui.GetFrameHeight() / 2)));
                }

                if (characters.Count > 1)
                {
                    ImGui.SetNextItemWidth(comboWidth(characterLabel));
                    using (var combo = ImRaii.Combo("##history-character", characterLabel))
                    {
                        if (combo)
                        {
                            if (ImGui.Selectable("All characters", historyCharacter is null))
                            {
                                historyCharacter = null;
                            }

                            foreach (var character in characters)
                            {
                                var name = plugin.Store.Characters.Find(character)?.Name ?? "Unknown character";
                                if (ImGui.Selectable($"{name}##history-{character}", historyCharacter == character))
                                {
                                    historyCharacter = character;
                                }
                            }
                        }
                    }

                    if (buyers.Count > 1)
                    {
                        ImGui.SameLine();
                    }
                }

                if (buyers.Count > 1)
                {
                    ImGui.SetNextItemWidth(comboWidth(buyerLabel));
                    using var combo = ImRaii.Combo("##history-buyer", buyerLabel);
                    if (combo)
                    {
                        if (ImGui.Selectable("Personal + FC", historyBuyer is null))
                        {
                            historyBuyer = null;
                        }

                        if (ImGui.Selectable("Personal", historyBuyer == BuyerType.Personal))
                        {
                            historyBuyer = BuyerType.Personal;
                        }

                        if (ImGui.Selectable("Free Company", historyBuyer == BuyerType.FreeCompany))
                        {
                            historyBuyer = BuyerType.FreeCompany;
                        }
                    }
                }
            }

            ImGuiHelpers.ScaledDummy(2f);
            if (earlier.Count == 0)
            {
                ImGui.TextColored(Theme.Faint, "Earlier cycles show here with their results once this one ends.");
                return;
            }

            if (shown.Count == 0)
            {
                ImGui.TextColored(Theme.Faint, "No entries match these filters.");
                return;
            }

            DrawHistoryTable(shown, now);
        }, estimate: Widgets.CardHeightFor(line * (earlier.Count == 0 ? 2.4f : 2.8f + (shown.Count * 1.15f))));
    }

    /// <summary>Cycle, plot, who, deposit, result, refund / claim. Right-click a row's result to correct or delete it.</summary>
    private void DrawHistoryTable(List<LotteryEntry> shown, DateTimeOffset now)
    {
        var wide = ImGui.GetContentRegionAvail().X >= 640 * ImGuiHelpers.GlobalScale;
        var headers = wide
            ? new[] { "Cycle", "Plot", "Character", "Deposit", "Result", "Refund / claim" }
            : new[] { "Cycle", "Plot", "Deposit", "Result", "Refund / claim" };
        var weights = wide ? new[] { 0.7f, 3f, 1.3f, 0.8f, 0.9f, 1.4f } : new[] { 0.7f, 2.6f, 0.8f, 0.9f, 1.4f };
        using var table = ImRaii.Table("##lottery-history-table", headers.Length, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.RowBg);
        if (!table)
        {
            return;
        }

        for (var i = 0; i < headers.Length; i++)
        {
            ImGui.TableSetupColumn(headers[i], ImGuiTableColumnFlags.WidthStretch, weights[i]);
        }

        ImGui.TableNextRow();
        foreach (var header in headers)
        {
            ImGui.TableNextColumn();
            if (header == "Deposit")
            {
                RightText(header, Theme.Faint);
            }
            else
            {
                ImGui.TextColored(Theme.Faint, header);
            }
        }

        foreach (var entry in shown)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var rowMin = ImGui.GetCursorScreenPos();
            var cycle = plugin.Store.Entries.CycleOf(entry);
            var closed = TimeZoneInfo.ConvertTime(cycle.ResultsStartAt, TimeZoneInfo.Local);
            ImGui.TextColored(Theme.Muted, $"{closed:d MMM}");
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"Entries closed {closed:dddd d MMMM yyyy}");
            }

            var character = plugin.Store.Characters.Find(entry.CharacterId)?.Name ?? "Unknown character";
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Text, $"{ShortDistrict(entry.District)} · Ward {entry.Ward} · Plot {entry.Plot}");
            CopyAddressOnClick(entry.District, entry.Ward, entry.Plot);
            ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
            ImGui.TextColored(Theme.Faint, $"· {entry.Size}");
            if (!wide && ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"Entered by {character} · {HousingInfo.Name(entry.Buyer)}");
            }

            if (wide)
            {
                ImGui.TableNextColumn();
                ImGui.TextColored(Theme.Muted, character);
            }

            ImGui.TableNextColumn();
            RightText(Gil.Short(entry.Deposit), Theme.Muted);

            ImGui.TableNextColumn();
            var result = EntryStage.ResultOf(entry.Outcome);
            var (resultText, resultColour) = result switch
            {
                DrawResult.Won => ("Won", Theme.Good),
                DrawResult.NotWon => ("Not won", Theme.Text),
                _ => ("No result", Theme.Faint),
            };
            ImGui.TextColored(resultColour, resultText);

            ImGui.TableNextColumn();
            var deposit = EntryStage.DepositOf(entry.Outcome, cycle, now);
            ImGui.TextColored(DepositColour(deposit), deposit == DepositState.Held ? "Result not recorded" : DepositNote(deposit, forThisCycle: false));

            // Right-click anywhere on the row (QA on PR 68: only two cells used to respond).
            var rowMax = new Vector2(ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X, ImGui.GetItemRectMax().Y);
            var rowHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows) && ImGui.IsMouseHoveringRect(rowMin, rowMax, false)
                && !ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId);
            if (rowHovered && !ImGui.IsAnyItemHovered())
            {
                Widgets.Tooltip("Right-click to correct the result or delete this record");
            }

            if (rowHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            {
                ImGui.OpenPopup($"##entry-menu-{entry.Id}");
            }

            DrawEntryMenu(entry);
        }
    }

    /// <summary>
    /// Lifetime stats as one quiet row (mock-up B): entries and cycles, won, not won, win rate of decided entries, entries
    /// still awaiting a result, and gil refunded. The per-character split is in the ⓘ.
    /// </summary>
    private void DrawLifetime(IReadOnlyList<LotteryEntry> all)
    {
        var record = EntryRecord.Of(all);
        var byCharacter = all.GroupBy(e => e.CharacterId).ToList();
        string? info = null;
        if (byCharacter.Count > 1)
        {
            info = string.Join('\n', byCharacter.Select(g =>
            {
                var r = EntryRecord.Of(g);
                var name = plugin.Store.Characters.Find(g.Key)?.Name ?? "Unknown character";
                return $"{name}: {r.Won} won · {r.Lost} not won" + (r.WinRate is { } rate ? $" · {rate:P0}" : string.Empty);
            }));
        }

        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        AutoCard("##lottery-lifetime", Theme.Surface, () =>
        {
            var scale = ImGuiHelpers.GlobalScale;
            ImGui.TextColored(Theme.Muted, "LIFETIME");
            if (historyCharacter is not null || historyBuyer is not null)
            {
                ImGui.SameLine(0, 10 * scale);
                ImGui.TextColored(Theme.Faint, "· all entries, not filtered");
            }

            if (record.LossStreak >= 2)
            {
                ImGui.SameLine(0, 10 * scale);
                ImGui.TextColored(Theme.Faint, $"· {record.LossStreak} not won in a row");
            }

            if (info is not null)
            {
                const string PerCharacter = "per character";
                var width = ImGui.CalcTextSize(PerCharacter).X + (20 * scale);
                if (Widgets.FreeAfterLastItem() >= width)
                {
                    Widgets.SameLineRight(width);
                    using (ImRaii.PushFont(UiBuilder.IconFont))
                    {
                        ImGui.TextColored(Theme.Faint, FontAwesomeIcon.InfoCircle.ToIconString());
                    }

                    var hovered = ImGui.IsItemHovered();
                    ImGui.SameLine(0, 4 * scale);
                    ImGui.TextColored(Theme.Faint, PerCharacter);
                    if (hovered || ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip(info);
                    }
                }
            }

            var figures = new List<(string Label, string Value, string? Suffix, Vector4 Colour)>
            {
                ("Entries", (record.Decided + record.Pending).ToString(invariant), $"in {record.Cycles} {(record.Cycles == 1 ? "cycle" : "cycles")}", Theme.Text),
                ("Won", record.Won.ToString(invariant), null, Theme.Good),
                ("Not won", record.Lost.ToString(invariant), null, Theme.Text),
                ("Win rate", record.WinRate is { } rate ? $"{rate:P0}" : "—", record.Decided > 0 ? $"of {record.Decided} decided" : null, Theme.Text),
                ("Awaiting result", record.Pending.ToString(invariant), null, Theme.Text),
                ("Gil refunded", Gil.Short(record.GilRefunded), null, Theme.Text),
            };
            var gap = 30 * scale;
            for (var i = 0; i < figures.Count; i++)
            {
                var (label, value, suffix, colour) = figures[i];
                float valueWidth;
                using (plugin.Fonts.Stat.Push())
                {
                    valueWidth = ImGui.CalcTextSize(value).X;
                }

                var width = Math.Max(ImGui.CalcTextSize(label).X, valueWidth + (suffix is null ? 0 : ImGui.CalcTextSize(suffix).X + (5 * scale)));
                if (i > 0)
                {
                    if (Widgets.FreeAfterLastItem() >= width + gap)
                    {
                        ImGui.SameLine(0, gap);
                    }
                    else
                    {
                        ImGuiHelpers.ScaledDummy(2f);
                    }
                }

                using (ImRaii.Group())
                {
                    ImGui.TextColored(Theme.Muted, label);
                    using (plugin.Fonts.Stat.Push())
                    {
                        ImGui.TextColored(colour, value);
                    }

                    if (suffix is not null)
                    {
                        var bottom = ImGui.GetItemRectMax().Y;
                        ImGui.SameLine(0, 5 * scale);
                        ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, bottom - ImGui.GetTextLineHeight() - (2 * scale)));
                        ImGui.TextColored(Theme.Faint, suffix);
                    }
                }

                if (label == "Win rate" && ImGui.IsItemHovered())
                {
                    Widgets.Tooltip("Only entries with a result count. Entries still waiting for the draw are left out.");
                }
            }
        }, estimate: Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 3.4f));
    }

    private void DrawEntryForm(DateTimeOffset now)
    {
        var d = draft!;
        Widgets.Card("##entry-form", ImGui.GetFrameHeightWithSpacing() * 8.6f, () =>
        {
            ImGui.TextColored(Theme.Text, "Record an entry");
            ImGuiHelpers.ScaledDummy(2f);

            var labelWidth = 90 * ImGuiHelpers.GlobalScale;
            var characters = plugin.Store.Characters.All;

            FormLabel("Character", labelWidth);
            var selected = characters.FirstOrDefault(c => c.ContentId == d.CharacterId);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##character", selected?.Name ?? "Choose a character"))
            {
                foreach (var c in characters)
                {
                    if (ImGui.Selectable($"{c.Name}  ({c.HomeWorldName})##{c.ContentId}", c.ContentId == d.CharacterId))
                    {
                        d.CharacterId = c.ContentId;
                        d.World = c.HomeWorldName;
                    }
                }

                ImGui.EndCombo();
            }

            FormLabel("District", labelWidth);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##district", HousingInfo.Name(d.District)))
            {
                foreach (var district in Enum.GetValues<ResidentialDistrict>())
                {
                    if (ImGui.Selectable(HousingInfo.Name(district), district == d.District))
                    {
                        d.District = district;
                    }
                }

                ImGui.EndCombo();
            }

            FormLabel("Ward / Plot", labelWidth);
            var half = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2;
            ImGui.SetNextItemWidth(half);
            ImGui.InputInt("##ward", ref d.Ward);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(half);
            ImGui.InputInt("##plot", ref d.Plot);
            d.Ward = Math.Clamp(d.Ward, 1, HousingInfo.Wards);
            d.Plot = Math.Clamp(d.Plot, 1, HousingInfo.PlotsPerWard);

            FormLabel("Size", labelWidth);
            ImGui.SetNextItemWidth(half);
            if (ImGui.BeginCombo("##size", d.Size.ToString()))
            {
                foreach (var size in Enum.GetValues<PlotSize>())
                {
                    if (ImGui.Selectable(size.ToString(), size == d.Size))
                    {
                        if (d.Deposit == HousingInfo.TypicalPrice(d.Size))
                        {
                            d.Deposit = HousingInfo.TypicalPrice(size);
                        }

                        d.Size = size;
                    }
                }

                ImGui.EndCombo();
            }

            ImGui.SameLine();
            ImGui.SetNextItemWidth(half);
            if (ImGui.BeginCombo("##buyer", HousingInfo.Name(d.Buyer)))
            {
                foreach (var buyer in Enum.GetValues<BuyerType>())
                {
                    if (ImGui.Selectable(HousingInfo.Name(buyer), buyer == d.Buyer))
                    {
                        d.Buyer = buyer;
                    }
                }

                ImGui.EndCombo();
            }

            FormLabel("Deposit (gil)", labelWidth);
            ImGui.SetNextItemWidth(-1);
            var deposit = d.Deposit.ToString();
            if (ImGui.InputText("##deposit", ref deposit, 12) && long.TryParse(deposit.Replace(",", string.Empty), out var parsed))
            {
                d.Deposit = parsed;
            }

            ImGuiHelpers.ScaledDummy(2f);
            if (entryError is not null)
            {
                ImGui.TextColored(Theme.Danger, entryError);
            }

            if (Widgets.PrimaryButton("Save entry"))
            {
                SaveDraft(d, now);
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                draft = null;
                entryError = null;
            }
        });
    }

    private static void FormLabel(string label, float width)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, label);
        ImGui.SameLine(width);
    }

    private void SaveDraft(EntryDraft d, DateTimeOffset now)
    {
        if (d.CharacterId == 0)
        {
            entryError = "Choose the character who entered.";
            return;
        }

        try
        {
            plugin.Store.Entries.Add(
                new LotteryEntry
                {
                    CharacterId = d.CharacterId,
                    World = d.World,
                    District = d.District,
                    Ward = d.Ward,
                    Plot = d.Plot,
                    Size = d.Size,
                    Buyer = d.Buyer,
                    Deposit = d.Deposit,
                },
                now);
            plugin.Store.Save();
            draft = null;
            entryError = null;
        }
        catch (InvalidOperationException ex)
        {
            entryError = ex.Message;
        }
    }

    /// <summary>The values being typed into the entry form.</summary>
    private sealed class EntryDraft
    {
        public ulong CharacterId;
        public string World = string.Empty;
        public ResidentialDistrict District;
        public int Ward = 1;
        public int Plot = 1;
        public PlotSize Size;
        public BuyerType Buyer;
        public long Deposit = HousingInfo.TypicalPrice(PlotSize.Small);

        public static EntryDraft For(Plugin plugin, ulong currentCharacter)
        {
            var character = plugin.Store.Characters.Find(currentCharacter);
            return new EntryDraft
            {
                CharacterId = character?.ContentId ?? 0,
                World = character?.HomeWorldName ?? string.Empty,
            };
        }
    }
}
