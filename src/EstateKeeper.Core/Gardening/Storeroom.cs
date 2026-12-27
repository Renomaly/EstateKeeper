using EstateKeeper.Core.Estates;

namespace EstateKeeper.Core.Gardening;

/// <summary>A time that a patch spent in the outdoor storeroom. Saved.</summary>
public sealed class PatchRest
{
    /// <summary>Gets or sets when it was put there.</summary>
    public DateTimeOffset From { get; set; }

    /// <summary>Gets or sets when it came back, or up to when its dates have been moved while it's still there.</summary>
    public DateTimeOffset To { get; set; }
}

/// <summary>
/// Garden patches in the outdoor storeroom. Their crops stay as they are there: they don't grow, and they need no water. So a
/// stored patch comes back with the same time left, and every date that hangs on it moves along ("Storing a patch",
/// specification approved by Renomaly, 2026-12-26). In the player's inventory a patch loses its crops.
/// </summary>
public static class Storeroom
{
    private const int RestsAtMost = 10;

    /// <summary>A patch has been put into the storeroom. Until it's back nothing is done with it, and no reminder counts it.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch.</param>
    /// <param name="now">The time now.</param>
    public static void Put(Estate home, Planter planter, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(planter);
        if (planter.Kind == PlanterKind.Flowerpot || home.Garden?.Planters.Remove(planter) != true)
        {
            return;
        }

        // Older ones matter to no crop that still grows.
        planter.Rests = [.. (planter.Rests ?? []).TakeLast(RestsAtMost - 1), new() { From = now, To = now }];
        home.Garden.Stored.Add(planter);
    }

    /// <summary>A stored patch stands in the garden again.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch.</param>
    /// <param name="number">The number it has there now.</param>
    /// <param name="book">What hangs on the patches.</param>
    /// <param name="now">The time now.</param>
    public static void Back(Estate home, Planter planter, int number, PatchBook book, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(book);
        if (home.Garden is not { } garden || !garden.Stored.Contains(planter))
        {
            return;
        }

        Keep([home], book, now);
        garden.Stored.Remove(planter);
        MakeRoom(home, number, book);
        Renumber(home, planter, garden.Planters.Exists(p => Stands(p, number)) ? FreeNumber(garden) : number, book);
        garden.Add(planter);

        // The dates of a plan that went on in other patches meanwhile are worked out again.
        foreach (var use in book.Plans.Where(u => u.DoneAt is null && Open(u, home, planter).Count > 0 && u.Plantings.Exists(p => p.HarvestedAt is null && !p.IsIn(home.Id, planter.Number))))
        {
            use.Corrected = true;
        }
    }

    /// <summary>Another patch gets a number that a stored one still has, so that one is known by another number from now on.</summary>
    /// <param name="home">The home.</param>
    /// <param name="number">The number.</param>
    /// <param name="book">What hangs on the patches.</param>
    public static void MakeRoom(Estate home, int number, PatchBook book)
    {
        ArgumentNullException.ThrowIfNull(home);
        if (home.Garden is { } garden && garden.Stored.Find(p => Stands(p, number)) is { } stored)
        {
            Renumber(home, stored, FreeNumber(garden), book);
        }
    }

    /// <summary>A stored patch won't come back. Its crops are lost to the plans they belong to.</summary>
    /// <param name="home">The home.</param>
    /// <param name="planter">The patch.</param>
    /// <param name="book">What hangs on the patches.</param>
    /// <param name="now">The time now.</param>
    public static void Forget(Estate home, Planter planter, PatchBook book, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(book);
        if (home.Garden?.Stored.Remove(planter) != true)
        {
            return;
        }

        GiveUp(home, planter, book, now);
    }

