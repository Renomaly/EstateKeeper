// Compiled only into Dev and QA builds (PARTNER_TRIPS). See EstateKeeper.csproj.
#if PARTNER_TRIPS
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Partners;

namespace EstateKeeper;

/// <summary>Planning a list another plugin asks for (<see cref="PartnerTrips"/>): merchants and exchanges, and no prices to look up.</summary>
internal sealed partial class ShoppingRun
{
    /// <summary>Gets what's on hand in a currency, or null when nobody is logged in.</summary>
    /// <param name="currency">The currency's item, or 0 for gil.</param>
    internal long? PurseNow(uint currency) => game.IsLoggedIn ? Purse(currency) : null;

    /// <summary>Plans a list as it stands: the amounts asked for, each paid in the currency asked for.</summary>
    /// <param name="lines">The list; an item is on it once, and gil is currency 0.</param>
    /// <returns>The trip, and why each item left out of it is.</returns>
    internal PartnerPlan PlanFor(IReadOnlyList<PartnerLine> lines)
    {
        var sources = plugin.Sources;
        var leftOut = new Dictionary<uint, string>();
        var needs = new List<ShoppingNeed>();
        var exchangeNeeds = new List<ShoppingNeed>();
        var exchangeOf = new Dictionary<uint, ItemSources.CurrencyOffer>();
        foreach (var line in lines)
        {
            var name = ItemSources.Name(line.Item);
            if (line.Currency == 0)
            {
                if (sources.GilPrice(line.Item) is { } price && sources.GilOffers(line.Item).Count > 0)
                {
                    needs.Add(new ShoppingNeed(line.Item, name, line.Amount, price));
                }
                else
                {
                    leftOut[line.Item] = Locked(sources.MerchantLockedBy(line.Item)) ?? "No merchant EstateKeeper knows sells it for gil.";
                }
            }
            else if (sources.ReachableCurrencyOffers(line.Item).FirstOrDefault(o => o.Currency == line.Currency) is { } offer)
            {
                exchangeOf[line.Item] = offer;
                exchangeNeeds.Add(new ShoppingNeed(line.Item, name, line.Amount, offer.Each));
            }
            else
            {
                leftOut[line.Item] = Locked(sources.ExchangeLockedBy(line.Item)) ?? "No exchange EstateKeeper can shop at has it for that currency.";
            }
        }

        var merchants = MerchantStops(needs);
        var exchanges = ExchangeStops(exchangeNeeds, exchangeOf);
        foreach (var need in merchants.Unreachable.Concat(exchanges.Unreachable))
        {
            leftOut[need.ItemId] = "EstateKeeper can't get to its merchant.";
        }

        return new PartnerPlan(
            new RunPlan(new Dictionary<uint, IReadOnlyList<WorldPrice>>(), merchants with { Unreachable = [] }, [], [], false, [], [], 0) { Exchanges = exchanges with { Unreachable = [] } },
            leftOut);
    }

    private static string? Locked(Core.Shopping.MerchantLock? needed) => needed is null ? null : $"Its merchant sells it {needed.When}.";
}
#endif
