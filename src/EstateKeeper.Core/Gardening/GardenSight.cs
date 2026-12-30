namespace EstateKeeper.Core.Gardening;

/// <summary>What the game says once something was done to a bed. It says so only to whoever did it.</summary>
public enum GardenSaid
{
    /// <summary>"You plant seeds in the 1st bed, 1st patch."</summary>
    Planted,

    /// <summary>"You fertilize the crop."</summary>
    Fertilized,

    /// <summary>"This crop has already been sufficiently fertilized."</summary>
    RefusedFertilizer,

    /// <summary>"This crop is doing well.", once it was tended.</summary>
    Tended,

    /// <summary>A crop was removed, withered or not.</summary>
    Removed,
}

/// <summary>What becomes of a yard's patches when others stand there. What hangs on their numbers and dates follows.</summary>
public interface IPatchStore
{
    /// <summary>A patch doesn't stand there any more: it's in the storeroom.</summary>
    /// <param name="planter">The patch.</param>
    void Store(Planter planter);

    /// <summary>A patch is back from the storeroom.</summary>
    /// <param name="planter">The patch.</param>
    void PutBack(Planter planter);

    /// <summary>A deluxe patch stands in the place of a smaller one.</summary>
    /// <param name="old">The smaller one.</param>
    /// <returns>The deluxe one.</returns>
    Planter? Swap(Planter old);
}

/// <summary>
/// Follows a garden while the player is there. The game keeps numbers about every bed, clicked or not, which change when
/// something is planted or taken out (<see cref="BedNumbers"/>); and it says when the player themselves has done something, though
/// not always where. So a change of the numbers and what was said about that time belong together, and one that nobody said
/// anything about is somebody else's work.
/// </summary>
/// <param name="home">The home.</param>
/// <param name="garden">Its garden.</param>
/// <param name="pots">Whether the player is in its rooms, with the flowerpots, and not in its yard.</param>
/// <param name="harvests">Where harvests are written down.</param>
/// <param name="store">What becomes of the patches.</param>
/// <param name="names">Names a bed's crop by its numbers. That's the same everywhere, so it's kept from one garden to the next.</param>
public sealed class GardenSight(Guid home, Garden garden, bool pots, HarvestLog harvests, IPatchStore store, CropNumber names)
{
    /// <summary>How far apart a change of the numbers and what the game says about it can be.</summary>
    public static readonly TimeSpan Together = TimeSpan.FromSeconds(4);

    /// <summary>How long the crops of a harvest may take to reach the bags.</summary>
    public static readonly TimeSpan IntoBags = TimeSpan.FromSeconds(2);

    // A larger patch that's put up this soon after a smaller one was cleared away stands in its place.
    private static readonly TimeSpan SwapTakes = TimeSpan.FromMinutes(30);

    // How long a bed that was opened counts as the one the player works on. Its menu can stay open for a while.
    private static readonly TimeSpan OpenAtMost = TimeSpan.FromMinutes(2);

    private readonly Dictionary<(int Slot, int Bed), BedNumbers> known = [];
    private readonly Dictionary<int, Planter> standing = [];

    // The patches whose numbers the game has filled in, and the beds whose zeros didn't count yet.
    private readonly HashSet<int> told = [];
    private readonly HashSet<(int Slot, int Bed)> doubted = [];
    private readonly List<Turn> turns = [];
    private readonly List<Word> words = [];
    private readonly List<Gain> gains = [];
    private readonly List<(Planter Planter, DateTimeOffset At)> cleared = [];
    private readonly List<(int Patch, int Bed, BedLook Look)> shown = [];
    private (int Slot, int Bed, DateTimeOffset At)? opened;
    private (Crop Crop, uint Soil, DateTimeOffset At)? picked;
    private bool settled;

    /// <summary>Gets the home.</summary>
    public Guid Home => home;

    /// <summary>Gets a value indicating whether these are the flowerpots in its rooms.</summary>
    public bool Pots => pots;

    /// <summary>The player opened a bed, or has it as their target. The game drops the target before it says what was done, so the last one counts.</summary>
    /// <param name="slot">The patch's or flowerpot's place.</param>
    /// <param name="bed">The bed, from 1.</param>
    /// <param name="now">The time now.</param>
    public void Open(int slot, int bed, DateTimeOffset now) => opened = (slot, bed, now);

