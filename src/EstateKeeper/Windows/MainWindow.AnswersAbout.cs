using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Gardening;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Windows;

/// <summary>
/// What Caretaker says about the thing it was dropped on: "drop it there and it explains it" (approved by Renomaly,
/// 2026-12-27). It knows what a page's rows and cards stand for, and otherwise says what a tooltip would.
/// </summary>
internal sealed partial class MainWindow
{
    // What the pages are for, after their names. Only what a newcomer needs.
    private static readonly Dictionary<MainTab, string> PagesAbout = new()
    {
        [MainTab.Overview] = "is where you follow the lottery with each of your characters: the plot they want, when to enter, and what came of it.",
        [MainTab.Plots] = "shows every plot for sale on your worlds, with its price, its entries and your chance. You can filter them, or just ask me.",
        [MainTab.Lottery] = "shows the lotteries you entered, with what you won and what you still get back.",
        [MainTab.Schedule] = "shows the days of the coming lotteries, by your own clock.",
        [MainTab.Planner] = "is where you set a goal, such as a medium house, and see how far your gil goes.",
        [MainTab.Browse] = "shows every furnishing in the game with its price. What you like goes on a list with one click.",
        [MainTab.Owned] = "shows the furnishings you have, wherever they are: placed, in your bags, or with a retainer.",
        [MainTab.AddressBook] = "keeps your friends' houses, so you can visit them with one click.",
        [MainTab.Gardens] = "shows what all your gardens need, the most urgent first.",
        [MainTab.GardenPlans] = "is where you tell me what you'd like to grow, and I work out which seeds to plant, when and where.",
        [MainTab.Research] = "shows every crop, with where its seeds come from, what it sells for and what crosses into it.",
        [MainTab.Guide] = "explains gardening step by step, from the first seed to crossbreeding.",
    };

    private static readonly Dictionary<MainPlace, string> PlacesAbout = new()
    {
        [MainPlace.HouseHunt] = "is about getting a house: the plots for sale, the lottery, and your savings.",
        [MainPlace.Homes] = "shows your houses, apartments and chambers. I count the days until each house needs a visit, so none gets demolished.",
        [MainPlace.Shopping] = "brings together what you still need for your projects and lists, and finds the cheapest way to buy it.",
        [MainPlace.Gardening] = "shows what grows in your gardens, plans your crops, and explains how it all works.",
    };

    // The questions of the set-up, for a newcomer who drops it on one.
    private static readonly Dictionary<string, string> SetupAbout = new()
    {
        ["looking"] = "Tick this, and I'll remind you before the lottery closes and when the results are in. *House Hunt* shows what's for sale, with your odds.",
        ["house"] = "A house you never visit is demolished after 45 days. Tick this, and I'll warn you well before that.",
        ["company"] = "Your company keeps its house as long as somebody visits. Tick this, and I'll count the visits of all your characters.",
        ["move"] = "You have a home, and there's a better plot? Tick this, and I'll work out what moving costs you, with the refund.",
        ["decorating"] = "Plan a room with or without a house. I'll read a layout from Re:MakePlace, and tell you what's still missing and what it costs.",
        ["visitors"] = "A doorbell for your home. It rings when somebody comes in while you're there.",
        ["visitorNames"] = "I'll tell you who's at the door. Only you see it.",
        ["opens"] = "That's the page you see first when you open EstateKeeper. *Where I left off* goes back to the last one.",
    };

    /// <summary>Explains the thing that Caretaker was dropped on.</summary>
    /// <param name="tip">What its tooltip says, or null without one.</param>
    /// <param name="key">What the page calls it, or null.</param>
    internal CaretakerReply Explain(string? tip, string? key)
    {
        var about = key is null ? null : AboutThing(key);
        if (string.IsNullOrWhiteSpace(tip))
        {
            return (about ?? new("That's part of the page, there's nothing behind it.")) with { Opens = null, Looks = false };
        }

        // For a bed and a place, more is known than the tooltip has room for. What is due at a place goes under it.
        if (about is not null && key!.Split(':')[0] is "bed" or "place")
        {
            return about! with { Opens = null, Looks = false, Note = key.StartsWith("place", StringComparison.Ordinal) ? tip : about.Note };
        }

        return new(TipWords.Of(tip)) { Looks = false, Chips = about is null ? [] : [new CaretakerButton("Tell me more", FontAwesomeIcon.Question, () => plugin.Caretaker.Tell(about with { Opens = null, Looks = false }), "more")] };
    }

