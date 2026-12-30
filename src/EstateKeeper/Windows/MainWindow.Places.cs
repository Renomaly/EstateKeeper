using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Hunt;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>
/// The window's navigation (Renomaly approved the redesign's mock-ups, 2026-12-23, and Gardening's on 26 December): House
/// Hunt, Homes, Gardening and Shopping, each with a short line on what's next there, and the pages of the open place. The
/// header draws them.
/// </summary>
internal sealed partial class MainWindow
{
    private readonly record struct PlacesLook(int Size, bool ShortNames, float Gap);

    // From roomy to tight; the first that fits is drawn, and the first two are only for a wide window.
    private static readonly PlacesLook[] PlacesLooks =
    [
        new(22, false, 34),
        new(22, false, 28),
        new(18, false, 24),
        new(17, true, 20),
        new(17, true, 15),
    ];

    // The page open now. Alerts, buttons and links set it through Navigate or OpenPage.
    private MainTab page;

    private readonly PlaceNote?[] placeNotes = new PlaceNote?[Places.All.Count];

    // What the header says and shows, worked out with the notes.
    private bool waitingForResults;
    private HeaderWords homesWords = HeaderWords.Homes(0, 0, 0);
    private HeaderWords addressWords = HeaderWords.AddressBook(0);
    private IReadOnlyList<ResidentialDistrict> savedDistricts = AllDistricts;
    private long placeNotesAt = long.MinValue;

    // How many plots take entries on the Plots page's world, once that's known, and how many the next lottery brings.
    private int? openPlots;
    private (int Plots, int Watched) nextPlots;
    private (int? Open, int Next, int Expected, int Unconfirmed) surePlots;

    // What the plans say, counted a few items a frame because a big wishlist takes too long for one: the pieces left to
    // buy and to review, and what each house goal's Next step card would say with entries open.
    private const double CountingMs = 1;
    private const long CountAgainMs = 15_000;
    private readonly HashSet<Guid> countingSources = [];
    private readonly HashSet<Guid> countingAsked = [];
    private List<WishlistItem>? counting;
    private int countingAt;
    private int countingPieces;
    private int countingReview;
    private long countingGil;
    private long countedAt;
    private long countedPlans = -1;
    private (int Pieces, int Projects, int Lists, long Gil) leftToBuy;
    private (int Pieces, int Projects) toReview;

    // The project with those pieces to review when it's only one, or an empty ID for the wishlist outside any.
    private Guid? reviewIn;
    private Dictionary<Guid, NextStepKind> goalSteps = [];

    /// <summary>
    /// Goes to the page the player chose in Settings › Appearance, for when they open EstateKeeper themselves. Alerts and
    /// buttons that open it for something go straight there.
    /// </summary>
    internal void GoToOpeningPage()
    {
        page = Places.OpensOn(plugin.OpensAt, plugin.RecentPages);
        focus = null;
    }

    // Whether something opened a page since the mini window started drawing: it steps aside for it then.
    private bool pageAsked;

    /// <summary>Opens a page as it was left, without bringing anything on it into view.</summary>
    private void OpenPage(MainTab next) => (page, pageAsked) = (next, true);

    private IFontHandle PlaceFont(PlacesLook look) => look.Size switch
    {
        22 => plugin.Fonts.Heading,
        18 => plugin.Fonts.Stat,
        _ => plugin.Fonts.Lead,
    };

    // Without Gardening there's room for the other names in full, and only House Hunt's gets short.
    private static string PlaceLabel(MainPlace place, PlacesLook look) =>
        look.ShortNames && (place == MainPlace.HouseHunt || Features.Gardening) ? Places.ShortName(place) : Places.Name(place);

    private float PlacesWidth(Lettering pen, PlacesLook look) =>
        (look.Gap * (Plugin.PlacesShown.Count - 1)) + Plugin.PlacesShown.Sum(p => pen.Width(PlaceFont(look), PlaceLabel(p, look)));

    private const float NotePad = 10;
    private const float NoteClock = 5.5f;

