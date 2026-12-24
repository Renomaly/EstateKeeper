using System.Diagnostics;
using System.Globalization;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// Works out the To buy list's rows: how many of each item a trip buys, where it's cheapest, what it costs and what it
/// would cost at home. Prices are the ones the plan pays, so a row agrees with the total under the list.
/// </summary>
internal sealed partial class MainWindow
{
    // New prices and pieces picked up in the game show within this long, for about a millisecond's work a frame.
    private const long BuyRowsMs = 500;
    private const double BuyRowsBudgetMs = 1;

    private List<BuyRow> buyRows = [];
    private List<BuyRow>? buyDraft;
    private List<List<(SourceItems Source, WishlistItem Item)>> buyTodo = [];
    private List<ShoppingSource> buyFor = [];
    private long buyPlans = -1;
    private long buyStarted;
    private int buyPieces;
    private HashSet<string> buyHome = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Keeps the rows up to date: at once after an edit or when other lists are ticked, else a few each frame.</summary>
    private void CountBuyRows(List<SourceItems> sources, ShoppingPlanner.View view)
    {
        var now = Environment.TickCount64;
        var plans = plugin.Plans.Generation;
        var others = !buyFor.SequenceEqual(sources.Select(s => s.Source));

        // Two plans on the screen, this one and the run window's, can each undo the other's counting: not every frame then.
        var atOnce = others || (buyPlans != plans && now - buyStarted >= 100);
        if (atOnce || (buyDraft is null && now - buyStarted >= BuyRowsMs))
        {
            buyFor = [.. sources.Select(s => s.Source)];
            buyPlans = plans;
            buyStarted = now;
            buyTodo = BuyLinesOf(sources);
            buyDraft = [];
        }

        if (buyDraft is null)
        {
            return;
        }

        var started = Stopwatch.GetTimestamp();
        while (buyDraft.Count < buyTodo.Count)
        {
            if (!atOnce && Stopwatch.GetElapsedTime(started).TotalMilliseconds >= BuyRowsBudgetMs)
            {
                return;
            }

            buyDraft.Add(MakeBuyRow(buyTodo[buyDraft.Count], view));
        }

        buyRows = buyDraft;
        buyDraft = null;
        buyPieces = buyRows.Sum(r => r.Buys);
    }

    // A project shows what is missing, and a list also what it has. Several together show each item once.
    private List<List<(SourceItems Source, WishlistItem Item)>> BuyLinesOf(List<SourceItems> sources)
    {
        if (sources is [var only])
        {
            return [.. only.Items.Where(i => i.ItemId != 0 && (only.Project is { IsShoppingList: true } || plugin.Plans.Left(i) > 0)).Select(i => new List<(SourceItems, WishlistItem)> { (only, i) })];
        }

        return
        [
            .. sources.SelectMany(s => s.Items.Where(i => i.ItemId != 0 && plugin.Plans.Left(i) > 0).Select(i => (Source: s, Item: i)))
                .GroupBy(l => l.Item.ItemId)
                .Select(g => g.ToList()),
        ];
    }

