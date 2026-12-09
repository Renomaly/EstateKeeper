using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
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

    private void DrawEntries(DateTimeOffset now, LotteryState state)
    {
        var ledger = plugin.Store.Entries;

        DrawPlacardOffer(now, state);
        if (draft is null)
        {
            if (state.Phase == LotteryPhase.Entry)
            {
                if (Widgets.PrimaryButton("+  Record an entry"))
                {
                    draft = EntryDraft.For(plugin, Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0);
                    entryError = null;
                }

                ImGui.SameLine();
                ImGui.TextColored(Theme.Faint, "Or open the plot's placard in game and EstateKeeper fills it in.");
            }
            else
            {
                Widgets.Hint("New entries open when the results period ends. Mark this cycle's results below.");
            }
        }
        else
        {
            DrawEntryForm(now);
        }

        ImGuiHelpers.ScaledDummy(4f);

        var all = ledger.All;
        DrawEntryRecord(all);
        if (all.Count == 0)
        {
            Widgets.Eyebrow("Entries");
            Widgets.Hint("Nothing recorded yet. EstateKeeper tracks each entry's deposit, result, claim deadline and refund window.");
            return;
        }

        foreach (var group in all.GroupBy(e => e.CycleStart))
        {
            var cycle = plugin.Store.Clock.CycleAt(group.Key);
            var label = cycle.Contains(now) ? "This cycle" : $"Cycle of {Theme.LocalDate(cycle.EntryStartsAt).Split(',')[0]}";
            Widgets.Eyebrow(label);
            foreach (var entry in group)
            {
                DrawEntryRow(entry);
            }

            ImGuiHelpers.ScaledDummy(4f);
        }
    }

    private void DrawEntryRecord(IReadOnlyList<LotteryEntry> all)
    {
        var record = plugin.Store.RecordOf();
        if (record.Decided == 0)
        {
            return;
        }

        Widgets.Eyebrow("Your lottery record");
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var width = (ImGui.GetContentRegionAvail().X - (spacing * 3)) / 4;
        Widgets.StatTile("##record-won", width, "Successful", record.Won.ToString(), Theme.Entry, () => plugin.Fonts.Stat);
        ImGui.SameLine();
        Widgets.StatTile("##record-lost", width, "Unsuccessful", record.Lost.ToString(), Theme.Text, () => plugin.Fonts.Stat);
        ImGui.SameLine();
        Widgets.StatTile("##record-rate", width, "Win rate", $"{record.WinRate:P0}", Theme.Text, () => plugin.Fonts.Stat);
        ImGui.SameLine();
        Widgets.StatTile("##record-waiting", width, "Awaiting results", record.Pending.ToString(), Theme.Muted, () => plugin.Fonts.Stat);

        if (record.LossStreak >= 2)
        {
            ImGui.TextColored(Theme.Muted, $"{record.LossStreak} unsuccessful in a row since your last win.");
        }

        var characters = all.Select(e => e.CharacterId).Concat((plugin.Store.Data.ClearedRecord ?? []).Keys).Distinct().ToList();
        if (characters.Count > 1)
        {
            foreach (var id in characters)
            {
                var r = plugin.Store.RecordOf(id);
                if (r.Decided == 0)
                {
                    continue;
                }

                var name = plugin.Store.Characters.Find(id)?.Name ?? "Unknown character";
                ImGui.TextColored(Theme.Text, name);
                ImGui.SameLine();
                ImGui.TextColored(Theme.Muted, $"{r.Won} successful · {r.Lost} unsuccessful · {r.WinRate:P0} win rate");
            }
        }

        ImGuiHelpers.ScaledDummy(6f);
    }

    private void DrawEntryRow(LotteryEntry entry)
    {
        var ledger = plugin.Store.Entries;
        var character = plugin.Store.Characters.Find(entry.CharacterId);

        Widgets.IconTile(FontAwesomeIcon.Home, OutcomeColor(entry.Outcome));
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(Theme.Text, entry.PlotLabel);
        ImGui.TextColored(Theme.Muted, $"{character?.Name ?? "Unknown character"} · {entry.World} · {HousingInfo.Name(entry.Buyer)} · {entry.Size}");
        ImGui.TextColored(Theme.Faint, Gil.Full(entry.Deposit));
        if (LiveOddsLine(entry) is { } odds)
        {
            ImGui.TextColored(Theme.Entry, odds);
        }

        ImGui.EndGroup();

        var next = EntryLedger.NextOutcomes(entry.Outcome);
        var buttons = next.Select(ActionLabel).ToList();
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var buttonsWidth = buttons.Sum(b => ImGui.CalcTextSize(b).X + (ImGui.GetStyle().FramePadding.X * 2) + spacing);
        var status = OutcomeLabel(entry.Outcome);
        Widgets.SameLineRight(Widgets.PillWidth(status) + buttonsWidth + ImGui.GetFrameHeight() + spacing);
        Widgets.Pill(status, OutcomeColor(entry.Outcome));

        foreach (var outcome in next)
        {
            ImGui.SameLine();
            if (ImGui.Button($"{ActionLabel(outcome)}##{entry.Id}-{outcome}"))
            {
                ledger.SetOutcome(entry.Id, outcome);
                plugin.Store.Save();
            }
        }

        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        if (Widgets.IconButton($"##remove-{entry.Id}", FontAwesomeIcon.TrashAlt))
        {
            ledger.Remove(entry.Id);
            plugin.Store.Save();
        }

        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Delete this record");
        }

        ImGuiHelpers.ScaledDummy(2f);
    }

    /// <summary>Live entry count and odds for an entry still waiting on its result, if PaissaDB has it.</summary>
    private string? LiveOddsLine(LotteryEntry entry)
    {
        if (entry.Outcome != EntryOutcome.Entered
            || plugin.Store.FindLive(entry.World, entry.District, entry.Ward, entry.Plot) is not { IsLottery: true, Entries: { } n } live)
        {
            return null;
        }

        if (!ObservationCheck.CountIsCurrent(live, plugin.Store.Clock, DateTimeOffset.UtcNow))
        {
            return "Entry count not seen yet this period";
        }

        var line = $"{n} {(n == 1 ? "entry" : "entries")}{CountAge(live)} · {WinOdds.Describe(n, includesYou: true)}";
        return ProjectedOddsText(n, includesYou: true, live) is { } projected ? $"{line} · {projected}" : line;
    }

    /// <summary>Describes the odds when entries close, such as "likely 1 in 20 to 30 at the close", or null outside entry periods.</summary>
    private string? ProjectedOddsText(int entries, bool includesYou, LivePlot? plot = null)
    {
        var now = DateTimeOffset.UtcNow;
        var state = plugin.Store.Clock.StateAt(now);
        if (state.Phase != LotteryPhase.Entry
            || plugin.Store.Projection(now).Project(entries, EntryProjection.Progress(state.Cycle, now), plot is null ? null : PlotTraits.Of(plot)) is not { } projected)
        {
            return null;
        }

        var extra = includesYou ? 0 : 1;
        var basis = projected.Basis.Length > 0 ? $" (from {projected.Basis})" : string.Empty;
        if (projected.High + extra <= 1)
        {
            return "likely uncontested" + basis;
        }

        var low = Math.Max(1, projected.Low + extra);
        var high = Math.Max(1, projected.High + extra);
        return (low == high ? $"likely 1 in {low} at the close" : $"likely 1 in {low} to {high} at the close") + basis;
    }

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
