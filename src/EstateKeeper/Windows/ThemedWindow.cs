using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// One of EstateKeeper's windows, in its own look: the look goes on before Dalamud starts the window and comes off once it
/// has ended. Escape closes the window only when no menu, list or question is open (see <see cref="EscapeKey"/>). One
/// that opens right after the plugin has loaded shows a moment later, once its code is compiled.
/// </summary>
internal abstract class ThemedWindow(string name, ImGuiWindowFlags flags = ImGuiWindowFlags.None) : Window(name, flags)
{
    private IDisposable? look;

    /// <summary>Gets or sets what says whether the windows can be drawn without holding up the game.</summary>
    internal static Func<bool> Ready { get; set; } = () => true;

    /// <summary>Gets the colours of the page the window shows, or null for the ones every other window has.</summary>
    protected virtual Palette? PageColours => null;

    /// <summary>Gets how much picture the player wants on the page the window shows, or null for what Settings say.</summary>
    protected virtual DisplayOption? PageDisplay => null;

    /// <summary>
    /// Gets a value indicating whether Escape closes the window. For one that was put beside the game to stay there, the
    /// key is the game's, except while a menu of the window is open.
    /// </summary>
    protected virtual bool EscapeCloses => true;

    public override bool DrawConditions() => Ready();

    public override void PreDraw()
    {
        RespectCloseHotkey = EscapeCloses && EscapeKey.ClosesWindows;
        look = Theme.Push(PageColours, ownHeader: true, PageDisplay);
    }

    public override void PostDraw()
    {
        look?.Dispose();
        look = null;

        // After the last window Dalamud asks this once more, to keep the key from the game too: a press that closes a menu
        // shouldn't also open the game's own.
        RespectCloseHotkey = EscapeCloses || !EscapeKey.ClosesWindows;
    }
}