    private BuyRow MakeBuyRow(List<(SourceItems Source, WishlistItem Item)> lines, ShoppingPlanner.View view)
    {
        var itemId = lines[0].Item.ItemId;
        var market = plugin.Market.Find(itemId);
        var leftOut = lines.TrueForAll(l => LeftOutOf(l.Source.Project, itemId));
        var plans = lines.Where(l => leftOut || !LeftOutOf(l.Source.Project, itemId)).Select(l => (l.Source, l.Item, Line: plugin.Plans.TripLine(l.Item))).ToList();
        var missing = plans.Sum(p => p.Line.Availability.Missing);
        var buys = plans.Sum(p => PiecesToBuy(p.Source.Project, p.Item, p.Line));

        // The qualities of the lines that still miss pieces; an item wanted both ways shows how many of each.
        var asked = plans.Where(p => p.Line.Availability.Missing > 0).Select(p => plugin.ShoppingQuality(p.Item)).OfType<ItemQuality>().ToList();
        var quality = ItemQualities.For(ShoppingLists.Combine(asked), market?.CanBeHq ?? false);
        var split = QualitySplit(itemId, [.. plans.Select(p => (p.Source, p.Item))], view);
        var row = new BuyRow
        {
            ItemId = itemId,
            Name = market?.Name ?? ItemSources.Name(itemId),
            Lines = lines,
            Icon = IconOf(itemId),
            Kind = plugin.Furniture.Find(itemId)?.Category ?? market?.Category ?? string.Empty,
            Quality = split is { } two ? $"NQ {two.Nq:N0}, HQ {two.Hq:N0}" : quality == ItemQuality.Any ? null : QualityNames[(int)quality],
            Amount = buys > 0 ? buys : missing,
            Buys = leftOut ? 0 : buys,
            LeftOut = leftOut,
        };

        if (missing == 0)
        {
            return row with { Place = BuyPlace.Done, Where = "You have them all" };
        }

        // The player wants fewer on this trip: the whole need and its cost stay known.
        var all = plans.Sum(p => plugin.Plans.Line(p.Item).Availability.Missing);
        if (all > missing)
        {
            row = row with { Needs = row.Amount + all - missing, Whole = plans.Sum(p => plugin.Plans.Line(p.Item).Cost) };
        }

        // Every listing is too old for the planner to use: say so (DalamudQA recheck 2 of PR 35).
        if (plans.TrueForAll(p => p.Line.Availability.Missing == 0 || OnlyOldListing(p.Source.Project, p.Item, p.Line) is not null)
            && plans.Select(p => OnlyOldListing(p.Source.Project, p.Item, p.Line)).FirstOrDefault(o => o is not null) is { } old)
        {
            return row with
            {
                Place = BuyPlace.NoPrice,
                Where = $"Last seen at {Figure(old.Price)}{Lettering.Coin} on {old.World}, {Ago(DateTimeOffset.UtcNow - old.Seen)}",
                About = "Prices this old are often gone, so the trip leaves it out. Refresh the prices, or let it use older ones under Plan, More.",
            };
        }

        var price = BuyPrice.Of(plans.SelectMany(p => p.Line.Lines));
        if (plans.Select(p => p.Item).FirstOrDefault(IsCheaperNow) is { PriceDrop: { } drop } dropped)
        {
            row = row with { Cheaper = CheaperTag(dropped) };

            // The confirmed cheaper price, so the row agrees with its tag (Renomaly's QA check, 2026-12-18).
            var now = MarketRun.WithTax(drop.Price);
            // Unless the plan already buys at it: then its figures also have the pieces that cost more.
            var known = plans.SelectMany(p => p.Line.Lines).SelectMany(l => l.Listings).Any(l => MarketRun.WithTax(l.Unit) <= now);
            if (price is null || (!known && now < price.Each))
            {
                var world = drop.World ?? "the market board";
                return AtHome(row with
                {
                    Place = BuyPlace.Market,
                    Where = world,
                    Parts = [new BuyPart(BuyPlace.Market, world, row.Amount, now * row.Amount)],
                    Each = now,
                    Total = now * row.Amount,
                    About = $"Seen {AlertToasts.Ago(DateTimeOffset.UtcNow - drop.SeenAt)}."
                        + (dropped.EstimatedPrice > 0 ? $" The price in your list is {Figure(MarketRun.WithTax(dropped.EstimatedPrice))} gil{(dropped.PriceWorld is { Length: > 0 } listed ? $" on {listed}" : string.Empty)}. Open the row to use the new one." : string.Empty),
                }, quality, view);
            }
        }

        // Tomestones and scrips, when nothing sells it for gil or the player chose to pay that way (general shopping step 3).
        var trades = plans.Where(p => p.Source.Project is { IsShoppingList: true }).Select(p => ExchangePart(p.Item)).OfType<(ItemSources.CurrencyOffer Offer, int Pieces, long Cost)>().ToList();
        if (price is null && trades.Count > 0)
        {
            var offer = trades[0].Offer;
            var at = plugin.Shopping.NearestExchange(offer.ShopId);
            return row with
            {
                Place = BuyPlace.Exchange,
                Where = at is { Place.Length: > 0 } ? at.Place : "an exchange",
                About = $"{at?.Label ?? "An exchange"}, {Figure(offer.Each)} {offer.Short} each",
                Each = offer.Each,
                Total = trades.Sum(t => t.Cost),
                Currency = TinyCurrency(offer),
            };
        }

        if (price is not null)
        {
            var first = price.Parts[0];
            List<string> about = [];
            if (price.Parts.Count > 1)
            {
                about.Add(string.Join(", ", price.Parts.Select(p => $"{Figure(p.Quantity)} {(p.Place == BuyPlace.Merchant ? "from" : "on")} {p.Where}")));
            }
            else if (first.Place == BuyPlace.Merchant && first.Where.Length > 0)
            {
                about.Add(first.Where);
            }

            if (price.Quantity < buys && trades.Count == 0)
            {
                about.Add($"Only {Figure(price.Quantity)} for sale right now.");
            }

            if (trades.Count > 0)
            {
                about.Add($"{Figure(trades.Sum(t => t.Pieces))} more for {Figure(trades.Sum(t => t.Cost))} {trades[0].Offer.Short}.");
            }

            if (missing > buys)
            {
                about.Add($"{Figure(missing - buys)} more you get yourself.");
            }

            return AtHome(row with
            {
                Place = first.Place,
                Where = first.Place == BuyPlace.Merchant ? "a merchant" : first.Where.Length > 0 ? first.Where : "market board",
                Parts = price.Parts,
                About = about.Count > 0 ? string.Join('\n', about) : null,
                Each = price.Each,
                Total = price.Total,
            }, quality, view);
        }

        // What the player crafts, pays for with another currency or gets by hand isn't the trip's (DalamudQA recheck of PR 35).
        if (buys == 0 && plans.SelectMany(p => p.Line.Lines).FirstOrDefault(IsByHand) is { } own)
        {
            return row with
            {
                Place = BuyPlace.ByHand,
                Where = own.Kind switch
                {
                    SourceKind.Craft => "You craft it",
                    SourceKind.SpecialCurrency when own.Where.Length > 0 => $"You buy it for {own.Where}",
                    _ => "You get it yourself",
                },
            };
        }

        var (reason, more) = NoPriceReason(plans.First(p => p.Line.Availability.Missing > 0).Item);
        return row with { Place = BuyPlace.NoPrice, Where = reason, About = more };
    }

