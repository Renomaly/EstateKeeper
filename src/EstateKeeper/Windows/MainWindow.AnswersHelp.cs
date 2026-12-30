using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Entries;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Money;
using EstateKeeper.Core.Planning;

namespace EstateKeeper.Windows;

/// <summary>What Caretaker says to the questions Renomaly listed for it on 2026-12-29, about the player's gil, homes and furnishings, their chores, and what the colours and symbols mean.</summary>
internal sealed partial class MainWindow
{
    /// <summary>The gil in the lottery: what's still in the draw, and what only has to be collected.</summary>
    private CaretakerReply DepositsAnswer(DateTimeOffset now)
    {
        void Show() => ShowPage(MainTab.Overview);
        var held = plugin.Store.Entries.Holding(now).Where(e => e.Deposit > 0).OrderByDescending(e => e.Deposit).ToList();
        if (held.Count == 0)
        {
            return new("Not a single gil, as far as I've seen. All of it is yours to spend.") { Opens = Show, Chips = [Ask("How much gil do I have?")] };
        }

        var back = held.Where(e => e.Outcome == EntryOutcome.Lost).Sum(e => e.Deposit);
        var all = held.Sum(e => e.Deposit);
        var refund = back == 0 ? string.Empty : back == all ? " You can have all of it back: collect it at the placard." : $" Of that, {MillionsRound(back)} can be collected at the placard.";
        return new($"*{MillionsRound(all)}*, in {(held.Count == 1 ? "one entry" : $"{HeaderWords.Spelled(held.Count)} entries")}.{refund}")
        {
            Opens = Show,
            Rows = [.. held.Take(AnswerLines).Select(e => new CaretakerRow(NameOf(e.CharacterId) ?? HousingInfo.ShortAddress(e.District, e.Ward, e.Plot), FontAwesomeIcon.Coins)
            {
                Note = $"{HousingInfo.ShortAddress(e.District, e.Ward, e.Plot)}, {(e.Outcome switch { EntryOutcome.Lost => "to collect", EntryOutcome.Won => "won, to claim", _ => "in the draw" })}",
                Value = Gil.Short(e.Deposit),
                Tone = e.Outcome switch { EntryOutcome.Lost => Tone.Attention, EntryOutcome.Won => Tone.Good, _ => Tone.Pending },
                Keys = [EntrantKey(e.CharacterId)],
            })],
            Chips = [Ask("How much gil do I have?"), Ask("When does the lottery end?")],
        };
    }

