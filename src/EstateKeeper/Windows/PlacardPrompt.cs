using System.Globalization;
using System.Numerics;
using Dalamud.Interface;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Windows;

/// <summary>
/// Offers to watch a plot when the player opens its For Sale placard, as an EstateKeeper alert card (Renomaly,
/// 2026-12-11). The card stays while the placard is open and closes with it.
/// </summary>
internal sealed class PlacardPrompt
{
    private const string Key = "placard-watch";
    private readonly Plugin plugin;
    private PlacardInfo? shown;

    public PlacardPrompt(Plugin plugin)
    {
        this.plugin = plugin;
        plugin.Placards.PlacardRead += OnPlacardRead;
        plugin.Placards.PlacardClosed += Hide;
    }

    public void Detach()
    {
        plugin.Placards.PlacardRead -= OnPlacardRead;
        plugin.Placards.PlacardClosed -= Hide;
    }

    private void OnPlacardRead(SeenPlacard seen, Vector2 nextToPlacard)
    {
        var now = DateTimeOffset.UtcNow;
        if (plugin.Store.Watchlist.Seen(seen.World, seen.Info, now))
        {
            plugin.Store.Save();
            return;
        }

        if (!plugin.Configuration.AskToWatchPlacards || shown == seen.Info)
        {
            return;
        }

        shown = seen.Info;
        var info = seen.Info;
        // The placard's own count is the freshest; PaissaDB's is the fallback.
        var entries = info.Participants ?? plugin.Store.FindLive(seen.World, info.District, info.Ward, info.Plot)?.Entries;
        plugin.Toasts.Add(new AlertToast(
            AlertTone.Info,
            FontAwesomeIcon.Star,
            "Placard",
            "Watch this plot?",
            "You're looking at a plot that's for sale.",
            NavTarget.Plot(seen.World, info.District, info.Ward, info.Plot))
        {
            Key = Key,
            Duration = null,
            Plot = new AlertPlot(info.District, info.Ward, info.Plot, $"{HousingInfo.Name(info.District)} · {info.Size} · {Gil.Short(info.Price)}")
            {
                Value = entries?.ToString(CultureInfo.InvariantCulture),
                Note = entries is null ? null : entries == 1 ? "entry" : "entries",
            },
            Buttons =
            [
                new AlertButton("Add to watchlist", () =>
                {
                    plugin.Store.Watchlist.Add(seen.World, info, DateTimeOffset.UtcNow);
                    plugin.Store.Save();
                    Plugin.ChatGui.Print($"Watching {info.Label}.", "EstateKeeper");
                }, Primary: true),
                new AlertButton("Not now", () => { }),
                new AlertButton("Don't ask again", () =>
                {
                    plugin.Configuration.AskToWatchPlacards = false;
                    plugin.SaveConfiguration();
                    Plugin.ChatGui.Print("EstateKeeper won't ask about placards any more. Turn it back on in /estate config.", "EstateKeeper");
                }),
            ],
        });
    }

    private void Hide()
    {
        shown = null;
        plugin.Toasts.Dismiss(Key);
    }
}
