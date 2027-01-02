using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>Settings › Integrations: the services EstateKeeper reads from and the plugins it works with.</summary>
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
            "Takes you to a plot, a home or a friend's house when you press Travel: it teleports, changes world, picks the ward and walks to the door. Comes from its author's own plugin repository.",
            "Travel to plots, homes and friends' houses, and a shopping run's travel to other worlds and to merchants in housing districts",
            "no Travel to those, and a shopping run can't change world or reach merchants in housing districts"),
        ("vnavmesh", "vnavmesh",
            "Walks your character to merchants and market boards on a shopping run, to a summoning bell, and to a plot in the district you're already in. MappingTheRealm, which is taking its place, does the same. Both come from the Puni.sh plugin repository.",
            "walking to merchants and market boards on a shopping run, to summoning bells, and to plots nearby",
            "EstateKeeper still teleports, flags the merchant on your map and says how far the bell is"),
        ("Artisan", Integrations.Artisan,
            "Crafts lists of items. Comes from the Puni.sh plugin repository.",
            "Copy for Artisan, for the furnishings a project crafts",
            "the Copy for Artisan button stays hidden"),
    ];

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
    /// One service or plugin: its name, what it does and a few more lines, with how it's doing and a button at the right.
    /// It only says what EstateKeeper can really tell.
    /// </summary>
    private void ServiceRow(string name, string why, Action? lines, string status, Vector4 colour, (string Label, bool Primary, bool Disabled, Action Click)? button)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var flash = FlashBegin(name);
        var top = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        Widgets.Rule(top, width);

        var pad = 9 * scale;
        var line = 21 * scale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), top);
        pen.Write(fonts.Strong, 0, 9, 21, Theme.Text, name);
        var said = pen.Right(fonts.NoteMedium, width / scale, 9, 21, colour, status);
        ImGui.GetWindowDrawList().AddCircleFilled(pen.At(said - 10, 9 + 10.5f), 3.5f * scale, ImGui.GetColorU32(colour));

        var wide = button is { } b ? Widgets.ButtonWidth(b.Label) : 0;
        var bottom = top.Y + pad + line;
        ImGui.SetCursorScreenPos(new Vector2(top.X, bottom));
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - (wide > 0 ? wide + (20 * scale) : 0));
        ImGui.TextColored(Theme.Muted, why);
        using (fonts.Note.Push())
        {
            lines?.Invoke();
        }

        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var end = ImGui.GetItemRectMax().Y;
        if (button is { } action)
        {
            ImGui.SetCursorScreenPos(new Vector2(top.X + width - wide, bottom + (6 * scale)));
            using (ImRaii.Disabled(action.Disabled))
            {
                if (action.Primary ? Widgets.PrimaryButton(action.Label) : Widgets.Button(action.Label))
                {
                    action.Click();
                }
            }

            end = Math.Max(end, ImGui.GetItemRectMax().Y);
        }

        ImGui.SetCursorScreenPos(new Vector2(top.X, end + pad));
        FlashEnd(flash);
    }

    private void DrawDataServices()
    {
        var now = DateTimeOffset.UtcNow;
        var live = plugin.Live;
        ServiceRow("PaissaDB", "Open plots and lottery entry counts for your watched worlds, from the service behind PaissaHouse. Read only: EstateKeeper never uploads to it.",
            () =>
            {
                foreach (var world in Config.WatchedWorlds)
                {
                    var data = plugin.Store.LiveWorld(world);
                    ImGui.TextColored(Theme.Muted, data is null
                        ? $"{world}: not loaded yet"
                        : $"{world}: {data.Plots.Count} open plots, last change {Core.Lottery.AlertMessages.Ago(now - data.FetchedAt)}");
                }

                if (live.LastError is { } error)
                {
                    ImGui.TextColored(Theme.Lost, error);
                }
            },
            live.Status.Words,
            Theme.Quiet(live.Status.Tone),
            ("Reconnect##paissa", false, !live.CanRefreshNow(now), () => live.RefreshNow(now)));

        if (Fold("paissa-how", "How the live connection works"))
        {
            Note("EstateKeeper only reads from PaissaDB and never uploads anything. As PaissaDB's maintainer asked, it loads each watched world once, then stays connected and receives only the changes as they happen, the same way the PaissaHouse website does. PaissaDB ends every connection once a day; EstateKeeper then reconnects once by itself and loads each watched world once more. Entry counts are only as fresh as the last time someone running PaissaHouse passed the plot, so older counts say how old they are. Installing PaissaHouse too keeps the data fresh for everyone.");
            EndFold();
        }

        var feed = plugin.Prices.Live;
        ServiceRow("Universalis", "Market board prices. Asked when you check prices, open a project, browse furnishings or plan a shopping trip, and every 3 hours for price drops.",
            () => ImGui.TextColored(Theme.Muted, Config.UniversalisLiveFeed
                ? "The live feed runs while a project is open. Live price updates are on (Shopping › Pricing)."
                : "Live price updates are off (Shopping › Pricing). Prices are fetched when you check them."),
            !Config.UniversalisLiveFeed ? "Live feed off" : feed.Connected ? "Live feed connected" : "Live feed not connected",
            Config.UniversalisLiveFeed && feed.Connected ? Theme.Good : Theme.Muted,
            null);
        Note("Lottery history counts and connection details are under Data and privacy › Diagnostics.");
    }

    private void DrawCompanions()
    {
        Note("Install opens Dalamud's plugin installer on that plugin, where you click Install. EstateKeeper shares nothing with these plugins beyond what each line says.");
        ImGuiHelpers.ScaledDummy(2f);

        var installed = Plugin.PluginInterface.InstalledPlugins.ToList();
        foreach (var (name, internalName, why, usedFor, without) in Companions)
        {
            // Match the display name too: a plugin's internal name isn't always what its author calls it.
            var found = installed
                .Where(p => p.InternalName.Equals(internalName, StringComparison.OrdinalIgnoreCase) || p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(p => p.IsLoaded)
                .FirstOrDefault();
            // MappingTheRealm walks in vnavmesh's place. Gather & Chill still asks for vnavmesh itself, so its button stays then.
            var standIn = internalName == Integrations.Vnavmesh && NavmeshWalker.Provider == Integrations.MappingTheRealm;
            var (status, colour) = standIn ? ("MappingTheRealm does this", Theme.Good)
                : found is null ? ("Not installed", Theme.Muted)
                : found.IsLoaded ? ("Ready", Theme.Good)
                : ("Installed, turned off", Theme.Muted);
            Action open = () => Plugin.PluginInterface.OpenPluginInstallerTo(
                found is null ? PluginInstallerOpenKind.AllPlugins : PluginInstallerOpenKind.InstalledPlugins,
                name);
            ServiceRow(name, why,
                () =>
                {
                    ImGui.TextColored(Theme.Muted, $"Used for: {usedFor}.");
                    ImGui.TextColored(Theme.Muted, $"Without it: {without}.");
                    if (internalName == Integrations.Vnavmesh && NavmeshWalker.StandInOff)
                    {
                        ImGui.TextColored(Theme.Text, $"MappingTheRealm can do this too. Type {NavmeshWalker.StandInCommand} in chat to turn that on.");
                    }
                },
                status,
                colour,
                (standIn && !Integrations.IsLoaded(Integrations.GatherChill)) || found is { IsLoaded: true } ? null : (found is null ? $"Install##{internalName}" : $"Enable##{internalName}", found is null, false, open));
        }
    }
}