    /// <summary>What it costs to move a house to another plot: the plot, less a part of what the old one cost.</summary>
    private CaretakerReply MovingAnswer(Asked asked)
    {
        void Show() => ShowPage(MainTab.Planner);
        var sizes = asked.Sizes.Count > 0 ? asked.Sizes : [PlotSize.Small, PlotSize.Medium, PlotSize.Large];
        var houses = (HomesAsked(asked) is { Count: > 0 } named ? named : plugin.Store.Estates.All).Where(h => HouseSize(h) is not null).ToList();
        var house = houses.Find(h => h.OwnerCharacterId == LoggedInCharacter && h.Kind == EstateKind.PersonalHouse) ?? houses.FirstOrDefault();
        string Between(long low, long high) => low >= Million ? $"{MillionsRound(low).Split(' ')[0]} to {MillionsRound(high)}" : $"up to {MillionsRound(high)}";
        if (house is null)
        {
            return new("You have no house to move yet. A first one costs the plot, and the permit to build on it.")
            {
                Opens = Show,
                Rows = [.. sizes.Select(s => new CaretakerRow($"{s} plot", FontAwesomeIcon.Home) { Note = $"And {MillionsRound(HousingCosts.Permit(s))} for the permit", Value = Between(HousingCosts.PlotPrice(s).Low, HousingCosts.PlotPrice(s).High) })],
                Chips = [Ask("Can I afford a medium plot?"), Ask("What's the cheapest plot?")],
            };
        }

        var paid = plugin.Store.Data.Relocations.Find(r => r.EstateId == house.Id)?.FromPrice is > 0 and var price ? price : RelocationMath.DefaultPrice(HouseSize(house)!.Value);
        var credit = GoalPathMath.RelocationCredit(paid);
        var costs = sizes.Select(s => (Size: s, Low: Math.Max(0, HousingCosts.PlotPrice(s).Low - credit), High: Math.Max(0, HousingCosts.PlotPrice(s).High - credit))).ToList();
        var words = costs is [var one]
            ? $"Moving {Home(house)} to {Article(one.Size.ToString())} {one.Size.ToString().ToLowerInvariant()} plot costs *{Between(one.Low, one.High)}*."
            : $"You pay for the new plot, less {AboutMillions(credit)} for the old one. Here's what's left to pay for {Home(house)}.";
        return new($"{words}{(costs.Count == 1 ? $" That's the plot, less {AboutMillions(credit)} for the old one." : string.Empty)}")
        {
            Opens = Show,
            Rows = costs.Count == 1 ? [] : [.. costs.Select(c => new CaretakerRow($"To {Article(c.Size.ToString())} {c.Size.ToString().ToLowerInvariant()} plot", FontAwesomeIcon.TruckMoving) { Value = Between(c.Low, c.High) })],
            Chips = [Ask($"Can I afford a {sizes[^1].ToString().ToLowerInvariant()} plot?"), Ask($"Show me {sizes[^1].ToString().ToLowerInvariant()} plots")],
            Note = $"The permit comes along, and so do {RelocationMath.IndoorCarried} furnishings indoors and {RelocationMath.OutdoorCarried} outdoors.",
        };
    }

    /// <summary>The seeds in the bags and with the retainers, and what they cross into together.</summary>
    private CaretakerReply SeedsAnswer()
    {
        plugin.CrossPlans.WantCatalogue();
        var names = plugin.Crops.Names;
        var held = Crops.All.Select(c => (Crop: c, Count: plugin.CrossPlans.Owned(c.Seed))).Where(c => c.Count > 0)
            .OrderByDescending(c => BringsADay(c.Crop) ?? 0).ThenByDescending(c => c.Count).ToList();
        if (held.Count == 0)
        {
            return new("I haven't seen any seeds of yours. I look in your bags as you play, and with your retainers when you open them.")
            {
                Opens = () => ShowPage(MainTab.Research),
                Chips = [Ask("What should I grow?"), Ask("How do I get seeds?", "where do i get seeds")],
            };
        }

        // What two of them give when they grow side by side, as long as the player doesn't have it yet.
        var more = held.SelectMany((h, i) => held.Skip(i + 1).Select(o => plugin.Crops.Crosses.Of(h.Crop.Id, o.Crop.Id))).OfType<CrossPair>().SelectMany(p => p.Gives).Distinct()
            .Where(g => held.TrueForAll(h => h.Crop.Id != g)).Select(Crops.Find).OfType<Crop>().OrderByDescending(c => SeedPrice(c) ?? 0).ToList();
        var (best, count) = held[0];
        var words = held.Count == 1 ? $"You have {Speech.Name(ItemSources.Some(best.Seed, ItemSources.Name(best.Seed), count))}. {HeaderWords.Capital(CrossPage.Days(best.Grows))} in the ground, and they're ready."
            : $"You have seeds for *{HeaderWords.Spelled(held.Count)} crops*.{(BringsADay(best) > 0 ? $" I'd start with the {Speech.Name(names.Kind(best))}: they bring in the most." : string.Empty)}";
        var crosses = more.Count == 0 ? string.Empty : $" Side by side, some of them can even give {GoalWords.Listed([.. more.Take(2).Select(c => Speech.Name(names.Seeds(c)))])}{(more.Count > 2 ? " and more" : string.Empty)}.";
        return new(words + crosses)
        {
            Crop = best.Id,
            Opens = () => ShowPage(MainTab.Research),
            Rows = held.Count == 1 ? [] : [.. held.Take(AnswerLines).Select(h => new CaretakerRow(names.Kind(h.Crop), FontAwesomeIcon.Seedling)
            {
                Picture = plugin.Crops.Icon(h.Crop),
                Note = $"{HeaderWords.Counted(h.Count, "seed")}, ready in {CrossPage.Days(h.Crop.Grows)}",
                Run = () => plugin.Caretaker.Ask($"tell me about {names.Kind(h.Crop)}"),
            })],
            Main = best.PotOnly ? null : NewPlan(best),
            Chips = [Ask("What sells best?", "which crops make the most money")],
        };
    }

    // "This" is the crop that's open in Research, or the one a plan is being made for.
    private Crop? CropMeant(Asked asked) => CropAsked(asked) ?? page switch
    {
        MainTab.Research when researchPart == 0 => Crops.Find(cropOpen),
        MainTab.GrowNew => Crops.Find(plugin.Configuration.CrossTarget),
        _ => null,
    };

    private CaretakerReply InApartmentAnswer(Asked asked)
    {
        var names = plugin.Crops.Names;
        var crop = CropMeant(asked);
        var what = crop is null ? "Everything that grows in a patch" : Speech.Name(names.Kind(crop));
        var words = crop is { PotOnly: true } ? $"Yes, and nowhere else! {what} only grow in a flowerpot, and an apartment has room for *two*."
            : $"Yes, in a flowerpot. {FirstCapital(what)} {(crop is not null && names.Several(crop) ? "grow" : "grows")} there just as well, and an apartment has room for *two* of them. They can't crossbreed, though.";
        return new(words)
        {
            Opens = () => ShowTopic(TopicsNow.First(t => t.Name == "flowerpots")),
            Chips = [Ask("Where can I buy a flowerpot?"), crop is null ? Ask("What should I grow?") : Ask($"About {names.Kind(crop)}", $"tell me about {names.Kind(crop)}")],
        };
    }

    /// <summary>The least that a crop costs to grow: its seed bought or gathered, or crossed from two others.</summary>
    private CaretakerReply CheapestGrowAnswer(Asked asked)
    {
        var names = plugin.Crops.Names;
        if (CropMeant(asked) is not { } crop)
        {
            // The player's own come first, and then what sells best.
            var known = plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).SelectMany(h => h.Garden?.Planters.SelectMany(p => p.Beds) ?? []).Select(b => Crops.Find(b.Crop)).OfType<Crop>()
                .Concat(Crops.All.Where(c => BringsADay(c) > 0).OrderByDescending(BringsADay)).DistinctBy(c => c.Id).Take(AnswerLines);
            return new("The cheapest way to grow which crop? Tell me its name, such as *\"Thavnairian Onions\"*.")
            {
                Looks = false,
                Rows = [.. known.Select(c => new CaretakerRow(names.Kind(c), FontAwesomeIcon.Seedling) { Picture = plugin.Crops.Icon(c), Run = () => plugin.Caretaker.Ask($"what's the cheapest way to grow {names.Kind(c)}") })],
            };
        }

        plugin.CrossPlans.WantPrices();
        var seeds = Speech.Name(names.Seeds(crop));
        var pairs = Answers(plugin.Crops.Crosses.For(crop.Id), crop.Id).Where(p => PairPrice(p.Pair) is not null).OrderBy(p => PairPrice(p.Pair)!.Value / Math.Max(0.01, p.ChanceOf(crop.Id))).ToList();
        var (owned, seed, gathered) = (plugin.CrossPlans.Owned(crop.Seed), SeedPrice(crop), plugin.Crops.GatheredAt(crop.Seed));
        List<CaretakerRow> rows = [];
        if (gathered is not null)
        {
            rows.Add(new("Gather the seed", FontAwesomeIcon.Leaf) { Note = gathered, Value = "free", Tone = Tone.Good });
        }

        if (seed is { } buys)
        {
            rows.Add(new("Buy the seed", FontAwesomeIcon.Store) { Note = plugin.Sources.GilPrice(crop.Seed) is null ? "On the market board" : "From a merchant", Value = InGil(buys) });
        }

        if (pairs.Count > 0)
        {
            var (one, other) = (Crops.Find(pairs[0].Pair.One)!, Crops.Find(pairs[0].Pair.Other)!);
            rows.Add(new($"{plugin.Crops.Name(one)} + {plugin.Crops.Name(other)}", FontAwesomeIcon.Random)
            {
                Picture = plugin.Crops.Icon(one),
                Note = $"{Percent(pairs[0].ChanceOf(crop.Id))} a bed, {CrossPage.Days(pairs[0].Grows)}",
                Value = InGil(PairPrice(pairs[0].Pair)!.Value),
            });
        }

        var cross = pairs.Count > 0 ? PairPrice(pairs[0].Pair) / Math.Max(0.01, pairs[0].ChanceOf(crop.Id)) : null;
        var words = owned > 0 ? $"With the {SpelledCount(owned, "seed")} you have already. That costs you nothing but a little soil."
            : gathered is not null ? $"Gather {seeds} yourself. All that costs you is a little soil, and some fresh air."
            : seed is { } gil && !(cross < gil) ? $"Buy {seeds}, for {AboutGil(gil)} each.{(pairs.Count > 0 ? " Crossing two others costs more, once you count the tries." : string.Empty)}"
            : pairs.Count > 0 ? $"Cross two cheaper crops. It takes a patch, some days and a bit of luck, but the seeds cost far less{(seed is null ? ", and nobody sells this one" : string.Empty)}."
            : $"I don't know a price for {seeds} at the moment. Ask me again in a while.";
        return new(words)
        {
            Unsure = rows.Count == 0 && owned == 0,
            Opens = () => ShowPairs(null, pairs.Count == 0 ? null : crop.Id),
            Rows = rows,
            Main = crop.PotOnly ? null : new("Compare the plans", FontAwesomeIcon.Seedling, () =>
            {
                PlanFor(crop, null, seeds: false, keeps: false);
                growWay = CrossWayKind.Cheapest;
            },
            "plan") { Ends = true },
        };
    }

