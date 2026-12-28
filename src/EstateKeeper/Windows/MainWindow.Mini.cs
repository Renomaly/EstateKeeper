using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// What the mini window shows: House Hunt, Homes and Shopping, each with only what's next there (Renomaly approved the
/// mock-up, 2026-12-24). Its lines are worked out once a second, a place at a time and only while the place is open, because
/// the window stays up while the player plays. Shopping's lines are in MainWindow.MiniShopping.cs.
/// </summary>
internal sealed partial class MainWindow
{
    private static readonly Vector2 MiniPicture = new(42, 28);

    private const float MiniPad = 14;
    private const float MiniEnd = MiniWindow.Wide - MiniPad;
    private const float MiniHead = 36;
    private const float MiniRow = 44;
    private const float MiniButton = 28;
    private const float MiniWords = MiniPad + 42 + 9;

    // Under the lines of a place, and under everything.
    private const float MiniUnder = 6;
    private const float MiniFoot = 4;

    // After this long without the window its lines are too old to show until new ones are there.
    private const long MiniForgetMs = 3_000;

    /// <summary>A line in the mini window.</summary>
    /// <param name="Tall">Its height, at 100% UI scale.</param>
    /// <param name="Draw">Draws it at a height, and does what a click on it does.</param>
    private readonly record struct MiniLine(float Tall, Action<Lettering, float> Draw);

    // Each place's lines, or null until they're worked out.
    // A garden's line stands under its home there.
    private static readonly MainPlace[] MiniPlaces = [MainPlace.HouseHunt, MainPlace.Homes, MainPlace.Shopping];

    private readonly IReadOnlyList<MiniLine>?[] miniLines = new IReadOnlyList<MiniLine>?[Places.All.Count];

    // When the lines were last asked for, and whether every open place has had some since the window came up.
    private (int Frame, long At) miniAsked = (-1, long.MinValue);
    private bool miniReady;

    // When the board was worked out that House Hunt's lines are from, and when Homes' lines are due again.
    private long miniHuntFrom = long.MinValue;
    private long miniHomesAt = long.MinValue;

    // Whether the yellow button is drawn: the first thing to do has it, as on the pages.
    private bool miniLed;

    // Where the mini window is, for the floor plan that opens beside it.
    private (Vector2 At, Vector2 Size) miniBounds;

    /// <summary>Gets how tall everything under the mini window's header is, at 100% UI scale.</summary>
    internal float MiniTall => MiniPlaces.Sum(p => MiniHead + (MiniLinesOf(p) is { } lines ? lines.Sum(l => l.Tall) + MiniUnder : 0)) + MiniFoot;

    /// <summary>
    /// Works out what the mini window shows, for as long as it wants to show. It's one place a frame, so no frame has to wait
    /// for all of them.
    /// </summary>
    /// <returns>Whether every open place has its lines.</returns>
    internal bool PrepareMini()
    {
        var (frame, ticks) = (ImGui.GetFrameCount(), Environment.TickCount64);
        if (frame == miniAsked.Frame)
        {
            return miniReady;
        }

        if (ticks - miniAsked.At > MiniForgetMs)
        {
            Array.Clear(miniLines);
            miniReady = false;
        }

        miniAsked = (frame, ticks);
        var now = DateTimeOffset.UtcNow;
        var state = plugin.Store.Clock.StateAt(now);
        var notes = placeNotesAt;
        RefreshPlaceNotes(state, now);
        if (placeNotesAt == notes)
        {
            foreach (var place in MiniPlaces)
            {
                if (MiniFolded(place))
                {
                    // It starts afresh when it's opened.
                    miniLines[(int)place] = null;
                }
                else if (miniLines[(int)place] is null || MiniIsDue(place, ticks))
                {
                    miniLines[(int)place] = place switch
                    {
                        MainPlace.HouseHunt => MiniHunt(state, now, ticks),
                        MainPlace.Homes => MiniHomes(now, ticks),
                        _ => MiniShopping(ticks),
                    };
                    break;
                }
            }
        }

        miniReady |= Array.TrueForAll(MiniPlaces, p => MiniFolded(p) || miniLines[(int)p] is not null);
        return miniReady;
    }

