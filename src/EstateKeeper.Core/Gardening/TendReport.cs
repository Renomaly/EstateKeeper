using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>How the work in a garden went.</summary>
public enum TendFate
{
    /// <summary>All of it was done.</summary>
    Fine,

    /// <summary>Something wasn't, and there's time for it.</summary>
    Partly,

    /// <summary>A crop that couldn't be watered dies within hours.</summary>
    NeedsYou,
}

/// <summary>What the page says once a garden has been tended (Renomaly approved the mock-ups, 2026-12-25).</summary>
/// <param name="run">The work, which has ended.</param>
/// <param name="page">The garden now.</param>
/// <param name="nameOf">What the game calls an item.</param>
public sealed class TendReport(TendRun run, GardenPage page, Func<uint, string> nameOf)
{
    private readonly TendResult result = new TendPage(run, page).Result ?? new(string.Empty, string.Empty, []);

    /// <summary>Gets a bed whose crop dies soon because it wasn't watered, or null.</summary>
    public BedSpot? Dying => GardenTour.Dying(page, page.Clock.Now);

    /// <summary>Gets how it went.</summary>
    public TendFate Fate =>
        Dying is not null ? TendFate.NeedsYou
        : run.End == TendEnd.Done && run.Items.All(i => i.Stand != TendStand.LeftAlone) ? TendFate.Fine
        : TendFate.Partly;

    /// <summary>Gets its name.</summary>
    public string Title => Fate switch
    {
        TendFate.Fine => "Garden tended successfully",
        TendFate.Partly => "Garden partially tended",
        _ => "Garden needs attention",
    };

    /// <summary>Gets when it ended, and which stop of a round it was.</summary>
    /// <param name="home">What the home is called.</param>
    /// <param name="tour">The round it was part of, or null.</param>
    public string About(string home, GardenTour? tour)
    {
        var at = run.EndedAt is { } ended ? $", {page.Clock.Time(ended)}" : string.Empty;
        return $"{home}{at}{(tour is not { Homes.Count: > 1 } ? string.Empty : tour.Phase == TourPhase.Holds ? ", the round waits here" : $", stop {tour.Stop} of {tour.Homes.Count}")}";
    }

    /// <summary>Gets what was done and what wasn't, what needs the player first.</summary>
    public IReadOnlyList<TendDeed> Rows
    {
        get
        {
            List<TendDeed> rows = [];
            if (Dying is { } dying)
            {
                rows.Add(new(
                    dying.Bed.Growing,
                    $"{page.NameOf(dying)} {(dying.Reading.DiesAt - page.Clock.Now is { Ticks: > 0 } left ? $"dies in {PlaceNotes.Left(left)}" : "can die any moment")}",
                    "It wasn't watered",
                    Tone.Lost));
            }

            rows.AddRange(result.Jobs.OrderBy(j => j.Tone == Tone.Plain ? 1 : 0).Select(j => j.Tone == Tone.Plain ? j with { Tone = Tone.Good } : j));
            return rows;
        }
    }

    /// <summary>Gets why it ended early, or what it used, or nothing.</summary>
    public string Note
    {
        get
        {
            if (result.Why.Length > 0)
            {
                return result.Why;
            }

            var planted = run.Items.Where(i => i.Stand == TendStand.Done && i.Step is { Job: TendJob.Plant or TendJob.Lend, Crop: not null }).Select(i => i.Step).ToList();
            var used = planted.GroupBy(s => s.Crop!.Seed).Concat(planted.GroupBy(s => s.Soil)).Select(g => $"{g.Count()} {nameOf(g.Key)}").ToList();
            return used.Count == 0 ? string.Empty : $"Used {GoalWords.Listed(used)}.";
        }
    }
}
