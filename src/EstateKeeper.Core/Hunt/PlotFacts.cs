using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Core.Hunt;

/// <summary>What a line about a plot is about.</summary>
public enum FactKind
{
    /// <summary>A goal that asks for such a plot.</summary>
    Goal,

    /// <summary>Whether there's gil for it.</summary>
    Gil,

    /// <summary>The house a win would move here.</summary>
    Move,
}

/// <summary>A line under a plot's chance, such as "Kai can spend 17M" and "the 16M deposit fits". A "¤" is a coin.</summary>
/// <param name="Kind">What it's about.</param>
/// <param name="Tone">Whether it's good news, or something the player has to see to.</param>
/// <param name="Text">What it says.</param>
/// <param name="Note">The rest of it, at the right.</param>
public sealed record PlotFact(FactKind Kind, HuntTone Tone, string Text, string Note);

/// <summary>What a plot means for the player: which goals it's for, whether there's gil for it, and which house would move.</summary>
public static class PlotFacts
{
    // More would push the player's own note off the page.
    private const int MostGoals = 2;

    /// <summary>Works the lines out.</summary>
    /// <param name="o">The plot, with what's known about it for the player.</param>
    /// <param name="payer">The character who pays for it: who enters here, or else the one being played.</param>
    /// <param name="gil">What they can spend, or null when it hasn't been seen.</param>
    /// <param name="paid">Whether they have entered, and the deposit is paid.</param>
    /// <param name="homeName">Gets the player's own name for a home, or its address.</param>
    public static IReadOnlyList<PlotFact> Of(Opportunity o, string? payer, long? gil, bool paid, Func<Estates.Estate, string> homeName)
    {
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(homeName);
        List<PlotFact> facts = [.. o.Goals.Take(MostGoals).Select(g => new PlotFact(FactKind.Goal, HuntTone.Done, g, "fits this goal"))];
        if (o.Goals.Count > MostGoals)
        {
            var more = o.Goals.Count - MostGoals;
            facts[^1] = facts[^1] with { Note = $"and {more} more {(more == 1 ? "goal" : "goals")}" };
        }

        var price = Gil.Short(o.Plot.Price);
        var what = o.Plot.IsLottery ? "deposit" : "price";
        if (paid && payer is not null)
        {
            facts.Add(new PlotFact(FactKind.Gil, HuntTone.Done, $"{payer} paid the deposit", $"{price}¤"));
        }
        else if (payer is not null && gil is { } have)
        {
            facts.Add(have >= o.Plot.Price
                ? new PlotFact(FactKind.Gil, HuntTone.Done, $"{payer} can spend {Gil.Short(have)}¤", $"the {price} {what} fits")
                : new PlotFact(FactKind.Gil, HuntTone.Ask, $"{payer} has {Gil.Short(have)}¤", $"{Gil.Short(o.Plot.Price - have)} short of the {price} {what}"));
        }

        if (o.Relocation is { } move)
        {
            facts.Add(new PlotFact(FactKind.Move, HuntTone.Plain, $"Moving from {homeName(move.Estate)}", move.Refund is { } back ? $"about {Gil.Short(back)} back" : "some gil back for the old plot"));
        }

        return facts;
    }
}
