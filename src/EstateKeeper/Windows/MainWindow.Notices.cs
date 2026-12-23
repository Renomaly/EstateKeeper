using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Live;

namespace EstateKeeper.Windows;

/// <summary>Notices at the top of the Overview, shown only when something isn't working for the player (mock-up approved 2026-12-23).</summary>
internal sealed partial class MainWindow
{
    private void DrawNotices(DateTimeOffset now)
    {
        DrawEnglishOnlyNotice();
        DrawNoWorlds();
        DrawLivePaused(now);
    }

    /// <summary>One line while no world is watched, since there are no plots, entry counts or odds to show without one.</summary>
    private void DrawNoWorlds()
    {
        if (plugin.Configuration.WatchedWorlds.Count > 0)
        {
            return;
        }

        AutoCard("##no-worlds", Theme.Surface, () =>
        {
            const string Add = "Add a world";
            var buttonWidth = ImGui.CalcTextSize(Add).X + (ImGui.GetStyle().FramePadding.X * 2);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, "No worlds watched");
            const string Why = "· add one to see its plots, entries and odds";
            if (Widgets.FreeAfterLastItem() >= ImGui.CalcTextSize(Why).X + buttonWidth + (ImGui.GetStyle().ItemSpacing.X * 2))
            {
                ImGui.SameLine();
                ImGui.TextColored(Theme.Muted, Why);
            }

            Widgets.SameLineRight(buttonWidth);
            if (ImGui.Button(Add))
            {
                plugin.OpenWorldSettings();
            }
        }, Widgets.CardHeightFor(ImGui.GetFrameHeightWithSpacing()));
        ImGuiHelpers.ScaledDummy(4f);
    }

    /// <summary>One line while the PaissaDB connection is down, with a Reconnect button. The reason is on the hover.</summary>
    private void DrawLivePaused(DateTimeOffset now)
    {
        var live = plugin.Live;
        if (live.PausedSince(now) is not { } since)
        {
            return;
        }

        const string Detail = "Entry counts may be out of date.";
        AutoCard("##live-paused", Theme.Surface, () =>
        {
            var button = live.CanReconnect || live.MustWait(now) ? "Reconnect" : "Connecting…";
            var buttonWidth = ImGui.CalcTextSize(button).X + (ImGui.GetStyle().FramePadding.X * 2);
            using (ImRaii.Group())
            {
                ImGui.AlignTextToFramePadding();
                Widgets.Dot(Theme.Results, besideButton: true);
                ImGui.SameLine();
                ImGui.TextColored(Theme.Results, LivePause.Text(TimeZoneInfo.ConvertTime(since, TimeZoneInfo.Local), TimeZoneInfo.ConvertTime(now, TimeZoneInfo.Local)));

                // The grey part gives way first in a narrow window; the hover always has it.
                const string Short = "· entry counts may be out of date";
                if (Widgets.FreeAfterLastItem() >= ImGui.CalcTextSize(Short).X + buttonWidth + (ImGui.GetStyle().ItemSpacing.X * 2))
                {
                    ImGui.SameLine();
                    ImGui.TextColored(Theme.Muted, Short);
                }
            }

            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip(live.LastError is { } reason ? $"{Detail}\n\n{reason}" : Detail);
            }

            Widgets.SameLineRight(buttonWidth);
            using (ImRaii.Disabled(!live.CanReconnect))
            {
                if (ImGui.Button($"{button}###live-reconnect"))
                {
                    live.RefreshNow(now);
                }
            }
        }, Widgets.CardHeightFor(ImGui.GetFrameHeightWithSpacing()));
        ImGuiHelpers.ScaledDummy(4f);
    }

    /// <summary>
    /// Tells players whose game isn't in English what can't work: placards, lottery messages, market boards and
    /// summoning bells are recognised by their English text. Shown until they press Got it.
    /// </summary>
    private void DrawEnglishOnlyNotice()
    {
        if (plugin.Configuration.EnglishOnlyNoticeSeen || Plugin.DataManager.Language == ClientLanguage.English)
        {
            return;
        }

        AutoCard("##english-only", Theme.Surface, () =>
        {
            ImGui.TextColored(Theme.Text, "Some features only work with the game in English");
            Widgets.WrappedText(Theme.Muted, "EstateKeeper can't read placards, or record your lottery entries, results and refunds by itself, in other languages yet. You can still add them in the Lottery tab. Automatic shopping can't find market boards or summoning bells either.");
            ImGuiHelpers.ScaledDummy(2f);
            if (ImGui.Button("Open Lottery"))
            {
                Navigate(NavTarget.Open(MainTab.Lottery));
            }

            ImGui.SameLine();
            if (ImGui.Button("Got it##english-only"))
            {
                plugin.Configuration.EnglishOnlyNoticeSeen = true;
                plugin.SaveConfiguration();
            }
        }, Widgets.CardHeightFor((ImGui.GetTextLineHeightWithSpacing() * 3) + ImGui.GetFrameHeightWithSpacing()));
        ImGuiHelpers.ScaledDummy(4f);
    }
}
