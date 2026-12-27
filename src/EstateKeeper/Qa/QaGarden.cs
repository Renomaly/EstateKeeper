// Compiled only into QA builds (Configuration=QA). See EstateKeeper.csproj and docs in src/EstateKeeper.QA.
#if QA_BUILD
using System.Text.Json;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Storage;

namespace EstateKeeper.Qa;

/// <summary>
/// Puts made-up gardens on the QA store's homes: a real one takes days to grow. The first call sets the homes' own gardens
/// aside, with the growing plans, the harvests and the rounds, and <see cref="PutBack"/> brings them back. Nothing is planted, watered or harvested in the game.
/// </summary>
/// <param name="data">The saved data.</param>
/// <param name="estates">The homes.</param>
/// <param name="clock">The time.</param>
internal sealed class QaGarden(EstateData data, EstateBook estates, Func<DateTimeOffset> clock)
{
    private const int CurielRoot = 44, MimettGourd = 46, KrakkaRoot = 49, ThavnairianOnion = 50, Glazenut = 42, RoyalKukuru = 36, Apricot = 37, Almond = 30, Tulip = 86, Viola = 79;

    private Dictionary<Guid, string?>? setAside;
    private (List<CrossUse>? Plans, HarvestLog? Harvests, OwnRecords? Records, List<Round>? Rounds) others;
    private readonly HashSet<Guid> lists = [];
    private (List<DecorProject> Lists, List<WishlistItem> Items, List<DecorReservation> Kept) ofPlans;

    /// <summary>Gets a value indicating whether the gardens are a test's.</summary>
    public bool Pretends => setAside is not null;

    /// <summary>Gets where the player is taken to stand: in the first home's "yard", "inside" it, or "away". Null is where they are.</summary>
    public string? Standing { get; private set; }

    /// <summary>Gets the pretend gardener that tends them.</summary>
    public QaGardenHands Hands { get; } = new(clock);

    /// <summary>Gets the home <see cref="Standing"/> is about.</summary>
    public Estate? First => Homes.FirstOrDefault();

    private IEnumerable<Estate> Homes => estates.All.Concat(estates.Shared);

    /// <summary>Puts gardens on the homes.</summary>
    /// <param name="which">
    /// "mixed": the first home has a deluxe patch with beds in every state and two flowerpots, and its free beds get Krakka
    /// Root, the next ones a round patch
    /// that's ready, an oblong one that grows and two flowerpots. "fresh": the first has a patch and pots nobody has clicked
    /// yet. "unclicked": the game has shown that crops grow in all beds of its patch, and nobody has clicked one. It names all but
    /// two of them. "partly": half of them were clicked. "large": it has three deluxe patches. "none": no home has a garden.
    /// </param>
    /// <param name="now">The time.</param>
    /// <returns>Why not, or null.</returns>
    public string? Put(string? which, DateTimeOffset now)
    {
        if (which is not ("mixed" or "fresh" or "unclicked" or "partly" or "large" or "none"))
        {
            return "say mixed, fresh, unclicked, partly, large, none, stand, hinder or remind";
        }

        List<Estate> homes = [.. Homes];
        if (homes.Count == 0)
        {
            return "no home is known yet";
        }

        SetAside();
        homes.ForEach(h => h.Garden = null);
        Hands.FillBags();
        if (which == "none")
        {
            return null;
        }

        var first = homes[0].Garden = new Garden();
        var beds = first.Planter(PlanterKind.Deluxe, 1).Beds;
        first.Planter(PlanterKind.Flowerpot, 1);
        first.Planter(PlanterKind.Flowerpot, 2);
        if (which == "fresh")
        {
            return null;
        }

        if (which is "unclicked" or "partly")
        {
            // Without a click the game shows what grows somewhere, and not how it's doing.
            for (var i = 0; i < beds.Count; i++)
            {
                var crop = i % 2 == 0 ? RoyalKukuru : Apricot;
                if (which == "partly" && i < beds.Count / 2)
                {
                    Grow(beds[i], crop, 40, 10);
                }
                else
                {
                    beds[i].Notice(which == "unclicked" && i >= 6 ? null : Crops.Find(crop), now);
                }
            }

            first.YardSeenAt = which == "unclicked" ? now : null;
            return null;
        }

        // Hours since each was planted, and since it was last watered.
        (int Crop, double Planted, double Watered)[] mixed =
        [
            (CurielRoot, 95.5, 20), (MimettGourd, 95.5, 20), (ThavnairianOnion, 197, 23.2), (ThavnairianOnion, 197, 23.2),
            (KrakkaRoot, 80, 20), (Glazenut, 47, 23.2), (0, 0, 0), (ThavnairianOnion, 197, 45.5),
        ];
        for (var i = 0; i < mixed.Length; i++)
        {
            Grow(beds[i], mixed[i].Crop, mixed[i].Planted, mixed[i].Watered);
        }

        first.FreeBedsGet = KrakkaRoot;
        Grow(first.Planter(PlanterKind.Flowerpot, 1).Beds[0], Tulip, 9.8, 9.8);
        Grow(first.Planter(PlanterKind.Flowerpot, 2).Beds[0], Viola, 9.8, 9.8);
        if (which == "large")
        {
            Fill(first, PlanterKind.Deluxe, 2, 40, 10, RoyalKukuru, Apricot);
            Fill(first, PlanterKind.Deluxe, 3, 80, 20, KrakkaRoot);
            return null;
        }

        if (homes.Count > 1)
        {
            Fill(homes[1].Garden = new Garden(), PlanterKind.Round, 1, 125, 30, Almond);
        }

        if (homes.Count > 2)
        {
            Fill(homes[2].Garden = new Garden(), PlanterKind.Oblong, 1, 40, 21.5, RoyalKukuru, Apricot);
        }

        if (homes.Count > 3)
        {
            var pots = homes[3].Garden = new Garden();
            Fill(pots, PlanterKind.Flowerpot, 1, 30, 30, Tulip);
            Fill(pots, PlanterKind.Flowerpot, 2, 30, 30, Viola);
        }

        return null;

        void Fill(Garden garden, PlanterKind kind, int number, double planted, double watered, params int[] crops)
        {
            var row = garden.Planter(kind, number).Beds;
            for (var i = 0; i < row.Count; i++)
            {
                Grow(row[i], crops[i % crops.Length], planted, watered);
            }
        }

        void Grow(Bed bed, int crop, double planted, double watered)
        {
            if (Crops.Find(crop) is not { } known)
            {
                bed.Clear(now);
                return;
            }

            bed.Plant(known, 0, now.AddHours(-planted));
            if (watered < planted)
            {
                bed.Water(now.AddHours(-watered));
            }
        }
    }

