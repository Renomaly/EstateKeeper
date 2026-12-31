using System.Text.RegularExpressions;
using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;
using EstateKeeper.Core.Lottery;
using EstateKeeper.Core.Planning;
using EstateKeeper.Core.Shopping;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// What Caretaker does for the player. It says first what it would do, and does it after one click: "it does what you ask,
/// after one click to confirm" (approved by Renomaly, 2026-12-27). It never buys anything or enters a lottery.
/// </summary>
internal sealed partial class MainWindow
{
    private CaretakerButton Undo(Action run, string says = "All right, I've put it back.") => new("Undo", FontAwesomeIcon.Undo, () =>
    {
        run();
        plugin.Caretaker.Tell(new(says) { Looks = false });
    },
    "undo");

    // Does it, and says so.
    private CaretakerButton Do(string words, FontAwesomeIcon icon, Action run, Func<CaretakerReply> done) => new(words, icon, () =>
    {
        run();
        plugin.Caretaker.Tell(done() with { Looks = false, Glad = true });
    },
    "do");

    private CaretakerReply TravelAnswer(Asked asked)
    {
        var estates = plugin.Store.Estates;
        if (HomesAsked(asked) is [{ } named, ..])
        {
            return To(named);
        }

        if (asked.PlotNumber is not null || Regex.IsMatch(asked.Text, @"\bplot\b", RegexOptions.IgnoreCase))
        {
            return PlotAsked(asked) is { } plot ? Going(new TravelPlace(plot.World, plot.District, plot.Ward, plot.Plot), AddressOf(plot), () => ShowPlot(plot), NameOf(plot))
                : new("Which plot do you mean? Open one, or tell me its address, such as \"Goblet, ward 5, plot 30\".") { Unsure = true, Looks = false };
        }

        // A friend's house from the Address Book, or that of another character of the player's.
        if (FriendAsked(asked) is { } friend)
        {
            return friend;
        }

        // Home is where the character being played lives, or the only home there is.
        List<Estate> all = [.. estates.All, .. estates.Shared];
        bool Says(string words) => Regex.IsMatch(asked.Text, $@"\b({words})\b", RegexOptions.IgnoreCase);
        Func<Estate, bool>? kind = Says("apartments?|flat") ? h => h.Kind == EstateKind.Apartment
            : Says("(private )?chambers?|room") ? h => h.Kind == EstateKind.PrivateChamber
            : Says("fc|free company|company") ? h => h.Kind == EstateKind.FreeCompanyHouse
            : Says("gardens?|patch|patches|crops|plants") && GardensNow().Homes is { Count: > 0 } gardens ? h => gardens.Any(g => g.Home.Id == h.Id)
            : Says("house") ? h => h.Kind is EstateKind.PersonalHouse or EstateKind.FreeCompanyHouse : null;
        if (kind is not null && all.Any(kind))
        {
            all = [.. all.Where(kind)];
        }

        var own = all.Where(h => h.OwnerCharacterId == LoggedInCharacter || h.Members.Contains(LoggedInCharacter)).ToList();
        if ((own.Count > 0 ? own : all) is [var only])
        {
            return To(only);
        }

        return all.Count == 0 ? new(NoHomeYet) { Opens = () => ShowPage(MainTab.Estates) } : new("With pleasure! Which one?")
        {
            Looks = false,
            Rows = [.. (own.Count > 0 ? own : all).Take(AnswerLines).Select(h => new CaretakerRow(HomeText.Name(h), FontAwesomeIcon.Home) { Note = HomeText.ShortAddress(h), Run = () => plugin.Caretaker.Ask($"take me to {HomeText.Name(h)}") })],
        };

        CaretakerReply? FriendAsked(Asked asked)
        {
            CaretakerReply ToHouse(DirectoryHouse house) => Going(new TravelPlace(house.World, house.District, house.Ward, house.Plot), house.Name, null, Speech.Name(house.Name));
            var found = AddressWords.Find(asked.Text, SavedHouses);
            if (found is [var one])
            {
                return ToHouse(one);
            }

            if (found.Count > 1)
            {
                return new("I know more than one by that name. Which one?")
                {
                    Looks = false,
                    Rows = [.. found.Take(AnswerLines).Select(h => new CaretakerRow(h.Name, FontAwesomeIcon.AddressBook) { Note = $"{HousingInfo.ShortAddress(h.District, h.Ward, h.Plot)}, {h.World}", Run = () => plugin.Caretaker.Tell(ToHouse(h)) })],
                };
            }

            if (AddressWords.Whose(asked.Text) is not { } who)
            {
                return null;
            }

            var own = plugin.Store.Characters.All.FirstOrDefault(c => c.Name.Split(' ').Contains(who, StringComparer.OrdinalIgnoreCase));
            return own is null
                ? new($"I haven't got {Speech.Plain(who)} in your *Address Book* yet. Right-click them in the game's Friend List, choose *Add house to Address Book*, and I'll know the way.") { Unsure = true, Opens = () => ShowPage(MainTab.AddressBook) }
                : estates.All.Where(h => h.OwnerCharacterId == own.ContentId).ToList() is [var theirs, ..] ? To(theirs) : null;
        }

        CaretakerReply To(Estate home) => Trip.For(home) is { } trip ? Going(trip.Place, HomeText.Name(home), null, Home(home)) : new($"I don't know where {Home(home)} is.") { Unsure = true };

        CaretakerReply Going(TravelPlace place, string name, Action? opens, string marked)
        {
            if (LifestreamTravel.IsTravellingTo(place))
            {
                return OnTheWay(place, new($"We're on our way to {marked} already!") { Looks = false });
            }

            return TravelBlocked() is { } why ? new($"I can't take you to {marked} just now. {Sentence(why)}") { Unsure = true, Opens = opens }
                : new($"I can take you to {marked}. Shall we go?") { Looks = false, Opens = opens, Main = TravelTo(place, name) };
        }
    }