    /// <summary>Adds what the same pieces would cost on the home world, unless they're all bought there or at a merchant.</summary>
    private BuyRow AtHome(BuyRow row, ItemQuality quality, ShoppingPlanner.View view)
    {
        var home = view.Home;
        var away = row.Parts.Where(p => p.Place == BuyPlace.Market && !p.Where.Equals(home, StringComparison.OrdinalIgnoreCase)).Sum(p => p.Quantity);
        if (away == 0 || home.Length == 0 || view.Region.Length == 0)
        {
            return row;
        }

        if (!buyHome.Contains(home))
        {
            buyHome = new HashSet<string>([home], StringComparer.OrdinalIgnoreCase);
        }

        var pieces = row.Parts.Sum(p => p.Quantity);
        var quote = Quote(pieces);
        if (quote is { Cost: { } cost, Short: 0, Picked.Count: > 0 })
        {
            return row with { AtHome = (long)Math.Round(cost / (double)Math.Max(pieces, quote.Picked.Sum(l => l.Quantity))), Saved = cost - row.Total!.Value };
        }

        // Not enough of them for sale at home: what one costs there still says something, but nothing is saved for sure.
        return row with { AtHome = pieces > 1 ? Quote(1).Cost : null };

        PriceQuote Quote(int need) => plugin.Prices.Book.QuoteListings(row.ItemId, need, view.Region, DateTimeOffset.UtcNow, view.Preferences.MaxExcess, buyHome, quality);
    }

    private static string Figure(long amount) => amount.ToString("N0", CultureInfo.InvariantCulture);
}