    /// <summary>The planting window shows what the player picked. The game tells only there which soil it is.</summary>
    /// <param name="crop">The crop.</param>
    /// <param name="soil">The soil item.</param>
    /// <param name="now">The time now.</param>
    public void Pick(Crop crop, uint soil, DateTimeOffset now) => picked = (crop, soil, now);

    /// <summary>The game says that the player did something.</summary>
    /// <param name="what">What.</param>
    /// <param name="now">When.</param>
    public void Say(GardenSaid what, DateTimeOffset now) => words.Add(new(what, now, Opened(now), what == GardenSaid.Planted && now - picked?.At <= OpenAtMost ? picked : null));

    /// <summary>The game shows how the crop in the opened bed does.</summary>
    /// <param name="look">How.</param>
    /// <param name="crop">Which crop it says that is, or null when that can't be told.</param>
    /// <param name="now">The time now.</param>
    /// <returns>Whether that bed is known.</returns>
    public bool Show(BedLook look, Crop? crop, DateTimeOffset now)
    {
        if (Opened(now) is not { } on || BedAt(on.Slot, on.Bed) is not { } at)
        {
            return false;
        }

        if (known.TryGetValue(on, out var numbers) && !Waits(on))
        {
            if (crop is not null)
            {
                names.Check(numbers, crop);
            }

            names.Says(numbers, look);
            if (look is BedLook.Well or BedLook.Wilting && names.Grows(numbers))
            {
                at.Bed.NotRipe();
            }
        }

        at.Bed.See(look, crop, now);
        return true;
    }

    /// <summary>Gets the opened bed and its numbers for the log, which mustn't say where the home is.</summary>
    /// <param name="now">The time now.</param>
    public string Told(DateTimeOffset now) => Opened(now) is not { } on || BedAt(on.Slot, on.Bed) is not { } at ? "no known bed"
        : $"bed {on.Bed} of patch {at.Planter.Number} ({(known.TryGetValue(on, out var numbers) ? numbers.ToString() : "no numbers")})";

    /// <summary>Gets the beds that showed without a click how their crops do since this was last asked, for the log.</summary>
    public IReadOnlyList<(int Patch, int Bed, BedLook Look)> TakeShown()
    {
        List<(int Patch, int Bed, BedLook Look)> all = [.. shown];
        shown.Clear();
        return all;
    }

    /// <summary>Something came into the player's bags.</summary>
    /// <param name="item">The item.</param>
    /// <param name="count">How many.</param>
    /// <param name="now">When.</param>
    public void Got(uint item, int count, DateTimeOffset now) => gains.Add(new(item, count, now));

    /// <summary>Looks at what stands there. Called a few times a second.</summary>
    /// <param name="seen">All of the yard's patches, or all of the rooms' flowerpots.</param>
    /// <param name="whole">Whether the game has brought everything that stands there, so that what's missing is gone.</param>
    /// <param name="now">The time now.</param>
    /// <returns>Whether there's something new to save.</returns>
    public bool Look(IReadOnlyList<PatchSeen> seen, bool whole, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(seen);
        settled = whole;
        told.Clear();
        told.UnionWith(seen.Where(s => s.Told).Select(s => s.Slot));
        var news = Stand(seen, whole, now);
        if (whole && !pots && (garden.YardSeenAt is not { } last || now - last > OpenAtMost))
        {
            garden.YardSeenAt = now;
            news = true;
        }

        foreach (var patch in seen)
        {
            if (!standing.TryGetValue(patch.Slot, out var planter))
            {
                continue;
            }

            foreach (var bed in planter.Beds.Where(b => b.Number <= patch.Beds.Count))
            {
                var numbers = patch.Beds[bed.Number - 1].Own;
                if (!known.TryGetValue((patch.Slot, bed.Number), out var before))
                {
                    news |= Compare(patch.Slot, bed, numbers, now);
                }
                else if (before != numbers)
                {
                    turns.Add(new(patch.Slot, bed.Number, before, numbers, now, Opened(now) == (patch.Slot, bed.Number)));
                }
                else if (Waits((patch.Slot, bed.Number)))
                {
                    continue;
                }
                else if (numbers.Holds && bed is { Crop: 0, Look: not BedLook.Empty } && names.Of(numbers) is { } crop)
                {
                    // Nothing is noted about it, though the game has a crop there.
                    news |= bed.Notice(crop, now);
                }
                else if (!numbers.Holds && (doubted.Contains((patch.Slot, bed.Number)) || garden.Looks(bed)) && MeansEmpty(patch.Slot, bed))
                {
                    // Its zeros count by now, or the player wants everything looked at again, and an empty bed needs no click.
                    news |= garden.Looks(bed);
                    news |= Compare(patch.Slot, bed, numbers, now);
                }

                known[(patch.Slot, bed.Number)] = numbers;
                if (!Waits((patch.Slot, bed.Number)) && Shows(bed, numbers, now) is { } look)
                {
                    shown.Add((planter.Number, bed.Number, look));
                    news = true;
                }
            }
        }

        return Settle(now) | news;
    }

