namespace EstateKeeper.Core.Look;

/// <summary>
/// How much of the window goes to the picture (Renomaly, 2026-12-23: "Immersive: Full landscape, as shown. Compact:
/// Shallower landscape with estate details. Minimal: Estate details and district icon only."). It also sets how tall rows
/// are. Saved as a number, so new choices go at the end.
/// </summary>
public enum DisplayOption
{
    /// <summary>The full landscape.</summary>
    Immersive,

    /// <summary>A shallow landscape, with more rows.</summary>
    Compact,

    /// <summary>The details only, with the most rows.</summary>
    Minimal,
}

/// <summary>What a page's header holds, which decides how tall it is.</summary>
public enum HeaderKind
{
    /// <summary>A page's title and a line about it.</summary>
    Title,

    /// <summary>A title and a line about it, over the place's pages.</summary>
    PagesAndTitle,

    /// <summary>A large number and what it counts, over the place's pages.</summary>
    PagesAndLine,

    /// <summary>The time left in large numbers, over the place's pages.</summary>
    Countdown,

    /// <summary>The Settings window's title.</summary>
    Settings,

    /// <summary>The same as <see cref="Countdown"/>, a little lower, for a page with many rows.</summary>
    LowCountdown,

    /// <summary>The time left in the largest numbers under the sun's path, over an island for each character.</summary>
    Islands,

    /// <summary>A plot's address on two lines, over its district.</summary>
    Plot,

    /// <summary>A home's name and address, when to visit it and the way there, over the home.</summary>
    Home,

    /// <summary>The title over all the homes, a little lower than <see cref="Title"/> so the homes get the room.</summary>
    Homes,

    /// <summary>The way back to the page this one was opened from, then a title and a line about it.</summary>
    Behind,

    /// <summary>A title with a line beside it, over the place's pages, for a page that needs the room.</summary>
    PagesAndLowTitle,
}

/// <summary>How wide the window is, which decides how much fits on a line.</summary>
public enum WindowWidth
{
    /// <summary>Under 520 px, with the shortest names.</summary>
    Smallest,

    /// <summary>Under 700 px, the size the window first opens at among them.</summary>
    Small,

    /// <summary>700 px and more.</summary>
    Wide,
}

