using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// Every home at once (Renomaly approved the Daylight mock-ups, 2026-12-23): the player's own homes, the ones shared with
/// them, the projects without a home, and the pages about furnishings and friends' addresses. A wide window shows each as a
/// card with its picture. A small one, or a player who wants more rows than pictures, has one line for each.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>How far a home's projects are, together.</summary>
    /// <param name="Words">Its project's name, or how many it has.</param>
    /// <param name="Placed">How many of the pieces are placed.</param>
    /// <param name="Needed">How many pieces the projects have.</param>
    private readonly record struct HomeDecor(string Words, int Placed, int Needed)
    {
        /// <summary>Gets the share that's placed, 0 to 1.</summary>
        public float Share => Needed == 0 ? 0 : (float)Placed / Needed;

        /// <summary>Gets the same in words, or nothing without a piece to place.</summary>
        public string Count => Needed == 0 ? string.Empty : $"{Figure(Placed)} of {Figure(Needed)}";
    }

    /// <summary>One of the pages under the homes, or something to start there.</summary>
    private readonly record struct HomeTile(string Name, string Brief, FontAwesomeIcon Icon, string? Count, Action Open);

    private void DrawYourHomes(DateTimeOffset now)
    {
        DrawProjectWindows();
        DrawImportNote((MainTab.Estates, default));
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X / scale;
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var full = Theme.Display == DisplayOption.Immersive;
        float y = SmallWindow ? -3 : full ? 5 : 1;
        y = DrawHouseholdChores(pen, y, width, now) + (SmallWindow ? 10 : full ? 20 : 15);
        if (!GoesOn("homes"))
        {
            return;
        }

        y = SmallWindow || Theme.Display == DisplayOption.Minimal ? DrawHomeLines(pen, y, width, now) : DrawHomeCards(pen, y, width, now);
        if (!GoesOn("projects"))
        {
            return;
        }

        y = DrawPaperProjects(pen, y + (SmallWindow ? 7 : full ? 20 : 15), width);
        if (!GoesOn("homes' tiles"))
        {
            return;
        }

        y = DrawHomeTiles(pen, y + (SmallWindow ? 12 : full ? 18 : 14), width);

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(width, y + 4) * scale);
        DrawNewProjectPopup(null);
        DrawImportLayoutPopup(null);
        DrawDeleteModal();
    }

    /// <summary>Gets how much of everything a home's projects ask for is placed.</summary>
    private HomeDecor DecorOf(Estate home)
    {
        var projects = ProjectsOf(home);
        var (placed, needed) = (0, 0);
        foreach (var project in projects)
        {
            var progress = ProgressOf(project);
            placed += PlacedIn(project);
            needed += progress.Needed;
        }

        return new HomeDecor(projects.Count switch { 0 => "No project yet", 1 => projects[0].Name, _ => $"{projects.Count} projects" }, placed, needed);
    }

    /// <summary>The name of a group, how many it has, and what can be started there. Returns where its rows begin.</summary>
    private float DrawHomesHead(Lettering pen, float x, float y, float width, string name, int count, params ReadOnlySpan<(string Words, string Mark, Action Do)> links)
    {
        var fonts = plugin.Fonts;
        var (font, line, under) = SmallWindow ? (fonts.Stat, 22.5f, 5f) : (fonts.Heading, 26.4f, 9f);
        var end = pen.Write(font, x, y, line, Theme.Pale, name);
        if (count > 0)
        {
            pen.Stand(fonts.Body, end + 10, y + pen.Foot(font, line), Theme.Muted, Figure(count));
        }

        var right = x + width;
        foreach (var (words, mark, act) in links)
        {
            right -= Widgets.LinkWidth(words) / ImGuiHelpers.GlobalScale;
            ImGui.SetCursorScreenPos(pen.At(right, y + ((line - 21) / 2)));
            var clicked = Widgets.LinkText(words);
            LightAct(mark);
#if TEST_COMMANDS
            Qa.TestHook.Press($"homes.{mark}", ref clicked);
#endif
            if (clicked)
            {
                act();
            }

            right -= 18;
        }

        return y + line + under;
    }

    /// <summary>The player's own homes, and how many.</summary>
    private float DrawYoursHead(Lettering pen, float y, float width) =>
        DrawHomesHead(pen, 0, y, width, "Your properties", plugin.Store.Estates.All.Count);

    /// <summary>Words where a group's rows would be. Returns where they end.</summary>
    private float DrawHomesNote(Lettering pen, float x, float y, float width, string text)
    {
        const float Line = 21;
        foreach (var line in pen.Wrap(plugin.Fonts.Body, text, Math.Min(width, 760)))
        {
            pen.Write(plugin.Fonts.Body, x, y, Line, Theme.Muted, line);
            y += Line;
        }

        return y + 4;
    }

    private const string NoHomes = "Log in on a character that owns a house, an apartment or a private chamber, and it shows up here. You can plan and shop without one.";

    /// <summary>A home's picture in small, as its own page has it: the player's own, or its district by day or by night.</summary>
    /// <param name="home">The home.</param>
    /// <param name="at">The picture's upper left corner on the screen.</param>
    /// <param name="size">Its size, at 100% UI scale.</param>
    /// <param name="corner">How round its corners are.</param>
    /// <param name="whole">Whether the lower corners are round too.</param>
    private void DrawSmallPicture(Estate home, Vector2 at, Vector2 size, float corner, bool whole, DateTimeOffset now)
    {
        var look = plugin.Configuration.LookOf(home.Look);
        var land = new Landscape(ImGui.GetWindowDrawList(), at, size.X, size.Y) { Corner = corner, Whole = whole };
        if (plugin.HomePictures.Shown(look) is { } own)
        {
            land.Photo(own, Theme.Of(Palette.For(home.District).Raised));
            return;
        }

        DrawHouse(land, home.District, EorzeaTime.IsNight(look.Light, now), size.Y, whole);
    }

    // A district's house on its sky, as large as a small picture has room for.
    private static void DrawHouse(Landscape land, ResidentialDistrict district, bool dark, float tall, bool whole)
    {
        var night = dark ? 1 : 0;
        land.Sky(Skies.For(district), Skies.HomeNight, night, land.AboveFoot);
        var (above, over) = whole ? (3, 2) : (10, 6);
        var picture = Picture.Home(district, night: false);
        land.Place(picture, Picture.Home(district, night: true), night, (tall - above) / (picture.Height - 60), 0, -400, -300, clouds: false, inset: -over);
    }

    /// <summary>What a home, a project or a tile does under the mouse and the keyboard. Returns whether it was clicked.</summary>
    /// <param name="key">Its id.</param>
    /// <param name="mark">What to call it for a test.</param>
    /// <param name="min">Its upper left corner on the screen.</param>
    /// <param name="max">Its lower right corner.</param>
    /// <param name="hovered">Whether the mouse is on it.</param>
    private static bool OpensPage(string key, string mark, Vector2 min, Vector2 max, float corner, out bool hovered)
    {
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton($"##homes-{key}", max - min);
#if TEST_COMMANDS
        Qa.TestHook.Press($"homes.{mark}", ref clicked);
#endif
        hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(min, max, corner);
        return clicked;
    }

    private void HomeMenuOnRightClick(Estate home)
    {
        using var menu = Widgets.ContextMenu($"##homes-menu-{home.Id}");
        if (menu)
        {
            DrawHomeRowMenu(home);
        }
    }

    /// <summary>The homes as cards, the shared ones beside the player's own when they fit in one row. Returns where they end.</summary>
    private float DrawHomeCards(Lettering pen, float y, float width, DateTimeOffset now)
    {
        const float Gap = 14, Least = 200, Line = 1;
        const string Others = "Shared with you";
        var (own, shared) = (plugin.Store.Estates.All, plugin.Store.Estates.Shared);
        var most = Math.Clamp((int)((width + Gap) / (Least + Gap)), 1, 6);
        var together = own.Count + shared.Count;
        if (own.Count > 0 && shared.Count > 0 && together <= most)
        {
            // One row, with a thin line between the two groups.
            var across = Math.Max(3, together);
            var wide = (width - ((across - 1) * Gap) - Line - Gap) / across;
            var second = (own.Count * (wide + Gap)) + Line + Gap;
            DrawYoursHead(pen, y, second - Gap - Line - Gap);
            var top = DrawHomesHead(pen, second, y, width - second, Others, shared.Count);
            var foot = top;
            for (var i = 0; i < together; i++)
            {
                var home = i < own.Count ? own[i] : shared[i - own.Count];
                foot = DrawHomeCard(pen, home, i < own.Count ? i * (wide + Gap) : second + ((i - own.Count) * (wide + Gap)), top, wide, now);
            }

            ImGui.GetWindowDrawList().AddRectFilled(pen.At(second - Gap - Line, top), pen.At(second - Gap, foot), ImGui.GetColorU32(Theme.Border));
            return foot;
        }

        y = DrawYoursHead(pen, y, width);
        y = own.Count == 0 ? DrawHomesNote(pen, 0, y, width, NoHomes) : Rows(own, y);
        if (shared.Count > 0)
        {
            y = DrawHomesHead(pen, 0, y + 18, width, Others, shared.Count);
            y = Rows(shared, y);
        }

        return y;

        // As many beside each other as fit. One or two homes don't grow over the whole row.
        float Rows(IReadOnlyList<Estate> homes, float top)
        {
            var across = Math.Min(most, Math.Max(3, homes.Count));
            var wide = (width - ((across - 1) * Gap)) / across;
            var foot = top;
            for (var i = 0; i < homes.Count; i++)
            {
                if (i > 0 && i % across == 0)
                {
                    top = foot + Gap;
                }

                foot = DrawHomeCard(pen, homes[i], i % across * (wide + Gap), top, wide, now);
            }

            return foot;
        }
    }

    /// <summary>A home: its picture, its name, how far its project is and when it's to be visited. Returns where it ends.</summary>
    private float DrawHomeCard(Lettering pen, Estate home, float x, float y, float width, DateTimeOffset now)
    {
        const float Corner = 14, Inset = 14, NoteLine = 18.9f;
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var fonts = plugin.Fonts;
        var colours = plugin.Configuration.ColoursFollowHome ? Palette.For(home.District) : Palette.Mist;
        var picture = Theme.Display == DisplayOption.Immersive ? Math.Clamp(mainWindow.Y - 640, 116, 176) : 84;

        // Every card has room for a line about a garden once one of the homes has one.
        var words = 126 + (Features.Gardening && GardensNow().Homes.Count > 0 ? NoteLine : 0);
        var (min, max) = (pen.At(x, y), pen.At(x + width, y + picture + words));
        var clicked = OpensPage($"home-{home.Id}", HomeText.Name(home), min, max, Corner * scale, out var hovered);
        HomeMenuOnRightClick(home);
        if (Lantern.Any)
        {
            Lantern.Spot(HomeKey(home.Id), min, max);
        }

        draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Of(colours.Panel)), Corner * scale);
        DrawSmallPicture(home, min, new Vector2(width, picture), Corner, whole: false, now);

        var (quiet, room) = (Theme.Of(colours.Quiet), width - (2 * Inset));
        var top = y + picture + 10;
        var left = x + Inset;
        var (name, where) = HomeText.Card(home, HouseSize(home));
        pen.Write(fonts.Stat, left, top, 22.5f, Theme.Of(colours.Pale), pen.Fit(fonts.Stat, HomeText.Shorter(home, name), room));
        pen.Write(fonts.Note, left, top + 22.5f, 18.9f, quiet, pen.Fit(fonts.Note, where, room));

        var decor = DecorOf(home);
        top += 22.5f + 18.9f + 11;
        if (decor.Needed > 0)
        {
            DrawMeter(pen, left, top, room, 7, decor.Share, Theme.Of(colours.Page), Theme.Good);
        }

        // Without anything to place the words move up to where the bar would be.
        top += decor.Needed > 0 ? 13 : 4;
        var end = left + room;
        if (decor.Count is { Length: > 0 } count)
        {
            end = pen.Right(fonts.Note, end, top, 18.9f, quiet, count) - 8;
        }

        pen.Write(fonts.Note, left, top, 18.9f, decor.Needed > 0 ? Theme.Text : quiet, pen.Fit(fonts.Note, decor.Words, end - left));
        DrawVisitNote(pen, left, top + NoteLine, room, HomeText.Visit(plugin.Store.Estates.Status(home, now), now, TimeZoneInfo.Local), quiet);
        if (GardenOf(home, now) is { } garden)
        {
            DrawGardenNote(pen, left, top + (2 * NoteLine), room, garden, quiet);
        }

        if (hovered)
        {
            draw.AddRect(min, max, ImGui.GetColorU32(Theme.Plain), Corner * scale, ImDrawFlags.None, 2 * scale);
        }

        if (clicked)
        {
            OpenHome(home.Id);
        }

        return y + picture + words;
    }

    /// <summary>How far something is, as a bar with round ends.</summary>
    private static void DrawMeter(Lettering pen, float x, float y, float width, float tall, float share, Vector4 track, Vector4 fill)
    {
        var draw = ImGui.GetWindowDrawList();
        var round = tall / 2 * ImGuiHelpers.GlobalScale;
        draw.AddRectFilled(pen.At(x, y), pen.At(x + width, y + tall), ImGui.GetColorU32(track), round);
        if (share > 0)
        {
            draw.AddRectFilled(pen.At(x, y), pen.At(x + Math.Max(tall, width * Math.Min(1, share)), y + tall), ImGui.GetColorU32(fill), round);
        }
    }

    // When a home is to be visited, in orange after a clock when that's soon.
    private void DrawVisitNote(Lettering pen, float x, float y, float room, VisitText visit, Vector4 ink)
    {
        const float Line = 18.9f, Clock = 11;
        var note = plugin.Fonts.Note;
        if (visit.Soon)
        {
            pen.Icon(FontAwesomeIcon.Clock, x + (Clock / 2), y + (Line / 2) + 0.5f, Clock, Theme.Attention);
            (x, room) = (x + Clock + 6, room - Clock - 6);
        }

        pen.Write(note, x, y, Line, visit.Soon ? Theme.Attention : ink, pen.Fit(note, visit.Short, room));
    }

    /// <summary>The homes with one line for each. Returns where they end.</summary>
    private float DrawHomeLines(Lettering pen, float y, float width, DateTimeOffset now)
    {
        var (own, shared) = (plugin.Store.Estates.All, plugin.Store.Estates.Shared);
        y = DrawYoursHead(pen, y, width);
        if (own.Count == 0)
        {
            y = DrawHomesNote(pen, 0, y, width, NoHomes);
        }

        for (var i = 0; i < own.Count; i++)
        {
            y = SmallWindow ? DrawSmallHomeLine(pen, own[i], y, width, i > 0, now) : DrawHomeLine(pen, own[i], y, width, now);
        }

        if (shared.Count > 0)
        {
            y = DrawHomesHead(pen, 0, y + (SmallWindow ? 6 : 14), width, "Shared with you", shared.Count);
            for (var i = 0; i < shared.Count; i++)
            {
                y = SmallWindow ? DrawSmallHomeLine(pen, shared[i], y, width, i > 0, now) : DrawHomeLine(pen, shared[i], y, width, now);
            }
        }

        return y;
    }

    /// <summary>A home in a small window: its picture, its name with where it is or its visit, and how far its project is.</summary>
    private float DrawSmallHomeLine(Lettering pen, Estate home, float y, float width, bool ruled, DateTimeOffset now)
    {
        const float Progress = 138, Count = 70;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (tall, two) = Theme.Display switch { DisplayOption.Immersive => (50f, true), DisplayOption.Compact => (46f, true), _ => (32f, false) };
        var (min, max) = (pen.At(0, y), pen.At(width, y + tall));
        var clicked = OpensPage($"home-{home.Id}", HomeText.Name(home), min, max, 10 * scale, out var hovered);
        HomeMenuOnRightClick(home);
        if (Lantern.Any)
        {
            Lantern.Spot(HomeKey(home.Id), min, max);
        }

        if (hovered)
        {
            Widgets.LightRow(min, max);
        }
        else if (ruled)
        {
            Widgets.Rule(min, width * scale);
        }

        float x;
        if (two)
        {
            var picture = new Vector2(80, tall - 12);
            DrawSmallPicture(home, pen.At(0, y + 6), picture, 9, whole: true, now);
            x = picture.X + 12;
        }
        else
        {
            Widgets.Disc(home.District, pen.At(0, y + ((tall - 24) / 2)), 24 * scale);
            x = 36;
        }

        var decor = DecorOf(home);
        var end = width - Progress;
        if (decor.Needed > 0)
        {
            var from = pen.Right(fonts.Note, width, y, tall, Theme.Muted, decor.Count);
            DrawMeter(pen, end, y + (tall / 2) - 3, Math.Min(Progress - Count - 9, from - end - 9), 6, decor.Share, Theme.Surface, Theme.Good);
        }
        else
        {
            end = pen.Right(fonts.Note, width, y, tall, Theme.Muted, decor.Words);
        }

        var visit = HomeText.Visit(plugin.Store.Estates.Status(home, now), now, TimeZoneInfo.Local);
        var card = HomeText.Card(home, HouseSize(home));
        var (words, ink) = visit.Soon ? (visit.Short, Theme.Attention) : (card.About, Theme.Muted);
        var room = end - x - 12;
        var name = pen.Fit(fonts.Strong, HomeText.Shorter(home, card.Name), room);

        // A garden that needs the player says so after where the home is, or in its place.
        var garden = GardenOf(home, now) is { Line.Text.Tone: not Tone.Plain } needs ? needs : null;
        var wide = garden is null ? 0 : pen.Width(fonts.Note, garden.Line.Text.Brief) + 17;
        if (two)
        {
            var top = y + ((tall - 21 - 18.9f) / 2);
            pen.Write(fonts.Strong, x, top, 21, Theme.Text, name);
            var after = x;
            if (garden is null || visit.Soon || pen.Width(fonts.Note, words) + 12 + wide <= room)
            {
                after = pen.Write(fonts.Note, x, top + 21, 18.9f, ink, pen.Fit(fonts.Note, words, room)) + 12;
            }

            if (garden is not null && after + wide <= x + room)
            {
                DrawGardenNote(pen, after, top + 21, x + room - after, garden, Theme.Muted, brief: true);
            }
        }
        else
        {
            var after = pen.Write(fonts.Strong, x, y, tall, Theme.Text, name) + 9;
            if (garden is not null && !visit.Soon && after + wide <= end - 12)
            {
                DrawGardenNote(pen, after, y + ((tall - 18.9f) / 2), end - 12 - after, garden, Theme.Muted, brief: true);
            }
            else if (end - 12 - after >= 60 || pen.Width(fonts.Note, words) <= end - 12 - after)
            {
                pen.Write(fonts.Note, after, y, tall, ink, pen.Fit(fonts.Note, words, end - 12 - after));
            }
        }

        if (clicked)
        {
            OpenHome(home.Id);
        }

        return y + tall;
    }

    /// <summary>A home in a wide window without pictures: everything about it on one line.</summary>
    private float DrawHomeLine(Lettering pen, Estate home, float y, float width, DateTimeOffset now)
    {
        const float Tall = 36, Disc = 24, Gap = 14;
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var (min, max) = (pen.At(0, y), pen.At(width, y + Tall));
        using var shape = new Widgets.Buttons(tall: 28);
        var trip = Trip.For(home);
        var travel = Widgets.TravelButtonWidth(TravelIcon) / scale;

        // The row ends where its button starts, so each gets its own clicks.
        var clicked = OpensPage($"home-{home.Id}", HomeText.Name(home), min, trip is null ? max : pen.At(width - travel - 8, y + Tall), 10 * scale, out var hovered);
        HomeMenuOnRightClick(home);
        if (Lantern.Any)
        {
            Lantern.Spot(HomeKey(home.Id), min, max);
        }

        if (hovered)
        {
            Widgets.LightRow(min, max);
        }
        else
        {
            Widgets.Rule(min, width * scale);
        }

        Widgets.Disc(home.District, pen.At(1, y + ((Tall - Disc) / 2)), Disc * scale);

        // From the right: the way there, the visit, how far the project is and its name. A narrower window leaves out the
        // project's name first, then the address.
        var (withProject, withAddress) = (width >= 1000, width >= 800);
        var end = width - Math.Max(92, travel);
        if (trip is not null)
        {
            ImGui.SetCursorScreenPos(pen.At(width - travel, y + ((Tall - 28) / 2)));
            DrawTravel(trip.Place, $"##homes-travel-{home.Id}", TravelLook.Plain);
        }

        var visit = HomeText.Visit(plugin.Store.Estates.Status(home, now), now, TimeZoneInfo.Local);
        end -= Gap + 150;
        DrawVisitNote(pen, end, y + ((Tall - 18.9f) / 2), 150, visit, Theme.Muted);

        var decor = DecorOf(home);
        end -= Gap + 168;
        if (decor.Needed > 0)
        {
            DrawMeter(pen, end, y + (Tall / 2) - 3, 96, 6, decor.Share, Theme.Surface, Theme.Good);
            pen.Right(fonts.Note, end + 168, y, Tall, Theme.Muted, decor.Count);
        }
        else if (!withProject)
        {
            pen.Write(fonts.Note, end, y, Tall, Theme.Muted, decor.Words);
        }

        if (withProject)
        {
            end -= Gap + 190;
            pen.Write(fonts.Body, end, y, Tall, decor.Needed > 0 ? Theme.Text : Theme.Muted, pen.Fit(fonts.Body, decor.Words, 190));
        }

        end -= Gap;
        var x = 26 + Gap;
        var named = withAddress ? 150 : end - x;
        pen.Write(fonts.Strong, x, y, Tall, Theme.Text, pen.Fit(fonts.Strong, HomeText.Shorter(home, HomeText.Card(home, HouseSize(home)).Name), named));
        if (withAddress)
        {
            var from = x + named + Gap;
            var about = home.Nickname is { Length: > 0 } ? HomeText.Address(home) : HomeText.About(home, HouseSize(home), NameOf);
            var room = end - from;
            if (GardenOf(home, now) is { Line.Text.Tone: not Tone.Plain } garden && pen.Width(fonts.Note, garden.Line.Text.Brief) + 17 is var wide && wide <= room)
            {
                DrawGardenNote(pen, end - wide, y + ((Tall - 18.9f) / 2), wide, garden, Theme.Muted, brief: true);
                room -= wide + Gap;
            }

            pen.Write(fonts.Body, from, y, Tall, Theme.Muted, pen.FitParts(fonts.Body, about, room));
        }

        if (clicked)
        {
            OpenHome(home.Id);
        }

        return y + Tall;
    }

    /// <summary>The projects without a home, on paper, and the furnishings that are in none. Returns where they end.</summary>
    private float DrawPaperProjects(Lettering pen, float y, float width)
    {
        var projects = LooseProjects();
        List<DecorProject?> all = [.. projects];
        if (HasWishes())
        {
            all.Add(null);
        }

        // The tile for a layout is only there in a wide window.
        (string, string, Action) made = ("New project", "new-project", () =>
        {
            newProjectName = string.Empty;
            ImGui.OpenPopup(NewProjectMenu);
        });
        (string, string, Action) import = ("Import a layout", "import-layout", AskForLayout);
        y = SmallWindow || Theme.Display == DisplayOption.Minimal
            ? DrawHomesHead(pen, 0, y, width, "Projects", projects.Count, made, import)
            : DrawHomesHead(pen, 0, y, width, "Projects", projects.Count, made);
        if (all.Count == 0)
        {
            return DrawHomesNote(pen, 0, y, width, "A project lists the furnishings you want, says where the ones you own are, and gets the rest. It can wait here until you have a home for it.");
        }

        var cards = !SmallWindow && Theme.Display != DisplayOption.Minimal;
        var full = Theme.Display == DisplayOption.Immersive;
        var gap = cards ? 14f : SmallWindow ? 6f : 12f;
        var tall = cards ? full ? 128f : 112f : SmallWindow && Theme.Display != DisplayOption.Minimal ? 42f : 32f;
        var across = !SmallWindow && width >= 760 ? 2 : 1;
        var wide = (width - ((across - 1) * gap)) / across;
        for (var i = 0; i < all.Count; i++)
        {
            var at = new Vector2(i % across * (wide + gap), y + (i / across * (tall + gap)));
            DrawPaperProject(pen, all[i], at, new Vector2(wide, tall), cards);
        }

        var rows = (all.Count + across - 1) / across;
        return y + (rows * tall) + ((rows - 1) * gap);
    }

    /// <summary>A project on paper: as a card with a drawing, or as a strip with its name.</summary>
    private void DrawPaperProject(Lettering pen, DecorProject? project, Vector2 at, Vector2 size, bool card)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var fonts = plugin.Fonts;
        var paper = Palette.Project;
        var ink = Theme.Of(paper.Panel);
        var progress = ProgressOf(project);
        var name = project?.Name ?? "Unsorted wishlist";
        var about = project is null ? $"{ProjectText.Pieces(progress.Needed)} in no project" : ProjectText.About(project, progress);
        var owned = $"{ProjectText.Percent(progress)} owned";
        var corner = (card ? 14 : 10) * scale;
        var (min, max) = (pen.At(at.X, at.Y), pen.At(at.X + size.X, at.Y + size.Y));
        var clicked = OpensPage($"project-{project?.Id ?? UnsortedProject}", name, min, max, corner, out var hovered);
        if (project is not null)
        {
            using var menu = Widgets.ContextMenu($"##homes-menu-{project.Id}");
            if (menu && ImGui.Selectable("Delete project"))
            {
                deletePending = project.Id;
            }
        }

        draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Of(paper.Pale)), corner);
        if (hovered)
        {
            draw.AddRect(min, max, ImGui.GetColorU32(Theme.Plain), corner, ImDrawFlags.None, 2 * scale);
        }

        if (clicked)
        {
            OpenProjectPage(project?.Id ?? UnsortedProject);
        }

        var end = at.X + size.X - (card ? 20 : 12);
        if (!card)
        {
            pen.Icon(project is null ? FontAwesomeIcon.Heart : FontAwesomeIcon.DraftingCompass, at.X + 20, at.Y + (size.Y / 2), 15, ink);
            var from = progress.Needed > 0 ? pen.Right(fonts.NoteStrong, end, at.Y, size.Y, ink, owned) : end;
            var after = pen.Write(fonts.Strong, at.X + 40, at.Y, size.Y, ink, pen.Fit(fonts.Strong, name, from - at.X - 52)) + 12;
            var holds = project is not null && ProjectText.For(project.MadeFor) is { Length: > 0 } made ? made : LowerFirst(about);
            if (pen.Width(fonts.Note, holds) <= from - 12 - after)
            {
                pen.Write(fonts.Note, after, at.Y, size.Y, ink, holds);
            }

            return;
        }

        // The drawing only stands for a home's inside. A yard and loose wishes have their icon there.
        var plan = size.Y >= 120 ? 158f : 136f;
        var high = plan * PaperPlan.Height / PaperPlan.Width;
        var corner2 = pen.At(at.X + 14, at.Y + ((size.Y - high) / 2));
        if (project is null || project.Side == LayoutSide.Exterior)
        {
            pen.Icon(project is null ? FontAwesomeIcon.Heart : FontAwesomeIcon.DraftingCompass, at.X + 14 + (plan / 2), at.Y + (size.Y / 2), 44, Theme.Of(paper.Middle));
        }
        else
        {
            PaperPlan.Draw(draw, corner2, plan / PaperPlan.Width * scale, project.MadeFor, progress.Fraction);
        }

        var x = at.X + 14 + plan + 20;
        var room = end - x;
        var y = at.Y + ((size.Y - (progress.Needed > 0 ? 84.3f : 41.4f)) / 2);
        pen.Write(fonts.Stat, x, y, 22.5f, ink, pen.Fit(fonts.Stat, name, room));
        pen.Write(fonts.Note, x, y + 22.5f, 18.9f, ink, pen.FitParts(fonts.Note, about, room));
        if (progress.Needed > 0)
        {
            DrawMeter(pen, x, y + 52.4f, room, 7, (float)progress.Fraction, Theme.Of(PaperTrack), ink);
            pen.Write(fonts.NoteStrong, x, y + 65.4f, 18.9f, ink, owned);
        }
    }

    // The rest of a bar on paper.
    private static readonly Rgb PaperTrack = Rgb.Parse("#D2BF98");

    /// <summary>What else is under Homes: every furnishing, a layout to import, what the player owns and the addresses.</summary>
    private float DrawHomeTiles(Lettering pen, float y, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var fonts = plugin.Fonts;
        var small = SmallWindow;
        List<HomeTile> tiles =
        [
            new("Browse furnishings", "Browse", FontAwesomeIcon.Couch, null, () => OpenPage(MainTab.Browse)),
            new("Everything you own", "All you own", FontAwesomeIcon.BoxOpen, CurrentStock().Pieces is > 0 and var pieces ? Figure(pieces) : null, () => OpenPage(MainTab.Owned)),
            new("Address Book", "Addresses", FontAwesomeIcon.AddressBook, SavedHouses.Count > 0 ? Figure(SavedHouses.Count) : null, () => OpenPage(MainTab.AddressBook)),
        ];
        if (!small && Theme.Display != DisplayOption.Minimal)
        {
            tiles.Insert(1, new HomeTile("Import a layout", "Import a layout", FontAwesomeIcon.DraftingCompass, null, AskForLayout));
        }

        var (tall, gap) = small ? (46f, 10f) : (58f, Theme.Display == DisplayOption.Minimal ? 12f : 14f);
        var across = small || width >= 900 ? tiles.Count : tiles.Count == 4 ? 2 : 3;
        var wide = (width - ((across - 1) * gap)) / across;
        var (middle, words) = wide < 150 ? (20f, 36f) : small ? (24f, 46f) : (31f, 62f);
        for (var i = 0; i < tiles.Count; i++)
        {
            var tile = tiles[i];
            var (x, top) = (i % across * (wide + gap), y + (i / across * (tall + gap)));
            var (min, max) = (pen.At(x, top), pen.At(x + wide, top + tall));
            var clicked = OpensPage($"tile-{tile.Name}", tile.Name, min, max, 14 * scale, out var hovered);
            if (tile.Icon == FontAwesomeIcon.DraftingCompass)
            {
                LightAct("import-layout", min, max);
            }

            draw.AddRectFilled(min, max, ImGui.GetColorU32(hovered ? Theme.Surface2 : Theme.Surface), 14 * scale);
            pen.Icon(tile.Icon, x + middle, top + (tall / 2), small ? 17 : 21, Theme.Pale);
            var end = x + wide - 14;
            if (!small && tile.Count is { } count)
            {
                end = pen.Right(fonts.Body, end, top, tall, Theme.Muted, count) - 8;
            }

            var name = pen.Width(fonts.Strong, tile.Name) <= end - x - words ? tile.Name : tile.Brief;
            pen.Write(fonts.Strong, x + words, top, tall, Theme.Text, pen.Fit(fonts.Strong, name, end - x - words + (small ? 8 : 0)));
            if (clicked)
            {
                tile.Open();
            }
        }

        var rows = (tiles.Count + across - 1) / across;
        return y + (rows * tall) + ((rows - 1) * gap);
    }
}
