using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace EstateKeeper.Shopping;

/// <summary>
/// Read-only helpers shared by the shopping run's game access, the shop check and Settings. Nothing here acts in the
/// game, so it is in every build; GameShopping, which does act, is compiled out of the QA build.
/// </summary>
internal static unsafe class GameReads
{
    internal static string? Text(AtkValue value) =>
        value.Type is AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString ? Plain(value) : null;

    /// <summary>
    /// Reads a string value as plain text. Shop and menu strings carry SeString payloads (item links, colours) that
    /// showed as "H%I&amp;Riviera ChairIH" when read as raw bytes (Renomaly's shop check, 2026-12-14).
    /// </summary>
    internal static string Plain(AtkValue value)
    {
        if (value.String.Value == null)
        {
            return string.Empty;
        }

        return ShoppingRun.Clean(Dalamud.Memory.MemoryHelper.ReadSeStringNullTerminated((nint)value.String.Value).TextValue);
    }

    /// <summary>
    /// The logged-in character's retainers for Settings: from the game once a summoning bell has been rung this
    /// session, otherwise the ones whose inventory EstateKeeper has seen.
    /// </summary>
    internal static List<(ulong Id, string Name)> KnownRetainers(Plugin plugin)
    {
        var known = new List<(ulong Id, string Name)>();
        var manager = RetainerManager.Instance();
        if (manager != null && manager->IsReady)
        {
            var count = manager->GetRetainerCount();
            for (uint i = 0; i < count; i++)
            {
                var retainer = manager->GetRetainerBySortedIndex(i);
                if (retainer != null && retainer->RetainerId != 0)
                {
                    known.Add((retainer->RetainerId, retainer->NameString));
                }
            }
        }

        if (known.Count > 0 || !Plugin.PlayerState.IsLoaded)
        {
            return known;
        }

        var me = Plugin.PlayerState.ContentId;
        foreach (var stock in plugin.Store.Data.Furnishings)
        {
            if (stock.Place == Core.Decorating.StockPlace.Retainer && stock.CharacterId == me
                && stock.Key.StartsWith("retainer:", StringComparison.Ordinal) && ulong.TryParse(stock.Key.AsSpan(9), out var id))
            {
                known.Add((id, stock.Label));
            }
        }

        return known;
    }
}
