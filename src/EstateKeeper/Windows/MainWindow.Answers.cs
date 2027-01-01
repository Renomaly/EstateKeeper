using System.Globalization;
using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Travel;

namespace EstateKeeper.Windows;

/// <summary>
/// What Caretaker answers. The answers come from the same records as the pages, and a question opens the page that shows
/// more, where the lantern lights up what's spoken of (mock-ups 114 to 118, approved by Renomaly, 2026-12-27).
/// </summary>
internal sealed partial class MainWindow
{
    private IReadOnlyList<FaqLine>? gardeningFaq;

    /// <summary>Answers a question that was understood, or gives null when there's no answer for it.</summary>
    /// <param name="asked">The question.</param>
    internal CaretakerReply? AnswerTo(Asked asked)
    {
        if (asked.Topic is AskTopic.Chat or AskTopic.WhoAreYou or AskTopic.Goodbye or AskTopic.Hello && Chat(asked) is { } chat)
        {
            return chat;
        }

        if (!Features.Gardening && GardenAsk.Is(asked, plugin.Crops.Names))
        {
            return new("I don't know my way around gardens yet. Ask me about plots, homes or shopping.") { Unsure = true, Rows = [Suggestion("What can you do?"), Suggestion("What should I do now?")] };
        }

        // What happened to the player's own crops comes before how crops die.
        if (asked.Topic == AskTopic.GardenHow && WhyDead(asked) is { } dead)
        {
            return dead;
        }

        // A question that players often have is answered as such, when it's asked in nearly the same words.
        if (asked is { Crops.Count: 0, Homes.Count: 0, PlotNumber: null, Topic: not (AskTopic.Why or AskTopic.WhatIf) } && Faq.Literally(asked.Text, [.. Faq.EstateKeeper, .. GardeningFaq, .. Faq.Lottery]) is { } line)
        {
            return FaqReply(line);
        }

        var now = DateTimeOffset.UtcNow;
        return asked.Topic switch
        {
            AskTopic.Ready => GardenAnswer(() => WithUnseen(asked, () => ReadyAnswer(asked))),
            AskTopic.Water => GardenAnswer(() => WithUnseen(asked, () => WaterAnswer(asked))),
            AskTopic.Growing => GardenAnswer(() => WithUnseen(asked, () => GrowingAnswer(asked))),
            AskTopic.FreeBeds => GardenAnswer(() => WithUnseen(asked, () => FreeBedsAnswer(asked), free: true)),
            AskTopic.Harvested => HarvestedAnswer(asked),
            AskTopic.Plans => PlansAnswer(asked),
            AskTopic.Supplies => SuppliesAnswer(),
            AskTopic.CrossWith => CrossAnswer(asked),
            AskTopic.HowToGet => HowToGetAnswer(asked),
            AskTopic.AboutCrop => CropAnswer(asked),
            AskTopic.WorthGrowing => WorthGrowingAnswer(),
            AskTopic.GardenHow => GuideReply(asked),
            AskTopic.Grow => GrowAnswer(asked),
            AskTopic.Plots => PlotsAnswer(asked, now),
            AskTopic.Plot => PlotAnswer(asked, now),
            AskTopic.LotteryDates => DatesAnswer(now),
            AskTopic.Entries => EntriesAnswer(now),
            AskTopic.Chances => ChancesAnswer(asked, now),
            AskTopic.Watched => WatchedAnswer(now),
            AskTopic.Homes => HomesAnswer(asked, now),
            AskTopic.Visits => VisitsAnswer(asked, now),
            AskTopic.Projects => ProjectsAnswer(asked),
            AskTopic.ToBuy => ToBuyAnswer(asked),
            AskTopic.Price => PriceAnswer(asked),
            AskTopic.Owned => OwnedAnswer(asked),
            AskTopic.Goal => GoalAnswer(asked, now),
            AskTopic.Travel => TravelAnswer(asked),
            AskTopic.Watch => WatchAnswer(asked, now),
            AskTopic.AddToList => AddAnswer(asked),
            AskTopic.Remind => RemindAnswer(asked, now),
            AskTopic.Reminders => RemindersAnswer(now),
            AskTopic.ForgetReminder => ForgetReminderAnswer(asked, now),
            AskTopic.Setting => SettingAnswer(asked),
            AskTopic.WhatNow => NowAnswer(asked, now),
            AskTopic.Away => AwayAnswer(now),
            AskTopic.Why => WhyAnswer(asked, now),
            AskTopic.WhatIf => IfAnswer(asked, now),
            AskTopic.Tour => TourAnswer(),
            AskTopic.Bug => BugAnswer(asked.Text),
            AskTopic.Open => OpenAnswer(asked),
            AskTopic.Resize => SizeAnswer(asked.Rest),
            AskTopic.SwitchJob => JobAnswer(asked),
            AskTopic.GilInLottery => DepositsAnswer(now),
            AskTopic.MovingCost => MovingAnswer(asked),
            AskTopic.SeedsHeld => SeedsAnswer(),
            AskTopic.InApartment => InApartmentAnswer(asked),
            AskTopic.CheapestGrow => CheapestGrowAnswer(asked),
            AskTopic.WithRetainers => WithRetainersAnswer(asked),
            AskTopic.DataCentres => DataCentresAnswer(asked),
            AskTopic.FromMerchant => MerchantAnswer(asked),
            AskTopic.LastRun => LastRunAnswer(now),
            AskTopic.ChoresLeft => ChoresLeftAnswer(now),
            AskTopic.ChoresTracked => ChoresTrackedAnswer(),
            AskTopic.Colours => ColoursAnswer(asked, now),
            AskTopic.Symbols => SymbolsAnswer(),
            AskTopic.Appearance => AppearanceAnswer(),
            AskTopic.HowTo => StepsAnswer(asked),
            AskTopic.Hello or AskTopic.Thanks or AskTopic.Goodbye or AskTopic.WhatCanYouDo => SmallTalk(asked),
            AskTopic.LotteryHow => FaqReply(Faq.Of(asked.Text, Faq.Lottery) ?? Faq.Lottery.First(l => l.Part == asked.Lottery)),
            AskTopic.Unknown or AskTopic.Foreign or AskTopic.WhoAreYou when Faq.Of(asked.Text, Faq.EstateKeeper) is { } own => FaqReply(own),
            AskTopic.WhoAreYou => new(Chatter.Who) { Looks = false, Glad = true, Chips = [Ask("What can you do?")] },
            AskTopic.Chat => NoAnswer(asked with { Topic = AskTopic.Foreign }),
            _ => null,
        };
    }

