using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Watchlist;

/// <summary>One of the player's own viewing checklist criteria.</summary>
public sealed class ViewingCriterion
{
    /// <summary>Gets or sets the criterion's id; ticks refer to it, so renaming or reordering keeps them.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the short name shown on the chip.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional hover description.</summary>
    public string Description { get; set; } = string.Empty;
}

/// <summary>A ready-made checklist the player can start from.</summary>
/// <param name="Name">The set's name, such as "Venue".</param>
/// <param name="Items">Each criterion's name and description.</param>
public sealed record ChecklistSet(string Name, IReadOnlyList<(string Name, string Description)> Items);

/// <summary>
/// The player's own viewing checklist, one list for every watched plot (Renomaly's approved concept, 2026-12-12):
/// create, rename, describe, reorder and remove criteria, or start from a ready-made set.
/// </summary>
public static class ViewingChecklist
{
    /// <summary>The most criteria a checklist holds.</summary>
    public const int Max = 12;

    // The default six keep fixed ids, so ticks from the first fixed checklist carry over to them.
    private static readonly (ViewingItem Old, Guid Id, string Name, string Description)[] DefaultItems =
    [
        (ViewingItem.PreferredDistrict, new Guid("6f0a3a51-1b4e-4c55-9d0f-1a2b3c4d5e01"), "Preferred district", "In the district you'd most like to live in."),
        (ViewingItem.NearFriends, new Guid("6f0a3a51-1b4e-4c55-9d0f-1a2b3c4d5e02"), "Near friends / FC", "Close to your friends' homes or your Free Company house."),
        (ViewingItem.NiceView, new Guid("6f0a3a51-1b4e-4c55-9d0f-1a2b3c4d5e03"), "Nice view", "A view you like from the yard or the door."),
        (ViewingItem.NearAmenities, new Guid("6f0a3a51-1b4e-4c55-9d0f-1a2b3c4d5e04"), "Near amenities", "Close to the ward's shops, crafting stations and other handy spots."),
        (ViewingItem.MarketBoardClose, new Guid("6f0a3a51-1b4e-4c55-9d0f-1a2b3c4d5e05"), "Market board close", "A short walk to the ward's market board."),
        (ViewingItem.UpgradePotential, new Guid("6f0a3a51-1b4e-4c55-9d0f-1a2b3c4d5e06"), "Upgrade potential", "Suitable as a temporary home before relocating to a plot you like more."),
    ];

    /// <summary>Gets the ready-made sets, Default last.</summary>
    public static IReadOnlyList<ChecklistSet> Sets { get; } =
    [
        new("Decorating",
        [
            ("Nice view", "A view you like from the yard or the door."),
            ("Flat yard", "A yard that's easy to decorate: flat and open, not cut up by paths or slopes."),
            ("Corner plot", "Open on more than one side, so there's more to see and fewer neighbours."),
            ("Interesting surroundings", "Water, cliffs, trees or landmarks nearby that suit your ideas."),
            ("Good lighting", "Looks good at the times of day you'll be there."),
        ]),
        new("Free Company",
        [
            ("Near friends / FC", "Close to your friends' homes or your Free Company house."),
            ("Medium or large", "Big enough for the whole company and its workshop."),
            ("Near aetheryte", "Close to a ward aetheryte or shard, so members get there quickly."),
            ("Near amenities", "Close to the ward's shops, crafting stations and other handy spots."),
            ("Room for everyone", "Space inside and in the yard for events and gatherings."),
        ]),
        new("Venue",
        [
            ("Easy to find", "Close to the ward entrance or aetheryte, so guests find it quickly."),
            ("Room for a stage", "Big enough yard or interior for performers."),
            ("Near aetheryte", "Quick for guests to reach."),
            ("Parking space for mounts", "Room outside for guests to dismount without crowding the door."),
            ("Quiet neighbours", "No busy venue or noisy house right next door."),
        ]),
        new("Default", DefaultItems.Select(d => (d.Name, d.Description)).ToList()),
    ];