    // What the numbers show about how a crop does. That needs no click. Gets null when it's no news, or when they don't tell.
    private BedLook? Shows(Bed bed, BedNumbers numbers, DateTimeOffset now)
    {
        var crop = bed.Crop == 0 ? names.Of(numbers) : null;
        if (names.Ripe(numbers) && bed.Look is BedLook.Unseen or BedLook.Well or BedLook.Wilting)
        {
            bed.Ripens(crop, now);
            return BedLook.Ready;
        }

        // Not one that was watered too lately for that: the number follows a moment after the watering.
        if (names.Wilts(numbers) && bed.Look is BedLook.Unseen or BedLook.Well && BedReading.Of(bed, now).State != BedState.Dead && !bed.WateredWithin(names.Of(numbers)?.Wilts, now))
        {
            bed.See(BedLook.Wilting, crop, now);
            return BedLook.Wilting;
        }

        // Somebody has watered it since it was seen wilting. It can't have died meanwhile.
        if (names.Thrives(numbers) && bed.Look == BedLook.Wilting && now - (bed.WiltingFrom ?? bed.LookedAt) < BedReading.DiesAfter)
        {
            bed.See(BedLook.Well, crop, now);
            return BedLook.Well;
        }

        return null;
    }

    // Which patches stand there, and what became of the others.
    private bool Stand(IReadOnlyList<PatchSeen> seen, bool whole, DateTimeOffset now)
    {
        if (seen.Count == standing.Count && seen.All(s => standing.GetValueOrDefault(s.Slot) is { } p && p.Kind == s.Kind && garden.Planters.Contains(p))
            && garden.Planters.Count(p => p.Kind == PlanterKind.Flowerpot == pots) == seen.Count)
        {
            return false;
        }

        var match = PatchMatch.Of(garden, seen, pots, names);
        var news = false;
        foreach (var (patch, planter) in match.Same.Where(m => whole || m.Planter.Slot == m.Seen.Slot))
        {
            Keep(patch, planter);
        }

        // Until everything is there, one that's missing may still come, and one that's new may be a known one.
        if (!whole)
        {
            return news;
        }

        foreach (var planter in match.Gone)
        {
            Drop(planter);
            if (pots)
            {
                garden.Planters.Remove(planter);
            }
            else
            {
                store.Store(planter);
                cleared.Add((planter, now));
            }

            news = true;
        }

        foreach (var (patch, planter) in match.Back)
        {
            store.PutBack(planter);
            Keep(patch, planter);
        }

        foreach (var (patch, old) in match.Swapped)
        {
            Swap(patch, old);
        }

        foreach (var patch in match.New)
        {
            // It takes a while to clear the smaller one away and to put up the larger one.
            var made = patch.Kind == PlanterKind.Deluxe ? cleared.FindLast(c => now - c.At <= SwapTakes && c.Planter.Kind != PlanterKind.Deluxe && garden.Stored.Contains(c.Planter)) : default;
            if (made.Planter is { } way)
            {
                cleared.Remove(made);
                store.PutBack(way);
                Swap(patch, way);
                continue;
            }

            var taken = garden.Planters.Concat(garden.Stored).Where(p => p.Kind == PlanterKind.Flowerpot == pots).Select(p => p.Number).ToHashSet();
            Keep(patch, garden.Planter(patch.Kind, Enumerable.Range(1, taken.Count + 1).First(n => !taken.Contains(n))));
        }

        return news;

        void Swap(PatchSeen patch, Planter old)
        {
            Drop(old);
            if (store.Swap(old) is { } planter)
            {
                Keep(patch, planter);
            }
        }

        void Keep(PatchSeen patch, Planter planter)
        {
            if (standing.GetValueOrDefault(patch.Slot) != planter)
            {
                Forget(patch.Slot);
            }

            news |= planter.Slot != patch.Slot || !standing.ContainsValue(planter);
            (planter.Slot, standing[patch.Slot]) = (patch.Slot, planter);
        }

        void Drop(Planter planter)
        {
            foreach (var slot in standing.Where(s => s.Value == planter).Select(s => s.Key).ToList())
            {
                Forget(slot);
            }

            planter.Slot = null;
        }

        void Forget(int slot)
        {
            standing.Remove(slot);
            foreach (var key in known.Keys.Where(k => k.Slot == slot).ToList())
            {
                known.Remove(key);
            }

            turns.RemoveAll(t => t.Slot == slot);
        }
    }