    private CaretakerReply WatchAnswer(Asked asked, DateTimeOffset now)
    {
        // "Watch medium plots in the Mist" is a search that tells about new ones.
        if (asked.PlotNumber is null && (asked.Sizes.Count > 0 || asked.Districts.Count > 0 || asked.MaxPrice is not null || asked.FewerThan is not null))
        {
            return RemindOfPlots(asked);
        }

        if (PlotAsked(asked) is not { } plot)
        {
            return new("Which plot shall I watch? Open one, or tell me its address, such as \"Goblet, ward 5, plot 30\".") { Unsure = true, Looks = false };
        }

        var live = plugin.Store.FindLive(plot.World, plot.District, plot.Ward, plot.Plot);
        if (WatchedAt(plot) is { } watched)
        {
            return new($"I'm watching {NameOf(plot)} already.")
            {
                Opens = live is null ? null : () => ShowPlot(plot),
                Other = new("Stop watching", FontAwesomeIcon.Star, () =>
                {
                    plugin.Store.Watchlist.Remove(watched.Id);
                    plugin.Photos.Sweep();
                    plugin.Store.Save();
                    plugin.Caretaker.Tell(new($"I've stopped watching {Speech.Name(AddressOf(plot))}.") { Looks = false });
                },
                "stop-watching"),
                Chips = [Ask("What am I watching?")],
            };
        }

        void Watch()
        {
            // One that isn't for sale is watched too, with what is known of it.
            var size = SizeOfPlot(plot.District, plot.Plot) ?? PlotSize.Small;
            var placard = live is not null ? ToPlacard(live) : new PlacardInfo(plot.District, plot.Ward, plot.Plot, size, HousingInfo.TypicalPrice(size), true, true);
            plugin.Store.Watchlist.Add(plot.World, placard, DateTimeOffset.UtcNow);
            plugin.Store.Save();
        }

        return new(live is null ? $"{Speech.Name(AddressOf(plot))} isn't for sale at the moment. I can watch it, and tell you when it is." : $"I can watch {NameOf(plot)} for you, and tell you when something changes.")
        {
            Opens = live is null ? null : () => ShowPlot(plot),
            Main = Do("Watch this plot", FontAwesomeIcon.Star, Watch, () => new($"Done! I'm watching {Speech.Name(AddressOf(plot))} for you.")
            {
                Other = Undo(() =>
                {
                    if (WatchedAt(plot) is { } mine)
                    {
                        plugin.Store.Watchlist.Remove(mine.Id);
                        plugin.Store.Save();
                    }
                },
                "All right, I'm not watching it any more."),
                Chips = [Ask("What am I watching?")],
            }),
        };
    }