    private CaretakerReply WithRetainersAnswer(Asked asked)
    {
        if (!plugin.CatalogsReady)
        {
            return StillReading;
        }

        void Show(string search)
        {
            (ownedSearch, ownedFilter, ownedView) = (search, default, OwnedView.Everywhere);
            ShowPage(MainTab.Owned);
        }

        var name = asked.Rest.Trim();
        var stock = CurrentStock();
        IReadOnlyList<MarketCatalog.MarketItem> meant = [];
        if (name.Length > 0)
        {
            (meant, var sure) = ItemsLike(name);
            if (!sure)
            {
                return NoSuchItem(name, meant, n => $"which retainer has my {n}");
            }
        }

        var rows = name.Length == 0 ? stock.Rows : [.. stock.Rows.Where(r => meant.Any(i => i.ItemId == r.ItemId))];
        var with = rows.SelectMany(r => r.Places.Where(p => p.Location.Stock.Place == StockPlace.Retainer && p.Location.Count > 0).Select(p => (Row: r, Who: p.Location.Stock.Label, p.Location.Count))).GroupBy(p => p.Who).OrderByDescending(g => g.Sum(p => p.Count)).ToList();
        if (with.Count == 0)
        {
            var elsewhere = name.Length > 0 && rows.FirstOrDefault(r => r.Count > 0) is { } other ? other : null;
            return new(elsewhere is not null ? $"None of them. You have {Speech.Name(ItemSources.Some(elsewhere.ItemId, elsewhere.Name, elsewhere.Count))}: {GoalWords.Listed([.. elsewhere.Places.Take(AnswerLines).Select(p => Speech.Plain(PlaceOf(p.Location)))])}."
                : $"None of them, as far as I've seen. Open your retainers at a summoning bell, and I'll remember what they carry.") { Unsure = elsewhere is null, Opens = () => Show(name) };
        }

        var pieces = with.Sum(g => g.Sum(p => p.Count));
        var first = with[0];
        var words = with.Count == 1 ? $"*{Speech.Plain(first.Key)}* has {(name.Length == 0 ? pieces == 1 ? "it: one furnishing" : $"all of it: {SpelledCount(pieces, "furnishing")}" : ItemSources.Some(first.First().Row.ItemId, first.First().Row.Name, first.First().Count))}."
            : $"{HeaderWords.Capital(HeaderWords.Spelled(with.Count))} of them. *{Speech.Plain(first.Key)}* has the most: {SpelledCount(first.Sum(p => p.Count), name.Length == 0 ? "furnishing" : "piece")}.";
        return new(words)
        {
            Glad = true,
            Opens = () => Show(name.Length > 0 && meant.Count == 1 ? meant[0].Name : name),
            Rows = with.Count == 1 && name.Length > 0 ? [] : [.. with.Take(AnswerLines).Select(g => new CaretakerRow(g.Key, FontAwesomeIcon.ConciergeBell)
            {
                Note = GoalWords.Listed([.. g.OrderByDescending(p => p.Count).Take(2).Select(p => p.Row.Name), .. g.Count() > 2 ? [$"{Whole(g.Count() - 2)} more"] : Array.Empty<string>()]),
                Value = Whole(g.Sum(p => p.Count)),
            })],
            Chips = [Ask("What do I still need to buy?")],
        };
    }

