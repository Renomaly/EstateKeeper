using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>
/// What the player reads each time they turn automatic gardening on, and never otherwise: "The notice appears when someone
/// explicitly enables automation" (Renomaly, 2026-12-26).
/// </summary>
public static class GardenNotice
{
    /// <summary>The question.</summary>
    public const string Title = "Turn on automatic gardening?";

    /// <summary>What the game's makers say about it.</summary>
    public const string Rule = "Square Enix doesn't allow automation and can suspend an account for it.";

    /// <summary>How to go back.</summary>
    public const string WayBack = "You can turn it off at any time in Settings, Gardening. Your plans and tasks stay the same.";

    /// <summary>Gets what it will do, with the choices the player made for it.</summary>
    /// <param name="choices">What it may do.</param>
    /// <param name="starts">When it starts.</param>
    public static string Does(TendChoices choices, TendStart starts)
    {
        ArgumentNullException.ThrowIfNull(choices);
        (bool On, string Does, string Doing)[] jobs = [(choices.Water, "waters", "watering"), (choices.Harvest, "harvests", "harvesting"), (choices.Plant, "plants", "planting"), (choices.Fertilize, "fertilises", "fertilising")];
        var when = starts == TendStart.InYard ? "As soon as you're in your yard" : "When you start a round";
        List<string> does = [.. jobs.Where(j => j.On).Select(j => j.Does)], off = [.. jobs.Where(j => !j.On).Select(j => j.Doing)];
        return does.Count == 0 ? "Nothing it can do is switched on. Choose what a round does in Settings, Gardening."
            : $"{when}, EstateKeeper walks to your beds and {GoalWords.Listed(does)}.{(off.Count == 0 ? string.Empty : $" {HeaderWords.Capital(GoalWords.Listed(off))} {(off.Count == 1 ? "stays" : "stay")} off, as you chose.")}";
    }
}
