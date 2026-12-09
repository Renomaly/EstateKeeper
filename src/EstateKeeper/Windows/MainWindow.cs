using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>The main EstateKeeper window: lottery schedule and known characters.</summary>
internal sealed class MainWindow : Window
{
    private const int UpcomingCycles = 3;
    private readonly Plugin plugin;

    public MainWindow(Plugin plugin)
        : base("EstateKeeper###EstateKeeperMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 300),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void Draw()
    {
        var now = DateTimeOffset.UtcNow;
        DrawLotteryStatus(now);
        ImGui.Spacing();
        ImGui.Separator();
        DrawCharacters();

        ImGui.Spacing();
        if (ImGui.Button("Settings"))
        {
            plugin.ToggleConfigUi();
        }
    }

    private static string Local(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.Local).ToString("ddd d MMM, h:mm tt");

    private void DrawLotteryStatus(DateTimeOffset now)
    {
        var clock = plugin.Store.Clock;
        var state = clock.StateAt(now);
        var phase = state.Phase == LotteryPhase.Entry ? "Entry period" : "Results period";

        ImGui.Text($"Lottery: {phase}");
        ImGui.Text($"Ends {Local(state.PhaseEndsAt)} (in {AlertMessages.Duration(state.Remaining)})");

        ImGui.Spacing();
        if (ImGui.BeginTable("##cycles", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn("Entry opens");
            ImGui.TableSetupColumn("Entry closes");
            ImGui.TableSetupColumn("Results close");
            ImGui.TableHeadersRow();

            foreach (var cycle in clock.CyclesFrom(now, UpcomingCycles))
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text(Local(cycle.EntryStartsAt));
                ImGui.TableNextColumn();
                ImGui.Text(Local(cycle.ResultsStartAt));
                ImGui.TableNextColumn();
                ImGui.Text(Local(cycle.EndsAt));
            }

            ImGui.EndTable();
        }
    }

    private void DrawCharacters()
    {
        var characters = plugin.Store.Characters.All;
        ImGui.Text($"Characters ({characters.Count})");

        if (characters.Count == 0)
        {
            ImGui.TextWrapped("Log in with each character once and EstateKeeper will remember it.");
            return;
        }

        if (ImGui.BeginTable("##characters", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn("Name");
            ImGui.TableSetupColumn("Home world");
            ImGui.TableSetupColumn("Account");
            ImGui.TableHeadersRow();

            foreach (var character in characters)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text(character.Name);
                ImGui.TableNextColumn();
                ImGui.Text(character.HomeWorldName);
                ImGui.TableNextColumn();
                ImGui.Text(character.AccountTag ?? "-");
            }

            ImGui.EndTable();
        }
    }
}
