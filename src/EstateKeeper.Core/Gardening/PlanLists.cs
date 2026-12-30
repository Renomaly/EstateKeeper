using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Gardening;

/// <summary>
/// The shopping lists that growing plans write, put aside. Gardening comes to stable once all of it has been tested
/// (Renomaly, 2026-12-28). Until then a player who goes from testing to stable has gardens and plans that stable doesn't
/// show. Those stay where they are in the saved data, since nothing else looks at them. Their shopping lists stand among the
/// player's own and would be shown and bought from, so they wait here, and come back with the next testing build.
/// </summary>
public sealed class PlanLists
{
    /// <summary>Gets or sets the lists.</summary>
    public List<DecorProject> Lists { get; set; } = [];

    /// <summary>Gets or sets what's on them.</summary>
    public List<WishlistItem> Items { get; set; } = [];

    /// <summary>Gets or sets what they keep of what the player has.</summary>
    public List<DecorReservation> Kept { get; set; } = [];

    /// <summary>Gets or sets the shopping runs that were for them alone.</summary>
    public List<ShoppingRunRecord> Runs { get; set; } = [];

    /// <summary>Puts the plans' lists aside for a build without Gardening, or back for one with it. Called once the data is loaded.</summary>
    /// <param name="data">The saved data.</param>
    /// <param name="gardening">Whether the build has Gardening.</param>
    /// <returns>Whether anything changed.</returns>
    public static bool Settle(EstateData data, bool gardening)
    {
        ArgumentNullException.ThrowIfNull(data);
        return gardening ? PutBack(data) : PutAside(data);
    }

    private static bool PutAside(EstateData data)
    {
        var lists = data.DecorProjects.FindAll(p => p.PlanId is not null);
        if (lists.Count == 0)
        {
            return false;
        }

        var ids = lists.Select(l => l.Id).ToHashSet();
        var aside = data.PlanListsAside ??= new();
        aside.Lists.AddRange(lists);
        aside.Items.AddRange(Taken(data.Wishlist, w => w.ProjectId is { } list && ids.Contains(list)));
        aside.Kept.AddRange(Taken(data.DecorReservations, r => ids.Contains(r.ProjectId)));
        aside.Runs.AddRange(Taken(data.ShoppingHistory, r => ShoppingHistory.SourcesOf(r).All(s => s is { } list && ids.Contains(list))));
        data.DecorProjects.RemoveAll(p => p.PlanId is not null);
        return true;
    }

    private static bool PutBack(EstateData data)
    {
        if (data.PlanListsAside is not { } aside)
        {
            return false;
        }

        // Should one of them be there all the same, the one that's there counts. A testing build from before lists were put
        // aside knows nothing of the ones that wait here: it writes its plans new ones, and a plan has only one list. When
        // stable has put the new one aside as well, the last one that came here is the newest.
        var there = data.DecorProjects.Select(p => p.Id).ToHashSet();
        foreach (var list in aside.Lists)
        {
            if ((data.DecorProjects.Find(p => p.PlanId == list.PlanId) ?? aside.Lists.FindLast(p => p.PlanId == list.PlanId)) is { } newer && newer.Id != list.Id)
            {
                there.Add(list.Id);
                foreach (var run in data.ShoppingHistory.Concat(aside.Runs))
                {
                    run.ProjectId = run.ProjectId == list.Id ? newer.Id : run.ProjectId;
                    run.Projects.FindAll(p => p.ProjectId == list.Id).ForEach(p => p.ProjectId = newer.Id);
                }
            }
        }

        data.DecorProjects.AddRange(aside.Lists.Where(l => !there.Contains(l.Id)));
        data.Wishlist.AddRange(aside.Items.Where(i => i.ProjectId is { } list && !there.Contains(list)));
        data.DecorReservations.AddRange(aside.Kept.Where(k => !there.Contains(k.ProjectId)));

        // The runs are kept newest first.
        var runs = data.ShoppingHistory.Select(r => r.Id).ToHashSet();
        List<ShoppingRunRecord> all = [.. data.ShoppingHistory.Concat(aside.Runs.Where(r => !runs.Contains(r.Id))).OrderByDescending(r => r.Ended)];
        data.ShoppingHistory.Clear();
        data.ShoppingHistory.AddRange(all);
        data.PlanListsAside = null;
        return true;
    }

    private static List<T> Taken<T>(List<T> from, Predicate<T> which)
    {
        var taken = from.FindAll(which);
        from.RemoveAll(which);
        return taken;
    }
}