    /// <summary>
    /// Another patch stands in the place of one, which goes into the storeroom as it is. A plan goes on in the new one and without
    /// the crops of the old one: there may never be room for it again.
    /// </summary>
    /// <param name="home">The home.</param>
    /// <param name="old">The patch that made way.</param>
    /// <param name="kind">The kind of the new one.</param>
    /// <param name="book">What hangs on the patches.</param>
    /// <param name="now">The time now.</param>
    /// <returns>The new patch, or null when the old one didn't stand there.</returns>
    public static Planter? Swap(Estate home, Planter old, PlanterKind kind, PatchBook book, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(book);
        if (old.Kind == PlanterKind.Flowerpot || home.Garden is not { } garden || !garden.Planters.Contains(old))
        {
            return null;
        }

        var number = old.Number;
        GiveUp(home, old, book, now);
        if (old.Beds.Exists(b => b.Look is not (BedLook.Empty or BedLook.Unseen or BedLook.Dead)))
        {
            Put(home, old, now);
            MakeRoom(home, number, book);
        }
        else
        {
            // Without crops there's nothing to come back for.
            garden.Planters.Remove(old);
        }

        Planter planter = new() { Kind = kind, Number = number, Beds = [.. Enumerable.Range(1, Garden.BedsIn(kind)).Select(n => new Bed { Number = n, Look = BedLook.Empty, LookedAt = now, EmptySince = now })] };
        garden.Add(planter);
        return planter;
    }

    /// <summary>It wasn't swapped after all: the old patch still stands there.</summary>
    /// <param name="home">The home.</param>
    /// <param name="old">The patch that was thought to have made way.</param>
    /// <param name="planter">The one that was thought to stand there.</param>
    /// <param name="book">What hangs on the patches.</param>
    /// <param name="now">The time now.</param>
    /// <returns>Whether everything is again as it was. Once something grows in the new patch, it does stand there.</returns>
    public static bool SwapBack(Estate home, Planter old, Planter planter, PatchBook book, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(planter);
        ArgumentNullException.ThrowIfNull(book);
        if (home.Garden is not { } garden || !garden.Planters.Contains(planter) || planter.Beds.Exists(b => b.Look != BedLook.Empty))
        {
            return false;
        }

        GiveUp(home, planter, book, now);
        garden.Planters.Remove(planter);
        if (garden.Stored.Contains(old))
        {
            Back(home, old, planter.Number, book, now);
        }
        else
        {
            garden.Add(old);
        }

        return true;
    }

    /// <summary>Time stands still for everything in the storerooms: all dates that hang on it move along, as if the patches came back now.</summary>
    /// <param name="homes">The homes.</param>
    /// <param name="book">What hangs on the patches.</param>
    /// <param name="now">The time now.</param>
    public static void Keep(IEnumerable<Estate> homes, PatchBook book, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(homes);
        ArgumentNullException.ThrowIfNull(book);
        Dictionary<CrossUse, TimeSpan> moves = [];
        var stored = homes.SelectMany(h => (h.Garden?.Stored ?? []).Select(p => (Home: h, Planter: p))).ToList();
        foreach (var (home, planter) in stored)
        {
            if (planter.Rests is not [.., var rest] || now - rest.To is not { Ticks: > 0 } by)
            {
                continue;
            }

            // Where nothing grows, no time is lost: only what could have been harvested or planted since then is late.
            var grows = Grows(planter, rest.To);
            rest.To = now;
            planter.Beds.ForEach(b => b.Move(by));
            foreach (var told in book.Records?.Latest.Where(r => r.Home == home.Id).SelectMany(r => r.Beds).Where(b => b.IsIn(planter)) ?? [])
            {
                told.Was.Move(by);
                told.Is.Move(by);
                told.Rested += by;
            }

            foreach (var use in book.Plans.Where(u => u.DoneAt is null))
            {
                var open = Open(use, home, planter);
                var late = grows ? by : open.Select(p => now - (p.PlantedAt is null ? p.From : p.To)).DefaultIfEmpty().Max();
                late = late > by ? by : late;
                if (late <= TimeSpan.Zero)
                {
                    continue;
                }

                foreach (var planting in open)
                {
                    planting.From += planting.PlantedAt is null ? late : TimeSpan.Zero;
                    planting.To += late;
                }

                moves[use] = moves.GetValueOrDefault(use) > late ? moves[use] : late;
            }
        }

        foreach (var (use, by) in moves)
        {
            // Whoever stores a patch knows that it takes longer.
            if (use.Limits is { Known: true } limits)
            {
                limits.DoneBy += by;
            }

            if (use.Plantings.TrueForAll(p => p.HarvestedAt is not null || stored.Exists(s => p.IsIn(s.Home.Id, s.Planter.Number))))
            {
                (use.Early, use.Late) = (use.Early + by, use.Late + by);
            }
        }
    }

