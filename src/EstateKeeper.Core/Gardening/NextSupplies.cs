using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Core.Gardening;

/// <summary>A line of a plan's shopping list.</summary>
/// <param name="Item">The seed, soil or crop.</param>
/// <param name="Quantity">How many the player is to have, with those that are there. What the plan's own harvest or gathering gives isn't in it.</param>
/// <param name="Buys">How many of them have to be bought. The others are with a retainer.</param>
public sealed record SupplyLine(uint Item, int Quantity, int Buys);

/// <summary>
/// Works out one stage of a plan and writes the plan's shopping list: what the next stage takes, and nothing that a good
/// harvest may still make unnecessary (specification approved by Renomaly, 2026-12-26). Shopping does the rest, as with
/// every other list.
/// </summary>
public static class NextSupplies
{
    /// <summary>Gets whether a plan may be bought for now. One that's paused, or waits for the player's OK, buys nothing.</summary>
    /// <param name="use">The plan.</param>
    public static bool Goes(CrossUse use)
    {
        ArgumentNullException.ThrowIfNull(use);
        return use is { Rests: false, DoneAt: null, Asks: null, Late: not null, Limits.Known: true } && use.Fork is not { Stops: true };
    }

    /// <summary>Gets what belongs on a plan's shopping list now.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="stage">Its next stage (<see cref="PlanToday.Next"/>), or null when it takes nothing any more.</param>
    /// <param name="shares">What there is for the plans, wherever it is.</param>
    /// <param name="bags">How many of an item are in the player's bags for the plan.</param>
    /// <param name="offers">How the player comes by an item: Shopping leaves what they gather or trade something for to them.</param>
    public static IReadOnlyList<SupplyLine> Of(CrossUse use, PlanStage? stage, CrossShares shares, Func<uint, int> bags, Func<uint, SeedOffer> offers)
    {
        ArgumentNullException.ThrowIfNull(shares);
        ArgumentNullException.ThrowIfNull(bags);
        ArgumentNullException.ThrowIfNull(offers);
        if (!Goes(use) || stage is null)
        {
            return [];
        }

        var lacks = Lacks(use, stage, shares);
        List<SupplyLine> lines = [];
        foreach (var item in stage.Items)
        {
            var buys = offers(item.Item).For(use.GathersNext) is { ByHand: true } ? 0 : lacks[item.Item];
            if (buys > 0)
            {
                // Shopping counts everything that's there, also the crops the plan has grown.
                lines.Add(new(item.Item, shares.Has(use, item.Item) + buys, buys));
            }
            else if (bags(item.Item) < item.Have)
            {
                lines.Add(new(item.Item, item.Have, 0));
            }
        }

        return lines;
    }

    /// <summary>Gets what another plugin gathers for a plan's next stage. What it brings is counted, so this is always what's still missing.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="stage">Its next stage, or null when it takes nothing any more.</param>
    /// <param name="shares">What there is for the plans, wherever it is.</param>
    /// <param name="offers">How the player comes by an item.</param>
    public static IReadOnlyList<GatherLine> Gathers(CrossUse use, PlanStage? stage, CrossShares shares, Func<uint, SeedOffer> offers)
    {
        ArgumentNullException.ThrowIfNull(shares);
        ArgumentNullException.ThrowIfNull(offers);
        if (!Goes(use) || stage is null || use is not { Gathers: true, GathersForMe: true })
        {
            return [];
        }

        var lacks = Lacks(use, stage, shares);
        return [.. stage.Items.Where(i => lacks[i.Item] > 0 && offers(i.Item).CanGather).Select(i => new GatherLine(i.Item, lacks[i.Item]))];
    }

    // How many of each thing a stage takes that have to come from outside. Of the seeds the plan crosses itself those are only the ones it starts with.
    private static Dictionary<uint, int> Lacks(CrossUse use, PlanStage stage, CrossShares shares)
    {
        var crossed = use.Strategy.Crosses.Keys.Select(c => Crops.Find(c)?.Seed ?? 0).ToHashSet();
        var lacks = shares.For(use).ToDictionary(l => l.Item, l => l.Missing);
        return stage.Items.ToDictionary(i => i.Item, i => crossed.Contains(i.Item) ? Math.Min(i.Need - i.Have, lacks.GetValueOrDefault(i.Item)) : i.Need - i.Have);
    }

