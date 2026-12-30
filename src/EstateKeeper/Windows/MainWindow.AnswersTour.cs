using Dalamud.Interface;
using EstateKeeper.Core.Asking;
using EstateKeeper.Core.Dashboard;

namespace EstateKeeper.Windows;

/// <summary>
/// Caretaker shows a newcomer around: it opens one page after the other, lights up its name with its lantern, and says what
/// it's for (Renomaly, 2026-12-27: "I love those ideas. Do all of them.").
/// </summary>
internal sealed partial class MainWindow
{
    // What Caretaker's picture in the header is called, for its lantern.
    private const string FaceKey = "face";

    private const string Tour = "Show me around";

    // Where the player finds it.
    private string FaceWords => plugin.Configuration.Caretaker ? "my picture" : "the question mark";

    private static string PlaceKey(MainPlace place) => $"place:{place}";

    private static string TabKey(MainTab tab) => $"tab:{tab}";

    /// <summary>Gets the steps: the page that's open, and what Caretaker says there.</summary>
    private List<(MainTab? Page, string Says)> TourSteps()
    {
        static string Place(MainPlace place) => Speech.Name(Places.Name(place), PlaceKey(place));
        static string Tab(MainTab tab) => Speech.Name(Places.Name(tab), TabKey(tab));
        List<(MainTab?, string)> steps =
        [
            (MainTab.Overview, $"With pleasure! EstateKeeper has {HeaderWords.Spelled(Plugin.PlacesShown.Count)} parts. The first is {Place(MainPlace.HouseHunt)}, where we find you a house."),
            (MainTab.Overview, $"{Tab(MainTab.Overview)} follows the lottery with each of your characters. Enter at a placard as always, and I note it down by myself."),
            (MainTab.Plots, $"{Tab(MainTab.Plots)} shows what's for sale, with the price, the entries and your chance. Click a star, and I'll watch that plot for you."),
            (MainTab.Planner, $"{Tab(MainTab.Planner)} is for saving. Set a goal, such as a medium house, and I'll tell you how far your gil goes."),
            (MainTab.Estates, $"{Place(MainPlace.Homes)} is about the houses you have. Visit each one once, and I'll remember it, and warn you long before it could be demolished."),
            (MainTab.Browse, $"{Tab(MainTab.Browse)} has every furnishing in the game. What you like goes into a project, and I'll work out what it costs."),
            (MainTab.AddressBook, $"The {Tab(MainTab.AddressBook)} keeps your friends' houses. One click, and you're on your way there."),
            (MainTab.Gardens, $"{Place(MainPlace.Gardening)} shows what grows in your patches and flowerpots, and tells you when to water and when to harvest."),
            (MainTab.GardenPlans, $"Under {Tab(MainTab.GardenPlans)}, say what you'd like, such as ten Thavnairian Onions. I'll work out what to plant, where and when."),
            (MainTab.Guide, $"New to gardening? The {Tab(MainTab.Guide)} explains it from the first seed on."),
            (MainTab.Shopping, $"{Place(MainPlace.Shopping)} adds up what's still missing for your projects and lists, and finds the cheapest way to buy it."),
            (null, $"That's all of it! You'll find me behind {Speech.Name(FaceWords, FaceKey)} up there. Ask me anything{(plugin.Configuration.Caretaker ? ", or carry me to something you don't understand and drop me on it" : ", whenever you like")}."),
        ];
        return [.. steps.Where(s => s.Item1 is not { } page || Plugin.PlacesShown.Contains(Places.Of(page)))];
    }

    private CaretakerReply TourAnswer(int at = 0)
    {
        var steps = TourSteps();
        var (opens, says) = steps[at];
        var last = at == steps.Count - 1;
        return new(says)
        {
            Looks = false,
            Glad = last,
            Opens = opens is { } tab ? () => ShowTour(tab) : null,
            Main = last ? null : new("Next", FontAwesomeIcon.ArrowRight, () => plugin.Caretaker.Tell(TourAnswer(at + 1), Tour), "tour.next"),
            Other = last ? null : new("That's enough", FontAwesomeIcon.Times, () => plugin.Caretaker.Tell(Greeting()), "tour.stop"),
            Chips = last ? [Ask("What should I do now?")] : [],
            Note = last ? null : $"{at + 1} of {steps.Count}",
            Hears = words => Onward().IsMatch(words) && !last ? TourAnswer(at + 1) : Backward().IsMatch(words) && at > 0 ? TourAnswer(at - 1) : null,
        };
    }

    // The page as a newcomer sees it first, and not one home or one plan.
    private void ShowTour(MainTab tab)
    {
        (openPlan, openPlot) = (null, null);
        ShowPage(tab);
    }
}
