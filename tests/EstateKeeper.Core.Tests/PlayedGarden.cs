using System.Text.Json;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using Xunit;

namespace EstateKeeper.Core.Tests;

/// <summary>
/// Plays plans from the first seed to the last crop, with a player who looks after their gardens once a day and buys what's
/// missing. Whether a cross takes is decided as the game does it: the moment a seed is planted, by what stands beside it.
/// </summary>
internal sealed class PlayedGarden(IReadOnlyList<Estate> homes, CrossTable table, Dictionary<uint, SeedOffer> prices, int luck)
{
    private static readonly HashSet<TendJob> Planted = [TendJob.Plant, TendJob.Lend];
    private readonly Random random = new(luck);
    private readonly Dictionary<Bed, int> gives = [];
    private string basis = string.Empty;

    public static DateTimeOffset Start { get; } = new(2027, 1, 2, 11, 0, 0, TimeSpan.FromHours(11));

    public DateTimeOffset Now { get; private set; } = Start;

    public HarvestLog Log { get; } = new();

    public Dictionary<uint, int> Bags { get; } = [];

    /// <summary>Gets the plans. They're read from what's saved after each day, as if the game had been restarted.</summary>
    public List<CrossUse> Uses { get; private set; } = [];

    public CrossUse Use => Uses[0];

    /// <summary>Gets or sets what a cross really gives, or null for the game's own rule.</summary>
    public CrossOdds? Really { get; init; }

    /// <summary>Gets or sets what the player does when a plan has a question. Without it they agree to everything, and repeat a cross that does poorly.</summary>
    public Action<CrossUse>? Answers { get; init; }

    public long Spent { get; private set; }

    public int Visits { get; private set; }

    public int Temporary { get; private set; }

    /// <summary>Gets what each month cost, for a plan that keeps growing.</summary>
    public List<(DateTimeOffset From, long Gil)> Months { get; } = [];

    public static Estate Home(string name, params PlanterKind[] kinds)
    {
        var home = new Estate { Id = new Guid(name.Length, 0, 0, new byte[8]), Kind = EstateKind.PersonalHouse, Nickname = name, World = "Gilgamesh", Garden = new() };
        foreach (var (kind, number) in kinds.Select((k, n) => (k, n + 1)))
        {
            home.Garden.Planter(kind, number).Beds.ForEach(b => b.Clear(Start.AddDays(-1)));
        }

        return home;
    }

    public IReadOnlyList<Estate> Homes => homes;

    public int Held(uint item) => Bags.GetValueOrDefault(item);

    public SeedOffer Offer(uint item) => (prices.GetValueOrDefault(item) ?? new()) with { Owned = Held(item) };

    public CrossShares Shares() => new(Uses, homes, Held, Now, Log);

    public CrossCourse Course() => new(Uses, homes, Held, Log, Now);

    public CrossUse Begin(CrossAim aim, CrossStrategy strategy, CrossWayKind way = CrossWayKind.Balanced, double day = CrossWays.VisitWorth, Action<CrossUse>? more = null)
    {
        CrossUse use = new()
        {
            Target = aim.Target,
            Wanted = aim.Wanted,
            Crops = aim.Crops,
            Keeps = aim.Keeps,
            Month = aim.Keeps ? CrossMonth.At(Now, TimeZoneInfo.Utc) : null,
            StartedAt = Now,
            Strategy = strategy,
            Way = way,
            DayWorth = day,
            Limits = new() { Gil = long.MaxValue, Each = long.MaxValue, Homes = [.. homes.Select(h => h.Id)], DoneBy = DateTimeOffset.MaxValue },
        };
        more?.Invoke(use);
        Uses = [.. Uses.Append(use).OrderBy(u => u.Keeps)];
        Course().Renew([], Offer, table);
        return use;
    }

    /// <summary>Plays until all plans are done, or something else is.</summary>
    public void Play(int days = 500, Func<bool>? until = null)
    {
        for (var day = 0; day < days && !Uses.TrueForAll(u => u.DoneAt is not null) && until?.Invoke() != true; day++)
        {
            Visit();
            Now = Now.AddDays(1);
            Uses = JsonSerializer.Deserialize<List<CrossUse>>(JsonSerializer.Serialize(Uses))!;
        }
    }

    /// <summary>One day's visit to every garden.</summary>
    public void Visit()
    {
        foreach (var use in Uses.Where(u => u.Asks is not null || u.Fork is not null))
        {
            if (Answers is { } answers)
            {
                answers(use);
            }
            else
            {
                if (use.Fork is { Stops: true } fork)
                {
                    CrossFork.Choose(use, fork.Ways.First(w => w.Kind == CrossOnward.Same), Now);
                }

                CrossLimits.Allow(use);
            }
        }

        Buy();
        foreach (var home in homes)
        {
            Tend(home);
        }
    }

    // One stage at a time: what's planted by tomorrow, and the seeds and crops a plan starts or ends with.
    private void Buy()
    {
        var shares = Shares();
        var soon = shares.Plans.SelectMany(p => p.Progress.Later).SelectMany(s => s.Parts).Where(p => p.From <= Now.AddDays(1)).ToList();
        foreach (var (item, _, missing) in shares.ToGet)
        {
            var stage = soon.Sum(p => (Crops.Find(p.Crop)!.Seed == item ? p.Beds.Count + p.Temporary.Count : 0)
                + (p.Soil == item ? p.Beds.Count - p.Alone.Count : 0) + (item == Soils.Potting ? p.Alone.Count + p.Temporary.Count : 0));
            var count = Uses.Exists(u => u.Strategy.Crosses.Keys.Append(u.Target).Any(c => Crops.Find(c) is { } own && (own.Seed == item || own.Item == item))) ? missing : Math.Clamp(stage - Held(item), 0, missing);
            Bags[item] = Held(item) + count;
            Spent += count * (Offer(item).Costs ?? throw new InvalidOperationException($"Nobody sells {item}"));
        }
    }