    /// <summary>Gets the shopping list of a plan, or null while it has none.</summary>
    /// <param name="data">The saved data.</param>
    /// <param name="use">The plan.</param>
    public static DecorProject? ListOf(EstateData data, CrossUse use)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(use);
        return data.DecorProjects.Find(p => p.PlanId == use.Id);
    }

    /// <summary>Gets the plan a shopping list belongs to, or null for any other list.</summary>
    /// <param name="data">The saved data.</param>
    /// <param name="list">The list.</param>
    public static CrossUse? PlanOf(EstateData data, Guid? list)
    {
        ArgumentNullException.ThrowIfNull(data);
        return list is { } id && data.DecorProjects.Find(p => p.Id == id)?.PlanId is { } plan ? data.Crossbreeding?.Find(u => u.Id == plan) : null;
    }

    /// <summary>
    /// Writes a plan's list, and keeps the seeds and soils that are there for all of its steps, so that no other list counts
    /// them as its own.
    /// </summary>
    /// <param name="data">The saved data.</param>
    /// <param name="use">The plan.</param>
    /// <param name="lines">What belongs on the list.</param>
    /// <param name="shares">What there is for the plans.</param>
    /// <param name="title">What the list is called.</param>
    /// <param name="nameOf">What the game calls an item.</param>
    /// <param name="now">The time now.</param>
    /// <returns>Whether anything changed.</returns>
    public static bool Write(EstateData data, CrossUse use, IReadOnlyList<SupplyLine> lines, CrossShares shares, string title, Func<uint, string> nameOf, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(shares);
        ArgumentNullException.ThrowIfNull(nameOf);
        var keeps = shares.Kept.Select(k => (k.Item, Count: shares.Of(use, k.Item))).Where(k => k.Count > 0).ToDictionary(k => k.Item, k => k.Count);
        var changed = false;
        if (ListOf(data, use) is not { } list)
        {
            if (lines.Count == 0 && keeps.Count == 0)
            {
                return false;
            }

            data.DecorProjects.Add(list = new() { Name = title, Kind = ListKind.Shopping, CreatedAt = now, PlanId = use.Id });
            changed = true;
        }

        if (list.Name != title)
        {
            (list.Name, changed) = (title, true);
        }

        changed |= data.Wishlist.RemoveAll(w => w.ProjectId == list.Id && lines.All(l => l.Item != w.ItemId)) > 0;
        foreach (var line in lines)
        {
            if (data.Wishlist.Find(w => w.ProjectId == list.Id && w.ItemId == line.Item) is not { } item)
            {
                ShoppingLists.Add(data.Wishlist, list.Id, line.Item, nameOf(line.Item), line.Quantity, ItemQuality.Any);
                changed = true;
            }
            else if (item.Quantity != line.Quantity || item.Acquired != 0 || item.ThisTrip is not null)
            {
                (item.Quantity, item.Acquired, item.ThisTrip, changed) = (line.Quantity, 0, null, true);
            }
        }

        foreach (var item in data.DecorReservations.Where(r => r.ProjectId == list.Id).Select(r => r.ItemId).Union(keeps.Keys).ToList())
        {
            if (Reservations.Of(data.DecorReservations, list.Id, item) != keeps.GetValueOrDefault(item))
            {
                Reservations.Keep(data.DecorReservations, list.Id, item, keeps.GetValueOrDefault(item));
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// Lets go of the lists whose plan is done or gone: what they kept is free again, and what's still on them is the
    /// player's to keep or delete. An empty one goes with its plan.
    /// </summary>
    /// <param name="data">The saved data.</param>
    /// <returns>Whether anything changed.</returns>
    public static bool Release(EstateData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var over = data.DecorProjects.FindAll(p => p.PlanId is { } plan && data.Crossbreeding?.Exists(u => u.Id == plan && u.DoneAt is null) != true);
        foreach (var list in over)
        {
            if (data.Crossbreeding?.Exists(u => u.Id == list.PlanId) == true)
            {
                // The plan has everything, whatever is still on its list.
                data.Wishlist.RemoveAll(w => w.ProjectId == list.Id);
            }

            list.PlanId = null;
            data.DecorReservations.RemoveAll(r => r.ProjectId == list.Id);
            if (!data.Wishlist.Exists(w => w.ProjectId == list.Id))
            {
                data.DecorProjects.Remove(list);
            }
        }

        return over.Count > 0;
    }

    /// <summary>Gives a plan back the list it had, for a player who takes back that they stopped it.</summary>
    /// <param name="data">The saved data.</param>
    /// <param name="use">The plan.</param>
    /// <param name="list">The list it had, or null.</param>
    public static void Return(EstateData data, CrossUse use, Guid? list)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(use);
        if (list is { } id && data.DecorProjects.Find(p => p.Id == id) is { PlanId: null } had)
        {
            had.PlanId = use.Id;
        }
    }

    /// <summary>Gets what may still be spent for a plan.</summary>
    /// <param name="use">The plan.</param>
    /// <param name="spent">What has been spent for it.</param>
    public static long Left(CrossUse use, long spent)
    {
        ArgumentNullException.ThrowIfNull(use);
        return use.Limits is { Gil: < long.MaxValue and var most } ? Math.Max(0, most - spent) : long.MaxValue;
    }
}