    /// <summary>Whether a merchant sells it, where they stand, and whether the market board is cheaper.</summary>
    private CaretakerReply MerchantAnswer(Asked asked)
    {
        var name = asked.Rest.Trim();
        if (name.Length == 0)
        {
            return Which("Buy what? Tell me its name, such as \"Glade Mansion Wall\", and I'll ask around.", n => MerchantAnswer(asked with { Rest = n }));
        }

        if (!plugin.CatalogsReady)
        {
            return StillReading;
        }

        var (like, sure) = ItemsLike(name);
        if (!sure)
        {
            return NoSuchItem(name, like, n => $"does a merchant sell {n}");
        }

        if (like.Count > 1)
        {
            var some = like.OrderByDescending(i => plugin.Furniture.Find(i.ItemId) is not null).Take(AnswerLines).ToList();
            return new("Which one do you mean?")
            {
                Looks = false,
                Rows = [.. some.Select(i => new CaretakerRow(i.Name, FontAwesomeIcon.ShoppingBasket) { Picture = i.Icon, Note = i.Category, Run = () => plugin.Caretaker.Ask($"does a merchant sell {i.Name}") })],
            };
        }

        var item = like[0];
        browsePrices.Want([item.ItemId]);
        var one = Speech.Name(item.Name);
        CaretakerButton[] chips = [Ask("How much is it?", $"how much is a {item.Name}"), Ask("Put one on my list", $"add a {item.Name} to my shopping list", FontAwesomeIcon.ShoppingBasket)];
        if (plugin.Sources.GilPrice(item.ItemId) is { } gil)
        {
            var vendors = plugin.Sources.GilVendors(item.ItemId).Where(v => v.Name.Length > 0).DistinctBy(v => v.Label).ToList();
            var board = browsePrices.Of(item.ItemId);
            var cheaper = board.ToBuy is { } buys && buys < gil ? $" The market board has it for less, though: {InGil(buys)}{(board.World is { } on ? $" on {on}" : string.Empty)}." : string.Empty;
            var needs = plugin.Sources.MerchantLockedBy(item.ItemId) is { } locked ? $" They need {Speech.Plain(locked.Needs)} first." : string.Empty;
            return new($"Yes! {one} costs *{InGil(gil)}* {(vendors.Count > 0 ? $"from the {Speech.Plain(vendors[0].Label)}" : "from a merchant")}.{needs}{cheaper}")
            {
                Glad = needs.Length == 0,
                Rows = [.. vendors.Take(3).Select(v => new CaretakerRow(v.Name, FontAwesomeIcon.StoreAlt) { Note = v.Place, Value = v.Coords })],
                Chips = chips,
            };
        }

        if (plugin.Sources.ReachableCurrencyOffers(item.ItemId) is [{ } trade, ..])
        {
            var who = plugin.Sources.CurrencyVendors(trade.ShopId).Select(v => v.Vendor).FirstOrDefault(v => v.Name.Length > 0);
            return new($"Not for gil, but you can trade for it: {one} costs *{Figure(trade.Each)} {trade.Short}*{(who is null ? string.Empty : $" from the {Speech.Plain(who.Label)}")}.") { Chips = chips };
        }

        return new(plugin.Sources.SpecialCost(item.ItemId) is { } special ? $"Not for gil. A shop takes {Speech.Plain(special)} for {one}."
            : item.Marketable ? $"No merchant sells {one}, so it's the market board, I'm afraid." : $"No. {one} isn't sold by a merchant, and players can't sell it either.") { Chips = item.Marketable ? chips : [] };
    }