    private CaretakerReply AddAnswer(Asked asked)
    {
        if (!plugin.CatalogsReady)
        {
            return StillReading;
        }

        var name = asked.Rest.Trim();
        var (items, sure) = ItemsLike(name);
        var count = Math.Clamp(asked.Count ?? 1, 1, ShoppingLists.MaxQuantity);
        string Again(string item) => $"add {count} {item} to my shopping list";
        if (!sure)
        {
            return NoSuchItem(name, items, Again);
        }

        if (items.Count > 1)
        {
            return new("Which one do you mean?")
            {
                Looks = false,
                Rows = [.. items.Take(AnswerLines).Select(i => new CaretakerRow(i.Name, FontAwesomeIcon.ShoppingBasket) { Picture = i.Icon, Note = i.Category, Run = () => plugin.Caretaker.Ask(Again(i.Name)) })],
            };
        }

        var item = items[0];
        count = Math.Min(count, MostOf(item.ItemId));
        var some = Speech.Name(ItemSources.Some(item.ItemId, item.Name, count, count > 12 ? Whole(count) : null));
        return new($"I can put {some} on your list called {QuickList}. I only write it down, you buy it when you like.")
        {
            Looks = false,
            Main = Do("Put on my list", FontAwesomeIcon.ClipboardList, () => PutOnList(item, count), () => new($"Done! {FirstCapital(some)} {(count == 1 ? "is" : "are")} on your list.")
            {
                Other = Undo(() => PutOnList(item, -count), "All right, I've taken it off again."),
                Main = new("Open in Shopping", FontAwesomeIcon.ShoppingCart, ShowQuickList, "shopping") { Ends = true },
            }),
            Chips = [Ask("How much is one?", $"how much is a {item.Name}")],
        };
    }

    // Puts some of an item on the list for single items, or takes them off again.
    private void PutOnList(MarketCatalog.MarketItem item, int count)
    {
        var data = plugin.Store.Data;
        if ((data.DecorProjects.Find(p => p.IsOwnList && p.Name == QuickList) ?? (count > 0 ? NewShoppingList(QuickList) : null)) is not { } list)
        {
            return;
        }

        var line = data.Wishlist.FirstOrDefault(w => w.ProjectId == list.Id && w.ItemId == item.ItemId);
        if (line is null && count > 0)
        {
            AddLine(list, item, count, ItemQuality.Any);
        }
        else if (line is not null && line.Quantity + count <= 0)
        {
            data.Wishlist.Remove(line);
        }
        else if (line is not null)
        {
            line.Quantity = Math.Min(line.Quantity + count, MostOf(item.ItemId));
        }

        SaveListChange();
    }

    private void ShowQuickList()
    {
        if (plugin.Store.Data.DecorProjects.Find(p => p.IsOwnList && p.Name == QuickList) is { } list)
        {
            OpenShoppingSource(ShoppingSource.Of(list), 0);
            IsOpen = true;
        }
    }

