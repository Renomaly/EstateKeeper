using System.Globalization;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;

namespace EstateKeeper.Core.Planning;

/// <summary>What there is to know before a house moves to a new plot, from the official housing guide.</summary>
public static class MoveWords
{
    /// <summary>Gets what gets in the way of a move and what changes with it, a sentence or two each. What the player has to see to comes first.</summary>
    /// <param name="move">What the player said about the house that moves.</param>
    /// <param name="to">The size of the new plot.</param>
    /// <param name="freeCompany">Whether it's a Free Company's house.</param>
    public static IReadOnlyList<(string Text, HuntTone Tone)> Before(RelocationPlan move, PlotSize to, bool freeCompany)
    {
        ArgumentNullException.ThrowIfNull(move);
        List<(string, HuntTone)> words = [];
        var (inside, outside) = (move.IndoorItems - RelocationMath.IndoorCarried, move.OutdoorItems - RelocationMath.OutdoorCarried);
        if (inside > 0 || outside > 0)
        {
            var over = (inside > 0, outside > 0) switch
            {
                (true, true) => $"{Figure(inside)} inside and {Figure(outside)} outside",
                (true, false) => $"{Figure(inside)} inside",
                _ => $"{Figure(outside)} outside",
            };
            words.Add(($"Take out {over} first. The house and its storeroom move with at most {RelocationMath.IndoorCarried} furnishings inside and {RelocationMath.OutdoorCarried} outside. Chocobo stables and aetherytes don't count.", HuntTone.Ask));
        }

        var storeroom = RelocationMath.StoreroomLimit(to);
        if (to < move.FromSize && (move.IndoorItems > storeroom.Indoor || move.OutdoorItems > storeroom.Outdoor))
        {
            words.Add(($"The storeroom of a {Named(to)} house holds {storeroom.Indoor} pieces inside and {storeroom.Outdoor} outside. Everything moves, but you can't store more until you're under that.", HuntTone.Ask));
        }

        if (to != move.FromSize)
        {
            words.Add(($"From {Named(move.FromSize)} to {Named(to)}, the outside walls and roof change to fit the new plot, except for unique ones."
                + (to < move.FromSize ? " Walls and floors of storeys the new house doesn't have are gone." : string.Empty), HuntTone.Plain));
        }

        if (freeCompany)
        {
            words.Add(("It can only move to a plot open to Free Companies, and by a member who may buy and give up land.", HuntTone.Plain));
        }

        return words;
    }

    private static string Named(PlotSize size) => size.ToString().ToLowerInvariant();

    private static string Figure(int number) => number.ToString("N0", CultureInfo.InvariantCulture);
}
