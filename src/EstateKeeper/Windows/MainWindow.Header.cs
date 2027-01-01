using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;

namespace EstateKeeper.Windows;

/// <summary>
/// The window's header (Renomaly approved the Daylight mock-ups, 2026-12-23): a painted picture that carries the three
/// places, the open one's pages and the page's own title. It stands where the title bar was, so dragging it moves the
/// window, and it folds away as the window gets smaller (see <see cref="HeaderShape"/>).
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>What the header's picture shows.</summary>
    private enum Backdrop
    {
        /// <summary>The sea with the lottery's sun or moon over it.</summary>
        Lottery,

        /// <summary>The sea before sunrise.</summary>
        Dawn,

        /// <summary>The sea by day.</summary>
        Sea,

        /// <summary>A home, or the plot for one.</summary>
        Home,

        /// <summary>A place to visit.</summary>
        Place,

        /// <summary>The district of a plot that's for sale, by night while results are out.</summary>
        Plot,
    }

    /// <summary>A page's header.</summary>
    /// <param name="Kind">What it holds.</param>
    /// <param name="Words">Its title and the line about it.</param>
    /// <param name="Backdrop">What its picture shows.</param>
    /// <param name="District">The home's district, or null for a project without one.</param>
    /// <param name="Picture">The place's painting.</param>
    /// <param name="Sky">How much of the place's painting is empty at the top.</param>
    /// <param name="Isles">The islands with a character's name over them, or null when they stand for nobody.</param>
    /// <param name="Own">The file of the player's own picture in place of the painting, or null.</param>
    private readonly record struct PageHeader(HeaderKind Kind, HeaderWords Words, Backdrop Backdrop, ResidentialDistrict? District = null, Picture Picture = default, float Sky = 60, IReadOnlyList<HuntIsle>? Isles = null, string? Own = null);

    /// <summary>Words on the header, in the colour the picture asks for unless they have their own.</summary>
    private readonly record struct Run(IFontHandle Font, float X, float Foot, string Text, Vector4? Ink = null);

    private static readonly ResidentialDistrict[] AllDistricts =
        [ResidentialDistrict.Mist, ResidentialDistrict.LavenderBeds, ResidentialDistrict.Goblet, ResidentialDistrict.Shirogane, ResidentialDistrict.Empyreum];

    private static readonly ResidentialDistrict[] DawnDistricts = [ResidentialDistrict.Goblet, ResidentialDistrict.Mist, ResidentialDistrict.Empyreum];

    // How far night has come over the picture, 0 to 1, and the picture it belongs to: another one starts as it is.
    private const float NightfallSeconds = 1.2f;
    private float dark;

    // The window's size at 100% UI scale, for the page under the header to lay itself out by.
    private Vector2 mainWindow;
    private (Backdrop, ResidentialDistrict?, string?) darkOver;

    /// <summary>Gets a value indicating whether it's night on House Hunt's pages, as it is while results are out.</summary>
    internal bool HuntNight => plugin.Store.Clock.StateAt(DateTimeOffset.UtcNow).Phase == LotteryPhase.Results;

    /// <summary>Gets the colours of House Hunt's pages.</summary>
    internal Palette HuntPalette() => HuntNight ? Palette.Night : Palette.Mist;

    /// <summary>Gets the colours of the open page: its district's for a home, and the night's while results are out.</summary>
    protected override Palette? PageColours
    {
        get
        {
            if (Places.Of(page) == MainPlace.HouseHunt && page != MainTab.Planner)
            {
                return HuntPalette();
            }

            return !plugin.Configuration.ColoursFollowHome ? Palette.Mist : page switch
            {
                MainTab.Estates => Palette.For(HomesDistrict),
                MainTab.Decorate => homePage.Home is { } home ? Palette.For(home.District) : Palette.Project,
                _ when Places.Of(page) == MainPlace.Gardening => Palette.For(GardensDistrict),
                _ => Palette.Mist,
            };
        }
    }

    /// <summary>Gets how much picture the open page has: a home can have its own choice.</summary>
    protected override DisplayOption? PageDisplay => page switch
    {
        MainTab.Decorate when homePage.Home is not null => HomePageLook().Display,
        _ => null,
    };

    /// <summary>Gets the district over all the homes: the Mist, unless the player has homes and none of them is there.</summary>
    private ResidentialDistrict HomesDistrict =>
        plugin.Store.Estates.All is { Count: > 0 } homes && homes.All(h => h.District != ResidentialDistrict.Mist) ? homes[0].District : ResidentialDistrict.Mist;

    /// <summary>Draws the header over the window's full width, and leaves the cursor below it.</summary>
    private void DrawHeader(LotteryState state, DateTimeOffset now)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetWindowPos();
        var (width, height) = (mainWindow.X, mainWindow.Y);
        var header = HeaderOf(state, width, height);
        var shape = HeaderShape.For(header.Kind, Theme.Display, width, height);
        var tall = MathF.Round(shape.Height * scale) / scale;
        var draw = ImGui.GetWindowDrawList();

        // From edge to edge: the window's own clipping keeps half its padding free.
        ImGui.PushClipRect(at, at + (new Vector2(width, tall) * scale), false);
        var pen = new Lettering(draw, at) { Written = [] };
        var picture = tall - shape.Strip;
        var home = header.Kind == HeaderKind.Home ? LayOutHome(pen, shape, HomePageLook(), width, now) : null;
        var words = home?.Runs ?? LayOut(pen, header, shape, width, picture);
        List<(float End, float Foot)> lines = [.. words.Select(r => (r.X + pen.Width(r.Font, r.Text), r.Foot))];
        var end = lines.Count == 0 ? 0 : lines.Max(l => l.End);
        var night = NightOver(header, state, now);
        footOf = header;
        var flat = Theme.Display == DisplayOption.Minimal;
        var land = new Landscape(draw, at, width, picture);
        if (header.Own is { } own && header.District is { } place && home is not null && !flat)
        {
            land.Photo(own, home.End + (shape.Width == WindowWidth.Wide ? 110 : 40), Palette.For(place));
        }
        else
        {
            DrawBackdrop(land, header, shape, state, width, picture, end, lines, night, home?.Fade);
        }

        var ink = flat ? Theme.Text : InkOf(header, night);
        var clicked = DrawPlaces(pen, shape, width, ink, night, flat);
        if (shape.Strip > 0)
        {
            DrawStrip(pen, land, header, shape, state, width, tall, night);
        }
        else
        {
            DrawPages(pen, header, shape, ink, flat ? Theme.Muted : ink);
        }

        foreach (var run in words)
        {
            pen.Stand(run.Font, run.X, run.Foot, run.Ink ?? (flat && header.Kind is HeaderKind.Title or HeaderKind.Homes ? (run.X < words[^1].X || words.Count == 1 ? Theme.Pale : Theme.Muted) : ink), run.Text);
        }

        if (Lantern.Any && words.Count > 0)
        {
            // For a page whose name isn't among those of its place.
            var tallest = pen.Tall(words[0].Font);
            Lantern.Spot(TabKey(page), pen.At(words[0].X - 10, words[0].Foot - (tallest * 0.84f)), pen.At(words[0].X + pen.Width(words[0].Font, words[0].Text) + 10, words[0].Foot + (tallest * 0.17f)));
        }

        if (home is not null)
        {
            DrawHomeHead(pen, home, ink, night, flat);
        }

        land.KeepClear(pen);
        FoldOn(clicked, tall);
        ImGui.PopClipRect();
        ImGui.SetCursorPos(new Vector2(0, tall * scale));
        if (Places.Remember(plugin.Configuration.RecentPages, page))
        {
            plugin.SaveConfigurationSoon();
        }
    }

    private PageHeader HeaderOf(LotteryState state, float width, float height)
    {
        var cycle = HeaderWords.Cycle(state, waitingForResults, TimeZoneInfo.Local);
        switch (page)
        {
            case MainTab.Overview:
                return new PageHeader(HuntHeader(width, height), HuntWinners() is { Count: > 0 } winners ? HeaderWords.Won(winners, state, TimeZoneInfo.Local) : cycle, Backdrop.Lottery, Isles: HuntIsles());
            case MainTab.Plots when PlotOnItsOwn is { } plot:
                return new PageHeader(HeaderKind.Plot, PlotWords(plot), Backdrop.Plot, plot.District);
            case MainTab.Plots:
                return new PageHeader(HeaderKind.PagesAndLine, HeaderWords.Plots(PlotsWorld, surePlots.Open, surePlots.Next, surePlots.Expected, surePlots.Unconfirmed, state, TimeZoneInfo.Local), Backdrop.Lottery);
            case MainTab.Planner:
                return new PageHeader(HeaderKind.PagesAndTitle, HeaderWords.Plan(state), Backdrop.Dawn);
            case MainTab.Estates:
                return new PageHeader(HeaderKind.Homes, homesWords, Backdrop.Home, HomesDistrict, Picture.Home(HomesDistrict, night: false));
            case MainTab.Decorate:
                // Its words are laid out by themselves, with the button and the arrow among them.
                var home = homePage.Home;
                return new PageHeader(HeaderKind.Home, new HeaderWords(string.Empty, string.Empty, string.Empty), Backdrop.Home, home?.District, home is null ? Picture.Plot : Picture.Home(home.District, night: false), home is null ? 30 : 60)
                {
                    Own = home is null ? null : plugin.HomePictures.Shown(HomePageLook()),
                };
            case MainTab.Browse:
                return new PageHeader(HeaderKind.Behind, new HeaderWords("Browse furnishings", "Every piece in the game, with or without a house", "With or without a house"), Backdrop.Place, null, Picture.Terrace, 37);
            case MainTab.Owned:
                return new PageHeader(HeaderKind.Behind, CurrentStock().Words, Backdrop.Place, null, Picture.Storeroom, 28);
            case MainTab.Gardens:
                return new PageHeader(HeaderKind.PagesAndTitle, GardensNow().Words, Backdrop.Place, GardensDistrict, Picture.Garden, 28);
            case MainTab.GardenPlans or MainTab.GrowNew or MainTab.Research or MainTab.Guide:
                return new PageHeader(HeaderKind.PagesAndLowTitle, page == MainTab.GrowNew ? GrowNewWords : page == MainTab.Research ? ResearchWords : page == MainTab.Guide ? GuideWords : PlansWords, Backdrop.Place, GardensDistrict, Picture.Garden, 28);
            case MainTab.Garden when GardenHome is { } at:
                return new PageHeader(HeaderKind.Behind, GardenWords(at), Backdrop.Place, GardensDistrict, Picture.Garden, 28);
            case MainTab.AddressBook:
                return new PageHeader(HeaderKind.Behind, addressWords, Backdrop.Sea);
            case MainTab.Shopping:
                // A small window has no list beside the page to say what it all costs, so its header does.
                var left = HeaderWords.Shopping(leftToBuy.Pieces, leftToBuy.Projects, leftToBuy.Lists, leftToBuy.Gil);
                return new PageHeader(HeaderKind.Title, SmallWindow ? left with { Line = left.Short } : left, Backdrop.Place, null, Picture.Market, 34);
            default:
                return new PageHeader(HeaderKind.PagesAndLine, cycle, Backdrop.Lottery);
        }
    }

    // Moves the night on: it falls while results are out, and over a home as Eorzea's clock or the player says. On the
    // player's own picture the words are as light as by night.
    private float NightOver(PageHeader header, LotteryState state, DateTimeOffset now)
    {
        var goal = header.Backdrop switch
        {
            Backdrop.Home when header.Own is not null => 1,
            Backdrop.Lottery or Backdrop.Plot => state.Phase == LotteryPhase.Results ? 1 : 0,
            Backdrop.Home when header.District is not null => EorzeaTime.IsNight(header.Kind == HeaderKind.Home ? HomePageLook().Light : plugin.Configuration.HomeLight, now) ? 1 : 0,
            Backdrop.Place => EorzeaTime.IsNight(plugin.Configuration.HomeLight, now) ? 1 : 0,
            _ => 0f,
        };
        var over = (header.Backdrop, header.District, header.Own);
        var step = ImGui.GetIO().DeltaTime / NightfallSeconds;
        dark = over != darkOver || !Theme.Moving ? goal : goal > dark ? Math.Min(goal, dark + step) : Math.Max(goal, dark - step);
        darkOver = over;
        return dark;
    }

    private static Vector4 InkOf(PageHeader header, float night)
    {
        var day = header.Backdrop == Backdrop.Lottery ? Palette.Mist
            : header.Backdrop is not (Backdrop.Home or Backdrop.Plot) ? Theme.Palette
            : header.District is { } district ? Palette.For(district) : Palette.Project;
        return Theme.Of(day.Ink.Mix(new Rgb(255, 255, 255), night));
    }

    /// <summary>Lays the title and the line about it out, for the picture to fade out under them.</summary>
    private List<Run> LayOut(Lettering pen, PageHeader header, HeaderShape shape, float width, float tall)
    {
        var fonts = plugin.Fonts;
        var narrow = shape.Width != WindowWidth.Wide;
        var x = narrow ? 18f : 32f;
        var room = width - (2 * x);
        var words = header.Words;
        List<Run> runs = [];

        // A line beside or under the title, the long one if it fits.
        string Pick(IFontHandle font, float space) => pen.Width(font, words.Line) <= space ? words.Line : pen.Fit(font, words.Short, space);
        float Add(IFontHandle font, float left, float foot, string text)
        {
            if (text.Length > 0)
            {
                runs.Add(new Run(font, left, foot, text));
            }

            return left + pen.Width(font, text);
        }

        if (Theme.Display == DisplayOption.Minimal)
        {
            var (top, line) = (narrow ? 42f : 50f, 32f);
            var name = narrow ? fonts.Stat : fonts.Heading;
            var note = narrow ? fonts.Note : fonts.Body;
            if (header.Kind is HeaderKind.Title or HeaderKind.Homes)
            {
                var after = Add(name, x, top + pen.Foot(name, line), pen.Fit(name, words.Title, room));
                if (after + 60 < width - x)
                {
                    Add(note, after + (narrow ? 9 : 12), top + pen.Foot(note, line), Pick(note, width - x - after - 12));
                }
            }
            else if (!narrow || WayBack is not null)
            {
                // At the right, across from the pages. A small window only has room for a plot's address, beside the way back.
                var margin = narrow ? 18 : 28;
                var space = width - margin - PagesEnd(pen, header, shape) - (narrow ? 14 : 24);
                var big = pen.Fit(name, header.Kind == HeaderKind.Plot && pen.Width(name, words.Title) + 9 + pen.Width(note, words.Short) > space ? BriefAddress(words.Title) : words.Title, space);
                var left = space - pen.Width(name, big) - 9;
                var beside = left > 80 ? Pick(note, left) : null;
                var start = width - margin - pen.Width(name, big) - (beside is null ? 0 : 9 + pen.Width(note, beside));
                var foot = top + pen.Foot(name, narrow ? 28 : 30);
                var after = Add(name, start, foot, big);
                if (beside is not null)
                {
                    Add(note, after + 9, foot, beside);
                }
            }

            return runs;
        }

        if (header.Kind is HeaderKind.Title or HeaderKind.Homes)
        {
            if (shape.Roomy)
            {
                var (title, line, top) = narrow ? (fonts.Heading, 26.4f, 54f) : (fonts.Title, 42f, 80f);
                Add(title, x, top + pen.Foot(title, line), pen.Fit(title, words.Title, room));
                var note = narrow ? fonts.NoteStrong : fonts.Strong;
                Add(note, x, top + line + (narrow ? 2 : 4) + pen.Foot(note, narrow ? 18.9f : 21), Pick(note, room * (narrow ? 0.6f : 0.7f)));
            }
            else if (narrow)
            {
                Add(fonts.Stat, x, 44 + pen.Foot(fonts.Stat, 20.7f), pen.Fit(fonts.Stat, words.Title, room));
                Add(fonts.NoteStrong, x, 64.7f + pen.Foot(fonts.NoteStrong, 18.9f), Pick(fonts.NoteStrong, room * 0.6f));
            }
            else
            {
                var foot = 57 + pen.Foot(fonts.Hero, 31.4f);
                var after = Add(fonts.Hero, x, foot, pen.Fit(fonts.Hero, words.Title, room));
                Add(fonts.Medium, after + 14, foot, Pick(fonts.Medium, Math.Max(80, (room * 0.7f) - after)));
            }

            return runs;
        }

        if (!shape.Roomy)
        {
            // One line, under the way back when there is one.
            var (title, note) = narrow ? (fonts.Stat, fonts.NoteStrong) : (fonts.Heading, fonts.Strong);
            var foot = (narrow ? 41 : 51) + (shape.Strip > 0 ? 0 : narrow ? 28.3f : 31.3f) + pen.Foot(title, narrow ? 22.5f : 26.4f);
            var name = header.Kind == HeaderKind.Plot && pen.Width(title, words.Title) + 9 + pen.Width(note, words.Short) > room - 150 ? BriefAddress(words.Title) : words.Title;
            var after = Add(title, x, foot, pen.Fit(title, name, room));
            if (after + 60 < width - x)
            {
                Add(note, after + 9, foot, Pick(note, width - x - after - 9));
            }

            return runs;
        }

        if (header.Kind == HeaderKind.PagesAndLine)
        {
            if (!words.Counts)
            {
                var (font, high) = narrow ? (fonts.Heading, 26.4f) : (fonts.Hero, 31.4f);
                Add(font, x, (narrow ? 58 : 71) + pen.Foot(font, high), pen.Fit(font, $"{words.Title} {words.Line}", room));
                return runs;
            }

            // The number, with what it counts and until when on two short lines beside it.
            var (big, line, top) = narrow ? (fonts.Title, 42f, 49f) : (fonts.Display, 54.9f, 57f);
            var (what, note) = narrow ? (fonts.Stat, fonts.NoteMedium) : (fonts.Heading, fonts.Medium);
            var beside = Add(big, x, top + pen.Foot(big, line), words.Title) + (narrow ? 10 : 14);
            var parts = words.Line.Split(", ");
            Add(what, beside, top + (narrow ? 0 : 3) + pen.Foot(what, narrow ? 22.5f : 26.4f), pen.Fit(what, parts[0], width - x - beside));

            // As much of the second line as there's room for, without cutting a word.
            for (var count = parts.Length - 1; count > 0; count--)
            {
                var text = string.Join(", ", parts.Skip(1).Take(count));
                if (count == 1 || pen.Width(note, text) <= width - x - beside)
                {
                    Add(note, beside, top + (narrow ? 22 : 29) + pen.Foot(note, narrow ? 18.9f : 21), pen.Fit(note, text, width - x - beside));
                    break;
                }
            }
        }
        else if (header.Kind == HeaderKind.Plot && narrow)
        {
            // The district above the ward and the plot.
            var foot = 80 + pen.Foot(fonts.Hero, 31.4f);
            var lines = words.Title.Split(", ", 2);
            Add(fonts.Hero, x, foot, lines[0] + ",");
            Add(fonts.Hero, x, foot + 31.4f, lines[1]);
            Add(fonts.NoteStrong, x, 80 + 62.8f + 3 + pen.Foot(fonts.NoteStrong, 18.9f), Pick(fonts.NoteStrong, room / 2));
        }
        else if (header.Kind is HeaderKind.PagesAndTitle or HeaderKind.Behind or HeaderKind.Plot)
        {
            var (title, line, top) = narrow ? (fonts.Hero, 31.4f, shape.Strip > 0 ? 48f : 80f) : (fonts.Title, 42f, shape.Strip > 0 ? 66f : 102f);
            Add(title, x, top + pen.Foot(title, line), pen.Fit(title, words.Title, room));
            if (!narrow || tall >= top + 56)
            {
                var note = narrow ? fonts.NoteStrong : fonts.Strong;
                Add(note, x, top + line + (narrow ? 1 : 5) + pen.Foot(note, narrow ? 18.9f : 21), Pick(note, room * (narrow ? 0.6f : 0.75f)));
            }
        }
        else if (header.Kind == HeaderKind.Islands && shape.Width == WindowWidth.Wide)
        {
            // In the middle, between the sun's path and the highest name tag.
            var spots = IslesIn(tall);
            var banner = tall >= BannerFrom && pen.Width(fonts.Banner, words.Title) <= width - 360;
            var (title, line) = banner ? (fonts.Banner, 83.6f) : (fonts.Display, 54.9f);
            var top = spots.Tags - 16 - 26.5f - line;
            var big = pen.Fit(title, words.Title, width - 120);
            Add(title, (width - pen.Width(title, big)) / 2, top + pen.Foot(title, line) - Hanging(big, line), big);
            Add(fonts.Stat, (width - pen.Width(fonts.Stat, words.Line)) / 2, top + line + 4 + pen.Foot(fonts.Stat, 22.5f), words.Line);
        }
        else if (shape.Width == WindowWidth.Smallest)
        {
            var foot = 45 + pen.Foot(fonts.Hero, 31.4f);
            var after = Add(fonts.Hero, x, foot, words.Title);
            Add(fonts.Strong, after + 9, foot, pen.Fit(fonts.Strong, words.Short, width - x - after - 9));
        }
        else
        {
            // The time left in the largest numbers, and what it's until on two lines beside or under it.
            var top = narrow ? 50f : float.Lerp(64, 82, Math.Clamp((tall - 206) / 54, 0, 1));
            var foot = top + pen.Foot(fonts.Display, 54.9f) - (narrow ? 0 : Hanging(words.Title, 54.9f));
            var lines = words.Line.Split(", ", 2);
            var beside = narrow ? 11 + lines.Max(l => pen.Width(fonts.Stat, l)) : 0;
            var after = Add(pen.Width(fonts.Display, words.Title) + beside <= room ? fonts.Display : fonts.Hero, x, foot, words.Title);
            var left = narrow ? after + 11 : x;
            var first = narrow ? foot : top + 54.9f + 5 + pen.Foot(fonts.Stat, 22.5f);
            Add(fonts.Stat, left, first, lines.Length > 1 ? lines[0] + "," : lines[0]);
            if (lines.Length > 1)
            {
                Add(fonts.Stat, left, first + 22.5f, lines[1]);
            }
        }

        return runs;
    }

    // The room that large words need over the line under them when a letter reaches down to it, as in "Lyra won".
    private static float Hanging(string words, float line) => words.AsSpan().IndexOfAny("gjpqyQ") < 0 ? 0 : line * 0.12f;

    // Draws the picture. "lines" says where each line of the words ends and how low its letters stand, and "end" where the
    // longest one ends. "fade" says where the picture starts to show and where it shows in full, when the words know that.
    private void DrawBackdrop(Landscape land, PageHeader header, HeaderShape shape, LotteryState state, float width, float tall, float end, List<(float End, float Foot)> lines, float night, (float From, float To)? fade)
    {
        var narrow = shape.Width != WindowWidth.Wide;
        var roomy = shape.Roomy;
        if (Theme.Display == DisplayOption.Minimal)
        {
            land.Band();
            if (header.Backdrop == Backdrop.Lottery)
            {
                land.SunLine(tall - 9, state.Progress, SunPath.Marks(state.PhaseEndsAt - state.PhaseStartedAt), Theme.Text, night, 32, width - 32);
            }

            return;
        }

        switch (header.Backdrop)
        {
            case Backdrop.Home or Backdrop.Place:
                var home = header.Backdrop == Backdrop.Home;
                land.Sky(header.District is { } d ? Skies.For(d) : home ? Skies.Project : Skies.Place, Skies.HomeNight, night);

                // In a wide window the treetops stand beside the first row of words. In a smaller one that row reaches over
                // them, so they stay below it, and the painting starts where the pages under it end.
                var above = float.Lerp(header.Picture.Above ?? header.Sky, header.Sky, Math.Clamp((width - 980) / 220, 0, 1));
                var (size, lower) = roomy ? ((tall - (narrow ? 42 : 46)) / (header.Picture.Height - above), 0f)
                    : header.Kind == HeaderKind.Home ? (narrow ? 0.29f : 0.43f, narrow ? 16f : 42f)
                    : home ? (narrow ? 0.29f : 0.42f, narrow ? 16f : 40f)
                    : narrow ? (0.42f, 40 - (tall - (header.Picture.Height * 0.42f)) - (header.Sky * 0.42f))
                    : (0.56f, 26f);
                var (from, to) = fade ?? (end - 10, end + Math.Clamp((width - end) * 0.35f, 50, narrow ? 70 : 190));

                // A shallow picture of a home reaches a little over the edge, so the house stands beside the window's buttons.
                var inset = header.Kind == HeaderKind.Home && !roomy ? narrow ? -6 : -20 : 0;
                land.Place(header.Picture, !home ? header.Picture.AtNight : header.District is { } at ? Picture.Home(at, night: true) : null, night, size, lower, from, to, inset: inset);
                return;
            case Backdrop.Plot when header.District is { } here:
                // Its island stands beside the words, or behind their first line in a small window.
                var isle = roomy ? (narrow ? 0.56f : 0.5f) : Math.Min(0.44f, (tall - (narrow ? 36 : 40)) / 180);
                var middle = width - (230 * isle) - 6;
                var clear = roomy || middle - (205 * isle) > end + 8;
                land.Sky(Skies.For(here), Skies.HomeNight, night);
                land.Isles("day", night, isle, 2, clear ? null : tall - (narrow ? 14 : 18), clear ? [(here, middle)] : [], near: true);
                return;
            case Backdrop.Dawn:
                land.Sky(Skies.Dawn, Skies.Night, 0);
                break;
            default:
                land.Sky(Skies.Sea, Skies.Night, night);
                break;
        }

        // Islands in the sea: the districts that matter to the player, as many as stand clear of the words.
        List<(ResidentialDistrict District, float Middle)> islands = [];
        var hunting = header.Kind is HeaderKind.Countdown or HeaderKind.LowCountdown or HeaderKind.Islands;
        var districts = header.Backdrop switch
        {
            Backdrop.Dawn => DawnDistricts,
            Backdrop.Sea => savedDistricts,
            _ => hunting ? huntDistricts : AllDistricts,
        };
        var (scale, low, horizon) = (0.3f, -10f, (float?)null);
        IReadOnlyList<HuntIsle> tagged = [];
        Landscape.SunArc? arc = null;
        if (roomy && header.Kind == HeaderKind.Islands)
        {
            // One over the column of each character who has a plot, or the usual ones while nobody has.
            var spots = IslesIn(tall);
            (scale, low) = (spots.Size, spots.Low);
            arc = new Landscape.SunArc(state.Progress, SunPath.Marks(state.PhaseEndsAt - state.PhaseStartedAt), spots.ArcTop, spots.ArcFoot);
            tagged = header.Isles ?? [];
            islands = tagged.Count > 0
                ? [.. tagged.Select(t => (t.District, width * t.Share))]
                : [.. districts.Take(3).Select((d, i) => (d, width * (i + 0.5f) / Math.Min(3, districts.Count)))];
        }
        else if (roomy && hunting)
        {
            low = -4;
            if (shape.Width == WindowWidth.Smallest)
            {
                horizon = tall - 12;
            }
            else
            {
                // Each has as much of the sea as the others: all of it in a small window, the right of it in a wide one.
                var (from, share) = narrow ? (0f, width) : (width * 0.37f, width * 0.62f);
                var most = narrow ? 0.4f : 0.5f;
                var named = header.Kind == HeaderKind.Countdown && header.Isles is { Count: > 0 };
                var each = named ? header.Isles! : [.. districts.Select(d => new HuntIsle { District = d })];
                scale = MathF.Min(most, share / each.Count / 405) * MathF.Min(1, tall / (narrow ? 206 : 260));

                // In a low header they reach up to the words. There they stand to the right of them, as many as there's
                // room for, and whoever has won keeps theirs.
                var (half, top, room) = (200 * scale, tall + low - (195 * scale), width);
                var clear = lines.Where(l => l.Foot > top).Select(l => l.End + 12).DefaultIfEmpty(0).Max();
                List<float> spots = [];
                for (var i = each.Count - 1; i >= 0; i--)
                {
                    var middle = Math.Max(from + (share * (i + 0.5f) / each.Count), clear + half);
                    if (middle + half > room)
                    {
                        break;
                    }

                    spots.Insert(0, middle);
                    room = middle - half;
                }

                if (spots.Count < each.Count)
                {
                    each = [.. each.OrderByDescending(i => i.Won).Take(spots.Count)];
                }

                islands = [.. each.Zip(spots, (isle, middle) => (isle.District, middle))];
                tagged = narrow || !named ? [] : each;
            }
        }
        else if (narrow && header.Kind == HeaderKind.PagesAndLine && roomy)
        {
            // Beside the number there's room for one.
            low = -2;
            islands = [(districts[^1], width - 70)];
        }
        else if (narrow)
        {
            horizon = tall - (header.Backdrop != Backdrop.Lottery ? 26 : 12);
        }
        else if (header.Kind == HeaderKind.PagesAndLine && roomy)
        {
            (scale, low) = (0.33f, -2);
            var gap = 128 * MathF.Min(1, width / 1100);
            islands = [.. districts.Select((d, i) => (d, width - 86 - ((districts.Count - 1 - i) * gap)))];
        }
        else if (!roomy && shape.Strip > 0)
        {
            // Low enough to stand under the window's buttons.
            (scale, low) = (0.21f, 0);
            islands = [.. districts.Select((d, i) => (d, width - 64 - ((districts.Count - 1 - i) * 92f)))];
        }
        else if (roomy && header.Kind is HeaderKind.PagesAndTitle or HeaderKind.Behind or HeaderKind.Title)
        {
            (scale, low) = (0.47f * MathF.Min(1, tall / 212), -6);
            islands = [.. districts.Select((d, i) => (d, width - 132 - ((districts.Count - 1 - i) * 234)))];
        }
        else
        {
            islands = [.. districts.Select((d, i) => (d, width - 70 - ((districts.Count - 1 - i) * 118f)))];
        }

        if (!narrow || header.Kind == HeaderKind.PagesAndLine)
        {
            islands.RemoveAll(i => !hunting || !roomy ? i.Middle - (205 * scale) < end + 12 : false);
        }

        land.Isles(header.Backdrop == Backdrop.Dawn ? "dawn" : "day", night, scale, low, horizon, islands, arc: arc);
        for (var i = 0; i < tagged.Count; i++)
        {
            if (tagged[i].Name.Length > 0)
            {
                land.Tag(islands[i], scale, low, tagged[i].Name, tagged[i].Fill, tagged[i].Ink, tagged[i].Done);
            }
        }
    }

    // From this height on, there's room for the largest numbers over the islands.
    private const float BannerFrom = 396;

    /// <summary>
    /// Where the large picture's parts are, in a header of a height: the islands' size and how far they reach below its
    /// edge, the top of the highest name tag, and the sun's path.
    /// </summary>
    private static (float Size, float Low, float Tags, float ArcTop, float ArcFoot) IslesIn(float tall)
    {
        const float full = 406;
        return (0.87f, 8, tall - 159.5f, 76 - ((full - tall) * 0.27f), tall - 140);
    }

    /// <summary>
    /// The three places, the nearest deadline and the window's buttons. The names stand alone, so nothing moves them.
    /// Returns the button that was clicked.
    /// </summary>
    private WindowHeader.Click? DrawPlaces(Lettering pen, HeaderShape shape, float width, Vector4 ink, float night, bool flat)
    {
        var narrow = shape.Width != WindowWidth.Wide;
        var (left, top) = narrow ? (18f, 11f) : (32f, 15f);
        var (start, pressed) = DrawWindowButtons(pen, narrow, width, top, ink, night, flat);

        // There's always room for a deadline's clock, so that the names don't change when one comes up.
        var room = start - 10 - left - DueClock - (narrow ? 8 : 16);
        var from = narrow ? 2 : 0;
        var look = PlacesLooks.Skip(from).FirstOrDefault(l => PlacesWidth(pen, l) <= room, PlacesLooks[^1]);
        var font = PlaceFont(look);
        var line = look.Size * 1.2f;
        var foot = top + pen.Foot(font, line);
        var draw = ImGui.GetWindowDrawList();
        var scale = ImGuiHelpers.GlobalScale;
        var open = Places.Of(page);
        var x = left;
        foreach (var place in Plugin.PlacesShown)
        {
            var name = PlaceLabel(place, look);
            var nameWidth = pen.Width(font, name);
            if (Lantern.Any)
            {
                Lantern.Spot(PlaceKey(place), pen.At(x - 8, top - 5), pen.At(x + nameWidth + 8, top + line + 10));
            }

            ImGui.SetCursorScreenPos(pen.At(x, top - 4));
            var clicked = ImGui.InvisibleButton($"##place-{place}", new Vector2(nameWidth, line + 12) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"places.{Places.Name(place)}", ref clicked, place == open);
#endif
            if (clicked)
            {
                OpenPage(Places.OpensFrom(place, page, plugin.RecentPages));
            }

#if QA_BUILD
            if (placeNotes[(int)place] is { } said)
            {
                Qa.QaProbe.MarkItem($"places.{Places.Name(place)}.note", $"{said.Tone}: {said.Text}");
            }
#endif
            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (placeNotes[(int)place] is { } about)
                {
                    Widgets.HeaderTooltip(about.Tip, pen.At(x, 0).X, pen.At(0, shape.Strip > 0 ? top + 40 : PagesTop(shape) + 26).Y);
                }
            }

            pen.Stand(font, x, foot, ink, name);
            if (place == open || hovered)
            {
                var under = top + line + (narrow ? 3 : 4);
                draw.AddRectFilled(pen.At(x, under), pen.At(x + nameWidth, under + (place == open ? narrow ? 2.5f : 3 : 1)), ImGui.GetColorU32(ink));
            }

            x += nameWidth + look.Gap;
        }

        var saidThere = open == MainPlace.HouseHunt && (shape.Strip > 0 || page == MainTab.Overview);
        if (PlaceNotes.Nearest(placeNotes, hunt: !saidThere, page == MainTab.Decorate ? homePage.Home?.Id : null) is var (at, due))
        {
            DrawDeadline(pen, x - look.Gap + (narrow ? 8 : 16), start - (narrow ? 6 : 10), top + (narrow ? 10.5f : 15), at, due);
        }

        return pressed;
    }

    // How wide a deadline is when there's only room for its clock.
    private const float DueClock = 28;

    /// <summary>The nearest deadline, beside the window's buttons: what is due and how long is left. A click opens it.</summary>
    /// <param name="from">Where the names end, with some room.</param>
    /// <param name="end">Where it ends.</param>
    /// <param name="middle">The middle of its height.</param>
    /// <param name="place">Where it's due.</param>
    /// <param name="due">What is due there.</param>
    private void DrawDeadline(Lettering pen, float from, float end, float middle, MainPlace place, PlaceNote due)
    {
        const float half = DueClock / 2;
        var font = plugin.Fonts.NoteStrong;
        var words = new[] { due.Text, due.Short }.FirstOrDefault(w => end - Wide(w) >= from);
        var x = end - (words is null ? DueClock : Wide(words));
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetCursorScreenPos(pen.At(x, middle - half));
        var clicked = ImGui.InvisibleButton("##deadline", new Vector2(end - x, DueClock) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press("header.deadline", ref clicked, $"{due.Tone}: {due.Text}");
#endif
        var hovered = ImGui.IsItemHovered();
        var last = due.Tone == NoteTone.LastDay;
        var colour = last ? Theme.Text : due.Tone switch { NoteTone.Soon => Theme.Attention, NoteTone.Ready => Theme.Good, _ => Theme.Pending };
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pen.At(x, middle - half), pen.At(end, middle + half), ImGui.GetColorU32(last ? Theme.StopFill : hovered ? Theme.Surface2 : Theme.Surface), half * scale);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            draw.AddRect(pen.At(x, middle - half), pen.At(end, middle + half), ImGui.GetColorU32(colour), half * scale, ImDrawFlags.None, scale);
            Widgets.HeaderTooltip(words == due.Text ? due.Tip : $"{due.Text}\n{due.Tip}", pen.At(x, 0).X, pen.At(0, middle + half).Y);
        }

        // A crop that wilts and one that's ready have no clock: neither counts down.
        if (place == MainPlace.Gardening && due.Tone is NoteTone.LastDay or NoteTone.Ready)
        {
            pen.Icon(due.Tone == NoteTone.Ready ? FontAwesomeIcon.Check : FontAwesomeIcon.ExclamationTriangle, x + half, middle, 11, colour);
        }
        else
        {
            DrawClock(draw, pen.At(x + half, middle), colour);
        }

        if (words is not null)
        {
            pen.Write(font, x + half + NoteClock + 5, middle - 7.2f, 13.5f, colour, words);
        }

        if (clicked)
        {
            if (place == MainPlace.Gardening && due.Home is { } garden)
            {
                Navigate(NavTarget.GardenOf(garden));
            }
            else if (due.Home is { } home)
            {
                OpenHome(home);
            }
            else
            {
                OpenPage(Places.Pages(place)[0]);
            }
        }

        float Wide(string text) => half + NoteClock + 5 + pen.Width(font, text) + 12;
    }

    private const string CaretakerFace = "caretaker";

    /// <summary>Gets the size of the main window's own buttons, and how far they are from its edge.</summary>
    private static (WindowHeader.ButtonShape Shape, float Margin) WindowButtons(bool narrow) => narrow ? (WindowHeader.SmallShape, 10) : (new(30, 30, 5), 22);

    /// <summary>
    /// The picture's choices, Settings, the mini window, Minimise and Close, together at the right. Returns where they start
    /// and the one that was clicked.
    /// </summary>
    private (float Start, WindowHeader.Click? Clicked) DrawWindowButtons(Lettering pen, bool narrow, float width, float top, Vector4 ink, float night, bool flat)
    {
        List<WindowHeader.Button> buttons =
        [
            plugin.Caretaker.Standing == CaretakerStanding.UpdateThis ? new(CaretakerFace, FontAwesomeIcon.QuestionCircle, "Update EstateKeeper to ask Caretaker") { Face = plugin.Configuration.Caretaker }
                : plugin.Configuration.Caretaker ? new(CaretakerFace, FontAwesomeIcon.QuestionCircle, plugin.Caretaker.IsOut ? "Send Caretaker back" : "Ask Caretaker") { Face = !plugin.Caretaker.IsOut }
                : new(CaretakerFace, FontAwesomeIcon.QuestionCircle, plugin.Caretaker.IsOut ? "Close the question field" : "Ask a question", narrow ? 14 : 15),
            new("picture", FontAwesomeIcon.Image, page == MainTab.Decorate && homePage.Home is not null ? "This home's picture, light and name" : "How much picture to show", narrow ? 13 : 15),
            new("settings", FontAwesomeIcon.Cog, "Settings", narrow ? 14 : 15),
            new("mini", FontAwesomeIcon.CompressAlt, "Mini window, for while you play", narrow ? 12 : 13),
        ];
        if (CanFold)
        {
            buttons.Add(MinimiseButton);
        }

        // The mini window comes back when this one closes, for a player who chose that in Settings.
        buttons.Add(WindowHeader.Close with { Size = narrow ? 15 : 16, Tip = plugin.MiniOn ? "Close, back to the mini window" : WindowHeader.Close.Tip });
        var (shape, margin) = WindowButtons(narrow);
        var edge = width - margin;
        var start = edge - shape.WidthOf(buttons.Count);
        if (narrow)
        {
            top -= 2;
        }

        var clicked = WindowHeader.Buttons(pen, "window", start, top, shape, ink, night, flat, [.. buttons]);
        plugin.Caretaker.FaceIs(pen.At(start + shape.Pad + (shape.Cell / 2), top + (shape.Tall / 2)));
        if (Lantern.Any)
        {
            Lantern.Spot(FaceKey, pen.At(start + shape.Pad, top), pen.At(start + shape.Pad + shape.Cell, top + shape.Tall));
            for (var i = 1; i < buttons.Count; i++)
            {
                var left = start + shape.Pad + (i * shape.Cell);
                LightAct(buttons[i].Id, pen.At(left, top), pen.At(left + shape.Cell, top + shape.Tall));
            }
        }

        switch (clicked?.Id)
        {
            case CaretakerFace:
                plugin.Caretaker.Toggle(clicked.Value.Middle);
                break;
            case "picture":
                ImGui.OpenPopup(PictureMenu);
                break;
            case "settings":
                plugin.ToggleConfigUi(settingsOnTop);
                break;
            case "mini":
                plugin.ShowMini(clicked?.Middle);
                break;
            case "close":
                IsOpen = false;
                break;
        }

        DrawPictureMenu(pen.At(edge - (narrow ? 8 : 6), top + shape.Tall + 8), width);
        return (start, clicked);
    }

    /// <summary>
    /// The strip under the picture: the place's pages, and at its other end the days of the lottery's period with what they
    /// count to, or what the player has to do by then. A page that says the time left in its largest words doesn't need it
    /// twice, and the one with the sun's path has the days up there.
    /// </summary>
    private void DrawStrip(Lettering pen, Landscape land, PageHeader header, HeaderShape shape, LotteryState state, float width, float tall, float night)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var wide = shape.Width == WindowWidth.Wide;
        var top = tall - shape.Strip;
        var middle = top + (shape.Strip / 2);
        draw.AddRectFilled(pen.At(0, top), pen.At(width, tall), ImGui.GetColorU32(Theme.Surface));
        draw.AddRectFilled(pen.At(0, tall) - new Vector2(0, Math.Max(1, scale)), pen.At(width, tall), ImGui.GetColorU32(Theme.Border));

        var x = wide ? 32f : 18f;
        foreach (var (at, name, count) in PagesShown())
        {
            // Past lotteries and All dates open from This cycle, which goes back there.
            var open = at == (Places.Behind(page) ?? page);
            var font = open ? plugin.Fonts.Strong : plugin.Fonts.Body;
            var room = PageWidth(pen, font, name, count);
            if (Lantern.Any)
            {
                Lantern.Spot(TabKey(at), pen.At(x - (PagesGap(shape) / 2) + 2, top + 5), pen.At(x + room + (PagesGap(shape) / 2) - 2, tall - 4));
            }

            ImGui.SetCursorScreenPos(pen.At(x - (PagesGap(shape) / 2), top));
            var clicked = ImGui.InvisibleButton($"##tabs-tab-{at}", new Vector2(room + PagesGap(shape), shape.Strip) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"tabs.{name}", ref clicked, open);
#endif
            if (clicked && at == MainTab.GardenPlans)
            {
                // Its name goes back from one plan to all of them.
                openPlan = null;
            }

            if (clicked && at != page)
            {
                OpenPage(at);
            }

            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            var colour = open || hovered ? Theme.Text : Theme.Muted;
            var after = pen.Write(font, x, middle - 10.5f, 20.3f, colour, name);
            if (count is not null)
            {
                pen.Badge(after + BadgeGap, middle + 0.5f, count, colour);
            }

            if (open || hovered)
            {
                draw.AddRectFilled(pen.At(x, tall - (open ? 3 : 1)), pen.At(x + room, tall), ImGui.GetColorU32(Theme.Text));
            }

            x += room + PagesGap(shape);
        }

        if (header.Kind == HeaderKind.Islands)
        {
            return;
        }

        if (Places.Of(page) == MainPlace.Gardening)
        {
            DrawGardenActions(pen, x, width - (wide ? 32 : 18), middle);
            return;
        }

        var end = width - (wide ? 32 : 18);
        var counted = header.Kind is HeaderKind.Countdown or HeaderKind.LowCountdown || page is MainTab.Lottery or MainTab.Schedule;
        var (from, to) = HeaderWords.Ends(state, waitingForResults, !counted);
        if (!counted && placeNotes[(int)MainPlace.HouseHunt] is { Tone: NoteTone.Soon or NoteTone.LastDay } due)
        {
            end -= NoteWidth(pen, due.Text, due.Tone);
            DrawNote(pen, end, middle, due.Text, due.Tone, Theme.Text);
        }
        else
        {
            end = pen.Right(plugin.Fonts.NoteStrong, end, middle - 9.5f, 18.9f, counted ? Theme.Muted : Theme.Text, to);
        }

        // The line itself, and the name of where it starts, for as long as there's room.
        var free = end - 14 - x;
        var named = pen.Width(plugin.Fonts.Note, from) + 14;
        var line = Math.Min(300, free >= named + 160 ? free - named : free);
        if (line < (counted ? 80 : 160))
        {
            return;
        }

        land.SunLine(middle, state.Progress, SunPath.Marks(state.PhaseEndsAt - state.PhaseStartedAt), Theme.Text, night, end - 14 - line, end - 14);
        if (free >= line + named)
        {
            pen.Right(plugin.Fonts.Note, end - 28 - line, middle - 9.5f, 18.9f, Theme.Muted, from);
        }
    }

    /// <summary>The way back, or in Minimal the open place's pages. Only House Hunt has them: a home's page has the list, and Shopping is a single page.</summary>
    private void DrawPages(Lettering pen, PageHeader header, HeaderShape shape, Vector4 ink, Vector4 quiet)
    {
        if (WayBack is { } back)
        {
            DrawWayBack(pen, shape, ink, back);
            return;
        }

        if (header.Kind is HeaderKind.Title or HeaderKind.Home or HeaderKind.Homes)
        {
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var top = PagesTop(shape);
        var x = shape.Width == WindowWidth.Wide ? 32f : 18f;
        foreach (var (at, name, count) in PagesShown())
        {
            // Past lotteries and All dates open from This cycle, which goes back there.
            var open = at == (Places.Behind(page) ?? page);
            var font = open ? plugin.Fonts.Strong : plugin.Fonts.Body;
            var width = PageWidth(pen, font, name, count);
            if (Lantern.Any)
            {
                Lantern.Spot(TabKey(at), pen.At(x - 6, top - 2), pen.At(x + width + 6, top + 26));
            }

            ImGui.SetCursorScreenPos(pen.At(x, top - 4));
            var clicked = ImGui.InvisibleButton($"##tabs-tab-{at}", new Vector2(width, 29) * scale);
#if TEST_COMMANDS
            Qa.TestHook.Press($"tabs.{name}", ref clicked, open);
#endif
            if (clicked && at == MainTab.GardenPlans)
            {
                // Its name goes back from one plan to all of them.
                openPlan = null;
            }

            if (clicked && at != page)
            {
                OpenPage(at);
            }

            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            var colour = open || hovered ? ink : quiet;
            var after = pen.Write(font, x, top, 20.3f, colour, name);
            if (count is not null)
            {
                pen.Badge(after + BadgeGap, top + 10.8f, count, colour);
            }

            if (open || hovered)
            {
                draw.AddRectFilled(pen.At(x, top + 23.3f), pen.At(after, top + 23.3f + (open ? 2 : 1)), ImGui.GetColorU32(ink));
            }

            x += width + PagesGap(shape);
        }
    }

    private float PagesEnd(Lettering pen, PageHeader header, HeaderShape shape)
    {
        var x = shape.Width == WindowWidth.Wide ? 32f : 18f;
        if (WayBack is { } back)
        {
            return x + BackArrow + pen.Width(plugin.Fonts.Strong, Widgets.Fit(back.Words, 220 * ImGuiHelpers.GlobalScale));
        }

        foreach (var (at, name, count) in PagesShown())
        {
            x += PageWidth(pen, at == (Places.Behind(page) ?? page) ? plugin.Fonts.Strong : plugin.Fonts.Body, name, count) + PagesGap(shape);
        }

        return x - PagesGap(shape);
    }

    // The room between a page's name and its badge.
    private const float BadgeGap = 6;

    private static float PageWidth(Lettering pen, IFontHandle font, string name, string? count) =>
        pen.Width(font, name) + (count is null ? 0 : BadgeGap + pen.BadgeWidth(count));

    // The room the arrow takes in front of the way back.
    private const float BackArrow = 19;

    // The name of the list a plot's own page goes back to.
    private string BackToPlots => plotsWatching ? "Watched plots"
        : plugin.Store.Data.PlotFilter.Cycle == PlotCycle.This && PlotFilterText.Chips(plugin.Store.Data.PlotFilter, plotSearchText).Count == 0 ? AllPlotsWords
        : "All plots";

    /// <summary>
    /// Gets where the page goes back to, for the ones that stand behind another: a plot's own page behind the list of plots,
    /// Browse furnishings behind the project it adds to, and the Address Book and Everything you own behind the page they
    /// were opened from.
    /// </summary>
    private (string Words, string Mark, Action Go)? WayBack => page switch
    {
        MainTab.Plots when PlotOnItsOwn is not null => (BackToPlots, "plots.back", () => openPlot = null),
        MainTab.Browse when BrowseProject() is { } into => (into.Name, "browse.back", () => OpenProjectPage(into.Id)),
        _ when Places.OpensBehind(page) => BackToBefore(Places.Before(page, plugin.RecentPages)),
        _ => null,
    };

    private (string Words, string Mark, Action Go) BackToBefore(MainTab before) => (
        before switch
        {
            MainTab.Overview => Places.Name(MainPlace.HouseHunt),
            MainTab.Decorate when homePage.Home is { } home => HomeText.Name(home),
            MainTab.Decorate when homePage.Project is { } project => project.Name,
            MainTab.Decorate => Places.Name(MainPlace.Homes),
            MainTab.Gardens => "All gardens",
            _ => Places.Name(before),
        },
        "header.back",
        () => OpenPage(before));

    /// <summary>The way back, where the pages are on the others.</summary>
    private void DrawWayBack(Lettering pen, HeaderShape shape, Vector4 ink, (string Words, string Mark, Action Go) to)
    {
        var font = plugin.Fonts.Strong;
        var top = PagesTop(shape);
        var x = shape.Width == WindowWidth.Wide ? 32f : 18f;
        var words = pen.Fit(font, to.Words, 220);
        var width = BackArrow + pen.Width(font, words);
        ImGui.SetCursorScreenPos(pen.At(x - 4, top - 4));
        var back = ImGui.InvisibleButton("##way-back", new Vector2(width + 8, 29) * ImGuiHelpers.GlobalScale);
#if TEST_COMMANDS
        Qa.TestHook.Press(to.Mark, ref back);
#endif
        if (back)
        {
            to.Go();
        }

        pen.Icon(FontAwesomeIcon.ArrowLeft, x + 6, top + 10.6f, 12, ink);
        pen.Write(font, x + BackArrow, top, 20.3f, ink, words);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.GetWindowDrawList().AddRectFilled(pen.At(x + BackArrow, top + 22.3f), pen.At(x + width, top + 23.3f), ImGui.GetColorU32(ink));
        }
    }

    /// <summary>Gets a plot's address, and what it is.</summary>
    private HeaderWords PlotWords(PlotSpot plot)
    {
        var (size, price, live) = PlotAt(plot);
        var what = price > 0 ? $"{size}, {Gil.Short(price)}" : $"{size}";
        return new HeaderWords(AddressOf(plot, shortForm: false), live is null ? what : what + Buyers.MarkOf(live), what);
    }

    // "Goblet, W9 P12" for an address written in full.
    private static string BriefAddress(string address) => address.Replace("Ward ", "W", StringComparison.Ordinal).Replace(", Plot ", " P", StringComparison.Ordinal);

    private static float PagesGap(HeaderShape shape) => shape.Width == WindowWidth.Wide ? 22 : 16;

    private static float PagesTop(HeaderShape shape) => (shape.Width == WindowWidth.Wide, Theme.Display == DisplayOption.Minimal, shape.Roomy) switch
    {
        (true, true, _) => 54,
        (false, true, _) => 46,
        (true, _, true) => 62,
        (false, _, true) => 48,
        (true, _, _) => 51,
        _ => 41,
    };

    private IEnumerable<(MainTab Page, string Name, string? Count)> PagesShown() => Places.Pages(Places.Of(page)).Select(p =>
    {
        var count = p == MainTab.Plots ? openPlots ?? 0 : 0;
        return (p, Places.Name(p), count > 0 ? count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : null);
    });
}