    private CaretakerReply RemindAnswer(Asked asked, DateTimeOffset now)
    {
        if (asked.When is { } when)
        {
            return RemindAt(asked, when, now);
        }

        var settings = plugin.Configuration;
        if (CropAsked(asked) is { } crop && asked.About is not AskTopic.Water)
        {
            return RemindOfCrop(asked, crop);
        }

        var text = asked.Text;
        bool Says(string words) => Regex.IsMatch(text, $@"\b({words})", RegexOptions.IgnoreCase);
        return asked.About switch
        {
            AskTopic.Water => Reminding(settings is { GardenBeforeWilting: true } or { GardenBeforeDying: true }, settings.GardenBeforeWilting ? "at least two hours before a crop wilts" : "before a crop dies", "at least two hours before a crop wilts", 1, () => settings.GardenBeforeWilting = true, () => settings.GardenBeforeWilting = false),
            AskTopic.Ready or AskTopic.Growing or AskTopic.Harvested => Reminding(settings.GardenHarvest != HarvestReminder.Off, settings.GardenHarvest == HarvestReminder.WholePatch ? "as soon as a whole patch is ready to harvest" : "as soon as a crop is ready to harvest", "as soon as a crop is ready to harvest", 1, () => settings.GardenHarvest = HarvestReminder.EachCrop, () => settings.GardenHarvest = HarvestReminder.Off),
            AskTopic.FreeBeds => Reminding(settings.GardenEmptyBeds, "once a day while a bed is empty", "once a day while a bed is empty", 1, () => settings.GardenEmptyBeds = true, () => settings.GardenEmptyBeds = false),
            AskTopic.Visits or AskTopic.Homes => Reminding(settings.DemolitionWarnings, "30, 40 and 44 days after the last visit to a house", "30, 40 and 44 days after the last visit to a house", 1, () => settings.DemolitionWarnings = true, () => settings.DemolitionWarnings = false),
            AskTopic.Plots => RemindOfPlots(asked),
            AskTopic.Watched or AskTopic.Watch or AskTopic.Plot => WatchAnswer(asked, now),
            AskTopic.Price or AskTopic.ToBuy => Reminding(settings.PriceDropAlerts, "when something on your lists gets cheaper", "when something on your lists gets cheaper", 1, () => settings.PriceDropAlerts = true, () => settings.PriceDropAlerts = false),
            AskTopic.LotteryDates or AskTopic.Entries or AskTopic.LotteryHow or AskTopic.Chances when Says("result|won|win|draw|drawn") => Reminding(settings.AlertResultsOpen, "as soon as the results are out", "as soon as the results are out", 0, () => settings.AlertResultsOpen = true, () => settings.AlertResultsOpen = false),
            AskTopic.LotteryDates or AskTopic.Entries or AskTopic.LotteryHow or AskTopic.Chances when Says("open|start|begin|next") => Reminding(settings.AlertEntryOpens, "as soon as entries open", "as soon as entries open", 0, () => settings.AlertEntryOpens = true, () => settings.AlertEntryOpens = false),
            AskTopic.LotteryDates or AskTopic.Entries or AskTopic.LotteryHow or AskTopic.Chances => Reminding(settings.AlertEntryCloseDay || settings.AlertEntryCloseHour, settings is { AlertEntryCloseDay: true, AlertEntryCloseHour: true } ? "a day and an hour before entries close" : settings.AlertEntryCloseDay ? "a day before entries close" : "an hour before entries close", "a day before entries close", 0, () => settings.AlertEntryCloseDay = true, () => settings.AlertEntryCloseDay = false),
            _ => new("What shall I remind you of?")
            {
                Looks = false,
                Rows = [.. new[] { Features.Gardening ? "Remind me to water my garden" : "Remind me to visit my house", "Remind me when entries close", "Remind me when the results are out" }.Select(q => new CaretakerRow(q, FontAwesomeIcon.Bell) { Run = () => plugin.Caretaker.Ask(q) })],
            },
        };
    }

    // A reminder that EstateKeeper has a switch for: it's on already, or a click turns it on.
    private CaretakerReply Reminding(bool on, string when, string then, int tab, Action turnOn, Action turnOff)
    {
        var change = new CaretakerButton("Change my reminders", FontAwesomeIcon.Cog, () => plugin.OpenNotificationSettings(tab), "reminders");
        if (on)
        {
            return new($"I already do! You hear from me {when}.") { Looks = false, Glad = true, Other = change };
        }

        void Set(Action run)
        {
            run();
            plugin.SaveConfiguration();
        }

        return new($"I can tell you {then}, from now on. Shall I?")
        {
            Looks = false,
            Main = Do("Remind me", FontAwesomeIcon.Bell, () => Set(turnOn), () => new($"Done! I'll tell you {then}.") { Other = Undo(() => Set(turnOff), "All right, I'll be quiet about it."), Chips = [change] }),
        };
    }

