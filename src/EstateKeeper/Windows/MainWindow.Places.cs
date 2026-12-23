using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// The window's navigation (Renomaly approved the redesign's mock-ups, 2026-12-23): House hunt, Homes and Shopping in the
/// first row, each with a short line on what's next there, and the pages of the open place in the second.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>How much of a place's note there's room for.</summary>
    private enum NoteRoom
    {
        Full,
        Brief,
        DeadlinesOnly,
        None,
    }

    private readonly record struct PlacesLook(bool Big, NoteRoom Notes, bool ShortNames, float Gap, float NoteGap);

    // From roomy to tight; the first that fits is drawn. The names always stay, and a deadline is the last note to go.
    private static readonly PlacesLook[] PlacesLooks =
    [
        new(true, NoteRoom.Full, false, 34, 10),
        new(true, NoteRoom.Brief, false, 24, 8),
        new(false, NoteRoom.Brief, false, 20, 7),
        new(false, NoteRoom.Brief, true, 14, 7),
        new(false, NoteRoom.DeadlinesOnly, true, 14, 7),
        new(false, NoteRoom.None, true, 14, 7),
    ];

    // The page open now. Alerts, buttons and links set it through Navigate or OpenPage.
    private MainTab page;

    private readonly PlaceNote?[] placeNotes = new PlaceNote?[Places.All.Count];
    private long placeNotesAt = long.MinValue;

    // What the plans say, counted a few items a frame because a big wishlist takes too long for one: the pieces left to
    // buy, and what each house goal's Next step card would say with entries open.
    private const double CountingMs = 1;
    private const long CountAgainMs = 15_000;
    private readonly HashSet<Guid> countingSources = [];
    private List<WishlistItem>? counting;
    private int countingAt;
    private int countingPieces;
    private long countedAt;
    private long countedPlans = -1;
    private (int Pieces, int Sources) leftToBuy;
    private Dictionary<Guid, NextStepKind> goalSteps = [];

    /// <summary>
    /// Goes to the page the player chose in Settings › Appearance, for when they open EstateKeeper themselves. Alerts and
    /// buttons that open it for something go straight there.
    /// </summary>
    internal void GoToOpeningPage()
    {
        page = Places.OpensOn(plugin.Configuration.OpensAt, plugin.Configuration.RecentPages);
        focus = null;
    }

    /// <summary>Opens a page as it was left, without bringing anything on it into view.</summary>
    private void OpenPage(MainTab next) => page = next;

    /// <summary>The pinned rows over the page: the places with the calendar and Settings buttons, then the place's pages.</summary>
    private void DrawNavigation(LotteryState state, DateTimeOffset now)
    {
        RefreshPlaceNotes(state, now);
        DrawPlaces();
        DrawPages();
        if (Places.Remember(plugin.Configuration.RecentPages, page))
        {
            plugin.SaveConfiguration();
        }
    }

    private void DrawPlaces()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorScreenPos();
        var avail = ImGui.GetContentRegionAvail().X;
        var button = ImGui.GetFrameHeight();
        var buttons = (button * 2) + (4 * scale);
        var room = avail - buttons - (12 * scale);
        var look = PlacesLooks.FirstOrDefault(l => PlacesWidth(l) <= room, PlacesLooks[^1]);

        var textAscent = Ascent();
        var textHeight = ImGui.GetTextLineHeight();
        float nameHeight, nameAscent;
        using (PlaceFont(look).Push())
        {
            nameHeight = ImGui.GetTextLineHeight();
            nameAscent = Ascent();
        }

        var padY = 5 * scale;
        var thick = 2 * scale;
        var height = nameHeight + (padY * 2) + thick;
        var draw = ImGui.GetWindowDrawList();
        var open = Places.Of(page);
        var x = start.X;
        for (var i = 0; i < Places.All.Count; i++)
        {
            var place = Places.All[i];
            var active = place == open;
            var name = PlaceLabel(place, look);
            var note = NoteText(i, look);
            var tone = placeNotes[i]?.Tone ?? NoteTone.Plain;
            var noteWidth = note is null ? 0 : (look.NoteGap * scale) + NoteWidth(note, tone);
            float nameWidth;
            using (PlaceFont(look).Push())
            {
                nameWidth = ImGui.CalcTextSize(name).X;
            }

            ImGui.SetCursorScreenPos(new Vector2(x, start.Y));
            if (ImGui.InvisibleButton($"##place-{place}", new Vector2(nameWidth + noteWidth, height)))
            {
                OpenPage(Places.LastOpenIn(place, plugin.Configuration.RecentPages));
            }

#if QA_BUILD
            Qa.QaProbe.MarkItem($"places.{Places.Name(place)}", active ? "selected" : null);
            if (placeNotes[i] is { } said)
            {
                Qa.QaProbe.MarkItem($"places.{Places.Name(place)}.note", $"{said.Tone}: {said.Text}");
            }
#endif
            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (placeNotes[i] is { } about)
                {
                    Widgets.Tooltip(about.Tip);
                }
            }

            var ink = Theme.WithAlpha(Theme.Text, active ? 1f : hovered ? 0.9f : 0.72f);
            using (PlaceFont(look).Push())
            {
                draw.AddText(new Vector2(x, start.Y + padY), ImGui.GetColorU32(ink), name);
                if (active)
                {
                    // Faux bold, as on every open tab.
                    draw.AddText(new Vector2(x + Math.Max(0.6f, 0.6f * scale), start.Y + padY), ImGui.GetColorU32(ink), name);
                }
            }

            if (active)
            {
                draw.AddRectFilled(new Vector2(x, start.Y + height - thick), new Vector2(x + nameWidth, start.Y + height), ImGui.GetColorU32(Theme.Accent), thick / 2);
            }

            if (note is not null)
            {
                // On the name's baseline, whatever the two sizes.
                DrawNote(new Vector2(x + nameWidth + (look.NoteGap * scale), start.Y + padY + nameAscent - textAscent), note, tone, textHeight);
            }

            x += nameWidth + noteWidth + (look.Gap * scale);
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X + avail - buttons, start.Y + padY + ((nameHeight - button) / 2)));
        DrawWindowButtons(4 * scale);
        ImGui.SetCursorScreenPos(new Vector2(start.X, start.Y + height));
        ImGuiHelpers.ScaledDummy(2f);
    }

    /// <summary>The calendar, which opens and closes the Schedule, and the gear.</summary>
    private void DrawWindowButtons(float gap)
    {
        var onSchedule = page == MainTab.Schedule;
        ImGui.PushStyleColor(ImGuiCol.Button, onSchedule ? Theme.Accent : new Vector4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.Text, onSchedule ? Theme.OnAccent : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]);
        if (Widgets.IconButton("##schedule", FontAwesomeIcon.CalendarAlt))
        {
            OpenPage(onSchedule ? Places.Before(MainTab.Schedule, plugin.Configuration.RecentPages) : MainTab.Schedule);
        }

        ImGui.PopStyleColor(2);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip(onSchedule ? "Close the schedule" : "Schedule");
        }

        ImGui.SameLine(0, gap);
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0, 0, 0, 0));
        if (Widgets.IconButton("##settings", FontAwesomeIcon.Cog))
        {
            plugin.ToggleConfigUi(settingsOnTop);
        }

        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("Settings");
        }
    }

    /// <summary>The open place's pages. Shopping is a single page, so it has none.</summary>
    private void DrawPages()
    {
        var pages = Places.Pages(Places.Of(page));
        if (pages.Count < 2)
        {
            var at = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddLine(at, at + new Vector2(ImGui.GetContentRegionAvail().X, 0), ImGui.GetColorU32(Theme.Border));
            return;
        }

        // The Schedule isn't one of them: while it shows, none is underlined.
        var shown = pages.ToList().IndexOf(page);
        var counts = pages.Select(p => p == MainTab.AddressBook ? SavedHouses.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : null).ToList();
        if (Widgets.UnderlineTabs("tabs", [.. pages.Select(Places.Name)], ref shown, counts))
        {
            OpenPage(pages[shown]);
        }
    }

    private static float Ascent() => ImGui.GetFont().Ascent * (ImGui.GetFontSize() / ImGui.GetFont().FontSize);

    private IFontHandle PlaceFont(PlacesLook look) => look.Big ? plugin.Fonts.Stat : plugin.Fonts.Lead;

    private static string PlaceLabel(MainPlace place, PlacesLook look) =>
        look.ShortNames && place == MainPlace.HouseHunt ? "Hunt" : Places.Name(place);

    private string? NoteText(int index, PlacesLook look) => placeNotes[index] is not { } note ? null : look.Notes switch
    {
        NoteRoom.Full => note.Text,
        NoteRoom.Brief => note.Short,
        NoteRoom.DeadlinesOnly when note.Tone != NoteTone.Plain => note.Short,
        _ => null,
    };

    private float PlacesWidth(PlacesLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var width = look.Gap * scale * (Places.All.Count - 1);
        for (var i = 0; i < Places.All.Count; i++)
        {
            if (NoteText(i, look) is { } note)
            {
                width += (look.NoteGap * scale) + NoteWidth(note, placeNotes[i]!.Tone);
            }
        }

        using var font = PlaceFont(look).Push();
        return width + Places.All.Sum(p => ImGui.CalcTextSize(PlaceLabel(p, look)).X);
    }

    private static Vector2 NotePad => new Vector2(9, 3) * ImGuiHelpers.GlobalScale;

    private static float NoteClock => 6 * ImGuiHelpers.GlobalScale;

    private static float NoteWidth(string text, NoteTone tone) => ImGui.CalcTextSize(text).X + (tone switch
    {
        NoteTone.Plain => 0,
        NoteTone.Soon => NotePad.X * 2,
        _ => (NotePad.X * 2) + (NoteClock * 2) + (5 * ImGuiHelpers.GlobalScale),
    });

    /// <summary>A note at its text's top left: plain, outlined, or filled in with a small clock on the last day.</summary>
    private static void DrawNote(Vector2 at, string text, NoteTone tone, float textHeight)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        if (tone == NoteTone.Plain)
        {
            draw.AddText(at, ImGui.GetColorU32(Theme.Muted), text);
            return;
        }

        var min = at - new Vector2(0, NotePad.Y);
        var max = new Vector2(at.X + NoteWidth(text, tone), at.Y + textHeight + NotePad.Y);
        var rounding = (max.Y - min.Y) / 2;
        if (tone == NoteTone.Soon)
        {
            draw.AddRect(min, max, ImGui.GetColorU32(Theme.WithAlpha(Theme.Text, 0.75f)), rounding, ImDrawFlags.None, 1.5f * scale);
            draw.AddText(at + new Vector2(NotePad.X, 0), ImGui.GetColorU32(Theme.Text), text);
            return;
        }

        var ink = ImGui.GetColorU32(Theme.OnAccent);
        draw.AddRectFilled(min, max, ImGui.GetColorU32(Theme.Danger), rounding);
        var clock = new Vector2(min.X + NotePad.X + NoteClock, (min.Y + max.Y) / 2);
        draw.AddCircle(clock, NoteClock - (0.75f * scale), ink, 0, 1.5f * scale);
        draw.AddLine(clock, clock - new Vector2(0, NoteClock * 0.55f), ink, 1.5f * scale);
        draw.AddLine(clock, clock + new Vector2(NoteClock * 0.45f, 0), ink, 1.5f * scale);
        draw.AddText(new Vector2(clock.X + NoteClock + (5 * scale), at.Y), ink, text);
    }

    /// <summary>Works the notes out again, once a second.</summary>
    private void RefreshPlaceNotes(LotteryState state, DateTimeOffset now)
    {
        CountPlans();
        var ticks = Environment.TickCount64;
        if (ticks < placeNotesAt + 1_000)
        {
            return;
        }

        placeNotesAt = ticks;
        var data = plugin.Store.Data;
        var entries = plugin.Store.Entries;
        var estates = plugin.Store.Estates;
        var toEnter = LeftToEnter.For([.. data.Budgets.Select(g => (g, goalSteps.GetValueOrDefault(g.Id)))], data.Watchlist.Count, entries.InCycle(now));
        foreach (var place in Places.All)
        {
            placeNotes[(int)place] = place switch
            {
                MainPlace.HouseHunt => PlaceNotes.HouseHunt(state, entries.ActionItems(now), toEnter, TimeZoneInfo.Local),
                MainPlace.Homes => PlaceNotes.Homes(
                    estates.Statuses(now),
                    estates.All.Sum(e => e.Chores.Count(c => c.Remind && c.IsDue(now))),
                    now,
                    TimeZoneInfo.Local,
                    e => plugin.Store.Characters.Find(e.OwnerCharacterId)?.Name),
                _ => PlaceNotes.Shopping(leftToBuy.Pieces, leftToBuy.Sources),
            };
        }
    }

    // Goes over every wishlist item's plan line, for about a millisecond a frame until done: after an edit to a plan, and
    // every 15 seconds for prices and owned pieces. The last figures stay up meanwhile.
    private void CountPlans()
    {
        if (!plugin.CatalogsReady)
        {
            return;
        }

        var data = plugin.Store.Data;
        if (counting is null)
        {
            if (plugin.Plans.Generation == countedPlans && Environment.TickCount64 - countedAt < CountAgainMs)
            {
                return;
            }

            countedPlans = plugin.Plans.Generation;
            counting = [.. data.Wishlist];
            countingAt = 0;
            countingPieces = 0;
            countingSources.Clear();
        }

        var started = Stopwatch.GetTimestamp();
        while (countingAt < counting.Count)
        {
            if (Stopwatch.GetElapsedTime(started).TotalMilliseconds >= CountingMs)
            {
                return;
            }

            // The same figure as beside To buy on the Shopping page.
            var item = counting[countingAt++];
            var project = DecorProjectOf(item);
            var pieces = project is { IsShoppingList: true } ? plugin.Plans.Left(item)
                : LeftOutOf(project, item.ItemId) ? 0
                : RunPieces(item);
            if (pieces > 0)
            {
                countingPieces += pieces;
                countingSources.Add(project?.Id ?? Guid.Empty);
            }

            // Also what the goals below cost, so their lines are ready when they're added up.
            _ = plugin.WishCost(item);
        }

        counting = null;
        countedAt = Environment.TickCount64;
        leftToBuy = (countingPieces, countingSources.Count);
        goalSteps = data.Budgets.Where(g => g.IsHouse && g.IsActive).ToDictionary(g => g.Id, g =>
        {
            var path = PathPlanOf(data.Budgets, g);
            return GoalNextStep.For(g, GoalPathMath.StatusOnPath(OwnStatus(g), path.StepOf(g)), path, LotteryPhase.Entry).Kind;
        });
    }
}