    /// <summary>Sets the homes' own gardens aside, with the plans, harvests and rounds, unless that's done already. There are none of those then.</summary>
    public void SetAside()
    {
        if (setAside is null)
        {
            setAside = Homes.ToDictionary(h => h.Id, h => h.Garden is null ? null : JsonSerializer.Serialize(h.Garden));
            others = (data.Crossbreeding, data.Harvests, data.GardenRecords, data.Rounds);
            ofPlans = TakeLists(p => p.PlanId is not null);
        }

        ForgetLists();
        (data.Crossbreeding, data.Harvests, data.GardenRecords, data.Rounds) = (null, null, null, null);
    }

    /// <summary>Has the player stand somewhere, for the garden button.</summary>
    /// <param name="where">See <see cref="Standing"/>.</param>
    /// <returns>Why not, or null.</returns>
    public string? Stand(string? where)
    {
        if (where is not (null or "" or "yard" or "inside" or "away"))
        {
            return "say yard, inside, away or nothing";
        }

        Standing = where is { Length: > 0 } ? where : null;
        return null;
    }

    /// <summary>Brings back the gardens from before the first call.</summary>
    /// <returns>Whether there was anything to bring back.</returns>
    public bool PutBack()
    {
        Standing = null;
        Hands.Hinder(null);
        if (setAside is not { } before)
        {
            return false;
        }

        setAside = null;
        (data.Crossbreeding, data.Harvests, data.GardenRecords, data.Rounds) = others;
        ForgetLists();
        data.DecorProjects.AddRange(ofPlans.Lists);
        data.Wishlist.AddRange(ofPlans.Items);
        data.DecorReservations.AddRange(ofPlans.Kept);
        (others, ofPlans) = (default, default);
        foreach (var home in Homes)
        {
            home.Garden = before.GetValueOrDefault(home.Id) is { } own ? JsonSerializer.Deserialize<Garden>(own) : null;
        }

        return true;
    }

    /// <summary>Remembers the shopping lists of a test's plans, which stay behind when a plan is stopped.</summary>
    public void NoteLists()
    {
        if (setAside is not null)
        {
            lists.UnionWith(data.DecorProjects.Where(p => p.PlanId is not null).Select(p => p.Id));
        }
    }

    // The lists of a test's plans go with them.
    private void ForgetLists()
    {
        NoteLists();
        TakeLists(p => lists.Contains(p.Id));
        lists.Clear();
    }

    // Takes shopping lists out of the data, with what's on them and what they keep.
    private (List<DecorProject> Lists, List<WishlistItem> Items, List<DecorReservation> Kept) TakeLists(Predicate<DecorProject> which)
    {
        var gone = data.DecorProjects.FindAll(p => p.IsShoppingList && which(p));
        var ids = gone.Select(p => p.Id).ToHashSet();
        var (items, kept) = (data.Wishlist.FindAll(w => w.ProjectId is { } list && ids.Contains(list)), data.DecorReservations.FindAll(r => ids.Contains(r.ProjectId)));
        data.DecorProjects.RemoveAll(gone.Contains);
        data.Wishlist.RemoveAll(items.Contains);
        data.DecorReservations.RemoveAll(kept.Contains);
        return (gone, items, kept);
    }
}
#endif
