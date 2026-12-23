using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;

namespace EstateKeeper.Windows;

/// <summary>
/// The automatic shopping (beta) warning (Renomaly approved estatekeeper/shopping-beta-concept.png, 2026-12-16). It opens
/// by itself once after the update or a fresh install, so everyone learns the beta is there, and again whenever someone
/// turns the beta on without having accepted it. Turning it on needs the box ticked; closing it leaves it off.
/// </summary>
internal sealed class ShoppingBetaWindow : Window
{
    private static readonly Vector2 FirstSize = new(560, 590);

    private readonly Plugin plugin;
    private IDisposable? style;
    private bool ticked;

    public ShoppingBetaWindow(Plugin plugin)
        : base("Automatic shopping (Beta)##shopping-beta", WindowHeader.Flags | ImGuiWindowFlags.NoSavedSettings)
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 280) };
        BgAlpha = 1f;
        WindowOptions.NoMenu(this);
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
        style = Theme.Push(ownHeader: true);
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

    public override void OnOpen() => WindowOptions.Centre(this, FirstSize);

    public override void Draw()
    {
        using var contentStyle = Theme.PushContent();
        var (title, line) = FromSwitch
            ? ("Read this first", "Before you turn it on")
            : ("Let it shop for you", "New, and off until you turn it on");
        if (WindowHeader.DrawMarket("shopping-beta", ("Automatic shopping", "BETA", string.Empty), title, line, string.Empty, [WindowHeader.Close]) is not null)
        {
            IsOpen = false;
        }

        var frame = WindowFrame.Of("shopping-beta");
        frame.Body(DrawWarning);
        var fonts = plugin.Fonts;
        var later = new WindowFrame.Button("later", FromSwitch ? "Cancel" : "Not now", () => IsOpen = false);
#if QA_BUILD
        // The QA build never acts in the game, so it never records the opt-in either.
        frame.Foot(
            [],
            [later, new WindowFrame.Button("turn-on", "Turn it on", () => { }, Main: true, On: false)],
            new Lettering.Words(fonts.Note, Theme.Muted, "Disabled in the QA build"));
#else
        ReadOnlySpan<Lettering.Words> words = FromSwitch ? [] : [new Lettering.Words(fonts.Note, Theme.Muted, "It stays in Settings › Shopping")];
        frame.Foot([], [later, new WindowFrame.Button("turn-on", "Turn it on", TurnOn, ticked ? null : "Tick the box above first", Main: true, On: ticked)], words);
#endif
    }

    private void DrawWarning()
    {
        var scale = ImGuiHelpers.GlobalScale;
        Widgets.WrappedText(Theme.Text, "Automatic shopping moves your character for you: it teleports and changes world or data centre (with Lifestream), walks to merchants and market boards (with vnavmesh), buys, and hands items to or takes them from your retainers.");
        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Icon(FontAwesomeIcon.ExclamationTriangle, Theme.Caution);
        ImGui.SameLine(0, 9 * scale);
        Widgets.WrappedText(Theme.Caution, "Third-party tools are against Square Enix's terms of service, and tools that act in the game are riskier than ones that only show information. Use it at your own risk.");
        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Bullet(Theme.Muted, "It's a beta. A run can stop partway, skip an item, or leave some pieces for you to buy by hand.");
        Widgets.Bullet(Theme.Muted, "Stay at your keyboard. Stop or Pause works at any time.");
        Widgets.Bullet(Theme.Muted, "It never goes over your spending limit or below the gil you keep, and every purchase is kept in the run's report, even after a crash.");
        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Rule(ImGui.GetCursorScreenPos(), ImGui.GetContentRegionAvail().X);
        ImGuiHelpers.ScaledDummy(4f);
        Widgets.Checkbox("I understand and want to use automatic shopping", ref ticked);
#if QA_BUILD
        Qa.QaProbe.MarkItem("shopping-beta.understand", ticked ? "selected" : null);
#endif
    }

#if !QA_BUILD
    private void TurnOn()
    {
        plugin.Configuration.AutomaticShoppingAcknowledgedAt = DateTimeOffset.UtcNow;
        plugin.Configuration.AutomaticShoppingOn = true;
        plugin.SaveConfiguration();
        Plugin.Log.Information("[shopping] automatic shopping (beta) warning accepted and turned on");
        IsOpen = false;
    }
#endif
}
