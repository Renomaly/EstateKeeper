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

namespace EstateKeeper.Windows;

/// <summary>Lottery tab: record entries, then mark results, claims and refunds.</summary>
internal sealed partial class MainWindow
{
    private EntryDraft? draft;
    private string? entryError;

    /// <summary>
    /// The Lottery tab (Renomaly approved lottery-tab-concept.png, 2026-12-15): a timer strip that says when you can next
    /// act (with Record an entry on it during entries), a compact record card, this cycle's entries, then the history of
    /// earlier cycles as a table.
    /// </summary>
    private void DrawEntries(DateTimeOffset now, LotteryState state)
    {
        var ledger = plugin.Store.Entries;

        DrawPlacardOffer(now, state);
        DrawLotteryStrip(state);
        ImGuiHelpers.ScaledDummy(2f);
        if (draft is not null)
        {
            DrawEntryForm(now);
            ImGuiHelpers.ScaledDummy(4f);
        }

        var all = ledger.All;
        var thisCycle = state.Cycle.EntryStartsAt;
        var current = all.Where(e => e.CycleStart == thisCycle).OrderBy(e => e.RecordedAt).ToList();
        var earlier = all.Where(e => e.CycleStart != thisCycle).OrderByDescending(e => e.CycleStart).ThenByDescending(e => e.RecordedAt).ToList();
        var line = ImGui.GetTextLineHeightWithSpacing();

        if (all.Count > 0)
        {
            DrawEntryRecord(all);
            ImGuiHelpers.ScaledDummy(2f);
        }

        // This cycle.
        var closes = TimeZoneInfo.ConvertTime(state.Cycle.ResultsStartAt, TimeZoneInfo.Local);
        AutoCard("##lottery-cycle", Theme.Surface, () =>
        {
            DashCardTitle("This cycle", state.Phase == LotteryPhase.Entry ? $"results from {closes:ddd d MMM}" : $"entries closed {closes:ddd d MMM}", null, null);
            if (current.Count == 0)
            {
                ImGui.TextColored(Theme.Faint, all.Count == 0
                    ? "Nothing recorded yet. EstateKeeper tracks each entry's deposit, result, claim deadline and refund window."
                    : "No entries this cycle.");
                return;
            }

            foreach (var entry in current)
            {
                Rule();
                var focused = BeginFocus(NavTarget.EntryKey(entry.Id));
                DrawEntryRow(entry);
                EndFocus(focused);
            }
        }, estimate: Widgets.CardHeightFor(line * (1.6f + (Math.Max(1, current.Count) * 2.3f))));
        ImGuiHelpers.ScaledDummy(2f);

        // History.
        var cycles = earlier.Select(e => e.CycleStart).Distinct().Count();
        var refunded = earlier.Where(e => e.Outcome == EntryOutcome.Refunded).Sum(e => e.Deposit);
        AutoCard("##lottery-history", Theme.Surface, () =>
        {
            string? note = earlier.Count == 0 ? null
                : $"{cycles} {(cycles == 1 ? "cycle" : "cycles")}" + (refunded > 0 ? $" · {Gil.Short(refunded)} refunded" : string.Empty);
            DashCardTitle("History", note, null, null);
            if (earlier.Count == 0)
            {
                ImGui.TextColored(Theme.Faint, "Earlier cycles show here with their results once this one ends.");
                return;
            }

            DrawEntryHistory(earlier);
        }, estimate: Widgets.CardHeightFor(line * (earlier.Count == 0 ? 2.2f : 2.6f + (earlier.Count * 1.15f))));
    }