    // What the other data centres would save, from the last look. It's asked for again after a while.
    private (string For, DateTimeOffset At, CentreTrip? Trip)? centreTrip;

    /// <summary>Whether shopping on another data centre is worth the trip, for one item or for everything that's still to buy.</summary>
    private CaretakerReply DataCentresAnswer(Asked asked)
    {
        if (!plugin.CatalogsReady)
        {
            return StillReading;
        }

        var home = Plugin.PlayerState is { IsLoaded: true, HomeWorld: { IsValid: true, Value: var world } } ? world.Name.ToString() : string.Empty;
        var centre = plugin.Worlds.DataCenterOf(home);
        List<(uint Item, int Count)> wanted = [];
        var name = asked.Rest.Trim();
        if (name.Length > 0 && ItemsLike(name) is (var items, true))
        {
            wanted = [(items[0].ItemId, 1)];
            name = items[0].Name;
        }
        else
        {
            var data = plugin.Store.Data;
            name = string.Empty;
            wanted = [.. data.DecorProjects.Append(null).SelectMany(p => DecorProjects.ItemsOf(data.Wishlist, p?.Id, data.DecorProjects).Select(i => (i.ItemId, SplitOf(p, plugin.Plans.LineAlone(i)).Buy)))
                .Where(i => i.Buy > 0 && plugin.Market.Find(i.ItemId) is { Marketable: true }).GroupBy(i => i.ItemId).Select(g => (g.Key, g.Sum(i => i.Buy)))];
        }

        void Show() => ShowPage(MainTab.Shopping);
        if (wanted.Count == 0)
        {
            return new("Not just now: there's nothing you still need to buy. Travelling there costs nothing, though, so do go sightseeing.") { Opens = Show };
        }

        if (centre.Length == 0)
        {
            return new("Log in with a character first, so that I know where you're at home.") { Unsure = true };
        }

        var key = $"{home}:{string.Join(',', wanted)}";
        if (centreTrip is not { } known || known.For != key || DateTimeOffset.UtcNow - known.At > TimeSpan.FromMinutes(10))
        {
            centreTrip = (key, DateTimeOffset.UtcNow, null);
            _ = Task.Run(async () =>
            {
                Dictionary<uint, AggregatedPrice> prices = [];
                try
                {
                    (prices, _) = await plugin.Prices.FetchSummaries(home, [.. wanted.Select(w => w.Item)]).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Plugin.Log.Information($"[prices] data centres: {ex.GetType().Name}");
                }

                var trip = CentreTrip.Of(wanted.Where(w => prices.ContainsKey(w.Item)).Select(w => (prices[w.Item], w.Count)), id => plugin.Worlds.NameOf(id) is { } on && plugin.Worlds.DataCenterOf(on) is var other && other != centre ? other : null);
                await Plugin.Framework.RunOnFrameworkThread(() => centreTrip = trip.Known > 0 ? (key, DateTimeOffset.UtcNow, trip) : null).ConfigureAwait(false);
            });
        }

        CaretakerReply? Found() => centreTrip is { Trip: { } trip } found && found.For == key ? CentreWords(trip, centre, name) with { Opens = Show } : null;
        return Found() ?? new CaretakerReply("I couldn't look up the prices over there just now. Ask me again in a moment.") { Unsure = true, Patience = 10, Once = Found };
    }

