using System.Globalization;
using Dalamud.Interface;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Look.Props;
using EstateKeeper.Core.Money;
using EstateKeeper.Windows;

namespace EstateKeeper;

/// <summary>
/// Wishlist price drop alerts (Renomaly approved estatekeeper/price-drop-alerts-concept.png, 2026-12-18). While a
/// character is logged in it looks up, every 3 hours, Universalis' cached summary prices of every item still needed
/// (Decorate projects, the Unsorted wishlist and shopping lists) and tells the player through the usual alerts when one
/// is clearly cheaper than the price in their list (Core <see cref="PriceDrops"/> has the rules). It never buys and
/// never changes a price by itself: "Use this price" does that. The first check after login feeds the login summary.
/// </summary>
internal sealed class PriceDropWatcher
{
    // Long enough after login for the character to be loaded, short enough to make the login summary.
    private static readonly TimeSpan FirstLook = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RetryAfterError = TimeSpan.FromMinutes(30);
    private const int MaxRowsOnCard = 3;

    private readonly Plugin plugin;
    private readonly List<PriceDropAlert> held = [];
    private DateTimeOffset? loggedInAt;
    private DateTimeOffset nextTry = DateTimeOffset.MinValue;
    private bool manual;

    public PriceDropWatcher(Plugin plugin) => this.plugin = plugin;

    /// <summary>Gets a value indicating whether a check is waiting on Universalis.</summary>
    public bool Busy { get; private set; }

    /// <summary>Gets what the last check said, for /estate pricecheck.</summary>
    public string Describe()
    {
        var config = plugin.Configuration;
        if (!config.PriceDropAlerts)
        {
            return "price drop alerts off";
        }

        var last = plugin.Store.Data.LastPriceDropCheck;
        var tagged = plugin.Store.Data.Wishlist.Count(w => w.PriceDrop is not null);
        return last is { } at
            ? $"price drop alerts: last check {AlertToasts.Ago(DateTimeOffset.UtcNow - at)}, {tagged} items cheaper now, looking {ScopeName(config.PriceDropScope)} for {config.PriceDropPercent}% or more"
            : "price drop alerts: not checked yet";
    }

    /// <summary>"/estate pricedrops": runs a check at the next frame instead of waiting for the 3-hour timer.</summary>
    /// <returns>False when alerts are off or a check is running.</returns>
    public bool CheckNow()
    {
        if (Busy || !plugin.Configuration.PriceDropAlerts)
        {
            return false;
        }

        plugin.Store.Data.LastPriceDropCheck = null;
        manual = true;
        nextTry = DateTimeOffset.MinValue;
        loggedInAt = DateTimeOffset.MinValue;
        return true;
    }

    /// <summary>The character logged out: the next login looks again if 3 hours have passed.</summary>
    public void LoggedOut()
    {
        loggedInAt = null;
        nextTry = DateTimeOffset.MinValue;
    }