/// <summary>
/// How tall a page's header is and how its words are laid out. The picture folds away as the window gets smaller: its
/// height follows the window's width while the player drags the edge, and in a short window it leaves most of the height
/// to the page. All sizes are at 100% UI scale.
/// </summary>
/// <param name="Height">The header's height.</param>
/// <param name="Roomy">Whether the words are laid out in full, as in Immersive, or on fewer lines.</param>
/// <param name="Width">How wide the window is.</param>
public readonly record struct HeaderShape(float Height, bool Roomy, WindowWidth Width)
{
    private const float SmallestWidth = 460;
    private const float FirstWidth = 560;
    private const float WideWidth = 700;

    private const int MostIslands = 3;
    private const float IslandsWidth = 980;
    private const float IslandsHeight = 720;

    /// <summary>
    /// Gets how much of the height is a strip under the picture for the place's pages and the lottery's days (Renomaly chose
    /// "Pages on their own strip", 2026-12-25), or 0 for a header without one.
    /// </summary>
    public float Strip { get; init; }

    /// <summary>Gets the picture's height.</summary>
    public float Picture => Height - Strip;

    /// <summary>Gets how wide a window is.</summary>
    public static WindowWidth WidthOf(float width) =>
        width < 520 ? WindowWidth.Smallest : width < WideWidth ? WindowWidth.Small : WindowWidth.Wide;

    /// <summary>
    /// Gets what the header of House Hunt's first page holds. A large window has room for an island above each character's
    /// own column, up to three of them.
    /// </summary>
    /// <param name="option">How much picture the player wants.</param>
    /// <param name="width">The window's width.</param>
    /// <param name="height">The window's height.</param>
    /// <param name="characters">How many characters enter in this lottery.</param>
    /// <param name="more">Whether the page has more to show than their columns.</param>
    public static HeaderKind ForHunt(DisplayOption option, float width, float height, int characters, bool more) =>
        characters > MostIslands ? HeaderKind.LowCountdown
            : characters > 0 && !more && HasRoomForIslands(option, width, height) ? HeaderKind.Islands
            : HeaderKind.Countdown;

    private static bool HasRoomForIslands(DisplayOption option, float width, float height) =>
        option == DisplayOption.Immersive && width >= IslandsWidth && height >= IslandsHeight;

    /// <summary>Works out a page's header for a window.</summary>
    /// <param name="kind">What the header holds.</param>
    /// <param name="option">How much picture the player wants.</param>
    /// <param name="width">The window's width.</param>
    /// <param name="height">The window's height.</param>
    public static HeaderShape For(HeaderKind kind, DisplayOption option, float width, float height)
    {
        var size = WidthOf(width);
        var tall = At(Heights(kind, option), width);
        var strip = StripOf(kind, option);
        if (option != DisplayOption.Immersive)
        {
            return new HeaderShape(tall, false, size) { Strip = strip };
        }

        if (kind == HeaderKind.Islands)
        {
            // As high as the page under it leaves room for: the goals, the characters and a line about the watchlist.
            return HasRoomForIslands(option, width, height)
                ? new HeaderShape(Math.Clamp(height - 340, 380, 446), true, size) { Strip = strip }
                : For(HeaderKind.Countdown, option, width, height);
        }

        // Never lower than Compact, which has room for the words on fewer lines.
        var least = At(Heights(kind, DisplayOption.Compact), width);
        tall = MathF.Min(tall, MathF.Max(least, height * LargestShare(kind)));
        return new HeaderShape(tall, tall >= Needed(kind, size), size) { Strip = strip };
    }

    // Minimal has no picture to keep the pages off.
    private static float StripOf(HeaderKind kind, DisplayOption option) => (kind, option) switch
    {
        (_, DisplayOption.Minimal) => 0,
        (HeaderKind.PagesAndTitle or HeaderKind.PagesAndLowTitle or HeaderKind.PagesAndLine or HeaderKind.Countdown or HeaderKind.LowCountdown or HeaderKind.Islands, _) => option == DisplayOption.Compact ? 34 : 40,
        _ => 0,
    };

    // The approved heights in a wide, a first-size and the smallest window.
    private static (float Wide, float First, float Smallest) Heights(HeaderKind kind, DisplayOption option) => (kind, option) switch
    {
        (HeaderKind.Title, DisplayOption.Immersive) => (190, 124, 112),
        (HeaderKind.Title, DisplayOption.Compact) => (104, 90, 84),
        (HeaderKind.Title, _) => (94, 78, 74),
        (HeaderKind.Homes, DisplayOption.Immersive) => (158, 118, 104),
        (HeaderKind.Homes, DisplayOption.Compact) => (104, 90, 84),
        (HeaderKind.Homes, _) => (94, 78, 74),
        (HeaderKind.Home, DisplayOption.Immersive) => (254, 172, 116),
        (HeaderKind.Home, DisplayOption.Compact) => (124, 104, 90),
        (HeaderKind.Home, _) => (94, 78, 74),
        (HeaderKind.Settings, DisplayOption.Immersive) => (112, 60, 46),
        (HeaderKind.Settings, DisplayOption.Compact) => (60, 60, 46),
        (HeaderKind.Settings, _) => (52, 48, 44),
        (HeaderKind.Countdown, DisplayOption.Immersive) => (300, 246, 128),
        (HeaderKind.LowCountdown, DisplayOption.Immersive) => (246, 246, 128),
        (HeaderKind.PagesAndTitle, DisplayOption.Immersive) => (212, 146, 138),
        (HeaderKind.PagesAndLowTitle, DisplayOption.Immersive) => (124, 114, 110),
        (HeaderKind.Behind, DisplayOption.Immersive) => (212, 150, 128),
        (HeaderKind.Behind or HeaderKind.Plot, DisplayOption.Compact) => (128, 108, 102),
        (HeaderKind.Plot, DisplayOption.Immersive) => (212, 206, 190),
        (HeaderKind.PagesAndLine, DisplayOption.Immersive) => (166, 146, 138),
        (_, DisplayOption.Compact) => (118, 108, 104),
        _ => (100, 84, 84),
    };

    // The most of a window's height the picture may take.
    private static float LargestShare(HeaderKind kind) => kind switch
    {
        HeaderKind.Countdown or HeaderKind.LowCountdown => 0.38f,
        HeaderKind.PagesAndTitle or HeaderKind.Behind => 0.28f,
        HeaderKind.Plot => 0.31f,
        HeaderKind.Home => 0.34f,
        HeaderKind.Settings => 0.17f,
        _ => 0.25f,
    };

    // The least height that holds the words laid out in full.
    private static float Needed(HeaderKind kind, WindowWidth width) => (kind, width) switch
    {
        (HeaderKind.Title, WindowWidth.Wide) => 152,
        (HeaderKind.Title, _) => 108,
        (HeaderKind.PagesAndLowTitle, _) => float.MaxValue,
        (HeaderKind.PagesAndTitle, WindowWidth.Wide) => 178,
        (HeaderKind.PagesAndTitle, _) => 137,
        (HeaderKind.Behind, WindowWidth.Wide) => 178,
        (HeaderKind.Behind, _) => 118,
        (HeaderKind.Plot, WindowWidth.Wide) => 192,
        (HeaderKind.Plot, _) => 170,
        (HeaderKind.Homes, WindowWidth.Wide) => 150,
        (HeaderKind.Homes, _) => 104,
        (HeaderKind.Home, WindowWidth.Wide) => 208,
        (HeaderKind.Home, WindowWidth.Small) => 148,
        (HeaderKind.Home, _) => 106,
        (HeaderKind.PagesAndLine, WindowWidth.Wide) => 160,
        (HeaderKind.PagesAndLine, _) => 137,
        (HeaderKind.Countdown or HeaderKind.LowCountdown, WindowWidth.Wide) => 222,
        (HeaderKind.Countdown or HeaderKind.LowCountdown, WindowWidth.Small) => 160,
        (HeaderKind.Countdown or HeaderKind.LowCountdown, _) => 124,
        _ => 90,
    };

    private static float At((float Wide, float First, float Smallest) heights, float width) => width switch
    {
        <= SmallestWidth => heights.Smallest,
        <= FirstWidth => float.Lerp(heights.Smallest, heights.First, (width - SmallestWidth) / (FirstWidth - SmallestWidth)),
        <= WideWidth => float.Lerp(heights.First, heights.Wide, (width - FirstWidth) / (WideWidth - FirstWidth)),
        _ => heights.Wide,
    };
}
