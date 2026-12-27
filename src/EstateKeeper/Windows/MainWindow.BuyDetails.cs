using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Shopping;

namespace EstateKeeper.Windows;

/// <summary>
/// An open row of the To buy list: how many are wanted and in what quality, where the player's own are, what each world
/// asks, and what can be done with it. The parts stand beside each other where there's room.
/// </summary>
internal sealed partial class MainWindow
{
    // Prices from this many worlds, the cheapest first.
    private const int WorldsShown = 4;

    private void DrawBuyDetails(BuyRow row, ShoppingPlanner.View view, in BuyShape shape)
    {
        // How many and where they are, then the prices, which take the room that's left.
        List<(float Wide, Func<CardPart, float> Draw)> parts = [];
        DecorProject? list = null;
        if (row.Lines is [{ Source: { Source.FromDecorate: false, Project: { PlanId: null } own }, Item: var wanted }])
        {
            list = own;
            parts.Add((172, p => DrawWanted(p, own, wanted)));
            parts.Add((160, p => DrawWhereYours(p, wanted)));
        }
        else
        {
            parts.Add((178, p => DrawNeeds(p, row, view)));
        }

        parts.Add((250, p => DrawPrices(p, row, list, view)));
        DrawOpenCard("buy", row.Lines[0].Item.Id, row.Icon, shape.Width, shape.Height, shape.Narrow, parts, ActionsOf(row));
    }

    /// <summary>What the player asked for on their own list: how many, in what quality, how to pay and when to be told.</summary>
    private float DrawWanted(CardPart part, DecorProject list, WishlistItem item)
    {
        const float Values = 64;
        var scale = ImGuiHelpers.GlobalScale;
        var market = plugin.Market.Find(item.ItemId);
        var y = part.Name("How many");
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(10 * scale, ((26 * scale) - ImGui.GetTextLineHeight()) / 2));
        Field("Want");
        var quantity = item.Quantity;
        if (Widgets.Stepper("want", ref quantity, 1, market?.Unique == true ? 1 : ShoppingLists.MaxQuantity))
        {
            item.Quantity = quantity;
            SaveListChange();
        }

#if TEST_COMMANDS
        var typed = quantity;
        Qa.TestHook.Number("buy.want", ref typed);
        if (typed != quantity)
        {
            item.Quantity = typed;
            SaveListChange();
        }

#endif
        // The row shows how many are left to buy, so what the player has already is said here.
        if (plugin.Plans.Line(item).Availability is { Counted: > 0 } have)
        {
            y = part.Note(y - 1, have.Missing > 0 ? $"You have {Figure(have.Counted)}, so {Figure(have.Missing)} to buy." : "You have them all.") + 5;
        }

        if (market?.CanBeHq == true)
        {
            Field("Quality");
            using var combo = Widgets.PlainCombo("##quality", QualityNames[(int)item.Quality]);
            if (!combo && ImGui.IsItemHovered())
            {
                Widgets.Tooltip(AboutQuality);
            }

#if QA_BUILD
            Qa.QaProbe.MarkItem("buy.quality");
#endif
            for (var q = 0; combo && q < QualityNames.Length; q++)
            {
                if (ImGui.Selectable(QualityNames[q], q == (int)item.Quality) && q != (int)item.Quality)
                {
                    item.Quality = (ItemQuality)q;
                    SaveListChange();
                    if (plugin.Prices.LastRegion is { Length: > 0 } region)
                    {
                        plugin.Prices.SaveRegionPrice(item.ItemId, region);
                    }
                }
            }
        }

        // Pay with (general shopping step 3): gil by default. What only an exchange sells always costs its currency.
        var forGil = market is not { Marketable: false } || plugin.Sources.GilPrice(item.ItemId) is not null;
        if (forGil && item.Quality != ItemQuality.HqOnly && ExchangeOffer(item) is { } exchange)
        {
            Field("Pay with");
            var chosen = PaysWithCurrency(list, item);
            using var combo = Widgets.PlainCombo("##pay-with", chosen ? TinyCurrency(exchange) : "Gil");
#if QA_BUILD
            Qa.QaProbe.MarkItem("buy.pay-with");
#endif
            if (combo)
            {
                if (ImGui.Selectable("Gil, wherever it's cheapest", !chosen) && chosen)
                {
                    SetPayWith(list, item, false);
                }

                var held = ShoppingWindow.CurrencyHeld(exchange.Currency);
                if (ImGui.Selectable($"{exchange.Short}{(held is { } h ? $", you have {Figure(h)}" : string.Empty)}", chosen) && !chosen)
                {
                    SetPayWith(list, item, true);
                }
            }
        }

        if (plugin.Furniture.IsMarketable(item.ItemId))
        {
            Field("Alert at");
            DrawPriceAlertBox(item, 100 * scale);
        }

        return y;

