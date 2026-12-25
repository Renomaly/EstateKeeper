using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// The header of a home's page (Renomaly approved the Daylight mock-ups, 2026-12-23): its name over its district's
/// landscape, where it is, the way there and when it's to be visited. A project without a home has a button to choose one
/// instead. Without the list beside the page, a small arrow after the name opens it.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>What a home's picture says.</summary>
    /// <param name="Names">Its name, and shorter ways to say it when it's an address.</param>
    /// <param name="Line">Where it is.</param>
    /// <param name="About">What kind of home it is.</param>
    /// <param name="Visit">When it was visited, and until when it has to be again.</param>
    /// <param name="ShortVisit">The same in a few words.</param>
    /// <param name="Due">Whether somebody has to go there soon.</param>
    private sealed record HomeSays(IReadOnlyList<string> Names, string Line, string About, string Visit, string ShortVisit, bool Due);

    /// <summary>Where everything on a home's picture goes, at 100% UI scale from its corner.</summary>
    private sealed class HomeHead
    {
        /// <summary>Gets the words.</summary>
        public List<Run> Runs { get; } = [];

        /// <summary>Gets or sets where the picture starts to show, and where it shows in full.</summary>
        public (float From, float To) Fade { get; set; }

        /// <summary>Gets or sets where the words end.</summary>
        public float End { get; set; }

        /// <summary>Gets or sets where the name stands, with its arrow.</summary>
        public (float X, float Top, float Width, float Height) Name { get; set; }

        /// <summary>Gets or sets the arrow after the name, by its middle.</summary>
        public (float X, float Y, float Size)? Arrow { get; set; }

        /// <summary>Gets a value indicating whether a pencil after the name renames it.</summary>
        public bool Renames { get; init; }

        /// <summary>Gets or sets the pencil after the name: where its button starts, and how large it is.</summary>
        public (float X, float Size)? Pencil { get; set; }

        /// <summary>Gets or sets the clock before a visit that's due, by its middle.</summary>
        public (float X, float Y, float Size)? Clock { get; set; }

        /// <summary>Gets or sets the round picture of the district, or the sheet of a project without a home.</summary>
        public (float X, float Top, float Size)? Disc { get; set; }

        /// <summary>Gets or sets where the button goes, or null when there's none.</summary>
        public (float X, float Top)? Button { get; set; }

        /// <summary>Gets or sets a value indicating whether it's one of the small buttons.</summary>
        public bool Small { get; set; }

        /// <summary>Gets or sets the whole name, when it had to be shortened.</summary>
        public string? Whole { get; set; }
    }

    private const string ChooseHome = "Choose a home";

    /// <summary>Gets the look of the page of what is open.</summary>
    private PageLook HomePageLook() => plugin.Configuration.LookOf(homePage.Home?.Look);

    private HomeSays SaysOf(PageLook look, bool brief, DateTimeOffset now)
    {
        if (homePage.Home is { } home)
        {
            var title = HomeText.Title(home, HouseSize(home), look, brief, NameOf);
            var visit = HomeText.Visit(plugin.Store.Estates.Status(home, now), now, TimeZoneInfo.Local);
            return new HomeSays(HomeText.Shorter(home, title.Title), title.Line, title.About, visit.Line, visit.Short, visit.Soon);
        }

        var progress = ProgressOf(homePage.Project);
        var pieces = progress.Needed > 0 ? ProjectText.Pieces(progress.Needed) : "Nothing in it yet";
        return homePage.Project is { } project
            ? new HomeSays(
                [project.Name],
                brief ? "No home yet" : "No home chosen yet",
                brief ? ProjectText.For(project.MadeFor) : ProjectText.About(project, progress),
                "Everything but placing works without one",
                pieces,
                false)
            : new HomeSays(["Unsorted wishlist"], brief ? "Not in a project" : "Wishes that aren't in a project", pieces, string.Empty, string.Empty, false);
    }

    // How wide the button on the picture is, or 0 without one.
    private float HomeButtonWidth(bool small)
    {
        using var shape = new Widgets.Buttons(tall: small ? 28 : 36);
        var width = homePage.Home is { } home ? Trip.For(home) is null ? 0 : Widgets.TravelButtonWidth(TravelIcon)
            : homePage.Project is null ? 0 : Widgets.IconTextButtonWidth(FontAwesomeIcon.Home, ChooseHome);
        return width / ImGuiHelpers.GlobalScale;
    }

    /// <summary>Works out where a home's words and button go, for the picture to fade out under them.</summary>
    private HomeHead LayOutHome(Lettering pen, HeaderShape shape, PageLook look, float width, DateTimeOffset now)
    {
        var narrow = shape.Width != WindowWidth.Wide;
        var tiny = shape.Width == WindowWidth.Smallest;
        var says = SaysOf(look, brief: narrow, now);
        var head = new HomeHead { Renames = homePage is { Home: null, Project: not null } };
        return look.Display == DisplayOption.Minimal ? LayOutHomeStrip(pen, head, says, width, narrow)
            : narrow ? LayOutSmallHome(pen, head, says, shape.Roomy, width, tiny)
            : LayOutWideHome(pen, head, says, shape.Roomy, width);
    }

    /// <summary>Puts a name on the header, with an arrow after it where the list isn't beside the page. Returns where they end.</summary>
    private static float AddName(Lettering pen, HomeHead head, IFontHandle font, IReadOnlyList<string> names, float x, float top, float line, float room, (float Gap, float Size) arrow, bool opens, Vector4? ink = null)
    {
        var after = opens ? arrow.Gap + arrow.Size : 0;
        var pencil = MathF.Round(line * 0.36f);
        var beside = head.Renames ? pencil + 18 : 0;
        var shown = pen.Fit(font, names, Math.Max(60, room - after - beside));
        head.Runs.Add(new Run(font, x, top + pen.Foot(font, line), shown, ink));
        var end = x + pen.Width(font, shown);
        if (opens)
        {
            head.Arrow = (end + arrow.Gap + (arrow.Size / 2), top + (line / 2) + 1, arrow.Size);
        }

        head.Name = (x, top, end + after - x, line);
        head.Whole = shown == names[0] ? null : names[0];
        if (head.Renames)
        {
            head.Pencil = (end + after + 4, pencil);
        }

        return end + after + beside;
    }

    private static float AddWords(Lettering pen, HomeHead head, IFontHandle font, string words, float x, float top, float line, Vector4? ink = null)
    {
        if (words.Length == 0)
        {
            return x;
        }

        head.Runs.Add(new Run(font, x, top + pen.Foot(font, line), words, ink));
        return x + pen.Width(font, words);
    }

    // The line about the visit, after a clock when it's due. Returns where it ends.
    private static float AddVisit(Lettering pen, HomeHead head, IFontHandle font, string words, bool due, float x, float top, float line, float clock, Vector4? ink = null)
    {
        if (due && words.Length > 0)
        {
            head.Clock = (x + (clock / 2), top + (line / 2) + 0.5f, clock);
            x += clock + 6;
        }

        return AddWords(pen, head, font, words, x, top, line, ink);
    }

    /// <summary>A window of 700 px and more: three lines in full, or two beside a shallow picture.</summary>
    private HomeHead LayOutWideHome(Lettering pen, HomeHead head, HomeSays says, bool roomy, float width)
    {
        const float X = 32;
        var fonts = plugin.Fonts;
        var opens = width < BesideFrom;
        var most = width * 0.62f;
        head.Small = !roomy;
        var button = HomeButtonWidth(!roomy);
        var clock = says.Due ? 13 + 6 : 0;

        // Long words where they leave the picture its room, a few where they don't.
        string Visit(float from, IFontHandle font) => from + clock + pen.Width(font, says.Visit) <= most ? says.Visit : says.ShortVisit;
        if (!roomy)
        {
            var named = AddName(pen, head, fonts.Hero, says.Names, X, 57, 31.4f, most - X - (button > 0 ? button + 14 : 0), (10, 13), opens);
            if (button > 0)
            {
                head.Button = (named + 14, 58.7f);
                named += 14 + button;
            }

            var end = AddWords(pen, head, fonts.Strong, says.Line, X, 91.4f, 21);
            var next = end > X ? end + 18 : X;
            var visited = AddVisit(pen, head, fonts.Medium, Visit(next, fonts.Medium) is { Length: > 0 } visit ? visit : says.About, says.Due, next, 91.4f, 21, 13);
            var longest = Math.Max(named, Math.Max(end, visited));
            head.End = longest;
            head.Fade = (longest - 30, longest + 120);
            return head;
        }

        var last = AddName(pen, head, fonts.Title, says.Names, X, 78, 42, most - X, (12, 16), opens) - 40;
        var row = 160f;
        if (says.Line.Length + says.About.Length > 0)
        {
            var end = AddWords(pen, head, fonts.Strong, says.Line, X, 124, 21);
            var about = AddWords(pen, head, fonts.Medium, pen.FitParts(fonts.Medium, says.About, Math.Max(80, most - end - 16)), end > X ? end + 16 : X, 124, 21);
            last = Math.Max(last, Math.Max(end, about) - 40);
        }
        else
        {
            row -= 25;
        }

        if (button > 0)
        {
            head.Button = (X, row);
        }

        var from = button > 0 ? X + button + 15 : X;
        last = Math.Max(last, AddVisit(pen, head, fonts.Strong, Visit(from, fonts.Strong), says.Due, from, row, 36, 13) - 30);
        last = Math.Min(Math.Max(last, X + 340), most);
        head.End = last + 40;
        head.Fade = (last, last + 210);
        return head;
    }

    /// <summary>A window under 700 px.</summary>
    private HomeHead LayOutSmallHome(Lettering pen, HomeHead head, HomeSays says, bool roomy, float width, bool tiny)
    {
        const float X = 18;
        var fonts = plugin.Fonts;
        head.Small = true;
        var button = HomeButtonWidth(small: true);
        var beside = button > 0 && (tiny || !roomy);
        var room = width - (2 * X);
        var (font, top, line) = !roomy ? (fonts.Heading, tiny ? 41f : 43f, 28f) : tiny ? (fonts.Heading, 52f, 28f) : (fonts.Hero, 52f, 31.4f);
        var gap = roomy ? 12f : 10f;
        var last = AddName(pen, head, font, says.Names, X, top, line, room - (beside ? button + gap : 0), roomy ? (9, tiny ? 12 : 14) : (8, 12), opens: true);
        if (beside)
        {
            head.Button = (last + gap, top);
            last += gap + button;
        }

        // Where it is, then what kind it is, or when it's to be visited where that has no line of its own.
        var more = tiny ? string.Empty : roomy ? says.About : LowerFirst(says.ShortVisit);
        var words = says.Line.Length == 0 ? Capitalised(more) : more.Length == 0 ? says.Line : $"{says.Line}, {more}";
        last = Math.Max(last, AddWords(pen, head, fonts.NoteStrong, pen.FitParts(fonts.NoteStrong, words, room), X, top + line + (roomy ? 2 : 1), 18.9f));
        if (roomy && !tiny)
        {
            var row = top + line + 2 + 18.9f + 12;
            var from = X;
            if (button > 0)
            {
                head.Button = (X, row);
                from += button + 12;
            }

            last = Math.Max(last, AddVisit(pen, head, fonts.NoteStrong, says.ShortVisit, says.Due, from, row, 28, 11));
        }

        head.End = Math.Max(last, X + 200);
        last = Math.Min(last, width - 150);
        head.Fade = tiny ? (width - 176, width - 92) : (last - 26, last + 56);
        return head;
    }

    /// <summary>The strip that takes the picture's place in Minimal: everything on one line.</summary>
    private HomeHead LayOutHomeStrip(Lettering pen, HomeHead head, HomeSays says, float width, bool narrow)
    {
        const float Line = 32;
        var fonts = plugin.Fonts;
        var (x, top, side, gap, margin) = narrow ? (18f, 42f, 26f, 9f, 16f) : (32f, 50f, 30f, 12f, 28f);
        head.Small = true;
        head.Disc = (x, top + ((Line - side) / 2), side);
        var end = width - margin;
        if (HomeButtonWidth(small: true) is > 0 and var button)
        {
            end -= button;
            head.Button = (end, top + 2);
            end -= gap;
        }

        x += side + gap;
        x = AddName(pen, head, narrow ? fonts.Stat : fonts.Heading, says.Names, x, top, Line, end - x, (8, 11), opens: width < BesideFrom, Theme.Pale);
        var note = narrow ? fonts.Note : fonts.Body;
        if (says.Line.Length > 0 && x + gap + 60 <= end)
        {
            x = AddWords(pen, head, note, pen.FitParts(note, says.Line, end - x - gap), x + gap, top, Line, Theme.Text);
        }

        var clock = says.Due ? 13 + 6 : 0;
        var left = end - x - gap - clock;
        var visit = narrow ? string.Empty : new[] { says.Visit, says.ShortVisit }.FirstOrDefault(v => pen.Width(note, v) <= left, string.Empty);
        AddVisit(pen, head, note, visit, says.Due, x + gap, top, Line, 13, says.Due ? Theme.Attention : Theme.Muted);
        return head;
    }

    /// <summary>Draws what stands on a home's picture besides its words: the round picture, the arrow, the clock and the button.</summary>
    private void DrawHomeHead(Lettering pen, HomeHead head, Vector4 ink, float night, bool flat)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (head.Disc is { } disc)
        {
            if (homePage.Home is { } home)
            {
                Widgets.Disc(home.District, pen.At(disc.X, disc.Top), disc.Size * scale);
            }
            else
            {
                DrawProjectPicture(homePage.Project, pen.At(disc.X, disc.Top), disc.Size * scale);
            }
        }

        if (head.Clock is { } clock)
        {
            pen.Icon(FontAwesomeIcon.Clock, clock.X, clock.Y, clock.Size, flat ? Theme.Attention : ink);
        }

        var (x, top, width, height) = head.Name;
        var size = new Vector2(width, height) * scale;
        ImGui.SetCursorScreenPos(pen.At(x, top));
        var open = ImGui.InvisibleButton("##home-name", size) && head.Arrow is not null;
