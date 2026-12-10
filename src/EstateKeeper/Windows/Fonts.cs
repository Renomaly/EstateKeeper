using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;

namespace EstateKeeper.Windows;

/// <summary>The game's own typefaces, used for the countdown and headings.</summary>
internal sealed class Fonts : IDisposable
{
    public Fonts()
    {
        var atlas = Plugin.PluginInterface.UiBuilder.FontAtlas;
        Display = atlas.NewGameFontHandle(new GameFontStyle(GameFontFamilyAndSize.Axis36));
        Title = atlas.NewGameFontHandle(new GameFontStyle(GameFontFamilyAndSize.TrumpGothic23));
        Stat = atlas.NewGameFontHandle(new GameFontStyle(GameFontFamilyAndSize.Axis18));
        Hero = atlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.Axis, 26f));
    }

    /// <summary>Gets a large clean face for the countdown.</summary>
    public IFontHandle Display { get; }

    /// <summary>Gets the game's condensed heading face.</summary>
    public IFontHandle Title { get; }

    /// <summary>Gets a medium face for stat tiles.</summary>
    public IFontHandle Stat { get; }

    /// <summary>Gets a larger face for the one number that matters most on a card.</summary>
    public IFontHandle Hero { get; }

    public void Dispose()
    {
        Hero.Dispose();
        Stat.Dispose();
        Display.Dispose();
        Title.Dispose();
    }
}
