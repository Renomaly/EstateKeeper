using System.Globalization;
using System.Text;

namespace EstateKeeper.Core.Decorating;

/// <summary>One line of what a reviewed run buys: where, what, how many and the planned price for one.</summary>
/// <param name="Where">The world or the merchant.</param>
/// <param name="ItemId">The item.</param>
/// <param name="Quantity">How many.</param>
/// <param name="Price">The planned price for one.</param>
public readonly record struct ReviewedLine(string Where, uint ItemId, int Quantity, long Price);

/// <summary>
/// What the tick in the run's review stands for (Renomaly's review, 2026-12-15): the tick is kept only while the run
/// that would start is the one that was read. Any change to what is bought, how many, where, in which order, at
/// which planned price, to what is collected or left out, or to the terms the run enforces gives another stamp, also
/// when the spending limit stays the same.
/// </summary>
public static class ReviewStamp
{
    /// <summary>Builds the stamp of a reviewed run.</summary>
    /// <param name="runName">The list or lists the run is for.</param>
    /// <param name="limit">The most the run may spend.</param>
    /// <param name="preferences">The run's preferences.</param>
    /// <param name="buys">What it buys, in route order.</param>
    /// <param name="collects">What it collects from retainers first.</param>
    /// <param name="leftOut">Items left out of the run.</param>
    /// <param name="terms">Anything else the review states, such as what happens when the bags are full.</param>
    /// <returns>A text that is equal only for the same reviewed run.</returns>
    public static string Of(
        string runName,
        long limit,
        ShoppingPreferences preferences,
        IEnumerable<ReviewedLine> buys,
        IEnumerable<(ulong RetainerId, uint ItemId, int Quantity)> collects,
        IEnumerable<uint> leftOut,
        IEnumerable<string> terms)
    {
        var inv = CultureInfo.InvariantCulture;
        var text = new StringBuilder();
        text.Append(runName).Append('\n').Append(limit.ToString(inv)).Append('\n');
        text.Append(inv, $"{preferences.Strategy}|{preferences.Scope}|{preferences.WorldThreshold}|{preferences.TransferThreshold}|{preferences.TolerancePercent}|{preferences.KeepGil}|{preferences.MaxExcess}|{preferences.ReturnHome}|{preferences.CountRetrieval}|{preferences.CountPlacedElsewhere}|{preferences.MaxPriceAgeHours}|{preferences.Fallback}|{preferences.FallbackPercent}|{string.Join(',', preferences.ExcludedWorlds)}\n");
        foreach (var line in buys)
        {
            text.Append(inv, $"b|{line.Where}|{line.ItemId}|{line.Quantity}|{line.Price}\n");
        }

        foreach (var (retainer, item, quantity) in collects)
        {
            text.Append(inv, $"c|{retainer}|{item}|{quantity}\n");
        }

        foreach (var item in leftOut.Order())
        {
            text.Append(inv, $"x|{item}\n");
        }

        foreach (var term in terms)
        {
            text.Append("t|").Append(term).Append('\n');
        }

        return text.ToString();
    }
}
