using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Gardening;

/// <summary>When the player is told that something can be harvested. Saved as a number, so new choices go at the end.</summary>
public enum HarvestReminder
{
    /// <summary>When a crop is ready.</summary>
    EachCrop,

    /// <summary>When everything in a patch is ready.</summary>
    WholePatch,

    /// <summary>Never.</summary>
    Off,
}

/// <summary>What the player wants to be told about their gardens.</summary>
/// <param name="BeforeWilting">Two hours before the earliest a crop can wilt.</param>
/// <param name="Wilting">When it wilts.</param>
/// <param name="BeforeDying">Three hours before it can die.</param>
/// <param name="Harvest">When crops are ready.</param>
/// <param name="EmptyBeds">Once a day while a bed is empty.</param>
/// <param name="OnePerGarden">One reminder for a garden rather than one for each of its crops.</param>
public sealed record GardenReminderChoices(bool BeforeWilting, bool Wilting, bool BeforeDying, HarvestReminder Harvest, bool EmptyBeds, bool OnePerGarden);

/// <summary>What a garden reminder asks for.</summary>
public enum GardenReminderKind
{
    /// <summary>Crops to water.</summary>
    Water,

    /// <summary>Crops to harvest.</summary>
    Harvest,

    /// <summary>Beds with nothing in them.</summary>
    Empty,
}

/// <summary>One reminder about a garden, in the words of the mock-up Renomaly approved on 24 December 2026.</summary>
/// <param name="Kind">What it asks for.</param>
/// <param name="Home">Whose garden it is.</param>
/// <param name="Beds">The beds it's about, what needs the player first.</param>
/// <param name="Only">Whether it's about this one bed, however many others need the same.</param>
/// <param name="FireAt">When it came due.</param>
/// <param name="DueAt">When it's too late, or null when it can wait.</param>
/// <param name="Title">What to do, such as "Water 4 crops tonight".</param>
/// <param name="Note">What there is to know about it, such as "Bed 8 is wilting and dies at 9:50 PM".</param>
public sealed record GardenReminder(GardenReminderKind Kind, Estate Home, IReadOnlyList<BedSpot> Beds, bool Only, DateTimeOffset FireAt, DateTimeOffset? DueAt, string Title, StatusText Note)
{
    /// <summary>Gets what tells it from others: a newer one takes the place of the one before.</summary>
    public string Key => Only ? $"{KeyOf(Kind, Home.Id)}-{Beds[0].Planter.Kind}-{Beds[0].Planter.Number}-{Beds[0].Bed.Number}" : KeyOf(Kind, Home.Id);

    /// <summary>Gets the key of the one reminder about a garden.</summary>
    public static string KeyOf(GardenReminderKind kind, Guid home) => $"garden-{kind}-{home:N}";
}

/// <summary>
/// Works out which garden reminders came due between two checks. They're about how the garden is now: one that was missed
/// says what there is left to do, and nothing when somebody did it.
/// </summary>
public static class GardenReminders
{
    /// <summary>How long before the earliest a crop can wilt the first reminder comes.</summary>
    public static readonly TimeSpan WiltingLead = TimeSpan.FromHours(2);

    /// <summary>How long before a crop can die the last one comes.</summary>
    public static readonly TimeSpan DyingLead = TimeSpan.FromHours(3);

    // Beds are watered one after the other, so they wilt one after the other too. What comes due this soon after a reminder
    // was on it already: it names everything there is to water in the next six hours.
    private static readonly TimeSpan Round = TimeSpan.FromMinutes(30);