    /// <summary>Gets the default six criteria, with their fixed ids.</summary>
    public static List<ViewingCriterion> Defaults() =>
        DefaultItems.Select(d => new ViewingCriterion { Id = d.Id, Name = d.Name, Description = d.Description }).ToList();

    /// <summary>
    /// Sets up the checklist on first use (the default six) and carries ticks from the first fixed checklist over.
    /// Returns whether anything changed.
    /// </summary>
    public static bool Ensure(EstateData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var changed = false;
        if (data.ViewingChecklist is null)
        {
            data.ViewingChecklist = Defaults();
            changed = true;
        }

        foreach (var plot in data.Watchlist ?? [])
        {
            if (plot.Ticked is not { Count: > 0 } && plot.Crossed is not { Count: > 0 })
            {
                continue;
            }

            foreach (var item in plot.Ticked ?? [])
            {
                if (IdOf(item) is { } id && data.ViewingChecklist.Any(c => c.Id == id) && !plot.Yes.Contains(id))
                {
                    plot.Yes.Add(id);
                }
            }

            foreach (var item in plot.Crossed ?? [])
            {
                if (IdOf(item) is { } id && data.ViewingChecklist.Any(c => c.Id == id) && !plot.No.Contains(id) && !plot.Yes.Contains(id))
                {
                    plot.No.Add(id);
                }
            }

            plot.Ticked = [];
            plot.Crossed = [];
            changed = true;
        }

        return changed;
    }

    /// <summary>Adds a criterion, unless the checklist is full. Returns it, or null.</summary>
    public static ViewingCriterion? Add(EstateData data, string name, string description = "")
    {
        var list = data.ViewingChecklist ??= Defaults();
        if (list.Count >= Max)
        {
            return null;
        }

        var added = new ViewingCriterion { Name = name.Trim(), Description = description.Trim() };
        list.Add(added);
        return added;
    }

    /// <summary>How many watched plots have a tick or cross on the criterion.</summary>
    public static int PlotsMarked(EstateData data, Guid criterion) =>
        (data.Watchlist ?? []).Count(p => p.MarkOf(criterion) != ViewingMark.None);

    /// <summary>How many watched plots have any tick or cross.</summary>
    public static int PlotsMarked(EstateData data) => (data.Watchlist ?? []).Count(p => p.HasMarks);

    /// <summary>Removes a criterion and clears its ticks on every plot.</summary>
    public static void Remove(EstateData data, Guid criterion)
    {
        data.ViewingChecklist?.RemoveAll(c => c.Id == criterion);
        foreach (var plot in data.Watchlist ?? [])
        {
            plot.Clear(criterion);
        }
    }

    /// <summary>Moves a criterion from one position to another.</summary>
    public static void Move(EstateData data, int from, int to)
    {
        var list = data.ViewingChecklist;
        if (list is null || from < 0 || from >= list.Count || to < 0 || to >= list.Count || from == to)
        {
            return;
        }

        var item = list[from];
        list.RemoveAt(from);
        list.Insert(to, item);
    }

    /// <summary>Replaces the checklist with a ready-made set. Ticks on criteria that are gone are cleared.</summary>
    public static void Apply(EstateData data, ChecklistSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        var fresh = set.Name == "Default"
            ? Defaults()
            : set.Items.Select(i => new ViewingCriterion { Name = i.Name, Description = i.Description }).ToList();
        var kept = fresh.Select(c => c.Id).ToHashSet();
        foreach (var plot in data.Watchlist ?? [])
        {
            plot.Yes.RemoveAll(id => !kept.Contains(id));
            plot.No.RemoveAll(id => !kept.Contains(id));
        }

        data.ViewingChecklist = fresh;
    }

    private static Guid? IdOf(ViewingItem item) => DefaultItems.FirstOrDefault(d => d.Old == item) is { Name: not null } d ? d.Id : null;
}
