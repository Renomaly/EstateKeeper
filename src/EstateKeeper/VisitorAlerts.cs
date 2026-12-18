using Dalamud.Game.ClientState.Objects.SubKinds;
using EstateKeeper.Core.Estates;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace EstateKeeper;

/// <summary>
/// Visitor alerts: while you're inside one of your own homes, plays a sound when another player arrives or leaves.
/// It only watches the players the game has loaded around you there. Read-only: it never moves the player.
/// </summary>
internal sealed unsafe class VisitorAlerts
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(500);

    // Several people arriving at once (a party zoning in) make one sound, not several.
    private static readonly TimeSpan SoundGap = TimeSpan.FromSeconds(2);

    // Objects past this index are cutscene and group pose copies, not players in the house.
    private const int LastWorldIndex = 199;

    private readonly Plugin plugin;
    private readonly Dictionary<ulong, string> present = [];
    private ulong houseId;
    private DateTimeOffset nextCheck = DateTimeOffset.MinValue;
    private DateTimeOffset lastSound = DateTimeOffset.MinValue;

    public VisitorAlerts(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Tick(DateTimeOffset now)
    {
        if (now < nextCheck)
        {
            return;
        }

        nextCheck = now + CheckEvery;
        var config = plugin.Configuration;
        var current = config.VisitorAlerts ? CurrentOwnHome() : 0;
        if (current == 0)
        {
            houseId = 0;
            present.Clear();
            return;
        }

        var players = Players();
        if (current != houseId)
        {
            // Just arrived (or moved between homes): whoever is already here isn't news.
            houseId = current;
            present.Clear();
            foreach (var (id, name) in players)
            {
                present[id] = name;
            }

            return;
        }

        var arrived = players.Where(p => !present.ContainsKey(p.Key)).Select(p => p.Value).ToList();
        var left = present.Where(p => !players.ContainsKey(p.Key)).Select(p => p.Value).ToList();
        present.Clear();
        foreach (var (id, name) in players)
        {
            present[id] = name;
        }

        if (arrived.Count > 0 && config.VisitorArrivals)
        {
            Notify(arrived, "arrived", AlertSound.Visitor, now);
        }

        if (left.Count > 0 && config.VisitorDepartures)
        {
            Notify(left, "left", AlertSound.Other, now);
        }
    }

    private void Notify(List<string> names, string what, AlertSound sound, DateTimeOffset now)
    {
        // Quiet hours hold visitors back unless the player lets them through; nothing is kept for the catch-up card.
        var loud = plugin.Quiet.Allows(Core.Notifications.QuietPass.Visitors, now);
        if (loud && now - lastSound >= SoundGap)
        {
            lastSound = now;
            AlertSounds.Play(sound);
        }

        if (plugin.Configuration.VisitorChat)
        {
            Plugin.ChatGui.Print($"{string.Join(", ", names)} {what}.", "EstateKeeper");

            // With names on, a card too (Renomaly, 2026-12-11). One card per kind, replaced as people come and go.
            if (plugin.Configuration.AlertsAsToast && loud)
            {
                var arrived = what == "arrived";
                plugin.Toasts.Add(new Windows.AlertToast(
                    arrived ? Windows.AlertTone.Opportunity : Windows.AlertTone.Info,
                    Dalamud.Interface.FontAwesomeIcon.User,
                    "Visitors",
                    arrived ? (names.Count == 1 ? "Someone arrived" : $"{names.Count} people arrived") : (names.Count == 1 ? "Someone left" : $"{names.Count} people left"),
                    $"{string.Join(", ", names)} {(arrived ? "entered" : "left")} your home.",
                    Core.Dashboard.NavTarget.Open(Core.Dashboard.MainTab.Estates))
                {
                    Key = "visitors-" + what,
                    Duration = TimeSpan.FromSeconds(8),
                });
            }
        }
    }

    /// <summary>Other players loaded nearby, by object id, with their names.</summary>
    private static Dictionary<ulong, string> Players()
    {
        var me = Plugin.ObjectTable.LocalPlayer?.GameObjectId ?? 0;
        var players = new Dictionary<ulong, string>();
        foreach (var obj in Plugin.ObjectTable)
        {
            if (obj.ObjectIndex > LastWorldIndex || obj is not IPlayerCharacter || obj.GameObjectId == me)
            {
                continue;
            }

            players[obj.GameObjectId] = obj.Name.TextValue;
        }

        return players;
    }

    /// <summary>The game's id for the home you're inside, when it's one of yours; otherwise 0.</summary>
    private ulong CurrentOwnHome()
    {
        var housing = HousingManager.Instance();
        if (housing == null || !housing->IsInside())
        {
            return 0;
        }

        var raw = (ulong)housing->GetCurrentIndoorHouseId();
        if (HouseAddress.Decode(raw) is not { } address)
        {
            return 0;
        }

        var world = Plugin.DataManager.GetExcelSheet<World>().GetRowOrDefault(address.WorldId) is { } w ? w.Name.ToString() : string.Empty;
        var mine = plugin.Store.Estates.All.Any(e =>
            e.World.Equals(world, StringComparison.OrdinalIgnoreCase)
            && e.District == address.District
            && e.Ward == address.Ward
            && (address.IsApartment
                ? e.Kind == EstateKind.Apartment && e.Room == address.Room
                : e.Kind != EstateKind.Apartment && e.Plot == address.Plot));
        return mine ? raw : 0;
    }
}