    private CaretakerReply CentreWords(CentreTrip trip, string centre, string item)
    {
        var least = plugin.Configuration.ShoppingTransferThreshold;
        var what = item.Length > 0 ? Speech.Name(item) : "what you still need";
        var rare = trip.OnlyThere == 0 ? string.Empty : item.Length > 0 ? string.Empty : $" {HeaderWords.Capital(SpelledCount(trip.OnlyThere, "thing"))} {(trip.OnlyThere == 1 ? "isn't" : "aren't")} for sale on {centre} at all, only elsewhere.";
        if (trip.Here == 0)
        {
            return new($"Yes: nobody on {centre} sells {what} at the moment, but somebody elsewhere does.") { Glad = true, Chips = [Ask("What do I still need to buy?")] };
        }

        if (trip.Centre is not { } there || trip.Saves <= 0)
        {
            return new($"No, stay at home. {centre} is as cheap as anywhere for {what}.{rare}") { Chips = [Ask("What do I still need to buy?")] };
        }

        List<CaretakerRow> rows = [new(centre, FontAwesomeIcon.Home) { Note = "Your data centre", Value = Gil.Short(trip.Here) }, new(there, FontAwesomeIcon.PlaneDeparture) { Note = item.Length > 0 ? null : "With its better offers", Value = Gil.Short(trip.There), Tone = trip.Saves >= least ? Tone.Good : Tone.Plain }];
        return new(trip.Saves >= least ? $"Yes, I'd go to *{there}*. It saves up to *{InGil(trip.Saves)}* on {what}, and the journey is free.{rare}"
            : $"Hardly. The best I can find is {Speech.Name(there)}, and it saves {InGil(trip.Saves)} on {what}. I'd put my feet up instead.{rare}")
        {
            Glad = trip.Saves >= least,
            Rows = rows,
            Note = $"I call it worth the trip from {InGil(least)}. You can change that in Settings, under Shopping.",
            Chips = [Ask("What do I still need to buy?")],
        };
    }

