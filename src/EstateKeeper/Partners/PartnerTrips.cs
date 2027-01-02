// Compiled only into Dev and QA builds (PARTNER_TRIPS). See EstateKeeper.csproj.
#if PARTNER_TRIPS
using System.Globalization;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Shopping;
using EstateKeeper.Shopping;

namespace EstateKeeper.Partners;

/// <summary>A list planned for the other plugin: the trip, and why each item left out of it is.</summary>
internal sealed record PartnerPlan(ShoppingRun.RunPlan Run, IReadOnlyDictionary<uint, string> LeftOut);

/// <summary>What <see cref="PartnerTrips"/> needs to know of the plugin and the game.</summary>
internal interface IPartnerShop
{
    /// <summary>Gets EstateKeeper's version.</summary>
    string Version { get; }

    /// <summary>Gets why no list can be read or started now, whatever is on it, or null.</summary>
    string? Away { get; }

    /// <summary>Gets what else EstateKeeper is busy with, or null.</summary>
    string? Busy { get; }

    /// <summary>Gets the character that's logged in.</summary>
    ulong Character { get; }

    /// <summary>Plans a list for merchants and exchanges only.</summary>
    PartnerPlan Plan(IReadOnlyList<PartnerLine> lines);

    /// <summary>Gets an item's name.</summary>
    string NameOf(uint item);

    /// <summary>Gets how much of a currency the character has; 0 is gil.</summary>
    long? Held(uint currency);

    /// <summary>Gets the bag slots a trip needs, and how many are free.</summary>
    (int Needed, int? Free) Bags(ShoppingRun.RunPlan plan);

    /// <summary>Gets what a trip's teleports cost.</summary>
    TeleportFees Fees(ShoppingRun.RunPlan plan);
}

/// <summary>
/// Shopping trips that Relicarium starts (Renomaly, 2027-01-02: confirmed once, in Relicarium). The player doesn't see
/// EstateKeeper's review, so this keeps what the review stood for: only a list checked here a moment ago can start, once,
/// and only if it's still sold by the same merchants for the same prices; the run itself never pays more than the limit the
/// player gave for each currency; the market board and the retainers are left alone. EstateKeeper works in the background (Renomaly, 2027-01-02): it opens no
/// window and says nothing in the chat, and Relicarium shows how it goes, stops it and asks about a purchase in doubt. Should
/// Relicarium go away during a trip, the trip stops and EstateKeeper says so itself.
/// </summary>
internal sealed class PartnerTrips(Func<ShoppingRun> run, IShoppingHost host, ShoppingAutomation gate, IPartnerShop shop, Func<DateTimeOffset> now)
{
    /// <summary>The version of these calls.</summary>
    public const int Api = 2;

    /// <summary>The name its trips go by in the run window and the reports.</summary>
    public const string Name = "Relicarium";

    /// <summary>The gil item, which is how the calls name gil. Everywhere else in EstateKeeper it's 0.</summary>
    public const uint Gil = 1;

    /// <summary>The most lines one list may have.</summary>
    public const int MostLines = 100;

    /// <summary>The most pieces one line may ask for.</summary>
    public const int MostPieces = 9_999;

    /// <summary>How long a checked list can be started.</summary>
    public static readonly TimeSpan CheckLasts = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The list its trips are saved under. It's no list of the player's, so a report doesn't offer to buy the rest from
    /// one: that's for Relicarium, which knows what is still needed.
    /// </summary>
    public static readonly Guid ListId = new("5e11ca41-0000-4000-8000-000000000001");

    /// <summary>How long a trip goes on with nobody asking how it's going.</summary>
    public const long Patience = 30_000;

    private Checked? last;
    private long alone;
    private long watchedAt;

    private sealed record Checked(string Id, DateTimeOffset At, ulong Character, IReadOnlyList<PartnerLine> Lines, IReadOnlyDictionary<uint, long> Limits, string Terms, TeleportFees Fees);

    /// <summary>Says whether a checked list could be started now.</summary>
    public PartnerReady Ready()
    {
        var reason = NotNow();
        return new PartnerReady(Api, shop.Version, reason is null, reason, gate.Enabled);
    }