    /// <summary>Checks prices when due. Framework thread, while logged in.</summary>
    /// <param name="now">The time.</param>
    /// <param name="summaryPending">Whether a login summary is on its way: drops found now wait for it.</param>
    /// <param name="show">Shows an alert through the player's chosen channels.</param>
    public void Tick(DateTimeOffset now, bool summaryPending, Action<AlertToast> show)
    {
        var config = plugin.Configuration;
        if (!summaryPending && held.Count > 0)
        {
            // The summary went out without them (it was off, or the check came back late): show them as cards.
            var late = held.ToList();
            held.Clear();
            Present(late, show);
        }

        if (!Plugin.PlayerState.IsLoaded)
        {
            return;
        }

        loggedInAt ??= now;
        if (Busy || !config.PriceDropAlerts || !config.AlertsReachPlayer || plugin.ShoppingBusy || now < nextTry || now - loggedInAt < FirstLook)
        {
            return;
        }

        if (plugin.Store.Data.LastPriceDropCheck is { } last && now - last < PriceDrops.Interval && last <= now)
        {
            nextTry = last + PriceDrops.Interval;
            return;
        }

        var home = Plugin.PlayerState.HomeWorld;
        var world = home.IsValid ? home.Value.Name.ToString() : string.Empty;
        var lines = Lines();
        if (world.Length == 0 || lines.Count == 0)
        {
            Report(manual ? "No items still needed sell on the market board, so there was nothing to check." : null);
            plugin.Store.Data.LastPriceDropCheck = now;
            nextTry = now + PriceDrops.Interval;
            return;
        }

        Busy = true;
        var ids = lines.Select(l => l.Line.ItemId).Distinct().ToList();
        var scope = config.PriceDropScope;
        var percent = config.PriceDropPercent;
        _ = Task.Run(async () =>
        {
            Dictionary<uint, AggregatedPrice> prices = [];
            string? error = null;
            try
            {
                (prices, error) = await plugin.Prices.FetchSummaries(world, ids).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Plugin.Log.Information($"[prices] summary fetch failed: {ex.GetType().Name}");
                error = "Universalis could not be reached";
            }

            // Universalis' cached summary can be hours behind (Renomaly's live check, 2026-12-18): confirm each
            // possible drop against live listings in the same scope before saying anything.
            // Tagged items are confirmed too, so a tag never lives on from the summary alone.
            var candidates = await Plugin.Framework.RunOnFrameworkThread(() =>
                PriceDrops.Candidates(Lines(), prices, scope, percent, Quality)
                    .Concat(Lines().Where(l => l.Line.PriceDrop is not null).Select(l => l.Line.ItemId))
                    .ToHashSet()).ConfigureAwait(false);
            Dictionary<uint, ItemMarket> markets = [];
            var place = scope switch
            {
                PriceDropScope.HomeWorld => world,
                PriceDropScope.DataCentre => plugin.Worlds.DataCenterOf(world),
                _ => plugin.Worlds.RegionOf(world) ?? string.Empty,
            };
            if (candidates.Count > 0 && place.Length > 0)
            {
                string? listingsError = null;
                try
                {
                    (markets, listingsError) = await plugin.Prices.FetchListings(place, candidates, id => plugin.Worlds.NameOf(id)).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Plugin.Log.Information($"[prices] listings fetch failed: {ex.GetType().Name}");
                    listingsError = "Universalis could not be reached";
                }

                // The same fresh listings go in the price book, so the rows' "Cheapest in" column agrees with the
                // alert (Renomaly's recheck, 2026-12-18). The list's own prices don't change until Use this price.
                if (markets.Count > 0)
                {
                    var fresh = markets.Values.ToList();
                    await Plugin.Framework.RunOnFrameworkThread(() =>
                    {
                        plugin.Prices.Book.Add(fresh);
                        plugin.Plans.Invalidate();
                        plugin.Planner.Invalidate();
                    }).ConfigureAwait(false);
                }

                var rules = plugin.Prices.Rules;
                var now = DateTimeOffset.UtcNow;
                foreach (var id in candidates)
                {
                    if (markets.TryGetValue(id, out var market))
                    {
                        prices[id] = PriceDrops.FromListings(market, name => plugin.Worlds.IdOf(name), rules, now);
                    }
                    else if (listingsError is null)
                    {
                        // Nothing listed in the scope after all.
                        prices[id] = new AggregatedPrice { ItemId = id };
                    }
                    else
                    {
                        // Couldn't confirm: say nothing about it this time.
                        prices.Remove(id);
                    }
                }
            }

            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                Busy = false;
                try
                {
                    Finish(world, scope, percent, prices, markets, error, summaryPending, show);
                }
                catch (Exception ex)
                {
                    // A convenience: never let it break the frame.
                    Plugin.Log.Warning(ex, "[prices] price drop check failed");
                }
            }).ConfigureAwait(false);
        });
    }

    /// <summary>Hands the drops found for the login summary over to it (and forgets them).</summary>
    public IReadOnlyList<PriceDropAlert> TakeForSummary()
    {
        var found = held.ToList();
        held.Clear();
        return found;
    }

    /// <summary>"in the whole region" and so on, for hovers and logs.</summary>
    internal static string ScopeName(PriceDropScope scope) => scope switch
    {
        PriceDropScope.HomeWorld => "on your home world",
        PriceDropScope.DataCentre => "on your home data centre",
        _ => "in your whole region",
    };

    /// <summary>"CM05 Alderwood M", "your Unsorted wishlist" or a shopping list's name, for an item.</summary>
    internal string ListName(WishlistItem item) =>
        item.ProjectId is { } id && plugin.Store.Data.DecorProjects.FirstOrDefault(p => p.Id == id) is { } project
            ? project.Name
            : "your Unsorted wishlist";

    /// <summary>Lines still missing pieces that sell on the market board. Shopping lists only while their tab exists.</summary>
    private List<(WishlistItem Line, int Missing)> Lines() => plugin.Store.Data.Wishlist
        .Where(w => w.ItemId != 0 && plugin.Furniture.IsMarketable(w.ItemId))
        .Where(w => Features.AutomaticShopping || plugin.ShoppingListOf(w) is null)
        .Select(w => (w, plugin.Plans.Left(w)))
        .Where(p => p.Item2 > 0)
        .ToList();

    /// <summary>The quality a line counts, as its shopping list row shows it (Any when the item has no HQ).</summary>
    private Core.Shopping.ItemQuality Quality(WishlistItem line) =>
        plugin.ShoppingQuality(line) is { } quality
            ? Core.Shopping.ItemQualities.For(quality, plugin.Market.Find(line.ItemId)?.CanBeHq ?? false)
            : Core.Shopping.ItemQuality.Any;

    private void Finish(string world, PriceDropScope scope, int percent, Dictionary<uint, AggregatedPrice> prices, Dictionary<uint, ItemMarket> markets, string? error, bool summaryPending, Action<AlertToast> show)
    {
        // A shopping list is priced only on the worlds its "Shop in" choice visits, as its rows and planner are
        // (Renomaly's QA recheck, 2026-12-19: a drop on another data centre showed beside an Aether-only plan).
        var rules = plugin.Prices.Rules;
        var at = DateTimeOffset.UtcNow;
        AggregatedPrice? PriceOf(WishlistItem line)
        {
            if (plugin.ShoppingListOf(line) is { } list && plugin.Planner.ShopIn(list).Worlds is { } worlds)
            {
                return markets.TryGetValue(line.ItemId, out var market)
                    ? PriceDrops.FromListings(market, name => plugin.Worlds.IdOf(name), rules, at, worlds)
                    : prices.ContainsKey(line.ItemId) ? new AggregatedPrice { ItemId = line.ItemId } : null;
            }

            return prices.GetValueOrDefault(line.ItemId);
        }

        var now = DateTimeOffset.UtcNow;
        if (prices.Count == 0 && error is not null)
        {
            Plugin.Log.Information($"[prices] price drop check skipped: {error}");
            Report(manual ? $"Price drop check: {error}. Try again later." : null);
            nextTry = now + RetryAfterError;
            return;
        }

        var found = PriceDrops.Check(
            Lines(),
            PriceOf,
            scope,
            percent,
            Quality,
            id => plugin.Worlds.NameOf(id),
            world,
            now);
        plugin.Store.Data.LastPriceDropCheck = now;
        nextTry = now + PriceDrops.Interval;
        plugin.Store.Save();
        Plugin.Log.Information($"[prices] price drop check: {prices.Count} items priced, {found.Count} to tell");
        Report(manual ? $"Price drop check: {prices.Count} items checked {ScopeName(scope)} (shopping lists on their Shop in worlds), {(found.Count == 1 ? "1 drop" : $"{found.Count} drops")} to tell you about." : null);
        if (found.Count == 0)
        {
            return;
        }

        if (summaryPending && plugin.Configuration.LoginSummary && plugin.Configuration.SummarySections().HasFlag(SummarySections.Shopping))
        {
            held.AddRange(found);
            return;
        }

        Present(found, show);
    }

    private void Report(string? line)
    {
        manual = false;
        if (line is not null)
        {
            Plugin.ChatGui.Print(line, "EstateKeeper");
        }
    }

    private void Present(IReadOnlyList<PriceDropAlert> found, Action<AlertToast> show)
    {
        var lines = found
            .Select(a => (Alert: a, Line: plugin.Store.Data.Wishlist.FirstOrDefault(w => w.Id == a.Line)))
            .Where(p => p.Line is not null)
            .Select(p => (p.Alert, Line: p.Line!))
            .ToList();
        if (lines.Count == 0)
        {
            return;
        }

        if (lines.Count == 1)
        {
            show(Single(lines[0].Alert, lines[0].Line));
            return;
        }

        show(Grouped(lines));
    }

    private static string N(long gil) => gil.ToString("N0", CultureInfo.InvariantCulture);

    private static string Title(PriceDropAlert a) =>
        a.ByTarget || a.PercentOff <= 0 ? $"{a.Name} is at your price" : $"{a.Name} is {a.PercentOff}% cheaper";

    private AlertToast Single(PriceDropAlert a, WishlistItem line)
    {
        var lineId = line.Id;
        var itemId = a.ItemId;
        var each = MarketRun.WithTax(a.Price);
        var was = a.Reference > 0 ? MarketRun.WithTax(a.Reference) : 0;
        var where = a.World is { } w ? $" on {w}" : string.Empty;
        var need = a.Missing == 1 ? "1" : N(a.Missing);
        var because = a.ByTarget && line.PriceAlertTarget is { } target ? $"your alert price is {N(target)}, " : string.Empty;
        var chat = was > 0
            ? $"now {N(each)} gil{where} ({because}was {N(was)} in your list, {need} still needed)."
            : $"now {N(each)} gil{where} ({because}{need} still needed).";
        return new AlertToast(AlertTone.Opportunity, FontAwesomeIcon.ArrowTrendDown, "Price drop", Title(a), $"You still need {need}, for {ListName(line)}.", NavTarget.Open(MainTab.Decorate))
        {
            Items =
            [
                new AlertItemRow(plugin.Furniture.Find(itemId)?.Icon ?? ItemSources.Icon(itemId), $"{N(each)}{Lettering.Coin} each", a.World ?? "Market board")
                {
                    Value = was > each ? $"-{N(was - each)}" : null,
                    Note = was > 0 ? $"was {N(was)} in your list" : null,
                },
            ],
            Buttons =
            [
                new AlertButton("Use this price", () => UsePrices([lineId]), Primary: true),
                new AlertButton("Open item", () => plugin.ShowWishItem(lineId), Closes: false),
                new AlertButton("Universalis", () => Dalamud.Utility.Util.OpenLink($"https://universalis.app/market/{itemId}"), Closes: false),
                new AlertButton("Not now", () => { }),
            ],
            Duration = TimeSpan.FromSeconds(20),
            ChatText = chat,
            Key = "price-drop",
            Prop = AlertProp.PriceTag,
            OldPrice = was > 0 ? N(was) : null,
            PercentOff = a.PercentOff > 0 ? a.PercentOff : null,
        };
    }

    private AlertToast Grouped(List<(PriceDropAlert Alert, WishlistItem Line)> lines)
    {
        var saving = lines.Sum(l => l.Alert.Saving);
        var body = saving > 0 ? $"About {N(MarketRun.WithTax(saving))} gil less to finish, if you buy them now." : "Prices from Universalis, with tax.";
        var rows = lines.Take(MaxRowsOnCard).Select(l => new AlertItemRow(0, $"{l.Alert.Name} ×{N(l.Alert.Missing)}", ListName(l.Line))
        {
            Value = l.Alert.PercentOff > 0 ? $"{N(MarketRun.WithTax(l.Alert.Price))}, {l.Alert.PercentOff}% less" : N(MarketRun.WithTax(l.Alert.Price)),
            Note = l.Alert.World,
        }).ToList();
        var more = lines.Count - rows.Count;
        var ids = lines.Select(l => l.Line.Id).ToList();
        var chat = string.Join("; ", lines.Select(l =>
            $"{l.Alert.Name} {N(MarketRun.WithTax(l.Alert.Price))}{(l.Alert.World is { } w ? $" on {w}" : string.Empty)}{(l.Alert.PercentOff > 0 ? $" ({l.Alert.PercentOff}% cheaper)" : string.Empty)}")) + ".";
        return new AlertToast(AlertTone.Opportunity, FontAwesomeIcon.ArrowTrendDown, "Price drop", $"{lines.Count} items you need got cheaper", body, NavTarget.Open(MainTab.Decorate))
        {
            Items = rows,
            ItemsMore = more > 0 ? $"and {more} more" : null,
            Buttons =
            [
                new AlertButton("Use these prices", () => UsePrices(ids), Primary: true),
                new AlertButton("Show them", () => plugin.ShowPriceDrops(ids), Closes: false),
                new AlertButton("Not now", () => { }),
            ],
            Duration = TimeSpan.FromSeconds(20),
            ChatText = chat,
            Key = "price-drop",
            Prop = AlertProp.PriceTag,
        };
    }

    /// <summary>"Use this price": writes each cheaper price into the list, so totals and the Shopping Planner use it.</summary>
    internal void UsePrices(IEnumerable<Guid> lineIds)
    {
        var now = DateTimeOffset.UtcNow;
        var ids = lineIds.ToHashSet();
        var used = 0;
        foreach (var line in plugin.Store.Data.Wishlist.Where(w => ids.Contains(w.Id)))
        {
            used += PriceDrops.Use(line, now) ? 1 : 0;
        }

        if (used == 0)
        {
            return;
        }

        plugin.Plans.Invalidate();
        plugin.Planner.Invalidate();
        plugin.Store.Save();
    }
}
