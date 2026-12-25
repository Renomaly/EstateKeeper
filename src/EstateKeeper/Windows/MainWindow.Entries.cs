using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>Past lotteries, opened from This cycle, with what can be done about an entry and the form that records one.</summary>
internal sealed partial class MainWindow
{
    private EntryDraft? draft;
    private string? entryError;

    private ulong? historyCharacter;
    private BuyerType? historyBuyer;

    /// <summary>
    /// The entries of earlier lotteries, with the draw's result and what happened to the deposit in separate columns, and
    /// lifetime figures as one quiet row under them (mock-up B, Renomaly's refinement, 2026-12-20).
    /// </summary>
    private void DrawPastLotteries(DateTimeOffset now, LotteryState state)
    {
        DrawBackToHunt();
        var all = plugin.Store.Entries.All;
        DrawHistory([.. all.Where(e => e.CycleStart != state.Cycle.EntryStartsAt).OrderByDescending(e => e.CycleStart).ThenByDescending(e => e.RecordedAt)], now);
        if (all.Count > 0)
        {
            ImGuiHelpers.ScaledDummy(2f);
            DrawLifetime(all);
        }
    }

    /// <summary>The way back to This cycle, for the pages that open from it.</summary>
    private void DrawBackToHunt()
    {
        var back = Widgets.BackLink(Places.Name(MainTab.Overview));
#if TEST_COMMANDS
        Qa.TestHook.Press("hunt.back", ref back);
#endif
        if (back)
        {
            OpenPage(MainTab.Overview);
        }

        ImGuiHelpers.ScaledDummy(4f);
    }