    /// <summary>Plans a list and says what it would cost. Nothing moves, and nothing is bought.</summary>
    public PartnerCheck Check(PartnerList? list)
    {
        // A new check replaces the one before it, also when it fails: what the player sees last is what can start.
        last = null;
        if (shop.Away is { } away)
        {
            return Refused(away);
        }

        if (list?.Lines is not { Count: > 0 } lines || lines.Any(l => l is null))
        {
            return Refused("The list is empty.");
        }

        if (lines.Count > MostLines)
        {
            return Refused($"The list has {lines.Count} lines. One trip takes {MostLines}.");
        }

        if (lines.Any(l => l.Item == 0 || l.Currency == 0 || l.Amount is < 1 or > MostPieces))
        {
            return Refused($"Every line needs an item, a currency and an amount from 1 to {MostPieces:N0}.");
        }

        if (lines.GroupBy(l => l.Item).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            return Refused($"{shop.NameOf(twice.Key)} is on the list twice.");
        }

        var limits = new Dictionary<uint, long>();
        foreach (var limit in list.Limits ?? [])
        {
            if (limit is null || limit.Currency == 0 || limit.Most < 0 || !limits.TryAdd(Inside(limit.Currency), limit.Most))
            {
                return Refused("Every limit needs a currency of its own and an amount.");
            }
        }

        lines = [.. lines.Select(l => l with { Currency = Inside(l.Currency) })];
        var plan = shop.Plan(lines);
        var fees = shop.Fees(plan.Run);
        var (needed, free) = shop.Bags(plan.Run);
        var reason = NotNow() ?? WhyNot(plan, limits);
        if (reason is null)
        {
            last = new Checked(Guid.NewGuid().ToString("N"), now(), shop.Character, lines, limits, TermsOf(plan), fees);
        }

        return new PartnerCheck(
            last?.Id,
            last is not null,
            reason,
            last is null ? 0 : (int)CheckLasts.TotalSeconds,
            [.. lines.Select(l => PriceOf(l, plan))],
            [.. CostsOf(plan).Select(c => new PartnerTotal(Outside(c.Currency), c.Name, c.Total, shop.Held(c.Currency), limits.TryGetValue(c.Currency, out var most) ? most : null))],
            fees.Trips,
            fees.Gil,
            needed,
            free);
    }

    /// <summary>Starts the list checked last, if everything about it is still so.</summary>
    public PartnerStart Start(string? checkId)
    {
        if (NotNow() is { } notNow)
        {
            return new PartnerStart(null, false, notNow);
        }

        if (last is not { } check || check.Id != checkId)
        {
            return new PartnerStart(null, false, "That isn't the list checked last. Check it again.");
        }

        // Once, whatever comes of it.
        last = null;
        if (now() - check.At is var age && (age > CheckLasts || age < TimeSpan.Zero))
        {
            return new PartnerStart(null, false, "The list was checked too long ago. Check it again.");
        }

        if (check.Character != shop.Character)
        {
            return new PartnerStart(null, false, "The list was checked for another character. Check it again.");
        }

        var plan = shop.Plan(check.Lines);
        var fees = shop.Fees(plan.Run);
        if (TermsOf(plan) != check.Terms || fees.Trips > check.Fees.Trips || fees.Gil.GetValueOrDefault(long.MaxValue) > check.Fees.Gil.GetValueOrDefault(long.MaxValue))
        {
            return new PartnerStart(null, false, "What the trip buys, where or for how much has changed. Check the list again.");
        }

        if (WhyNot(plan, check.Limits) is { } reason)
        {
            return new PartnerStart(null, false, reason);
        }

        var trip = run();
        trip.Start(plan.Run, cap: 0, goHome: false, Name, about: new ShoppingRun.RunContext(ListId, string.Empty, "Merchants and exchanges only", null, 0, null)
        {
            Limit = check.Limits.GetValueOrDefault(0u),
            CurrencyLimits = check.Limits.Where(l => l.Key != 0).ToDictionary(l => l.Key, l => l.Value),
            NoRetainers = true,
            Quiet = true,
        });
        alone = 0;
        return trip.Running && host.Data.ActiveRun is { } book && book.ProjectId == ListId
            ? new PartnerStart(IdOf(book.RunId), true, null)
            : new PartnerStart(null, false, trip.Unsaid ?? "EstateKeeper didn't start the trip.");
    }

    /// <summary>
    /// Stops a trip that nobody has asked about for a while: Relicarium was closed or failed, and with it the only Stop
    /// button on the screen. Called every frame.
    /// </summary>
    /// <param name="ticks">The time in milliseconds.</param>
    public void Watch(long ticks)
    {
        // A loading screen can hold up both plugins, so one long frame counts for little.
        var passed = Math.Clamp(ticks - watchedAt, 0, 1_000);
        watchedAt = ticks;
        if (host.Data.ActiveRun is not { Closed: false } book || book.ProjectId != ListId || run() is not { Running: true, Quiet: true } trip)
        {
            alone = 0;
            return;
        }

        alone += passed;
        if (alone > Patience)
        {
            alone = 0;
            trip.SpeakUp();
            trip.Stop("Relicarium stopped following the trip. Everything bought so far is in the report");
        }
    }