    /// <summary>The Lottery tab's timer strip: when you can next act, with Record an entry on it during entries.</summary>
    private void DrawLotteryStrip(LotteryState state)
    {
        var isEntry = state.Phase == LotteryPhase.Entry;
        AutoCard("##lottery-strip", Theme.Surface, () =>
        {
            var scale = ImGuiHelpers.GlobalScale;
            ImGui.TextColored(Theme.Muted, isEntry ? "ENTRIES CLOSE IN" : "NEXT ENTRY PERIOD OPENS IN");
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
                const string record = "+  Record an entry";
                const string hint = "or open the plot's placard in game";
                var buttonWidth = ImGui.CalcTextSize(record).X + (ImGui.GetStyle().FramePadding.X * 2);
                var hintWidth = ImGui.CalcTextSize(hint).X + ImGui.GetStyle().ItemSpacing.X;
                var showHint = ImGui.GetContentRegionAvail().X > buttonWidth + hintWidth + (260 * scale);
                Widgets.SameLineRight(buttonWidth + (showHint ? hintWidth : 0));
                var y = top + ((big - ImGui.GetFrameHeight()) / 2);
                if (showHint)
                {
                    ImGui.SetCursorPosY(y + ImGui.GetStyle().FramePadding.Y);
                    ImGui.TextColored(Theme.Faint, hint);
                    ImGui.SameLine();
                }

                ImGui.SetCursorPosY(y);
                if (Widgets.PrimaryButton(record))
                {
                    draft = EntryDraft.For(plugin, Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0);
                    entryError = null;
                }
            }
            else if (!isEntry)
            {
                var text = $"You can record entries from {local:ddd d MMM}";
                if (ImGui.GetContentRegionAvail().X > ImGui.CalcTextSize(text).X + (260 * scale))
                {
                    Widgets.SameLineRight(ImGui.CalcTextSize(text).X);
                    ImGui.SetCursorPosY(top + big - ImGui.GetTextLineHeight() - (4 * scale));
                    ImGui.TextColored(Theme.Faint, text);
                }
            }

            ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), top + big + ImGui.GetStyle().ItemSpacing.Y));
            Widgets.ProgressLine(state.Progress, Theme.PhaseColor(state.Phase));
        }, Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 4f));
    }

    /// <summary>The record card: won, not won, win rate, gil refunded and cycles entered on one line.</summary>
    private void DrawEntryRecord(IReadOnlyList<LotteryEntry> all)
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

        AutoCard("##lottery-record", Theme.Surface, () =>
        {
            using (plugin.Fonts.Stat.Push())
            {
                ImGui.TextColored(Theme.Text, "Your record");
            }

            if (info is not null)
            {
                ImGui.SameLine(0, 8 * ImGuiHelpers.GlobalScale);
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.TextColored(Theme.Faint, FontAwesomeIcon.InfoCircle.ToIconString());
                }

                if (ImGui.IsItemHovered())
                {
                    Widgets.Tooltip(info);
                }
            }

            if (record.LossStreak >= 2)
            {
                var streak = $"{record.LossStreak} not won in a row";
                Widgets.SameLineRight(ImGui.CalcTextSize(streak).X);
                ImGui.TextColored(Theme.Faint, streak);
            }

            var figures = new List<(string Label, string Value, Vector4 Colour)>
            {
                ("Won", record.Won.ToString(System.Globalization.CultureInfo.InvariantCulture), Theme.Entry),
                ("Not won", record.Lost.ToString(System.Globalization.CultureInfo.InvariantCulture), Theme.Text),
                ("Win rate", record.WinRate is { } rate ? $"{rate:P0}" : "—", Theme.Text),
                ("Gil refunded", Gil.Short(record.GilRefunded), Theme.Text),
                ("Cycles entered", record.Cycles.ToString(System.Globalization.CultureInfo.InvariantCulture), Theme.Text),
            };
            for (var i = 0; i < figures.Count; i++)
            {
                if (i > 0)
                {
                    ImGui.SameLine(0, 34 * ImGuiHelpers.GlobalScale);
                }

                using (ImRaii.Group())
                {
                    ImGui.TextColored(Theme.Muted, figures[i].Label);
                    using (plugin.Fonts.Stat.Push())
                    {
                        ImGui.TextColored(figures[i].Colour, figures[i].Value);
                    }
                }
            }
        }, estimate: Widgets.CardHeightFor(ImGui.GetTextLineHeightWithSpacing() * 3.4f));
    }

    /// <summary>
    /// One entry this cycle: district icon, "District · Ward · Plot" with size and buyer, then who entered and the deposit
    /// (and, while waiting, entries and chance). On the right: the result, Won / Lost while waiting, and •••.
    /// </summary>
    private void DrawEntryRow(LotteryEntry entry)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var character = plugin.Store.Characters.Find(entry.CharacterId);
        var start = ImGui.GetCursorPosY();
        var twoLines = (ImGui.GetTextLineHeight() * 2) + ImGui.GetStyle().ItemSpacing.Y;
        ImGui.SetCursorPosY(start + ((twoLines - ImGui.GetTextLineHeight()) / 2));
        Widgets.DistrictIcon(entry.District);
        ImGui.SameLine(0, 10 * scale);
        ImGui.SetCursorPosY(start);
        using (ImRaii.Group())
        {
            ImGui.TextColored(Theme.Text, $"{ShortDistrict(entry.District)} · Ward {entry.Ward} · Plot {entry.Plot}");
            CopyAddressOnClick(entry.District, entry.Ward, entry.Plot);

            // Size and buyer sit on the second line: beside the address they took the icon's line offset and sat low.
            var details = $"{character?.Name ?? "Unknown character"} · {entry.Size} · {HousingInfo.Name(entry.Buyer)} · {Gil.Short(entry.Deposit)} deposit";
            ImGui.TextColored(Theme.Muted, details);
            if (entry.Outcome == EntryOutcome.Entered
                && plugin.Store.FindLive(entry.World, entry.District, entry.Ward, entry.Plot) is { } live
                && OutlookOf(live, DateTimeOffset.UtcNow) is { } outlook)
            {
                if (outlook.Count.Reported is { } n)
                {
                    ImGui.SameLine(0, 0);
                    ImGui.TextColored(Theme.Muted, $" · {n} {(n == 1 ? "entry" : "entries")}");
                }

                if ((outlook.ProjectedChance ?? outlook.CurrentChance) is { } chance)
                {
                    ImGui.SameLine(0, 0);
                    ImGui.TextColored(Theme.Muted, " · ");
                    ImGui.SameLine(0, 0);
                    ImGui.TextColored(Theme.Prediction, $"{OddsFormat.Percent(chance)} chance");
                }
            }
        }

        // Right: the result, the next steps while one is due, and the ••• menu.
        var next = entry.Outcome is EntryOutcome.Entered or EntryOutcome.Won or EntryOutcome.Lost ? EntryLedger.NextOutcomes(entry.Outcome) : [];
        var style = ImGui.GetStyle();
        var status = entry.Outcome == EntryOutcome.Refunded ? "✓ Refunded" : OutcomeLabel(entry.Outcome);
        var buttonsWidth = next.Sum(o => ImGui.CalcTextSize(ActionLabel(o)).X + (style.FramePadding.X * 2) + style.ItemSpacing.X);
        Widgets.SameLineRight(Widgets.PillWidth(status) + buttonsWidth + ImGui.GetFrameHeight() + style.ItemSpacing.X);
        var mid = start + ((twoLines - ImGui.GetFrameHeight()) / 2);
        ImGui.SetCursorPosY(mid + ((ImGui.GetFrameHeight() - ImGui.GetTextLineHeight()) / 2));
        Widgets.Pill(status, LotteryOutcomeColor(entry.Outcome));
        foreach (var outcome in next)
        {
            ImGui.SameLine();
            ImGui.SetCursorPosY(mid);
            if (ImGui.Button($"{ActionLabel(outcome)}##{entry.Id}-{outcome}"))
            {
                plugin.Store.Entries.SetOutcome(entry.Id, outcome);
                plugin.Store.Save();
            }
        }

        ImGui.SameLine();
        ImGui.SetCursorPosY(mid);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        if (Widgets.IconButton($"##more-{entry.Id}", FontAwesomeIcon.EllipsisH))
        {
            ImGui.OpenPopup($"##entry-menu-{entry.Id}");
        }

        ImGui.PopStyleColor();
        DrawEntryMenu(entry);
        ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), start + twoLines + style.ItemSpacing.Y));
    }

    /// <summary>The ••• menu (and right-click menu in History): change the result, or delete the record.</summary>
    private void DrawEntryMenu(LotteryEntry entry)
    {
        using var popup = ImRaii.Popup($"##entry-menu-{entry.Id}");
        if (!popup)
        {
            return;
        }

        ImGui.TextColored(Theme.Muted, "Change result");
        foreach (var outcome in Enum.GetValues<EntryOutcome>().Where(o => o != entry.Outcome))
        {
            if (ImGui.Selectable($"{OutcomeLabel(outcome)}##{entry.Id}-set-{outcome}"))
            {
                plugin.Store.Entries.SetOutcome(entry.Id, outcome);
                plugin.Store.Save();
            }
        }

        ImGui.Separator();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Danger);
        if (ImGui.Selectable($"Delete this record##{entry.Id}-delete"))
        {
            plugin.Store.Entries.Remove(entry.Id);
            plugin.Store.Save();
        }

        ImGui.PopStyleColor();
    }

    /// <summary>Earlier cycles, newest first: cycle, plot, who, deposit, result. Right-click a row to change or delete it.</summary>
    private void DrawEntryHistory(List<LotteryEntry> earlier)
    {
        using var table = ImRaii.Table("##lottery-history-table", 5, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.RowBg);
        if (!table)
        {
            return;
        }

        ImGui.TableSetupColumn("Cycle", ImGuiTableColumnFlags.WidthStretch, 0.7f);
        ImGui.TableSetupColumn("Plot", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("Character", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("Deposit", ImGuiTableColumnFlags.WidthStretch, 0.8f);
        ImGui.TableSetupColumn("Result", ImGuiTableColumnFlags.WidthStretch, 0.9f);
        ImGui.TableNextRow();
        foreach (var header in new[] { "Cycle", "Plot", "Character", "Deposit", "Result" })
        {
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Faint, header);
        }

        foreach (var entry in earlier)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var closed = TimeZoneInfo.ConvertTime(plugin.Store.Clock.CycleAt(entry.CycleStart).ResultsStartAt, TimeZoneInfo.Local);
            ImGui.TextColored(Theme.Muted, $"{closed:d MMM}");
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip($"Entries closed {closed:dddd d MMMM yyyy}");
            }

            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Text, $"{ShortDistrict(entry.District)} · Ward {entry.Ward} · Plot {entry.Plot}");
            CopyAddressOnClick(entry.District, entry.Ward, entry.Plot);
            ImGui.SameLine(0, 6 * ImGuiHelpers.GlobalScale);
            ImGui.TextColored(Theme.Faint, $"· {entry.Size}");
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Muted, plugin.Store.Characters.Find(entry.CharacterId)?.Name ?? "Unknown character");
            ImGui.TableNextColumn();
            ImGui.TextColored(Theme.Muted, Gil.Short(entry.Deposit));
            ImGui.TableNextColumn();
            var result = OutcomeLabel(entry.Outcome);
            var x = ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(result).X);
            ImGui.SetCursorPosX(x);
            ImGui.TextColored(LotteryOutcomeColor(entry.Outcome), result);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Right-click to change the result or delete this record");
            }

            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                ImGui.OpenPopup($"##entry-menu-{entry.Id}");
            }

            DrawEntryMenu(entry);
        }
    }

    /// <summary>Outcome colours on the Lottery tab: a refund is done and good, so it's green here.</summary>
    private static Vector4 LotteryOutcomeColor(EntryOutcome outcome) => outcome == EntryOutcome.Refunded ? Theme.Good : OutcomeColor(outcome);

    private static string ActionLabel(EntryOutcome outcome) => outcome switch
    {
        EntryOutcome.Won => "Won",
        EntryOutcome.Lost => "Lost",
        EntryOutcome.Claimed => "Claimed",
        EntryOutcome.Forfeited => "Missed",
        EntryOutcome.Refunded => "Refunded",
        _ => outcome.ToString(),
    };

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
