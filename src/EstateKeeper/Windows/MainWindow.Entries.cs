using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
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
    /// The Lottery tab (mock-up B, Renomaly's refinement, 2026-12-20): Record an entry, a To do card while a claim or
    /// refund is due, this cycle's entries as a table, the history of earlier cycles with the draw result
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
        DrawRecordRow(state, todo.Count);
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
    /// Record an entry, above everything else while entries are open. The header says how long they stay open, and the
    /// To do card what's left to do once results are out.
    /// </summary>
    private void DrawRecordRow(LotteryState state, int todo)
    {
        if (state.Phase == LotteryPhase.Results)
        {
            if (todo == 0)
            {
                Widgets.Hint($"You can record entries from {TimeZoneInfo.ConvertTime(state.Cycle.EndsAt, TimeZoneInfo.Local):ddd d MMM}.");
                ImGuiHelpers.ScaledDummy(2f);
            }

            return;
        }

        if (draft is not null)
        {
            return;
        }

        if (Widgets.PrimaryButton("+ Record an entry"))
        {
            draft = EntryDraft.For(plugin, Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0);
            entryError = null;
        }

        const string Hint = "or open the plot's placard in game";
        if (Widgets.FreeAfterLastItem() >= ImGui.CalcTextSize(Hint).X)
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Muted, Hint);
        }

        ImGuiHelpers.ScaledDummy(2f);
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
        var address = HousingInfo.Address(entry.District, entry.Ward, entry.Plot);
        var due = item.DueAt is { } at ? TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local) : (DateTimeOffset?)null;
        var (title, detail, colour) = item.Kind switch
        {
            ActionKind.ClaimPlot => ("Claim your plot", $"{name}, claim deadline in {AlertMessages.Countdown(item.DueAt!.Value - now)}", Theme.Danger),
            ActionKind.CollectRefund => ($"Collect your {Gil.Short(entry.Deposit)} refund", $"{name}, from the placard before {due:ddd d MMM}", Theme.Caution),
            ActionKind.CheckResult => ("Check your result", $"{name}, results are out: look at the placard", Theme.Muted),
            _ => ("Record the result", $"{name}, the cycle ended without a result", Theme.Faint),
        };

        // Right: Travel, or who has to log in for it, then Won / Not won while a result is wanted, otherwise the result and •••.
        var trip = Trip.For(entry);
        var wantsResult = item.Kind is ActionKind.CheckResult or ActionKind.RecordResult;
        var (pill, pillColour) = StatusPill(entry, LotteryPhase.Results);
        var resultWidth = wantsResult
            ? Widgets.ButtonWidth("Won") + Widgets.ButtonWidth("Not won") + style.ItemSpacing.X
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
        var apart = 8 * scale;
        var oneLine = Widgets.NameWidth(title) + apart + ImGui.CalcTextSize(address).X;
        var detailWidth = ImGui.CalcTextSize(detail).X;
        var addressBeside = true;
        var (beside, brief) = PlaceActions(trip, Math.Max(oneLine, detailWidth), others, room);
        if (!beside)
        {
            (beside, brief) = PlaceActions(trip, Math.Max(Math.Max(Widgets.NameWidth(title), ImGui.CalcTextSize(address).X), detailWidth), others, room);
            addressBeside = !beside && oneLine <= room;
        }

        var actionsWidth = others + (trip is null ? 0 : TripWidth(trip, brief));
        using (ImRaii.Group())
        {
            Widgets.Name(title);
            if (addressBeside)
            {
                ImGui.SameLine(0, apart);
            }

            ImGui.TextColored(Theme.Muted, address);
            CopyAddressOnClick(entry.District, entry.Ward, entry.Plot);
            ImGui.PushTextWrapPos(textX + room);
            ImGui.TextColored(colour, detail);
            ImGui.PopTextWrapPos();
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
            if (Widgets.Button($"Won##todo-{entry.Id}"))
            {
                plugin.Store.Entries.SetOutcome(entry.Id, EntryOutcome.Won);
                plugin.Store.Save();
            }

            ImGui.SameLine();
            ImGui.SetCursorPosY(mid);
            if (Widgets.Button($"Not won##todo-{entry.Id}"))
            {
                plugin.Store.Entries.SetOutcome(entry.Id, EntryOutcome.Lost);
                plugin.Store.Save();
            }
        }
        else
        {
            ImGui.SetCursorPosY(mid + ((ImGui.GetFrameHeight() - Widgets.PillHeight) / 2));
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
                note = $"{current.Count} {(current.Count == 1 ? "entry" : "entries")}, {Gil.Short(deposited)} gil deposited";
                var waiting = rows.Where(r => r.Entry.Outcome == EntryOutcome.Entered).ToList();
                if (waiting.Count > 1 && EntryStage.AtLeastOneWins(waiting.Select(r => r.Chance).ToList()) is { } any)
                {
                    note += $", {OddsFormat.Percent(any)} that at least one wins";
                }

                info = "Chances use your submitted entries. A wavy mark before a chance means it is a rough estimate: there isn't enough history for this plot yet."
                    + "\nClick an address to open the plot. ••• holds Open plot details, Correct the result and Delete.";
            }

            DashCardTitle("This cycle", note, info, null);
            if (current.Count == 0)
            {
                Widgets.WrappedText(Theme.Faint, allCount == 0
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
        var pad = new Vector2(5, 6) * scale;
        var deposits = Widgets.NoteWidth("paid when you claim") + (8 * scale);
        var statuses = StatusColumnWidth();
        var spare = ImGui.GetContentRegionAvail().X - deposits - statuses - (pad.X * 10);

        // The plot's column always holds a whole address; the entries and the chance share what's left.
        var plots = Math.Max(spare * 0.49f, (36 * scale) + rows.Max(r => Widgets.NameWidth(HousingInfo.ShortAddress(r.Entry.District, r.Entry.Ward, r.Entry.Plot))));
        if (spare - plots < 160 * scale)
        {
            foreach (var row in rows)
            {
                DrawCycleRow(row, state);
            }

            return;
        }

        using var padding = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, pad);
        using var table = ImRaii.Table("##lottery-cycle-table", 5, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerH);
        if (!table)
        {
            return;
        }

        ImGui.TableSetupColumn("Plot", ImGuiTableColumnFlags.WidthFixed, plots);
        ImGui.TableSetupColumn("Deposit", ImGuiTableColumnFlags.WidthFixed, deposits);
        ImGui.TableSetupColumn("Entries", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Chance", ImGuiTableColumnFlags.WidthStretch, 1.3f);
        ImGui.TableSetupColumn("##status", ImGuiTableColumnFlags.WidthFixed, statuses);
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextColored(Theme.Muted, "Plot");
        foreach (var heading in new[] { "Deposit", "Entries", "Chance" })
        {
            ImGui.TableNextColumn();
            RightText(heading, Theme.Muted);
        }

        ImGui.TableNextColumn();

        foreach (var row in rows)
        {
            var entry = row.Entry;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var focused = BeginFocus(NavTarget.EntryKey(entry.Id));
            DrawCyclePlot(entry, ImGui.GetContentRegionAvail().X, deposit: false);

            var waiting = entry.Outcome == EntryOutcome.Entered;
            ImGui.TableNextColumn();
            RightText(Gil.Short(entry.Deposit), Theme.Text);
            RightNote(DepositNote(EntryStage.DepositOf(entry.Outcome, state.Cycle, state.At), forThisCycle: true), Theme.Muted);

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
                    counted = Widgets.NoteWidth(counted) <= ImGui.GetContentRegionAvail().X ? counted : ShortAge(age);
                    RightNote(counted, ageColour);
                }
            }
            else if (waiting)
            {
                RightText("—", Theme.Faint);
                RightNote("no count yet", Theme.Muted);
            }

            ImGui.TableNextColumn();
            DrawCycleChance(row, state);

            ImGui.TableNextColumn();
            var (pill, colour) = StatusPill(entry, state.Phase);
            var at = ImGui.GetCursorPos();
            var right = at.X + ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight();
            var middle = at.Y + ((ImGui.GetTextLineHeight() * 2) + ImGui.GetStyle().ItemSpacing.Y) / 2;
            ImGui.SetCursorPos(new Vector2(right - ImGui.GetStyle().ItemSpacing.X - Widgets.PillWidth(pill), middle - (Widgets.PillHeight / 2)));
            Widgets.Pill(pill, colour);
            ImGui.SetCursorPos(new Vector2(right, middle - (ImGui.GetFrameHeight() / 2)));
            DrawMoreButton(entry);
            EndFocus(focused);
        }
    }

    /// <summary>An entry in a small window: the plot and its chance, then who entered and how it stands.</summary>
    private void DrawCycleRow(EntryRow row, LotteryState state)
    {
        var entry = row.Entry;
        var focused = BeginFocus(NavTarget.EntryKey(entry.Id));
        var start = ImGui.GetCursorPos();
        var gap = ImGui.GetStyle().ItemSpacing;
        var line = ImGui.GetTextLineHeight();
        var (pill, colour) = StatusPill(entry, state.Phase);
        var right = start.X + ImGui.GetContentRegionAvail().X;
        var pillX = right - Widgets.PillWidth(pill);
        DrawCyclePlot(entry, Math.Min(pillX, right - (120 * ImGuiHelpers.GlobalScale)) - gap.X - start.X, deposit: true);

        var more = right - ImGui.GetFrameHeight();
        if (row.Chance is { } chance && entry.Outcome == EntryOutcome.Entered)
        {
            var text = OddsFormat.Percent(chance);
            ImGui.SetCursorPos(new Vector2(more - gap.X - Widgets.NameWidth(text) - (row.Rough ? Widgets.TildeWidth() : 0), start.Y));
            if (row.Rough)
            {
                Widgets.Tilde(Theme.Muted);
                ImGui.SameLine(0, 0);
            }

            Widgets.Name(text);
            if (ImGui.IsItemHovered())
            {
                var likely = row.Low is { } low && row.High is { } high ? $"Likely {OddsFormat.Percent(low).TrimEnd('%')} to {OddsFormat.Percent(high)}\n" : string.Empty;
                Widgets.Tooltip(likely + ConfidenceWords(row.Level, state.Phase).Label);
            }
        }

        ImGui.SetCursorPos(new Vector2(more, start.Y - ((ImGui.GetFrameHeight() - line) / 2)));
        DrawMoreButton(entry);
        ImGui.SetCursorPos(new Vector2(pillX, start.Y + line + gap.Y + ((line - Widgets.PillHeight) / 2)));
        Widgets.Pill(pill, colour);
        ImGui.SetCursorPos(new Vector2(start.X, start.Y + ((line + gap.Y) * 2)));
        ImGui.Dummy(new Vector2(0, gap.Y / 2));
        EndFocus(focused);
    }

    /// <summary>The plot: its picture, its address (which opens it), then its size, who can own it and who entered.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="width">The room there is, in pixels.</param>
    /// <param name="deposit">Whether the deposit goes in too.</param>
    private void DrawCyclePlot(LotteryEntry entry, float width, bool deposit)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorPosY();
        var end = ImGui.GetCursorPosX() + width;
        var twoLines = (ImGui.GetTextLineHeight() * 2) + ImGui.GetStyle().ItemSpacing.Y;
        ImGui.SetCursorPosY(start + ((twoLines - (24 * scale)) / 2));
        Widgets.DistrictIcon(entry.District);
        ImGui.SameLine(0, 10 * scale);
        ImGui.SetCursorPosY(start);
        using (ImRaii.Group())
        {
            // The address is the link (a "›" after it sat below the baseline in the game font, QA on PR 68).
            var room = end - ImGui.GetCursorPosX();
            Widgets.Name(AddressIn(room, entry.District, entry.Ward, entry.Plot));
            if (ClickArea(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), "Open this plot's details"))
            {
                Navigate(NavTarget.Plot(entry.World, entry.District, entry.Ward, entry.Plot));
            }

            // As much of it as fits; pointing at it says all of it.
            var character = plugin.Store.Characters.Find(entry.CharacterId)?.Name ?? "Unknown character";
            var gil = deposit ? $"{Gil.Short(entry.Deposit)}, " : string.Empty;
            string[] details =
            [
                $"{entry.Size}, {gil}{HousingInfo.Name(entry.Buyer)}, {character}",
                $"{entry.Size}, {gil}{(entry.Buyer == BuyerType.FreeCompany ? "FC" : "Personal")}, {character}",
                $"{entry.Size}, {gil}{character}",
                $"{entry.Size}, {character}",
                character,
            ];
            ImGui.TextColored(Theme.Muted, details.FirstOrDefault(d => ImGui.CalcTextSize(d).X <= room) ?? Widgets.Fit(character, room));
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"{entry.Size}, {HousingInfo.Name(entry.Buyer)}, entered by {character}, {Gil.Short(entry.Deposit)} gil deposit");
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
            RightNote("no chance yet", Theme.Muted);
            return;
        }

        var text = OddsFormat.Percent(chance);
        var width = Widgets.NameWidth(text) + (row.Rough ? Widgets.TildeWidth() : 0);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - width));
        if (row.Rough)
        {
            Widgets.Tilde(Theme.Muted);
            ImGui.SameLine(0, 0);
        }

        // How sure it is goes under it, with a dot in its colour, or in its tooltip where the words don't fit.
        var (label, dot) = ConfidenceWords(row.Level, state.Phase);
        var scale = ImGuiHelpers.GlobalScale;
        var dotSize = 6 * scale;
        var words = dotSize + (6 * scale) + Widgets.NoteWidth(label);
        var fits = words <= ImGui.GetContentRegionAvail().X;
        Widgets.Name(text);
        if (ImGui.IsItemHovered())
        {
            var likely = row.Low is { } low && row.High is { } high ? $"Likely {OddsFormat.Percent(low).TrimEnd('%')}–{OddsFormat.Percent(high)}" : string.Empty;
            var tip = fits ? likely : $"{likely}\n{label}".Trim();
            if (tip.Length > 0)
            {
                Widgets.Tooltip(tip);
            }
        }

        if (fits)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - words));
            var at = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddCircleFilled(at + new Vector2(dotSize / 2, ImGui.GetTextLineHeight() / 2), dotSize / 2, ImGui.GetColorU32(dot));
            ImGui.SetCursorScreenPos(at + new Vector2(dotSize + (6 * scale), 0));
            Widgets.Note(label);
        }
    }

    /// <summary>The status pill: waiting for the draw during entries, then the result and what's left to do.</summary>
    private static (string Text, Vector4 Colour) StatusPill(LotteryEntry entry, LotteryPhase phase) => entry.Outcome switch
    {
        EntryOutcome.Entered when phase == LotteryPhase.Entry => ("Waiting for draw", Theme.Good),
        EntryOutcome.Entered => ("Check the placard", Theme.Caution),
        EntryOutcome.Won => ("Won", Theme.Good),
        EntryOutcome.Lost => ("Not won", Theme.Muted),
        EntryOutcome.Claimed => ("Claimed", Theme.Good),
        EntryOutcome.Forfeited => ("Not claimed", Theme.Danger),
        EntryOutcome.Refunded => ("✓ Refunded", Theme.Good),
        _ => (OutcomeLabel(entry.Outcome), Theme.Muted),
    };

    private static float StatusColumnWidth() =>
        new[] { "Waiting for draw", "Check the placard", "✓ Refunded", "Not claimed" }.Max(Widgets.PillWidth) + ImGui.GetStyle().ItemSpacing.X + ImGui.GetFrameHeight();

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

    /// <summary>Writes a small note at the right of the room there is.</summary>
    private static void RightNote(string text, Vector4 colour)
    {
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - Widgets.NoteWidth(text)));
        Widgets.Note(text, colour);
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
        using var popup = Widgets.Popup($"##entry-menu-{entry.Id}");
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
        Widgets.Divider();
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
            Widgets.Heading("History");
            var middle = ImGui.GetItemRectMin().Y + (ImGui.GetItemRectSize().Y / 2);
            var cycles = shown.Select(e => e.CycleStart).Distinct().Count();
            var note = shown.Count == 0 ? null : $"{shown.Count} {(shown.Count == 1 ? "entry" : "entries")} in {cycles} {(cycles == 1 ? "cycle" : "cycles")}";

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
                    using (var combo = Widgets.Combo("##history-character", characterLabel))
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
                    using var combo = Widgets.Combo("##history-buyer", buyerLabel);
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
                Widgets.WrappedText(Theme.Faint, "Earlier cycles show here with their results once this one ends.");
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
        if (ImGui.GetContentRegionAvail().X < 700 * ImGuiHelpers.GlobalScale)
        {
            foreach (var entry in shown)
            {
                DrawHistoryRow(entry, now);
            }

            return;
        }

        string[] headers = ["Cycle", "Plot", "Character", "Deposit", "Result", "Refund / claim"];
        using var gaps = ImRaii.PushStyle(ImGuiStyleVar.CellPadding, ImGui.GetStyle().CellPadding with { X = 8 * ImGuiHelpers.GlobalScale });
        using var table = ImRaii.Table("##lottery-history-table", headers.Length, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg);
        if (!table)
        {
            return;
        }

        // The place and the character share the room that the other columns' words leave.
        foreach (var header in headers)
        {
            var share = header switch { "Plot" => 3f, "Character" => 1.3f, _ => 0 };
            ImGui.TableSetupColumn(header, share > 0 ? ImGuiTableColumnFlags.WidthStretch : ImGuiTableColumnFlags.WidthFixed, share);
        }

        ImGui.TableNextRow();
        foreach (var header in headers)
        {
            ImGui.TableNextColumn();
            if (header == "Deposit")
            {
                RightText(header, Theme.Muted);
            }
            else
            {
                ImGui.TextColored(Theme.Muted, header);
            }
        }

        foreach (var entry in shown)
        {
            var past = PastEntry.Of(this, entry, now);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var rowMin = ImGui.GetCursorScreenPos();
            ImGui.TextColored(Theme.Muted, $"{past.Closed:d MMM}");
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"Entries closed {past.Closed:dddd d MMMM yyyy}");
            }

            ImGui.TableNextColumn();
            var size = $", {entry.Size}";
            Widgets.Name(AddressIn(ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(size).X, entry.District, entry.Ward, entry.Plot));
            CopyAddressOnClick(entry.District, entry.Ward, entry.Plot);
            ImGui.SameLine(0, 0);
            ImGui.TextColored(Theme.Muted, size);

            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Muted, Widgets.Fit(past.Character, ImGui.GetContentRegionAvail().X));

            ImGui.TableNextColumn();
            RightText(Gil.Short(entry.Deposit), Theme.Muted);

            ImGui.TableNextColumn();
            ImGui.TextColored(past.ResultColour, past.Result);

            ImGui.TableNextColumn();
            ImGui.TextColored(past.DepositColour, past.Deposit);
            HistoryMenu(entry, rowMin, new Vector2(ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X, ImGui.GetItemRectMax().Y));
        }
    }

    /// <summary>What a past entry's row says.</summary>
    private readonly record struct PastEntry(DateTimeOffset Closed, string Character, string Result, Vector4 ResultColour, string Deposit, Vector4 DepositColour)
    {
        public static PastEntry Of(MainWindow window, LotteryEntry entry, DateTimeOffset now)
        {
            var cycle = window.plugin.Store.Entries.CycleOf(entry);
            var (result, colour) = EntryStage.ResultOf(entry.Outcome) switch
            {
                DrawResult.Won => ("Won", Theme.Good),
                DrawResult.NotWon => ("Not won", Theme.Text),
                _ => ("No result", Theme.Muted),
            };
            var deposit = EntryStage.DepositOf(entry.Outcome, cycle, now);
            return new PastEntry(
                TimeZoneInfo.ConvertTime(cycle.ResultsStartAt, TimeZoneInfo.Local),
                window.plugin.Store.Characters.Find(entry.CharacterId)?.Name ?? "Unknown character",
                result,
                colour,
                deposit == DepositState.Held ? "Result not recorded" : DepositNote(deposit, forThisCycle: false),
                MainWindow.DepositColour(deposit));
        }
    }

    /// <summary>A past entry in a small window: the plot and its result, then when, what, who and the deposit.</summary>
    private void DrawHistoryRow(LotteryEntry entry, DateTimeOffset now)
    {
        var past = PastEntry.Of(this, entry, now);
        var start = ImGui.GetCursorPos();
        var rowMin = ImGui.GetCursorScreenPos();
        var right = start.X + ImGui.GetContentRegionAvail().X;
        var gap = ImGui.GetStyle().ItemSpacing;
        var resultX = right - ImGui.CalcTextSize(past.Result).X;
        Widgets.Name(AddressIn(resultX - gap.X - start.X, entry.District, entry.Ward, entry.Plot));
        CopyAddressOnClick(entry.District, entry.Ward, entry.Plot);
        ImGui.SetCursorPos(new Vector2(resultX, start.Y));
        ImGui.TextColored(past.ResultColour, past.Result);

        var second = start.Y + ImGui.GetTextLineHeight() + (gap.Y / 3);
        var depositX = right - ImGui.CalcTextSize(past.Deposit).X;
        var room = depositX - gap.X - start.X;
        string[] about = [$"{past.Closed:d MMM}, {entry.Size}, {Gil.Short(entry.Deposit)}, {past.Character}", $"{past.Closed:d MMM}, {entry.Size}, {past.Character}", $"{past.Closed:d MMM}, {past.Character}"];
        ImGui.SetCursorPos(new Vector2(start.X, second));
        ImGui.TextColored(Theme.Muted, about.FirstOrDefault(a => ImGui.CalcTextSize(a).X <= room) ?? Widgets.Fit(about[^1], room));
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip($"Entries closed {past.Closed:dddd d MMMM yyyy}\n{entry.Size}, {HousingInfo.Name(entry.Buyer)}, entered by {past.Character}, {Gil.Short(entry.Deposit)} gil deposit");
        }

        ImGui.SetCursorPos(new Vector2(depositX, second));
        ImGui.TextColored(past.DepositColour, past.Deposit);
        HistoryMenu(entry, rowMin, new Vector2(rowMin.X + right - start.X, ImGui.GetItemRectMax().Y));
        ImGui.Dummy(new Vector2(0, gap.Y / 3));
    }

    // Right-click anywhere on the row (QA on PR 68: only two cells used to respond).
    private void HistoryMenu(LotteryEntry entry, Vector2 rowMin, Vector2 rowMax)
    {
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
                return $"{name}: {r.Won} won, {r.Lost} not won" + (r.WinRate is { } rate ? $", {rate * 100:0}%" : string.Empty);
            }));
        }

        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        AutoCard("##lottery-lifetime", Theme.Surface, () =>
        {
            var scale = ImGuiHelpers.GlobalScale;
            Widgets.GroupName("Lifetime");
            if (historyCharacter is not null || historyBuyer is not null)
            {
                ImGui.SameLine(0, 10 * scale);
                ImGui.TextColored(Theme.Faint, "all entries, not filtered");
            }

            if (record.LossStreak >= 2)
            {
                ImGui.SameLine(0, 10 * scale);
                ImGui.TextColored(Theme.Faint, $"{record.LossStreak} not won in a row");
            }

            if (info is not null)
            {
                const string PerCharacter = "per character";
                var width = ImGui.CalcTextSize(PerCharacter).X + (20 * scale);
                if (Widgets.FreeAfterLastItem() >= width)
                {
                    Widgets.SameLineRight(width);
                    Widgets.Icon(FontAwesomeIcon.InfoCircle, Theme.Faint);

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
                ("Win rate", record.WinRate is { } rate ? $"{rate * 100:0}%" : "—", record.Decided > 0 ? $"of {record.Decided} decided" : null, Theme.Text),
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
        AutoCard("##entry-form", Theme.Surface, () =>
        {
            Widgets.Heading("Record an entry");
            ImGuiHelpers.ScaledDummy(2f);

            var labelWidth = 90 * ImGuiHelpers.GlobalScale;
            var characters = plugin.Store.Characters.All;

            FormLabel("Character", labelWidth);
            var selected = characters.FirstOrDefault(c => c.ContentId == d.CharacterId);
            ImGui.SetNextItemWidth(-1);
            if (Widgets.BeginCombo("##character", selected?.Name ?? "Choose a character"))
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
            if (Widgets.BeginCombo("##district", HousingInfo.Name(d.District)))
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
            Widgets.Stepper("entry-ward", ref d.Ward, 1, HousingInfo.Wards, inForm: true);
            ImGui.SameLine();
            Widgets.Stepper("entry-plot", ref d.Plot, 1, HousingInfo.PlotsPerWard, inForm: true);

            FormLabel("Size", labelWidth);
            ImGui.SetNextItemWidth(half);
            if (Widgets.BeginCombo("##size", d.Size.ToString()))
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
            if (Widgets.BeginCombo("##buyer", HousingInfo.Name(d.Buyer)))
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
            Widgets.GilInput("##deposit", ref d.Deposit, -1);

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
            if (Widgets.Button("Cancel"))
            {
                draft = null;
                entryError = null;
            }
        }, estimate: ImGui.GetFrameHeightWithSpacing() * 9);
    }

    private static void FormLabel(string label, float width)
    {
        var left = ImGui.GetCursorPosX();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Muted, label);
        ImGui.SameLine();
        ImGui.SetCursorPosX(left + width);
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