    /// <summary>Says how a trip is going, or how it ended.</summary>
    /// <param name="runId">The trip, or nothing for this character's latest one.</param>
    public PartnerProgress Progress(string? runId)
    {
        var any = string.IsNullOrEmpty(runId);
        var book = host.Data.ActiveRun is { } active && active.ProjectId == ListId && (any ? active.ContentId == shop.Character : IdOf(active.RunId) == runId) ? active : null;
        var id = book?.RunId;
        var record = host.Data.ShoppingHistory.Where(r => r.ProjectId == ListId && (id is { } known ? r.Id == known : any ? r.ContentId == shop.Character : IdOf(r.Id) == runId)).MaxBy(r => r.Ended);
        if (book is not null)
        {
            var trip = run();
            var live = trip.Running;
            if (live)
            {
                alone = 0;
            }

            var problems = live ? trip.Results.Where(r => r.Problem is not null).Select(r => (r.Name, r.Problem)) : (record?.Lines ?? []).Where(l => l.Reason is not null).Select(l => (l.Name, Problem: l.Reason));
            var why = problems.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.First().Problem);
            var bought = book.Entries.Where(e => e.State == PurchaseState.Confirmed).ToList();
            return new PartnerProgress(
                IdOf(book.RunId),
                live ? trip.Paused ? "paused" : "running" : EndOf(record),
                live ? trip.Headline : null,
                live ? trip.Paused ? trip.Notice ?? "You paused it." : null : record?.StoppedBecause,
                live ? trip.Asks : null,
                [.. book.Uncertain.Select(e => new PartnerDoubt(IdOf(e.Id), e.ItemId, e.Name, e.Quantity, e.Price, e.CurrencyName ?? "gil", e.Where, e.CountBefore))],
                [.. book.PlannedLines.Select(l => new PartnerBought(l.ItemId, l.Name, l.Quantity, bought.Where(e => e.ItemId == l.ItemId).Sum(e => e.Got), why.GetValueOrDefault(l.Name)))],
                [.. bought.GroupBy(e => e.CurrencyName).Select(g => new PartnerSpent(g.Key ?? "gil", g.Sum(e => e.Paid)))],
                book.TeleportFees);
        }

