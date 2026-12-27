using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings › Gardening: whether EstateKeeper gardens for the player, what a round does then and never does unasked, and the
/// garden button (Renomaly approved the mock-ups, 2026-12-26, and asked for the button's choice to be here). What's done in one
/// garden alone is chosen on that garden's page.
/// </summary>
internal sealed partial class ConfigWindow
{
    private void DrawGardening()
    {
        var changed = false;
        if (plugin.Gardener.Possible)
        {
            var on = Config.AutomaticGardening;
            changed |= SwitchRow("Automatic gardening", "A round walks to your beds and does the work.", on, Automate, note: on ? "a round does the tasks for you" : "you do the tasks yourself");

            // What it does is kept while it's off, and can be seen.
            using (ImRaii.Disabled(!on))
            {
                changed |= DrawRoundChoices(on);
                changed |= DrawGardenProtection();
            }

            AutomationNotice.Draw(plugin, TurnsOn);
        }

        Section("On the game screen", first: !plugin.Gardener.Possible);
        changed |= PickRow("Garden button", "A small button on the game screen that shows how your garden is doing, and opens it. Right-click it to move or lock it.", [.. MainWindow.GardenButtonChoices.Select(c => c.Words)], Array.FindIndex(MainWindow.GardenButtonChoices, c => c.Choice == Config.GardenButton), v => Config.GardenButton = MainWindow.GardenButtonChoices[v].Choice);
        if (changed)
        {
            plugin.SaveConfiguration();
        }
    }

    private const string TurnsOn = "settings-garden-on";

    // It's turned on by the notice alone, and off at once.
    private void Automate(bool on)
    {
        if (on)
        {
            AutomationNotice.Open(TurnsOn);
            return;
        }

        Config.AutomaticGardening = false;
    }

    private bool DrawRoundChoices(bool on)
    {
        Section(on ? "What a round does" : "What a round does when it's on");
        var changed = SwitchRow("Water", "Waters the whole patch when a crop in it needs water. Crops with more than 24 hours left are skipped.", Config.GardeningWaters, v => Config.GardeningWaters = v, note: "the whole patch, except crops with over 24 hours left");
        changed |= SwitchRow("Harvest", "Harvests every crop that's ready, while your bags have room.", Config.GardeningHarvests, v => Config.GardeningHarvests = v, note: "every crop that's ready");
        changed |= SwitchRow("Plant", "Plants beds that are free, with seeds and soil from your bags. Choose the crop on a garden's own page. It never removes a crop.", Config.GardeningPlants, v => Config.GardeningPlants = v, note: "free beds, with the crop you chose");
        var meal = plugin.Crops.Name(TendPlan.Fertilizer);
        changed |= SwitchRow("Fertilise", $"One {meal} for each crop when it tends the garden, at most one an hour. Each takes about 1% off the time that's left. A growing plan has its own choice.", Config.GardeningFertilizes, v => Config.GardeningFertilizes = v, note: $"with the {meal} in your bags");
        changed |= PickRow("Start", "It never starts at anyone else's home. Move your character to take over at any time.", ["When I press the button", "As soon as I'm in the yard"], (int)Config.GardeningStarts, v => Config.GardeningStarts = (TendStart)v);
        return changed;
    }

    private bool DrawGardenProtection()
    {
        Section("Protection");
        AlwaysRow("Reserved beds", "Beds that are reserved for a growing plan are only planted by that plan.", "nothing else is ever planted in them", FontAwesomeIcon.Lock);
        var changed = NumberRow("##garden-soil", "Ask before using soil worth more than", "What one costs on the market board. You're asked once for each garden. A growing plan has its own limits.", Config.GardeningSoilUpTo, 0, 999_999, v => Config.GardeningSoilUpTo = v, Gil);
        AlwaysRow("Stop", "It also stops when something in the garden isn't as expected.", "when you move, in a fight, or with full bags");
        return changed;
    }

    /// <summary>A row for something that always holds, so that the player knows of it.</summary>
    private void AlwaysRow(string name, string help, string note, FontAwesomeIcon? icon = null)
    {
        const string Always = "Always";
        var scale = ImGuiHelpers.GlobalScale;
        var font = plugin.Fonts.Medium;
        var ink = icon is null ? Theme.Text : Theme.Pending;
        var before = icon is null ? 0 : 20;
        var width = before + new Lettering(ImGui.GetWindowDrawList(), Vector2.Zero).Width(font, Always);
        BeginRow(name, help, note, new Vector2(width * scale, FieldTall));
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        if (icon is { } sign)
        {
            pen.Icon(sign, 6, FieldTall / scale / 2, 12, ink);
        }

        pen.Write(font, before, 0, FieldTall / scale, ink, Always);
        EndRow();
    }
}