    // What the numbers say about a bed that nobody has just worked on.
    private bool Compare(int slot, Bed bed, BedNumbers numbers, DateTimeOffset now)
    {
        doubted.Remove((slot, bed.Number));
        if (numbers.Holds)
        {
            return bed.Notice(names.Of(numbers), now);
        }

        if (!MeansEmpty(slot, bed))
        {
            doubted.Add((slot, bed.Number));
            return false;
        }

        var news = bed.Look != BedLook.Empty;
        bed.See(BedLook.Empty, null, now, told.Contains(slot));
        return news;
    }

    // Whether zeros mean that a bed is empty. One number in its patch that isn't 0 shows that the game has filled them in. While there's
    // none, zeros only count for a bed that nothing is known about, once everything that stands there has come: no crop is lost by it.
    private bool MeansEmpty(int slot, Bed bed) =>
        told.Contains(slot) || (settled && bed is { Look: BedLook.Unseen, Crop: 0 });

    // Whether a whole patch went to 0 at once, crops and all: that's the game taking its numbers away, and no harvest.
    private bool Vanished(Turn turn) =>
        !told.Contains(turn.Slot) && turns.Exists(t => t != turn && t.Slot == turn.Slot && t.At == turn.At && t.Before.Holds && !t.After.Holds);

    // Puts together what changed and what was said about it.
    private bool Settle(DateTimeOffset now)
    {
        var news = false;
        foreach (var turn in turns.Where(t => !t.Done).OrderBy(t => t.At).ToList())
        {
            if (BedAt(turn.Slot, turn.Bed) is not { } at)
            {
                turn.Done = true;
                continue;
            }

            // A bed that was harvested and planted again: one after the other.
            if (turns.Exists(t => !t.Done && t.At < turn.At && (t.Slot, t.Bed) == (turn.Slot, turn.Bed)))
            {
                continue;
            }

            var taken = turn.Before.Holds && !turn.After.Holds;
            var word = words.Find(w => !w.Done && (w.At - turn.At).Duration() <= Together && (taken ? w.What == GardenSaid.Removed : turn.After.Holds && w.What == GardenSaid.Planted) && Meant(w, turn));
            if (word is not null)
            {
                (word.Done, turn.Done, news) = (true, true, true);
                if (taken)
                {
                    at.Bed.Clear(turn.At);
                }
                else
                {
                    Plant(at.Planter, at.Bed, word, turn.After);
                }
            }
            else if (taken && turn.Open && !Vanished(turn))
            {
                // The game says nothing about a harvest, but the crops are in the bags soon after.
                if (now - turn.At >= IntoBags)
                {
                    Harvest(at.Planter, at.Bed, turn);
                    (turn.Done, news) = (true, true);
                }
            }
            else if (now - turn.At > Together)
            {
                turn.Done = true;
                news |= Compare(turn.Slot, at.Bed, turn.After, turn.At);
            }
        }

        foreach (var word in words.Where(w => !w.Done))
        {
            // What changes the numbers waits for them, and everything else for what came before it in that bed.
            var waits = word.What is GardenSaid.Planted or GardenSaid.Removed
                || turns.Exists(t => !t.Done && t.At <= word.At && word.On == (t.Slot, t.Bed)) || words.Exists(w => !w.Done && w.At < word.At && w.On == word.On);
            if (waits && now - word.At <= Together)
            {
                continue;
            }

            word.Done = true;
            if (word.On is { } on && BedAt(on.Slot, on.Bed) is { } at)
            {
                news |= Do(word, at.Planter, at.Bed);
            }
        }

        turns.RemoveAll(t => t.Done && now - t.At > 2 * Together);
        words.RemoveAll(w => w.Done && now - w.At > 2 * Together);
        gains.RemoveAll(g => now - g.At > 2 * Together);
        return news;
    }

