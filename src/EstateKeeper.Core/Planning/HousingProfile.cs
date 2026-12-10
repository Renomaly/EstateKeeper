using EstateKeeper.Core.Characters;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Core.Planning;

/// <summary>Whether the player can buy a plot, as far as EstateKeeper can tell.</summary>
public enum EligibilityStatus
{
    /// <summary>At least one tracked character could enter and keep it.</summary>
    Eligible,

    /// <summary>EstateKeeper can't tell (no characters on that world yet, Free Company membership, account labels missing).</summary>
    Unknown,

    /// <summary>A confirmed restriction rules it out, such as the account already owning a private house on that world.</summary>
    Ineligible,
}

/// <summary>A plot's eligibility for the player, with the reason in plain words.</summary>
/// <param name="Status">Eligible, unknown or ineligible.</param>
/// <param name="Reason">Why, such as "Your account already owns a private house on Adamantoise"; empty when simply eligible.</param>
public sealed record PlotEligibility(EligibilityStatus Status, string Reason)
{
    /// <summary>Plainly eligible.</summary>
    public static readonly PlotEligibility Yes = new(EligibilityStatus.Eligible, string.Empty);
}

/// <summary>Whether a plot fits the gil the player has.</summary>
/// <param name="Fits">True when it fits, false when it doesn't, null when the gil isn't known.</param>
/// <param name="Available">The gil it was compared with, or null.</param>
/// <param name="Cost">What the plot would cost the player (after a relocation refund when this is a relocation).</param>
/// <param name="Source">What the gil belongs to, such as a goal's name, or "your characters on Adamantoise".</param>
public sealed record BudgetFit(bool? Fits, long? Available, long Cost, string Source);

/// <summary>A plot that could replace one of the player's houses.</summary>
/// <param name="Estate">The house that would move.</param>
/// <param name="Goal">The housing goal that plans the move, or null when only a relocation plan exists.</param>
/// <param name="FromSize">The current house's size, when known.</param>
/// <param name="Refund">Gil back from the current plot, when its price is known.</param>
public sealed record RelocationMatch(Estate Estate, Budget? Goal, PlotSize? FromSize, long? Refund)
{
    /// <summary>Gets a short description, such as "Upgrade from your Small house in Mist".</summary>
    public string Describe(PlotSize to) =>
        $"{(FromSize is { } from && to > from ? "Upgrade from" : "Move")} your {(FromSize is { } s ? s + " " : string.Empty)}house in {HousingInfo.Name(Estate.District).Replace("The ", string.Empty, StringComparison.Ordinal)}";
}