    // What a page's row, card or tab stands for.
    private CaretakerReply? AboutThing(string key)
    {
        var (kind, id) = key.IndexOf(':', StringComparison.Ordinal) is > 0 and var at ? (key[..at], key[(at + 1)..]) : (key, string.Empty);
        var now = DateTimeOffset.UtcNow;
        switch (kind)
        {
            case "setup" when SetupAbout.TryGetValue(id, out var about):
                return new(about);
            case "tab" when Enum.TryParse<MainTab>(id, out var tab) && PagesAbout.TryGetValue(tab, out var about):
                return new($"*{PagesShown().Where(p => p.Page == tab).Select(p => p.Name).FirstOrDefault() ?? "This page"}* {about}")
                {
                    Main = tab == page ? null : new("Open it", FontAwesomeIcon.ArrowRight, () => ShowPage(tab), "open") { Ends = true },
                };
            case "place" when Enum.TryParse<MainPlace>(id, out var place) && PlacesAbout.TryGetValue(place, out var about):
                return new($"*{Places.Name(place)}* {about}")
                {
                    Main = place == Places.Of(page) ? null : new("Open it", FontAwesomeIcon.ArrowRight, () => OpenPage(Places.OpensFrom(place, page, plugin.RecentPages)), "open") { Ends = true },
                };
            case "plot" when plugin.Store.Data.LiveWorlds.SelectMany(w => w.Plots).Select(PlotSpot.Of).FirstOrDefault(p => RowKey(p) == key) is { } plot:
                return PlotAnswer(plot, now);
            case "home" when plugin.Store.Estates.All.Concat(plugin.Store.Estates.Shared).FirstOrDefault(h => HomeKey(h.Id) == key) is { } home:
                return page is MainTab.Gardens or MainTab.Garden ? GardenOfAnswer(home) : HomeAnswer(home, now);
            case "bed":
                return GardensNow().Homes.SelectMany(g => g.Page.Spots.Select(s => (Garden: g, Spot: s))).FirstOrDefault(b => BedKey(b.Garden.Home, b.Spot) == key) is { Garden: { } garden, Spot: { } spot } ? BedAnswer(garden, spot) : null;
            case "plan" when plugin.CrossPlans.All.FirstOrDefault(u => PlanKey(u) == key) is { } plan:
                return PlanAnswer(plan, opens: false);
            case "goal" when plugin.Store.Data.Budgets.Find(b => GoalKey(b.Id) == key) is not null:
                return AnswerTo(new Asked(AskTopic.Goal, "how close am I to my goal"));
            case GilKey:
                return AnswerTo(new Asked(AskTopic.Goal, "how much gil do I have") { Purse = true });
            case "hunt":
                return EntriesAnswer(now);
            case "act" when ActGuides.TryGetValue(id, out var guide):
                return StepAnswer(guide);
            default:
                return null;
        }
    }

    private CaretakerReply GardenOfAnswer(Estate home) => AnswerTo(new Asked(AskTopic.Growing, "what is growing there") { Homes = [home.Id] })!;

    // One bed: what grows in it, when it's ready, and when it needs water.
    private CaretakerReply BedAnswer(HomeGarden garden, BedSpot spot)
    {
        var (home, page) = (garden.Home, garden.Page);
        var (clock, names) = (page.Clock, plugin.Crops.Names);
        var where = $"{page.Where([spot])} at {Speech.Name(HomeName(home), HomeKey(home.Id))}";
        if (spot.Bed.Growing is not { } crop)
        {
            return new(spot.Reading.State == BedState.Empty ? FirstCapital($"{Speech.Name(spot.Pot ? "this pot" : "this bed", BedKey(home, spot))}, {where}, is empty.") : FirstCapital($"{(spot.Bed.Taken ? "Something grows" : "I don't know yet what's")} in {Speech.Name(spot.Pot ? "this pot" : "this bed", BedKey(home, spot))}{(spot.Bed.Taken ? ", and I don't know yet what" : string.Empty)}. I will once you've clicked it in the game."))
            {
                Chips = spot.Reading.State == BedState.Empty ? [Ask("What should I grow?")] : [],
            };
        }

        var reading = spot.Reading;
        var ready = reading.ReadyAt is { } at ? clock.Ripe(at) : (DateTimeOffset?)null;
        var state = reading.State switch
        {
            BedState.Ready => "It's ready to harvest.",
            BedState.Dead => "It has died, I'm afraid. Remove it, and the bed is free again.",
            BedState.Stays => "It stays there as a partner for the seeds beside it.",
            BedState.Unknown => "I can't tell how it's doing until you've clicked it in the game.",
            BedState.Wilting => reading.DiesAt is { } dies ? $"It's wilting! Water it, or it dies {clock.Spoken(dies)}." : "It's wilting! Water it soon.",
            _ => $"{(ready is { } then ? $"It's ready {(page.AtLatest(reading) ? clock.SpokenBy(then) : clock.Spoken(then))}." : "I can't tell yet when it's ready.")} {(reading.WaterBy is { } by ? $"Water it {clock.SpokenBy(clock.Due(by))}." : "It needs no more water until then.")}",
        };
        return new($"{HeaderWords.Capital(Article(names.Single(crop)))} {Speech.Name(names.Single(crop), BedKey(home, spot))}, in {where}. {state}")
        {
            Unsure = reading.State == BedState.Dead,
            Glad = reading.State == BedState.Ready,
            Main = reading.State is BedState.Ready or BedState.Wilting ? SeeTo([home]) : null,
            Chips = reading.State is BedState.Growing or BedState.WaterSoon ? [Ask("Remind me", $"remind me when my {names.Kind(crop)} are ready at {HomeText.Name(home)}", FontAwesomeIcon.Bell), Ask("What is it worth?", $"what are {names.Kind(crop)} worth")] : [Ask("What is it worth?", $"what are {names.Kind(crop)} worth")],
        };
    }
}
