using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Windows;

/// <summary>A small popup beside a For Sale placard asking whether to watch the plot.</summary>
internal sealed class PlacardPrompt : Window
{
    private readonly Plugin plugin;
    private IDisposable? style;
    private SeenPlacard? placard;

    public PlacardPrompt(Plugin plugin)
        : base("EstateKeeper##placard-prompt", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing)
    {
        this.plugin = plugin;
        BgAlpha = 0.98f;
        RespectCloseHotkey = false;
        ShowCloseButton = false;
        plugin.Placards.PlacardRead += OnPlacardRead;
        plugin.Placards.PlacardClosed += Hide;
    }

    public void Detach()
    {
        plugin.Placards.PlacardRead -= OnPlacardRead;
        plugin.Placards.PlacardClosed -= Hide;
    }

    public override void PreDraw() => style = Theme.Push();

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    public override bool DrawConditions() => placard is not null;

    public override void Draw()
    {
        using var contentStyle = Theme.PushContent();
        if (placard is not { } seen)
        {
            return;
        }

        var info = seen.Info;
        Widgets.Eyebrow("EstateKeeper");
        ImGui.TextColored(Theme.Text, "Add this plot to your watchlist?");
        ImGuiHelpers.ScaledDummy(2f);
        ImGui.TextColored(Theme.Text, info.Label);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.Tooltip("Click to copy the address.");
        }

        if (ImGui.IsItemClicked())
        {
            var address = TravelAddress.Copyable(seen.World, info.District, info.Ward, info.Plot);
            ImGui.SetClipboardText(address);
            Plugin.NotificationManager.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
            {
                Title = "EstateKeeper",
                Content = $"Copied {address}",
                Type = Dalamud.Interface.ImGuiNotification.NotificationType.Success,
            });
        }
        ImGui.TextColored(Theme.Muted, $"{seen.World} · {info.Size} · {Gil.Full(info.Price)}");
        ImGuiHelpers.ScaledDummy(4f);

        if (Widgets.PrimaryButton("Add to watchlist"))
        {
            plugin.Store.Watchlist.Add(seen.World, info, DateTimeOffset.UtcNow);
            plugin.Store.Save();
            Plugin.ChatGui.Print($"Watching {info.Label}.", "EstateKeeper");
            Hide();
        }

        ImGui.SameLine();
        if (ImGui.Button("Not now"))
        {
            Hide();
        }

        ImGuiHelpers.ScaledDummy(2f);
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Faint);
        ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
        if (ImGui.SmallButton("Don't ask again"))
        {
            plugin.Configuration.AskToWatchPlacards = false;
            plugin.SaveConfiguration();
            Plugin.ChatGui.Print("EstateKeeper won't ask about placards any more. Turn it back on in /estate config.", "EstateKeeper");
            Hide();
        }

        ImGui.PopStyleColor(2);
    }

    private void OnPlacardRead(SeenPlacard seen, Vector2 nextToPlacard)
    {
        var now = DateTimeOffset.UtcNow;
        if (plugin.Store.Watchlist.Seen(seen.World, seen.Info, now))
        {
            plugin.Store.Save();
            return;
        }

        if (!plugin.Configuration.AskToWatchPlacards || placard?.Info == seen.Info)
        {
            return;
        }

        placard = seen;
        Position = nextToPlacard;
        PositionCondition = ImGuiCond.Always;
        IsOpen = true;
    }

    private void Hide()
    {
        placard = null;
        IsOpen = false;
    }
}