    /// <summary>
    /// The ••• menu (and right-click menu in History): the next step when one is due (mark claimed, mark collected), open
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
            EntryOutcome.Entered when EntryStage.CanMarkResult(entry, ledger.CycleOf(entry), DateTimeOffset.UtcNow) => [(EntryOutcome.Won, "Mark won"), (EntryOutcome.Lost, "Mark not won")],
            EntryOutcome.Won => new[] { (EntryOutcome.Claimed, "Mark claimed"), (EntryOutcome.Forfeited, "Mark not claimed in time") },
            EntryOutcome.Lost => [(EntryOutcome.Refunded, "Mark refund collected")],
            _ => [],
        };
        foreach (var (outcome, label) in steps)
        {
            if (ImGui.Selectable($"{label}##{entry.Id}-step-{outcome}"))
            {
                ledger.SetOutcome(entry.Id, outcome);
                HuntChanged();
            }
        }

        if (hunt.Rows.Any(r => r.Step == HuntStep.Won && r.Entry?.Id == entry.Id) && ImGui.Selectable($"Show the win again##{entry.Id}-win"))
        {
            Celebrate(entry, DateTimeOffset.UtcNow);

            // It fills this window, whichever one it was asked from.
            OpenPage(MainTab.Overview);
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
                    HuntChanged();
                }
            }

            ImGui.EndMenu();
        }

        // Delete asks once more (QA on PR 68): it sits next to Correct and can't be undone.
        Widgets.Divider();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Lost);
        if (ImGui.BeginMenu($"Delete this record##{entry.Id}-delete"))
        {
            ImGui.PopStyleColor();
            ImGui.TextColored(Theme.Muted, "This can't be undone.");
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Lost);
            if (ImGui.Selectable($"Yes, delete it##{entry.Id}-delete-yes"))
            {
                ledger.Remove(entry.Id);
                HuntChanged();
            }

            ImGui.EndMenu();
        }

        ImGui.PopStyleColor();
    }

    private static string CorrectionLabel(EntryOutcome outcome) => outcome switch
    {
        EntryOutcome.Entered => "Waiting for the draw",
        EntryOutcome.Won => "Won, not claimed yet",
        EntryOutcome.Lost => "Not won, refund to collect",
        EntryOutcome.Claimed => "Won and claimed",
        EntryOutcome.Forfeited => "Won, not claimed in time",
        EntryOutcome.Refunded => "Not won, refund collected",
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

            // They're taller than the title, which starts lower for them: the card would cut off what sticks out of its top.
            if (filtersWidth > 0)
            {
                var taller = ImGui.GetFrameHeight();
                using (Theme.Fonts.Stat.Push())
                {
                    taller -= ImGui.GetTextLineHeight();
                }

                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Math.Max(0, MathF.Ceiling(taller / 2)));
            }

            Widgets.Heading(Places.Name(MainTab.Lottery));
            var middle = ImGui.GetItemRectMin().Y + (ImGui.GetItemRectSize().Y / 2);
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

                // Each is set on the title's middle by itself: SameLine alone goes back to where the title started.
                void Level()
                {
                    if (onTitle)
                    {
                        ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().X, middle - (ImGui.GetFrameHeight() / 2)));
                    }
                }

                if (onTitle)
                {
                    Widgets.SameLineRight(filtersWidth - ImGui.GetStyle().ItemSpacing.X);
                    Level();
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
                        Level();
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
            ImGui.TextColored(Theme.Of(past.Result.Tone), past.Result.Words);

            // The column is named after the refund, so the short words do.
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Quiet(past.Deposit.Tone), past.Deposit.Brief);
            HistoryMenu(entry, rowMin, new Vector2(ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X, ImGui.GetItemRectMax().Y));
        }
    }

    /// <summary>What a past entry's row says.</summary>
    private readonly record struct PastEntry(DateTimeOffset Closed, string Character, StatusText Result, StatusText Deposit)
    {
        public static PastEntry Of(MainWindow window, LotteryEntry entry, DateTimeOffset now)
        {
            var cycle = window.plugin.Store.Entries.CycleOf(entry);
            return new PastEntry(
                TimeZoneInfo.ConvertTime(cycle.ResultsStartAt, TimeZoneInfo.Local),
                window.plugin.Store.Characters.Find(entry.CharacterId)?.Name ?? "Unknown character",
                HuntWords.Past(EntryStage.ResultOf(entry.Outcome)),
                HuntWords.Past(EntryStage.DepositOf(entry.Outcome, cycle, now)));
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
        var resultX = right - ImGui.CalcTextSize(past.Result.Words).X;
        Widgets.Name(AddressIn(resultX - gap.X - start.X, entry.District, entry.Ward, entry.Plot));
        CopyAddressOnClick(entry.District, entry.Ward, entry.Plot);
        ImGui.SetCursorPos(new Vector2(resultX, start.Y));
        ImGui.TextColored(Theme.Of(past.Result.Tone), past.Result.Words);

        var second = start.Y + ImGui.GetTextLineHeight() + (gap.Y / 3);
        var depositX = right - ImGui.CalcTextSize(past.Deposit.Words).X;
        var room = depositX - gap.X - start.X;
        string[] about = [$"{past.Closed:d MMM}, {entry.Size}, {Gil.Short(entry.Deposit)}, {past.Character}", $"{past.Closed:d MMM}, {entry.Size}, {past.Character}", $"{past.Closed:d MMM}, {past.Character}"];
        ImGui.SetCursorPos(new Vector2(start.X, second));
        ImGui.TextColored(Theme.Muted, about.FirstOrDefault(a => ImGui.CalcTextSize(a).X <= room) ?? Widgets.Fit(about[^1], room));
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip($"Entries closed {past.Closed:dddd d MMMM yyyy}\n{entry.Size}, {HousingInfo.Name(entry.Buyer)}, entered by {past.Character}, {Gil.Short(entry.Deposit)} gil deposit");
        }

        ImGui.SetCursorPos(new Vector2(depositX, second));
        ImGui.TextColored(Theme.Quiet(past.Deposit.Tone), past.Deposit.Words);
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
    /// without a result yet, and the deposits that came back. The per-character split is in the ⓘ.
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
                ("No result yet", record.Pending.ToString(invariant), null, Theme.Text),
                ("Deposits collected", Gil.Short(record.GilRefunded), null, Theme.Text),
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
        FillFromPlot(d);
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

            // Tab goes from the plot to the deposit within this frame, and a field keeps the words it had when it was entered
            // (DalamudQA on PR 128). So its new price has to be there before it's drawn.
            FillFromPlot(d);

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
                ImGui.TextColored(Theme.Lost, entryError);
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

    /// <summary>
    /// A plot has one size and one price, so naming it fills those in (Renomaly, 2026-12-24: "Add all 6 of these
    /// shortcuts"). What the player changes by hand after that stays, until they name another plot.
    /// </summary>
    private void FillFromPlot(EntryDraft d)
    {
        var spot = new PlotSpot(d.World, d.District, d.Ward, d.Plot);
        if (d.FilledFor == spot)
        {
            return;
        }

        d.FilledFor = spot;
        var (size, price, live) = PlotAt(spot);
        d.Size = price > 0 ? size : SizeOfPlot(d.District, d.Plot) ?? d.Size;
        d.Deposit = price > 0 ? price : HousingInfo.TypicalPrice(d.Size);

        // Only some plots take both kinds of buyer.
        if (live is not null && live.AllowsPersonal != live.AllowsFreeCompany)
        {
            d.Buyer = ToPlacard(live).DefaultBuyer;
        }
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
            plugin.Store.Entries.AddMissed(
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
            HuntChanged();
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

        /// <summary>The plot that the size and the deposit were filled in for.</summary>
        public PlotSpot? FilledFor;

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