        void Field(string name)
        {
            part.Pen.Write(plugin.Fonts.Body, part.X, y, 26, Theme.Muted, name);
            ImGui.SetCursorScreenPos(part.Pen.At(part.X + Values, y));
            y += 32;
        }
    }

    /// <summary>Where the pieces are that count for a line of the player's own list, and what it takes to carry the rest.</summary>
    private float DrawWhereYours(CardPart part, WishlistItem item)
    {
        var y = part.Name("Where yours are");
        var line = plugin.Plans.Line(item);
        var places = line.Availability.Places.Where(p => p.State is OwnershipState.AvailableNow or OwnershipState.NeedsRetrieval or OwnershipState.OtherCharacter).GroupBy(p => p.State).ToList();
        foreach (var group in places)
        {
            y = part.Fact(
                y,
                group.Key switch
                {
                    OwnershipState.NeedsRetrieval => "With your retainers",
                    OwnershipState.OtherCharacter => "Other characters",
                    _ => "In your bags",
                },
                Figure(group.Sum(p => p.Location.Count)),
                tip: group.Key == OwnershipState.AvailableNow ? null : $"Last seen {Ago(DateTimeOffset.UtcNow - group.Max(p => p.Location.Stock.SeenAt))}.");
        }

        if (places.Count == 0)
        {
            y = part.Note(y + 2, "You have none yet.");
        }

        // The other quality, which this line doesn't count.
        if (item.Quality != ItemQuality.Any && plugin.Market.Find(item.ItemId)?.CanBeHq == true)
        {
            var wantsHq = item.Quality == ItemQuality.HqOnly;
            var me = Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ContentId : 0;
            var other = plugin.Store.Data.Furnishings
                .Where(s => s.CharacterId == me && s.Place is StockPlace.Bags or StockPlace.Retainer)
                .Sum(s => HeldQuality.Of(s, item.ItemId) is var (nq, hq) ? (wantsHq ? nq : hq) : 0);
            if (other > 0)
            {
                y = part.Fact(y, wantsHq ? "NQ, not counted" : "HQ, not counted", Figure(other), Theme.Muted, tip: $"This line asks for {(wantsHq ? "high" : "normal")} quality.");
            }
        }

        if (InventoryCapacity.IsCrystal(item.ItemId))
        {
            return part.Note(y + 2, "Crystals have a bag of their own.");
        }

        var stack = plugin.Market.Find(item.ItemId)?.StackSize ?? 1;
        var slots = InventoryCapacity.SlotsNeeded([(line.Availability.Missing, stack, 0)]);
        return slots == 0 ? y : part.Note(y + 2, $"What's missing takes {(slots == 1 ? "a bag slot" : $"{Figure(slots)} bag slots")}{(stack > 1 ? $", {Figure(stack)} to a stack" : string.Empty)}.");
    }

    /// <summary>What a project still needs of an item, or which of the ticked lists need it.</summary>
    private float DrawNeeds(CardPart part, BuyRow row, ShoppingPlanner.View view)
    {
        if (row.Lines is [{ Source: var only, Item: var item }])
        {
            var held = plugin.Plans.Line(item).Availability;
            var at = part.Name(only.Project is null ? "On your wishlist" : only.Project.PlanId is null ? "For this project" : "For this plan");
            at = part.Fact(at, "Wanted", Figure(held.Required));
            at = held.Counted > 0 ? part.Fact(at, "Yours already", Figure(held.Counted)) : at;
            at = part.Fact(at, "Still missing", Figure(held.Missing));
            at = row.Later > 0 ? part.Fact(at, "On this trip", Figure(row.Amount)) : at;
            at = held.ToRetrieve > 0 ? part.Fact(at, "To retrieve", Figure(held.ToRetrieve), Theme.Pending, tip: "Some of yours are with a retainer or in a storeroom.") : at;
            return held.InFlight > 0 ? part.Fact(at, "Being bought now", Figure(held.InFlight), CurrencyBlue) : at;
        }

        var y = part.Name("Who needs it");
        foreach (var line in row.Lines)
        {
            var quality = plugin.ShoppingQuality(line.Item) is { } q and not ItemQuality.Any ? $", {QualityNames[(int)q]}" : string.Empty;
            y = DrawNeed(y, line, line.Source.Name + quality);
        }

        if (QualitySplit(row.ItemId, row.Lines, view) is { NqShort: var nq, HqShort: var hq } && nq + hq > 0)
        {
            var gaps = string.Join(" and ", new[] { (nq, "NQ"), (hq, "HQ") }.Where(g => g.Item1 > 0).Select(g => $"{Figure(g.Item1)} {g.Item2}"));
            y = part.Note(y + 2, $"Nobody sells {gaps} yet, so this trip can't buy {(nq + hq == 1 ? "it" : "them")}.", Theme.Attention);
        }

        return part.Note(y + 2, "What you own counts once: first for lists that want one quality only, then in the order of the lists.");

        // Each has an amount of its own, that a click opens for a new one.
        float DrawNeed(float top, (SourceItems Source, WishlistItem Item) line, string name)
        {
            var (now, all) = AmountsOf(line);
            if (all == 0)
            {
                return part.Fact(top, name, Figure(plugin.Plans.Left(line.Item)));
            }

            const float Tall = 28;
            var font = plugin.Fonts.Body;
            var (start, _) = DrawLineAmount($"buy.amount.{row.Name}.{line.Source.Name}", line, now, all, part.Pen, font, new(part.X + part.Width, true, top + (Tall / 2), 24, 40, Theme.Text));
            var fits = part.Pen.Fit(font, name, start - 10 - part.X);
            var end = part.Pen.Write(font, part.X, top, Tall, Theme.Text, fits);
            if (fits != name && OnRow(part.Pen.At(part.X, top), part.Pen.At(end, top + Tall)))
            {
                Widgets.Tooltip(name);
            }

            return top + Tall;
        }
    }

    /// <summary>What it costs: on the worlds where it's cheapest, at merchants and at an exchange.</summary>
    private float DrawPrices(CardPart part, BuyRow row, DecorProject? list, ShoppingPlanner.View view)
    {
        var market = plugin.Market.Find(row.ItemId);
        var quality = ItemQualities.For(ShoppingLists.Combine([.. row.Lines.Select(l => plugin.ShoppingQuality(l.Item)).OfType<ItemQuality>()]), market?.CanBeHq ?? false);
        var onBoard = market is not { Marketable: false };
        var region = view.Region.Length > 0 ? view.Region.Replace('-', ' ') : "your region";
        var y = part.Name(onBoard ? $"Prices in {region}" : "Where to buy it");
        if (onBoard)
        {
            var listings = view.Region.Length > 0 && plugin.Prices.Book.Market(row.ItemId, view.Region) is { } book ? book.Listings.Where(l => quality.Accepts(l.Hq)).ToList() : [];
            var worlds = listings.GroupBy(l => l.World, StringComparer.OrdinalIgnoreCase)
                .Select(g => (World: g.Key, Unit: g.Min(l => l.Unit), Pieces: g.Sum(l => l.Quantity)))
                .OrderBy(w => w.Unit).Take(WorldsShown).ToList();
            foreach (var (world, unit, pieces) in worlds)
            {
                // White where the trip buys it, quiet where it doesn't.
                var buys = row.Parts.Any(p => p.Place == BuyPlace.Market && p.Where.Equals(world, StringComparison.OrdinalIgnoreCase));
                var home = world.Equals(view.Home, StringComparison.OrdinalIgnoreCase) ? ", home" : string.Empty;
                y = part.Fact(y, $"{world}{home}, {Figure(pieces)} for sale", Figure(MarketRun.WithTax(unit)) + Lettering.Coin, buys ? Theme.Text : Theme.Muted);
            }

            if (worlds.Count == 0)
            {
                y = part.Note(y + 2, $"{plugin.Prices.NoListings(row.ItemId)}.");
            }
            else if (row is { Currency: null, Each: { } each, Place: BuyPlace.Market } && each > MarketRun.WithTax(worlds[0].Unit))
            {
                y = part.Note(y + 2, "The trip pays more for some: the cheaper ones are bigger stacks than you need, too old, too few, or on worlds it skips.");
            }

            if (listings.Count > 0 && listings.Max(l => l.Quantity) is var most && most > 1)
            {
                var fewest = listings.Min(l => l.Quantity);
                y = part.Note(y + 2, fewest == most ? $"Sold in stacks of {Figure(most)}." : $"Sold in stacks of {Figure(fewest)} to {Figure(most)}.");
            }
        }

        // Merchants sell normal quality only. With several of them the run takes the one nearest its route, so none is
        // named here (DalamudQA check, 2026-12-18).
        if (plugin.Sources.GilPrice(row.ItemId) is { } gil)
        {
            var vendors = plugin.Sources.GilOffers(row.ItemId).Select(o => o.Vendor.Name).Distinct(StringComparer.Ordinal).ToList();
            var who = quality == ItemQuality.HqOnly ? "A merchant, normal quality only" : vendors.Count switch
            {
                0 => plugin.Sources.MerchantLockedBy(row.ItemId) is { } needed ? $"A merchant, only {needed.When}" : "A merchant",
                1 => vendors[0],
                _ => $"{vendors.Count} merchants",
            };
            var buys = row.Parts.Any(p => p.Place == BuyPlace.Merchant);
            y = part.Fact(y, who, Figure(gil) + Lettering.Coin, buys ? Theme.Text : Theme.Muted, tip: vendors.Count > 1 && buys ? "The trip takes the one nearest its route." : null);
        }

        if (list is not null && quality != ItemQuality.HqOnly && ExchangeOffer(row.Lines[0].Item) is { } exchange)
        {
            y = part.Fact(y, plugin.Shopping.NearestExchange(exchange.ShopId)?.Label ?? "An exchange", $"{Figure(exchange.Each)} {exchange.Short}", CurrencyBlue);
        }

        if (list is not null && plugin.Planner.For(list).MaxExcess is var extra && extra > 0)
        {
            y = part.Note(y + 2, $"The trip may buy up to {Figure(extra)} more than you need.");
        }

        return y;
    }
}