    private float NoteWidth(Lettering pen, string text, NoteTone tone) => tone switch
    {
        NoteTone.Plain => pen.Width(plugin.Fonts.NoteMedium, text),
        NoteTone.Count => pen.BadgeWidth(text),
        NoteTone.Soon => pen.Width(plugin.Fonts.NoteMedium, text) + (NotePad * 2),
        _ => pen.Width(plugin.Fonts.NoteStrong, text) + (NotePad * 2) + (NoteClock * 2) + 4,
    };

    /// <summary>A note around a height: plain, a number in a badge, outlined, or filled in with a small clock on the last day.</summary>
    private void DrawNote(Lettering pen, float x, float middle, string text, NoteTone tone, Vector4 ink)
    {
        const float line = 13.5f;
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var end = x + NoteWidth(pen, text, tone);
        if (tone == NoteTone.Plain)
        {
            pen.Write(plugin.Fonts.NoteMedium, x, middle - (line / 2), line, ink, text);
            return;
        }

        if (tone == NoteTone.Count)
        {
            pen.Badge(x, middle + 0.5f, text, ink);
            return;
        }

        if (tone == NoteTone.Soon)
        {
            draw.AddRect(pen.At(x, middle - 11.5f), pen.At(end, middle + 12.5f), ImGui.GetColorU32(ink), 12 * scale, ImDrawFlags.None, 1.5f * scale);
            pen.Write(plugin.Fonts.NoteMedium, x + NotePad, middle - (line / 2), line, ink, text);
            return;
        }

        draw.AddRectFilled(pen.At(x, middle - 12), pen.At(end, middle + 13), ImGui.GetColorU32(Theme.StopFill), 12.5f * scale);
        DrawClock(draw, pen.At(x + NotePad + NoteClock - 1, middle + 0.5f), Theme.Text);
        pen.Write(plugin.Fonts.NoteStrong, x + NotePad + (NoteClock * 2) + 3, middle - (line / 2), line, Theme.Text, text);
    }

    // A small clock around a point on the screen.
    private static void DrawClock(ImDrawListPtr draw, Vector2 at, Vector4 colour)
    {
        var (ink, scale) = (ImGui.GetColorU32(colour), ImGuiHelpers.GlobalScale);
        draw.AddCircle(at, (NoteClock - 0.7f) * scale, ink, 0, 1.4f * scale);
        draw.AddLine(at, at - (new Vector2(0, NoteClock * 0.55f) * scale), ink, 1.4f * scale);
        draw.AddLine(at, at + (new Vector2(NoteClock * 0.45f, 0) * scale), ink, 1.4f * scale);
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
        var inCycle = entries.InCycle(now).ToList();
        var toEnter = ToEnterNow(state, now);
        waitingForResults = HeroCountdown.Choose(state.Phase, [.. inCycle.Select(e => e.Outcome)], hunting: true).Kind == HeroCountdownKind.ResultsClose;
        homesWords = HeaderWords.Homes(estates.All.Count, estates.Shared.Count, LooseProjects().Count);
        ListOwnHouses(now);
        addressWords = HeaderWords.AddressBook(SavedHouses.Count);
        savedDistricts = DistrictsOf(SavedHouses.Select(h => h.District)) ?? AllDistricts;
        CountPlots(now);
        foreach (var place in Plugin.PlacesShown)
        {
            placeNotes[(int)place] = place switch
            {
                MainPlace.HouseHunt => PlaceNotes.HouseHunt(state, entries.ActionItems(now), toEnter, TimeZoneInfo.Local),
                MainPlace.Homes => PlaceNotes.Homes(
                    estates.Statuses(now),
                    plugin.Store.Chores.Count(c => c.Remind && c.IsDue(now)),
                    toReview,
                    now,
                    TimeZoneInfo.Local,
                    e => plugin.Store.Characters.Find(e.OwnerCharacterId)?.Name),
                MainPlace.Gardening => PlaceNotes.Gardening(GardensNow().Homes, plugin.GardenTime.Now),
                _ => PlaceNotes.Shopping(leftToBuy.Pieces, leftToBuy.Projects + leftToBuy.Lists),
            };
        }
    }