    private bool MiniIsDue(MainPlace place, long ticks) => place switch
    {
        MainPlace.HouseHunt => huntAt != miniHuntFrom || ticks >= huntAt + HuntRefreshMs,
        MainPlace.Homes => ticks >= miniHomesAt,
        _ => MiniShoppingIsDue(ticks),
    };

    private bool MiniFolded(MainPlace place) => plugin.Configuration.MiniFolded.Contains(place);

    private IReadOnlyList<MiniLine>? MiniLinesOf(MainPlace place) => MiniFolded(place) ? null : miniLines[(int)place];

    /// <summary>Draws the three places at the cursor.</summary>
    /// <param name="window">Where the mini window is, and its size.</param>
    internal void DrawMini((Vector2 At, Vector2 Size) window)
    {
        popupAtFrameStart = Question.AnyOpen || ImGui.IsPopupOpen(string.Empty, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);

        // A run under way has the yellow button itself.
        (miniBounds, miniLed, pageAsked) = (window, plugin.ShoppingBusy && !MiniFolded(MainPlace.Shopping), false);
        var start = ImGui.GetCursorScreenPos();
        var pen = new Lettering(ImGui.GetWindowDrawList(), start);
        var y = 0f;
        foreach (var place in MiniPlaces)
        {
            using var id = ImRaii.PushId((int)place);
            DrawMiniHead(pen, y, place);
            y += MiniHead;
            if (MiniLinesOf(place) is not { } lines)
            {
                continue;
            }

            foreach (var line in lines)
            {
                line.Draw(pen, y);
                y += line.Tall;
            }

            y += MiniUnder;
        }

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new Vector2(MiniWindow.Wide, y + MiniFoot) * ImGuiHelpers.GlobalScale);
        if (pageAsked || IsOpen)
        {
            // Something in it opened a page. This window steps aside for it.
            plugin.ShowMainWindow();
        }
    }

    /// <summary>A place's name with its note. A click on it folds the place away or opens it.</summary>
    private void DrawMiniHead(Lettering pen, float y, MainPlace place)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var folded = plugin.Configuration.MiniFolded;
        var open = !folded.Contains(place);
        var note = placeNotes[(int)place];
        if (place != MiniPlaces[0])
        {
            Widgets.Rule(pen.At(0, y), MiniWindow.Wide * scale);
        }

        ImGui.SetCursorScreenPos(pen.At(0, y));
        var clicked = ImGui.InvisibleButton("##head", new Vector2(MiniWindow.Wide, MiniHead) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"mini.place.{Places.Name(place)}", ref clicked, string.Join(", ", new[] { open ? "open" : "folded", note?.Text }.OfType<string>()));
