using System.Text.RegularExpressions;
using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Money;

namespace EstateKeeper.Windows;

/// <summary>What Caretaker says about what there is to buy, what things cost, what the player owns, and their gil and goals.</summary>
internal sealed partial class MainWindow
{
    private const string GilKey = "gil";

    private CaretakerReply ToBuyAnswer(Asked asked)
    {
        if (!plugin.CatalogsReady)
        {
            return StillReading;
        }

        // Each list with what it still needs, as the Shopping page counts it.
        var data = plugin.Store.Data;
        List<DecorProject> named = [.. data.DecorProjects.Where(p => asked.Projects.Contains(p.Id))];
        var lists = (named.Count > 0 ? named : data.DecorProjects.Append(null))
            .Select(p => (Project: p, Lines: DecorProjects.ItemsOf(data.Wishlist, p?.Id, data.DecorProjects)
                .Select(i => (Item: i, Plan: plugin.Plans.LineAlone(i), Pieces: SplitOf(p, plugin.Plans.LineAlone(i)))).Where(l => l.Pieces.All > 0).ToList()))
            .Where(l => l.Lines.Count > 0)
            .OrderByDescending(l => l.Lines.Sum(i => i.Plan.Cost)).ToList();
        if (lists.Count == 0)
        {
            return new(named.Count > 0 ? $"There's nothing left to buy for {GoalWords.Listed([.. named.Select(p => Speech.Name(p.Name))])}." : "There's nothing left to buy. When something's missing for a project or a list of yours, I tell you here.") { Glad = true, Opens = () => ShowPage(MainTab.Shopping), Chips = [Ask("How are my projects going?")] };
        }

        var (buy, craft) = (lists.Sum(l => l.Lines.Sum(i => i.Pieces.Buy)), lists.Sum(l => l.Lines.Sum(i => i.Pieces.Craft)));
        var (gil, materials) = (lists.Sum(l => l.Lines.Sum(i => i.Plan.Cost)), lists.Sum(l => l.Lines.Sum(i => i.Plan.CraftCost ?? 0)));
        var dearest = lists.SelectMany(l => l.Lines.Select(i => (l.Project, i.Item, i.Plan, i.Pieces))).OrderByDescending(i => i.Plan.Cost).ToList();
        var most = dearest[0] is { Plan.Cost: var top } first && top * 2 > gil && dearest.Count > 1 ? $" The {Speech.Name(first.Pieces.Buy == 1 ? first.Item.Name : ItemSources.Some(first.Item.ItemId, first.Item.Name, first.Pieces.Buy))} {(first.Pieces.Buy == 1 ? "is" : "are")} most of it." : string.Empty;
        var words = buy == 0 ? $"There's nothing to buy, but {SpelledCount(craft, "piece")} can be crafted."
            : $"You still need *{SpelledCount(buy, "piece")}*{(named.Count == 1 ? $" for {Speech.Name(named[0].Name)}" : string.Empty)}{(gil > 0 ? $", for {AboutMillions(gil)}" : string.Empty)}.{(craft > 0 ? $" {HeaderWords.Capital(HeaderWords.Spelled(craft))} more can be crafted{(materials > 0 ? $", with materials for {AboutMillions(materials)}" : string.Empty)}." : string.Empty)}{most}";
        return new(words)
        {
            Opens = () => OpenShoppingSource(ShoppingSource.Of(lists[0].Project), 0),
            Rows = lists.Count == 1
                ? [.. dearest.Take(AnswerLines).Select(l => new CaretakerRow(l.Item.Name, FontAwesomeIcon.ShoppingBasket) { Picture = PictureOf(l.Item.ItemId), Note = HeaderWords.Counted(l.Pieces.All, "piece"), Value = l.Plan.Cost > 0 ? InGil(l.Plan.Cost) : l.Pieces.Craft > 0 ? "craft" : null })]
                : [.. lists.Take(AnswerLines).Select(l => new CaretakerRow(l.Project?.Name ?? "Not in a project", l.Project is { IsShoppingList: true } ? FontAwesomeIcon.ClipboardList : FontAwesomeIcon.Couch)
                {
                    Note = HeaderWords.Counted(l.Lines.Sum(i => i.Pieces.All), "piece"),
                    Value = l.Lines.Sum(i => i.Plan.Cost) is > 0 and var costs ? InGil(costs) : null,
                    Run = () => OpenShoppingSource(ShoppingSource.Of(l.Project), 0),
                })],
            Main = new("See the plan", FontAwesomeIcon.Route, () =>
            {
                OpenShoppingSource(ShoppingSource.Of(lists[0].Project), 1);
                IsOpen = true;
            },
            "plan") { Ends = true },
            Chips = [Ask("Can I afford it?", "can i afford my shopping list"), Ask("How are my projects going?")],
        };
    }