    private CaretakerReply RemindOfCrop(Asked asked, Crop crop)
    {
        var names = plugin.Crops.Names;
        var groups = Growing(asked, c => c == crop);
        if (groups.Count == 0)
        {
            return NotGrowing(crop, asked);
        }

        if (groups.Find(g => g.Next is not null) is not { Next: { } next } group)
        {
            return ReadyAnswer(asked);
        }

        // The usual reminder comes with the first crop, or with the last one of a patch.
        var clock = group.Page.Clock;
        var time = next.ByThen ? clock.SpokenBy(next.At) : clock.Spoken(next.At);
        var beds = Bold(group, group.Beds.Count == 1 ? names.Single(crop) : names.Many(crop));
        var there = $"your {beds} at {Speech.Name(HomeName(group.Home))} {(group.Beds.Count == 1 ? "is" : "are")} ready";
        void Opens() => ShowBeds([group.Home]);
        if (plugin.Configuration.GardenHarvest != HarvestReminder.Off)
        {
            return new($"I'll tell you when {there}. That should be {time}.") { Glad = true, Opens = Opens, Other = new("Change my reminders", FontAwesomeIcon.Cog, () => plugin.OpenNotificationSettings(1), "reminders") };
        }

        var reminder = new AskedReminder { Words = $"{FirstCapitalOf(names.Many(crop))} at {HomeText.Name(group.Home)} are ready", At = next.At, Crop = crop.Id, Home = group.Home.Id, Before = group.Ripe.Count };
        return new($"I can tell you when {there}. That should be {time}.") { Opens = Opens, Main = Reminder(reminder, $"when they're ready, {time}") };
    }

    private static string FirstCapitalOf(string words) => HeaderWords.Capital(words);

    private CaretakerButton Reminder(AskedReminder reminder, string when) => Do("Remind me", FontAwesomeIcon.Bell, () =>
    {
        (plugin.Store.Data.AskedReminders ??= []).Add(reminder);
        plugin.Store.Save();
    },
    () => new($"Done! I'll tell you {when}.")
    {
        Other = Undo(() =>
        {
            plugin.Store.Data.AskedReminders?.RemoveAll(r => r.Id == reminder.Id);
            plugin.Store.Save();
        },
        "All right, I've forgotten it."),
    });

    private CaretakerReply RemindAt(Asked asked, AskedTime time, DateTimeOffset now)
    {
        var what = asked.Rest.Trim().TrimEnd('.', '!', '?');
        var (at, over) = time.At(now, TimeZoneInfo.Local);
        var when = time.Spoken(at, ClockNow(now));
        var words = HeaderWords.Capital(what);
        var first = time.Again ? "I can only remind you once. For something that comes back, add a chore. " : over ? "That time is over for today. " : string.Empty;
        return new(first + (what.Length == 0 ? $"I can give you a nudge {when}. You'd have to be in the game then." : $"I can remind you {when}: \"{Speech.Plain(what)}\". If you aren't in the game then, I'll tell you when you're back."))
        {
            Looks = false,
            Main = Reminder(new AskedReminder { Words = words, At = at }, when),
            Other = time.Again ? new("Open chores", FontAwesomeIcon.CalendarCheck, () => plugin.OpenMain(NavTarget.Chores), "chores") : null,
        };
    }

    // What the player asked to be reminded of, and hasn't been yet.
    private CaretakerReply RemindersAnswer(DateTimeOffset now)
    {
        var kept = AskedReminder.About(plugin.Store.Data.AskedReminders ?? [], string.Empty);
        return kept.Count switch
        {
            0 => new("Nothing written down at the moment. Try \"remind me in 20 minutes\".") { Looks = false },
            1 => new($"Just the one. {OneReminder(kept[0], now)}") { Looks = false, Other = ForgetButton(kept[0]) },
            _ => new($"I've {kept.Count} written down for you.") { Looks = false, Rows = ReminderRows(kept, now) },
        };
    }

    private CaretakerReply? ForgetReminderAnswer(Asked asked, DateTimeOffset now)
    {
        var kept = plugin.Store.Data.AskedReminders ?? [];
        var meant = AskedReminder.About(kept, asked.Rest);
        if (meant.Count == 0 && asked.Rest.Length > 0)
        {
            // "Remove the harvest reminders" is about the usual ones.
            return SettingAnswer(asked) ?? RemindersAnswer(now);
        }

        return meant.Count switch
        {
            0 => RemindersAnswer(now),
            1 => new($"{OneReminder(meant[0], now)} Shall I forget it?") { Looks = false, Main = ForgetButton(meant[0]) },
            _ => new("Which one shall I forget?") { Looks = false, Rows = ReminderRows(meant, now) },
        };
    }

