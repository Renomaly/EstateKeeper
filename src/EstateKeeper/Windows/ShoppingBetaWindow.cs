using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace EstateKeeper.Windows;

/// <summary>
/// The automatic shopping (beta) warning (Renomaly approved estatekeeper/shopping-beta-concept.png, 2026-12-16). It opens
/// by itself once after the update or a fresh install, so everyone learns the beta is there, and again whenever someone
/// turns the beta on without having accepted it. Turning it on needs the box ticked; closing it leaves it off.
/// </summary>
internal sealed class ShoppingBetaWindow : Window
{
    private const float Width = 540;
    private readonly Plugin plugin;
    private IDisposable? style;
    private bool ticked;

    public ShoppingBetaWindow(Plugin plugin)
        : base("Automatic shopping (Beta)##shopping-beta", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.AlwaysAutoResize)
    {
        this.plugin = plugin;
        BgAlpha = 1f;
    }

    /// <summary>Gets or sets a value indicating whether it was opened by turning the switch on, not by itself after the update.</summary>
    public bool FromSwitch { get; set; }

    /// <summary>Opens the warning.</summary>
    /// <param name="fromSwitch">Whether the player is turning the beta on.</param>
    public void Show(bool fromSwitch)
    {
        FromSwitch = fromSwitch;
        ticked = false;
        IsOpen = true;
        focus = true;
    }

    // Renomaly's test, 2026-12-16: opened from Settings it came up behind the other windows. Focus it as it first draws.
    private bool focus;

    public override void PreDraw()
    {
        style = Theme.Push();
        if (focus)
        {
            focus = false;
            ImGui.SetNextWindowFocus();
        }
    }

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    public override void OnOpen()
    {
        var viewport = ImGui.GetMainViewport();
        Position = viewport.Pos + (viewport.Size / 2) - (new Vector2(Width, 380) * ImGuiHelpers.GlobalScale / 2);
        PositionCondition = ImGuiCond.Appearing;
    }

    public override void Draw()
    {
        using var contentStyle = Theme.PushContent();
        var scale = ImGuiHelpers.GlobalScale;
        var config = plugin.Configuration;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (Width * scale));
        using (plugin.Fonts.Title.Push())
        {
            ImGui.TextColored(Theme.Text, FromSwitch ? "Turn on automatic shopping" : "New: automatic shopping");
        }

        ImGui.SameLine(0, 10 * scale);
        Widgets.Pill("BETA", Theme.Caution);
        if (!FromSwitch)
        {
            ImGui.TextColored(Theme.Text, "Decorate's Shopping Planner can now do the shopping for you. It's off until you turn it on.");
            ImGuiHelpers.ScaledDummy(2f);
        }

        ImGui.TextColored(Theme.Muted, "A run moves your character for you: it teleports and changes world or data centre (with Lifestream), walks to merchants and market boards (with vnavmesh), buys, and hands items to or takes them from your retainers.");
        ImGuiHelpers.ScaledDummy(4f);
        ImGui.TextColored(Theme.Caution, "Third-party tools are against Square Enix's terms of service, and tools that act in the game are riskier than ones that only show information. Use it at your own risk.");
        ImGuiHelpers.ScaledDummy(4f);
        foreach (var point in new[]
        {
            "It's a beta. A run can stop partway, skip an item, or leave some pieces for you to buy by hand.",
            "Stay at your keyboard. Stop or Pause works at any time.",
            "It never goes over your spending limit or below the gil you keep, and every purchase is kept in the run's report, even after a crash.",
        })
        {
            ImGui.Bullet();
            ImGui.SameLine();
            ImGui.TextColored(Theme.Muted, point);
        }

        ImGui.PopTextWrapPos();
        ImGuiHelpers.ScaledDummy(6f);
        ImGui.Checkbox("I understand and want to use automatic shopping.", ref ticked);
        ImGuiHelpers.ScaledDummy(6f);

        var later = FromSwitch ? "Cancel" : "Not now";
        var style = ImGui.GetStyle();
        var buttons = ImGui.CalcTextSize(later).X + ImGui.CalcTextSize("Turn it on").X + (style.FramePadding.X * 4) + style.ItemSpacing.X;
        if (!FromSwitch)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Faint, "You can turn it on later in Settings > Decorate.");
            ImGui.SameLine();
        }

        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (Width * scale) - buttons - (ImGui.GetCursorPosX() - style.WindowPadding.X)));
        if (ImGui.Button(later))
        {
            IsOpen = false;
        }

        ImGui.SameLine();
#if QA_BUILD
        // The QA build never acts in the game, so it never records the opt-in either.
        using (ImRaii.Disabled(true))
        {
            Widgets.PrimaryButton("Turn it on");
        }

        ImGui.TextColored(Theme.Faint, "Automatic shopping is disabled in the QA build.");
#else
        using (ImRaii.Disabled(!ticked))
        {
            if (Widgets.PrimaryButton("Turn it on"))
            {
                config.AutomaticShoppingAcknowledgedAt = DateTimeOffset.UtcNow;
                config.AutomaticShoppingOn = true;
                plugin.SaveConfiguration();
                Plugin.Log.Information("[shopping] automatic shopping (beta) warning accepted and turned on");
                IsOpen = false;
            }
        }
#endif
    }
}
