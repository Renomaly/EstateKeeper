using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Windows;

/// <summary>Settings › Appearance and Settings › Integrations (settings-appearance-integrations-concept.png, 2026-12-16).</summary>
internal sealed partial class ConfigWindow
{
    /// <summary>Plugins that work alongside EstateKeeper: what each adds, and what still works without it.</summary>
    private static readonly (string Name, string InternalName, string Why, string UsedFor, string Without)[] Companions =
    [
        ("PaissaHouse", "autoSweep",
            "Records open plots and entry counts as you walk the wards and uploads them to PaissaDB. That upload is PaissaHouse's own: EstateKeeper never sends anything to PaissaDB.",
            "fresher entry counts in live data, for everyone",
            "live data still works; counts are as fresh as other PaissaHouse players keep them"),
        ("Lifestream", "Lifestream",
            "Right-click a plot and travel there: it teleports, changes world, picks the ward and walks to the plot. Comes from its author's own plugin repository.",
            "Travel to a plot, and shopping run travel to merchants in housing districts and other worlds",
            "no Travel option, and a shopping run can't change world or reach merchants in housing districts"),
        ("vnavmesh", "vnavmesh",
            "Walks your character to each merchant on a Decorate shopping run. Comes from the Puni.sh plugin repository.",
            "walking to merchants on automatic shopping runs",
            "EstateKeeper teleports and flags the merchant for you to walk to"),
        ("Artisan", Integrations.Artisan,
            "Crafts lists of items. Comes from the Puni.sh plugin repository.",
            "Copy for Artisan, on a Decorate project's crafted materials",
            "the Copy for Artisan button stays hidden"),
    ];

    private void DrawAppearance()
    {
        var changed = false;
        Widgets.Eyebrow("Window behaviour");
        changed |= PickSetting(
            "Opens at",
            "What you see when you open EstateKeeper. Where I left off is the page you had open last; the others always start on that place's first page.\n\nAlerts and buttons that open EstateKeeper for something still go straight to it.",
            ["Where I left off", .. Places.All.Select(Places.Name)],
            (int)Config.OpensAt,
            v => Config.OpensAt = (OpensAt)v,
            note: "when you open EstateKeeper");
        changed |= CompactSetting("Lock position and size", "The windows stay where they are and can't be moved or resized by accident.", Config.WindowsLocked, v => Config.WindowsLocked = v, note: "can't be moved by accident");
        changed |= CompactSetting("Click through", "Clicks pass through the windows to the game, so you can keep one open while you play. Turn it off here when you want to use them again.", Config.WindowsClickThrough, v => Config.WindowsClickThrough = v, note: "clicks go to the game");
        if (Config.WindowsClickThrough)
        {
            // Click-through only applies to the main and shopping run windows; Settings always takes clicks.
            Note("Click through is on. Settings itself always stays clickable; open it any time with /estate config.", Theme.Results);
            ImGuiHelpers.ScaledDummy(2f);
        }

        ImGuiHelpers.ScaledDummy(2f);
        Widgets.Eyebrow("Display");
        var flash = FlashBegin("Background opacity");
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Text, "Background opacity");
        var opacity = (int)Math.Round(Math.Clamp(Config.WindowOpacity, 0.2f, 1f) * 100);
        Widgets.SameLineRight((180 + 18) * ImGuiHelpers.GlobalScale);
        ImGui.SetNextItemWidth(180 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt("##window-opacity", ref opacity, 20, 100, "%d%%"))
        {
            Config.WindowOpacity = opacity / 100f;
            changed = true;
        }

        RowRule();
        FlashEnd(flash);