#if TEST_COMMANDS
        Qa.TestHook.Press("side-list.name", ref open);
#endif
        if (ImGui.IsItemHovered())
        {
            if (head.Arrow is not null)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            if (head.Whole is { } whole)
            {
                Widgets.Tooltip(whole);
            }
        }

        if (head.Arrow is { } arrow)
        {
            pen.Icon(FontAwesomeIcon.ChevronDown, arrow.X, arrow.Y, arrow.Size, flat ? Theme.Pale : ink);
            Widgets.Outline(pen.At(x - 3, top), pen.At(x + width + 3, top + height), 4 * scale);
            sideList = DrawHomeList;
            sideLinks = HomeLinks();
            if (open)
            {
                ImGui.OpenPopup(SideMenu);
            }

            DrawSideMenu(pen.At(x - 6, top + height + 5));
        }

        if (head.Pencil is { } pencil && homePage.Project is { } named)
        {
            DrawPencil(pen, named, pencil.X, top, height, pencil.Size, flat ? Theme.Pale : ink, pen.At(x - 6, top + height + 5));
        }

        if (head.Button is not { } button)
        {
            return;
        }

        // As dark as the words by day, and light by night and on Minimal's band.
        var bright = flat ? 1 : night;
        var fill = Vector4.Lerp(ink with { W = 1 }, Theme.Plain, bright);
        var words = Vector4.Lerp(Theme.Text, Theme.OnAccent, bright);
        using var shape = new Widgets.Buttons(tall: head.Small ? 28 : 36);
        ImGui.SetCursorScreenPos(pen.At(button.X, button.Top));
        if (homePage.Home is { } there)
        {
            if (Trip.For(there) is { } trip)
            {
                DrawTravel(trip.Place, "##home-travel", TravelLook.Filled, on: (fill, words));
            }

            return;
        }

        using (Theme.PictureButton(fill, words))
        {
            var choose = Widgets.IconTextButton(FontAwesomeIcon.Home, $"{ChooseHome}##header");
#if TEST_COMMANDS
            Qa.TestHook.Press("home.choose", ref choose);
#endif
            homeAsked |= choose;
        }
    }
}