    private CaretakerReply LastRunAnswer(DateTimeOffset now)
    {
        void Show()
        {
            ShowShoppingView(2);
            ShowPage(MainTab.Shopping);
        }

        if (plugin.Store.Data.ShoppingHistory.MaxBy(r => r.Ended) is not { } run)
        {
            return new("There hasn't been one yet. When you let me do your shopping, I keep the receipts.") { Opens = Show, Chips = [Ask("How do I set up automatic shopping?"), Ask("What do I still need to buy?")] };
        }

        var collected = run.Lines.Count == 0 && run.Collected.Count > 0;
        var got = (collected ? run.Collected : run.Lines).Sum(l => l.Bought);
        var whole = !run.CutOff && run.StoppedBecause is not { Length: > 0 } && run.Unresolved().Count == 0;
        var ending = Speech.Plain(ShoppingHistory.Ending(run));
        ending = whole ? $"All of it, and it {ending}." : run.CutOff ? $"It was {ending}." : run.StoppedBecause is { Length: > 0 } ? $"It ended early: {ending}." : $"{HeaderWords.Capital(ending)}.";
        var worlds = run.Worlds.Distinct().Count();
        var words = got == 0 ? $"{HeaderWords.Capital(ClockNow(now).Past(run.Ended))}, it came back empty-handed."
            : $"{HeaderWords.Capital(ClockNow(now).Past(run.Ended))}, it {(collected ? "collected" : "bought")} *{SpelledCount(got, "piece")}*{(run.SpentInAll > 0 ? $" for {InGil(run.SpentInAll)}" : string.Empty)}{(worlds > 1 && !collected ? $", on {HeaderWords.Spelled(worlds)} worlds" : string.Empty)}.";
        return new($"{words} {ending}")
        {
            Glad = whole && got > 0,
            Opens = Show,
            Rows = [.. (collected ? run.Collected : run.Lines).Where(l => l.ItemId != 0 && l.Bought > 0).GroupBy(l => l.ItemId).OrderByDescending(g => g.Sum(l => l.Spent)).Take(3)
                .Select(g => new CaretakerRow(g.First().Name, FontAwesomeIcon.ShoppingBasket) { Picture = PictureOf(g.Key), Note = HeaderWords.Counted(g.Sum(l => l.Bought), "piece"), Value = g.Where(l => l.Currency is null).Sum(l => l.Spent) is > 0 and var gil ? InGil(gil) : null })],
            Main = new("See the report", FontAwesomeIcon.Receipt, () => plugin.ShowShoppingReport(run), "report"),
            Chips = [Ask("What do I still need to buy?")],
        };
    }

    private CaretakerReply ChoresLeftAnswer(DateTimeOffset now)
    {
        void Show() => Navigate(NavTarget.Chores);
        var chores = plugin.Store.Chores;
        if (chores.Count == 0)
        {
            return new("None at all: your list is empty. I can suggest a few that tick themselves, such as your daily roulettes.") { Opens = Show, Chips = [Ask("How do I add a chore?"), Ask("Which chores can you track automatically?")] };
        }

        var due = chores.FindAll(c => c.IsDue(now));
        if (due.Count == 0)
        {
            var next = chores.Where(c => c.LastDoneAt is not null).MinBy(c => c.LastDoneAt + c.Every)!;
            return new($"None! Everything is done. Next comes *{Speech.Plain(next.Title)}*, {ChoreText.When(next, now, TimeZoneInfo.Local).Words}.") { Glad = true, Opens = Show };
        }

        return due is [var only] ? ChoreAnswer(only) : new($"*{HeaderWords.Capital(HeaderWords.Spelled(due.Count))}* of your {SpelledCount(chores.Count, "chore")} are due.")
        {
            Opens = Show,
            Rows = [.. due.Take(AnswerLines).Select(c => ChoreRow(c) with { Run = () => plugin.Caretaker.Tell(ChoreAnswer(c)) })],
            Chips = [Ask("Which chores can you track automatically?")],
        };
    }