    // What the player did, by what the game said alone.
    private bool Do(Word word, Planter planter, Bed bed)
    {
        switch (word.What)
        {
            case GardenSaid.Planted when word.Picked is not null:
                Plant(planter, bed, word, null);
                break;
            case GardenSaid.Fertilized:
                bed.Fertilize(word.At);
                break;
            case GardenSaid.RefusedFertilizer:
                bed.RefusesFertilizer(word.At);
                break;
            case GardenSaid.Tended:
                if (word.On is not { } on || !known.TryGetValue(on, out var numbers) || !names.Ripe(numbers))
                {
                    bed.See(BedLook.Well, null, word.At);
                }

                bed.Water(word.At);
                break;
            case GardenSaid.Removed:
                bed.Clear(word.At);
                break;
            default:
                return false;
        }

        return true;
    }

    private void Plant(Planter planter, Bed bed, Word word, BedNumbers? numbers)
    {
        if (word.Picked is not { } pick)
        {
            // It was planted just now, whatever it is.
            var crop = numbers is { } said ? names.Of(said) : null;
            if (crop is null)
            {
                bed.Notice(null, word.At);
            }
            else
            {
                planter.Plant(bed.Number, crop, 0, word.At);
            }

            return;
        }

        if (numbers is { } says)
        {
            names.Check(says, pick.Crop);
        }

        planter.Plant(bed.Number, pick.Crop, pick.Soil, word.At);
    }

    private void Harvest(Planter planter, Bed bed, Turn turn)
    {
        if (bed.Growing is { } crop)
        {
            // Beds that are harvested one right after the other: each gets what came in nearest to it.
            var near = gains.Where(g => !g.Done && (g.At - turn.At).Duration() <= Together && turns.Where(t => t.Before.Holds && !t.After.Holds).MinBy(t => (t.At - g.At).Duration()) == turn).ToList();
            var seed = near.Find(g => Crops.OfSeed(g.Item) is not null);

            // A flower's colour isn't known before it's picked, and each colour is another item.
            var fruit = near.Where(g => crop.PotOnly ? Crops.OfSeed(g.Item) is null : g.Item == crop.Item).ToList();
            fruit.ForEach(g => g.Done = true);
            if (seed is not null)
            {
                seed.Done = true;
            }

            harvests.Add(home, planter, bed, fruit.Sum(g => g.Count), seed is null ? 0 : Crops.OfSeed(seed.Item)!.Id, turn.At);
        }

        bed.Clear(turn.At);
    }

    private (Planter Planter, Bed Bed)? BedAt(int slot, int bed) =>
        standing.TryGetValue(slot, out var planter) && planter.Beds.Find(b => b.Number == bed) is { } found ? (planter, found) : null;

    // Whether that bed's numbers have just changed, and it isn't settled yet what that means.
    private bool Waits((int Slot, int Bed) at) => turns.Exists(t => !t.Done && (t.Slot, t.Bed) == at);

    private (int Slot, int Bed)? Opened(DateTimeOffset now) => opened is { } last && now - last.At <= OpenAtMost ? (last.Slot, last.Bed) : null;

    // Whether what was said is about that bed: when several change at once, the opened one tells.
    private bool Meant(Word word, Turn turn) => word.On is not { } on || on == (turn.Slot, turn.Bed) || !turns.Exists(t => !t.Done && t != turn && on == (t.Slot, t.Bed));

    // One bed's numbers changed, maybe while the player had it open.
    private sealed class Turn(int slot, int bed, BedNumbers before, BedNumbers after, DateTimeOffset at, bool open)
    {
        public int Slot => slot;

        public int Bed => bed;

        public BedNumbers Before => before;

        public BedNumbers After => after;

        public DateTimeOffset At => at;

        public bool Open => open;

        public bool Done { get; set; }
    }

    // What the game said, and which bed was open then.
    private sealed class Word(GardenSaid what, DateTimeOffset at, (int Slot, int Bed)? on, (Crop Crop, uint Soil, DateTimeOffset At)? picked)
    {
        public GardenSaid What => what;

        public DateTimeOffset At => at;

        public (int Slot, int Bed)? On => on;

        public (Crop Crop, uint Soil, DateTimeOffset At)? Picked => picked;

        public bool Done { get; set; }
    }

    private sealed class Gain(uint item, int count, DateTimeOffset at)
    {
        public uint Item => item;

        public int Count => count;

        public DateTimeOffset At => at;

        public bool Done { get; set; }
    }
}