#endif
        var hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(pen.At(4, y + 4), pen.At(MiniWindow.Wide - 4, y + MiniHead - 4), 9 * scale);
        if (clicked)
        {
            if (open)
            {
                folded.Add(place);
            }
            else
            {
                folded.RemoveAll(p => p == place);
            }

            plugin.SaveConfigurationSoon();
        }

        var foot = y + pen.Foot(fonts.Lead, MiniHead);
        new Lettering(ImGui.GetWindowDrawList(), pen.At(MiniPad, 0)).Arrow(open, foot, hovered ? Theme.Pale : Theme.Middle);
        pen.Stand(fonts.Lead, MiniPad + 19, foot, Theme.Pale, Places.Name(place));
        if (note is not null)
        {
            var from = MiniEnd - NoteWidth(pen, note.Text, note.Tone);
            DrawNote(pen, from, y + (MiniHead / 2), note.Text, note.Tone, Theme.Text);
            if (hovered && OnRow(pen.At(from, y), pen.At(MiniEnd, y + MiniHead)))
            {
                Widgets.Tooltip(note.Tip);
            }
        }
    }

    /// <summary>The characters in this lottery, and those with something left to do from an earlier one.</summary>
    private IReadOnlyList<MiniLine> MiniHunt(LotteryState state, DateTimeOffset now, long ticks)
    {
        if (ticks >= huntAt + HuntRefreshMs)
        {
            WorkOutHunt(state, now);
        }

        miniHuntFrom = huntAt;
        var cells = huntCells.Concat(huntEarlier).Where(c => c.Row is not null).ToList();
        if (cells.Count == 0)
        {
            var words = state.Phase != LotteryPhase.Entry ? "Nobody entered this time"
                : plugin.Store.Data.Budgets.Exists(g => g is { IsHouse: true, IsActive: true }) ? "Nobody enters yet"
                : "No goal set yet";
            return [MiniLink(words, "hunt", () => OpenPage(MainTab.Overview), quiet: true)];
        }

        var (shown, more) = MiniPicks.Few(cells, c => MiniPicks.Asks(c.Row!.Step));
        List<MiniLine> lines =
        [
            .. shown.Select(c =>
            {
                var deed = HuntDeedsOf(c, two: false, tight: true).FirstOrDefault();
                return new MiniLine(MiniRow, (pen, y) => DrawMiniHunter(pen, y, c, deed, state));
            }),
        ];
        if (more > 0)
        {
            lines.Add(MiniLink($"{more} more characters", "characters", () => OpenPage(MainTab.Overview)));
        }

        return lines;
    }

    /// <summary>A character: who and how they stand, their plot, the chance while entries are open, and the next thing to do.</summary>
    private void DrawMiniHunter(Lettering pen, float y, HuntCell cell, HuntDeed deed, LotteryState state)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var row = cell.Row!;
        var middle = y + (MiniRow / 2);
        var (from, to) = (pen.At(MiniPad, y), pen.At(MiniEnd, y + MiniRow));
        using var id = ImRaii.PushId(HuntKey(cell));
        var hovered = HuntHovered(from, to);
        if (hovered)
        {
            Widgets.LightRow(from, to);
        }

        if (row.Plot is { } spot)
        {
            DrawRowPicture(spot.District, pen.At(MiniPad, middle - (MiniPicture.Y / 2)), MiniPicture);
        }
        else
        {
            var empty = pen.At(MiniPad, middle - (MiniPicture.Y / 2));
            ImGui.GetWindowDrawList().AddRectFilled(empty, empty + (MiniPicture * scale), ImGui.GetColorU32(Theme.Surface2), 7 * scale);
        }

        // Outside the entry days there's no chance to speak of any more. A button with words takes its room, and so does how
        // they stand when both don't fit.
        var end = DrawMiniDeed(pen, middle, deed, row.First) - 10;
        var status = HuntWords.Status(row);
        if (row.Step is HuntStep.NoPlot or HuntStep.ToEnter or HuntStep.Entered && deed.Kind is not (HuntDeedKind.Use or HuntDeedKind.Button)
            && huntReads.GetValueOrDefault(row.CharacterId) is { Chance: not null } read
            && MiniWords + pen.Width(fonts.Strong, row.First) + 7 + pen.Width(fonts.Note, status.Brief) + 10 + HuntChanceWidth(pen, fonts.Stat, read) <= end)
        {
            end = DrawHuntChance(pen, fonts.Stat, end, y, MiniRow, read, HuntAlign.Right) - 10;
        }

        var top = middle - 20;
        var next = pen.Write(fonts.Strong, MiniWords, top, 21, Theme.Text, pen.Fit(fonts.Strong, row.First, end - MiniWords)) + 7;
        if (end - next >= 24)
        {
            next = pen.Write(fonts.Note, next, top + 1.5f, 18.9f, Theme.Quiet(status.Tone), pen.Fit(fonts.Note, status.Ways, end - next));
        }

        var onAddress = false;
        if (row.Plot is { } plot)
        {
            onAddress = DrawHuntAddress(plot, pen, fonts.Note, MiniWords, top + 21, 18.9f, end, out _, shortForm: true);
        }
        else
        {
            pen.Write(fonts.Note, MiniWords, top + 21, 18.9f, Theme.Muted, pen.Fit(fonts.Note, HuntWords.NoPlot(row, cell.Group.Goal is not null), end - MiniWords));
        }

        // By when, and anything else there's no room for.
        if (hovered && HuntWords.ToDo(row, TimeZoneInfo.Local) is { Length: > 0 } about && OnRow(pen.At(MiniWords, top), pen.At(next, top + 21)))
        {
            Widgets.Tooltip(WithGil(about));
        }

        HuntClicks(cell, hovered && !onAddress, state);
    }

    /// <summary>What's next for a character, at the row's right end. Returns where it starts.</summary>
    private float DrawMiniDeed(Lettering pen, float middle, HuntDeed deed, string who)
    {
        var scale = ImGuiHelpers.GlobalScale;
        switch (deed.Kind)
        {
            case HuntDeedKind.Travel when deed.Place is { } place:
                DrawMiniTravel(pen, middle, place, deed.Tip ?? PlotTip, who);
                return MiniEnd - MiniButton;
            case HuntDeedKind.Done:
                pen.Icon(FontAwesomeIcon.CheckCircle, MiniEnd - (MiniButton / 2), middle, 16, Theme.Of(deed.Tone));
                return MiniEnd - MiniButton;
            case HuntDeedKind.Words:
                // Whom to log in as stands beside it.
                return DrawMiniLogIn(pen, middle, deed.Tip);
            case HuntDeedKind.Use or HuntDeedKind.Button when deed.Text is { Length: > 0 }:
                using (var shape = new Widgets.Buttons(MiniButton))
                {
                    var words = deed.Brief ?? deed.Text;
                    var left = MiniEnd - (Widgets.ButtonWidth(words) / scale);
                    ImGui.SetCursorScreenPos(pen.At(left, middle - (MiniButton / 2)));
                    bool clicked;
                    using (Theme.OnButton(deed.Kind == HuntDeedKind.Use))
                    {
                        clicked = Widgets.Button($"{words}##{deed.Id}");
                    }

#if TEST_COMMANDS
                    Qa.TestHook.Press($"mini.{deed.Id}.{who}", ref clicked);
#endif
                    if (clicked)
                    {
                        deed.Do?.Invoke();
                    }

                    if (deed.Tip is { } tip && ImGui.IsItemHovered())
                    {
                        Widgets.Tooltip(tip);
                    }

                    return left;
                }

            default:
                return MiniEnd + 10;
        }
    }

    // Another character has to do it.
    private float DrawMiniLogIn(Lettering pen, float middle, string? tip)
    {
        const string LogIn = "Log in";
        var left = MiniEnd - pen.Width(plugin.Fonts.Note, LogIn);
        pen.Write(plugin.Fonts.Note, left, middle - 9.5f, 18.9f, Theme.Muted, LogIn);
        if (tip is not null && HuntHovered(pen.At(left, middle - (MiniButton / 2)), pen.At(MiniEnd, middle + (MiniButton / 2))))
        {
            Widgets.Tooltip(tip);
        }

        return left;
    }

    /// <summary>The Travel button at a row's right end. Only the first is yellow, as on the pages.</summary>
    private void DrawMiniTravel(Lettering pen, float middle, TravelPlace place, string tip, string name)
    {
        using var shape = new Widgets.Buttons(MiniButton);
        ImGui.SetCursorScreenPos(pen.At(MiniEnd - MiniButton, middle - (MiniButton / 2)));
        DrawTravel(place, "##travel", TravelLook.FilledIcon, tip, on: miniLed ? (Theme.Surface2, Theme.Text) : null);
#if QA_BUILD
        Qa.QaProbe.MarkItem($"mini.travel.{name}");
#endif
        miniLed = true;
    }

    /// <summary>What there is to place in the home the player is in, or the homes that want something.</summary>
    private IReadOnlyList<MiniLine> MiniHomes(DateTimeOffset now, long ticks)
    {
        miniHomesAt = ticks + 1_000;
        var estates = plugin.Store.Estates;
        List<Estate> homes = [.. estates.All, .. estates.Shared];
        if (homes.Count == 0)
        {
            return [MiniLink("No home yet", "homes", () => OpenPage(MainTab.Estates), quiet: true)];
        }

        // The number beside the place counts these when nothing is due, so then they have a line as well.
        IEnumerable<MiniLine> review = placeNotes[(int)MainPlace.Homes]?.Tone == NoteTone.Count && toReview.Pieces > 0 ? [MiniReview()] : [];
        var inside = HomeStandingIn();
        var here = inside ?? (EstateTracker.PlotOutside() is { } yard ? estates.HomeAt(yard.World, yard.Address) : null);
        if (here is not null && MiniPieces(here, outside: inside is null) is { } pieces)
        {
            return [.. pieces, .. review];
        }

        // The chores are for all homes, so they have one line together.
        var due = plugin.Store.Chores.FindAll(c => c.Remind && c.IsDue(now));
        if (due.Count > 0)
        {
            review = review.Prepend(MiniLink(due is [var one] ? $"{one.Title}, due" : $"{due.Count} chores due", "chores", () => Navigate(NavTarget.Chores)));
        }

        var called = MiniPicks.Homes([.. homes.Select(h => new HomeNeeds(
            estates.Status(h, now),
            ProjectsOf(h).Sum(p => ReadyIn(p).Pieces),
            GardenOf(h, now)))], due.Count > 0);

        if (called.Count == 0)
        {
            return review.Any() ? [.. review] : [MiniLink("Nothing to do at your homes", "homes", () => OpenPage(MainTab.Estates), quiet: true)];
        }

        var (shown, more) = MiniPicks.Few(called);
        List<MiniLine> lines = [.. shown.Select(c => MiniHome(c.Home, c.Why, c.Home.Status.Estate == here, now))];
        if (more > 0)
        {
            lines.Add(MiniLink($"{more} more homes", "homes", () => OpenPage(MainTab.Estates)));
        }

        return [.. lines, .. review];
    }

    // Pieces with a question about them, such as one that a retainer may still hold.
    private MiniLine MiniReview() => MiniLink($"{Figure(toReview.Pieces)} piece{(toReview.Pieces == 1 ? string.Empty : "s")} to review", "review", () =>
    {
        if (reviewIn is { } project)
        {
            openSteps[project] = ProjectStep.Review;
            OpenProjectPage(project);
        }
        else
        {
            OpenPage(MainTab.Estates);
        }
    });

    private (int Pieces, List<Core.Money.WishlistItem> Items) ReadyIn(DecorProject project)
    {
        var data = plugin.Store.Data;
        var items = DecorProjects.ItemsOf(data.Wishlist, project.Id, data.DecorProjects).Where(i => plugin.Plans.LineAlone(i).Availability.At(ProjectStep.Ready) > 0).ToList();
        return (items.Sum(i => plugin.Plans.LineAlone(i).Availability.At(ProjectStep.Ready)), items);
    }

    /// <summary>A home that wants something: what it is, and the way there.</summary>
    private MiniLine MiniHome(HomeNeeds needs, HomeCall why, bool here, DateTimeOffset now)
    {
        var home = needs.Status.Estate;
        var words = why switch
        {
            HomeCall.Place => new VisitText(string.Empty, $"{Figure(needs.Ready)} piece{(needs.Ready == 1 ? string.Empty : "s")} to place", string.Empty, false),
            _ => HomeText.Visit(needs.Status, now, TimeZoneInfo.Local),
        };

        // For a visit it matters who goes. The rest anyone can do who can go in.
        var trip = here ? null : why is HomeCall.Visit or HomeCall.Later ? Trip.For(needs.Status) : Trip.For(home);
        var tip = why is HomeCall.Visit or HomeCall.Later ? words.Line : null;
        return new MiniLine(MiniRow, (pen, y) => DrawMiniHome(pen, y, home, words, why == HomeCall.Garden ? needs.Garden : null, trip, here, tip, () =>
        {
            if (why == HomeCall.Garden)
            {
                OpenGarden(home);
                return;
            }

            if (why == HomeCall.Place && ProjectsOf(home).OrderByDescending(p => p == ProjectIn(home)).FirstOrDefault(p => ReadyIn(p).Pieces > 0) is { } project)
            {
                OpenReady(project.Id);
                return;
            }

            OpenHome(home.Id);
            homeView = HomeView.Upkeep;
        }));
    }

    private void DrawMiniHome(Lettering pen, float y, Estate home, VisitText words, GardenPage? garden, Trip? trip, bool here, string? tip, Action open)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var fonts = plugin.Fonts;
        var middle = y + (MiniRow / 2);
        var name = HomeText.Name(home);
        using var id = ImRaii.PushId(home.Id.ToString());
        var suits = trip?.Suits(LoggedInCharacter) == true;
        var end = trip is null ? MiniEnd + 10 : suits ? MiniEnd - MiniButton : MiniEnd - pen.Width(fonts.Note, "Log in");
        if (MiniOpens(pen, $"home.{name}", y, MiniRow, end - 10, out var hovered))
        {
            open();
        }

        DrawHomePicture(home, pen.At(MiniPad, middle - (MiniPicture.Y / 2)), MiniPicture);
        if (suits)
        {
            DrawMiniTravel(pen, middle, trip!.Place, DoorTip, name);
        }
        else if (trip is not null)
        {
            DrawMiniLogIn(pen, middle, $"{LogInNote(trip, brief: false)}. {trip.Why}");
        }

        var room = end - 10 - MiniWords;
        var next = pen.Write(fonts.Strong, MiniWords, middle - 20, 21, Theme.Text, pen.Fit(fonts.Strong, HomeText.Shorter(home, name), room)) + 7;
        if (here && next + pen.Width(fonts.Note, MiniHere) <= end - 10)
        {
            pen.Write(fonts.Note, next, middle - 18.5f, 18.9f, Theme.Good, MiniHere);
        }

        if (garden is not null)
        {
            DrawGardenNote(pen, MiniWords, middle + 1, room, garden, Theme.Muted);
        }
        else
        {
            DrawVisitNote(pen, MiniWords, middle + 1, room, words, Theme.Muted);
        }

        // The clock before a pressing one takes some of the room.
        tip ??= pen.Width(fonts.Note, words.Short) + 16 > room ? words.Short : null;
        if (hovered && tip is not null)
        {
            Widgets.Tooltip(tip);
        }
    }

    private const string MiniHere = "you're here";

    /// <summary>What's ready to place in the home the player is in, or null when nothing is.</summary>
    /// <param name="home">The home.</param>
    /// <param name="outside">Whether they stand in its yard: what goes there comes first then.</param>
    private IReadOnlyList<MiniLine>? MiniPieces(Estate home, bool outside)
    {
        var last = ProjectIn(home);
        var best = ProjectsOf(home).Select(p => (Project: p, ReadyIn(p).Items)).Where(p => p.Items.Count > 0)
            .OrderBy(p => p.Items.Exists(i => i.Outdoor == outside) ? 0 : 1).ThenBy(p => p.Project == last ? 0 : 1).FirstOrDefault();
        if (best.Project is not { } project)
        {
            return null;
        }

        var ready = PlacingRows.Ready(best.Items.ConvertAll(i => RowOf(project, i)), PlacedAnywhere).OrderBy(r => r.Row.Item.Outdoor == outside ? 0 : 1).ToList();
        var planned = plugin.Layouts.Of(project) is not null;
        var (shown, more) = MiniPicks.Few(ready, most: MiniMost);
        void Open() => OpenReady(project.Id);
        List<MiniLine> lines =
        [
            new(MiniStop, (pen, y) => DrawMiniStop(pen, y, new MiniStopWords(FontAwesomeIcon.Home, HomeText.Name(home), MiniHere, Here: true, $"{Figure(ready.Sum(r => r.Pieces))} to place"), project.Name, "ready", Open)),
            .. shown.Select(r => new MiniLine(MiniPiece, (pen, y) => DrawMiniPiece(
                pen,
                y,
                new(r.Row.Item.Id.ToString(), r.Row.Item.ItemId, r.Row.Item.Name, string.Empty, r.Note, $"×{Figure(r.Pieces)}", planned ? "Click to see where it goes." : null),
                () =>
                {
                    // On the floor plan, if there is one.
                    if (planned)
                    {
                        OpenLayout(project, r.Row.Item.ItemId, miniBounds);
                    }
                    else
                    {
                        Open();
                    }
                }))),
        ];
        if (more > 0)
        {
            lines.Add(MiniLink($"{more} more kinds", "ready.more", Open));
        }

        return lines;
    }

    /// <summary>A part of the mini window that a click opens: it lights up under the pointer. Returns whether it was clicked.</summary>
    /// <param name="pen">What to write with.</param>
    /// <param name="mark">What DalamudQA calls it, after "mini.".</param>
    /// <param name="y">Where it starts.</param>
    /// <param name="tall">How tall it is.</param>
    /// <param name="end">Where the clicks end: a button after that has its own.</param>
    /// <param name="hovered">Whether the pointer is on it.</param>
    private static bool MiniOpens(Lettering pen, string mark, float y, float tall, float end, out bool hovered)
    {
        const float Out = 8;
        var from = pen.At(MiniPad - Out, y);
        ImGui.SetCursorScreenPos(from);
        var clicked = ImGui.InvisibleButton($"##{mark}", pen.At(Math.Min(end, MiniEnd) + (end >= MiniEnd ? Out : 0), y + tall) - from);
#if TEST_COMMANDS
        Qa.TestHook.Press($"mini.{mark}", ref clicked);
#endif
        hovered = ImGui.IsItemHovered();
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Widgets.LightRow(pen.At(MiniPad, y), pen.At(MiniEnd, y + tall));
        }

        Widgets.Outline(from, pen.At(MiniEnd + Out, y + tall), 9 * ImGuiHelpers.GlobalScale);
        return clicked;
    }

    /// <summary>A line of words that opens a page: a link where there's more to see, quiet where there's nothing to do.</summary>
    private MiniLine MiniLink(string words, string mark, Action open, bool quiet = false) => new(26, (pen, y) =>
    {
        var scale = ImGuiHelpers.GlobalScale;
        var font = quiet ? plugin.Fonts.Note : plugin.Fonts.NoteMedium;
        var text = pen.Fit(font, words, MiniEnd - MiniPad);
        var end = MiniPad + pen.Width(font, text);
        ImGui.SetCursorScreenPos(pen.At(MiniPad - 4, y + 1));
        var clicked = ImGui.InvisibleButton($"##{mark}", new Vector2(end - MiniPad + 8, 23) * scale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"mini.{mark}", ref clicked, words);
#endif
        var hovered = ImGui.IsItemHovered();
        pen.Link(font, MiniPad, y + 3, 18.9f, text, hovered, quiet);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), 4 * scale);
        if (clicked)
        {
            open();
        }
    });
}