    /// <summary>Gets whether anything in a patch still has to grow at a moment.</summary>
    /// <param name="planter">The patch.</param>
    /// <param name="at">The moment.</param>
    public static bool Grows(Planter planter, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(planter);
        return planter.Beds.Exists(b => Grows(b, at));
    }

    /// <summary>Gets whether a crop still has to grow at a moment.</summary>
    /// <param name="bed">Its bed.</param>
    /// <param name="at">The moment.</param>
    public static bool Grows(Bed bed, DateTimeOffset at) => BedReading.Of(bed, at).State is BedState.Growing or BedState.WaterSoon or BedState.Wilting;

    // Plans go on without what grows in a patch, and without what they were going to plant there.
    private static void GiveUp(Estate home, Planter planter, PatchBook book, DateTimeOffset now)
    {
        foreach (var use in book.Plans.Where(u => u.DoneAt is null))
        {
            foreach (var planting in Open(use, home, planter))
            {
                (planting.HarvestedAt, use.Corrected) = (planting.PlantedAt is null ? null : now, true);
            }

            use.Plantings.RemoveAll(p => p.PlantedAt is null && p.IsIn(home.Id, planter.Number));
        }
    }

    private static List<CrossPlanting> Open(CrossUse use, Estate home, Planter planter) => use.Plantings.FindAll(p => p.HarvestedAt is null && p.IsIn(home.Id, planter.Number));

    private static bool Stands(Planter planter, int number) => planter.Kind != PlanterKind.Flowerpot && planter.Number == number;

    private static int FreeNumber(Garden garden) => 1 + garden.Planters.Concat(garden.Stored).Where(p => p.Kind != PlanterKind.Flowerpot).Select(p => p.Number).DefaultIfEmpty().Max();

    // It's still the same patch, so everything that was written down about it goes with it.
    private static void Renumber(Estate home, Planter planter, int number, PatchBook book)
    {
        var was = planter.Number;
        if (was == number)
        {
            return;
        }

        foreach (var planting in book.Plans.SelectMany(u => u.Plantings).Where(p => p.IsIn(home.Id, was)))
        {
            planting.Patch = number;
        }

        foreach (var harvest in book.Harvests?.Latest.Where(h => !h.Pot && h.Home == home.Id && h.Patch == was) ?? [])
        {
            harvest.Patch = number;
        }

        foreach (var record in book.Records?.Latest.Where(r => r.Home == home.Id) ?? [])
        {
            foreach (var told in record.Beds.Where(b => b.IsIn(planter)))
            {
                told.Patch = number;
            }

            for (var said = record.Harvest; said is not null; said = said.Was)
            {
                said.Patch = said.IsIn(planter) ? number : said.Patch;
            }
        }

        planter.Number = number;
    }
}

/// <summary>What was written down about patches by their numbers.</summary>
/// <param name="Plans">The growing plans.</param>
/// <param name="Harvests">What the harvests gave, or null.</param>
/// <param name="Records">The player's own records, or null.</param>
public sealed record PatchBook(IReadOnlyCollection<CrossUse> Plans, HarvestLog? Harvests, OwnRecords? Records);