        if (changed)
        {
            plugin.SaveConfiguration();
        }
    }

    private void DrawIntegrations()
    {
        if (Tab == 0)
        {
            DrawDataServices();
        }
        else
        {
            DrawCompanions();
        }
    }

    /// <summary>
    /// One service or plugin: name, what it does and extra lines on the left; a status line and an optional button on
    /// the right. The status is only what EstateKeeper can really tell.
    /// </summary>
    private void Card(string name, string why, Action? lines, string status, Vector4 statusColour, (string Label, bool Primary, bool Disabled, Action Click)? button)
    {
        var flash = FlashBegin(name);
        var scale = ImGuiHelpers.GlobalScale;
        var right = 18 * scale;
        var top = ImGui.GetCursorScreenPos();
        var avail = ImGui.GetContentRegionAvail().X - right;
        var statusText = "● " + status;
        var statusWidth = ImGui.CalcTextSize(statusText).X;
        var buttonWidth = button is { } b ? ImGui.CalcTextSize(b.Label.Split("##")[0]).X + (ImGui.GetStyle().FramePadding.X * 4) : 0;
        var sideWidth = Math.Max(statusWidth, buttonWidth);
        var mainWidth = Math.Max(120 * scale, avail - sideWidth - (14 * scale));

        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + mainWidth);
        ImGui.TextColored(Theme.Text, name);
        ImGui.TextColored(Theme.Muted, why);
        lines?.Invoke();
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var bottom = ImGui.GetItemRectMax().Y;

        ImGui.SetCursorScreenPos(new Vector2(top.X + avail - statusWidth, top.Y));
        ImGui.TextColored(statusColour, statusText);
        bottom = Math.Max(bottom, ImGui.GetItemRectMax().Y);
        if (button is { } action)
        {
            ImGui.SetCursorScreenPos(new Vector2(top.X + avail - buttonWidth, ImGui.GetItemRectMax().Y + (4 * scale)));
            using (ImRaii.Disabled(action.Disabled))
            {
                if (action.Primary ? Widgets.PrimaryButton(action.Label, new Vector2(buttonWidth, 0)) : ImGui.Button(action.Label, new Vector2(buttonWidth, 0)))
                {
                    action.Click();
                }
            }

            bottom = Math.Max(bottom, ImGui.GetItemRectMax().Y);
        }

        ImGui.SetCursorScreenPos(new Vector2(top.X, bottom + ImGui.GetStyle().ItemSpacing.Y));
        RowRule();
        FlashEnd(flash);
    }

    private void DrawDataServices()
    {
        var now = DateTimeOffset.UtcNow;
        var live = plugin.Live;
        var (status, colour) = live.IsConnected ? ("Connected", Theme.Entry)
            : live.IsFetching ? ("Connecting", Theme.Results)
            : ("Not connected", Theme.Faint);
        Card("PaissaDB", "Open plots and lottery entry counts for your watched worlds, from the service behind PaissaHouse. Read only: EstateKeeper never uploads to it.",
            () =>
            {
                foreach (var world in Config.WatchedWorlds)
                {
                    var data = plugin.Store.LiveWorld(world);
                    ImGui.TextColored(Theme.Faint, data is null
                        ? $"{world} · not loaded yet"
                        : $"{world} · {data.Plots.Count} open plots · last change {Core.Lottery.AlertMessages.Ago(now - data.FetchedAt)}");
                }

                if (live.LastError is { } error)
                {
                    ImGui.TextColored(Theme.Danger, error);
                }
            },
            status,
            colour,
            ("Reconnect##paissa", false, !live.CanRefreshNow(now), () => live.RefreshNow(now)));

        if (Fold("paissa-how", "How the live connection works"))
        {
            Note("EstateKeeper only reads from PaissaDB and never uploads anything. As PaissaDB's maintainer asked, it loads each watched world once, then stays connected and receives only the changes as they happen, the same way the PaissaHouse website does. Entry counts are only as fresh as the last time someone running PaissaHouse passed the plot, so older counts say how old they are. Installing PaissaHouse too keeps the data fresh for everyone.", Theme.Muted);
            EndFold();
        }

        ImGuiHelpers.ScaledDummy(4f);
        var feed = plugin.Prices.Live;
        Card("Universalis", "Furnishing prices from the market boards. Asked only when you check prices or a Decorate project is open.",
            () => ImGui.TextColored(Theme.Faint, Config.UniversalisLiveFeed
                ? "The live feed runs while a Decorate project is open. Live price updates: on (Decorate › Pricing)."
                : "Live price updates are off (Decorate › Pricing). Prices are fetched when you check them."),
            !Config.UniversalisLiveFeed ? "Live feed off" : feed.Connected ? "Live feed connected" : "Live feed not connected",
            Config.UniversalisLiveFeed && feed.Connected ? Theme.Entry : Theme.Faint,
            null);
        Note("Lottery history counts and connection details are under Data & Privacy › Diagnostics.");
    }

    private void DrawCompanions()
    {
        Note("Install opens Dalamud's plugin installer on that plugin, where you click Install. EstateKeeper shares nothing with these plugins beyond what each line says.", Theme.Muted);
        ImGuiHelpers.ScaledDummy(4f);

        var installed = Plugin.PluginInterface.InstalledPlugins.ToList();
        foreach (var (name, internalName, why, usedFor, without) in Companions)
        {
            // Match the display name too: a plugin's internal name isn't always what its author calls it.
            var found = installed
                .Where(p => p.InternalName.Equals(internalName, StringComparison.OrdinalIgnoreCase) || p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(p => p.IsLoaded)
                .FirstOrDefault();
            var (status, colour) = found is null ? ("Not installed", Theme.Faint)
                : found.IsLoaded ? ("Ready", Theme.Entry)
                : ("Installed, turned off", Theme.Results);
            Action open = () => Plugin.PluginInterface.OpenPluginInstallerTo(
                found is null ? PluginInstallerOpenKind.AllPlugins : PluginInstallerOpenKind.InstalledPlugins,
                name);
            Card(name, why,
                () =>
                {
                    ImGui.TextColored(Theme.Faint, $"Used for: {usedFor}.");
                    ImGui.TextColored(Theme.Faint, $"Without it: {without}.");
                },
                status,
                colour,
                found is { IsLoaded: true } ? null : (found is null ? $"Install##{internalName}" : $"Enable##{internalName}", found is null, false, open));
        }
    }
}