    /// <summary>Gets the reminders about a garden that came due in (<paramref name="since"/>, <paramref name="now"/>].</summary>
    /// <param name="garden">The garden as it is now.</param>
    /// <param name="since">The last check.</param>
    /// <param name="now">This one.</param>
    /// <param name="choices">What the player wants to be told.</param>
    public static IReadOnlyList<GardenReminder> Due(HomeGarden garden, DateTimeOffset since, DateTimeOffset now, GardenReminderChoices choices)
    {
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(choices);
        if (garden.Page.Garden.NoReminders)
        {
            return [];
        }

        List<GardenReminder> due = [];
        Add(GardenReminderKind.Water, Watering(garden.Page, choices));
        Add(GardenReminderKind.Harvest, Harvesting(garden.Page, choices.Harvest));
        if (choices.EmptyBeds && garden.Page.Spots.Where(s => s.Reading.State == BedState.Empty).Min(s => s.Bed.EmptySince) is { } empty && now - empty >= TimeSpan.FromDays(1))
        {
            Add(GardenReminderKind.Empty, [(garden.Page.Spots[0], empty.AddDays(Math.Floor((now - empty).TotalDays)))]);
        }

        return due;

        void Add(GardenReminderKind kind, IEnumerable<(BedSpot Spot, DateTimeOffset At)> moments)
        {
            var came = moments.Where(m => m.At > since && m.At <= now).ToList();
            if (choices.OnePerGarden || kind == GardenReminderKind.Empty)
            {
                var told = kind == GardenReminderKind.Water ? garden.Page.Garden.WaterToldAt : null;
                came.RemoveAll(m => m.At >= told && m.At <= told + Round);
                if (came.Count > 0 && About(garden, kind, came.Max(m => m.At)) is { } one)
                {
                    due.Add(one);
                }

                return;
            }

            due.AddRange(came.GroupBy(m => m.Spot).Select(m => About(garden, kind, m.Max(x => x.At), m.Key.Bed)).OfType<GardenReminder>());
        }
    }

    /// <summary>Gets the same reminder as it reads by now, or null when there's nothing left to remind of.</summary>
    /// <param name="garden">The garden as it is now.</param>
    /// <param name="before">The reminder.</param>
    public static GardenReminder? Again(HomeGarden garden, GardenReminder before)
    {
        ArgumentNullException.ThrowIfNull(garden);
        ArgumentNullException.ThrowIfNull(before);
        return garden.Page.Garden.NoReminders ? null : About(garden, before.Kind, before.FireAt, before.Only ? before.Beds[0].Bed : null);
    }

    private static IEnumerable<(BedSpot Spot, DateTimeOffset At)> Watering(GardenPage page, GardenReminderChoices choices)
    {
        foreach (var spot in page.Spots.Where(s => s.Reading.State is BedState.Growing or BedState.WaterSoon or BedState.Wilting))
        {
            if (spot.Reading.WiltsAt is { } wilts)
            {
                if (choices.BeforeWilting)
                {
                    yield return (spot, (spot.Reading.WiltsFrom ?? wilts) - WiltingLead);
                }

                if (choices.Wilting)
                {
                    yield return (spot, wilts);
                }
            }

            // Nobody saw its last watering, so it may be wilting already and nobody knows since when.
            if (spot.Reading is { WiltsAt: null, DiesAt: { } might } && (choices.BeforeWilting || choices.Wilting))
            {
                yield return (spot, might - BedReading.WaterAheadUnsure);
            }

            if (choices.BeforeDying && spot.Reading.DiesAt is { } dies)
            {
                yield return (spot, dies - DyingLead);
            }
        }
    }

    // The game gets to a ripe crop within the hour, so that's when it's told, or at once when it's seen to be ripe sooner than that. One
    // whose bed the player opened is no news.
    private static IEnumerable<(BedSpot Spot, DateTimeOffset At)> Harvesting(GardenPage page, HarvestReminder when)
    {
        if (when == HarvestReminder.Off)
        {
            return [];
        }

        var ready = page.Spots.Where(s => s.Reading is { State: BedState.Ready, ReadyAt: not null }).Select(s => (Spot: s, At: s.Bed.RipeSeenAt ?? page.Clock.Ripe(s.Reading.ReadyAt!.Value), News: !s.Reading.Seen || s.Bed.RipeSeenAt is not null));
        return when == HarvestReminder.EachCrop
            ? ready.Where(r => r.News).Select(r => (r.Spot, r.At))
            : ready.GroupBy(r => r.Spot.Planter)
                .Where(p => p.Any(r => r.News) && page.Spots.Where(s => s.Planter == p.Key).All(s => s.Reading.State is BedState.Ready or BedState.Stays or BedState.Empty or BedState.Dead))
                .SelectMany(p => p.Select(r => (r.Spot, p.Max(o => o.At))));
    }

