using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>One-click recording of the plot from the last placard you opened.</summary>
internal sealed partial class MainWindow
{
    private string? placardError;

    /// <summary>Gets the placard to offer, if the character it was read for can still record an entry this cycle.</summary>
    private SeenPlacard? OfferablePlacard(DateTimeOffset now, LotteryState state)
    {
        if (plugin.Placards.Last is not { } seen || state.Phase != LotteryPhase.Entry || !state.Cycle.Contains(seen.SeenAt))
        {
            return null;
        }

        return plugin.Store.Entries.InCycle(now).Any(e => e.CharacterId == seen.CharacterId) ? null : seen;
    }

    private void DrawPlacardOffer(DateTimeOffset now, LotteryState state)
    {
        if (OfferablePlacard(now, state) is not { } seen)
        {
            return;
        }

        var info = seen.Info;
        var character = plugin.Store.Characters.Find(seen.CharacterId);
        var lines = placardError is null ? 3.4f : 4.4f;
        Widgets.Card("##placard-offer", Widgets.CardHeightFor((ImGui.GetTextLineHeightWithSpacing() * lines) + ImGui.GetFrameHeight()), () =>
        {
            Widgets.IconTile(FontAwesomeIcon.Sign, Theme.Accent);
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Muted, seen.AlreadyEntered
                ? "The game says you've already entered this cycle. Was it this plot?"
                : "You opened this placard. Did you enter the lottery?");
            ImGui.TextColored(Theme.Text, info.Label);
            ImGui.TextColored(Theme.Faint, $"{character?.Name ?? "This character"} · {seen.World} · {info.Size} · {Gil.Full(info.Price)}");
            ImGui.EndGroup();

            if (placardError is not null)
            {
                ImGui.TextColored(Theme.Danger, placardError);
            }

            if (Widgets.PrimaryButton("Record this entry"))
            {
                RecordPlacard(seen, now);
            }

            ImGui.SameLine();
            if (ImGui.Button("Not this one"))
            {
                plugin.Placards.Clear();
                placardError = null;
            }
        });
        ImGuiHelpers.ScaledDummy(4f);
    }

    private void RecordPlacard(SeenPlacard seen, DateTimeOffset now)
    {
        try
        {
            plugin.Store.Entries.Add(
                new LotteryEntry
                {
                    CharacterId = seen.CharacterId,
                    World = seen.World,
                    District = seen.Info.District,
                    Ward = seen.Info.Ward,
                    Plot = seen.Info.Plot,
                    Size = seen.Info.Size,
                    Buyer = seen.Info.DefaultBuyer,
                    Deposit = seen.Info.Price,
                },
                now);
            plugin.Store.Save();
            plugin.Placards.Clear();
            placardError = null;
        }
        catch (InvalidOperationException ex)
        {
            placardError = ex.Message;
        }
    }
}
