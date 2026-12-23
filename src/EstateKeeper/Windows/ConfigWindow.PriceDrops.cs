using EstateKeeper.Core.Money;
using Dalamud.Interface.Utility.Raii;

namespace EstateKeeper.Windows;

/// <summary>
/// Settings › Notifications › Homes: wishlist price drop alerts (Renomaly approved
/// estatekeeper/price-drop-alerts-concept.png, 2026-12-18).
/// </summary>
internal sealed partial class ConfigWindow
{
    private bool DrawPriceDropSettings()
    {
        Section("Decorating");
        var changed = SwitchRow(
            "Wishlist price drops",
            "Every 3 hours while you play, EstateKeeper checks the market prices of the items you still need and tells you when one is clearly cheaper than the price in your list. Nothing is bought.",
            Config.PriceDropAlerts,
            v => Config.PriceDropAlerts = v,
            note: "checked every 3 hours while you play");

        using (ImRaii.Disabled(!Config.PriceDropAlerts))
        {
            changed |= NumberRow(
                "##price-drop-percent",
                "Cheaper by at least",
                "How far below the price in your list the market must be before you hear about it. An item's own target price in its details alerts as well.",
                Config.PriceDropPercent,
                1,
                90,
                v => Config.PriceDropPercent = v,
                unit: "%",
                note: "than the price in your list");

            var home = Plugin.PlayerState.IsLoaded ? plugin.Store.Characters.Find(Plugin.PlayerState.ContentId)?.HomeWorldName ?? string.Empty : string.Empty;
            var region = home.Length > 0 ? plugin.Worlds.RegionOf(home)?.Replace('-', ' ') : null;
            var dataCentre = home.Length > 0 ? plugin.Worlds.DataCenterOf(home) : string.Empty;
            changed |= PickRow(
                "Look on",
                "Where to look for a cheaper listing: only your home world, your home data centre, or every world in your region (as \"Cheapest in\" does).",
                [
                    home.Length > 0 ? $"Home world ({home})" : "Home world",
                    dataCentre.Length > 0 ? $"Home data centre ({dataCentre})" : "Home data centre",
                    region is { Length: > 0 } ? $"Whole region ({region})" : "Whole region",
                ],
                (int)Config.PriceDropScope,
                v => Config.PriceDropScope = (PriceDropScope)v,
                note: "where you'd go to buy it");
        }

        Note("Set a price for one item in its details: \"Alert me at or below\".");
        return changed;
    }
}