    private CaretakerReply ChoresTrackedAnswer()
    {
        var offered = ChoreTicks.Suggestions.Where(s => Features.Gardening || s.Work != Housework.Garden).ToList();
        var mine = plugin.Store.Chores.Select(ChoreTicks.WorkOf).ToHashSet();
        return new($"{HeaderWords.Capital(HeaderWords.Spelled(offered.Count))} of them. I see it in the game when you've done one, and tick it off. Your own chores you tick yourself, with much more satisfaction.")
        {
            Opens = () => Navigate(NavTarget.Chores),
            Rows = [.. offered.Select(s => new CaretakerRow(s.Title, FontAwesomeIcon.CalendarCheck) { Value = mine.Contains(s.Work) ? "on your list" : null, Tone = Tone.Good })],
            Chips = [Ask("What chores do I have left?"), Ask("How do I add a chore?")],
        };
    }

    // Which tone a colour is, as players call them.
    private static Tone? ToneCalled(string colour) => colour switch
    {
        "orange" => Tone.Attention,
        "green" => Tone.Good,
        "red" => Tone.Lost,
        "blue" => Tone.Pending,
        "purple" or "lilac" or "violet" => Tone.Estimate,
        "yellow" or "gold" or "golden" => Tone.Pick,
        "grey" or "gray" => Tone.Plain,
        _ => null,
    };

    private CaretakerReply ColoursAnswer(Asked asked, DateTimeOffset now)
    {
        var tone = ToneCalled(asked.Rest);
        CaretakerRow Meaning(Tone t)
        {
            var words = Meanings.About(t);
            var colon = words.IndexOf(':', StringComparison.Ordinal);
            return new(words[..colon], FontAwesomeIcon.Circle) { Note = HeaderWords.Capital(words[(colon + 2)..].TrimEnd('.')), Whole = true, Ink = t };
        }

        // A crop's colours say when it needs the player.
        if (Features.Gardening && (asked.Crops.Count > 0 || Places.Of(page) == MainPlace.Gardening) && tone is Tone.Attention or Tone.Good or Tone.Lost)
        {
            return new(tone switch
            {
                Tone.Attention => "In a garden, *orange* means: water it soon. It wilts within six hours.",
                Tone.Lost => "In a garden, *red* means it's wilting already. Water it now, and it'll forgive you.",
                _ => "In a garden, *green* means it's ready. Harvest it whenever you like, it won't run away.",
            }) { Looks = false, Chips = [Ask("What needs water?"), Ask("What do the colours mean?")] };
        }

        // The plot that's open says for itself what's up with it.
        if (tone is not null && asked.Text.Contains("plot", StringComparison.OrdinalIgnoreCase) && PlotAsked(asked) is { } plot && plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot) is { } live
            && plugin.Store.Status(live, now).Text is var text && text.Tone == tone)
        {
            return new($"{NameOf(plot)} is *{Speech.Plain(text.Ways[0])}*. {text.About}") { Opens = openPlot is null ? () => ShowPlot(plot) : null, Chips = [Ask("What do the colours mean?")] };
        }

        return tone is { } one ? new($"{Meanings.About(one)}{(one is Tone.Attention or Tone.Lost ? " Drop me on it, and I'll tell you more." : string.Empty)}") { Looks = false, Chips = [Ask("What do the colours mean?")] }
            : new("They're the same on every page, so you only learn them once.") { Looks = false, Rows = [Meaning(Tone.Good), Meaning(Tone.Attention), Meaning(Tone.Lost), Meaning(Tone.Pending), Meaning(Tone.Estimate), Meaning(Tone.Pick)] };
    }

    private static CaretakerReply SymbolsAnswer() => new("Pick me up and drop me on it, and I'll explain that very one. These are the ones on the plots:")
    {
        Looks = false,
        Rows = [.. new[] { PlotAvailabilityStatus.TakingEntries, PlotAvailabilityStatus.InDraw, PlotAvailabilityStatus.ExpectedRelist, PlotAvailabilityStatus.Upcoming, PlotAvailabilityStatus.AwaitingConfirmation }
            .Select(s => new PlotStatus(s, default, null, null, false, true)).Select(s => new CaretakerRow(s.Label, LookOf(s).Icon) { Ink = s.Tone })],
    };

    private CaretakerReply AppearanceAnswer() => new("I dress for the season: eight outfits, each worn while the game's own event is on. You can switch that off in *Settings*, under *Appearance*. My size is up to you, too.")
    {
        Looks = false,
        Main = new("Open the setting", FontAwesomeIcon.Cog, plugin.OpenAppearance, "setting"),
        Chips = [Ask("Bigger"), Ask("Smaller")],
    };
}