        // Another run has started since, so only the report is left.
        return record is null
            ? new PartnerProgress(runId, "unknown", null, "EstateKeeper has no such trip.", null, [], [], [], null)
            : new PartnerProgress(
                IdOf(record.Id),
                EndOf(record),
                null,
                record.StoppedBecause,
                null,
                [],
                [.. record.Lines.GroupBy(l => l.ItemId).Select(g => new PartnerBought(g.Key, g.First().Name, Math.Max(g.Max(l => l.Wanted), g.Sum(l => l.Bought)), g.Sum(l => l.Bought), g.Select(l => l.Reason).FirstOrDefault(r => r is not null)))],
                [.. record.Lines.Where(l => l.Spent > 0).GroupBy(l => l.Currency).Select(g => new PartnerSpent(g.Key ?? "gil", g.Sum(l => l.Spent)))],
                record.TeleportFees);
    }

    /// <summary>Stops a trip it started. Never a run of the player's own.</summary>
    public PartnerStop Stop(string? runId)
    {
        if (Live(runId) is not { } trip)
        {
            return new PartnerStop(false, NotUnderWay);
        }

        trip.Stop("you stopped it in Relicarium");
        return new PartnerStop(true, null);
    }

    /// <summary>Pauses a trip it started, once the purchase in progress is done.</summary>
    public PartnerDone Pause(string? runId)
    {
        if (Live(runId) is not { } trip)
        {
            return new PartnerDone(false, NotUnderWay);
        }

        trip.Pause();
        return new PartnerDone(true, null);
    }

    /// <summary>Carries on with a trip that is paused. Not while a purchase is in doubt.</summary>
    public PartnerDone Resume(string? runId)
    {
        if (Live(runId) is not { } trip)
        {
            return new PartnerDone(false, NotUnderWay);
        }

        if (host.Data.ActiveRun is { Blocked: true })
        {
            return new PartnerDone(false, "A purchase is in doubt. Say whether it arrived first.");
        }

        trip.Resume();
        return new PartnerDone(!trip.Paused, trip.Paused ? trip.Notice : null);
    }

    /// <summary>
    /// The player's answer about a purchase in doubt, as EstateKeeper's own window takes it: bought counts it and its price,
    /// not bought lets a trip under way buy it again. Only for a purchase of its own trips, and only once.
    /// </summary>
    public PartnerDone Answer(PartnerAnswer? answer)
    {
        if (answer is not { Bought: { } bought, Id: { Length: > 0 } id, RunId: { Length: > 0 } runId })
        {
            return new PartnerDone(false, "An answer needs the trip, the purchase and whether it arrived.");
        }

        if (host.Data.ActiveRun is not { } book || book.ProjectId != ListId || book.ContentId != shop.Character || IdOf(book.RunId) != runId
            || book.Uncertain.FirstOrDefault(e => IdOf(e.Id) == id) is not { } entry)
        {
            return new PartnerDone(false, "That purchase isn't in doubt.");
        }

        run().Resolve(entry, bought);
        return new PartnerDone(true, null);
    }

    private const string NotUnderWay = "That trip isn't under way.";

    private ShoppingRun? Live(string? runId) =>
        run() is { Running: true } trip && host.Data.ActiveRun is { } book && book.ProjectId == ListId && IdOf(book.RunId) == runId ? trip : null;

    private static string IdOf(Guid id) => id.ToString("N");

    private static string EndOf(ShoppingRunRecord? record) =>
        record is null or { CutOff: true } ? "interrupted" : record.StoppedBecause is not null ? "stopped" : "finished";

    private static uint Inside(uint currency) => currency == Gil ? 0 : currency;

    private static uint Outside(uint currency) => currency == 0 ? Gil : currency;

    private static PartnerCheck Refused(string reason) => new(null, false, reason, 0, [], [], 0, null, 0, null);

    private static IEnumerable<(ShoppingRun.Merchant Seller, ShoppingNeed Need)> Buys(PartnerPlan plan) =>
        plan.Run.Merchants.Stops.Concat(plan.Run.Exchanges.Stops).SelectMany(s => s.Items.Select(i => (s.Vendor, i)));

    private static IReadOnlyList<(uint Currency, string Name, long Total)> CostsOf(PartnerPlan plan) =>
        [.. Buys(plan).GroupBy(b => b.Seller.Currency).Select(g => (g.Key, g.First().Seller.CurrencyName ?? "gil", g.Sum(b => b.Need.Total)))];

    // All that the player agreed to: who sells what, in which order, and for how much.
    private static string TermsOf(PartnerPlan plan) => string.Join(';', Buys(plan).Select(b =>
        string.Create(CultureInfo.InvariantCulture, $"{b.Seller.Vendor.NpcId},{b.Seller.Vendor.Territory},{b.Seller.ShopId},{b.Seller.Currency},{b.Need.ItemId},{b.Need.Quantity},{b.Need.UnitPrice}")));

    // What stands in the way of any trip.
    private string? NotNow() =>
        gate.Refuse(AutomatedAction.StartRun) is not null ? "Automatic shopping is off. Turn it on in EstateKeeper, under Settings › Shopping."
        : shop.Away is { } away ? away
        : run().Running ? "A shopping run is under way in EstateKeeper."
        : host.Data.ActiveRun is { Blocked: true } open && open.ContentId == shop.Character ? open.ProjectId == ListId ? "A purchase of the last trip is in doubt. Say whether it arrived first." : "EstateKeeper can't tell whether an earlier purchase went through. Answer in its shopping run window first."
        : shop.Busy;

    // What stands in the way of this one.
    private string? WhyNot(PartnerPlan plan, IReadOnlyDictionary<uint, long> limits)
    {
        var costs = CostsOf(plan);
        if (costs.Count == 0)
        {
            return "Nothing on the list can be bought.";
        }

        foreach (var (currency, name, total) in costs)
        {
            if (!limits.TryGetValue(currency, out var most))
            {
                return $"The list costs {total:N0} {name}, and no limit was given for it.";
            }

            if (total > most)
            {
                return $"The list costs {total:N0} {name}, more than the limit of {most:N0}.";
            }

            if (shop.Held(currency) is not { } held)
            {
                return $"EstateKeeper can't read how much {name} you have.";
            }

            var lacking = currency == 0
                ? SpendGuard.RefuseStart(total, held, Math.Max(0, host.Configuration.ShoppingMinGil))
                : held < total ? $"The list costs {total:N0} {name}, and you have {held:N0}." : null;
            if (lacking is not null)
            {
                return lacking;
            }
        }

        return null;
    }

    private PartnerPrice PriceOf(PartnerLine line, PartnerPlan plan)
    {
        var (seller, need) = Buys(plan).FirstOrDefault(b => b.Need.ItemId == line.Item);
        return need is null
            ? new PartnerPrice(line.Item, shop.NameOf(line.Item), line.Amount, Outside(line.Currency), null, null, 0, 0, plan.LeftOut.GetValueOrDefault(line.Item) ?? "EstateKeeper can't buy it.")
            : new PartnerPrice(line.Item, need.Name, need.Quantity, Outside(line.Currency), seller.Vendor.Name, seller.Vendor.Place, need.UnitPrice, need.Total, null);
    }
}
#endif