    private IReadOnlyList<FaqLine> GardeningFaq => gardeningFaq ??= Features.Gardening ? Faq.Gardening(plugin.Crops.Names) : [];

    private CaretakerReply FaqReply(FaqLine line) => new(line.Says)
    {
        Opens = line.Guide is { } topic ? () => ShowTopic(TopicsNow.First(t => t.Name == topic)) : null,
        Chips = [.. line.Then.Select(t => Ask(t))],
    };

    /// <summary>Gets what a page calls a home, for the lantern's light.</summary>
    internal static string HomeKey(Guid home) => $"home:{home:N}";

    /// <summary>Gets the light of Caretaker's lantern. A page asks whether anything is lit before it makes up a key.</summary>
    private CaretakerLight Lantern => plugin.Caretaker.Light;

    // Brings the window up with a page, as a click on an alert does.
    private void ShowPage(MainTab tab) => Navigate(NavTarget.Open(tab));

    /// <summary>Gets a main button that travels to a home, or null when the player is there or can't travel now.</summary>
    private CaretakerButton? TravelTo(Estate home) =>
        GardenStanding()?.Home.Id == home.Id || Trip.For(home) is not { } trip ? null : TravelTo(trip.Place, HomeText.Name(home));

    private CaretakerButton? TravelTo(TravelPlace place, string name) =>
        TravelBlocked() is not null || LifestreamTravel.IsTravellingTo(place) ? null : new($"Travel to {name}", TravelIcon, () => SetOff(place, name), "travel");

    // The trip Caretaker speaks of, and what he says about it.
    private (TravelPlace Place, CaretakerReply Says)? underWay;

    private void SetOff(TravelPlace place, string name)
    {
        LifestreamTravel.Start(place, name);
        if (!LifestreamTravel.IsTravellingTo(place))
        {
            // It couldn't start, and the chat says why.
            return;
        }

        plugin.Caretaker.Tell(OnTheWay(place, new($"Off we go to {Speech.Name(name)}!")
        {
            Looks = false,
            Glad = true,
            Other = new("Stop travelling", FontAwesomeIcon.Stop, () =>
            {
                LifestreamTravel.Stop();
                plugin.Gardener.ForgetTravel();
            },
            "stop") { Ends = true },
        }));
    }

    private CaretakerReply OnTheWay(TravelPlace place, CaretakerReply says)
    {
        underWay = (place, says);
        return says;
    }

    /// <summary>
    /// Has Caretaker go back to his question once the trip he speaks of is over: there, stopped from any button, or given up.
    /// Called every frame, because he can stand there while the window is closed (DalamudQA on PR 192, 2026-12-31: he still
    /// said "Off we go" with a Stop button after arriving).
    /// </summary>
    internal void FollowTrip()
    {
        if (underWay is not { } trip || LifestreamTravel.IsTravellingTo(trip.Place))
        {
            return;
        }

        underWay = null;

        // Only while he still says that, so nothing the player has asked since goes away, and he isn't called out again.
        if (plugin.Caretaker.IsOut && ReferenceEquals(plugin.Caretaker.Reply, trip.Says))
        {
            plugin.Caretaker.Tell(plugin.Answers.Greeting());
        }
    }

    /// <summary>Forgets the trip Caretaker spoke of, because he goes back into the window.</summary>
    internal void ForgetTrip() => underWay = null;

    /// <summary>Gets a choice that asks another question.</summary>
    private CaretakerButton Ask(string words, string? question = null, FontAwesomeIcon icon = FontAwesomeIcon.Question) => new(words, icon, () => plugin.Caretaker.Ask(question ?? words), Id: $"ask.{words}");

    private static string Whole(long number) => number.ToString("N0", CultureInfo.InvariantCulture);

    private static string InGil(long gil) => $"{Whole(gil)} gil";

    /// <summary>Gets a sum as it's said, not to the last gil: "about 64,000 gil".</summary>
    private static string AboutGil(long gil) => $"about {Core.Gardening.CrossPage.Near(gil)} gil";
}