    private static CaretakerReply StillReading => new("I'm still reading the game's furnishings. Ask me again in a moment.");

    private uint? PictureOf(uint item) => plugin.Market.Find(item)?.Icon is { } icon and > 0 ? icon : null;

    // What the player may mean by a name: the item itself, or those with all of its words. Otherwise the ones it's most like,
    // which are only a guess.
    private (IReadOnlyList<MarketCatalog.MarketItem> Items, bool Sure) ItemsLike(string words)
    {
        foreach (var name in (ReadOnlySpan<string>)[words, Owners().Replace(words, "'s"), Plural().Replace(words, "$1"), Plurals().Replace(words, "$1")])
        {
            if (plugin.Market.FindByName(name) is { } exact)
            {
                return ([exact], true);
            }

            if (name.Length > 1 && plugin.Market.Search(name, 12) is { Count: > 0 } found)
            {
                return (found, true);
            }
        }

        // With a letter wrong there's still one word that is right, or its beginning.
        var parts = words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 3).SelectMany(w => new[] { w, w[..^1], w[..Math.Min(4, w.Length)] }).Distinct();
        var near = parts.SelectMany(p => plugin.Market.Search(p, 200)).DistinctBy(i => i.ItemId).ToList();
        var alike = near.Select(i => (Item: i, Score: Nearest.Literal(words, i.Name))).Where(n => n.Score >= 0.6).OrderByDescending(n => n.Score).ToList();
        return alike.Count > 0 && alike[0].Score >= 0.9 ? ([alike[0].Item], true) : ([.. alike.Take(AnswerLines).Select(n => n.Item)], false);
    }

    // Asks for an item's name. What the player writes next is that name, unless there's nothing like it: then it's another question.
    private CaretakerReply Which(string says, Func<string, CaretakerReply> then) => new(says)
    {
        Unsure = true,
        Looks = false,
        Hint = "Its name",
        Hears = words => words.Trim() is { Length: > 2 } name && plugin.CatalogsReady && ItemsLike(name) is (_, true) ? then(name) : null,
    };

    private CaretakerReply NoSuchItem(string name, IReadOnlyList<MarketCatalog.MarketItem> near, Func<string, string> question) =>
        new($"I don't know anything called \"{Speech.Plain(name)}\". {(near.Count == 0 ? "Is it spelled like in the game?" : near.Count == 1 ? "Did you mean this?" : "Did you mean one of these?")}")
        {
            Unsure = true,
            Rows = [.. near.Select(i => new CaretakerRow(i.Name, FontAwesomeIcon.ShoppingBasket) { Picture = i.Icon, Run = () => plugin.Caretaker.Ask(question(i.Name)) })],
        };

    [GeneratedRegex(@"(?<=\w{3})s$", RegexOptions.IgnoreCase)]
    private static partial Regex Plural();

    [GeneratedRegex(@"(?<=\w{3})e?s\b", RegexOptions.IgnoreCase)]
    private static partial Regex Plurals();

    // "Queens Rest" is the Queen's.
    [GeneratedRegex(@"(?<=\w{2})s(?= \w)", RegexOptions.IgnoreCase)]
    private static partial Regex Owners();

    private CaretakerReply PriceAnswer(Asked asked)
    {
        var name = asked.Rest.Trim();
        if (name.Length == 0)
        {
            return Which("The price of what? Tell me its name, such as \"Glade Mansion Wall\".", n => PriceAnswer(asked with { Rest = n }));
        }

        if (!plugin.CatalogsReady)
        {
            return StillReading;
        }

        // Of several that fit, the furnishings first: that's what this plugin is about.
        var (like, sure) = ItemsLike(name);
        if (!sure)
        {
            return NoSuchItem(name, like, n => $"how much is a {n}");
        }

        var items = like.OrderByDescending(i => plugin.Furniture.Find(i.ItemId) is not null).Take(AnswerLines).ToList();

        uint[] ids = [.. items.Select(i => i.ItemId)];
        return PricesOf(items) with
        {
            Once = () =>
            {
                browsePrices.Want(ids);
                return items.TrueForAll(i => !i.Marketable || browsePrices.Of(i.ItemId).Known) ? PricesOf(items) : null;
            },
        };
    }

    private CaretakerReply PricesOf(List<MarketCatalog.MarketItem> items)
    {
        var rows = items.Select(i => (Item: i, Offer: OfferOf(i), Price: browsePrices.Of(i.ItemId))).ToList();
        if (rows.Count > 1)
        {
            return new($"I know {(rows.Count == AnswerLines ? "several" : HeaderWords.Spelled(rows.Count))} that fit. Which one do you mean?")
            {
                Rows = [.. rows.Select(r => new CaretakerRow(r.Item.Name, FontAwesomeIcon.ShoppingBasket)
                {
                    Picture = r.Item.Icon,
                    Note = r.Offer.From ?? (r.Offer.Gil is null ? null : r.Price.World is { } world ? $"on {world}" : "on the market board"),
                    Value = r.Offer.Gil is { } gil ? InGil(gil) : "no price",
                    Run = () => plugin.Caretaker.Ask($"how much is a {r.Item.Name}"),
                })],
            };
        }

        var (item, (cost, from), price) = rows[0];
        var one = Speech.Name(item.Name);
        var words = cost is { } each
            ? from is not null ? $"{one} costs *{InGil(each)}* {from}." : $"{one} costs *{InGil(each)}* on the market board{(price.World is { } on ? $", cheapest on {on}" : string.Empty)}."
            : from is not null ? $"{one} isn't sold for gil. You can trade it for {from}."
            : item.Marketable && !price.Known ? $"I couldn't look up the price of {one} just now. Ask me again in a moment."
            : item.Marketable ? $"Nobody is selling {one} at the moment."
            : $"{one} can't be bought. It isn't sold by a merchant, and players can't sell it either.";
        List<CaretakerRow> more = [];
        if (price.ToCraft is { } craft && craft > 0)
        {
            more.Add(new("Crafting it", FontAwesomeIcon.Hammer) { Note = "What its materials cost", Value = InGil(craft), Tone = craft < cost ? Tone.Good : Tone.Plain });
        }

        if (from is not null && cost is { } merchant && price.ToBuy is { } board && board != merchant)
        {
            more.Add(new("Market board", FontAwesomeIcon.Store) { Note = price.World, Value = InGil(board) });
        }

        if (price.SoldFor is { } sold && sold > 0)
        {
            more.Add(new("Sold for lately", FontAwesomeIcon.ChartLine) { Note = "On average", Value = InGil(sold) });
        }

        return new(words)
        {
            Rows = more,
            Chips = cost is null ? [] : [Ask("Put one on my list", $"add a {item.Name} to my shopping list", FontAwesomeIcon.ShoppingBasket), Ask("Do I have one?", $"do i have a {item.Name}")],
        };
    }

    private CaretakerReply OwnedAnswer(Asked asked)
    {
        var name = asked.Rest.Trim();
        if (!plugin.CatalogsReady)
        {
            return StillReading;
        }

        var stock = CurrentStock();
        if (name.Length == 0)
        {
            return new(stock.Pieces == 0 ? "I haven't seen any furnishings of yours yet. Open your storeroom, or your retainers' bags, and I'll remember what's in them."
                : $"You own *{SpelledCount(stock.Pieces, "furnishing")}*, as far as I've seen.") { Opens = () => ShowPage(MainTab.Owned) };
        }

        var (known, sure) = ItemsLike(name);
        if (!sure)
        {
            return NoSuchItem(name, known, n => $"do i have a {n}");
        }

        var owned = known.Select(i => stock.Rows.Find(r => r.ItemId == i.ItemId)).OfType<OwnedRow>().Where(r => r.Count > 0).ToList();
        void Show()
        {
            (ownedSearch, ownedFilter, ownedView) = (owned.Count == 1 ? owned[0].Name : name, default, OwnedView.Everywhere);
            ShowPage(MainTab.Owned);
        }

        if (owned.Count == 1 || (owned.Count > 1 && owned[0].Name.Equals(known[0].Name, StringComparison.Ordinal) && known.Count == 1))
        {
            var row = owned[0];
            return new($"You have {Speech.Name(ItemSources.Some(row.ItemId, row.Name, row.Count))}: {GoalWords.Listed([.. row.Places.Take(AnswerLines).Select(p => Speech.Plain(PlaceOf(p.Location)))])}.{(row.Reserved > 0 ? $" {HeaderWords.Capital(HeaderWords.Spelled(row.Reserved))} of them {(row.Reserved == 1 ? "is" : "are")} kept for a project." : string.Empty)}{(row.Unsure > 0 ? " I haven't seen all of them lately, though." : string.Empty)}")
            {
                Glad = true,
                Opens = Show,
                Chips = [Ask("What's one worth?", $"how much is a {row.Name}")],
            };
        }

        if (owned.Count > 1)
        {
            return new($"You have {HeaderWords.Spelled(owned.Count)} kinds of that, {SpelledCount(owned.Sum(o => o.Count), "piece")} in all.")
            {
                Opens = Show,
                Rows = [.. owned.Take(AnswerLines).Select(o => new CaretakerRow(o.Name, FontAwesomeIcon.BoxOpen) { Picture = o.Icon, Note = o.Where(LoggedInCharacter), Value = Whole(o.Count) })],
            };
        }

        var first = known[0];
        return plugin.Furniture.Find(first.ItemId) is null
            ? new($"I only keep count of furnishings{(Features.Gardening ? $", and of what your gardens need. {Speech.Name(first.Name)} is neither" : $", and {Speech.Name(first.Name)} isn't one")}.") { Chips = [Ask("How much is one?", $"how much is a {first.Name}")] }
            : new($"I haven't seen {Article(first.Name)} {Speech.Name(first.Name)} of yours. I remember what was in your bags, storerooms and retainers when you last opened them.")
            {
                Opens = () => ShowPage(MainTab.Owned),
                Chips = [Ask("How much is one?", $"how much is a {first.Name}"), Ask("Put one on my list", $"add a {first.Name} to my shopping list", FontAwesomeIcon.ShoppingBasket)],
            };
    }

    // "one placed in Frostlantern" or "two with Ivy".
    private static string PlaceOf(StockLocation at) => $"{HeaderWords.Spelled(at.Count)} " + at.Stock.Place switch
    {
        StockPlace.PlacedIndoors => $"placed in {at.Stock.Label}",
        StockPlace.PlacedOutdoors => $"in the yard of {at.Stock.Label}",
        StockPlace.Storeroom => $"in the storeroom of {at.Stock.Label}",
        StockPlace.Bags => $"in {at.Stock.Label}'s bags",
        _ => $"with {at.Stock.Label}",
    };

    private CaretakerReply GoalAnswer(Asked asked, DateTimeOffset now)
    {
        var state = plugin.Store.Clock.StateAt(now);
        WorkOutHunt(state, now);
        var plan = SavingFor(hunt, now);
        void Show() => ShowPage(MainTab.Planner);
        if (asked.Purse)
        {
            var read = plan.Purses.Where(p => p.Seen is not null).OrderByDescending(p => p.Carried + p.OnRetainers).ToList();
            return read.Count == 0
                ? new("I haven't read your gil yet. I do when you log in with a character.") { Opens = Show }
                : new($"You have {Speech.Name(MillionsRound(plan.Carried + plan.OnRetainers), GilKey)}{(plan.OnRetainers > 0 ? $", {MillionsRound(plan.OnRetainers)} of it with your retainers" : string.Empty)}.")
                {
                    Opens = Show,
                    Rows = read.Count == 1 ? [] : [.. read.Take(AnswerLines).Select(p => new CaretakerRow(p.Character.Name, FontAwesomeIcon.Coins) { Note = p.OnRetainers > 0 ? $"{MillionsRound(p.OnRetainers)} with retainers" : null, Value = InGil(p.Carried + p.OnRetainers), Keys = [GilKey] })],
                    Chips = [Ask("Can I afford a medium plot?"), Ask("How close am I to my goal?")],
                };
        }

        if (ListsMeant().IsMatch(asked.Text))
        {
            var left = plugin.CatalogsReady ? plugin.Store.Data.Wishlist.Sum(plugin.WishCost) : 0;
            return new(left == 0 ? "There's nothing left to buy, so yes." : plan.Purses.All(p => p.Seen is null) ? $"What's left costs {AboutMillions(left)}. I haven't read your gil yet, though."
                : plan.ToSpend >= left ? $"Yes. What's left costs {AboutMillions(left)}, and you can spend {Speech.Name(MillionsRound(plan.ToSpend), GilKey)}."
                : $"Not all of it. What's left costs {AboutMillions(left)}, and you can spend {Speech.Name(MillionsRound(plan.ToSpend), GilKey)}. You need *{MillionsRound(left - plan.ToSpend)}* more.") { Opens = Show, Glad = plan.ToSpend >= left, Chips = [Ask("What do I still need to buy?")] };
        }

        if (asked.Sizes.Count > 0 || asked.PlotNumber is not null)
        {
            return AffordAnswer(asked, plan, now) with { Opens = Show };
        }

        var goals = plan.Goals.Where(g => g.Goal.IsActive).ToList();
        if (goals.Count == 0)
        {
            return new($"You aren't saving for anything yet.{(plan.Purses.Any(p => p.Seen is not null) ? $" You can spend {Speech.Name(MillionsRound(plan.ToSpend), GilKey)}." : string.Empty)} Add a goal, and I'll tell you how far you are.") { Opens = Show, Chips = [Ask("Can I afford a medium plot?")] };
        }

        var goal = goals.Find(g => g.State == GoalState.ToGo) ?? goals[0];
        var name = Speech.Name(goal.Goal.Name, GoalKey(goal.Goal.Id));
        var advice = GoalWords.Advice(goal, state, TimeZoneInfo.Local);
        var words = goal.State switch
        {
            GoalState.ToGo when goal.NothingRead => $"{name} needs *{MillionsRound(goal.Cost.Total)}*. I haven't read your gil yet, so I can't tell how much is missing.",
            GoalState.ToGo when goal.ToGo >= goal.Cost.Total => $"{name} needs *{MillionsRound(goal.Cost.Total)}*, and there's nothing towards it yet.",
            GoalState.ToGo => $"{name}: you still need *{MillionsRound(goal.ToGo)}*. The other {MillionsRound(goal.Cost.Total - goal.ToGo)} are there.",
            GoalState.InDraw => $"{name}: the gil is in the lottery.",
            GoalState.ToCollect => $"{name}: {MillionsRound(goal.ToCollect)} still waits at a placard.",
            GoalState.Won => $"{name}: the plot is won!",
            _ => $"{name}: you have all the gil you need!",
        };
        return new($"{words}{(advice.Length > 0 ? $" {advice}" : string.Empty)}")
        {
            Glad = goal.State is GoalState.Ready or GoalState.Won,
            Opens = Show,
            Rows = goals.Count == 1 ? [] : [.. goals.Take(AnswerLines).Select(g => new CaretakerRow(g.Goal.Name, FontAwesomeIcon.Bullseye) { Note = GoalWords.Needs(g), Value = GoalWords.State(g).Brief, Tone = GoalWords.State(g).Tone, Keys = [GoalKey(g.Goal.Id)] })],
            Chips = [Ask("How much gil do I have?"), Ask("Show me what fits", "show me plots i can afford")],
        };
    }

    [GeneratedRegex(@"\b(shopping|lists?|projects?|furnish\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ListsMeant();

    private static string GoalKey(Guid goal) => $"goal:{goal:N}";

    private static string MillionsRound(long gil) => gil >= Million ? $"{Math.Round((double)gil / Million, 1).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} million gil" : InGil(gil);

    // "Can I afford a medium?": what the cheapest one for sale costs, or what they usually do.
    private CaretakerReply AffordAnswer(Asked asked, SavingPlan plan, DateTimeOffset now)
    {
        PlotLine? plot = null;
        if (PlotsWorld is { } world && plugin.Store.LiveWorld(world) is not null)
        {
            var filter = FilterOf(asked with { Cheapest = true, MaxPrice = null }, plugin.Store.Clock.StateAt(now).Phase == LotteryPhase.Entry);
            var found = PlotsFor(world, filter, now);
            plot = asked.PlotNumber is { } number ? found.Find(r => r.At.Plot == number && r.At.Ward == asked.Ward) : found.FirstOrDefault();
        }

        var size = asked.Sizes.Count > 0 ? asked.Sizes[0] : PlotSize.Small;
        var price = plot?.Price ?? HousingInfo.TypicalPrice(size);
        var kind = $"{Article(size.ToString())} {size.ToString().ToLowerInvariant()} plot";
        var costs = plot is { } sale ? asked.PlotNumber is not null ? $"{NameOf(sale.At)} costs {MillionsRound(price)}" : $"the cheapest {size.ToString().ToLowerInvariant()} plot for sale, {NameOf(sale.At)}, costs {MillionsRound(price)}" : $"{kind} usually costs about {MillionsRound(price)}";
        var has = plan.ToSpend;
        return new(plan.Purses.All(p => p.Seen is null) ? $"{HeaderWords.Capital(costs)}. I haven't read your gil yet, so I can't tell whether that's enough."
            : has >= price
            ? $"Yes: {costs}, and you can spend *{MillionsRound(has)}*."
            : $"Not yet: {costs}, and you can spend {MillionsRound(has)}. You need *{MillionsRound(price - has)}* more.")
        {
            Glad = has >= price && plan.Purses.Any(p => p.Seen is not null),
            Note = $"The construction permit for the house is another {MillionsRound(HousingCosts.Permit(size))}.",
            Rows = plot is { } shown ? [RowOf(shown, price: true)] : [],
            Chips = [Ask($"Show me {size.ToString().ToLowerInvariant()} plots"), Ask("How much gil do I have?")],
        };
    }
}