    private string OneReminder(AskedReminder reminder, DateTimeOffset now) =>
        $"{(reminder.Words.Length > 0 ? $"*{Speech.Plain(reminder.Words)}*" : "A nudge")}, {ReminderTime(reminder, now)}.";

    // Crops can be ready sooner or later than they should be.
    private string ReminderTime(AskedReminder reminder, DateTimeOffset now) =>
        reminder.Crop is not null ? $"when they're ready, {ClockNow(now).Spoken(reminder.At)}" : ClockNow(now).Spoken(reminder.At);

    private IReadOnlyList<CaretakerRow> ReminderRows(IReadOnlyList<AskedReminder> kept, DateTimeOffset now) =>
    [
        .. kept.Take(5).Select(r => new CaretakerRow(r.Words.Length > 0 ? r.Words : "A nudge", FontAwesomeIcon.Bell)
        {
            Value = ClockNow(now).Brief(r.At),
            Run = () => plugin.Caretaker.Tell(new($"{OneReminder(r, DateTimeOffset.UtcNow)} Shall I forget it?") { Looks = false, Main = ForgetButton(r) }),
        }),
    ];

    private CaretakerButton ForgetButton(AskedReminder reminder) => Do("Forget it", FontAwesomeIcon.Times, () => Keep(reminder, false), () => new("All right, I've forgotten it.")
    {
        Other = Undo(() => Keep(reminder, true)),
    });

    private void Keep(AskedReminder reminder, bool keep)
    {
        var kept = plugin.Store.Data.AskedReminders ??= [];
        kept.RemoveAll(r => r.Id == reminder.Id);
        if (keep)
        {
            kept.Add(reminder);
        }

        plugin.Store.Save();
    }

    private CaretakerReply RemindOfPlots(Asked asked)
    {
        var filter = FilterOf(asked, entering: true);
        filter.Cycle = PlotCycle.All;
        filter.Sort = PlotSort.BestOdds;
        var saved = plugin.Store.Data.PlotPresets;
        if (!filter.HasFilters || (filter.Districts.Count + filter.Sizes.Count == 0 && filter is { MaxPrice: 0, FewerThan: 0, Buyer: BuyerFilter.Any }))
        {
            return new("What kind of plot shall I look out for? Tell me a size or a district, such as \"medium plots in the Mist\".") { Looks = false };
        }

        var what = $"a {SizesOf(filter)}plot{(filter.Districts.Count > 0 ? $" in {Core.Money.GoalWords.Listed([.. filter.Districts.Select(InWords)]).Replace(" and ", " or ", StringComparison.Ordinal)}" : string.Empty)}{(filter.MaxPrice > 0 ? $" for up to {MillionsOf(filter.MaxPrice)}" : string.Empty)}";
        if (PlotPresets.Matching(filter, saved) is { Alert: true } && plugin.Configuration.SavedSearchAlerts)
        {
            return new($"I'm already on the lookout for {what}. You hear from me as soon as one is for sale.") { Looks = false, Glad = true };
        }

        var name = Opportunities.FilterSummary(filter);
        name = name[..Math.Max(1, name.LastIndexOf(',') is > 0 and var comma ? comma : name.Length)];
        return new($"I can look out for {Speech.Name(what)}, and tell you as soon as one is for sale.")
        {
            Looks = false,
            Main = Do("Look out for it", FontAwesomeIcon.Bell, () =>
            {
                PlotPresets.Save(saved, name, filter, DateTimeOffset.UtcNow);
                plugin.Store.Save();
                plugin.Configuration.SavedSearchAlerts = true;
                plugin.SaveConfiguration();
            },
            () => new($"Done! It's in your saved searches on Plots, as \"{Speech.Plain(name)}\".") { Other = Undo(() =>
            {
                saved.RemoveAll(p => p.Name == name);
                plugin.Store.Save();
            }) }),
        };
    }
}
