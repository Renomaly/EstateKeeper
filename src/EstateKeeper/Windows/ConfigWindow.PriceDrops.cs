using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings › Notifications › Property Management › Decorating: wishlist price drop alerts (Renomaly approved
/// estatekeeper/price-drop-alerts-concept.png, 2026-12-18).
/// </summary>
internal sealed partial class ConfigWindow
{
    private static readonly string[] PriceDropScopeNames = ["Home world", "Home data centre", "Whole region"];

    private bool DrawPriceDropSettings()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var right = 18 * scale;
        var changed = false;
        Widgets.Eyebrow("Decorating");
        changed |= CompactSetting(
            "Wishlist price drops",
            "While you play, EstateKeeper looks up the market prices of the items you still need (Decorate projects, the Unsorted wishlist and shopping lists) every 3 hours, and tells you when one is clearly cheaper than the price in your list. It asks Universalis once for up to 100 items. Nothing is bought, and your list only changes when you pick Use this price.",
            Config.PriceDropAlerts,
            v => Config.PriceDropAlerts = v,
            note: "checks every 3 h while you play");

        using (ImRaii.Disabled(!Config.PriceDropAlerts))
        {
            // Cheaper by at least N %.
            var label = "Cheaper by at least";
            var flash = FlashBegin(label);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, label);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("How far below the price in your list the market must be before you hear about it. An item's own target price in its details alerts as well.");
            }

            var unit = "%";
            var boxWidth = 60 * scale;
            var control = boxWidth + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(unit).X;
            const string note = "compared with the price in your list";
            ImGui.SameLine(0, 10 * scale);
            if (ImGui.GetContentRegionAvail().X - control - right - (10 * scale) >= ImGui.CalcTextSize(note).X)
            {
                ImGui.TextColored(Theme.Faint, note);
            }
            else
            {
                ImGui.Dummy(Vector2.Zero);
            }

            Widgets.SameLineRight(control + right);
            ImGui.SetNextItemWidth(boxWidth);
            var percent = Math.Clamp(Config.PriceDropPercent, 1, 90);
            if (Widgets.NumberBox("##price-drop-percent", ref percent, 1, 90))
            {
                Config.PriceDropPercent = percent;
                changed = true;
            }

            ImGui.SameLine(0, ImGui.GetStyle().ItemInnerSpacing.X);
            ImGui.TextColored(Theme.Muted, unit);
            RowRule();
            FlashEnd(flash);

            // Look on.
            label = "Look on";
            flash = FlashBegin(label);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Theme.Text, label);
            if (ImGui.IsItemHovered())
            {
                Widgets.Tooltip("Where to look for a cheaper listing: only your home world, your home data centre, or every world in your region (as \"Cheapest in\" does).");
            }

            var home = Plugin.PlayerState.IsLoaded ? plugin.Store.Characters.Find(Plugin.PlayerState.ContentId)?.HomeWorldName ?? string.Empty : string.Empty;
            var region = home.Length > 0 ? plugin.Worlds.RegionOf(home)?.Replace('-', ' ') : null;
            var dataCentre = home.Length > 0 ? plugin.Worlds.DataCenterOf(home) : string.Empty;
            string[] names =
            [
                home.Length > 0 ? $"Home world ({home})" : PriceDropScopeNames[0],
                dataCentre.Length > 0 ? $"Home data centre ({dataCentre})" : PriceDropScopeNames[1],
                region is { Length: > 0 } ? $"Whole region ({region})" : PriceDropScopeNames[2],
            ];
            var width = 230 * scale;
            ImGui.SameLine(0, 10 * scale);
            const string where = "where you'd go to buy it";
            if (ImGui.GetContentRegionAvail().X - width - right - (10 * scale) >= ImGui.CalcTextSize(where).X)
            {
                ImGui.TextColored(Theme.Faint, where);
            }
            else
            {
                ImGui.Dummy(Vector2.Zero);
            }

            Widgets.SameLineRight(width + right);
            ImGui.SetNextItemWidth(width);
            var picked = Math.Clamp((int)Config.PriceDropScope, 0, names.Length - 1);
            using (var combo = ImRaii.Combo("##price-drop-scope", names[picked]))
            {
                if (combo)
                {
                    for (var i = 0; i < names.Length; i++)
                    {
                        if (ImGui.Selectable(names[i], i == picked) && i != picked)
                        {
                            Config.PriceDropScope = (PriceDropScope)i;
                            changed = true;
                        }
                    }
                }
            }

            RowRule();
            FlashEnd(flash);
        }

        Note("Set a price for one item in its details: \"Alert me at or below\".");
        return changed;
    }
}