/// <summary>
/// Phase 7: what EstateKeeper knows about the player for recommendations: their characters (home worlds and account
/// labels), houses, housing goals (preferences, budgets, relocations) and relocation plans. Nothing here is asked
/// for up front: whatever the player has already set up is used, and what's missing makes a check "unknown".
/// </summary>
public sealed class HousingProfile
{
    /// <summary>An empty profile: nothing known, so every check is unknown.</summary>
    public static readonly HousingProfile Empty = new([], [], [], [], new Dictionary<Guid, long?>(), new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase));

    private readonly IReadOnlyDictionary<Guid, long?> goalGil;
    private readonly IReadOnlyDictionary<string, long> worldGil;

    /// <summary>Initializes a new instance of the <see cref="HousingProfile"/> class.</summary>
    public HousingProfile(
        IReadOnlyList<TrackedCharacter> characters,
        IReadOnlyList<Estate> estates,
        IReadOnlyList<Budget> goals,
        IReadOnlyList<RelocationPlan> relocations,
        IReadOnlyDictionary<Guid, long?> goalGil,
        IReadOnlyDictionary<string, long> worldGil)
    {
        Characters = characters;
        Estates = estates;
        Goals = goals;
        Relocations = relocations;
        this.goalGil = goalGil;
        this.worldGil = worldGil;
    }

    /// <summary>Gets the tracked characters.</summary>
    public IReadOnlyList<TrackedCharacter> Characters { get; }

    /// <summary>Gets the player's houses and rooms.</summary>
    public IReadOnlyList<Estate> Estates { get; }

    /// <summary>Gets the housing goals for houses (apartment goals are left out).</summary>
    public IReadOnlyList<Budget> Goals { get; }

    /// <summary>Gets the relocation plans.</summary>
    public IReadOnlyList<RelocationPlan> Relocations { get; }

    /// <summary>Builds a profile from saved data, working out the gil each goal (and each world's characters) has.</summary>
    public static HousingProfile Build(
        IEnumerable<TrackedCharacter> characters,
        IEnumerable<Estate> estates,
        IEnumerable<Budget> budgets,
        IEnumerable<RelocationPlan> relocations,
        IEnumerable<GilSnapshot> gil,
        IEnumerable<LotteryEntry> entries,
        IEnumerable<WishlistItem> wishlist)
    {
        ArgumentNullException.ThrowIfNull(gil);
        var chars = characters.ToList();
        var snapshots = gil.ToList();
        var entryList = entries.ToList();
        var wishes = wishlist.ToList();
        var goals = budgets.Where(b => b.IsHouse).ToList();

        var perGoal = new Dictionary<Guid, long?>();
        foreach (var goal in goals)
        {
            var status = BudgetMath.Status(goal, chars, snapshots, entryList, wishes);
            var counted = BudgetMath.CharactersIn(goal, chars);
            perGoal[goal.Id] = counted.Count == 0 || status.StaleCharacters >= counted.Count ? null : status.Available;
        }

        var perWorld = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var world in chars.GroupBy(c => c.HomeWorldName, StringComparer.OrdinalIgnoreCase))
        {
            var ids = world.Select(c => c.ContentId).ToHashSet();
            var known = snapshots.Where(s => ids.Contains(s.CharacterId)).ToList();
            if (known.Count > 0)
            {
                perWorld[world.Key] = known.Sum(s => s.Gil + (s.RetainerGil ?? 0));
            }
        }

        return new HousingProfile(chars, estates.ToList(), goals, relocations.ToList(), perGoal, perWorld);
    }

    /// <summary>Gets the goals that want this plot (size, buyers, districts, world; price is checked separately).</summary>
    public IReadOnlyList<Budget> GoalsFor(LivePlot plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        return Goals.Where(g => Prefers(g, plot)).ToList();
    }

    /// <summary>Checks whether the player could buy and keep this plot.</summary>
    public PlotEligibility Eligibility(LivePlot plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        if (!plot.AllowsPersonal && !plot.AllowsFreeCompany)
        {
            return new(EligibilityStatus.Unknown, "Who may buy this plot isn't known yet");
        }

        var onWorld = Characters.Where(c => string.Equals(c.HomeWorldName, plot.World, StringComparison.OrdinalIgnoreCase)).ToList();
        if (Characters.Count == 0)
        {
            return new(EligibilityStatus.Unknown, "Log in with your characters so EstateKeeper can check who can buy here");
        }

        if (onWorld.Count == 0)
        {
            return new(EligibilityStatus.Unknown, $"None of your tracked characters live on {plot.World}");
        }

        var personal = plot.AllowsPersonal ? PersonalEligibility(plot, onWorld) : null;
        var company = plot.AllowsFreeCompany ? CompanyEligibility(plot) : null;
        var options = new[] { personal, company }.Where(e => e is not null).Select(e => e!).ToList();
        return options.FirstOrDefault(e => e.Status == EligibilityStatus.Eligible)
            ?? options.FirstOrDefault(e => e.Status == EligibilityStatus.Unknown)
            ?? options[0];
    }

    /// <summary>Finds a house this plot could replace: a goal that replaces an estate, or a relocation plan, that wants this plot.</summary>
    public RelocationMatch? Relocation(LivePlot plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        foreach (var goal in Goals.Where(g => g.ReplacesEstateId is not null && Prefers(g, plot)))
        {
            var estate = Estates.FirstOrDefault(e => e.Id == goal.ReplacesEstateId);
            if (estate is not null && !SamePlace(estate, plot))
            {
                return Match(estate, goal);
            }
        }

        foreach (var plan in Relocations)
        {
            // A goal that replaces this house says what the player wants; the plan only fills in its size and price.
            var estate = Estates.FirstOrDefault(e => e.Id == plan.EstateId);
            if (estate is null || Goals.Any(g => g.ReplacesEstateId == estate.Id) || SamePlace(estate, plot) || !string.Equals(estate.World, plot.World, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var buyerOk = estate.Kind == EstateKind.FreeCompanyHouse ? plot.AllowsFreeCompany : plot.AllowsPersonal;
            if (buyerOk && plot.Size >= plan.TargetSize)
            {
                return Match(estate, null);
            }
        }

        return null;
    }

    /// <summary>Checks the plot's price (less any relocation refund) against the gil available for it.</summary>
    public BudgetFit Budget(LivePlot plot, RelocationMatch? relocation = null)
    {
        ArgumentNullException.ThrowIfNull(plot);
        var cost = Math.Max(0, plot.Price - (relocation?.Refund ?? 0));
        var goals = relocation?.Goal is { } g ? [g] : GoalsFor(plot);
        var withGil = goals.Where(x => goalGil.GetValueOrDefault(x.Id) is not null).ToList();
        if (withGil.Count > 0)
        {
            var best = withGil.OrderByDescending(x => goalGil[x.Id]).First();
            var available = goalGil[best.Id]!.Value;
            return new BudgetFit(available >= cost, available, cost, best.Name);
        }

        if (goals.Count == 0 && worldGil.TryGetValue(plot.World, out var gil))
        {
            return new BudgetFit(gil >= cost, gil, cost, $"your characters on {plot.World}");
        }

        return new BudgetFit(null, null, cost, goals.Count > 0 ? goals[0].Name : string.Empty);
    }

    /// <summary>Whether a goal's preferences (size, buyers, districts, world) include this plot. Price is left to <see cref="Budget"/>.</summary>
    private static bool Prefers(Budget goal, LivePlot plot)
    {
        var filter = HousingGoals.FilterFor(goal);
        filter.MaxPrice = 0;
        filter.EnterableOnly = false;
        return goal.IsHouse && filter.Matches(plot)
            && (goal.World.Length == 0 || string.Equals(goal.World, plot.World, StringComparison.OrdinalIgnoreCase));
    }

    // The game limits private houses per service account per world; Free Company houses are counted separately.
    private static string? AccountOf(TrackedCharacter character) =>
        character.AccountTag is { Length: > 0 } tag ? tag.ToUpperInvariant() : null;

    private static bool SamePlace(Estate estate, LivePlot plot) =>
        plot.IsAt(estate.World, estate.District, estate.Ward, estate.Plot);

    private RelocationMatch Match(Estate estate, Budget? goal)
    {
        var plan = Relocations.FirstOrDefault(r => r.EstateId == estate.Id);
        var refund = plan is { FromPrice: > 0 } ? (long)Math.Round(plan.FromPrice * RelocationMath.RefundShare) : (long?)null;
        return new RelocationMatch(estate, goal, plan?.FromSize, refund);
    }

    private PlotEligibility PersonalEligibility(LivePlot plot, List<TrackedCharacter> onWorld)
    {
        var byId = Characters.GroupBy(c => c.ContentId).ToDictionary(x => x.Key, x => x.First());
        var owners = Estates
            .Where(e => e.Kind == EstateKind.PersonalHouse && string.Equals(e.World, plot.World, StringComparison.OrdinalIgnoreCase) && byId.ContainsKey(e.OwnerCharacterId))
            .Select(e => (Estate: e, Owner: byId[e.OwnerCharacterId]))
            .ToList();
        if (owners.Count == 0)
        {
            return PlotEligibility.Yes;
        }

        // A house that a goal or plan is moving doesn't block the plot that would replace it.
        if (Relocation(plot) is { } move && move.Estate.Kind == EstateKind.PersonalHouse)
        {
            return PlotEligibility.Yes;
        }

        var blockedAccounts = owners.Select(o => AccountOf(o.Owner)).Where(a => a is not null).ToHashSet();
        var ownerIds = owners.Select(o => o.Owner.ContentId).ToHashSet();
        var free = onWorld.Where(c => !ownerIds.Contains(c.ContentId) && (AccountOf(c) is not { } a || !blockedAccounts.Contains(a))).ToList();
        if (free.Count == 0)
        {
            return new(EligibilityStatus.Ineligible, $"Your account already owns a private house on {plot.World}");
        }

        // Without account labels, EstateKeeper can't tell whether these characters share the owner's account.
        return free.Any(c => AccountOf(c) is not null)
            ? PlotEligibility.Yes
            : new(EligibilityStatus.Unknown, "Add account labels to your characters to check the one-private-house-per-world limit");
    }

    private PlotEligibility CompanyEligibility(LivePlot plot)
    {
        var fcHouse = Estates.Any(e => e.Kind == EstateKind.FreeCompanyHouse);
        var wantsFc = Goals.Any(g => g.Buyer == BuyerType.FreeCompany);
        if (fcHouse && !(Relocation(plot) is { } move && move.Estate.Kind == EstateKind.FreeCompanyHouse))
        {
            return new(EligibilityStatus.Unknown, "Your Free Company already has a house, and a company can own only one");
        }

        return wantsFc
            ? PlotEligibility.Yes
            : new(EligibilityStatus.Unknown, "EstateKeeper can't check Free Company membership or rank");
    }
}
