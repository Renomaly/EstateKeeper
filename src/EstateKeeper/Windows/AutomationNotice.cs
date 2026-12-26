using Dalamud.Interface.Utility;
using EstateKeeper.Core.Gardening;

namespace EstateKeeper.Windows;

/// <summary>
/// The notice before automatic gardening is turned on (Renomaly approved the mock-up, 2026-12-26). It's the only way to turn
/// it on, wherever the player does that.
/// </summary>
internal static class AutomationNotice
{
    /// <summary>Asks in the window that calls <see cref="Draw"/> with the same id.</summary>
    /// <param name="id">The window's own question.</param>
    public static void Open(string id) => Question.Open(id);

    /// <summary>Draws it while it's open. Called every frame in the window that may ask.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="id">The window's own question.</param>
    /// <returns>Whether the player has just turned automatic gardening on.</returns>
    public static bool Draw(Plugin plugin, string id)
    {
        var open = true;
        using var question = Question.Ask(id, GardenNotice.Title, 460, ref open);
        if (!question)
        {
            return false;
        }

        Question.Tell(GardenNotice.Does(plugin.Configuration.GardeningChoices(), plugin.Configuration.GardeningStarts));
        ImGuiHelpers.ScaledDummy(2f);
        Question.Tell(GardenNotice.Rule);
        ImGuiHelpers.ScaledDummy(2f);
        Question.Tell(GardenNotice.WayBack);
        if (Question.Answers(("Cancel", Answer.Plain), ("Turn it on", Answer.Next)) is not { } answer)
        {
            return false;
        }

        Question.Close();
        if (answer == 0)
        {
            return false;
        }

        plugin.Gardener.TurnOn();
        plugin.SaveConfiguration();
        return true;
    }
}
