using Dalamud.Bindings.ImGui;
using EstateKeeper.Core.Look.Caretaker;

namespace EstateKeeper.Windows;

/// <summary>
/// How large Caretaker is: the mouse wheel over it changes that, and so does asking it, or Settings (Renomaly, 2026-12-29: "is
/// it possible to make it so he can be resized by the user?"). Its bubble stays as it is, so its words can always be read.
/// </summary>
internal sealed partial class CaretakerStage
{
    // How large it's drawn, on its way to what the player wants, and how long ago the wheel was last turned.
    private float drawnSize = 1;
    private float? turned;

    // Of everything that belongs to the figure.
    private float Own => Scale * drawnSize;

    /// <summary>Makes it larger or smaller.</summary>
    /// <param name="percent">How large, 100 for as it comes. As far as it goes at most.</param>
    /// <returns>Whether that changed anything.</returns>
    internal bool Resize(int percent)
    {
        var (before, now) = (plugin.Configuration.CaretakerSize, Math.Clamp(percent, CaretakerPlace.Smallest, CaretakerPlace.Largest));
        plugin.Configuration.CaretakerSize = now;
        return now != before;
    }

    private void Wheel()
    {
        var turns = ImGui.GetIO().MouseWheel;
        if (turns != 0 && Resize(plugin.Configuration.CaretakerSize + (Math.Sign(turns) * CaretakerPlace.Notch)))
        {
            turned = 0;
        }
    }

    // It grows softly, and what the wheel was turned to is kept once it rests.
    private void Grow(float seconds)
    {
        var wants = Math.Clamp(plugin.Configuration.CaretakerSize, CaretakerPlace.Smallest, CaretakerPlace.Largest) / 100f;
        drawnSize = Theme.Moving && phase == Phase.Here && Math.Abs(wants - drawnSize) > 0.002f ? drawnSize + ((wants - drawnSize) * Math.Min(1, seconds * 12)) : wants;
        if (turned is { } ago && (turned = ago + seconds) > 0.8f)
        {
            turned = null;
            plugin.SaveConfiguration();
        }
    }
}