    private static GardenReminder? About(HomeGarden garden, GardenReminderKind kind, DateTimeOffset at, Bed? only = null)
    {
        var page = garden.Page;
        var beds = page.Spots.Where(s => (only is null || s.Bed == only) && kind switch
        {
            GardenReminderKind.Water => s.Reading.ToWater,
            GardenReminderKind.Harvest => s.Reading.State == BedState.Ready,
            _ => s.Reading.State == BedState.Empty,
        }).OrderBy(s => s.Reading.State != BedState.Wilting).ThenBy(Limit).ToList();
        if (beds.Count == 0)
        {
            return null;
        }

        var crop = only is not null && beds[0].Bed.Growing is not null ? page.CropOf(beds[0]) : null;
        var (title, note) = kind switch
        {
            GardenReminderKind.Water => ($"Water {crop ?? Many("crop")} {page.Clock.Today}", Thirst(page, beds)),
            GardenReminderKind.Harvest => (crop is null ? $"{Many("crop")} ready to harvest" : $"{crop} ready to harvest", new StatusText(only is null ? Crops(page, beds) : page.NameOf(beds[0]), Tone.Plain)),
            _ => ($"{beds.Count} empty {(beds.TrueForAll(b => b.Pot) ? "flowerpot" : beds.TrueForAll(b => !b.Pot) ? "bed" : "beds and pot")}{(beds.Count == 1 ? string.Empty : "s")}", new StatusText(HeaderWords.Capital(page.Where(beds)), Tone.Plain)),
        };
        return new(kind, garden.Home, beds, only is not null, at, kind == GardenReminderKind.Water ? beds.Select(Limit).Where(l => l > page.Clock.Now).Min() : null, title, note);

        string Many(string what) => HeaderWords.Counted(beds.Count, what);
    }

    // When it's too late for a crop: once it's dead if it wilts already, else once it wilts.
    private static DateTimeOffset? Limit(BedSpot spot) => spot.Reading.State == BedState.Wilting ? spot.Reading.DiesAt : spot.Reading.WaterBy;

    /// <summary>What wilts and when it dies, else what wilts first.</summary>
    private static StatusText Thirst(GardenPage page, List<BedSpot> beds)
    {
        var clock = page.Clock;
        var wilting = beds.Count(b => b.Reading.State == BedState.Wilting);
        var limit = Limit(beds[0]);
        var when = limit is { } at && at > clock.Now ? clock.When(clock.Due(at)) : null;
        var first = HeaderWords.Capital(page.Where([beds[0]]));
        if (wilting > 0)
        {
            return new(
                wilting == 1 ? $"{first} is wilting and {(when is null ? "can die any moment" : $"dies {when}")}"
                    : $"{(wilting == beds.Count ? $"All {wilting}" : wilting)} are wilting, and the first {(when is null ? "can die any moment" : $"dies {when}")}",
                Tone.Lost);
        }

        var who = beds.Count == 1 ? first : "The first";
        return new(beds[0].Reading.WiltsAt is null && limit is { } by ? $"{who} needs water {clock.By(clock.Due(by))}" : $"{who} wilts {(limit is { } wilts ? clock.Wilts(wilts) : null)}", Tone.Attention);
    }

    private static string Crops(GardenPage page, List<BedSpot> beds)
    {
        var crops = beds.Select(page.CropOf).Distinct().ToList();
        return crops.Count <= 3 ? GoalWords.Listed(crops) : $"{crops[0]}, {crops[1]} and {crops.Count - 2} more kinds";
    }
}