    private void Tend(Estate home)
    {
        // What's ripe in a few minutes, or once the game has brought the patch up to date, is waited for.
        var soon = home.Garden!.Planters.SelectMany(p => p.Beds).Where(b => b.RipeBy > Now && b.ReadyAt < Now.AddMinutes(30)).Max(b => b.RipeBy);
        Now = soon ?? Now;
        var worked = false;
        HashSet<Bed> lent = [];
        // A crop that stayed is harvested once its turn is over, and what it gives decides what's planted.
        for (var again = true; again;)
        {
            again = false;
            foreach (var (planter, bed) in Ripe())
            {
                Harvest(home, planter, bed);
                worked = true;
            }

            Look();
            if (Ripe().Count > 0)
            {
                again = true;
                continue;
            }

            foreach (var step in Shares().In(home, harvests: true).Steps)
            {
                worked = true;
                Now = Now.AddSeconds(5);
                if (step.Job == TendJob.Harvest)
                {
                    Assert.True(step.Awaits);
                    Harvest(home, step.Planter, step.Bed);
                    again = true;
                    continue;
                }

                if (again)
                {
                    break;
                }

                if (step.Job == TendJob.Remove)
                {
                    // The only living crop that's ever pulled out is the one it has just planted for that.
                    Assert.True(lent.Remove(step.Bed));
                    step.Bed.Clear(Now);
                    continue;
                }

                Assert.Contains(step.Job, Planted);
                Assert.Equal(BedLook.Empty, step.Bed.Look);
                Plant(step);
                if (step.Job == TendJob.Lend)
                {
                    lent.Add(step.Bed);
                    Temporary++;
                }
            }

            Look();
            again |= Ripe().Count > 0;
        }

        Assert.Empty(lent);
        // They only come when there's something to do, or when a crop would wilt before tomorrow. Then all of it is watered.
        var beds = home.Garden.Planters.SelectMany(p => p.Beds).ToList();
        worked |= beds.Exists(b => BedReading.Of(b, Now).ToWater || BedReading.Of(b, Now.AddHours(23)).State == BedState.Wilting);
        if (worked)
        {
            beds.ForEach(b => b.Water(Now));
        }

        Visits += worked ? 1 : 0;

        List<(Planter Planter, Bed Bed)> Ripe() => [.. home.Garden.Planters.SelectMany(p => p.Beds.Select(b => (p, b))).Where(b => BedReading.Of(b.b, Now).State == BedState.Ready)];
    }

    private void Plant(TendStep step)
    {
        (Bags[step.Crop!.Seed], Bags[step.Soil]) = (Held(step.Crop.Seed) - 1, Held(step.Soil) - 1);
        Assert.True(Held(step.Crop.Seed) >= 0 && Held(step.Soil) >= 0, $"No {step.Crop.Seed} or {step.Soil} left");
        step.Planter.Plant(step.Bed.Number, step.Crop, step.Soil, Now);
        gives.Remove(step.Bed);
        if (step.Bed.Beside == 0)
        {
            return;
        }

        var known = table.For(Use.Target).Concat(table.Crossed.SelectMany(table.For)).FirstOrDefault(p => (p.One, p.Other) == (Math.Min(step.Crop.Id, step.Bed.Beside), Math.Max(step.Crop.Id, step.Bed.Beside)));
        var roll = random.NextDouble();
        foreach (var seed in known?.Gives ?? [])
        {
            roll -= (Really ?? CrossOutlook.Even)(known!, step.Soil, seed);
            if (roll < 0)
            {
                gives[step.Bed] = seed;
                break;
            }
        }
    }

    private void Harvest(Estate home, Planter planter, Bed bed)
    {
        Now = Now.AddSeconds(5);
        var (crop, seed) = (bed.Growing!, gives.GetValueOrDefault(bed));
        Log.Add(home.Id, planter, bed, crop.YieldIn(bed.Soil), seed, Now);
        Bags[crop.Item] = Held(crop.Item) + crop.YieldIn(bed.Soil);
        if (seed != 0)
        {
            Bags[Crops.Find(seed)!.Seed] = Held(Crops.Find(seed)!.Seed) + 1;
        }

        gives.Remove(bed);
        bed.Clear(Now);
    }

    private void Look()
    {
        // As in the game: it's only worked out again when something it follows from has changed.
        var (_, harvested) = Shares().Observe(Log);
        foreach (var use in Uses.Where(u => u is { Keeps: true, DoneAt: null } && Now >= u.Month!.To))
        {
            var shares = Shares();
            Months.Add((use.Month!.From, Course().Spent(use, Offer)));
            CrossMonth.Turn(use, Months[^1].Gil, i => shares.Has(use, i), new CrossProgress(use, homes, Now).Buys(Held, Log).Seeds, Now, TimeZoneInfo.Utc);
        }

        if (harvested.Count > 0 || Course().Basis != basis)
        {
            Course().Renew(harvested, Offer, table);
            basis = Course().Basis;
        }

        Shares().Mark();
        Buy();
    }
}