    /// <summary>Gets what is left to enter for in this lottery.</summary>
    private LeftToEnter ToEnterNow(LotteryState state, DateTimeOffset now)
    {
        var data = plugin.Store.Data;
        return LeftToEnter.For(
            [.. data.Budgets.Select(g => (g, goalSteps.GetValueOrDefault(g.Id)))],
            data.Watchlist.Count,
            [.. plugin.Store.Entries.InCycle(now)],
            from choice in plugin.Store.Choices.In(PlotChoices.PeriodFor(state))
            let character = plugin.Store.Characters.Find(choice.CharacterId)
            where character is not null
            select (character, choice));
    }

    private void CountPlots(DateTimeOffset now)
    {
        var data = PlotsWorld is { } world ? plugin.Store.LiveWorld(world) : null;
        var cycles = (data?.Plots ?? []).Select(p => (Plot: p, Cycle: plugin.Store.Status(p, now).Cycle(includeUnconfirmed: true))).ToList();
        openPlots = data is null ? null : cycles.Count(p => p.Cycle == PlotCycle.This);
        var next = cycles.Where(p => p.Cycle == PlotCycle.Next).Select(p => p.Plot).ToList();
        var statuses = (data?.Plots ?? []).Select(p => plugin.Store.Status(p, now).Status).ToList();
        int Of(Core.Live.PlotAvailabilityStatus status) => statuses.Count(s => s == status);
        surePlots = (data is null ? null : Of(Core.Live.PlotAvailabilityStatus.TakingEntries), Of(Core.Live.PlotAvailabilityStatus.Upcoming), Of(Core.Live.PlotAvailabilityStatus.ExpectedRelist), Of(Core.Live.PlotAvailabilityStatus.AwaitingConfirmation));
        nextPlots = (next.Count, next.Count(p => plugin.Store.Watchlist.Contains(p.World, ToPlacard(p))));
    }

    private static IReadOnlyList<ResidentialDistrict>? DistrictsOf(IEnumerable<ResidentialDistrict> districts) =>
        districts.Distinct().ToList() is { Count: > 0 } some ? some : null;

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
            countingReview = 0;
            countingGil = 0;
            countingSources.Clear();
            countingAsked.Clear();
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
            var pieces = SplitOf(project, plugin.Plans.Line(item)).Buy;
            if (pieces > 0)
            {
                countingPieces += pieces;
                countingSources.Add(project?.Id ?? Guid.Empty);
            }

            // Its line standing alone also makes the ones ready that the goals below add up. A project's page counts the
            // same pieces at Needs review, and a shopping list has no such page.
            var alone = plugin.Plans.LineAlone(item);
            countingGil += pieces > 0 ? alone.Cost : 0;
            if (project is not { IsShoppingList: true } && alone.Availability.At(ProjectStep.Review) is > 0 and var asked)
            {
                countingReview += asked;
                countingAsked.Add(project?.Id ?? Guid.Empty);
            }
        }

        counting = null;
        countedAt = Environment.TickCount64;
        var lists = data.DecorProjects.Count(p => p.IsShoppingList && countingSources.Contains(p.Id));
        leftToBuy = (countingPieces, countingSources.Count - lists, lists, countingGil);
        toReview = (countingReview, countingAsked.Count);
        reviewIn = countingAsked.Count == 1 ? countingAsked.First() : null;
        var now = DateTimeOffset.UtcNow;
        var board = HuntBoard.Build(HuntSourcesFor(plugin.Store.Clock.StateAt(now), now));
        goalSteps = SavingFor(board, now).Goals.Where(g => g.Goal.IsHouse).ToDictionary(g => g.Goal.Id, g => GoalNextStep.For(g, LotteryPhase.Entry));

        // One reading of each goal's gil a day, for the pace it gets there at.
        var paced = false;
        foreach (var goal in data.Budgets.Where(g => g.IsActive))
        {
            paced |= BudgetMath.GilFor(goal, plugin.Store.Characters.All, data.Gil) is > 0 and var gil && GoalPace.Record(goal.Progress, gil, now);
        }

        if (paced)
        {
            plugin.Store.Save();
        }
    }
}
