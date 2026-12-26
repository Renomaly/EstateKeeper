using System.Numerics;
using Dalamud.Interface;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// What the pages of Gardening know about all gardens (Renomaly approved its mock-ups, 2026-12-25): what grows at every
/// home, the round through them, the week ahead, and which beds are kept for a plan.
/// </summary>
internal sealed partial class MainWindow
{
    // The pages about all gardens are about no one home. Lavender Beds is the district of flowers.
    private const ResidentialDistrict GardensDistrict = ResidentialDistrict.LavenderBeds;

    private AllGardens? allGardens;

    // The homes in the order they were in last.
    private List<Guid> gardenOrder = [];

    /// <summary>Every home with a garden, as it was a moment ago.</summary>
    /// <param name="At">When it was worked out, in the system's ticks.</param>
    /// <param name="Homes">The homes, the one that needs the player first in front.</param>
    /// <param name="Words">The header's words for them.</param>
    /// <param name="ToWater">How many crops are to be watered today.</param>
    /// <param name="Ready">How many are ready.</param>
    /// <param name="Plans">The player's plans, with the beds, seeds and soils that are kept for them.</param>
    /// <param name="Week">What the next days ask for.</param>
    /// <param name="Stops">The gardens of today's round, in order, or of the player's own tasks while they garden by hand.</param>
    /// <param name="Skipped">Those the player left out of it for today.</param>
    /// <param name="Left">What automatic gardening leaves to the player.</param>
    /// <param name="Done">The gardens the player has seen to today, while they garden by hand.</param>
    private sealed record AllGardens(long At, IReadOnlyList<HomeGarden> Homes, HeaderWords Words, int ToWater, int Ready, CrossShares Plans, IReadOnlyList<GardenDate> Week, IReadOnlyList<GardenStop> Stops, IReadOnlyList<GardenStop> Skipped, IReadOnlyList<GardenStop> Left, IReadOnlyList<GardenDone> Done)
    {
        /// <summary>Gets the plan a patch is kept for now, or null.</summary>
        public CrossUse? Keeps(Estate home, Planter planter) => KeptBy(Plans, home, planter);
    }

    private static CrossUse? KeptBy(CrossShares plans, Estate home, Planter planter) =>
        planter.Kind != PlanterKind.Flowerpot && plans.Queue(home.Id, planter.Number) is [var use, ..] && !(use.Paused && !use.KeepsBeds) ? use : null;

    private AllGardens GardensNow()
    {
        var ticks = Environment.TickCount64;
        if (allGardens is { } known && ticks - known.At < GardenAgainMs)
        {
            return known;
        }

        var now = plugin.GardenTime.Now;
        var clock = new GardenClock(now, TimeZoneInfo.Local);
        List<HomeGarden> homes = [];
        foreach (var home in plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared))
        {
            if (GardenOf(home, now) is { } page)
            {
                homes.Add(new HomeGarden(home, page));
            }
        }

        var gardener = plugin.Gardener;
        var plans = gardener.Plans(now);

        // While one of them is tended they stay where they are, so that none moves away under the player's eyes.
        if (gardenOrder.Count == 0 || !(gardener.Working || plugin.Rounds.Going))
        {
            gardenOrder = [.. GardenList.Sorted(homes, g => g.Page.Spots.Count(s => s.Reading.State == BedState.Empty && KeptBy(plans, g.Home, s.Planter) is null)).Select(g => g.Home.Id)];
        }

        homes = [.. homes.OrderBy(h => gardenOrder.IndexOf(h.Home.Id) is >= 0 and var at ? at : int.MaxValue)];
        var round = homes.Where(h => !h.Page.Garden.NotInRounds).ToLookup(h => h.Page.Garden.SkippedToday(clock));
        IReadOnlyList<TendStep> ToDo(Estate home) => gardener.On ? gardener.ToDo(home, null, now) : gardener.Tasks(home, null, now);
        int Shops(Estate home) => gardener.On ? plugin.Supplies.BringsTo(home.Id) : 0;
        var stops = GardenRound.Stops(round[false], ToDo, Shops);
        var choices = gardener.On ? plugin.Configuration.GardeningChoices() : TendChoices.ByHand;
        return allGardens = new AllGardens(
            ticks,
            homes,
            GardenPage.Heading([.. homes.Select(h => h.Page)]),
            homes.Sum(h => h.Page.Counts.ToWater),
            homes.Sum(h => h.Page.Counts.Ready),
            plans,
            GardenWeek.Of(homes, clock, choices, [.. plans.Plans.SelectMany(p => p.Progress.Ahead)]),
            stops,
            GardenRound.Stops(round[true], ToDo, Shops),
            gardener.On ? GardenRound.Stops(homes, home => gardener.Tasks(home, null, now)) : [],
            gardener.On ? [] : [.. homes.Where(h => stops.All(s => s.Home != h.Home)).Select(h => GardenDone.Of(h.Home, clock, plugin.Store.Data.Harvests)).Where(d => d.Any)]);
    }

    /// <summary>The most urgent thing about a home's garden, after a small sign. Returns where it ends.</summary>
    /// <param name="ink">Its colour while nothing needs the player.</param>
    /// <param name="brief">Whether to say it in as few words as there are for it.</param>
    private float DrawGardenNote(Lettering pen, float x, float y, float room, GardenPage page, Vector4 ink, bool brief = false)
    {
        const float Line = 18.9f, Sign = 11;
        var note = plugin.Fonts.Note;
        var (state, text) = page.Line;
        ink = text.Tone == Tone.Plain ? ink : Theme.Of(text.Tone);
        pen.Icon(state is BedState.WaterSoon or BedState.Wilting ? FontAwesomeIcon.Tint : FontAwesomeIcon.Seedling, x + (Sign / 2), y + (Line / 2) + 0.5f, Sign, ink);
        var from = x + Sign + 6;
        return pen.Write(note, from, y, Line, ink, pen.Fit(note, brief ? [text.Brief] : text.Ways, room - Sign - 6));
    }

    /// <summary>Opens a home's garden, and a bed in it when there is one to look at.</summary>
    private void OpenGarden(Estate home, IReadOnlyList<BedSpot>? beds = null)
    {
        gardenHome = home.Id;
        openBed = beds is [var only] ? PlaceOf(home, only) : null;
        bedAsked = openBed is not null;
        OpenPage(MainTab.Garden);
    }

    // The home whose garden is open.
    private Guid? gardenHome;

    /// <summary>Gets the home whose garden is open, while it still has one.</summary>
    private Estate? GardenHome =>
        gardenHome is { } id && plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).FirstOrDefault(h => h.Id == id) is { Garden.Planters.Count: > 0 } home ? home : null;

    /// <summary>Gets the words over one garden: the home's name, and where it is.</summary>
    private HeaderWords GardenWords(Estate home)
    {
        var (name, about) = HomeText.Card(home, HouseSize(home));
        return new(name, home.Nickname is { Length: > 0 } ? HomeText.Address(home) : about, HomeText.ShortAddress(home));
    }
}
